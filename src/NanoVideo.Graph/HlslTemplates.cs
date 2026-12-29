namespace NanoVideo.Graph;

public static class HlslTemplates
{
    public const string FILTER = """
        Texture2D<float4> inputLayer;
        SamplerState linearSampler;
        float2 resolution;
        float energy;

        float4 PSMain(float4 position : SV_Position) : SV_Target
        {
            float2 uv = position.xy / resolution;
            float4 color = inputLayer.Sample(linearSampler, uv);
            float glow = exp(-8.0 * abs(uv.y - 0.66));
            return color + float4(0.12, 0.34, 0.31, 0.0) * glow * energy;
        }
        """;

    public const string TRANSITION = """
        Texture2D<float4> inputLayer;
        Texture2D<float4> inputLayerB;
        SamplerState linearSampler;
        float2 resolution;
        float progress;

        float4 PSMain(float4 position : SV_Position) : SV_Target
        {
            float2 uv = position.xy / resolution;
            return lerp(inputLayer.Sample(linearSampler, uv), inputLayerB.Sample(linearSampler, uv), saturate(progress));
        }
        """;

    public const string VERTEX_PIXEL = """
        Texture2D<float4> inputLayer;
        SamplerState linearSampler;

        struct Vertex
        {
            float4 position : SV_Position;
            float2 uv : TEXCOORD0;
        };

        Vertex VSMain(uint id : SV_VertexID)
        {
            Vertex v;
            v.uv = float2((id << 1) & 2, id & 2);
            v.position = float4(v.uv * float2(2, -2) + float2(-1, 1), 0, 1);
            return v;
        }

        float4 PSMain(Vertex v) : SV_Target
        {
            return inputLayer.Sample(linearSampler, v.uv);
        }
        """;

    public const string COMPUTE = """
        Texture2D<float4> inputLayer;
        RWTexture2D<float4> outputLayer;
        SamplerState linearSampler;
        float2 resolution;

        [numthreads(8, 8, 1)]
        void CSMain(uint3 id : SV_DispatchThreadID)
        {
            if (any(id.xy >= uint2(resolution))) return;
            float2 uv = (id.xy + 0.5) / resolution;
            outputLayer[id.xy] = inputLayer.SampleLevel(linearSampler, uv, 0);
        }
        """;

    public const string INCLUDE = """
        #ifndef NANOVIDEO_LUMINANCE_INCLUDED
        #define NANOVIDEO_LUMINANCE_INCLUDED

        float Luminance(float3 rgb)
        {
            return dot(rgb, float3(0.2126, 0.7152, 0.0722));
        }

        #endif
        """;
}
