#pragma once

namespace nanovideo::media
{
// Shared MSL and HLSL. Match the legacy swscale perceptual path's RGBA64
// intermediate, tetrahedral interpolation and two-pixel chroma pairs.
inline constexpr char TRANSFER_SHADER[] = R"(
    int2 base = int2(dst.x * 2, dst.y);
    int2 uv = int2(dst.x, dst.y >> 1);
    int height = (geometry.z == 90 || geometry.z == 270) ? geometry.x : geometry.y;
    int2 next = int2(uv.x, min(uv.y + (dst.y & 1), height / 2 - 1));
    int2 c = (READ_UV(uv) + READ_UV(next) - 256) * 256;
    int3 chroma = int3(c.y * expand.x, c.x * expand.z + c.y * expand.w, c.x * expand.y);
    int3 pairSum = int3(0, 0, 0);
    int2 luminance = int2(0, 0);
    for (int i = 0; i < 2; ++i)
    {
        int2 pos = base + int2(i, 0);
        int scaled = (READ_Y(pos) - luma.w) * 512 * ((luma.x + 4) >> 3);
        int3 rgb = clamp((chroma + scaled + 8192) >> 14, 0, 65535);
        int3 cell = rgb >> 10;
        int3 f = rgb & 1023;
        int hi = max(f.x, max(f.y, f.z));
        int lo = min(f.x, min(f.y, f.z));
        int mid = f.x + f.y + f.z - hi - lo;
        int3 first = cell + int3(f.x == hi, f.y == hi, f.z == hi);
        int3 last = cell + 1 - int3(f.x == lo, f.y == lo, f.z == lo);
        int3 mapped = (READ_LUT(cell) * (1024 - hi) + READ_LUT(first) * (hi - mid) +
            READ_LUT(last) * (mid - lo) + READ_LUT(cell + 1) * lo) >> 10;
        int sum = mapped.r * 8414 + mapped.g * 16519 + mapped.b * 3208;
        luminance[i] = (((sum + 16384) >> 15) + 4096 + 128) >> 8;
        pairSum += mapped;
    }
    int3 avg = (pairSum + 1) >> 1;
    int u = -4865 * avg.r - 9528 * avg.g + 14392 * avg.b;
    int v = 14392 * avg.r - 12061 * avg.g - 2332 * avg.b;
    int4 result = int4(luminance, ((int2(u, v) + 16384) >> 15) + 32768);
)";

inline constexpr char NV12_SHADER[] = R"(
    int2 src = dst;
    if (geometry.z == 90) src = int2(geometry.y - 1 - dst.y, dst.x);
    if (geometry.z == 180) src = geometry.xy - 1 - dst;
    if (geometry.z == 270) src = int2(dst.y, geometry.x - 1 - dst.x);
    int width = (geometry.z == 90 || geometry.z == 270) ? geometry.y : geometry.x;
    int height = (geometry.z == 90 || geometry.z == 270) ? geometry.x : geometry.y;
    int x0 = src.x >> 1;
    int x1 = min(x0 + luma.z, width / 2 - 1);
    int y;
    int2 c;
    if (geometry.w != 0)
    {
        int row = max(src.y - 1, 0);
        int4 pair = READ_PAIR(int2(x0, src.y));
        y = (src.x & 1) == 0 ? pair.x : pair.y;
        int2 a = (pair.zw * 3 + READ_PAIR(int2(x1, src.y)).zw) >> 3;
        int2 b = (READ_PAIR(int2(x0, row)).zw * 3 + READ_PAIR(int2(x1, row)).zw) >> 3;
        c = (a + b + 128) >> 8;
    }
    else
    {
        int row = src.y >> 1;
        int adjacent = clamp(row + ((src.y & 1) * 2 - 1), 0, height / 2 - 1);
        int2 a = READ_UV(int2(x0, row)) * 3 + READ_UV(int2(x1, row));
        int2 b = READ_UV(int2(x0, adjacent)) * 3 + READ_UV(int2(x1, adjacent));
        c = (a * 3 + b + 8) >> 4;
        y = READ_Y(src);
    }
    int4 delta = ((c.yxxy * coeff) >> 16) - (coeff >> 9);
    int3 channels = int3(delta.x, delta.z + delta.w, delta.y) + y;
    int3 rgb = (channels * luma.x + luma.y) >> 16;
    float4 result = float4(float3(rgb) / 255.0f, 1.0f);
)";
}
