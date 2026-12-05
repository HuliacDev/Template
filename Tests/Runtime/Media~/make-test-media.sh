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
