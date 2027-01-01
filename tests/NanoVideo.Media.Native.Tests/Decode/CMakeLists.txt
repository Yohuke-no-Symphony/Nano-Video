add_executable(nv_decode_contracts decode_contracts.cpp)
target_link_libraries(nv_decode_contracts PRIVATE nanovideo_media)
add_test(NAME nanovideo.decode.contracts COMMAND nv_decode_contracts)

if(APPLE OR WIN32)
    add_executable(nv_gpu_decode_tests gpu_decode_tests.cpp)
    target_link_libraries(nv_gpu_decode_tests PRIVATE nanovideo_media)
    if(APPLE)
        target_compile_options(nv_gpu_decode_tests PRIVATE -x objective-c++ -fobjc-arc)
        target_link_libraries(nv_gpu_decode_tests PRIVATE "-framework Metal" "-framework Foundation")
    else()
        target_link_libraries(nv_gpu_decode_tests PRIVATE d3d11 dxgi)
    endif()
    add_test(NAME nv_gpu_decode_tests COMMAND "${CMAKE_COMMAND}"
        "-DFFMPEG=${FFMPEG_ROOT}/bin/ffmpeg${CMAKE_EXECUTABLE_SUFFIX}"
        "-DTEST=$<TARGET_FILE:nv_gpu_decode_tests>" -P "${CMAKE_CURRENT_SOURCE_DIR}/gpu_decode.cmake")
    set_tests_properties(nv_gpu_decode_tests PROPERTIES SKIP_REGULAR_EXPRESSION "Hardware decoder tests disabled")
endif()
