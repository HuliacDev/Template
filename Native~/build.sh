#!/usr/bin/env bash
# HuliacVideo.dll 과 HuliacAudio.dll 을 빌드해 Runtime/Plugins/Windows/x86_64/ 에 복사한다.
# MSYS2 CLANG64 셸에서 실행한다. FFmpeg 정적 라이브러리가 없으면 ffmpeg/build-ffmpeg.sh 를 먼저 돌린다.
#
#   UNITY_PLUGIN_API_DIR=".../Editor/Data/PluginAPI" bash build.sh
#
# UNITY_PLUGIN_API_DIR 를 주지 않으면 Unity Hub 기본 설치 폴더에서 가장 최근 2022.3 Editor 를 찾는다.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")" && pwd)"
BUILD="$ROOT/build"
OUT="$ROOT/../Runtime/Plugins/Windows/x86_64"

if [ -z "${UNITY_PLUGIN_API_DIR:-}" ]; then
    while IFS= read -r editor; do
        if [ -f "$editor/Editor/Data/PluginAPI/IUnityGraphicsD3D11.h" ]; then
            UNITY_PLUGIN_API_DIR="$editor/Editor/Data/PluginAPI"
            break
        fi
    done < <(ls -d "/c/Program Files/Unity/Hub/Editor/2022.3."* 2>/dev/null | sort -V -r)
fi

if [ -z "${UNITY_PLUGIN_API_DIR:-}" ]; then
    echo "UNITY_PLUGIN_API_DIR 를 찾지 못했습니다. Unity Editor 의 Editor/Data/PluginAPI 경로를 넘겨 주세요." >&2
    exit 1
fi

if [ ! -f "$BUILD/ffmpeg-install/lib/libavcodec.a" ]; then
    bash "$ROOT/ffmpeg/build-ffmpeg.sh"
fi

cmake -S "$ROOT" -B "$BUILD/cmake" -G Ninja \
    -DCMAKE_BUILD_TYPE=Release \
    -DCMAKE_C_COMPILER=clang -DCMAKE_CXX_COMPILER=clang++ \
    -DUNITY_PLUGIN_API_DIR="$UNITY_PLUGIN_API_DIR"
cmake --build "$BUILD/cmake"

mkdir -p "$OUT"
for dll in HuliacVideo HuliacAudio; do
    cp "$BUILD/cmake/$dll.dll" "$OUT/$dll.dll"
    llvm-strip --strip-unneeded "$OUT/$dll.dll"
    ls -l "$OUT/$dll.dll"
done
