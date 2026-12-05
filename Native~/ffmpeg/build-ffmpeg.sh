#!/usr/bin/env bash
# HuliacVideo.dll 에 정적 링크할 FFmpeg(LGPL)를 빌드한다.
# MSYS2 CLANG64 셸에서 실행한다. 필요한 패키지는 Native~/README.md 를 본다.
# 결과: Native~/build/ffmpeg-install/{include,lib}
#
# 코덱을 더하거나 빼려면 아래 목록만 고친다. --enable-gpl, --enable-nonfree 는 쓰지 않는다(LGPL 유지).
set -euo pipefail

FFMPEG_VERSION="9.1"
SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
BUILD_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)/build"
SRC_DIR="$BUILD_ROOT/ffmpeg-$FFMPEG_VERSION"
OBJ_DIR="$BUILD_ROOT/ffmpeg-obj"
INSTALL_DIR="$BUILD_ROOT/ffmpeg-install"

DEMUXERS="mov,matroska,avi,mpegts"
VIDEO_DECODERS="h264,hevc,vp8,vp9,av1,libvpx_vp8,libvpx_vp9,libdav1d,prores,mpeg4,mpeg2video,mpeg1video,mjpeg,dnxhd"
AUDIO_DECODERS="aac,aac_latm,mp3,mp3float,mp2,opus,vorbis,flac,alac,ac3,eac3,pcm_s16le,pcm_s16be,pcm_s24le,pcm_s24be,pcm_s32le,pcm_f32le,pcm_f32be,pcm_u8"
PARSERS="h264,hevc,vp8,vp9,av1,aac,aac_latm,mpegaudio,opus,vorbis,flac,ac3,mpeg4video,mpegvideo,mjpeg,dnxhd"
# d3d11va2 hwaccel 은 d3d11va 쪽 오브젝트(dxva2_*.o)에 들어 있어 둘 다 켜야 링크된다.
HWACCELS="h264_d3d11va,h264_d3d11va2,hevc_d3d11va,hevc_d3d11va2,vp9_d3d11va,vp9_d3d11va2,av1_d3d11va,av1_d3d11va2"

mkdir -p "$BUILD_ROOT"
if [ ! -d "$SRC_DIR" ]; then
    curl -fL "https://ffmpeg.org/releases/ffmpeg-$FFMPEG_VERSION.tar.xz" -o "$BUILD_ROOT/ffmpeg-$FFMPEG_VERSION.tar.xz"
    tar -xf "$BUILD_ROOT/ffmpeg-$FFMPEG_VERSION.tar.xz" -C "$BUILD_ROOT"
fi

rm -rf "$OBJ_DIR" "$INSTALL_DIR"
mkdir -p "$OBJ_DIR"
cd "$OBJ_DIR"

"$SRC_DIR/configure" \
    --prefix="$INSTALL_DIR" \
    --target-os=mingw32 --arch=x86_64 \
    --cc=clang --cxx=clang++ --ar=llvm-ar --ranlib=llvm-ranlib --nm=llvm-nm \
    --pkg-config-flags=--static \
    --enable-static --disable-shared --enable-pic \
    --disable-everything --disable-autodetect \
    --disable-programs --disable-doc --disable-network --disable-debug \
    --disable-avdevice --disable-avfilter --disable-swscale \
    --enable-swresample \
    --enable-w32threads \
    --enable-d3d11va \
    --enable-libvpx --enable-libdav1d \
    --enable-protocol=file \
    --enable-demuxer="$DEMUXERS" \
    --enable-decoder="$VIDEO_DECODERS,$AUDIO_DECODERS" \
    --enable-parser="$PARSERS" \
    --enable-hwaccel="$HWACCELS" \
    --extra-cflags="-O2"

make -j"$(nproc)"
make install

echo "FFmpeg $FFMPEG_VERSION installed to $INSTALL_DIR"
ls -la "$INSTALL_DIR/lib"
