#import <Metal/Metal.h>

// The marker is committed on Skia's own queue while the producer is serialized.
// The callback only signals a managed task, never calls back into the render context.
extern "C" __attribute__((visibility("default"))) int nv_gpu_signal(
    void* handle, void* state, void (*notify)(void*, int))
{
    id<MTLCommandQueue> queue = (__bridge id<MTLCommandQueue>)handle;
    id<MTLCommandBuffer> marker = [queue commandBuffer];
    if (!marker) { return 0; }
    [marker addCompletedHandler:^(id<MTLCommandBuffer> buffer)
    {
        notify(state, buffer.status == MTLCommandBufferStatusCompleted ? 0 : -1);
    }];
    [marker commit];
    return 1;
}
