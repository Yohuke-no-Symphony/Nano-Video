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
            void* mapped;
            size_t capacity;

            Buffer(Device& gpu, size_t size, vk::BufferUsageFlags flags)
                : buffer(gpu.device.createBuffer({{}, size, flags})), capacity(size)
            {
                memory = gpu.allocate(buffer.getMemoryRequirements(), hostMemory);
                buffer.bindMemory(*memory, 0);
                mapped = memory.mapMemory(0, size);
            }

            ~Buffer()
            {
                memory.unmapMemory();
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
            Buffer staging;

            Texture(Device& gpu, uint32_t width, uint32_t height, vk::Format type, vk::ImageUsageFlags usage, bool input = false)
                : image(gpu.device.createImage({{}, vk::ImageType::e2D, type, {width, height, 1}, 1, 1,
                      vk::SampleCountFlagBits::e1, vk::ImageTiling::eOptimal, usage})),
                  extent(width, height, 1), format(type), size(size_t(width) * height * (type == rgba8 ? 4 : 16)),
                  staging(gpu, size, input ? vk::BufferUsageFlagBits::eTransferSrc : vk::BufferUsageFlagBits::eTransferDst)
            {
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
                if (data)
                {
                    std::memcpy(staging.mapped, data, size);
                }
                else
                {
                    std::memset(staging.mapped, 0, size);
                }
                barrier(cmd, vk::ImageLayout::eUndefined, vk::ImageLayout::eTransferDstOptimal,
                    vk::PipelineStageFlagBits::eTopOfPipe, vk::PipelineStageFlagBits::eTransfer, {},
                    vk::AccessFlagBits::eTransferWrite);
                cmd.copyBufferToImage(*staging.buffer, *image, vk::ImageLayout::eTransferDstOptimal, region());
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

    struct Pipeline
    {
        std::shared_ptr<Device> gpu;
        bool compute;
        vk::Format targetFormat;
        raii::CommandPool pool;
        raii::CommandBuffer cmd{nullptr};
        raii::DescriptorSetLayout layout{nullptr};
        raii::DescriptorPool descriptors{nullptr};
        raii::DescriptorSet set{nullptr};
        raii::PipelineLayout pipelineLayout{nullptr};
        raii::RenderPass renderPass{nullptr};
        raii::Pipeline pipeline{nullptr};
        std::unique_ptr<Texture> target;
        raii::Framebuffer framebuffer{nullptr};
        std::vector<Resource> resources;

        Pipeline(PFN_vkGetInstanceProcAddr proc, const Effect& effect)
            : gpu(getDevice(proc)), compute(effect.stages.front().kind == VK_SHADER_STAGE_COMPUTE_BIT),
              targetFormat(compute || effect.highPrecision ? rgba32 : rgba8),
              pool(gpu->device.createCommandPool({vk::CommandPoolCreateFlagBits::eResetCommandBuffer, gpu->family})),
              resources(effect.bindings.size())
        {
            auto& device = gpu->device;
            const auto& limits = gpu->limits;
            if (compute && (effect.groupX > limits.maxComputeWorkGroupSize[0] || effect.groupY > limits.maxComputeWorkGroupSize[1] ||
                uint64_t(effect.groupX) * effect.groupY > limits.maxComputeWorkGroupInvocations))
            {
                throw std::runtime_error("CS numthreads exceeds Vulkan device limits.");
            }
            auto outputFeature = compute ? vk::FormatFeatureFlagBits::eStorageImage : vk::FormatFeatureFlagBits::eColorAttachment;
            if (!(gpu->physical.getFormatProperties(targetFormat).optimalTilingFeatures & outputFeature))
            {
                throw std::runtime_error("The device cannot store the requested render target format.");
            }
            cmd = std::move(device.allocateCommandBuffers({*pool, vk::CommandBufferLevel::ePrimary, 1}).front());
            std::vector<vk::DescriptorSetLayoutBinding> entries;
            std::map<vk::DescriptorType, uint32_t> counts;
            std::map<VkShaderStageFlagBits, std::map<vk::DescriptorType, uint32_t>> stageCounts;
            std::map<VkShaderStageFlagBits, uint32_t> resourcesPerStage;
            for (const auto& binding : effect.bindings)
            {
                auto type = static_cast<vk::DescriptorType>(binding.kind);
                auto checkCount = [&](uint32_t perStage, uint32_t perSet)
                {
                    if (++stageCounts[binding.stage][type] > perStage || ++counts[type] > perSet ||
                        ++resourcesPerStage[binding.stage] > limits.maxPerStageResources)
                    {
                        throw std::runtime_error("Vulkan descriptor count exceeds device limits: " + binding.name);
                    }
                };
                switch (type)
                {
                    case vk::DescriptorType::eUniformBuffer:
                        checkCount(limits.maxPerStageDescriptorUniformBuffers, limits.maxDescriptorSetUniformBuffers);
                        break;
                    case vk::DescriptorType::eStorageBuffer:
                        checkCount(limits.maxPerStageDescriptorStorageBuffers, limits.maxDescriptorSetStorageBuffers);
                        break;
                    case vk::DescriptorType::eSampledImage:
                        checkCount(limits.maxPerStageDescriptorSampledImages, limits.maxDescriptorSetSampledImages);
                        break;
                    case vk::DescriptorType::eStorageImage:
                        checkCount(limits.maxPerStageDescriptorStorageImages, limits.maxDescriptorSetStorageImages);
                        break;
                    case vk::DescriptorType::eSampler:
                        checkCount(limits.maxPerStageDescriptorSamplers, limits.maxDescriptorSetSamplers);
                        break;
                    default:
                        throw std::runtime_error("Unsupported Vulkan descriptor: " + binding.name);
                }
                entries.emplace_back(static_cast<uint32_t>(entries.size()), type, 1, static_cast<vk::ShaderStageFlagBits>(binding.stage));
            }
            layout = device.createDescriptorSetLayout({{}, entries});
            pipelineLayout = device.createPipelineLayout({{}, *layout});
            if (!entries.empty())
            {
                std::vector<vk::DescriptorPoolSize> sizes;
                for (auto [type, count] : counts)
                {
                    sizes.emplace_back(type, count);
                }
                descriptors = device.createDescriptorPool({vk::DescriptorPoolCreateFlagBits::eFreeDescriptorSet, 1, sizes});
                set = std::move(device.allocateDescriptorSets({*descriptors, *layout}).front());
            }
            std::vector<raii::ShaderModule> modules;
            std::vector<vk::PipelineShaderStageCreateInfo> stages;
            for (const auto& stage : effect.stages)
            {
                modules.push_back(device.createShaderModule({{}, stage.code}));
                stages.emplace_back(vk::PipelineShaderStageCreateFlags{}, static_cast<vk::ShaderStageFlagBits>(stage.kind),
                    *modules.back(), stage.entry.c_str());
            }
            if (compute)
            {
                pipeline = device.createComputePipeline(nullptr, {{}, stages.front(), *pipelineLayout});
                return;
            }

            vk::AttachmentDescription attachment({}, targetFormat, vk::SampleCountFlagBits::e1, vk::AttachmentLoadOp::eClear,
                vk::AttachmentStoreOp::eStore, vk::AttachmentLoadOp::eDontCare, vk::AttachmentStoreOp::eDontCare,
                vk::ImageLayout::eUndefined, vk::ImageLayout::eColorAttachmentOptimal);
            vk::AttachmentReference reference(0, vk::ImageLayout::eColorAttachmentOptimal);
            vk::SubpassDescription subpass({}, vk::PipelineBindPoint::eGraphics, {}, reference);
            renderPass = device.createRenderPass({{}, attachment, subpass});
            vk::PipelineVertexInputStateCreateInfo vertex;
            vk::PipelineInputAssemblyStateCreateInfo assembly({}, vk::PrimitiveTopology::eTriangleList);
            vk::PipelineViewportStateCreateInfo viewport({}, 1, nullptr, 1, nullptr);
            vk::PipelineRasterizationStateCreateInfo raster({}, false, false, vk::PolygonMode::eFill,
                vk::CullModeFlagBits::eNone, vk::FrontFace::eCounterClockwise, false, 0, 0, 0, 1);
            vk::PipelineMultisampleStateCreateInfo multisample;
            vk::PipelineColorBlendAttachmentState blend;
            blend.colorWriteMask = vk::ColorComponentFlagBits::eR | vk::ColorComponentFlagBits::eG |
                vk::ColorComponentFlagBits::eB | vk::ColorComponentFlagBits::eA;
            vk::PipelineColorBlendStateCreateInfo colorBlend({}, false, vk::LogicOp::eCopy, blend);
            std::array states{vk::DynamicState::eViewport, vk::DynamicState::eScissor};
            vk::PipelineDynamicStateCreateInfo dynamic({}, states);
            pipeline = device.createGraphicsPipeline(nullptr, {{}, stages, &vertex, &assembly, nullptr, &viewport,
                &raster, &multisample, nullptr, &colorBlend, &dynamic, *pipelineLayout, *renderPass});
        }

        void bind(uint32_t index, const Binding& binding)
        {
            auto& device = gpu->device;
            auto& resource = resources[index];
            vk::WriteDescriptorSet write(*set, index, 0, 1, static_cast<vk::DescriptorType>(binding.kind));
            vk::DescriptorImageInfo image;
            vk::DescriptorBufferInfo uniform;
            if (binding.kind == VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER || binding.kind == VK_DESCRIPTOR_TYPE_STORAGE_BUFFER)
            {
                bool storage = binding.kind == VK_DESCRIPTOR_TYPE_STORAGE_BUFFER;
                size_t size = binding.constants.size() * sizeof(uint32_t);
                if (storage && !gpu->features.robustBufferAccess)
                {
                    throw std::runtime_error("StructuredBuffer requires Vulkan robustBufferAccess.");
                }
                if (!size || size > (storage ? gpu->limits.maxStorageBufferRange : gpu->limits.maxUniformBufferRange))
                {
                    throw std::runtime_error("Invalid Vulkan buffer range: " + binding.name);
                }
                if (!resource.buffer || resource.buffer->capacity < size)
                {
                    auto usage = storage ? vk::BufferUsageFlagBits::eStorageBuffer : vk::BufferUsageFlagBits::eUniformBuffer;
                    resource.buffer = std::make_unique<Buffer>(*gpu, size, usage);
                }
                std::memcpy(resource.buffer->mapped, binding.constants.data(), size);
                uniform = vk::DescriptorBufferInfo(*resource.buffer->buffer, 0, size);
                write.setBufferInfo(uniform);
            }
            else if (binding.kind == VK_DESCRIPTOR_TYPE_SAMPLED_IMAGE)
            {
                if (!binding.width || !binding.height ||
                    std::max(binding.width, binding.height) > gpu->limits.maxImageDimension2D)
                {
                    throw std::runtime_error("Invalid Vulkan texture dimensions: " + binding.name);
                }
                auto format = binding.floating ? rgba32 : rgba8;
                auto& texture = resource.texture;
                if (!texture || texture->extent.width != binding.width || texture->extent.height != binding.height ||
                    texture->format != format)
                {
                    if (!(gpu->physical.getFormatProperties(format).optimalTilingFeatures & vk::FormatFeatureFlagBits::eSampledImage))
                    {
                        throw std::runtime_error("Unsupported Vulkan texture format: " + binding.name);
                    }
                    texture = std::make_unique<Texture>(*gpu, binding.width, binding.height, format,
                        vk::ImageUsageFlagBits::eTransferDst | vk::ImageUsageFlagBits::eSampled, true);
                }
                texture->upload(cmd, binding.pixels);
                image = vk::DescriptorImageInfo({}, *texture->view, vk::ImageLayout::eShaderReadOnlyOptimal);
                write.setImageInfo(image);
            }
            else if (binding.kind == VK_DESCRIPTOR_TYPE_SAMPLER)
            {
                if (binding.sampler != resource.sampling)
                {
                    auto filter = binding.sampler & 1 ? vk::Filter::eNearest : vk::Filter::eLinear;
                    auto mode = binding.sampler & 4 ? vk::SamplerAddressMode::eMirroredRepeat :
                        binding.sampler & 2 ? vk::SamplerAddressMode::eRepeat : vk::SamplerAddressMode::eClampToEdge;
                    resource.sampler = device.createSampler({{}, filter, filter, vk::SamplerMipmapMode::eNearest, mode, mode, mode});
                    resource.sampling = binding.sampler;
                }
                image.sampler = *resource.sampler;
                write.setImageInfo(image);
            }
            else
            {
                image = vk::DescriptorImageInfo({}, *target->view, vk::ImageLayout::eGeneral);
                write.setImageInfo(image);
            }
            device.updateDescriptorSets(write, {});
        }

        void draw(const Effect& effect, uint32_t width, uint32_t height, void* pixels)
        {
            auto& device = gpu->device;
            const auto& limits = gpu->limits;
            if (!pixels || !width || !height || std::max(width, height) > limits.maxImageDimension2D ||
                (!compute && (width > limits.maxFramebufferWidth || height > limits.maxFramebufferHeight)) ||
                (compute && ((width - 1) / effect.groupX >= limits.maxComputeWorkGroupCount[0] ||
                             (height - 1) / effect.groupY >= limits.maxComputeWorkGroupCount[1])))
            {
                throw std::runtime_error("Invalid Vulkan output dimensions.");
            }
            if (!target || target->extent.width != width || target->extent.height != height)
            {
                framebuffer = nullptr;
                // A failed resize must leave no cached framebuffer or texture with inconsistent dimensions.
                target.reset();
                auto next = std::make_unique<Texture>(*gpu, width, height, targetFormat,
                    vk::ImageUsageFlagBits::eTransferSrc | (compute ? vk::ImageUsageFlagBits::eStorage | vk::ImageUsageFlagBits::eTransferDst :
                    vk::ImageUsageFlagBits::eColorAttachment));
                if (!compute)
                {
                    framebuffer = device.createFramebuffer({{}, *renderPass, *next->view, width, height, 1});
                }
                target = std::move(next);
            }

            cmd.reset();
            cmd.begin({vk::CommandBufferUsageFlagBits::eOneTimeSubmit});
            for (uint32_t i = 0; i < effect.bindings.size(); ++i)
            {
                bind(i, effect.bindings[i]);
            }
            auto point = compute ? vk::PipelineBindPoint::eCompute : vk::PipelineBindPoint::eGraphics;
            cmd.bindPipeline(point, *pipeline);
            if (!effect.bindings.empty())
            {
                cmd.bindDescriptorSets(point, *pipelineLayout, 0, *set, {});
            }
            if (compute)
            {
                target->barrier(cmd, vk::ImageLayout::eUndefined, vk::ImageLayout::eTransferDstOptimal,
                    vk::PipelineStageFlagBits::eTopOfPipe, vk::PipelineStageFlagBits::eTransfer,
                    {}, vk::AccessFlagBits::eTransferWrite);
                cmd.clearColorImage(*target->image, vk::ImageLayout::eTransferDstOptimal,
                    vk::ClearColorValue(std::array{0.f, 0.f, 0.f, 0.f}), color);
                target->barrier(cmd, vk::ImageLayout::eTransferDstOptimal, vk::ImageLayout::eGeneral,
                    vk::PipelineStageFlagBits::eTransfer, vk::PipelineStageFlagBits::eComputeShader,
                    vk::AccessFlagBits::eTransferWrite, vk::AccessFlagBits::eShaderWrite);
                cmd.dispatch((width + effect.groupX - 1) / effect.groupX, (height + effect.groupY - 1) / effect.groupY, 1);
                target->barrier(cmd, vk::ImageLayout::eGeneral, vk::ImageLayout::eTransferSrcOptimal,
                    vk::PipelineStageFlagBits::eComputeShader, vk::PipelineStageFlagBits::eTransfer,
                    vk::AccessFlagBits::eShaderWrite, vk::AccessFlagBits::eTransferRead);
            }
            else
            {
                vk::Rect2D rect({0, 0}, {width, height});
                vk::ClearValue clear(vk::ClearColorValue(std::array{0.f, 0.f, 0.f, 0.f}));
                cmd.beginRenderPass({*renderPass, *framebuffer, rect, clear}, vk::SubpassContents::eInline);
                // Direct3D clip space has Y up. The framebuffer and SV_Position use a top-left origin.
                vk::Viewport viewport(0, float(height), float(width), -float(height), 0, 1);
                cmd.setViewport(0, viewport);
                cmd.setScissor(0, rect);
                cmd.draw(3, 1, 0, 0);
                cmd.endRenderPass();
                target->barrier(cmd, vk::ImageLayout::eColorAttachmentOptimal, vk::ImageLayout::eTransferSrcOptimal,
                    vk::PipelineStageFlagBits::eColorAttachmentOutput, vk::PipelineStageFlagBits::eTransfer,
                    vk::AccessFlagBits::eColorAttachmentWrite, vk::AccessFlagBits::eTransferRead);
            }
            cmd.copyImageToBuffer(*target->image, vk::ImageLayout::eTransferSrcOptimal, *target->staging.buffer, target->region());
            cmd.end();

            auto fence = device.createFence({});
            vk::SubmitInfo submit({}, {}, *cmd);
            {
                std::lock_guard lock(gpu->submit);
                gpu->queue.submit(submit, *fence);
            }
            if (device.waitForFences(*fence, true, UINT64_MAX) != vk::Result::eSuccess)
            {
                throw std::runtime_error("Vulkan offscreen render did not complete.");
            }
            std::memcpy(pixels, target->staging.mapped, target->size);
        }
    };
}

NV_API int nv_hlsl_draw(nv::Effect* effect, PFN_vkGetInstanceProcAddr proc, uint32_t width, uint32_t height, void* output)
{
    return nv::checked(effect, [&]
    {
        if (!proc || effect->stages.empty())
        {
            throw std::invalid_argument("Missing Vulkan driver or HLSL program.");
        }
        if (!effect->pipeline)
        {
            effect->pipeline = std::make_shared<nv::Pipeline>(proc, *effect);
        }
        effect->pipeline->draw(*effect, width, height, output);
    });
}

NV_API void nv_hlsl_reset(nv::Effect* effect)
{
    effect->pipeline.reset();
}
