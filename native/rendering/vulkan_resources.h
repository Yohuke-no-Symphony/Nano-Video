#pragma once
// The Vulkan driver is local to this context. Do not set VK_ICD_FILENAMES or alter Skia's device.
#define VULKAN_HPP_ENABLE_DYNAMIC_LOADER_TOOL 0
#define VK_NO_PROTOTYPES
#include <vulkan/vulkan_raii.hpp>
#include "effect.h"
#include <map>


namespace nv
{
    namespace raii = vk::raii;
    namespace
    {
        constexpr auto rgba8 = vk::Format::eR8G8B8A8Unorm;
        constexpr auto rgba32 = vk::Format::eR32G32B32A32Sfloat;
        constexpr vk::ImageSubresourceRange color(vk::ImageAspectFlagBits::eColor, 0, 1, 0, 1);
        constexpr auto hostMemory = vk::MemoryPropertyFlagBits::eHostVisible | vk::MemoryPropertyFlagBits::eHostCoherent;

        struct Device
        {
            raii::Context context;
            raii::Instance instance{nullptr};
            raii::PhysicalDevice physical{nullptr};
            raii::Device device{nullptr};
            raii::Queue queue{nullptr};
            vk::PhysicalDeviceLimits limits;
            vk::PhysicalDeviceFeatures features;
            uint32_t family = 0;
            std::mutex submit;

            explicit Device(PFN_vkGetInstanceProcAddr getProc) : context(getProc)
            {
                vk::ApplicationInfo app("NanoVideo", 1, nullptr, 0, VK_API_VERSION_1_1);
                instance = context.createInstance(vk::InstanceCreateInfo({}, &app));
                auto flags = vk::QueueFlagBits::eGraphics | vk::QueueFlagBits::eCompute;
                for (auto& candidate : instance.enumeratePhysicalDevices())
                {
                    if (candidate.getProperties().apiVersion < VK_API_VERSION_1_1)
                    {
                        continue;
                    }
                    for (auto& properties : candidate.getQueueFamilyProperties())
                    {
                        if ((properties.queueFlags & flags) == flags)
                        {
                            physical = std::move(candidate);
                            float priority = 1;
                            vk::DeviceQueueCreateInfo queueInfo({}, family, 1, &priority);
                            vk::DeviceCreateInfo info({}, queueInfo);
                            limits = physical.getProperties().limits;
                            features.robustBufferAccess = physical.getFeatures().robustBufferAccess;
                            features.fullDrawIndexUint32 = physical.getFeatures().fullDrawIndexUint32;
                            info.setPEnabledFeatures(&features);
                            const char* subset = "VK_KHR_portability_subset";
                            for (auto& ext : physical.enumerateDeviceExtensionProperties())
                            {
                                if (!std::strcmp(ext.extensionName, subset))
                                {
                                    info.setPEnabledExtensionNames(subset);
                                }
                            }
                            device = physical.createDevice(info);
                            queue = device.getQueue(family, 0);
                            return;
                        }
                        ++family;
                    }
                    family = 0;
                }
                throw std::runtime_error("No Vulkan 1.1 device supports graphics and compute.");
            }

            raii::DeviceMemory allocate(vk::MemoryRequirements requirements, vk::MemoryPropertyFlags flags)
            {
                auto properties = physical.getMemoryProperties();
                for (uint32_t i = 0; i < properties.memoryTypeCount; ++i)
                {
                    if ((requirements.memoryTypeBits & (1u << i)) &&
                        (properties.memoryTypes[i].propertyFlags & flags) == flags)
                    {
                        return device.allocateMemory({requirements.size, i});
                    }
                }
                throw std::runtime_error("Vulkan memory type unavailable.");
            }
        };

        std::shared_ptr<Device> getDevice(PFN_vkGetInstanceProcAddr proc)
        {
            static std::mutex lock;
            static std::map<PFN_vkGetInstanceProcAddr, std::weak_ptr<Device>> devices;
            std::lock_guard guard(lock);
            auto& item = devices[proc];
            auto result = item.lock();
            if (!result)
            {
                result = std::make_shared<Device>(proc);
                item = result;
            }
            return result;
        }

        struct Buffer
        {
            raii::DeviceMemory memory{nullptr};
            raii::Buffer buffer;
            void* mapped = nullptr;
            size_t capacity;

            Buffer(Device& gpu, size_t size, vk::BufferUsageFlags flags, bool host = true)
                : buffer(gpu.device.createBuffer({{}, size, flags})), capacity(size)
            {
                memory = gpu.allocate(buffer.getMemoryRequirements(), host ? hostMemory : vk::MemoryPropertyFlagBits::eDeviceLocal);
                buffer.bindMemory(*memory, 0);
                if (host)
                {
                    mapped = memory.mapMemory(0, size);
                }
            }

            ~Buffer()
            {
                if (mapped)
                {
                    memory.unmapMemory();
                }
            }
        };

        struct Grid
        {
            struct Vertex
            {
                float x, y, u, v;
            };
            Buffer vertices;
            Buffer indices;
            uint32_t indexCount;

            Grid(Device& device, uint32_t columns, uint32_t rows)
                : vertices(device, size_t(columns + 1) * (rows + 1) * sizeof(Vertex), vk::BufferUsageFlagBits::eVertexBuffer),
                  indices(device, size_t(columns) * rows * 6 * sizeof(uint32_t), vk::BufferUsageFlagBits::eIndexBuffer),
                  indexCount(columns * rows * 6)
            {
                auto* vertex = static_cast<Vertex*>(vertices.mapped);
                auto* index = static_cast<uint32_t*>(indices.mapped);
                for (uint32_t row = 0; row <= rows; ++row)
                {
                    const float v = float(row) / rows;
                    for (uint32_t column = 0; column <= columns; ++column)
                    {
                        const float u = float(column) / columns;
                        *vertex++ = {2 * u - 1, 1 - 2 * v, u, v};
                        if (column < columns && row < rows)
                        {
                            const auto top = row * (columns + 1) + column;
                            const auto bottom = top + columns + 1;
                            for (auto value : {top, top + 1, bottom, bottom, top + 1, bottom + 1})
                            {
                                *index++ = value;
                            }
                        }
                    }
                }
            }

            void draw(const raii::CommandBuffer& cmd, uint32_t instances) const
            {
                cmd.bindVertexBuffers(0, *vertices.buffer, vk::DeviceSize{0});
                cmd.bindIndexBuffer(*indices.buffer, 0, vk::IndexType::eUint32);
                cmd.drawIndexed(indexCount, instances, 0, 0, 0);
            }
        };

        struct Texture
        {
            raii::DeviceMemory memory{nullptr};
            raii::Image image;
            raii::ImageView view{nullptr};
            vk::Extent3D extent;
            vk::Format format;
            size_t size;
            std::unique_ptr<Buffer> staging;
            uint64_t version = 0;

            Texture(Device& gpu, uint32_t width, uint32_t height, vk::Format type, vk::ImageUsageFlags usage, bool input = false)
                : image(gpu.device.createImage({{}, vk::ImageType::e2D, type, {width, height, 1}, 1, 1,
                      vk::SampleCountFlagBits::e1, vk::ImageTiling::eOptimal, usage})),
                  extent(width, height, 1), format(type), size(size_t(width) * height * (type == rgba8 ? 4 : 16))
            {
                if (input)
                {
                    staging = std::make_unique<Buffer>(gpu, size, vk::BufferUsageFlagBits::eTransferSrc);
                }
                memory = gpu.allocate(image.getMemoryRequirements(), vk::MemoryPropertyFlagBits::eDeviceLocal);
                image.bindMemory(*memory, 0);
                view = gpu.device.createImageView({{}, *image, vk::ImageViewType::e2D, format, {}, color});
            }

            vk::BufferImageCopy region() const
            {
                return {0, 0, 0, {vk::ImageAspectFlagBits::eColor, 0, 0, 1}, {}, extent};
            }

            void barrier(const raii::CommandBuffer& cmd, vk::ImageLayout from, vk::ImageLayout to,
                vk::PipelineStageFlags before, vk::PipelineStageFlags after, vk::AccessFlags src, vk::AccessFlags dst)
            {
                vk::ImageMemoryBarrier change(src, dst, from, to, VK_QUEUE_FAMILY_IGNORED, VK_QUEUE_FAMILY_IGNORED, *image, color);
                cmd.pipelineBarrier(before, after, {}, {}, {}, change);
            }

            void upload(const raii::CommandBuffer& cmd, const void* data)
            {
                if (!data)
                {
                    std::memset(staging->mapped, 0, size);
                }
                else if (data != staging->mapped)
                {
                    std::memcpy(staging->mapped, data, size);
                }
                barrier(cmd, vk::ImageLayout::eUndefined, vk::ImageLayout::eTransferDstOptimal,
                    vk::PipelineStageFlagBits::eTopOfPipe, vk::PipelineStageFlagBits::eTransfer, {},
                    vk::AccessFlagBits::eTransferWrite);
                cmd.copyBufferToImage(*staging->buffer, *image, vk::ImageLayout::eTransferDstOptimal, region());
                barrier(cmd, vk::ImageLayout::eTransferDstOptimal, vk::ImageLayout::eShaderReadOnlyOptimal,
                    vk::PipelineStageFlagBits::eTransfer, vk::PipelineStageFlagBits::eAllCommands,
                    vk::AccessFlagBits::eTransferWrite, vk::AccessFlagBits::eShaderRead);
            }
        };

        struct Resource
        {
            std::unique_ptr<Buffer> buffer;
            std::unique_ptr<Texture> texture;
            raii::Sampler sampler{nullptr};
            int sampling = -1;
        };
    }
}
