# Third Party Notices

이 패키지의 `Runtime/Plugins/Windows/x86_64/HuliacVideo.dll`(영상 재생기 FFmpeg 백엔드)에는 아래 오픈소스 라이브러리가 정적으로 링크돼 있습니다. 이 DLL은 FFmpeg 백엔드를 쓰지 않아도 이 패키지를 쓰는 모든 Windows 빌드(`<앱 이름>_Data/Plugins/x86_64/HuliacVideo.dll`)에 들어가므로, 앱을 배포할 때는 이 문서와 `Native~/licenses/` 의 라이선스 원문을 함께 배포하세요(예: 앱 폴더의 `ThirdPartyNotices` 폴더나 설명서).

| 구성 요소 | 버전 | 라이선스 | 원문 |
|---|---|---|---|
| FFmpeg (libavformat, libavcodec, libavutil, libswresample) | 9.1 | LGPL 2.1 이상 | `Native~/licenses/FFmpeg-COPYING.LGPLv2.1.txt`, `FFmpeg-LICENSE.md` |
| libvpx (VP8·VP9, WebM 알파) | 1.17.0 | BSD 3-Clause, 특허 허가 | `Native~/licenses/libvpx-LICENSE.txt`, `libvpx-PATENTS.txt` |
| dav1d (AV1) | 1.5.5 | BSD 2-Clause, 특허 허가 | `Native~/licenses/dav1d-COPYING.txt`, `dav1d-PATENTS.txt` |
| Snappy (HAP 압축 풀기) | 1.3.1 | BSD 3-Clause | `Native~/licenses/snappy-COPYING.txt` |
| mingw-w64 winpthreads·런타임 시작 코드 | MSYS2 CLANG64 | MIT 계열(런타임 시작 코드는 퍼블릭 도메인·ZPL) | `Native~/licenses/winpthreads-COPYING.txt` |
| LLVM libc++ / libc++abi / libunwind / compiler-rt | MSYS2 CLANG64 | Apache 2.0 with LLVM Exception | `Native~/licenses/libc++-LICENSE.txt` |

`Runtime/Plugins/Windows/x86_64/HuliacAudio.dll`(소리 출력 장치 고르기)에는 위 표의 mingw-w64 런타임과 LLVM libc++ 만 정적으로 링크돼 있습니다(FFmpeg 등 코덱 라이브러리는 없음).

## FFmpeg (LGPL)

- FFmpeg는 `--enable-gpl`·`--enable-nonfree` 없이 빌드해 LGPL 2.1 이상 조건만 적용됩니다. 켠 구성 요소는 `Native~/ffmpeg/build-ffmpeg.sh` 에 있습니다.
- FFmpeg 소스는 <https://ffmpeg.org/releases/ffmpeg-9.1.tar.xz> 에서 받을 수 있고, 빌드 스크립트가 같은 주소에서 받아 고치지 않고 씁니다.
- LGPL은 받는 사람이 FFmpeg를 바꿔 다시 링크할 수 있어야 한다고 정합니다. `HuliacVideo.dll` 은 FFmpeg를 정적 링크하므로, 이 DLL을 감싸는 코드(`Native~/src/`)와 빌드 스크립트(`Native~/build.sh`, `Native~/CMakeLists.txt`, `Native~/ffmpeg/build-ffmpeg.sh`)를 모두 이 패키지에 넣어 두었고, 패키지는 공개 저장소 <https://github.com/HuliacDev/Template> 에서 받을 수 있습니다. 바꾼 FFmpeg로 DLL을 다시 만드는 방법은 `Native~/README.md` 에 있고, 다시 만든 DLL로 배포한 앱의 `<앱 이름>_Data/Plugins/x86_64/HuliacVideo.dll` 을 바꾸면 됩니다.
- This software uses code of [FFmpeg](https://ffmpeg.org) licensed under the [LGPLv2.1](https://www.gnu.org/licenses/old-licenses/lgpl-2.1.html) and its source can be downloaded [here](https://ffmpeg.org/releases/ffmpeg-9.1.tar.xz).

## 코덱 특허

H.264·H.265(HEVC) 같은 코덱은 나라에 따라 특허 사용료 대상일 수 있습니다. 이 패키지는 디코더 소프트웨어만 담고 있으며, 특허 허가는 따로 확인해야 합니다. VP8·VP9·AV1은 각 프로젝트의 특허 허가(`*-PATENTS.txt`)가 적용됩니다.
