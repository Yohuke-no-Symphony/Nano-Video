Texture2D<float4> inputLayer;
SamplerState linearSampler;
float2 resolution;
float warmth;

float4 PSMain(float4 position : SV_Position) : SV_Target
{
    float2 uv = position.xy / resolution;
    float2 d = 2.2 / resolution;
    float4 star = inputLayer.Sample(linearSampler, uv);
    float4 halo = inputLayer.Sample(linearSampler, uv + float2(d.x, 0))
                + inputLayer.Sample(linearSampler, uv - float2(d.x, 0))
                + inputLayer.Sample(linearSampler, uv + float2(0, d.y))
                + inputLayer.Sample(linearSampler, uv - float2(0, d.y));
    float3 tint = lerp(float3(0.62, 0.89, 1.0), float3(1.0, 0.72, 0.39), saturate(warmth));
    return saturate(star + 0.16 * halo * float4(tint, 1.0));
}
