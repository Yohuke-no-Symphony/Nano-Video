#include "gpu_conversion.h"
#include "nv12_shader.h"
#import <Foundation/Foundation.h>
#import <Metal/Metal.h>
#import <CoreVideo/CoreVideo.h>
extern "C"
{
#include <libavutil/frame.h>
}

namespace nanovideo::media
{
namespace
{
constexpr char KERNEL[] = R"(
#include <metal_stdlib>
using namespace metal;
#define READ_Y(p) int(yPlane.read(uint2(p)).x * 255.0f + 0.5f)
#define READ_UV(p) int2(uvPlane.read(uint2(p)).xy * 255.0f + 0.5f)
#define READ_LUT(p) int3(table.read(uint3(p)).rgb)
#define READ_PAIR(p) int4(pairs.read(uint2(p)))
kernel void applyTransfer(texture2d<float, access::read> yPlane [[texture(0)]],
                          texture2d<float, access::read> uvPlane [[texture(1)]],
                          texture2d<ushort, access::write> pairs [[texture(2)]],
                          texture3d<ushort, access::read> table [[texture(3)]],
                          constant int4 *params [[buffer(0)]],
                          uint2 position [[thread_position_in_grid]])
{
    int2 dst = int2(position);
    int4 geometry = params[0], luma = params[1], expand = params[3];
)";

constexpr char OUTPUT[] = R"(
    pairs.write(ushort4(result), position);
}
kernel void toBgra(texture2d<float, access::read> yPlane [[texture(0)]],
                   texture2d<float, access::read> uvPlane [[texture(1)]],
                   texture2d<float, access::write> output [[texture(2)]],
                   texture2d<ushort, access::read> pairs [[texture(3)]],
                   constant int4 *params [[buffer(0)]],
                   uint2 position [[thread_position_in_grid]])
{
    int2 dst = int2(position);
    int4 geometry = params[0], luma = params[1], coeff = params[2];
)";

struct CoreVideoRelease
{
    void operator()(CFTypeRef value) const noexcept { CFRelease(value); }
};
using Plane = std::unique_ptr<std::remove_pointer_t<CVMetalTextureRef>, CoreVideoRelease>;
using PixelBuffer = std::unique_ptr<std::remove_pointer_t<CVPixelBufferRef>, CoreVideoRelease>;

struct PlaneCopy
{
    PixelBuffer source, destination;
    Plane y, uv, newY, newUv;
    std::promise<bool> result;
};

class MetalConverter final : public GpuConverter
{
    id<MTLCommandQueue> queue;
    id<MTLComputePipelineState> pipeline;
    id<MTLComputePipelineState> transfer;
    id<MTLTexture> pairs, table;
    std::unique_ptr<std::remove_pointer_t<CVMetalTextureCacheRef>, CoreVideoRelease> cache;

    Plane Map(CVPixelBufferRef image, size_t plane, MTLPixelFormat format)
    {
        CVMetalTextureRef view = nullptr;
        const auto status = CVMetalTextureCacheCreateTextureFromImage(kCFAllocatorDefault, cache.get(), image,
            nullptr, format, CVPixelBufferGetWidthOfPlane(image, plane), CVPixelBufferGetHeightOfPlane(image, plane),
            plane, &view);
        return Plane(status == kCVReturnSuccess ? view : nullptr);
    }

    bool PrepareTransfer(NSUInteger width, NSUInteger height)
    {
        if (!table)
        {
            const auto *data = TransferTable();
            if (!data) { return false; }
            auto *desc = [[MTLTextureDescriptor alloc] init];
            desc.textureType = MTLTextureType3D;
            desc.pixelFormat = MTLPixelFormatRGBA16Uint;
            desc.width = desc.height = desc.depth = LUT_SIDE;
            desc.storageMode = MTLStorageModeShared;
            desc.usage = MTLTextureUsageShaderRead;
            table = [queue.device newTextureWithDescriptor:desc];
            if (!table) { return false; }
            [table replaceRegion:MTLRegionMake3D(0, 0, 0, LUT_SIDE, LUT_SIDE, LUT_SIDE) mipmapLevel:0
                slice:0 withBytes:data bytesPerRow:LUT_SIDE * 8 bytesPerImage:LUT_SIDE * LUT_SIDE * 8];
        }
        if (pairs.width == width && pairs.height == height) { return true; }
        auto *desc = [MTLTextureDescriptor texture2DDescriptorWithPixelFormat:MTLPixelFormatRGBA16Uint
            width:width height:height mipmapped:NO];
        desc.storageMode = MTLStorageModePrivate;
        desc.usage = MTLTextureUsageShaderRead | MTLTextureUsageShaderWrite;
        pairs = [queue.device newTextureWithDescriptor:desc];
        return pairs != nil;
    }

public:
    bool Initialize(id<MTLDevice> device)
    {
        // Bound retained decoder surfaces even when a seek traverses a long GOP.
        queue = [device newCommandQueueWithMaxCommandBufferCount:2];
        CVMetalTextureCacheRef pool = nullptr;
        if (!queue || CVMetalTextureCacheCreate(kCFAllocatorDefault, nullptr, device, nullptr, &pool) != kCVReturnSuccess)
        {
            return false;
        }
        cache.reset(pool);
        NSString *source = [NSString stringWithFormat:@"%s%s%s%s output.write(result, position); }",
            KERNEL, TRANSFER_SHADER, OUTPUT, NV12_SHADER];
        id<MTLLibrary> library = [device newLibraryWithSource:source options:nil error:nil];
        id<MTLFunction> kernel = [library newFunctionWithName:@"toBgra"];
        id<MTLFunction> convert = [library newFunctionWithName:@"applyTransfer"];
        if (!kernel || !convert) { return false; }
        transfer = [device newComputePipelineStateWithFunction:convert error:nil];
        pipeline = [device newComputePipelineStateWithFunction:kernel error:nil];
        return pipeline != nil && transfer != nil;
    }

    AVFrame *CopyPlanes(const AVFrame &frame, std::shared_future<bool> &ready) override
    {
        @autoreleasepool
        {
            const auto source = reinterpret_cast<CVPixelBufferRef>(frame.data[3]);
            if (!source || CVPixelBufferGetPlaneCount(source) != 2) { return nullptr; }
            const auto format = CVPixelBufferGetPixelFormatType(source);
            if (format != kCVPixelFormatType_420YpCbCr8BiPlanarVideoRange &&
                format != kCVPixelFormatType_420YpCbCr8BiPlanarFullRange) { return nullptr; }
            // A retained decoder surface may starve VideoToolbox. Keep only independent,
            // unmodified NV12 planes for later seeks. The transfer stays on this Metal device.
            CVPixelBufferRef buffer = nullptr;
            NSDictionary *options = @{(__bridge NSString *)kCVPixelBufferMetalCompatibilityKey: @YES,
                (__bridge NSString *)kCVPixelBufferIOSurfacePropertiesKey: @{}};
            if (CVPixelBufferCreate(kCFAllocatorDefault, CVPixelBufferGetWidth(source), CVPixelBufferGetHeight(source),
                format, (__bridge CFDictionaryRef)options, &buffer) != kCVReturnSuccess) { return nullptr; }
            PixelBuffer copy(buffer);
            auto pending = std::make_shared<PlaneCopy>();
            pending->source.reset(CVPixelBufferRetain(source));
            pending->destination.reset(CVPixelBufferRetain(buffer));
            pending->y = Map(source, 0, MTLPixelFormatR8Unorm);
            pending->uv = Map(source, 1, MTLPixelFormatRG8Unorm);
            pending->newY = Map(buffer, 0, MTLPixelFormatR8Unorm);
            pending->newUv = Map(buffer, 1, MTLPixelFormatRG8Unorm);
            if (!pending->y || !pending->uv || !pending->newY || !pending->newUv) { return nullptr; }
            id<MTLCommandBuffer> command = [queue commandBuffer];
            id<MTLBlitCommandEncoder> blit = [command blitCommandEncoder];
            if (!blit) { return nullptr; }
            [blit copyFromTexture:CVMetalTextureGetTexture(pending->y.get())
                        toTexture:CVMetalTextureGetTexture(pending->newY.get())];
            [blit copyFromTexture:CVMetalTextureGetTexture(pending->uv.get())
                        toTexture:CVMetalTextureGetTexture(pending->newUv.get())];
            [blit endEncoding];
            auto completion = pending->result.get_future().share();
            auto *result = av_frame_alloc();
            if (!result || av_frame_copy_props(result, &frame) < 0)
            {
                av_frame_free(&result);
                return nullptr;
            }
            result->format = frame.format;
            result->width = frame.width;
            result->height = frame.height;
            result->data[3] = reinterpret_cast<uint8_t *>(buffer);
            result->buf[0] = av_buffer_create(result->data[3], 1, [](void *, uint8_t *data)
            {
                CVPixelBufferRelease(reinterpret_cast<CVPixelBufferRef>(data));
            }, nullptr, AV_BUFFER_FLAG_READONLY);
            if (!result->buf[0])
            {
                av_frame_free(&result);
                return nullptr;
            }
            copy.release();
            // Neither cancellation nor cache eviction may return these surfaces to their pools early.
            [command addCompletedHandler:^(id<MTLCommandBuffer> done)
            {
                pending->result.set_value(done.status == MTLCommandBufferStatusCompleted);
            }];
            [command commit];
            ready = std::move(completion);
            return result;
        }
    }

    VideoTexture Convert(const AVFrame &frame, const Conversion &params) override
    {
        @autoreleasepool
        {
            if (frame.format != AV_PIX_FMT_VIDEOTOOLBOX || !frame.data[3]) { return {}; }
            const auto image = reinterpret_cast<CVPixelBufferRef>(frame.data[3]);
            if (CVPixelBufferGetPlaneCount(image) != 2 ||
                CVPixelBufferGetWidthOfPlane(image, 0) < static_cast<size_t>(frame.width) ||
                CVPixelBufferGetHeightOfPlane(image, 0) < static_cast<size_t>(frame.height) ||
                CVPixelBufferGetWidthOfPlane(image, 1) < static_cast<size_t>(frame.width / 2) ||
                CVPixelBufferGetHeightOfPlane(image, 1) < static_cast<size_t>(frame.height / 2)) { return {}; }
            const auto y = Map(image, 0, MTLPixelFormatR8Unorm);
            const auto uv = Map(image, 1, MTLPixelFormatRG8Unorm);
            if (!y || !uv) { return {}; }
            if (params.transfer && !PrepareTransfer(frame.width / 2, frame.height)) { return {}; }
            auto *desc = [MTLTextureDescriptor texture2DDescriptorWithPixelFormat:MTLPixelFormatBGRA8Unorm
                width:params.width height:params.height mipmapped:NO];
            desc.storageMode = MTLStorageModePrivate;
            desc.usage = MTLTextureUsageShaderRead | MTLTextureUsageShaderWrite;
            id<MTLTexture> output = [queue.device newTextureWithDescriptor:desc];
            id<MTLCommandBuffer> command = [queue commandBuffer];
            id<MTLComputeCommandEncoder> encoder = [command computeCommandEncoder];
            if (!output || !encoder) { return {}; }
            [encoder setTexture:CVMetalTextureGetTexture(y.get()) atIndex:0];
            [encoder setTexture:CVMetalTextureGetTexture(uv.get()) atIndex:1];
            [encoder setBytes:&params length:sizeof(params) atIndex:0];
            if (params.transfer)
            {
                [encoder setComputePipelineState:transfer];
                [encoder setTexture:pairs atIndex:2];
                [encoder setTexture:table atIndex:3];
                [encoder dispatchThreads:MTLSizeMake(pairs.width, pairs.height, 1)
                    threadsPerThreadgroup:MTLSizeMake(16, 16, 1)];
                [encoder memoryBarrierWithScope:MTLBarrierScopeTextures];
            }
            [encoder setComputePipelineState:pipeline];
            [encoder setTexture:output atIndex:2];
            [encoder setTexture:pairs atIndex:3];
            [encoder dispatchThreads:MTLSizeMake(params.width, params.height, 1) threadsPerThreadgroup:MTLSizeMake(16, 16, 1)];
            [encoder endEncoding];
            [command commit];
            // The decoder can recycle the source CVPixelBuffer as soon as this call returns.
            [command waitUntilCompleted];
            if (command.status != MTLCommandBufferStatusCompleted) { return {}; }
            return VideoTexture((__bridge_retained void *)output);
        }
    }
};
}

std::unique_ptr<GpuConverter> CreateGpuConverter(void *device)
{
    @autoreleasepool
    {
        auto converter = std::make_unique<MetalConverter>();
        if (!converter->Initialize((__bridge id<MTLDevice>)device)) { return {}; }
        return converter;
    }
}

void TextureRelease::operator()(void *texture) const noexcept
{
    CFRelease(texture);
}
}
