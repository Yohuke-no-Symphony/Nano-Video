#pragma once
#include <vulkan/vulkan_core.h>
#include <algorithm>
#include <cstring>
#include <memory>
#include <mutex>
#include <stdexcept>
#include <string>
#include <vector>

#ifdef _WIN32
#define NV_API extern "C" __declspec(dllexport)
#else
#define NV_API extern "C" __attribute__((visibility("default")))
#endif

namespace nv
{
    struct Stage
    {
        VkShaderStageFlagBits kind;
        std::string entry;
        std::vector<uint32_t> code;
    };

    struct Parameter
    {
        std::string name;
        std::string type;
        uint32_t offset;
        uint32_t count;
    };

    struct Binding
    {
        VkShaderStageFlagBits stage;
        VkDescriptorType kind;
        std::string name;
        std::vector<Parameter> parameters;
        std::vector<uint32_t> constants;
        const void* pixels = nullptr;
        uint64_t version = 0;
        uint32_t width = 1;
        uint32_t height = 1;
        bool floating = false;
        int sampler = 0;
        uint32_t components = 0;
        uint32_t stride = 0;
        bool writable = false;
        int source = -1;
    };

    struct Pipeline;

    struct Effect
    {
        std::vector<Stage> stages;
        std::vector<std::pair<uint32_t, uint32_t>> varyings;
        std::vector<std::pair<uint32_t, uint32_t>> attributes;
        std::vector<Binding> bindings;
        std::string fields;
        bool highPrecision = false;
        uint32_t groupX = 1;
        uint32_t groupY = 1;
        uint32_t meshColumns = 0;
        uint32_t meshRows = 0;
        uint32_t elementCount = 0;
        bool blendInstances = false;
        uint32_t instanceCount = 1;
        std::shared_ptr<Pipeline> pipeline;
        std::string error;

        void addStage(const uint32_t* data, size_t bytes, const char* entry);
    };

    template<typename F>
    int checked(Effect* effect, F action)
    {
        try
        {
            action();
            return 1;
        }
        catch (const std::exception& error)
        {
            effect->error = error.what();
            return 0;
        }
    }
}
