cmake_minimum_required(VERSION 3.20)
project(HuliacVideo LANGUAGES C CXX)

# MSYS2 CLANG64 셸에서 build.sh 로 빌드한다. FFmpeg 정적 라이브러리는 ffmpeg/build-ffmpeg.sh 가 build/ffmpeg-install 에 만든다.
# Unity 네이티브 플러그인 헤더는 저장소에 복사하지 않고 Unity 설치 폴더(Editor/Data/PluginAPI)에서 읽는다.

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

set(UNITY_PLUGIN_API_DIR "" CACHE PATH "Unity Editor/Data/PluginAPI folder")
if(NOT EXISTS "${UNITY_PLUGIN_API_DIR}/IUnityGraphicsD3D11.h")
    message(FATAL_ERROR "UNITY_PLUGIN_API_DIR must point to Unity's Editor/Data/PluginAPI folder")
endif()

set(FFMPEG_DIR "${CMAKE_CURRENT_SOURCE_DIR}/build/ffmpeg-install")
find_package(PkgConfig REQUIRED)
set(ENV{PKG_CONFIG_PATH} "${FFMPEG_DIR}/lib/pkgconfig")
pkg_check_modules(FFMPEG REQUIRED IMPORTED_TARGET libavformat libavcodec libswresample libavutil)

add_library(HuliacVideo SHARED
    src/plugin.cpp
    src/movie.cpp
    src/hap.cpp
)

target_include_directories(HuliacVideo PRIVATE "${UNITY_PLUGIN_API_DIR}" "${FFMPEG_DIR}/include" src)
target_compile_definitions(HuliacVideo PRIVATE HV_EXPORTS WIN32_LEAN_AND_MEAN NOMINMAX)
target_compile_options(HuliacVideo PRIVATE -Wall -Wextra -Wno-unused-parameter)

# FFmpeg·libvpx·dav1d 를 정적으로 넣고, C++ 런타임도 정적으로 넣어 DLL 하나만 배포한다.
target_link_options(HuliacVideo PRIVATE -static -static-libgcc -static-libstdc++ -Wl,--exclude-all-symbols)
target_link_libraries(HuliacVideo PRIVATE
    ${FFMPEG_STATIC_LDFLAGS}
    snappy
    d3d11 dxgi ole32 bcrypt
)
set_target_properties(HuliacVideo PROPERTIES PREFIX "" OUTPUT_NAME "HuliacVideo")
