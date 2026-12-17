# 네이티브 DLL (HuliacVideo, HuliacAudio)

영상 재생기의 FFmpeg 백엔드(`Runtime/Video/Backends/FfmpegBackend.cs`)가 쓰는 `HuliacVideo.dll` 과, `SoundManager` 가 카테고리 소리를 고른 출력 장치로 보낼 때 쓰는 `HuliacAudio.dll`(`Runtime/UI/Sound/`, Windows 오디오 WASAPI 공유 모드)의 소스와 빌드 스크립트입니다. 이 폴더는 이름이 `~` 로 끝나 Unity가 가져오지 않습니다. 빌드한 DLL은 `Runtime/Plugins/Windows/x86_64/HuliacVideo.dll`·`HuliacAudio.dll` 에 커밋돼 있어, 패키지를 쓰는 프로젝트는 다시 빌드할 필요가 없습니다.

- 대상: Windows x64, Direct3D 11 (Editor와 스탠드얼론)
- FFmpeg 9.1(LGPL, `--enable-gpl` 없음), libvpx, dav1d, Snappy(HAP), C++ 런타임을 DLL 하나에 정적 링크합니다. 크기는 약 13.9MB입니다.
- 라이선스 원문은 `licenses/`, 고지는 패키지 루트의 `Third Party Notices.md` 에 있습니다.

## 폴더

| 경로 | 내용 |
|---|---|
| `src/hv_api.h` | C#(P/Invoke)에 내보내는 함수·구조체. `Runtime/Video/Backends/FfmpegNative.cs` 와 배치를 맞춥니다 |
| `src/plugin.cpp` | Unity 플러그인 진입점, 영상 번호 관리, 렌더 이벤트 |
| `src/movie.h`, `src/movie.cpp` | 영상 하나: 작업 스레드에서 열기·디코딩(소프트웨어, 옵션으로 D3D11VA)·탐색, 렌더 스레드에서 YUV 평면·블록 압축 텍스처 갱신 |
| `src/audio/ha_api.h`, `src/audio/ha_output.cpp` | `HuliacAudio.dll`: 출력 장치 목록, 고른 장치로 내보내는 출력(링 버퍼, 장치가 사라지면 다시 열기, 시계 차이 보정). `Runtime/UI/Sound/AudioOutputNative.cs` 와 배치를 맞춥니다. FFmpeg·Unity 헤더를 쓰지 않습니다 |
| `src/hap.h`, `src/hap.cpp` | HAP 프레임(공개 스펙)의 섹션을 읽고 압축을 풀어 블록 데이터로(청크는 공용 작업 스레드로 나눠 풂) |
| `ffmpeg/build-ffmpeg.sh` | FFmpeg 소스를 받아 정적 라이브러리로 빌드(켜는 코덱·컨테이너 목록) |
| `build.sh`, `CMakeLists.txt` | DLL을 빌드해 `Runtime/Plugins/Windows/x86_64/` 에 복사 |
| `licenses/` | 정적 링크한 라이브러리의 라이선스 원문 |
| `build/` | 빌드 중간물(git 제외) |

## 빌드

1. [MSYS2](https://www.msys2.org/)를 설치하고 MSYS2 셸에서 필요한 패키지를 설치합니다.

   ```bash
   pacman -S --needed make diffutils mingw-w64-clang-x86_64-clang mingw-w64-clang-x86_64-lld \
       mingw-w64-clang-x86_64-cmake mingw-w64-clang-x86_64-ninja mingw-w64-clang-x86_64-nasm \
       mingw-w64-clang-x86_64-pkgconf mingw-w64-clang-x86_64-libvpx mingw-w64-clang-x86_64-dav1d \
       mingw-w64-clang-x86_64-snappy
   ```

2. Unity를 닫습니다. 열려 있으면 DLL 파일이 잠겨 복사가 실패합니다. Unity는 한 번 불러온 네이티브 DLL을 내리지 못하므로, 새 DLL은 Editor를 다시 켜야 쓰입니다.
3. CLANG64 셸에서 빌드합니다. FFmpeg는 처음 한 번만 빌드하고(`build/ffmpeg-install` 이 있으면 건너뜀), Unity 플러그인 헤더는 Unity Hub 기본 설치 폴더의 최신 2022.3 Editor에서 찾습니다.

   ```bash
   cd <패키지 폴더>/Native~
   bash build.sh
   # 다른 Editor 헤더를 쓰려면
   UNITY_PLUGIN_API_DIR="/c/Program Files/Unity/Hub/Editor/<버전>/Editor/Data/PluginAPI" bash build.sh
   ```

   PowerShell에서 바로 부를 때:

   ```powershell
   $env:MSYSTEM = "CLANG64"; $env:CHERE_INVOKING = "1"; C:\msys64\usr\bin\bash.exe -lc "cd '<패키지 폴더>/Native~' && bash build.sh"
   ```

4. 코덱·컨테이너를 더하거나 빼려면 `ffmpeg/build-ffmpeg.sh` 의 목록을 고치고 `build/ffmpeg-install` 을 지운 뒤 다시 빌드합니다. `--enable-gpl`·`--enable-nonfree` 는 쓰지 않습니다(LGPL 유지).

## 바꾼 FFmpeg로 다시 링크하기 (LGPL)

바꾼 FFmpeg 소스를 `build-ffmpeg.sh` 의 `SRC_DIR`(`build/ffmpeg-9.1`) 자리에 두고(또는 `FFMPEG_VERSION` 과 받는 주소를 바꾸고) `build/ffmpeg-install` 을 지운 뒤 `bash build.sh` 를 돌리면 같은 방법으로 DLL이 다시 만들어집니다.

## 함수·구조체를 바꿀 때

`src/hv_api.h` 의 `HV_VERSION` 과 `FfmpegNative.ExpectedVersion` 을 함께 올립니다. 버전이 다르면 C# 쪽이 DLL을 쓰지 않고 Unity VideoPlayer 백엔드로 내려갑니다. `HuliacAudio.dll` 은 `src/audio/ha_api.h` 의 `HA_VERSION` 과 `AudioOutputNative.ExpectedVersion` 을 함께 올리며, 다르면 출력 장치를 고르지 않고 모든 소리를 기본 장치로 냅니다. CHANGELOG에는 "Editor를 다시 켜야 함"을 적습니다.
