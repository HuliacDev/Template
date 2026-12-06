#!/usr/bin/env bash
# 영상 재생기 테스트용 영상을 만든다(ffmpeg 필요, GPL 빌드여도 됨 — 앱에 넣지 않음).
# 128x64, 30fps, 90프레임(3초). 위 16줄은 흰색(위아래 방향 확인), 그 아래는 16픽셀 폭 막대 8개로 프레임 번호를 이진수로 그림
# (왼쪽 막대가 가장 낮은 비트, 흰색 = 1). 테스트는 텍스처를 읽어 지금 보이는 그림의 프레임 번호를 되읽는다.
set -euo pipefail
cd "$(dirname "$0")"

PATTERN="geq=lum='if(lt(Y,16),255,255*mod(floor(N/pow(2,floor(X/16))),2))':cb=128:cr=128"
SOURCE="color=c=black:s=128x64:r=30:d=3,format=yuv420p,$PATTERN"

# H.264: 키프레임 간격 30(1초)이라 탐색 시 키프레임부터 다시 디코딩해야 함
ffmpeg -y -v error -f lavfi -i "$SOURCE" -c:v libx264 -preset veryslow -crf 12 -g 30 -bf 0 -pix_fmt yuv420p -movflags +faststart frame_index_h264.mp4

# 아래는 FFmpeg 백엔드용. 같은 그림에 알파를 넣은 것은 왼쪽 64픽셀(0~3번 비트 막대)만 불투명, 오른쪽은 투명.
ALPHA_SOURCE="color=c=black:s=128x64:r=30:d=3,format=yuva420p,$PATTERN:a='if(lt(X,64),255,0)'"
ALPHA444_SOURCE="color=c=black:s=128x64:r=30:d=3,format=yuva444p,$PATTERN:a='if(lt(X,64),255,0)'"

# VP8·VP9 WebM 알파(libvpx 가 알파를 별도 스트림으로 넣음)
ffmpeg -y -v error -f lavfi -i "$ALPHA_SOURCE" -c:v libvpx -crf 4 -b:v 0 -g 30 -auto-alt-ref 0 -pix_fmt yuva420p frame_index_vp8_alpha.webm
ffmpeg -y -v error -f lavfi -i "$ALPHA_SOURCE" -c:v libvpx-vp9 -crf 10 -b:v 0 -g 30 -pix_fmt yuva420p frame_index_vp9_alpha.webm
# VP9 10비트(16비트 칸에 값이 아래쪽 비트로 들어가는 경로)
ffmpeg -y -v error -f lavfi -i "$SOURCE" -c:v libvpx-vp9 -crf 10 -b:v 0 -g 30 -pix_fmt yuv420p10le -profile:v 2 frame_index_vp9_10bit.webm
# H.265
ffmpeg -y -v error -f lavfi -i "$SOURCE" -c:v libx265 -crf 12 -x265-params "keyint=30:min-keyint=30:bframes=0:log-level=error" -tag:v hvc1 -pix_fmt yuv420p -movflags +faststart frame_index_hevc.mp4
# AV1
ffmpeg -y -v error -f lavfi -i "$SOURCE" -c:v libsvtav1 -crf 20 -g 30 -pix_fmt yuv420p frame_index_av1.mp4
# ProRes 4444(4:4:4, 10비트, 알파)
ffmpeg -y -v error -f lavfi -i "$ALPHA444_SOURCE" -c:v prores_ks -profile:v 4444 -pix_fmt yuva444p10le frame_index_prores4444.mov

# 소리가 있는 영상: 같은 그림 + 440Hz 사인파(스테레오 48kHz, 3초)
TONE="sine=frequency=440:sample_rate=48000:duration=3"
ffmpeg -y -v error -f lavfi -i "$SOURCE" -f lavfi -i "$TONE" -filter_complex "[1:a]pan=stereo|c0=c0|c1=c0[a]" -map 0:v -map "[a]" \
    -c:v libx264 -preset veryslow -crf 12 -g 30 -bf 0 -pix_fmt yuv420p -c:a aac -b:a 64k -movflags +faststart audio_tone_aac.mp4
ffmpeg -y -v error -f lavfi -i "$SOURCE" -f lavfi -i "$TONE" -filter_complex "[1:a]pan=stereo|c0=c0|c1=c0[a]" -map 0:v -map "[a]" \
    -c:v libvpx-vp9 -crf 10 -b:v 0 -g 30 -pix_fmt yuv420p -c:a libopus -b:a 64k audio_tone_opus.webm

# HAP(모든 프레임이 키프레임, GPU 블록 압축). FFmpeg 인코더는 HAP·HAP Alpha·HAP Q 만 만듦(HAP Q Alpha·HAP R 은 못 만듦).
# 인코더가 4의 배수가 아닌 크기를 거부해, 4의 배수로 올려 잘라 내는 경로(_HvUvScale)는 시험 영상이 없음.
ffmpeg -y -v error -f lavfi -i "$SOURCE" -c:v hap -format hap frame_index_hap.mov
ffmpeg -y -v error -f lavfi -i "$ALPHA_SOURCE" -c:v hap -format hap_alpha frame_index_hap_alpha.mov
ffmpeg -y -v error -f lavfi -i "$SOURCE" -c:v hap -format hap_q frame_index_hap_q.mov
# 청크 묶음(Complex)과 압축하지 않은 HAP
ffmpeg -y -v error -f lavfi -i "$SOURCE" -c:v hap -format hap -chunks 4 frame_index_hap_chunks.mov
ffmpeg -y -v error -f lavfi -i "$SOURCE" -c:v hap -format hap -compressor none frame_index_hap_raw.mov
# 1024x512로 키운 것(같은 그림을 8배로). 하드웨어 디코딩(GPU 디코더의 최소 크기를 넘김, 8비트 NV12·10비트 P010)과
# HAP 청크를 여러 스레드로 나눠 푸는 경로(텍스처 256KB 이상)를 시험한다.
BIG_SOURCE="$SOURCE,scale=1024:512:flags=neighbor"
ffmpeg -y -v error -f lavfi -i "$BIG_SOURCE" -c:v libx264 -preset veryslow -crf 12 -g 30 -bf 0 -pix_fmt yuv420p -movflags +faststart frame_index_h264_1024.mp4
ffmpeg -y -v error -f lavfi -i "$BIG_SOURCE" -c:v libx265 -crf 12 -x265-params "keyint=30:min-keyint=30:bframes=0:log-level=error" -tag:v hvc1 -pix_fmt yuv420p10le -movflags +faststart frame_index_hevc10_1024.mp4
ffmpeg -y -v error -f lavfi -i "$BIG_SOURCE" -c:v hap -format hap_q -chunks 8 frame_index_hap_chunks_1024.mov
# HAP Q + PCM 소리
ffmpeg -y -v error -f lavfi -i "$SOURCE" -f lavfi -i "$TONE" -filter_complex "[1:a]pan=stereo|c0=c0|c1=c0[a]" -map 0:v -map "[a]" \
    -c:v hap -format hap_q -c:a pcm_s16le audio_tone_hap.mov
