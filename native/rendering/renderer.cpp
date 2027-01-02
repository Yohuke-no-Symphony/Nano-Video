#include "history.h"
#ifdef _WIN32
#include <atomic>

namespace
{
    std::atomic<uint64_t> recordedPasses{}, sharedOutputs{}, terminalOutputs{}, directOutputs{};
}

NV_API void nv_d3d11_output_counts(uint64_t* passes, uint64_t* shared, uint64_t* terminal, uint64_t* direct)
{
    *passes = recordedPasses.load(std::memory_order_relaxed);
    *shared = sharedOutputs.load(std::memory_order_relaxed);
    *terminal = terminalOutputs.load(std::memory_order_relaxed);
    *direct = directOutputs.load(std::memory_order_relaxed);
}
#endif

namespace nv
{
    struct Pipeline
    {
        std::shared_ptr<Device> gpu;
        PFN_vkGetInstanceProcAddr driver;
        bool compute;
        bool producesImage;
        vk::Format targetFormat;
        raii::CommandPool pool;
        raii::CommandBuffer cmd{nullptr};
        raii::DescriptorSetLayout layout{nullptr};
        raii::DescriptorPool descriptors{nullptr};
        raii::DescriptorSet set{nullptr};
        raii::PipelineLayout pipelineLayout{nullptr};
        raii::RenderPass renderPass{nullptr};
        raii::Pipeline pipeline{nullptr};
        std::unique_ptr<Grid> grid;
        std::unique_ptr<Texture> target;
        std::shared_ptr<ReadbackPool> outputs;
        raii::Framebuffer framebuffer{nullptr};
        std::vector<Resource> resources;

        Pipeline(PFN_vkGetInstanceProcAddr proc, const Effect& effect, const std::shared_ptr<Device>& selected)
            : gpu(selected ? selected : getDevice(proc)), driver(proc), compute(effect.stages.front().kind == VK_SHADER_STAGE_COMPUTE_BIT),
              producesImage(!compute || std::any_of(effect.bindings.begin(), effect.bindings.end(),
                  [](const Binding& binding) { return binding.name == "outputLayer"; })),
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
            vk::VertexInputBindingDescription stream(0, sizeof(Grid::Vertex), vk::VertexInputRate::eVertex);
            std::vector<vk::VertexInputAttributeDescription> attributes;
            if (effect.meshColumns)
            {
                const auto maxIndex = uint64_t(effect.meshColumns + 1) * (effect.meshRows + 1) - 1;
                if (maxIndex > limits.maxDrawIndexedIndexValue)
                {
                    throw std::invalid_argument("Mesh exceeds Vulkan index limits.");
                }
                grid = std::make_unique<Grid>(*gpu, effect.meshColumns, effect.meshRows);
                for (auto [location, offset] : effect.attributes)
                {
                    attributes.emplace_back(location, 0, vk::Format::eR32G32Sfloat, offset);
                }
                vertex.setVertexBindingDescriptions(stream).setVertexAttributeDescriptions(attributes);
            }
            vk::PipelineInputAssemblyStateCreateInfo assembly({}, vk::PrimitiveTopology::eTriangleList);
            vk::PipelineViewportStateCreateInfo viewport({}, 1, nullptr, 1, nullptr);
            vk::PipelineRasterizationStateCreateInfo raster({}, false, false, vk::PolygonMode::eFill,
                vk::CullModeFlagBits::eNone, vk::FrontFace::eCounterClockwise, false, 0, 0, 0, 1);
            vk::PipelineMultisampleStateCreateInfo multisample;
            vk::PipelineColorBlendAttachmentState blend;
            if (effect.blendInstances)
            {
                blend.blendEnable = true;
                blend.srcColorBlendFactor = blend.srcAlphaBlendFactor = vk::BlendFactor::eOne;
                blend.dstColorBlendFactor = blend.dstAlphaBlendFactor = vk::BlendFactor::eOneMinusSrcAlpha;
            }
            blend.colorWriteMask = vk::ColorComponentFlagBits::eR | vk::ColorComponentFlagBits::eG |
                vk::ColorComponentFlagBits::eB | vk::ColorComponentFlagBits::eA;
            vk::PipelineColorBlendStateCreateInfo colorBlend({}, false, vk::LogicOp::eCopy, blend);
            std::array states{vk::DynamicState::eViewport, vk::DynamicState::eScissor};
            vk::PipelineDynamicStateCreateInfo dynamic({}, states);
            pipeline = device.createGraphicsPipeline(nullptr, {{}, stages, &vertex, &assembly, nullptr, &viewport,
                &raster, &multisample, nullptr, &colorBlend, &dynamic, *pipelineLayout, *renderPass});
        }

        void bind(uint32_t index, const Binding& binding, Batch& batch, uint32_t elementCount, const SharedBindings* shared)
        {
            auto& device = gpu->device;
            auto& resource = resources[index];
            vk::WriteDescriptorSet write(*set, index, 0, 1, static_cast<vk::DescriptorType>(binding.kind));
            vk::DescriptorImageInfo image;
            vk::DescriptorBufferInfo uniform;
            if (binding.writable || binding.source < -1)
            {
                auto& state = batch.resolve(cmd, binding);
                if (state.texture)
                {
                    image = vk::DescriptorImageInfo({}, *state.texture->view, vk::ImageLayout::eGeneral);
                    write.setImageInfo(image);
                }
                else
                {
                    uniform = vk::DescriptorBufferInfo(*state.buffer->buffer, 0, state.buffer->capacity);
                    write.setBufferInfo(uniform);
                }
            }
            else if (shared && shared->inputs.contains(binding.name))
            {
                auto* texture = shared->inputs.at(binding.name);
                image = vk::DescriptorImageInfo({}, *texture->view, vk::ImageLayout::eShaderReadOnlyOptimal);
                write.setImageInfo(image);
            }
            else if (binding.source >= 0)
            {
                auto* previous = batch.outputs.at(binding.source);
                image = vk::DescriptorImageInfo({}, *previous->view, vk::ImageLayout::eShaderReadOnlyOptimal);
                write.setImageInfo(image);
            }
            else if (binding.kind == VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER || binding.kind == VK_DESCRIPTOR_TYPE_STORAGE_BUFFER)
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
                for (const auto& parameter : binding.parameters)
                {
                    if (parameter.name == "elementCount" && parameter.type == "uint")
                    {
                        static_cast<uint32_t*>(resource.buffer->mapped)[parameter.offset] = elementCount;
                    }
                }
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
                if (binding.version && texture->version == binding.version)
                {
                    batch.transfers.reused += texture->size;
                }
                else
                {
                    texture->version = 0;
                    const auto start = Clock::now();
                    texture->upload(cmd, binding.pixels);
                    batch.transfers.uploadNanoseconds += elapsed(start);
                    batch.transfers.uploaded += texture->size;
                    if (binding.version)
                    {
                        batch.uploaded.emplace_back(texture.get(), binding.version);
                    }
                }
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

        void record(const Effect& effect, Batch& batch, uint32_t width, uint32_t height, int index, int outputMode)
        {
            const bool readback = outputMode != 0;
            auto& device = gpu->device;
            const auto& limits = gpu->limits;
            const auto dispatchWidth = effect.elementCount ? effect.elementCount : width;
            const auto dispatchHeight = effect.elementCount ? 1u : height;
            if (!width || !height || std::max(width, height) > limits.maxImageDimension2D ||
                (!effect.elementCount && uint64_t(width) * height > UINT32_MAX) ||
                (!compute && (width > limits.maxFramebufferWidth || height > limits.maxFramebufferHeight)) ||
                (compute && ((dispatchWidth - 1) / effect.groupX >= limits.maxComputeWorkGroupCount[0] ||
                             (dispatchHeight - 1) / effect.groupY >= limits.maxComputeWorkGroupCount[1])))
            {
                throw std::runtime_error("Invalid Vulkan output dimensions.");
            }
            if (readback && (!producesImage || batch.readback))
            {
                throw std::invalid_argument("A Vulkan frame can read back one image output.");
            }
            auto slot = batch.shared.find(index);
            auto* shared = slot == batch.shared.end() ? nullptr : &slot->second;
            vk::Framebuffer attachment{};
#ifdef _WIN32
            // Mode 1 includes legacy calls and images sampled by later history passes.
            constexpr int terminal = 2;
            if (batch.graphics)
            {
                recordedPasses.fetch_add(1, std::memory_order_relaxed);
            }
            if (readback && shared && shared->output)
            {
                sharedOutputs.fetch_add(1, std::memory_order_relaxed);
                auto& result = *shared->output;
                if (outputMode == terminal && !compute && result.extent == vk::Extent3D(width, height, 1) &&
                    result.format == targetFormat)
                {
                    terminalOutputs.fetch_add(1, std::memory_order_relaxed);
                    if (result.attach(*gpu, *renderPass))
                    {
                        attachment = *result.framebuffer;
                        directOutputs.fetch_add(1, std::memory_order_relaxed);
                    }
                }
            }
#endif
            if (!attachment && producesImage && (!target || target->extent.width != width || target->extent.height != height))
            {
                framebuffer = nullptr;
                // A failed resize must leave no cached framebuffer or texture with inconsistent dimensions.
                target.reset();
                outputs.reset();
                auto next = std::make_unique<Texture>(*gpu, width, height, targetFormat,
                    vk::ImageUsageFlagBits::eTransferSrc | vk::ImageUsageFlagBits::eSampled |
                    (compute ? vk::ImageUsageFlagBits::eStorage | vk::ImageUsageFlagBits::eTransferDst :
                    vk::ImageUsageFlagBits::eColorAttachment));
                if (!compute)
                {
                    framebuffer = device.createFramebuffer({{}, *renderPass, *next->view, width, height, 1});
                }
                target = std::move(next);
            }

            cmd.reset();
            cmd.begin({vk::CommandBufferUsageFlagBits::eOneTimeSubmit});
            if (shared)
            {
                for (const auto& texture : shared->textures)
                {
                    texture->transfer(cmd, false, true);
                }
            }
            const auto elements = effect.elementCount ? effect.elementCount : width * height;
            if (compute)
            {
                memoryBarrier(cmd);
                for (auto& binding : effect.bindings)
                {
                    if (binding.writable)
                    {
                        const Shape shape = binding.components
                            ? Shape{elements, 1, binding.components, binding.stride} : Shape{width, height, 0, 0};
                        batch.prepare(cmd, binding, shape);
                    }
                }
            }
            for (uint32_t i = 0; i < effect.bindings.size(); ++i)
            {
                bind(i, effect.bindings[i], batch, elements, shared);
            }
            if (compute || !batch.next.empty())
            {
                memoryBarrier(cmd);
            }
            auto point = compute ? vk::PipelineBindPoint::eCompute : vk::PipelineBindPoint::eGraphics;
            cmd.bindPipeline(point, *pipeline);
            if (!effect.bindings.empty())
            {
                cmd.bindDescriptorSets(point, *pipelineLayout, 0, *set, {});
            }
            if (compute)
            {
                if (target)
                {
                    target->barrier(cmd, vk::ImageLayout::eUndefined, vk::ImageLayout::eTransferDstOptimal,
                        vk::PipelineStageFlagBits::eTopOfPipe, vk::PipelineStageFlagBits::eTransfer,
                        {}, vk::AccessFlagBits::eTransferWrite);
                    cmd.clearColorImage(*target->image, vk::ImageLayout::eTransferDstOptimal,
                        vk::ClearColorValue(std::array{0.f, 0.f, 0.f, 0.f}), color);
                    target->barrier(cmd, vk::ImageLayout::eTransferDstOptimal, vk::ImageLayout::eGeneral,
                        vk::PipelineStageFlagBits::eTransfer, vk::PipelineStageFlagBits::eComputeShader,
                        vk::AccessFlagBits::eTransferWrite, vk::AccessFlagBits::eShaderRead | vk::AccessFlagBits::eShaderWrite);
                }
                cmd.dispatch((dispatchWidth - 1) / effect.groupX + 1, (dispatchHeight - 1) / effect.groupY + 1, 1);
            }
            else
            {
                vk::Rect2D rect({0, 0}, {width, height});
                vk::ClearValue clear(vk::ClearColorValue(std::array{0.f, 0.f, 0.f, 0.f}));
#ifdef _WIN32
                if (attachment)
                {
                    shared->output->handoff(cmd, true);
                }
#endif
                cmd.beginRenderPass({*renderPass, attachment ? attachment : *framebuffer, rect, clear},
                    vk::SubpassContents::eInline);
                // Direct3D clip space has Y up. The framebuffer and SV_Position use a top-left origin.
                vk::Viewport viewport(0, float(height), float(width), -float(height), 0, 1);
                cmd.setViewport(0, viewport);
                cmd.setScissor(0, rect);
                if (grid)
                {
                    grid->draw(cmd, effect.instanceCount);
                }
                else
                {
                    cmd.draw(3, effect.instanceCount, 0, 0);
                }
                cmd.endRenderPass();
#ifdef _WIN32
                if (attachment)
                {
                    shared->output->handoff(cmd, false);
                }
#endif
            }
            if (!attachment && target)
            {
                target->barrier(cmd,
                    compute ? vk::ImageLayout::eGeneral : vk::ImageLayout::eColorAttachmentOptimal,
                    readback ? vk::ImageLayout::eTransferSrcOptimal : vk::ImageLayout::eShaderReadOnlyOptimal,
                    compute ? vk::PipelineStageFlagBits::eComputeShader : vk::PipelineStageFlagBits::eColorAttachmentOutput,
                    readback ? vk::PipelineStageFlagBits::eTransfer : vk::PipelineStageFlagBits::eAllCommands,
                    compute ? vk::AccessFlagBits::eShaderWrite : vk::AccessFlagBits::eColorAttachmentWrite,
                    readback ? vk::AccessFlagBits::eTransferRead : vk::AccessFlagBits::eShaderRead);
                if (readback)
                {
                    if (shared && shared->output)
                    {
                        const auto& result = *shared->output;
                        if (result.extent != target->extent || result.format != target->format)
                        {
                            throw std::invalid_argument("Shared output and shader target differ.");
                        }
                        result.transfer(cmd, true, true);
                        const vk::ImageSubresourceLayers plane(vk::ImageAspectFlagBits::eColor, 0, 0, 1);
                        const vk::ImageCopy copy(plane, {}, plane, {}, result.extent);
                        cmd.copyImage(*target->image, vk::ImageLayout::eTransferSrcOptimal,
                            *result.image, vk::ImageLayout::eTransferDstOptimal, copy);
                        result.transfer(cmd, true, false);
                    }
                    else
                    {
                        if (!outputs)
                        {
                            outputs = std::make_shared<ReadbackPool>();
                        }
                        batch.readback = outputs->acquire(gpu, target->size);
                        cmd.copyImageToBuffer(*target->image, vk::ImageLayout::eTransferSrcOptimal,
                            *batch.readback->pixels.buffer, target->region());
                    }
                    target->barrier(cmd, vk::ImageLayout::eTransferSrcOptimal, vk::ImageLayout::eShaderReadOnlyOptimal,
                        vk::PipelineStageFlagBits::eTransfer, vk::PipelineStageFlagBits::eAllCommands,
                        vk::AccessFlagBits::eTransferRead, vk::AccessFlagBits::eShaderRead);
                }
                batch.outputs.emplace(index, target.get());
            }
            if (shared)
            {
                for (const auto& texture : shared->textures)
                {
                    texture->transfer(cmd, false, false);
                }
            }
            cmd.end();
            batch.commands.push_back(*cmd);
        }
    };
}

namespace
{
    void record(nv::Effect& effect, nv::Batch& batch, PFN_vkGetInstanceProcAddr proc,
        uint32_t width, uint32_t height, int index, int readback)
    {
        if (!proc || effect.stages.empty())
        {
            throw std::invalid_argument("Missing Vulkan driver or HLSL program.");
        }
        if (batch.device && batch.device->driver != proc)
        {
            throw std::invalid_argument("A shader frame must use one Vulkan driver.");
        }
        if (!effect.pipeline || effect.pipeline->driver != proc ||
            (batch.graphics && batch.device != effect.pipeline->gpu))
        {
            effect.pipeline = std::make_shared<nv::Pipeline>(proc, effect, batch.device);
        }
        if (batch.device && batch.device != effect.pipeline->gpu)
        {
            throw std::invalid_argument("A shader frame must use one Vulkan device.");
        }
        if (std::find(batch.programs.begin(), batch.programs.end(), effect.pipeline) != batch.programs.end())
        {
            throw std::invalid_argument("A shader frame requires independent pass instances.");
        }
        batch.device = effect.pipeline->gpu;
        batch.programs.push_back(effect.pipeline);
        effect.pipeline->record(effect, batch, width, height, index, readback);
    }
}

// Borrow only an existing, exact match while the caller holds the pass lock. Recording
// on another driver or resizing a binding can replace the buffer and must use a fresh input.
NV_API void* nv_hlsl_input_staging(nv::Effect* effect, PFN_vkGetInstanceProcAddr proc, const char* name,
    uint32_t width, uint32_t height, int floating, size_t bytes)
{
    if (!effect || !effect->pipeline || effect->pipeline->driver != proc || !name)
    {
        return nullptr;
    }
    const auto& resources = effect->pipeline->resources;
    for (size_t i = 0; i < effect->bindings.size() && i < resources.size(); ++i)
    {
        const auto& binding = effect->bindings[i];
        if (binding.kind != VK_DESCRIPTOR_TYPE_SAMPLED_IMAGE || binding.name != name)
        {
            continue;
        }
        const auto& texture = resources[i].texture;
        if (texture && texture->staging && texture->extent.width == width && texture->extent.height == height &&
            texture->format == (floating ? nv::rgba32 : nv::rgba8) && texture->size == bytes)
        {
            return texture->staging->mapped;
        }
    }
    return nullptr;
}

NV_API int nv_hlsl_draw(nv::Effect* effect, PFN_vkGetInstanceProcAddr proc, uint32_t width, uint32_t height, void* output)
{
    return nv::checked(effect, [&]
    {
        nv::History history;
        nv::Batch batch(history, 0);
        record(*effect, batch, proc, width, height, 0, true);
        batch.commit(output);
    });
}

NV_API nv::History* nv_hlsl_history_create()
{
    return new(std::nothrow) nv::History;
}

NV_API int nv_hlsl_draw_image(nv::Effect* effect, PFN_vkGetInstanceProcAddr proc, uint32_t width, uint32_t height,
    void** lease)
{
    if (!lease) { return 0; }
    *lease = nullptr;
    if (!effect) { return 0; }
    return nv::checked(effect, [&]
    {
        nv::History history;
        nv::Batch batch(history, 0);
        record(*effect, batch, proc, width, height, 0, true);
        batch.commit(nullptr, lease);
    });
}

NV_API void* nv_hlsl_image_pixels(const nv::ImageLease* lease, size_t bytes)
{
    return lease && *lease && (*lease)->pixels.capacity == bytes ? (*lease)->pixels.mapped : nullptr;
}

NV_API void nv_hlsl_image_release(nv::ImageLease* lease)
{
    delete lease;
}

NV_API void nv_hlsl_image_transfers(const nv::ImageLease* lease, nv::Transfers* transfers)
{
    *transfers = (*lease)->transfers;
}

NV_API void nv_hlsl_batch_transfers(const nv::Batch* batch, nv::Transfers* transfers)
{
    *transfers = batch->transfers;
}

NV_API nv::History* nv_hlsl_history_clone(const nv::History* source)
{
    try
    {
        return new nv::History(*source);
    }
    catch (const std::exception&)
    {
        return nullptr;
    }
}

NV_API nv::History* nv_hlsl_history_checkpoint(const nv::History* source)
{
    try
    {
        // A continuation reads only current. Keep the same storage pinned for copy-on-write.
        auto checkpoint = std::make_unique<nv::History>();
        checkpoint->current = source->current;
        checkpoint->checkpointPool = source->pool;
        return checkpoint.release();
    }
    catch (const std::exception&)
    {
        return nullptr;
    }
}

NV_API void nv_hlsl_history_destroy(nv::History* history)
{
    delete history;
}

NV_API uint64_t nv_hlsl_history_bytes(const nv::History* history)
{
    return history->bytes();
}

NV_API const char* nv_hlsl_history_error(const nv::History* history)
{
    return history->error.c_str();
}

NV_API nv::Batch* nv_hlsl_begin_frame(nv::History* history, int mode)
{
    try
    {
        return new nv::Batch(*history, mode);
    }
    catch (const std::exception&)
    {
        return nullptr;
    }
}

NV_API int nv_hlsl_record(nv::Effect* effect, nv::Batch* batch, PFN_vkGetInstanceProcAddr proc,
    uint32_t width, uint32_t height, int index, int readback)
{
    return nv::checked(effect, [&]
    {
        record(*effect, *batch, proc, width, height, index, readback);
    });
}

// Negotiate before recording any passes, including history-only producers. A
// retained history is tied to its original device even when a window moves.
NV_API int nv_hlsl_share_device(nv::Batch* batch, PFN_vkGetInstanceProcAddr proc, void* graphics)
{
    if (!batch || !proc || !graphics || batch->device || !batch->commands.empty())
    {
        return 0;
    }
    try
    {
        const auto adapter = nv::graphicsAdapter(graphics);
        if (!adapter)
        {
            return 0;
        }
        if (!batch->prior.empty())
        {
            const auto& previous = batch->prior.begin()->second->device;
            if (previous->driver != proc || previous->adapter != adapter)
            {
                return 0;
            }
            batch->device = previous;
        }
        else
        {
#ifdef _WIN32
            batch->device = nv::getDevice(proc, adapter);
#else
            batch->device = nv::getDevice(proc);
#endif
        }
        if (batch->device->adapter != adapter)
        {
            batch->device.reset();
            return 0;
        }
        batch->graphics = graphics;
        return 1;
    }
    catch (const std::exception&)
    {
        return 0;
    }
}

NV_API int nv_hlsl_share_texture(nv::Batch* batch, int index, const char* name, void* texture,
    uint32_t width, uint32_t height, int format)
{
    if (!batch || !batch->graphics || !name || !texture || !width || !height || format < 0 || format > 2)
    {
        return 0;
    }
    try
    {
        const auto type = format == 1 ? nv::rgba32 : format == 2 ? vk::Format::eB8G8R8A8Unorm : nv::rgba8;
        batch->shared[index].bind(*batch->device, batch->graphics, name, texture, width, height, type);
        return 1;
    }
    catch (const std::exception& error)
    {
        // Binding occurs before recording. Incompatible surfaces can still take
        // the normal pixel path without replaying a pass or updating history.
        batch->history.error = error.what();
        return 0;
    }
}

NV_API int nv_hlsl_submit(nv::Batch* batch, void* output)
{
    try
    {
        batch->commit(output);
        return 1;
    }
    catch (const std::exception& error)
    {
        batch->history.error = error.what();
        return 0;
    }
}

NV_API void nv_hlsl_end_frame(nv::Batch* batch)
{
    delete batch;
}

NV_API int nv_hlsl_submit_image(nv::Batch* batch, void** lease)
{
    if (!lease) { return 0; }
    *lease = nullptr;
    if (!batch) { return 0; }
    try
    {
        batch->commit(nullptr, lease);
        return 1;
    }
    catch (const std::exception& error)
    {
        batch->history.error = error.what();
        return 0;
    }
}

NV_API void nv_hlsl_reset(nv::Effect* effect)
{
    effect->pipeline.reset();
}
