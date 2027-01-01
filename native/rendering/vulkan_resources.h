#pragma once
// The Vulkan driver is local to this context. Do not set VK_ICD_FILENAMES or alter Skia's device.
#define VULKAN_HPP_ENABLE_DYNAMIC_LOADER_TOOL 0
#define VK_NO_PROTOTYPES
#include <vulkan/vulkan_raii.hpp>
#include "effect.h"
#include <map>
#if defined(__APPLE__)
#include <vulkan/vulkan_metal.h>
#elif defined(_WIN32)
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <d3d11.h>
#include <dxgi1_2.h>
#include <vulkan/vulkan_win32.h>
#ifdef MemoryBarrier
#undef MemoryBarrier
#endif
#endif


namespace nv
{
    namespace raii = vk::raii;
    namespace
    {
        constexpr auto rgba8 = vk::Format::eR8G8B8A8Unorm;
        constexpr auto rgba32 = vk::Format::eR32G32B32A32Sfloat;
        constexpr vk::ImageSubresourceRange color(vk::ImageAspectFlagBits::eColor, 0, 1, 0, 1);
        constexpr auto hostMemory = vk::MemoryPropertyFlagBits::eHostVisible | vk::MemoryPropertyFlagBits::eHostCoherent;

#ifdef _WIN32
        uint64_t adapterId(ID3D11Device* graphics)
        {
            IDXGIDevice* device = nullptr;
            if (FAILED(graphics->QueryInterface(__uuidof(IDXGIDevice), reinterpret_cast<void**>(&device))))
            {
                return 0;
            }
            IDXGIAdapter* adapter = nullptr;
            const auto result = device->GetAdapter(&adapter);
            device->Release();
            if (FAILED(result))
            {
                return 0;
            }
            DXGI_ADAPTER_DESC desc{};
            const auto status = adapter->GetDesc(&desc);
            adapter->Release();
            uint64_t id = 0;
            if (SUCCEEDED(status))
            {
                std::memcpy(&id, &desc.AdapterLuid, sizeof(id));
            }
            return id;
        }
#endif

        struct Device
        {
            PFN_vkGetInstanceProcAddr driver;
            raii::Context context;
            raii::Instance instance{nullptr};
            raii::PhysicalDevice physical{nullptr};
            raii::Device device{nullptr};
            raii::Queue queue{nullptr};
            vk::PhysicalDeviceLimits limits;
            vk::PhysicalDeviceFeatures features;
            uint32_t family = 0;
            std::mutex submit;
            uint64_t adapter = 0;

            explicit Device(PFN_vkGetInstanceProcAddr getProc, uint64_t requested) : driver(getProc), context(getProc)
            {
                vk::ApplicationInfo app("NanoVideo", 1, nullptr, 0, VK_API_VERSION_1_1);
                vk::InstanceCreateInfo create({}, &app);
#if defined(__APPLE__)
                // Metal argument buffers can retain stale texture references when a long history
                // replay is followed by a different set of imported images. Bind resources directly
                // in this MoltenVK instance without changing the host's environment or Skia device.
                const VkBool32 useArgumentBuffers = VK_FALSE;
                const VkLayerSettingEXT setting{"MoltenVK", "MVK_CONFIG_USE_METAL_ARGUMENT_BUFFERS",
                    VK_LAYER_SETTING_TYPE_BOOL32_EXT, 1, &useArgumentBuffers};
                const VkLayerSettingsCreateInfoEXT settings{VK_STRUCTURE_TYPE_LAYER_SETTINGS_CREATE_INFO_EXT,
                    nullptr, 1, &setting};
                VkExportMetalObjectCreateInfoEXT request{VK_STRUCTURE_TYPE_EXPORT_METAL_OBJECT_CREATE_INFO_EXT,
                    nullptr, VK_EXPORT_METAL_OBJECT_TYPE_METAL_DEVICE_BIT_EXT};
                const char* layerSettings = VK_EXT_LAYER_SETTINGS_EXTENSION_NAME;
                // Do not send Metal-only structures to the software Vulkan driver.
                for (const auto& ext : context.enumerateInstanceExtensionProperties())
                {
                    if (!std::strcmp(ext.extensionName, "VK_MVK_moltenvk"))
                    {
                        create.pNext = &request;
                    }
                    if (!std::strcmp(ext.extensionName, layerSettings))
                    {
                        request.pNext = &settings;
                        create.enabledExtensionCount = 1;
                        create.ppEnabledExtensionNames = &layerSettings;
                    }
                }
#endif
                instance = context.createInstance(create);
                auto flags = vk::QueueFlagBits::eGraphics | vk::QueueFlagBits::eCompute;
                for (auto& candidate : instance.enumeratePhysicalDevices())
                {
                    if (candidate.getProperties().apiVersion < VK_API_VERSION_1_1)
                    {
                        continue;
                    }
#ifdef _WIN32
                    uint64_t luid = 0;
                    const auto properties2 = candidate.getProperties2<vk::PhysicalDeviceProperties2, vk::PhysicalDeviceIDProperties>();
                    const auto& ids = properties2.get<vk::PhysicalDeviceIDProperties>();
                    if (ids.deviceLUIDValid)
                    {
                        std::memcpy(&luid, ids.deviceLUID.data(), sizeof(luid));
                    }
                    if (requested && requested != luid)
                    {
                        continue;
                    }
#endif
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
                            std::vector<const char*> extensions;
                            for (auto& ext : physical.enumerateDeviceExtensionProperties())
                            {
                                if (!std::strcmp(ext.extensionName, subset))
                                {
                                    extensions.push_back(subset);
                                }
#if defined(__APPLE__)
                                if (!std::strcmp(ext.extensionName, VK_EXT_METAL_OBJECTS_EXTENSION_NAME))
                                {
                                    extensions.push_back(VK_EXT_METAL_OBJECTS_EXTENSION_NAME);
                                }
#elif defined(_WIN32)
                                if (!std::strcmp(ext.extensionName, VK_KHR_EXTERNAL_MEMORY_WIN32_EXTENSION_NAME))
                                {
                                    extensions.push_back(VK_KHR_EXTERNAL_MEMORY_WIN32_EXTENSION_NAME);
                                    adapter = luid;
                                }
#endif
                            }
                            info.setPEnabledExtensionNames(extensions);
                            device = physical.createDevice(info);
                            queue = device.getQueue(family, 0);
#if defined(__APPLE__)
                            auto exportObjects = reinterpret_cast<PFN_vkExportMetalObjectsEXT>(device.getProcAddr("vkExportMetalObjectsEXT"));
                            if (create.pNext && exportObjects)
                            {
                                VkExportMetalDeviceInfoEXT metal{VK_STRUCTURE_TYPE_EXPORT_METAL_DEVICE_INFO_EXT};
                                VkExportMetalObjectsInfoEXT objects{VK_STRUCTURE_TYPE_EXPORT_METAL_OBJECTS_INFO_EXT, &metal};
                                exportObjects(*device, &objects);
                                adapter = reinterpret_cast<uint64_t>(metal.mtlDevice);
                            }
#endif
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

        std::shared_ptr<Device> getDevice(PFN_vkGetInstanceProcAddr proc, uint64_t adapter = 0)
        {
            static std::mutex lock;
            static std::map<std::pair<PFN_vkGetInstanceProcAddr, uint64_t>, std::weak_ptr<Device>> devices;
            std::lock_guard guard(lock);
            auto& item = devices[{proc, adapter}];
            auto result = item.lock();
            if (!result)
            {
                result = std::make_shared<Device>(proc, adapter);
                if (!adapter && result->adapter)
                {
                    // A compositor can initialize the same adapter before a regular
                    // pass. Reuse that logical device so history remains compatible.
                    auto& selected = devices[{proc, result->adapter}];
                    if (auto previous = selected.lock())
                    {
                        result = std::move(previous);
                    }
                    else
                    {
                        selected = result;
                    }
                }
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
