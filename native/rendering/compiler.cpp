#include "effect.h"
#include <spirv_reflect.h>
#ifdef _WIN32
#include <windows.h>
#include <unknwn.h>
#endif
#include <dxcapi.h>
#include <cmath>

namespace nv
{
    namespace
    {
        template<class T>
        struct ComObject
        {
            T* value = nullptr;
            ~ComObject()
            {
                if (value)
                {
                    value->Release();
                }
            }
        };

        void compile(Effect& effect, DxcCreateInstanceProc create, const char* text, const char* entry, const char* profile)
        {
            const GUID compilerId = {0x228B4687, 0x5A6A, 0x4730, {0x90, 0x0C, 0x97, 0x02, 0xB2, 0x20, 0x3F, 0x54}};
            const GUID resultId = {0x58346CDA, 0xDDE7, 0x4497, {0x94, 0x61, 0x6F, 0x87, 0xAF, 0x5E, 0x06, 0x59}};
            ComObject<IDxcCompiler3> compiler;
            if (FAILED(create(CLSID_DxcCompiler, compilerId, reinterpret_cast<void**>(&compiler.value))))
            {
                throw std::runtime_error("DXC failed to create IDxcCompiler3.");
            }

            std::wstring function(entry, entry + std::strlen(entry));
            std::wstring target(profile, profile + std::strlen(profile));
            const wchar_t* arguments[] = {L"-E", function.c_str(), L"-T", target.c_str(), L"-HV", L"2021",
                L"-spirv", L"-fspv-target-env=vulkan1.1", L"-fvk-use-dx-layout"};
            DxcBuffer buffer{text, std::strlen(text), DXC_CP_UTF8};
            ComObject<IDxcResult> result;
            if (FAILED(compiler.value->Compile(&buffer, arguments, std::size(arguments), nullptr, resultId,
                reinterpret_cast<void**>(&result.value))))
            {
                throw std::runtime_error("DXC failed to compile HLSL to SPIR-V.");
            }
            HRESULT status;
            ComObject<IDxcBlob> code;
            if (FAILED(result.value->GetStatus(&status)) || FAILED(status) || FAILED(result.value->GetResult(&code.value)) || !code.value)
            {
                ComObject<IDxcBlobEncoding> errors;
                if (SUCCEEDED(result.value->GetErrorBuffer(&errors.value)) && errors.value)
                {
                    throw std::runtime_error(std::string(static_cast<const char*>(errors.value->GetBufferPointer()),
                        errors.value->GetBufferSize()));
                }
                throw std::runtime_error("DXC failed to compile HLSL.");
            }
            effect.addStage(static_cast<const uint32_t*>(code.value->GetBufferPointer()), code.value->GetBufferSize(), entry);
        }

        Parameter parameter(const SpvReflectBlockVariable& member)
        {
            if (!member.name || !member.type_description || member.offset % sizeof(uint32_t))
            {
                throw std::invalid_argument("Invalid HLSL constant metadata.");
            }
            auto flags = member.type_description->type_flags;
            if ((flags & (SPV_REFLECT_TYPE_FLAG_ARRAY | SPV_REFLECT_TYPE_FLAG_MATRIX | SPV_REFLECT_TYPE_FLAG_STRUCT)) ||
                member.numeric.scalar.width != 32)
            {
                throw std::invalid_argument(std::string("Unsupported HLSL property: ") + member.name);
            }
            auto count = std::max(1u, member.numeric.vector.component_count);
            std::string type = flags & SPV_REFLECT_TYPE_FLAG_FLOAT ? "float" :
                member.numeric.scalar.signedness ? "int" : "uint";
            if (count > 1)
            {
                type += std::to_string(count);
            }
            return {member.name, type, static_cast<uint32_t>(member.offset / sizeof(uint32_t)), count};
        }
    }

    void Effect::addStage(const uint32_t* data, size_t bytes, const char* entry)
    {
        SpvReflectShaderModule module{};
        if (spvReflectCreateShaderModule(bytes, data, &module) != SPV_REFLECT_RESULT_SUCCESS)
        {
            throw std::invalid_argument("Invalid SPIR-V module.");
        }
        std::unique_ptr<SpvReflectShaderModule, decltype(&spvReflectDestroyShaderModule)>
            guard(&module, spvReflectDestroyShaderModule);
        auto stage = static_cast<VkShaderStageFlagBits>(module.shader_stage);
        auto* main = spvReflectGetEntryPoint(&module, entry);
        if (!main || module.push_constant_block_count)
        {
            throw std::invalid_argument(std::string("Unsupported HLSL entry point or push constants: ") + entry);
        }
        if (stage == VK_SHADER_STAGE_VERTEX_BIT)
        {
            bool position = false;
            for (uint32_t i = 0; i < main->input_variable_count; ++i)
            {
                const auto& input = *main->input_variables[i];
                if (input.built_in == SpvBuiltInVertexIndex || input.built_in == SpvBuiltInInstanceIndex)
                {
                    continue;
                }
                if (input.built_in >= 0 || input.location > 1 ||
                    input.format != SPV_REFLECT_FORMAT_R32G32_SFLOAT)
                {
                    throw std::invalid_argument("Mesh inputs require float2 POSITION and float2 TEXCOORD0.");
                }
                // DXC may remove one input and renumber the remaining attribute.
                const std::string name = input.name ? input.name : "";
                const auto uv = name.ends_with("TEXCOORD0") || name.ends_with("TEXCOORD") ||
                    (input.location == 1 && !name.ends_with("POSITION") && !name.ends_with("POSITION0"));
                attributes.emplace_back(input.location, uv ? 2 * sizeof(float) : 0);
                meshColumns = meshRows = 1;
            }
            for (uint32_t i = 0; i < main->output_variable_count; ++i)
            {
                auto& item = *main->output_variables[i];
                if (item.built_in == SpvBuiltInPosition)
                {
                    position = true;
                }
                else if (item.built_in < 0)
                {
                    varyings.emplace_back(item.location, item.format);
                }
            }
            if (!position)
            {
                throw std::invalid_argument("VS requires an SV_Position output.");
            }
        }
        else if (stage == VK_SHADER_STAGE_FRAGMENT_BIT)
        {
            if (main->output_variable_count != 1 || main->output_variables[0]->location != 0 ||
                main->output_variables[0]->format != SPV_REFLECT_FORMAT_R32G32B32A32_SFLOAT)
            {
                throw std::invalid_argument("PS requires one float4 SV_Target output.");
            }
            for (uint32_t i = 0; i < main->input_variable_count; ++i)
            {
                auto& item = *main->input_variables[i];
                if (item.built_in < 0 && std::none_of(varyings.begin(), varyings.end(), [&](auto varying)
                    { return varying.first == item.location && varying.second == uint32_t(item.format); }))
                {
                    throw std::invalid_argument("Missing or incompatible VS output at location " + std::to_string(item.location));
                }
            }
        }
        else if (stage == VK_SHADER_STAGE_COMPUTE_BIT)
        {
            groupX = main->local_size.x;
            groupY = main->local_size.y;
            if (!groupX || !groupY || main->local_size.z != 1)
            {
                throw std::invalid_argument("CS requires [numthreads(x, y, 1)].");
            }
        }
        else
        {
            throw std::invalid_argument("Unsupported shader stage.");
        }
        bool output = false;
        for (uint32_t i = 0; i < module.descriptor_binding_count; ++i)
        {
            auto& descriptor = module.descriptor_bindings[i];
            Binding binding{};
            binding.stage = stage;
            binding.kind = static_cast<VkDescriptorType>(descriptor.descriptor_type);
            binding.name = descriptor.name ? descriptor.name : "";
            // Each stage has its own register namespace. Flatten them to one descriptor set.
            if (descriptor.count != 1 || spvReflectChangeDescriptorBindingNumbers(&module, &descriptor,
                static_cast<uint32_t>(bindings.size()), 0) != SPV_REFLECT_RESULT_SUCCESS)
            {
                throw std::invalid_argument("Unsupported HLSL descriptor array or register: " + binding.name);
            }
            if (binding.kind == VK_DESCRIPTOR_TYPE_UNIFORM_BUFFER)
            {
                if (!descriptor.block.padded_size || descriptor.block.padded_size % sizeof(uint32_t))
                {
                    throw std::invalid_argument("Invalid HLSL constant buffer size.");
                }
                binding.constants.resize(descriptor.block.padded_size / sizeof(uint32_t));
                for (uint32_t j = 0; j < descriptor.block.member_count; ++j)
                {
                    auto item = parameter(descriptor.block.members[j]);
                    if (item.offset + item.count > binding.constants.size())
                    {
                        throw std::invalid_argument("Invalid constant buffer offset: " + item.name);
                    }
                    fields += item.name + " " + item.type + "\n";
                    binding.parameters.push_back(std::move(item));
                }
            }
            else if (binding.name.empty())
            {
                throw std::invalid_argument("Unnamed HLSL resource.");
            }
            else if (binding.kind == VK_DESCRIPTOR_TYPE_STORAGE_BUFFER && descriptor.block.member_count == 1)
            {
                const auto& member = descriptor.block.members[0];
                auto flags = member.type_description->type_flags;
                binding.writable = !((descriptor.decoration_flags | member.decoration_flags) & SPV_REFLECT_DECORATION_NON_WRITABLE);
                if ((binding.writable && stage != VK_SHADER_STAGE_COMPUTE_BIT) ||
                    !(flags & SPV_REFLECT_TYPE_FLAG_FLOAT) || (flags & (SPV_REFLECT_TYPE_FLAG_MATRIX | SPV_REFLECT_TYPE_FLAG_STRUCT)) ||
                    member.numeric.scalar.width != 32)
                {
                    throw std::invalid_argument("Expected a float or float vector buffer. Writable buffers require CS: " + binding.name);
                }
                binding.components = std::max(1u, member.numeric.vector.component_count);
                binding.stride = member.type_description->traits.array.stride / sizeof(float);
                if (binding.components > 4 || binding.stride < binding.components || binding.stride > 4)
                {
                    throw std::invalid_argument("Invalid structured buffer stride: " + binding.name);
                }
                auto suffix = binding.components == 1 ? "" : std::to_string(binding.components);
                fields += binding.name + (binding.writable ? " RWStructuredBuffer<float" : " StructuredBuffer<float") + suffix + ">\n";
                output |= binding.writable;
            }
            else if (binding.kind == VK_DESCRIPTOR_TYPE_SAMPLER)
            {
                fields += binding.name + " SamplerState\n";
            }
            else if (binding.kind == VK_DESCRIPTOR_TYPE_SAMPLED_IMAGE && descriptor.image.dim == SpvDim2D &&
                !descriptor.image.arrayed && !descriptor.image.ms && (descriptor.type_description->type_flags & SPV_REFLECT_TYPE_FLAG_FLOAT))
            {
                fields += binding.name + " Texture2D\n";
            }
            else if (binding.kind == VK_DESCRIPTOR_TYPE_STORAGE_IMAGE && stage == VK_SHADER_STAGE_COMPUTE_BIT &&
                descriptor.image.dim == SpvDim2D && !descriptor.image.arrayed && !descriptor.image.ms &&
                descriptor.image.image_format == SpvImageFormatRgba32f)
            {
                output = true;
                binding.writable = binding.name != "outputLayer";
                fields += binding.name + " RWTexture2D\n";
            }
            else
            {
                throw std::invalid_argument("Unsupported HLSL resource: " + binding.name);
            }
            bindings.push_back(std::move(binding));
        }
        if (stage == VK_SHADER_STAGE_COMPUTE_BIT && !output)
        {
            throw std::invalid_argument("CS requires RWTexture2D<float4> or RWStructuredBuffer<floatN> output.");
        }
        const uint32_t* words = spvReflectGetCode(&module);
        stages.push_back({stage, entry, {words, words + bytes / sizeof(uint32_t)}});
    }
}

using nv::Effect;

NV_API Effect* nv_hlsl_create()
{
    return new(std::nothrow) Effect;
}

NV_API void nv_hlsl_destroy(Effect* effect)
{
    delete effect;
}

NV_API const char* nv_hlsl_error(Effect* effect)
{
    return effect->error.c_str();
}

NV_API const char* nv_hlsl_fields(Effect* effect)
{
    return effect->fields.c_str();
}

NV_API int nv_hlsl_compile(Effect* effect, DxcCreateInstanceProc create, const char* source, const char* entry, const char* profile)
{
    return nv::checked(effect, [&] { nv::compile(*effect, create, source, entry, profile); });
}

NV_API int nv_hlsl_spirv(Effect* effect, const uint32_t* code, size_t bytes, const char* entry)
{
    return nv::checked(effect, [&] { effect->addStage(code, bytes, entry); });
}

NV_API void nv_hlsl_enable_high_precision(Effect* effect)
{
    effect->highPrecision = true;
}

NV_API int nv_hlsl_configure(Effect* effect, uint32_t columns, uint32_t rows, uint32_t elements, int blend)
{
    return nv::checked(effect, [&]
    {
        const bool compute = effect->stages.at(0).kind == VK_SHADER_STAGE_COMPUTE_BIT;
        if (effect->pipeline || (columns == 0) != (rows == 0) ||
            uint64_t(columns) * rows > UINT32_MAX / 6 ||
            ((columns || blend) && compute) || (elements && (!compute || effect->groupY != 1)))
        {
            throw std::invalid_argument("Invalid mesh dimensions or element dispatch. Use [numthreads(x,1,1)] for elements.");
        }
        if (columns)
        {
            effect->meshColumns = columns;
            effect->meshRows = rows;
        }
        effect->elementCount = elements;
        effect->blendInstances = blend != 0;
    });
}

NV_API void nv_hlsl_set_instances(Effect* effect, uint32_t count)
{
    effect->instanceCount = count;
}

NV_API int nv_hlsl_set_buffer(Effect* effect, const char* name, const float* data, uint32_t count)
{
    return nv::checked(effect, [&]
    {
        for (auto& binding : effect->bindings)
        {
            if (binding.kind != VK_DESCRIPTOR_TYPE_STORAGE_BUFFER || binding.name != name)
            {
                continue;
            }
            if (!data || count == 0 || count % binding.components)
            {
                throw std::invalid_argument("Expected complete structured buffer elements: " + binding.name);
            }
            auto length = count / binding.components;
            binding.source = -1;
            binding.constants.resize(size_t(length) * binding.stride);
            if (binding.stride == binding.components)
            {
                std::memcpy(binding.constants.data(), data, size_t(count) * sizeof(float));
            }
            else
            {
                for (size_t i = 0; i < length; ++i)
                {
                    std::memcpy(&binding.constants[i * binding.stride], &data[i * binding.components],
                        binding.components * sizeof(float));
                }
            }
        }
    });
}

NV_API void nv_hlsl_set_image_versioned(Effect* effect, const char* name, const void* data, uint32_t width,
    uint32_t height, int floating, uint64_t version)
{
    for (auto& binding : effect->bindings)
    {
        if (binding.name == name)
        {
            binding.pixels = data;
            binding.version = version;
            binding.source = -1;
            binding.width = width;
            binding.height = height;
            binding.floating = floating != 0;
        }
    }
}

NV_API void nv_hlsl_set_image(Effect* effect, const char* name, const void* data, uint32_t width, uint32_t height, int floating)
{
    nv_hlsl_set_image_versioned(effect, name, data, width, height, floating, 0);
}

NV_API void nv_hlsl_bind_resource(Effect* effect, const char* name, int source)
{
    for (auto& binding : effect->bindings)
    {
        if (binding.name == name)
        {
            binding.source = source;
        }
    }
}

NV_API void nv_hlsl_set_sampler(Effect* effect, const char* name, int sampler)
{
    for (auto& binding : effect->bindings)
    {
        if (binding.name == name)
        {
            binding.sampler = sampler;
        }
    }
}

NV_API void nv_hlsl_set_value(Effect* effect, const char* name, const float* data, uint32_t count)
{
    for (auto& binding : effect->bindings)
    {
        for (auto& field : binding.parameters)
        {
            if (field.name == name)
            {
                for (uint32_t i = 0; i < field.count; ++i)
                {
                    float value = i < count ? data[i] : 0;
                    auto& word = binding.constants[field.offset + i];
                    if (field.type[0] == 'i')
                    {
                        word = static_cast<int32_t>(std::clamp<double>(value, INT32_MIN, INT32_MAX));
                    }
                    else if (field.type[0] == 'u')
                    {
                        word = static_cast<uint32_t>(std::clamp<double>(value, 0, UINT32_MAX));
                    }
                    else
                    {
                        std::memcpy(&word, &value, sizeof(float));
                    }
                }
            }
        }
    }
}
