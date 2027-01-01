#include "encoding.h"
#import <Metal/Metal.h>
extern "C" {
#include <libavutil/hwcontext_videotoolbox.h>
}

namespace nv::encode
{
namespace
{
// Match the BGRA -> NV12 path: full-range RGB, limited-range BT.709, horizontal
// pixel pairs and the default swscale bicubic kernel (B=0, C=0.6) vertically.
constexpr const char *CONVERSION = R"metal(
#include <metal_stdlib>
using namespace metal;

float luma(float3 rgb)
{
    return dot(rgb, float3(0.2126f, 0.7152f, 0.0722f));
}

kernel void toNV12(texture2d<float, access::read> input [[texture(0)]],
                   texture2d<float, access::write> y [[texture(1)]],
                   texture2d<float, access::write> uv [[texture(2)]],
                   uint2 position [[thread_position_in_grid]])
{
    constexpr float weights[] = { -0.0140625f, -0.0421875f, 0.1203125f, 0.4359375f,
                                    0.4359375f, 0.1203125f, -0.0421875f, -0.0140625f };
    const uint2 base = position * 2;
    float3 rgb = 0;
    for (int i = 0; i < 8; ++i)
    {
        uint row = uint(clamp(int(base.y) + i - 3, 0, int(input.get_height()) - 1));
        const uint2 left = uint2(base.x, row);
        const uint2 right = uint2(base.x + 1, row);
        const float3 a = input.read(left).rgb;
        const float3 b = input.read(right).rgb;
        if (i == 3 || i == 4)
        {
            y.write(float4((16.0f + 219.0f * luma(a)) / 255.0f), left);
            y.write(float4((16.0f + 219.0f * luma(b)) / 255.0f), right);
        }
        rgb += (a + b) * (weights[i] * 0.5f);
    }
    float2 chroma = (rgb.br - luma(rgb)) / float2(1.8556f, 1.5748f);
    uv.write(float4(clamp(128.0f + 224.0f * chroma, 0.0f, 255.0f) / 255.0f, 0, 0), position);
}
)metal";

void MetalError(const char *operation, NSError *error)
{
    const char *detail = error.localizedDescription.UTF8String;
    throw Error(NV_ENCODE_FAILED, std::string(operation) + (detail ? ": " + std::string(detail) : ""));
}

struct MetalEncoder final : GpuConverter
{
    id<MTLDevice> device;
    id<MTLCommandQueue> queue;
    id<MTLComputePipelineState> pipeline;
    id<MTLCommandBuffer> pending;

    MetalEncoder(void *handle, AVCodecContext *codec) : device((__bridge id<MTLDevice>)handle)
    {
        queue = [device newCommandQueue];
        Require(queue != nil, "Create Metal encoding queue");
        NSError *error = nil;
        auto library = [device newLibraryWithSource:[NSString stringWithUTF8String:CONVERSION]
                                          options:nil error:&error];
        if (!library)
        {
            MetalError("Compile Metal NV12 converter", error);
        }
        auto function = [library newFunctionWithName:@"toNV12"];
        pipeline = [device newComputePipelineStateWithFunction:function error:&error];
        if (!pipeline)
        {
            MetalError("Create Metal NV12 pipeline", error);
        }
        Check(av_hwdevice_ctx_create(&codec->hw_device_ctx, AV_HWDEVICE_TYPE_VIDEOTOOLBOX, nullptr, nullptr, 0),
            "Open VideoToolbox hardware device");
        codec->hw_frames_ctx = av_hwframe_ctx_alloc(codec->hw_device_ctx);
        if (!codec->hw_frames_ctx)
        {
            throw std::bad_alloc();
        }
        auto *frames = reinterpret_cast<AVHWFramesContext *>(codec->hw_frames_ctx->data);
        frames->format = codec->pix_fmt = AV_PIX_FMT_VIDEOTOOLBOX;
        frames->sw_format = codec->sw_pix_fmt = AV_PIX_FMT_NV12;
        frames->width = codec->width;
        frames->height = codec->height;
        static_cast<AVVTFramesContext *>(frames->hwctx)->color_range = codec->color_range;
        Check(av_hwframe_ctx_init(codec->hw_frames_ctx), "Create VideoToolbox NV12 pool");

        // Test the actual pool before the muxer opens a file. Some pixel buffers
        // cannot be imported into Metal even when the codec accepts NV12.
        auto release = [](AVFrame *frame) { av_frame_free(&frame); };
        std::unique_ptr<AVFrame, decltype(release)> test(av_frame_alloc());
        if (!test)
        {
            throw std::bad_alloc();
        }
        Check(av_hwframe_get_buffer(codec->hw_frames_ctx, test.get(), 0), "Probe VideoToolbox surface");
        auto pixelBuffer = reinterpret_cast<CVPixelBufferRef>(test->data[3]);
        Plane(pixelBuffer, 0);
        Plane(pixelBuffer, 1);
    }

    id<MTLTexture> Plane(CVPixelBufferRef pixels, size_t plane) const
    {
        Require(pixels && CVPixelBufferGetPixelFormatType(pixels) == kCVPixelFormatType_420YpCbCr8BiPlanarVideoRange,
            "Expected a video-range NV12 pixel buffer");
        IOSurfaceRef surface = CVPixelBufferGetIOSurface(pixels);
        Require(surface, "VideoToolbox surface is not Metal accessible");
        auto descriptor = [MTLTextureDescriptor
            texture2DDescriptorWithPixelFormat:plane == 0 ? MTLPixelFormatR8Unorm : MTLPixelFormatRG8Unorm
            width:CVPixelBufferGetWidthOfPlane(pixels, plane) height:CVPixelBufferGetHeightOfPlane(pixels, plane)
            mipmapped:NO];
        descriptor.storageMode = MTLStorageModeShared;
        descriptor.usage = MTLTextureUsageShaderWrite;
        auto texture = [device newTextureWithDescriptor:descriptor iosurface:surface plane:plane];
        Require(texture != nil, "Create Metal video plane");
        return texture;
    }

    void Convert(void *texture, AVFrame *frame) override
    {
        @autoreleasepool
        {
            auto source = (__bridge id<MTLTexture>)texture;
            Require(source.device == device && source.textureType == MTLTextureType2D &&
                source.pixelFormat == MTLPixelFormatBGRA8Unorm && source.width == static_cast<NSUInteger>(frame->width) &&
                source.height == static_cast<NSUInteger>(frame->height) &&
                (source.usage == MTLTextureUsageUnknown || (source.usage & MTLTextureUsageShaderRead)),
                "Expected a readable BGRA8 Metal texture matching the encoding device and dimensions");
            auto pixels = reinterpret_cast<CVPixelBufferRef>(frame->data[3]);
            auto y = Plane(pixels, 0);
            auto uv = Plane(pixels, 1);
            Check(av_vt_pixbuf_set_attachments(nullptr, pixels, frame), "Set VideoToolbox color metadata");
            auto commands = [queue commandBuffer];
            auto compute = [commands computeCommandEncoder];
            Require(compute != nil, "Create Metal video command buffer");
            [compute setComputePipelineState:pipeline];
            [compute setTexture:source atIndex:0];
            [compute setTexture:y atIndex:1];
            [compute setTexture:uv atIndex:2];
            [compute dispatchThreads:MTLSizeMake(uv.width, uv.height, 1) threadsPerThreadgroup:MTLSizeMake(16, 8, 1)];
            [compute endEncoding];
            pending = commands;
            [commands commit];
        }
    }

    void Wait() override
    {
        @autoreleasepool
        {
            auto commands = pending;
            pending = nil;
            if (commands.status != MTLCommandBufferStatusCompleted)
            {
                [commands waitUntilCompleted];
            }
            if (commands.status != MTLCommandBufferStatusCompleted)
            {
                MetalError("Metal NV12 conversion failed", commands.error);
            }
        }
    }
};
}

std::unique_ptr<GpuConverter> CreateGpuConverter(void *device, AVCodecContext *codec, std::string_view backend)
{
    Require(backend.ends_with("_videotoolbox"), "Expected a VideoToolbox encoder");
    @autoreleasepool
    {
        return std::make_unique<MetalEncoder>(device, codec);
    }
}
}
