#pragma once
#include "vulkan_resources.h"
#ifdef _WIN32
#include "d3d_surface.h"
#include <cstdlib>
#endif

namespace nv
{
    namespace
    {
        // Only sessions on the same adapter can lend a texture. A borrowed handle
        // remains owned by the media/Skia caller through submission and fence wait.
        uint64_t graphicsAdapter(void* graphics)
        {
#ifdef _WIN32
            return adapterId(static_cast<ID3D11Device*>(graphics));
#elif defined(__APPLE__)
            return reinterpret_cast<uint64_t>(graphics);
#else
            return 0;
#endif
        }

        struct SharedTexture
        {
            raii::DeviceMemory memory{nullptr};
            raii::Image image{nullptr};
            raii::ImageView view{nullptr};
            vk::Extent3D extent;
            vk::Format format;
            uint32_t family;
            void* handle;
#ifdef _WIN32
            // Imported storage, view and framebuffer must all live until the batch fence.
            raii::Framebuffer framebuffer{nullptr};
            bool renderable = false;
#endif

            SharedTexture(Device& gpu, void* graphics, void* texture, uint32_t width, uint32_t height,
                vk::Format type, bool output, [[maybe_unused]] bool attachment = false)
                : extent(width, height, 1), format(type), family(gpu.family), handle(texture)
            {
                const auto usage = output ? vk::ImageUsageFlagBits::eTransferDst : vk::ImageUsageFlagBits::eSampled;
                vk::ImageCreateInfo create({}, vk::ImageType::e2D, type, extent, 1, 1,
                    vk::SampleCountFlagBits::e1, vk::ImageTiling::eOptimal, usage);
#if defined(__APPLE__)
                // Metal textures are already backed by memory. Binding a separate allocation
                // would disconnect the imported object from the producer's pixels.
                VkImportMetalTextureInfoEXT metal{VK_STRUCTURE_TYPE_IMPORT_METAL_TEXTURE_INFO_EXT, nullptr,
                    VK_IMAGE_ASPECT_COLOR_BIT, texture};
                create.pNext = &metal;
                image = gpu.device.createImage(create);
#elif defined(_WIN32)
                auto* source = static_cast<ID3D11Texture2D*>(texture);
                D3D11_TEXTURE2D_DESC desc{};
                source->GetDesc(&desc);
                const auto expected = type == rgba32 ? DXGI_FORMAT_R32G32B32A32_FLOAT :
                    type == rgba8 ? DXGI_FORMAT_R8G8B8A8_UNORM : DXGI_FORMAT_B8G8R8A8_UNORM;
                ID3D11Device* owner = nullptr;
                source->GetDevice(&owner);
                const bool same = owner == graphics;
                if (owner)
                {
                    owner->Release();
                }
                if (!same || desc.Format != expected || desc.Width != width || desc.Height != height ||
                    desc.ArraySize != 1 || desc.MipLevels != 1 || desc.SampleDesc.Count != 1 ||
                    !(desc.MiscFlags & D3D11_RESOURCE_MISC_SHARED) ||
                    (desc.MiscFlags & D3D11_RESOURCE_MISC_SHARED_KEYEDMUTEX))
                {
                    throw std::invalid_argument("Incompatible shared D3D11 texture.");
                }
                renderable = attachment && (desc.BindFlags & D3D11_BIND_RENDER_TARGET);
                if (renderable)
                {
                    create.usage |= vk::ImageUsageFlagBits::eColorAttachment;
                }
                const bool nt = (desc.MiscFlags & D3D11_RESOURCE_MISC_SHARED_NTHANDLE) != 0;
                HANDLE shared = textureHandle(source, nt);
                if (!shared)
                {
                    throw std::invalid_argument("D3D11 texture does not expose a shared handle.");
                }

                const auto kind = nt ? vk::ExternalMemoryHandleTypeFlagBits::eD3D11Texture :
                    vk::ExternalMemoryHandleTypeFlagBits::eD3D11TextureKmt;
                const auto nativeKind = static_cast<VkExternalMemoryHandleTypeFlagBits>(kind);
                vk::PhysicalDeviceExternalImageFormatInfo externalFormat(kind);
                vk::PhysicalDeviceImageFormatInfo2 query(type, create.imageType, create.tiling, create.usage);
                query.pNext = &externalFormat;
                const auto support = gpu.physical.getImageFormatProperties2<vk::ImageFormatProperties2,
                    vk::ExternalImageFormatProperties>(query);
                const auto& caps = support.get<vk::ExternalImageFormatProperties>().externalMemoryProperties;
                if (!(caps.externalMemoryFeatures & vk::ExternalMemoryFeatureFlagBits::eImportable))
                {
                    throw std::invalid_argument("The Vulkan driver cannot import this D3D11 texture.");
                }
                vk::ExternalMemoryImageCreateInfo external(kind);
                create.pNext = &external;
                image = gpu.device.createImage(create);
                auto properties = reinterpret_cast<PFN_vkGetMemoryWin32HandlePropertiesKHR>(
                    gpu.device.getProcAddr("vkGetMemoryWin32HandlePropertiesKHR"));
                VkMemoryWin32HandlePropertiesKHR compatible{VK_STRUCTURE_TYPE_MEMORY_WIN32_HANDLE_PROPERTIES_KHR};
                if (!properties || properties(*gpu.device, nativeKind, shared, &compatible) != VK_SUCCESS)
                {
                    throw std::invalid_argument("Cannot query shared texture memory.");
                }
                const auto requirements = image.getMemoryRequirements();
                const auto bits = requirements.memoryTypeBits & compatible.memoryTypeBits;
                uint32_t index = 0;
                while (index < 32 && !(bits & (1u << index)))
                {
                    ++index;
                }
                if (index == 32)
                {
                    throw std::invalid_argument("No compatible D3D11 texture memory type.");
                }
                vk::MemoryDedicatedAllocateInfo dedicated(*image, {});
                VkImportMemoryWin32HandleInfoKHR import{VK_STRUCTURE_TYPE_IMPORT_MEMORY_WIN32_HANDLE_INFO_KHR,
                    &dedicated, nativeKind, shared, nullptr};
                memory = gpu.device.allocateMemory({requirements.size, index, &import});
                image.bindMemory(*memory, 0);
#else
                throw std::invalid_argument("Texture sharing is not available.");
#endif
                if (!output)
                {
                    view = gpu.device.createImageView({{}, *image, vk::ImageViewType::e2D, type, {}, color});
                }
            }

#ifdef _WIN32
            bool attach(Device& gpu, vk::RenderPass pass)
            {
                if (!renderable) { return false; }
                try
                {
                    view = gpu.device.createImageView({{}, *image, vk::ImageViewType::e2D, format, {}, color});
                    framebuffer = gpu.device.createFramebuffer({{}, pass, *view, extent.width, extent.height, 1});
                    return true;
                }
                catch (const vk::SystemError&)
                {
                    return false;
                }
            }

            void handoff(const raii::CommandBuffer& cmd, bool acquire) const
            {
                // The render pass clears the entire target. No old contents are needed on acquire.
                const auto stage = vk::PipelineStageFlagBits::eColorAttachmentOutput;
                const auto layout = vk::ImageLayout::eColorAttachmentOptimal;
                const auto access = vk::AccessFlagBits::eColorAttachmentWrite;
                if (acquire)
                {
                    vk::ImageMemoryBarrier barrier({}, access, vk::ImageLayout::eUndefined, layout,
                        VK_QUEUE_FAMILY_EXTERNAL, family, *image, color);
                    cmd.pipelineBarrier(vk::PipelineStageFlagBits::eTopOfPipe, stage, {}, {}, {}, barrier);
                }
                else
                {
                    vk::ImageMemoryBarrier barrier(access, {}, layout, vk::ImageLayout::eGeneral,
                        family, VK_QUEUE_FAMILY_EXTERNAL, *image, color);
                    cmd.pipelineBarrier(stage, vk::PipelineStageFlagBits::eBottomOfPipe, {}, {}, {}, barrier);
                }
            }
#endif

            void transfer(const raii::CommandBuffer& cmd, bool output, bool acquire) const
            {
                const auto access = output ? vk::AccessFlagBits::eTransferWrite : vk::AccessFlagBits::eShaderRead;
                const auto layout = output ? vk::ImageLayout::eTransferDstOptimal : vk::ImageLayout::eShaderReadOnlyOptimal;
                const auto stage = output ? vk::PipelineStageFlagBits::eTransfer : vk::PipelineStageFlagBits::eAllCommands;
#ifdef _WIN32
                const auto external = VK_QUEUE_FAMILY_EXTERNAL;
                const auto local = family;
#else
                const auto external = VK_QUEUE_FAMILY_IGNORED;
                const auto local = VK_QUEUE_FAMILY_IGNORED;
#endif
                if (acquire)
                {
                    vk::ImageMemoryBarrier barrier({}, access, output ? vk::ImageLayout::eUndefined : vk::ImageLayout::eGeneral,
                        layout, external, local, *image, color);
                    cmd.pipelineBarrier(vk::PipelineStageFlagBits::eTopOfPipe, stage, {}, {}, {}, barrier);
                }
                else
                {
                    vk::ImageMemoryBarrier barrier(access, {}, layout, vk::ImageLayout::eGeneral,
                        local, external, *image, color);
                    cmd.pipelineBarrier(stage, vk::PipelineStageFlagBits::eBottomOfPipe, {}, {}, {}, barrier);
                }
            }
        };

        struct SharedBindings
        {
            std::map<std::string, SharedTexture*> inputs;
            std::vector<std::unique_ptr<SharedTexture>> textures;
            std::unique_ptr<SharedTexture> output;

            void bind(Device& gpu, void* graphics, const char* name, void* texture, uint32_t width, uint32_t height,
                vk::Format format)
            {
                if (!*name)
                {
#ifdef _WIN32
                    const auto* mode = std::getenv("NANOVIDEO_D3D11_DIRECT_OUTPUT");
                    if (!mode || std::strcmp(mode, "0") != 0)
                    {
                        try
                        {
                            output = std::make_unique<SharedTexture>(gpu, graphics, texture, width, height, format, true, true);
                            return;
                        }
                        catch (const vk::SystemError&) {}
                        catch (const std::invalid_argument&) {}
                        // Some drivers only support the original transfer-destination usage.
                    }
#endif
                    output = std::make_unique<SharedTexture>(gpu, graphics, texture, width, height, format, true);
                    return;
                }
                for (const auto& image : textures)
                {
                    if (image->handle == texture)
                    {
                        inputs.emplace(name, image.get());
                        return;
                    }
                }
                textures.push_back(std::make_unique<SharedTexture>(gpu, graphics, texture, width, height, format, false));
                inputs.emplace(name, textures.back().get());
            }
        };
    }
}
