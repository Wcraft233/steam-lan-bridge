cmake_minimum_required(VERSION 3.24)

project(SteamLanBridge VERSION 0.26.8 LANGUAGES C CXX)

if(NOT WIN32)
    message(FATAL_ERROR "SteamLanBridge targets Windows only.")
endif()

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_EXTENSIONS OFF)
set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")

set(CMAKE_RUNTIME_OUTPUT_DIRECTORY "${CMAKE_BINARY_DIR}/bin/$<CONFIG>")
set(CMAKE_LIBRARY_OUTPUT_DIRECTORY "${CMAKE_BINARY_DIR}/bin/$<CONFIG>")
set(CMAKE_ARCHIVE_OUTPUT_DIRECTORY "${CMAKE_BINARY_DIR}/lib/$<CONFIG>")

option(SLB_BUILD_TESTS "Build SteamLanBridge tests" ON)

file(GLOB SLB_LOCALES CONFIGURE_DEPENDS "${CMAKE_CURRENT_SOURCE_DIR}/locales/*.json")
set_property(DIRECTORY APPEND PROPERTY CMAKE_CONFIGURE_DEPENDS ${SLB_LOCALES})
include(cmake/GameText.cmake)
slb_game_text("${CMAKE_CURRENT_BINARY_DIR}/game_text.generated.h")

function(slb_target_defaults target_name)
    target_compile_definitions(${target_name} PRIVATE
        UNICODE
        _UNICODE
        NOMINMAX
        WIN32_LEAN_AND_MEAN
        _WIN32_WINNT=0x0A00
        WINVER=0x0A00
        _CRT_SECURE_NO_WARNINGS
    )
    target_compile_options(${target_name} PRIVATE /W4 /permissive- /Zc:__cplusplus /utf-8 /MP)
endfunction()

add_library(slb_core STATIC
    src/config.cpp
    src/detector.cpp
    src/dpi.cpp
    src/log.cpp
    src/net.cpp
    src/notify.cpp
    src/overlay_ui.cpp
    src/runtime.cpp
    src/steam_sns_adapter.cpp
    third_party/minhook/src/buffer.c
    third_party/minhook/src/hook.c
    third_party/minhook/src/trampoline.c
    third_party/minhook/src/hde/hde32.c
    third_party/minhook/src/hde/hde64.c
    third_party/imgui/imgui.cpp
    third_party/imgui/imgui_draw.cpp
    third_party/imgui/imgui_tables.cpp
    third_party/imgui/imgui_widgets.cpp
    third_party/imgui/backends/imgui_impl_dx11.cpp
    third_party/imgui/backends/imgui_impl_dx12.cpp
    third_party/imgui/backends/imgui_impl_opengl3.cpp
    third_party/imgui/backends/imgui_impl_vulkan.cpp
    third_party/imgui/backends/imgui_impl_win32.cpp
)
slb_target_defaults(slb_core)
target_compile_definitions(slb_core PRIVATE SLB_VERSION="${PROJECT_VERSION}")
target_include_directories(slb_core PUBLIC "${CMAKE_CURRENT_SOURCE_DIR}/src" "${CMAKE_CURRENT_BINARY_DIR}")
target_include_directories(slb_core PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}/third_party/minhook/include")
target_include_directories(slb_core PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}/third_party/imgui"
    "${CMAKE_CURRENT_SOURCE_DIR}/third_party/imgui/backends"
    "${CMAKE_CURRENT_SOURCE_DIR}/third_party/vulkan/include")
target_compile_definitions(slb_core PRIVATE IMGUI_IMPL_VULKAN_NO_PROTOTYPES VK_NO_PROTOTYPES)
target_link_libraries(slb_core PUBLIC ws2_32 iphlpapi d3d11 d3d12 dxgi d3dcompiler dwmapi opengl32)

add_library(SlbVersionProxy SHARED proxy/version_proxy.cpp)
slb_target_defaults(SlbVersionProxy)
if(CMAKE_SIZEOF_VOID_P EQUAL 8)
    target_sources(SlbVersionProxy PRIVATE proxy/version_proxy_x64.def)
else()
    target_sources(SlbVersionProxy PRIVATE proxy/version_proxy_x86.def)
endif()
set_target_properties(SlbVersionProxy PROPERTIES OUTPUT_NAME "version" PREFIX "")

add_library(SteamLanBridge SHARED src/dllmain.cpp)
slb_target_defaults(SteamLanBridge)
target_link_libraries(SteamLanBridge PRIVATE slb_core)
set_target_properties(SteamLanBridge PROPERTIES OUTPUT_NAME "SteamLanBridge" PREFIX "")

add_executable(slb_launch WIN32 tools/slb_launch.cpp)
slb_target_defaults(slb_launch)
target_link_libraries(slb_launch PRIVATE shell32)

if(SLB_BUILD_TESTS)
    enable_testing()
    add_executable(slb_prompt_tests tests/prompt_test.cpp)
    slb_target_defaults(slb_prompt_tests)
    target_include_directories(slb_prompt_tests PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}/src")
    add_test(NAME slb_prompt_tests COMMAND slb_prompt_tests)

    add_executable(slb_tests tests/test_main.cpp)
    slb_target_defaults(slb_tests)
    target_link_libraries(slb_tests PRIVATE slb_core)
    add_test(NAME slb_tests COMMAND slb_tests)

    add_executable(slb_tunnel_peer tests/tunnel_peer.cpp)
    slb_target_defaults(slb_tunnel_peer)
    target_include_directories(slb_tunnel_peer PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}/third_party/minhook/include")
    target_link_libraries(slb_tunnel_peer PRIVATE slb_core)
    add_test(NAME slb_tunnel_roundtrip
        COMMAND powershell -NoProfile -File "${CMAKE_CURRENT_SOURCE_DIR}/tests/tunnel_roundtrip.ps1"
            -HostExe "$<TARGET_FILE:slb_tunnel_peer>" -JoinExe "$<TARGET_FILE:slb_tunnel_peer>")

    add_executable(slb_test_target tests/slb_test_target.cpp)
    slb_target_defaults(slb_test_target)
    target_link_libraries(slb_test_target PRIVATE ws2_32)
endif()
