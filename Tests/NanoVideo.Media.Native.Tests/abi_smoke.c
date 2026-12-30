#include "nv_media.h"

int main(void)
{
    return nv_media_abi_version() == 2 && nv_media_check_runtime() == 0 ? 0 : 1;
}
