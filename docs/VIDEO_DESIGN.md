# 영상 재생기 설계

전시 앱에서 영상을 다루는 기능을 Template 안의 한 가지 API로 모으기 위한 설계입니다. 단계마다 구현하면서 이 문서를 고쳐 갑니다.

- 상태: 1단계(공통 API + `UnityVideoBackend`)는 26.12.6-1, 2단계(네이티브 DLL + FFmpeg 일반 경로, 비디오만)는 26.12.6-2, 3단계 중 오디오(3a)는 26.12.6-3, HAP 경로(3b)는 26.12.6-4, 4단계 중 프레임 추출·재생 통계·외부 시계 동기화(4a)는 26.12.6-5, `MediaPlaylist`(4b)는 26.12.6-6에 넣음. 26.12.6-7에서 옛 `VideoManager`·`SeamlessVideoLoop` 를 지우고 `UIManager.SetVideo` 를 `MediaPlayer` 로 옮겼으며, 이름을 `Movie*` 에서 `Media*` 로 바꿈. 26.12.6-8에서 FFmpeg 백엔드의 끊김 없는 반복을 넣고, 26.12.6-9에서 반복할 때 영상 디코더를 이어 쓰게 함(2026-12-06)
- 대상 플랫폼: Windows 스탠드얼론(x64)과 Windows Editor, 그래픽 API는 Direct3D 11
- 참고: 상용 플레이어 AVPro Video의 **기능 목록과 사용 흐름**만 참고합니다. 그 제품의 코드·DLL은 복사하거나 디컴파일하지 않고, 공개 스펙(HAP)과 오픈소스 라이선스 코드(FFmpeg LGPL 빌드 등)만 씁니다.

## 왜 만드는가

- 옛 `VideoManager` 는 Unity `VideoPlayer` 를 감싼 것이라 코덱이 OS의 Media Foundation 기본 동작에 묶이고(Windows에서 WebM은 mp4로 바꿔 두어야 했음), 프레임 단위 탐색이 정확하지 않으며, 현재 보이는 그림이 몇 번째 프레임인지 알기 어렵습니다.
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
| 연속 재생 | 끊김 없는 반복(옛 `SeamlessVideoLoop` 일반화), 재생 목록·크로스페이드 | |
| 기타 | 프레임 한 장 추출(썸네일), 재생 통계(올라온 그림·건너뛴 프레임·초당 그림 수), 외부 시계에 맞추기(여러 PC 동기화) | 스트리밍(HLS·RTSP), WebGL·Android·macOS 백엔드 |

## 구조

재생기 본체와 화면 출력을 나누고, 실제 디코딩은 갈아 끼우는 백엔드가 맡습니다.

```
Runtime/Video/                     네임스페이스 HuliacDev.Video
├─ MediaPlayer                     MonoBehaviour. 열기·재생·탐색·이벤트를 내보내는 유일한 공개 진입점
├─ MediaTypes                      MediaOpenOptions(백엔드 선택, 반복, 자동 재생, 오디오 출력, 열기 시간 제한, 하드웨어 디코딩),
│                                  MediaInfo · MediaState · MediaEvent · MediaTextureLayout
├─ Display/
│  ├─ MediaRawImage                RawImage에 텍스처 적용(위아래 뒤집기는 uvRect로)
│  ├─ MediaToMaterial              지정한 머티리얼 속성에 텍스처 적용(MaterialPropertyBlock)
│  └─ MediaToRenderTexture         새 그림이 올라올 때만 RGBA RenderTexture로 복사(FFmpeg 백엔드는 그대로 내보냄)
├─ MediaPlaylist                   재생기 두 개로 끊김 없는 반복·크로스페이드(26.12.6-6)
├─ Backends/
│  ├─ IMediaBackend                내부 인터페이스(공개하지 않음)
│  ├─ UnityVideoBackend            Unity VideoPlayer(APIOnly) 감쌈. 네이티브 DLL 없이 동작
│  ├─ FfmpegBackend                FFmpeg로 파일을 읽어 코덱에 따라 두 경로로 나눔. 네이티브 DLL 사용. 재생 시계를 맡음
│  │                                 · (3단계) HAP 계열: 프레임 묶음을 꺼내 직접 풀어 GPU 블록 압축 텍스처로
│  │                                 · 그 밖의 코덱: FFmpeg 소프트웨어 디코더, 옵션을 켜면 D3D11VA 하드웨어 디코딩
│  └─ FfmpegNative                 P/Invoke 선언, DLL 버전·그래픽 API 확인(IsAvailable)
└─ Resources/HuliacDev/YuvToRgba.shader YUV 평면(+알파) → RGBA 변환. (3단계) HAP Q(YCoCg) → RGBA 변환
Runtime/Plugins/Windows/x86_64/HuliacVideo.dll   빌드한 네이티브 DLL(FFmpeg 정적 링크, Editor·Standalone Win64만 가져옴)
Native~/                           C++ 소스, FFmpeg 빌드 스크립트·설정. Unity가 가져오지 않는 폴더
```

### MediaPlayer 공개 API

```csharp
public sealed class MediaPlayer : MonoBehaviour
{
    // 열기·닫기
    public UniTask<bool> OpenAsync(string path, MediaOpenOptions options, CancellationToken cancellationToken);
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
    public MediaInfo Info { get; }                 // 길이, 프레임 수, 프레임레이트, 해상도, 오디오 유무
    public ReadOnlyReactiveProperty<MediaState> State { get; }
    public bool IsPrepared { get; }
    public bool IsPlaying { get; }
    public bool IsSeeking { get; }
    public MediaBackendKind ActiveBackend { get; }
    public string OpenedPath { get; }
    public string LastError { get; }
    public double CurrentTime { get; }             // 지금 보이는 그림의 시각(CurrentFrame / 프레임레이트)
    public long CurrentFrame { get; }              // 지금 보이는 그림의 프레임 번호. 그림이 없으면 -1. FFmpeg 백엔드는 재생 중에 한 프레임 늦게 읽힐 수 있음(멈춤·탐색 완료 뒤에는 같음)
    public Texture Texture { get; }                // 늘 RGBA 텍스처
    public MediaTextureLayout TextureLayout { get; }  // 위아래 뒤집힘, 알파 유무
    public int TextureUpdateCount { get; }         // 새 그림이 올라올 때마다 늘어남

    // 이벤트(R3)
    public Observable<MediaEvent> Events { get; }
}
```

- FFmpeg 백엔드는 디코딩 결과를 YUV 평면 텍스처나(일반 경로) 블록 압축 텍스처로(HAP 경로) GPU에 올린 뒤, 백엔드 안에서 셰이더로 RGBA RenderTexture에 한 번 그려 `Texture` 로 내보냅니다. 출력 컴포넌트와 프로젝트 코드는 색 형식을 몰라도 됩니다(`MediaTextureLayout.Format` 은 지금 `Rgba` 하나).
- 빠른 탐색(가까운 키프레임에서 멈춤, `SeekFast`)은 FFmpeg 백엔드를 넣은 뒤 필요하면 더합니다.
- 상용 플레이어에서 가장 불편했던 점은 "디코더 시계"와 "화면에 올라온 그림"이 어긋나 프레임 번호를 텍스처 타임스탬프로 다시 계산해야 하던 것입니다. 이 설계는 `CurrentTime`·`CurrentFrame` 을 처음부터 **보이는 그림 기준**으로 정의하고, 탐색 완료도 그 그림이 올라온 때로 정합니다.
- 오류는 예외 대신 `bool` 반환과 `MediaEventType.Error` 알림(`MediaEvent.Message` 에 사유)과 `LastError` 로 알리고, ZLogger로 남깁니다(옛 `VideoManager` 와 같은 방식).
- 전역 이벤트가 필요한 프로젝트는 `Events` 를 구독해 MessagePipe로 다시 내보냅니다. 재생기마다 MessagePipe 브로커를 만들지는 않습니다.

### 백엔드 고르기

- `Ffmpeg`: 네이티브 DLL을 불러왔고 버전이 맞고 그래픽 API가 Direct3D 11이면 `FfmpegBackend`. 코덱별 경로는 백엔드 안에서 고릅니다. 아니면 경고를 남기고 `UnityVideoBackend`.
- `UnityVideo`: 늘 `UnityVideoBackend`.
- `Auto`: `Ffmpeg` 와 같은 순서로 고르되, 쓸 수 없을 때 경고를 남기지 않습니다(26.12.6-3부터. 그 전에는 `FfmpegBackend` 가 소리를 내지 않아 늘 `UnityVideoBackend`).

| | UnityVideoBackend | FfmpegBackend: HAP 경로 | FfmpegBackend: 일반 경로 |
|---|---|---|---|
| 코덱 | OS·Unity가 지원하는 것(H.264, VP8 등) | HAP, HAP Alpha, HAP Q, HAP Q Alpha, HAP R | H.264, H.265, VP8, VP9, AV1, ProRes, MPEG-1/2/4, MJPEG, DNxHD 등(빌드에 켠 것) |
| 컨테이너 | mp4, webm 일부 | mov | mp4, mov, webm/mkv, avi, ts |
| 알파 | VP8 WebM 일부 | HAP Alpha, HAP Q Alpha | VP8·VP9 WebM 알파(libvpx), ProRes 4444 |
| 프레임 탐색 | 근사 | 정확(모든 프레임이 키프레임) | 정확(키프레임부터 다시 디코딩) |
| 오디오 | 있음 | mov 안의 소리 트랙(PCM 등, 일반 경로와 같은 디코더) | AAC, MP3, Opus, Vorbis, FLAC, PCM, AC-3 |
| 디코딩 위치 | Unity 내부 | CPU(Snappy) → GPU 블록 압축 텍스처 그대로 | CPU 다중 스레드(프레임·슬라이스 스레드) |
| 네이티브 DLL | 필요 없음 | 필요 | 필요 |

`UnityVideoBackend` 는 보이는 그림 번호를 `VideoPlayer.frameReady` 로 받습니다(`VideoPlayer.frame` 은 탐색 목표로 먼저 바뀌어 쓰지 않음). VideoPlayer는 끝나지 않은 탐색 위에 다시 탐색하면 뒤 요청을 버리거나 앞 탐색의 완료 알림이 섞이므로, 앞 탐색의 seekCompleted가 오기 전(3초까지)에 들어온 목표는 그때까지 기다렸다 보냅니다. seekCompleted 뒤 새 그림이 오지 않으면 0.5초 뒤 끝난 것으로 봅니다. 프레임 제한 없이 수천 fps로 도는 batchmode에서는 알린 번호와 텍스처 내용이 어긋날 수 있어, 시험은 60fps로 묶어 돌립니다. 부하가 크면 텍스처가 늦게 바뀔 수 있어 `MediaToRenderTexture` 는 이 백엔드일 때 새 그림 뒤 0.2초 동안 더 복사합니다.

`FfmpegBackend` 는 재생 시계를 C#에서 맡습니다. 매 프레임 재생 위치를 배속만큼 늘리고, 그 시간의 프레임 번호(반 프레임을 더해 가장 가까운 프레임)를 네이티브에 요청합니다. 프레임 경계에서 고르면 60fps 영상을 60Hz 화면에서 틀 때 프레임 시간의 작은 흔들림에도 한 번은 같은 프레임, 다음엔 두 프레임 뒤를 골라 그림이 건너뛰었습니다(4K 2배속에서 약 22%). 네이티브가 렌더 스레드에서 평면 텍스처를 올리면 같은 프레임 안에서 셰이더로 RGBA RenderTexture에 그리므로, 알린 번호와 텍스처 그림이 늘 같습니다(시험의 프레임 허용 오차 0).

HAP를 FFmpeg의 HAP 디코더로 풀지 않는 이유: 그 디코더는 CPU에서 RGBA로 풀어 버려, GPU에 블록 압축 그대로 올리는 HAP의 장점(낮은 CPU·대역폭)이 사라집니다. FFmpeg는 파일에서 프레임 묶음을 꺼내는 데만 씁니다.

## 네이티브 DLL

- 이름 `HuliacVideo.dll`, C++17, CMake로 빌드합니다. 소스는 `Native~/` 에 두고, 빌드한 DLL을 `Runtime/Plugins/Windows/x86_64/` 에 커밋합니다. FFmpeg와 외부 디코더 라이브러리는 이 DLL 안에 정적 링크해 파일 하나로 둡니다.
- Unity 네이티브 플러그인 인터페이스(`IUnityInterfaces`·`IUnityGraphicsD3D11`)로 Unity의 D3D11 장치를 받아, 텍스처를 네이티브에서 만들고 `Texture2D.CreateExternalTexture` 로 Unity에 넘깁니다. 텍스처 갱신은 `GL.IssuePluginEvent` 로 렌더 스레드에서 합니다.
- 디코딩·파일 읽기는 작업 스레드에서 하고, 메인 스레드는 "몇 번째 프레임을 보여 달라"만 보냅니다. 메인 스레드에서 할당·복사를 하지 않습니다.
- **DLL 버전 확인**: `HV_GetVersion()` 을 C# 쪽이 기대하는 값과 비교해 다르면 경고를 남기고 `UnityVideoBackend` 로 내려갑니다. Unity는 한 번 불러온 네이티브 DLL을 내리지 못하므로, DLL이 바뀐 Template 버전으로 올린 뒤에는 Editor를 다시 켜야 합니다. CHANGELOG에서 DLL이 바뀐 버전에는 이 안내를 적습니다.
- 네이티브 오류는 앱 전체를 끝낼 수 있으므로, 경계에서 모든 C++ 예외를 잡아 오류 코드로 돌려줍니다.

### FFmpeg 빌드

- `configure --disable-everything` 로 모두 끈 뒤 필요한 것만 켭니다. 설정은 `Native~/ffmpeg/` 의 빌드 스크립트 하나에 모아 두고, 코덱을 더할 때는 그 목록만 고칩니다.
  - 디먹서: `mov`(mp4·mov), `matroska`(webm·mkv), `avi`, `mpegts`
  - 비디오 디코더: `h264`, `hevc`, `vp8`, `vp9`, `av1`(하드웨어), `prores`, `mpeg4`, `mpeg2video`, `mpeg1video`, `mjpeg`, `dnxhd`, 외부 `libvpx_vp8`·`libvpx_vp9`(알파), `libdav1d`(AV1 소프트웨어)
  - 오디오 디코더: `aac`, `mp3`, `opus`, `vorbis`, `flac`, `pcm_*`, `ac3`
  - 하드웨어: `--enable-d3d11va`, `h264_d3d11va2`·`hevc_d3d11va2`·`vp9_d3d11va2`·`av1_d3d11va2`(`MediaOpenOptions.HardwareDecoding` 을 켰을 때 씀)
  - 그 밖: `swresample`(오디오 형식 변환), 프로토콜은 `file` 만. `swscale`·`avfilter`·`avdevice`·네트워크·프로그램은 뺌
- **라이선스**: `--enable-gpl`·`--enable-nonfree` 를 쓰지 않아 LGPL 빌드로 만듭니다. libvpx·dav1d는 BSD 계열이라 함께 넣을 수 있습니다. 정적 링크라도 이 저장소가 소스와 빌드 스크립트를 공개하므로 LGPL의 다시 링크 조건을 지킬 수 있습니다. 쓴 라이브러리와 라이선스 전문은 `Third Party Notices.md` 에 적습니다.
- H.264·H.265 등은 코덱 특허가 있습니다. 사내 전시 앱에 쓰는 범위에서는 따로 정하지 않지만, 외부에 판매·배포할 때는 확인합니다.
- 빌드 환경은 MSYS2 CLANG64(clang·make·cmake)입니다. FFmpeg 9.1 정적 라이브러리 빌드는 약 2분이 걸립니다. libvpx 1.17.0, dav1d 1.5.5, winpthreads·libc++까지 정적 링크해 DLL은 약 13.8MB이고 UCRT만 씁니다. 설치할 패키지와 빌드 방법은 `Native~/README.md` 에 있습니다.

### 일반 경로(FFmpeg 디코더)

- `avformat` 으로 파일을 열고, 비디오·오디오 패킷을 작업 스레드에서 읽어 각 디코더로 보냅니다. 쓰지 않는 스트림(자막 등)은 읽지 않습니다.
- 작업 스레드가 디코딩한 프레임을 최대 6장 미리 쌓아 두고, 렌더 스레드는 요청 번호에 맞는 프레임을 평면 텍스처에 올립니다. 디코더가 내놓은 그림은 복사하지 않고 참조로 붙잡아 두었다가 바로 올립니다(26.12.24-2). 요청 번호 이하의 그림이 큐에 두 장 이상 쌓이지 않게 새 그림이 들어올 때 앞의 것을 빼므로, 앞으로 건너뛰거나 뒤처졌을 때 지난 그림이 큐를 채워 화면 갱신마다 6장씩만 따라잡던 일이 없습니다. 뺀 번호의 범위는 기억해 두고, 요청이 그 자리로 되돌아오면 탐색합니다(기억하지 않으면 프레임이 원래 빈 구간으로 보고 앞 그림에서 탐색을 끝냄).
- 소프트웨어 디코딩 결과(YUV420P·10비트 등)는 평면별 텍스처로 올리고 셰이더로 변환합니다(BT.601·709·2020, 제한·전체 범위). 알파가 있는 WebM은 FFmpeg 기본 디코더가 알파를 버리므로 libvpx로 열어 알파 평면을 한 장 더 올리고, AV1은 dav1d로 엽니다.
- 정확한 탐색은 직전 키프레임으로 옮긴 뒤 목표 프레임까지 디코딩하고 버립니다.
- **하드웨어 디코딩(D3D11VA)은 옵션(2026-12-06, 기본 끔)**: 16스레드 CPU에서 4K30 H.264·VP9를 ffmpeg로 300~600fps로 풀었고, Unity에서 4K30 1배속·2배속(60fps 상당)을 60Hz 화면으로 틀 때 모든 프레임이 올라와(한 프레임 최대 17~18ms) 영상 하나는 소프트웨어 디코딩으로 충분합니다. 4K 여러 개를 동시에 틀어 CPU가 모자랄 때 `MediaOpenOptions.HardwareDecoding` 을 켭니다(노트북 GPU에서 4K30 H.264 4개를 함께 틀 때 프로세스 CPU 사용이 약 7.7코어 → 2.5코어, 두 경우 모두 빠진 프레임 없음).
  - FFmpeg의 D3D11VA 장치 문맥에 **Unity의 D3D11 장치**를 넘기고(모든 영상이 장치 문맥 하나를 함께 씀), 디코더와 Unity가 같은 장치를 쓰므로 장치의 다중 스레드 보호(`ID3D10Multithread::SetMultithreadProtected`)를 켭니다.
  - 디코더가 내놓은 표면(NV12·P010 텍스처 배열의 한 칸)을 프레임 큐가 붙잡아 두고, 렌더 스레드가 GPU 안에서 우리 NV12·P010 텍스처로 복사한 뒤 놓습니다(CPU로 읽어 오지 않음). 디코더 표면을 바로 셰이더에 묶지 않는 것은 디코더용 텍스처 배열에 셰이더 리소스 묶기를 함께 허용하지 않는 드라이버가 있어서입니다. 두 평면은 R8·R8G8(10비트는 R16·R16G16) 셰이더 리소스 뷰로 넘기고, C#은 반평면 경로로 그립니다.
  - 소프트웨어로 내려가는 경우: 그래픽 API가 Direct3D 11이 아님, 디코더가 D3D11VA를 지원하지 않음(알파 WebM의 libvpx·ProRes 등. HAP은 디코더를 쓰지 않음), 가로·세로가 홀수, 디코더가 D3D11 형식을 내놓지 않거나 첫 그림 전에 디코딩 오류(GPU가 그 프로파일·크기를 풀지 못함), 표면이 NV12·P010이 아님. 뒤의 세 경우는 작업 스레드가 소프트웨어 디코더로 처음부터 다시 엽니다. 실제로 쓰였는지는 `MediaPlayer.IsHardwareDecoding`.
  - AV1은 하드웨어일 때 FFmpeg의 `av1` 디코더(하드웨어 전용), 소프트웨어일 때 `libdav1d` 로 엽니다.
- 오디오는 `swresample` 로 Unity 출력 형식(샘플레이트·스피커 채널 수, float)으로 바꿔 링 버퍼(4초)에 쌓고, Unity 오디오 스레드가 `AudioSource` 에 붙인 필터(`FfmpegAudioOutput`, `OnAudioFilterRead`)로 꺼냅니다. `AudioSource` 는 무음 클립을 반복 재생해 필터가 계속 불리게 합니다. 지정한 `AudioSource` 가 없으면 재생기 아래에 만듭니다.
- **시계는 영상 시계가 기준(2026-12-06 결정)**: 처음에는 영상 시계를 오디오 시계에 맞추려 했지만, C#이 재생 시계를 맡는 구조(배속·반복·탐색·4단계의 외부 시계 동기화)를 그대로 두려고 반대로 했습니다. C#이 매 프레임 재생 시각·배속과 출력 지연(`AudioSettings.GetDSPBufferSize` 의 버퍼 길이 × 개수 ÷ 샘플레이트)을 넘기면, 오디오 스레드는 "지금 꺼내는 소리가 들릴 때의 재생 시각"을 계산해 링의 소리가 그보다 45ms 넘게 늦으면 버리고, 앞서면 그만큼 무음을 먼저 냅니다. 오디오 장치 시계와 PC 시계의 작은 차이는 쌓여서 45ms를 넘을 때 한 번씩 맞춰집니다.
- 재생을 시작하거나 탐색이 끝난 뒤에는 출력 지연만큼 그림을 멈춰 두고(소리 시계는 그만큼 앞에 둠) 첫 소리를 버리지 않게 합니다.
- 멈춤·탐색 중에는 소리를 꺼내지 않고(무음), 배속이 1이 아니면 무음으로 시계만 따라갑니다. 소리 크기·음소거는 네이티브가 소리 데이터에 곱하므로 `AudioSource` 의 `volume`·`mute` 와 따로 적용됩니다.
- 영상 큐(6장)가 차 있어도 쌓인 소리가 1초보다 적으면 패킷을 더 읽고, 그동안 나온 비디오 패킷은 디코딩하지 않고 쌓아 둡니다(최대 240개·64MB. 소리 트랙이 영상보다 짧으면 끝까지 이만큼 쌓여 있음). 비디오·오디오가 파일 안에서 멀리 떨어져 있어도 소리가 끊기지 않게 하려는 것입니다.
- 메인 스레드가 0.5초 넘게 시계를 넘기지 않으면(재생기를 끔, 오류, 긴 멈칫) 네이티브는 무음을 내고 소리를 꺼내지 않습니다.
- **끊김 없는 반복(26.12.6-8)**: 반복이 켜져 있으면(`HV_SetLoop`) 네이티브가 파일 끝에서 처음으로 되감아 다음 반복을 이어서 디코딩합니다.
  - 되감기: 작업 스레드가 파일 끝에서 비디오 디코더를 비우지 않고 처음으로 탐색해 패킷을 이어 넣습니다(26.12.6-9. 비우고 다시 시작하면 프레임 스레드가 다시 차는 동안 4K H.264의 반복 지점이 한 프레임쯤 늦었음). 디코더에 남은 앞 반복 프레임이 먼저 나오고, 되감은 뒤 파일 안 번호가 줄어든 첫 프레임에서 반복 회차를 올립니다(같은 번호는 앞 반복으로 봄, 한 프레임짜리 영상만 예외). 큐에는 앞 반복의 끝 프레임과 다음 반복의 처음 프레임이 함께 들어 있게 됩니다.
  - 비우고 되감는 경우: 탐색 직후(목표가 끝 뒤), 첫 그림 전, 이미 비운 디코더(끝난 뒤 반복을 켬), 시각 있는 프레임을 아직 받지 못함(시각 없는 영상), 되감은 뒤 새 반복 그림이 나오지 않은 채 8번 되감은 경우(디코더 지연보다 짧은 영상)에는 예전처럼 비우고 초기화한 뒤 되감습니다. 비운 뒤에도 새 반복 그림이 없으면 실패로 끝냅니다(탐색이 되지 않는 입력에서 되감기만 되풀이하지 않게).
  - 소리: 소리 디코더는 비우지 않고 이어서 씁니다(비우면 AAC는 첫 출력이 작게 시작해 반복마다 약 9ms 무음이 생겼음). 그래서 소리의 반복 회차는 되감을 때가 아니라 소리 시각이 처음으로 돌아갈 때 올립니다. 반복이 꺼져 있어도 소리 디코더는 마지막 그림이 큐에서 빠질 때 비우므로(26.12.6-9), 끝 가까이에서 반복을 켜도 이어집니다. 영상 길이 뒤의 소리는 반복과 상관없이 버립니다.
  - 번호: 프레임 번호는 반복마다 이어서 세고(n번째 반복의 k번 프레임은 `n × frameCount + k`), 소리 시각에도 `n × 길이` 를 더합니다. 반복 중에는 길이 뒤의 프레임을 버립니다(소리는 위처럼 늘 버림). 탐색 요청은 번호를 반복 회차와 파일 안 번호로 나눠 처리합니다.
  - C#: 반복할 때 `frameCount` 만큼 기준 번호를 올려 같은 번호로 요청하고 소리 시계도 이어서 넘기므로, 반복 지점에서 탐색도 소리 지연도 없습니다. `TextureFrame` 은 파일 안 번호로 돌려줍니다.
  - 측정: 30fps 영상에서 반복 지점의 마지막 그림이 머문 시간은 1080p H.264·VP9·4K HAP에서 약 33ms(보통 프레임과 같음), 4K H.264는 26.12.6-8에서 45~55ms, 26.12.6-9에서 대부분 약 33ms(다섯 번 중 한 번은 40~57ms)였습니다(바꾸기 전 50~285ms). 소리는 AAC·Opus·PCM 시험 영상을 두 번 반복하는 동안 2ms 넘는 무음이 없었습니다.
- 남은 한계: WASAPI 직접 출력은 지연이 문제가 되면 더합니다.

### HAP 경로

- FFmpeg 디먹서(`mov` 등)로 프레임 묶음(패킷)만 꺼냅니다. 코덱 ID가 HAP이거나 코덱 태그가 `Hap1`·`Hap5`·`HapY`·`HapM`·`Hap7` 이면 FFmpeg 디코더를 열지 않습니다.
- 프레임 데이터는 HAP 공개 스펙(<https://github.com/Vidvox/hap>)대로 섹션 헤더를 읽고 압축을 풀어(`Native~/src/hap.cpp`: 압축 없음·Snappy·청크 묶음) DXT1·DXT5·BC7·BC4 블록을 그대로 프레임 풀에 담고, 렌더 스레드가 블록 압축 텍스처(`BC1`·`BC3`·`BC7`·`BC4`)에 올립니다. 청크 묶음은 청크마다 푼 크기를 먼저 읽어 쓸 자리를 정한 뒤, 모든 HAP 영상이 함께 쓰는 작업 스레드(논리 코어 수 - 1, 최대 7개)와 부른 스레드가 나눠 풉니다(텍스처가 256KB보다 작으면 차례로). 4K HAP(DXT1, 청크 16개) 한 프레임을 푸는 시간이 0.81ms → 0.22ms(16스레드 노트북 CPU).
- 셰이더(`YuvToRgba.shader`)가 RGBA RenderTexture로 한 번 그립니다: HAP·HAP Alpha·HAP R은 그대로(`HV_RGB`), HAP Q는 YCoCg를 RGB로(`HV_YCOCG`), HAP Q Alpha는 두 번째 텍스처(BC4)의 값을 알파로 씁니다. 블록 단위라 텍스처는 4의 배수로 올려 만들고, 넘친 부분은 UV 배율로 잘라 냅니다.
- 프레임 풀·탐색·착지 처리는 일반 경로와 같습니다. 모든 프레임이 키프레임이라 탐색은 해당 프레임을 읽기만 하면 됩니다. 풀 수 없는 프레임은 건너뜁니다.
- 첫 프레임의 섹션 종류로 형식을 정하고(`HvInfo.hapFormat`), 알파만 담은 HAP(BC4 하나)은 지원하지 않습니다.
- 4K HAP는 초당 수백 MB를 읽으므로 SSD(NVMe)에 두어야 합니다. HDD에서는 제 속도가 나지 않습니다.
- 들여온 코드: Google Snappy 1.3.1(BSD-3, MSYS2 패키지를 정적 링크). HAP 섹션 해석은 공개 스펙을 보고 직접 씁니다. 라이선스는 `Third Party Notices.md` 에 적습니다.

### Media Foundation을 쓰지 않는 이유

OS에 들어 있어 DLL이 작고 라이선스 걱정이 없지만, WebM(VP8·VP9)·ProRes 등을 OS 확장 없이 재생할 수 없고 H.265도 현장 PC에 "HEVC 비디오 확장"이 있어야 합니다. 코덱을 거의 다 받아야 하므로 FFmpeg 하나로 모읍니다.

## 기존 VideoManager와의 관계

- 1~4단계 동안은 `VideoManager` 를 그대로 두고 `HuliacDev.Video` 를 나란히 추가했습니다.
- `SeamlessVideoLoop` 의 번갈아 재생 방식은 `MediaPlaylist` 로 옮겨 일반화했습니다.
- 26.12.6-7에서 `[Obsolete]` 단계 없이 `VideoManager`·`SeamlessVideoLoop` 를 지웠습니다(Template 수정자가 한 사람이고, 옛 API를 쓰는 프로젝트는 Template을 올릴 때 옮김). `UIManager.SetVideo` 는 `MediaPlayer` 를 씁니다. 옮기는 표는 [USAGE.md](USAGE.md)의 "옛 VideoManager에서 옮기기"에 있습니다.
- 재생기 이름은 Unity `VideoPlayer` 와 겹치지 않고, 영상마다 하나씩 붙이는 컴포넌트라 매니저가 아닌 `MediaPlayer` 로 정했습니다(26.12.6-6까지는 `MoviePlayer`).

## 단계

각 단계는 브랜치 → PR → 머지로 따로 내보내고, 패키지 버전과 CHANGELOG를 올립니다.

1. **공통 API + UnityVideoBackend**: `MediaPlayer`, 출력 컴포넌트 3종, `MediaEvent`, 백엔드 인터페이스. 확인: 사용하는 프로젝트에서 열기·재생·반복·배속·탐색·이벤트 순서, PlayMode 테스트.
2. **네이티브 DLL 뼈대 + FFmpeg 빌드 + 일반 경로(비디오)**: MSYS2 빌드 스크립트, 버전 확인, D3D11 텍스처 넘기기, 소프트웨어 디코딩 + 셰이더 변환, WebM 알파(D3D11VA 하드웨어 디코딩은 측정 결과 뒤로 미룸). 확인: 코덱별 시험 영상 재생, 4K 30·60fps 재생 시간(메인 스레드·렌더 스레드), 프레임 탐색 정확도 자동 테스트.
3. **HAP 경로 + 오디오**: HAP 전 계열, 오디오 디코딩과 `AudioSource` 출력, 오디오 시계 동기화. 확인: 2단계와 같은 측정, 오디오·영상 어긋남.
4. **부가 기능**: `MediaPlaylist`(크로스페이드), 프레임 추출, 재생 통계, 외부 시계 동기화. `VideoManager` 사용처를 옮긴 뒤 지움.
   - 끊김 없는 반복(26.12.6-8): 위 "끊김 없는 반복". `MediaPlaylist` 는 섞지 않고 넘어갈 때 지금 재생기의 상태가 끝남으로 바뀌는 알림(그 재생기의 Update 안)에서 바로 다음 재생기를 재생하고 화면 주인을 바꿔, 같은 프레임의 LateUpdate가 새 그림을 그림.
   - 정리(26.12.6-7): `VideoManager`·`SeamlessVideoLoop` 를 지우고 `UIManager.SetVideo` 를 `MediaPlayer`·`MediaRawImage` 로 옮김. 형식 이름을 `Movie*` 에서 `Media*` 로 바꿈(파일 GUID는 그대로라 씬·프리팹 연결은 유지됨).
   - 4b(26.12.6-6): `MediaPlaylist` 는 자식 `MediaPlayer` 두 개를 번갈아 씀. 다음 영상을 첫 그림에서 멈춘 채 열어 두고, 남은 시간이 `CrossfadeSeconds` 이하가 되면(0이면 끝남 상태가 되면) 재생하며 셰이더(`MediaCrossfade.shader`)로 그림을, 음량으로 소리를 섞음. 영상 하나를 반복할 때도 같은 방식이라 반복 지점에서 멈칫하지 않음(26.12.6-8부터 FFmpeg 백엔드는 `MediaPlayer` 하나를 반복으로 열어도 이어짐). 출력은 `Output` RenderTexture 하나(출력 컴포넌트는 `MediaPlayer` 를 받으므로 RawImage 에는 `Output` 을 직접 넣음). `VideoManager` 정리는 26.12.6-7에서 함.
   - 4a(26.12.6-5): `ExtractFrameAsync`·`CaptureFrameAsync`(그 순간 그림을 임시 RenderTexture에 복사한 뒤 `AsyncGPUReadback` 으로 읽음), `Statistics`(재생 중 새 그림마다 셈, 탐색·처음으로 돌아간 뒤 첫 그림은 건너뜀으로 보지 않음), `SyncToTime`(0.5초 이상이면 탐색, 그 안은 배속 ±10% 이내로 맞춤. 백엔드 배속만 바꾸고 `PlaybackRate` 는 그대로 둠). 백엔드 인터페이스는 바꾸지 않음.

## 시험 방법

- 시험 영상은 ffmpeg로 만듭니다. 64×64~256×256, 2~3초 크기로 만들어 저장소에 넣어도 수십 KB입니다.
  - 프레임마다 번호를 색 블록(이진 패턴)으로 그려 넣고, 테스트에서 텍스처를 읽어 번호를 되읽어 정확한 프레임인지 확인합니다.
  - 코덱별로 만듭니다: `-c:v hap -format hap`·`hap_alpha`·`hap_q`, `-c:v libx264`(키프레임 간격을 길게 해 탐색 시험), `-c:v libx265`, `-c:v libvpx`·`libvpx-vp9`(WebM, 알파 포함 `-pix_fmt yuva420p`), `-c:v libaom-av1`, `-c:v prores_ks -profile:v 4444`.
  - 시험 영상을 만드는 ffmpeg는 GPL 빌드여도 됩니다(앱에 넣지 않음).
- 성능(4K)은 큰 파일이 필요하므로 저장소에 넣지 않고, 사용하는 프로젝트에서 Unity Profiler로 잽니다.
- Template은 Unity 프로젝트가 아니므로 테스트는 이 패키지를 `file:` 로 참조하고 `testables` 에 넣은 시험용 프로젝트에서 batchmode(`-runTests -testPlatform PlayMode`)로 돌립니다.
- 1단계 시험 영상: `Tests/Runtime/Media~/frame_index_h264.mp4`(128×64, 30fps, 90프레임, 키프레임 간격 30). 위 16줄은 흰색 띠(위아래 방향 확인용), 그 아래 16픽셀 막대 8개가 프레임 번호의 비트(왼쪽이 0번 비트)입니다. 만드는 명령은 같은 폴더의 `make-test-media.sh` 에 있습니다.
- 2단계 시험 영상(같은 그림·크기·길이): `frame_index_hevc.mp4`, `frame_index_av1.mp4`, `frame_index_vp9_10bit.webm`, 알파 3종 `frame_index_vp8_alpha.webm`·`frame_index_vp9_alpha.webm`·`frame_index_prores4444.mov`(왼쪽 절반 불투명, 오른쪽 절반 투명). `MediaPlayerTests` 는 백엔드마다(Unity·FFmpeg) 같은 시험을 돌리고, `MediaPlayerCodecTests` 는 FFmpeg로 코덱별 열기·정확한 탐색·알파를 봅니다.
- 4K 성능은 사용하는 프로젝트의 4K 영상으로 Editor에서 쟀습니다(위 하드웨어 디코딩 항목).
- 3단계 오디오 시험 영상: 같은 그림에 440Hz 사인파(스테레오 48kHz)를 넣은 `audio_tone_aac.mp4`(H.264 + AAC)·`audio_tone_opus.webm`(VP9 + Opus). `MediaPlayerAudioTests` 는 소리가 실제로 들리는지 대신 필터가 꺼낸 소리 양으로 재생·멈춤·음소거·탐색·지정한 `AudioSource` 를 봅니다.
- 3단계 HAP 시험 영상: `frame_index_hap.mov`·`frame_index_hap_alpha.mov`·`frame_index_hap_q.mov`·`frame_index_hap_chunks.mov`(청크 4개)·`frame_index_hap_raw.mov`(압축 없음)와 소리 `audio_tone_hap.mov`(HAP Q + PCM). FFmpeg 인코더가 HAP Q Alpha·HAP R을 만들지 못해 이 둘은 시험 영상이 없습니다.

## 정할 것

- 코덱 목록: 위 FFmpeg 빌드 목록에서 더하거나 뺄 것.
- D3D12: 지금 프로젝트는 모두 D3D11(자동)이라 1차에서는 지원하지 않습니다. 필요해지면 따로 정합니다.
