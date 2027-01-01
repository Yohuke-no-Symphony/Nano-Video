#pragma once
#include "shared_texture.h"
#include <array>
#include <chrono>

namespace nv
{
    namespace
    {
        // Every pass in a frame is recorded before the queue is submitted. The same dependency
        // covers storage writes made by earlier command buffers on this device's single queue.
        void memoryBarrier(const raii::CommandBuffer& cmd)
        {
            vk::MemoryBarrier barrier(vk::AccessFlagBits::eMemoryWrite,
                vk::AccessFlagBits::eMemoryRead | vk::AccessFlagBits::eMemoryWrite);
            cmd.pipelineBarrier(vk::PipelineStageFlagBits::eAllCommands, vk::PipelineStageFlagBits::eAllCommands,
                {}, barrier, {}, {});
        }

        using Clock = std::chrono::steady_clock;

        int64_t elapsed(Clock::time_point start)
        {
            return std::chrono::duration_cast<std::chrono::nanoseconds>(Clock::now() - start).count();
        }

        struct Transfers
        {
            int64_t uploaded = 0;
            int64_t reused = 0;
            int64_t readback = 0;
            int64_t uploadNanoseconds = 0;
            int64_t waitNanoseconds = 0;
        };

        int64_t submit(Device& gpu, const std::vector<vk::CommandBuffer>& commands)
        {
            auto fence = gpu.device.createFence({});
            vk::SubmitInfo info({}, {}, commands);
            {
                std::lock_guard guard(gpu.submit);
                gpu.queue.submit(info, *fence);
            }
            const auto start = Clock::now();
            if (gpu.device.waitForFences(*fence, true, UINT64_MAX) != vk::Result::eSuccess)
            {
                throw std::runtime_error("Vulkan offscreen render did not complete.");
            }
            return elapsed(start);
        }

        struct Shape
        {
            uint32_t width;
            uint32_t height;
            uint32_t components;
            uint32_t stride;

            bool operator==(const Shape&) const = default;
        };

        struct Storage
        {
            // Retained snapshots may outlive both the shader pipeline and the original history.
            std::shared_ptr<Device> device;
            Shape shape;
            std::unique_ptr<Texture> texture;
            std::unique_ptr<Buffer> buffer;

            Storage(const std::shared_ptr<Device>& gpu, Shape dimensions) : device(gpu), shape(dimensions)
            {
                if (shape.components)
                {
                    const uint64_t bytes = uint64_t(shape.width) * shape.stride * sizeof(float);
                    if (!gpu->features.robustBufferAccess || !bytes || bytes > gpu->limits.maxStorageBufferRange)
                    {
                        throw std::invalid_argument("Invalid RWStructuredBuffer size or missing robustBufferAccess.");
                    }
                    buffer = std::make_unique<Buffer>(*gpu, bytes, vk::BufferUsageFlagBits::eStorageBuffer |
                        vk::BufferUsageFlagBits::eTransferSrc | vk::BufferUsageFlagBits::eTransferDst, false);
                }
                else
                {
                    const auto features = gpu->physical.getFormatProperties(rgba32).optimalTilingFeatures;
                    if (!(features & vk::FormatFeatureFlagBits::eStorageImage) ||
                        !(features & vk::FormatFeatureFlagBits::eSampledImage))
                    {
                        throw std::runtime_error("Missing Vulkan RGBA32F storage or sampling support.");
                    }
                    texture = std::make_unique<Texture>(*gpu, shape.width, shape.height, rgba32,
                        vk::ImageUsageFlagBits::eSampled | vk::ImageUsageFlagBits::eStorage |
                        vk::ImageUsageFlagBits::eTransferSrc | vk::ImageUsageFlagBits::eTransferDst);
                }
            }

            size_t bytes() const
            {
                return texture ? texture->size : buffer->capacity;
            }

            void initialize(const raii::CommandBuffer& cmd, const Storage* prior)
            {
                if (texture)
                {
                    texture->barrier(cmd, vk::ImageLayout::eUndefined, vk::ImageLayout::eTransferDstOptimal,
                        vk::PipelineStageFlagBits::eAllCommands, vk::PipelineStageFlagBits::eTransfer, {},
                        vk::AccessFlagBits::eTransferWrite);
                    if (prior)
                    {
                        const vk::ImageSubresourceLayers sub(vk::ImageAspectFlagBits::eColor, 0, 0, 1);
                        cmd.copyImage(*prior->texture->image, vk::ImageLayout::eGeneral, *texture->image,
                            vk::ImageLayout::eTransferDstOptimal, vk::ImageCopy(sub, {}, sub, {}, texture->extent));
                    }
                    else
                    {
                        cmd.clearColorImage(*texture->image, vk::ImageLayout::eTransferDstOptimal,
                            vk::ClearColorValue(std::array{0.f, 0.f, 0.f, 0.f}), color);
                    }
                    texture->barrier(cmd, vk::ImageLayout::eTransferDstOptimal, vk::ImageLayout::eGeneral,
                        vk::PipelineStageFlagBits::eTransfer, vk::PipelineStageFlagBits::eAllCommands,
                        vk::AccessFlagBits::eTransferWrite, vk::AccessFlagBits::eShaderRead | vk::AccessFlagBits::eShaderWrite);
                }
                else if (prior)
                {
                    cmd.copyBuffer(*prior->buffer->buffer, *buffer->buffer, vk::BufferCopy(0, 0, buffer->capacity));
                }
                else
                {
                    cmd.fillBuffer(*buffer->buffer, 0, buffer->capacity, 0);
                }
            }
        };

        using Resources = std::map<std::string, std::shared_ptr<Storage>>;

        // A checkpoint can pin both sides of the ping-pong pair. Its last reader may
        // disappear on another thread, or after the live history has been discarded.
        struct StoragePool : std::enable_shared_from_this<StoragePool>
        {
            std::mutex gate;
            std::array<std::unique_ptr<Storage>, 2> idle;

            std::shared_ptr<Storage> acquire(const std::shared_ptr<Device>& device, Shape shape)
            {
                std::unique_ptr<Storage> next;
                {
                    std::lock_guard guard(gate);
                    for (auto& slot : idle)
                    {
                        if (slot && slot->device == device && slot->shape == shape)
                        {
                            next = std::move(slot);
                            break;
                        }
                    }
                }
                if (!next)
                {
                    next = std::make_unique<Storage>(device, shape);
                }
                return std::shared_ptr<Storage>(next.release(), [owner = weak_from_this()](Storage* raw)
                {
                    std::unique_ptr<Storage> resource(raw);
                    if (auto pool = owner.lock())
                    {
                        std::lock_guard guard(pool->gate);
                        for (auto& slot : pool->idle)
                        {
                            if (!slot)
                            {
                                slot = std::move(resource);
                                break;
                            }
                        }
                    }
                });
            }
        };

        struct History
        {
            Resources current;
            Resources previous;
            std::string error;
            std::shared_ptr<StoragePool> pool;
            std::weak_ptr<StoragePool> checkpointPool;

            History() = default;

            // Only a restored continuation may reconnect to an active pool. Snapshots never own idle storage.
            History(const History& source) : current(source.current), previous(source.previous), error(source.error),
                pool(source.checkpointPool.lock())
            {
            }

            uint64_t bytes() const
            {
                uint64_t size = 0;
                for (auto* group : {&current, &previous})
                {
                    for (auto& [key, resource] : *group)
                    {
                        size += resource->bytes();
                    }
                }
                return size;
            }
        };

        // The Skia image may outlive a frame, a resize or even the shader that produced it.
        // Keep the device alive until the mapped buffer is destroyed.
        struct Readback
        {
            std::shared_ptr<Device> device;
            Buffer pixels;
            Transfers transfers;

            Readback(const std::shared_ptr<Device>& gpu, size_t bytes)
                : device(gpu), pixels(*gpu, bytes, vk::BufferUsageFlagBits::eTransferDst)
            {
            }
        };

        using ImageLease = std::shared_ptr<Readback>;

        // Skia releases its last reference on an arbitrary thread. Keep at most one idle
        // buffer per output, even if playback stops while several frames are still in flight.
        struct ReadbackPool : std::enable_shared_from_this<ReadbackPool>
        {
            std::mutex gate;
            std::unique_ptr<Readback> idle;

            ImageLease acquire(const std::shared_ptr<Device>& gpu, size_t bytes)
            {
                std::unique_ptr<Readback> next;
                {
                    std::lock_guard guard(gate);
                    next = std::move(idle);
                }
                if (!next)
                {
                    next = std::make_unique<Readback>(gpu, bytes);
                }
                return ImageLease(next.release(), [owner = weak_from_this()](Readback* raw)
                {
                    std::unique_ptr<Readback> image(raw);
                    if (auto cache = owner.lock())
                    {
                        std::lock_guard guard(cache->gate);
                        if (!cache->idle)
                        {
                            cache->idle = std::move(image);
                        }
                    }
                });
            }
        };

        struct Batch
        {
            History& history;
            bool retain;
            Resources prior;
            Resources next;
            Resources& spare;
            std::shared_ptr<Device> device;
            std::vector<std::shared_ptr<Pipeline>> programs;
            std::vector<vk::CommandBuffer> commands;
            std::map<int, SharedBindings> shared;
            void* graphics = nullptr;
            std::map<int, Texture*> outputs;
            ImageLease readback;
            Transfers transfers;
            std::vector<std::pair<Texture*, uint64_t>> uploaded;

            Batch(History& owner, int mode) : history(owner), retain(mode != 0),
                prior(mode == 0 ? Resources{} : mode == 1 ? owner.current : owner.previous),
                spare(mode == 1 ? owner.previous : owner.current)
            {
            }

            void prepare(const raii::CommandBuffer& cmd, const Binding& binding, Shape shape)
            {
                const auto& name = binding.name;
                auto& resource = next[name];
                auto found = prior.find(name);
                auto* old = found == prior.end() ? nullptr : found->second.get();
                if ((old && (old->shape != shape || old->device != device)) || (resource && resource->shape != shape))
                {
                    throw std::invalid_argument("Incompatible history resource. Reset before changing size or device: " + name);
                }
                if (resource)
                {
                    return;
                }
                // A snapshot pins its storage. Recycle the other frame only when nobody else can observe it.
                auto cached = spare.find(name);
                if (cached != spare.end() && cached->second.use_count() == 1 &&
                    cached->second->device == device && cached->second->shape == shape)
                {
                    resource = cached->second;
                }
                else if (retain)
                {
                    if (!history.pool)
                    {
                        history.pool = std::make_shared<StoragePool>();
                    }
                    resource = history.pool->acquire(device, shape);
                }
                else
                {
                    resource = std::make_shared<Storage>(device, shape);
                }
                resource->initialize(cmd, old);
            }

            Storage& resolve(const raii::CommandBuffer& cmd, const Binding& binding)
            {
                const auto previous = binding.source == -3;
                const auto name = previous ? binding.name.substr(9) : binding.name;
                auto entry = next.find(name);
                if (entry == next.end() || entry->second->shape.components != binding.components ||
                    entry->second->shape.stride != binding.stride)
                {
                    throw std::invalid_argument("Missing or incompatible GPU storage producer: " + binding.name);
                }
                if (!previous)
                {
                    return *entry->second;
                }
                auto& original = prior[name];
                if (!original)
                {
                    original = std::make_shared<Storage>(device, entry->second->shape);
                    original->initialize(cmd, nullptr);
                }
                return *original;
            }

            void commit(void* pixels, void** lease = nullptr)
            {
                if (commands.empty() || (!lease && (pixels != nullptr) != (readback != nullptr)))
                {
                    throw std::invalid_argument("Incomplete Vulkan frame.");
                }
                auto owner = lease && readback ? std::make_unique<ImageLease>(readback) : nullptr;
                transfers.waitNanoseconds = submit(*device, commands);
                // A later pass may fail during recording. Only publish versions after the entire batch completes.
                for (const auto& [texture, version] : uploaded)
                {
                    texture->version = version;
                }
                if (readback)
                {
                    transfers.readback = readback->pixels.capacity;
                    readback->transfers = transfers;
                }
                if (lease)
                {
                    *lease = owner.release();
                }
                else if (readback)
                {
                    std::memcpy(pixels, readback->pixels.mapped, readback->pixels.capacity);
                }
                history.previous = retain ? std::move(prior) : Resources{};
                history.current = std::move(next);
            }
        };
    }
}
