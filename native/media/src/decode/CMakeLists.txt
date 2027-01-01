target_sources(nanovideo_media PRIVATE
    decode.cpp media_core.cpp color_resolution.cpp hardware_decode_policy.cpp frame_neighborhood.cpp transfer_table.cpp)
if(APPLE)
    target_sources(nanovideo_media PRIVATE metal_conversion.mm)
    set_source_files_properties(metal_conversion.mm TARGET_DIRECTORY nanovideo_media PROPERTIES
        LANGUAGE CXX COMPILE_OPTIONS "-x;objective-c++;-fobjc-arc")
    target_link_libraries(nanovideo_media PRIVATE
        "-framework VideoToolbox" "-framework CoreVideo" "-framework CoreMedia" "-framework CoreFoundation"
        "-framework Foundation" "-framework Metal")
elseif(WIN32)
    target_sources(nanovideo_media PRIVATE windows_vulkan_device.cpp d3d11_conversion.cpp)
    target_link_libraries(nanovideo_media PRIVATE dxgi d3d11 d3dcompiler)
endif()
