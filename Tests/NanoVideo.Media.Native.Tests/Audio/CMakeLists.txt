add_executable(nv_audio_contracts audio_contracts.cpp)
target_link_libraries(nv_audio_contracts PRIVATE nanovideo_media)
add_test(NAME nanovideo.audio.contracts COMMAND nv_audio_contracts)

set(NV_AUDIO_SRC "${PROJECT_SOURCE_DIR}/src/audio")
add_executable(nv_audio_clock_tests audio_clock_tests.cpp "${NV_AUDIO_SRC}/audio_output_timeline.cpp")
target_include_directories(nv_audio_clock_tests PRIVATE "${NV_AUDIO_SRC}")
add_test(NAME nanovideo.audio.clock COMMAND nv_audio_clock_tests)
