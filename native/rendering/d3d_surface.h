#pragma once
#include <d3d11.h>

namespace nv
{
    // Borrowed for as long as the caller retains the D3D11 texture.
    HANDLE textureHandle(ID3D11Texture2D* texture, bool nt);
}
