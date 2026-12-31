target_sources(nanovideo_media PRIVATE
    decode.cpp media_core.cpp color_resolution.cpp hardware_decode_policy.cpp frame_neighborhood.cpp)
if(APPLE)
    target_link_libraries(nanovideo_media PRIVATE
        "-framework VideoToolbox" "-framework CoreVideo" "-framework CoreMedia" "-framework CoreFoundation")
elseif(WIN32)
    target_sources(nanovideo_media PRIVATE windows_vulkan_device.cpp)
    target_link_libraries(nanovideo_media PRIVATE dxgi)
endif()
