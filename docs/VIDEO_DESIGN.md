# 영상 재생기 설계

전시 앱에서 영상을 다루는 기능을 Template 안의 한 가지 API로 모으기 위한 설계입니다. 단계마다 구현하면서 이 문서를 고쳐 갑니다.

- 상태: 1단계(공통 API + `UnityVideoBackend`)는 26.12.6-1에 넣음. 다음은 2단계(네이티브 DLL + FFmpeg 일반 경로)(2026-12-06)
- 대상 플랫폼: Windows 스탠드얼론(x64)과 Windows Editor, 그래픽 API는 Direct3D 11
- 참고: 상용 플레이어 AVPro Video의 **기능 목록과 사용 흐름**만 참고합니다. 그 제품의 코드·DLL은 복사하거나 디컴파일하지 않고, 공개 스펙(HAP)과 오픈소스 라이선스 코드(FFmpeg LGPL 빌드 등)만 씁니다.

## 왜 만드는가

- 지금 `VideoManager` 는 Unity `VideoPlayer` 를 감싼 것이라 코덱이 OS의 Media Foundation 기본 동작에 묶이고(Windows에서 WebM은 mp4로 바꿔 두어야 했음), 프레임 단위 탐색이 정확하지 않으며, 현재 보이는 그림이 몇 번째 프레임인지 알기 어렵습니다.
- 받는 영상의 코덱이 거의 모든 종류이고, 특히 WebM(VP8·VP9)을 많이 씁니다. OS 코덱에 기대면 현장 PC마다 재생 여부가 달라집니다.
- 4K·고프레임·정확한 탐색이 필요한 화면은 HAP 코덱이 맞는데, Unity에는 HAP 디코더가 없습니다.
- 상용 플레이어는 라이선스를 프로젝트마다 관리해야 하고, 쓰는 기능은 그중 일부입니다.

## 필요한 기능

상용 플레이어의 기능 목록에서 전시 앱에 필요한 것만 골랐습니다.

| 분류 | 넣음 | 뺌 |
|---|---|---|
| 열기 | 파일 경로(StreamingAssets 기준 상대 경로, 절대 경로), 미리 열어 두기, 첫 프레임 표시 | 메모리 버퍼에서 열기, HTTP 헤더, DRM, 미디어 캐시 |
| 재생 제어 | 재생·일시 정지·정지·처음으로, 반복, 배속, 음량·음소거 | 좌우 밸런스, 외부 재생(AirPlay) |
| 탐색 | 시간 탐색, **정확한 프레임 탐색**, 빠른 탐색(가까운 키프레임), 탐색 완료 대기 | 허용 오차 탐색(빠른 탐색으로 대신) |
| 정보 | 길이, 프레임 수, 프레임레이트, 해상도, 오디오 유무, **지금 보이는 그림의 프레임 번호** | 스트림 대역폭, 타임드 메타데이터 |
| 이벤트 | 메타데이터 준비, 재생 준비, 시작, 첫 프레임 표시, 끝남, 반복됨, 일시 정지·재개, 탐색 시작·완료, 오류, 닫힘 | 자막·텍스트 트랙, 버퍼링·끊김, 해상도 변경, 스트림 관련 |
| 화면 출력 | RawImage, 머티리얼 속성, RenderTexture로 복사(알파 포함) | IMGUI, 카메라 Far Plane, 메시 직접 적용, 스테레오(VR) |
| 오디오 | Unity AudioSource로 출력(필요하면 WASAPI 직접 출력) | 360도 공간 음향, 다채널 믹서 |
| 연속 재생 | 끊김 없는 반복(기존 `SeamlessVideoLoop` 일반화), 재생 목록·크로스페이드 | |
| 기타 | 프레임 한 장 추출(썸네일), 재생 통계(끊긴 프레임·디코드 시간), 외부 시계에 맞추기(여러 PC 동기화) | 스트리밍(HLS·RTSP), WebGL·Android·macOS 백엔드 |

## 구조

재생기 본체와 화면 출력을 나누고, 실제 디코딩은 갈아 끼우는 백엔드가 맡습니다.

```
Runtime/Video/                     네임스페이스 HuliacDev.Video
├─ MoviePlayer                     MonoBehaviour. 열기·재생·탐색·이벤트를 내보내는 유일한 공개 진입점
├─ MovieTypes                      MovieOpenOptions(백엔드 선택, 반복, 자동 재생, 오디오 출력, 열기 시간 제한),
│                                  MovieInfo · MovieState · MovieEvent · MovieTextureLayout
├─ Display/
│  ├─ MovieRawImage                RawImage에 텍스처 적용(위아래 뒤집기는 uvRect로)
│  ├─ MovieToMaterial              지정한 머티리얼 속성에 텍스처 적용(MaterialPropertyBlock)
│  └─ MovieToRenderTexture         새 그림이 올라올 때만 RGBA RenderTexture로 복사
├─ Playlist/MoviePlaylist          (4단계) 재생기 두 개로 끊김 없는 반복·크로스페이드
├─ Backends/
│  ├─ IMovieBackend                내부 인터페이스(공개하지 않음)
│  ├─ UnityVideoBackend            Unity VideoPlayer(APIOnly) 감쌈. 네이티브 DLL 없이 동작
│  └─ FfmpegBackend                (2단계) FFmpeg로 파일을 읽어 코덱에 따라 두 경로로 나눔. 네이티브 DLL 사용
│                                    · (3단계) HAP 계열: 프레임 묶음을 꺼내 직접 풀어 GPU 블록 압축 텍스처로
│                                    · 그 밖의 코덱: FFmpeg 디코더(가능하면 D3D11VA 하드웨어 디코딩)
├─ Native/HuliacVideoNative        (2단계) P/Invoke 선언, DLL 버전 확인
└─ Shaders/                        YUV 평면(+알파) → RGBA 변환(2단계), HAP Q(YCoCg) → RGBA 변환(3단계)
Runtime/Plugins/Windows/x86_64/HuliacVideo.dll   빌드한 네이티브 DLL(FFmpeg 정적 링크, Editor·Standalone Win64만 가져옴)
Native~/                           C++ 소스, FFmpeg 빌드 스크립트·설정. Unity가 가져오지 않는 폴더
```

### MoviePlayer 공개 API

```csharp
public sealed class MoviePlayer : MonoBehaviour
{
    // 열기·닫기
    public UniTask<bool> OpenAsync(string path, MovieOpenOptions options, CancellationToken cancellationToken);
    public void Close();

    // 재생 제어
    public void Play();
    public void Pause();
    public void Stop();                 // 처음 프레임으로 돌아가 멈춤
    public bool IsLooping { get; set; }
    public float PlaybackRate { get; set; }
    public float Volume { get; set; }
    public bool IsMuted { get; set; }

    // 탐색. 완료는 "그 프레임의 그림이 Texture에 올라온 때"
    public UniTask<bool> SeekAsync(double seconds, CancellationToken cancellationToken);
    public UniTask<bool> SeekToFrameAsync(long frame, CancellationToken cancellationToken);

    // 정보
    public MovieInfo Info { get; }                 // 길이, 프레임 수, 프레임레이트, 해상도, 오디오 유무
    public ReadOnlyReactiveProperty<MovieState> State { get; }
    public bool IsPrepared { get; }
    public bool IsPlaying { get; }
    public bool IsSeeking { get; }
    public MovieBackendKind ActiveBackend { get; }
    public string OpenedPath { get; }
    public string LastError { get; }
    public double CurrentTime { get; }             // 지금 보이는 그림의 시각(CurrentFrame / 프레임레이트)
    public long CurrentFrame { get; }              // 지금 보이는 그림의 프레임 번호. 그림이 없으면 -1
    public Texture Texture { get; }                // 늘 RGBA 텍스처
    public MovieTextureLayout TextureLayout { get; }  // 위아래 뒤집힘, 알파 유무
    public int TextureUpdateCount { get; }         // 새 그림이 올라올 때마다 늘어남

    // 이벤트(R3)
    public Observable<MovieEvent> Events { get; }
}
```

- FFmpeg 백엔드는 디코딩 결과를 YUV 평면 텍스처나(일반 경로) 블록 압축 텍스처로(HAP 경로) GPU에 올린 뒤, 백엔드 안에서 셰이더로 RGBA RenderTexture에 한 번 그려 `Texture` 로 내보냅니다. 출력 컴포넌트와 프로젝트 코드는 색 형식을 몰라도 됩니다(`MovieTextureLayout.Format` 은 지금 `Rgba` 하나).
- 빠른 탐색(가까운 키프레임에서 멈춤, `SeekFast`)은 FFmpeg 백엔드를 넣은 뒤 필요하면 더합니다.
- 상용 플레이어에서 가장 불편했던 점은 "디코더 시계"와 "화면에 올라온 그림"이 어긋나 프레임 번호를 텍스처 타임스탬프로 다시 계산해야 하던 것입니다. 이 설계는 `CurrentTime`·`CurrentFrame` 을 처음부터 **보이는 그림 기준**으로 정의하고, 탐색 완료도 그 그림이 올라온 때로 정합니다.
- 오류는 예외 대신 `bool` 반환과 `MovieEventType.Error` 알림(`MovieEvent.Message` 에 사유)과 `LastError` 로 알리고, ZLogger로 남깁니다(기존 `VideoManager` 와 같은 방식).
- 전역 이벤트가 필요한 프로젝트는 `Events` 를 구독해 MessagePipe로 다시 내보냅니다. 재생기마다 MessagePipe 브로커를 만들지는 않습니다.

### 백엔드 고르기

`MovieOpenOptions.Backend` 가 `Auto` 이면 아래 순서로 고릅니다.

1. 네이티브 DLL을 불러왔고 버전이 맞으면 `FfmpegBackend`. 코덱별 경로는 백엔드 안에서 고릅니다.
2. 네이티브 DLL을 불러오지 못했거나 버전이 맞지 않으면 경고를 남기고 `UnityVideoBackend`

| | UnityVideoBackend | FfmpegBackend: HAP 경로 | FfmpegBackend: 일반 경로 |
|---|---|---|---|
| 코덱 | OS·Unity가 지원하는 것(H.264, VP8 등) | HAP, HAP Alpha, HAP Q, HAP Q Alpha, HAP R | H.264, H.265, VP8, VP9, AV1, ProRes, MPEG-4/2, MJPEG, DNxHD 등(빌드에 켠 것) |
| 컨테이너 | mp4, webm 일부 | mov | mp4, mov, webm/mkv, avi, ts |
| 알파 | VP8 WebM 일부 | HAP Alpha, HAP Q Alpha | VP8·VP9 WebM 알파(libvpx), ProRes 4444 |
| 프레임 탐색 | 근사 | 정확(모든 프레임이 키프레임) | 정확(키프레임부터 다시 디코딩) |
| 오디오 | 있음 | mov 안의 PCM 트랙 | AAC, MP3, Opus, Vorbis, FLAC, PCM 등 |
| 디코딩 위치 | Unity 내부 | CPU(Snappy) → GPU 블록 압축 텍스처 그대로 | H.264·H.265·VP9·AV1은 GPU(D3D11VA), 나머지는 CPU 다중 스레드 |
| 네이티브 DLL | 필요 없음 | 필요 | 필요 |

`UnityVideoBackend` 는 보이는 그림 번호를 `VideoPlayer.frameReady` 로 받습니다(`VideoPlayer.frame` 은 탐색 목표로 먼저 바뀌어 쓰지 않음). VideoPlayer는 끝나지 않은 탐색 위에 다시 탐색하면 뒤 요청을 버리거나 앞 탐색의 완료 알림이 섞이므로, 앞 탐색의 seekCompleted가 오기 전(3초까지)에 들어온 목표는 그때까지 기다렸다 보냅니다. seekCompleted 뒤 새 그림이 오지 않으면 0.5초 뒤 끝난 것으로 봅니다. 프레임 제한 없이 수천 fps로 도는 batchmode에서는 알린 번호와 텍스처 내용이 어긋날 수 있어, 시험은 60fps로 묶어 돌립니다. 부하가 크면 텍스처가 늦게 바뀔 수 있어 `MovieToRenderTexture` 는 이 백엔드일 때 새 그림 뒤 0.2초 동안 더 복사합니다.

HAP를 FFmpeg의 HAP 디코더로 풀지 않는 이유: 그 디코더는 CPU에서 RGBA로 풀어 버려, GPU에 블록 압축 그대로 올리는 HAP의 장점(낮은 CPU·대역폭)이 사라집니다. FFmpeg는 파일에서 프레임 묶음을 꺼내는 데만 씁니다.

## 네이티브 DLL

- 이름 `HuliacVideo.dll`, C++17, CMake로 빌드합니다. 소스는 `Native~/` 에 두고, 빌드한 DLL을 `Runtime/Plugins/Windows/x86_64/` 에 커밋합니다. FFmpeg와 외부 디코더 라이브러리는 이 DLL 안에 정적 링크해 파일 하나로 둡니다.
- Unity 네이티브 플러그인 인터페이스(`IUnityInterfaces`·`IUnityGraphicsD3D11`)로 Unity의 D3D11 장치를 받아, 텍스처를 네이티브에서 만들고 `Texture2D.CreateExternalTexture` 로 Unity에 넘깁니다. 텍스처 갱신은 `GL.IssuePluginEvent` 로 렌더 스레드에서 합니다.
- 디코딩·파일 읽기는 작업 스레드에서 하고, 메인 스레드는 "몇 번째 프레임을 보여 달라"만 보냅니다. 메인 스레드에서 할당·복사를 하지 않습니다.
- **DLL 버전 확인**: `HV_GetVersion()` 을 C# 쪽이 기대하는 값과 비교해 다르면 오류를 남기고 `UnityVideoBackend` 로 내려갑니다. Unity는 한 번 불러온 네이티브 DLL을 내리지 못하므로, DLL이 바뀐 Template 버전으로 올린 뒤에는 Editor를 다시 켜야 합니다. CHANGELOG에서 DLL이 바뀐 버전에는 이 안내를 적습니다.
- 네이티브 오류는 앱 전체를 끝낼 수 있으므로, 경계에서 모든 C++ 예외를 잡아 오류 코드로 돌려줍니다.

### FFmpeg 빌드

- `configure --disable-everything` 로 모두 끈 뒤 필요한 것만 켭니다. 설정은 `Native~/ffmpeg/` 의 빌드 스크립트 하나에 모아 두고, 코덱을 더할 때는 그 목록만 고칩니다.
  - 디먹서: `mov`(mp4·mov), `matroska`(webm·mkv), `avi`, `mpegts`
  - 비디오 디코더: `h264`, `hevc`, `vp8`, `vp9`, `av1`(하드웨어), `prores`, `mpeg4`, `mpeg2video`, `mjpeg`, `dnxhd`, 외부 `libvpx_vp8`·`libvpx_vp9`(알파), `libdav1d`(AV1 소프트웨어)
  - 오디오 디코더: `aac`, `mp3`, `opus`, `vorbis`, `flac`, `pcm_*`, `ac3`
  - 하드웨어: `--enable-d3d11va`, `h264_d3d11va2`·`hevc_d3d11va2`·`vp9_d3d11va2`·`av1_d3d11va2`
  - 그 밖: `swresample`(오디오 형식 변환), 프로토콜은 `file` 만. `swscale`·`avfilter`·`avdevice`·네트워크·프로그램은 뺌
- **라이선스**: `--enable-gpl`·`--enable-nonfree` 를 쓰지 않아 LGPL 빌드로 만듭니다. libvpx·dav1d는 BSD 계열이라 함께 넣을 수 있습니다. 정적 링크라도 이 저장소가 소스와 빌드 스크립트를 공개하므로 LGPL의 다시 링크 조건을 지킬 수 있습니다. 쓴 라이브러리와 라이선스 전문은 `Third Party Notices.md` 에 적습니다.
- H.264·H.265 등은 코덱 특허가 있습니다. 사내 전시 앱에 쓰는 범위에서는 따로 정하지 않지만, 외부에 판매·배포할 때는 확인합니다.
- 빌드 환경은 MSYS2 CLANG64(clang·make·cmake)입니다. FFmpeg 9.1 정적 라이브러리 빌드는 약 2분이 걸립니다. DLL 크기는 첫 빌드 때 이 문서에 적습니다(추정: 10~20 MB).

### 일반 경로(FFmpeg 디코더)

- `avformat` 으로 파일을 열고, 비디오·오디오 패킷을 작업 스레드에서 읽어 각각의 디코더로 보냅니다.
- 하드웨어 디코딩은 FFmpeg의 D3D11VA 장치 문맥에 **Unity의 D3D11 장치**를 넘겨, 디코딩한 NV12 텍스처를 복사 없이 씁니다. NV12의 두 평면을 각각 R8·R8G8 셰이더 리소스 뷰로 Unity에 넘기고 셰이더로 RGB로 바꿉니다. GPU가 그 코덱을 지원하지 않으면 소프트웨어 디코딩으로 내려갑니다.
- 소프트웨어 디코딩 결과(YUV420P 등)는 평면별 텍스처로 올리고 셰이더로 변환합니다. 알파가 있는 WebM은 libvpx가 내놓는 알파 평면을 한 장 더 올립니다.
- 정확한 탐색은 직전 키프레임으로 옮긴 뒤 목표 프레임까지 디코딩하고 버립니다. 빠른 탐색은 키프레임에서 멈춥니다.
- 오디오는 `swresample` 로 float 스테레오(또는 원래 채널)로 바꿔, 1차로 Unity `AudioSource` 의 `OnAudioFilterRead` 로 넘깁니다. 영상 시계는 오디오 시계에 맞춥니다. WASAPI 직접 출력은 지연이 문제가 되면 더합니다.

### HAP 경로

- FFmpeg `mov` 디먹서로 프레임 묶음(패킷)만 꺼냅니다. MOV 파서를 따로 만들지 않습니다.
- 프레임 데이터는 HAP 공개 스펙대로 섹션 헤더를 읽고 Snappy를 풀어(청크가 여럿이면 작업 스레드에서 나눠 풂) DXT1·DXT5·BC7 블록을 그대로 GPU 텍스처에 올립니다. HAP Q는 YCoCg를 담은 DXT5라 셰이더로 RGB로 바꾸고, HAP Q Alpha는 텍스처 두 장을 씁니다.
- 앞뒤 몇 프레임을 미리 읽어 두는 링 버퍼를 둡니다. 모든 프레임이 키프레임이라 탐색은 해당 프레임을 읽기만 하면 됩니다.
- 4K HAP는 초당 수백 MB를 읽으므로 SSD(NVMe)에 두어야 합니다. HDD에서는 제 속도가 나지 않습니다.
- 참고할 오픈소스: Vidvox HAP 레퍼런스 구현(BSD 계열), Google Snappy(BSD-3). 들여온 코드의 라이선스는 `Third Party Notices.md` 에 적습니다.

### Media Foundation을 쓰지 않는 이유

OS에 들어 있어 DLL이 작고 라이선스 걱정이 없지만, WebM(VP8·VP9)·ProRes 등을 OS 확장 없이 재생할 수 없고 H.265도 현장 PC에 "HEVC 비디오 확장"이 있어야 합니다. 코덱을 거의 다 받아야 하므로 FFmpeg 하나로 모읍니다.

## 기존 VideoManager와의 관계

- 1단계에서는 `VideoManager` 를 그대로 두고 `HuliacDev.Video` 를 나란히 추가합니다. 기존 프로젝트는 고칠 것이 없습니다(Breaking 없음).
- `SeamlessVideoLoop` 의 번갈아 재생 방식은 `MoviePlaylist` 로 옮겨 일반화합니다.
- 새 API가 기존 쓰임새(준비 후 재생, 끊김 없는 반복, RenderTexture 연결)를 모두 대신하게 되면 `VideoManager` 에 `[Obsolete]` 를 붙이고, 한동안 지난 뒤 지웁니다. 그때 CHANGELOG에 **Breaking:** 으로 옮기는 방법을 적습니다.

## 단계

각 단계는 브랜치 → PR → 머지로 따로 내보내고, 패키지 버전과 CHANGELOG를 올립니다.

1. **공통 API + UnityVideoBackend**: `MoviePlayer`, 출력 컴포넌트 3종, `MovieEvent`, 백엔드 인터페이스. 확인: 사용하는 프로젝트에서 열기·재생·반복·배속·탐색·이벤트 순서, PlayMode 테스트.
2. **네이티브 DLL 뼈대 + FFmpeg 빌드 + 일반 경로(비디오)**: MSYS2 빌드 스크립트, 버전 확인, D3D11 텍스처 넘기기, D3D11VA 하드웨어 디코딩, 소프트웨어 디코딩 + 셰이더 변환, WebM 알파. 확인: 코덱별 시험 영상 재생, 4K 30·60fps 재생 시간(메인 스레드·렌더 스레드), 프레임 탐색 정확도 자동 테스트.
3. **HAP 경로 + 오디오**: HAP 전 계열, 오디오 디코딩과 `AudioSource` 출력, 오디오 시계 동기화. 확인: 2단계와 같은 측정, 오디오·영상 어긋남.
4. **부가 기능**: `MoviePlaylist`(크로스페이드), 프레임 추출, 재생 통계, 외부 시계 동기화. `VideoManager` 사용처를 옮긴 뒤 `[Obsolete]`.

## 시험 방법

- 시험 영상은 ffmpeg로 만듭니다. 64×64~256×256, 2~3초 크기로 만들어 저장소에 넣어도 수십 KB입니다.
  - 프레임마다 번호를 색 블록(이진 패턴)으로 그려 넣고, 테스트에서 텍스처를 읽어 번호를 되읽어 정확한 프레임인지 확인합니다.
  - 코덱별로 만듭니다: `-c:v hap -format hap`·`hap_alpha`·`hap_q`, `-c:v libx264`(키프레임 간격을 길게 해 탐색 시험), `-c:v libx265`, `-c:v libvpx`·`libvpx-vp9`(WebM, 알파 포함 `-pix_fmt yuva420p`), `-c:v libaom-av1`, `-c:v prores_ks -profile:v 4444`.
  - 시험 영상을 만드는 ffmpeg는 GPL 빌드여도 됩니다(앱에 넣지 않음).
- 성능(4K)은 큰 파일이 필요하므로 저장소에 넣지 않고, 사용하는 프로젝트에서 Unity Profiler로 잽니다.
- Template은 Unity 프로젝트가 아니므로 테스트는 이 패키지를 `file:` 로 참조하고 `testables` 에 넣은 시험용 프로젝트에서 batchmode(`-runTests -testPlatform PlayMode`)로 돌립니다.
- 1단계 시험 영상: `Tests/Runtime/Media~/frame_index_h264.mp4`(128×64, 30fps, 90프레임, 키프레임 간격 30). 위 16줄은 흰색 띠(위아래 방향 확인용), 그 아래 16픽셀 막대 8개가 프레임 번호의 비트(왼쪽이 0번 비트)입니다. 만드는 명령은 같은 폴더의 `make-test-media.sh` 에 있습니다.

## 정할 것

- 코덱 목록: 위 FFmpeg 빌드 목록에서 더하거나 뺄 것.
- D3D12: 지금 프로젝트는 모두 D3D11(자동)이라 1차에서는 지원하지 않습니다. 필요해지면 따로 정합니다.
