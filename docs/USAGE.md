# 사용법

기능별 사용법과 에디터 메뉴입니다. 설치는 [INSTALL.md](INSTALL.md), `Settings.json` 키는 [SETTINGS.md](SETTINGS.md)에 있습니다.

## GameManager 확장

```csharp
public class GameManager : GameManagerBase
{
    protected override void Start()
    {
        base.Start();
        // 프로젝트 고유 시작 로직
    }

    protected override void OnSettingsLoaded(Settings loadedSettings)
    {
        // 설정 로드 완료 직후 초기화 로직
    }
}
```

## 템플릿 매니저·서비스 확장 (override)

매니저·서비스(`GameManagerBase`, `InactivityTimer`, `InputLogger`, `AutoRestartWatchdog`, `WindowFocusRestorer`, `UIManager`, `SoundManager`, `FadeManager`, `ArduinoManager`, `ApiManagerBase`, `NetworkStatusService`, `TcpLineClient`, `UdpCommandClient`, `MediaPlayer`, `MediaPlaylist`, `SystemCanvas`, `LogRetentionService`, `AppSettingsProvider`)는 상속할 수 있고, 인스턴스 메서드는 모두 `virtual`(내부 단계는 `protected virtual`, Unity 메시지 포함)입니다. 템플릿 안쪽 형식(private 중첩 형식·백엔드)을 주고받는 메서드만 private으로 남았습니다.

```csharp
public class ProjectSoundManager : SoundManager
{
    protected override void Awake()
    {
        base.Awake(); // 템플릿 동작을 이어 가려면 base를 부름
        // 프로젝트 고유 초기화
    }
}
```

- 씬에 두는 컴포넌트(`SoundManager`, `UIManager` 등)는 원래 컴포넌트를 파생 클래스로 바꿔 두면 `RegisterComponentInHierarchy<SoundManager>()` 가 파생 컴포넌트를 찾아 그대로 주입합니다.
- 씬 컴포넌트는 원래 형식(`SoundManager`)으로 등록되므로 다른 클래스는 계속 `SoundManager` 로 주입받습니다. `[Inject] Construct` 를 override하면 `base.Construct(...)` 를 꼭 부르세요(템플릿 필드가 비지 않게).
- 형식으로 등록하는 서비스(`InputLogger`, `WindowFocusRestorer`, `AutoRestartWatchdog`, `LogRetentionService`)는 `RootLifetimeScope` 의 해당 `Configure…` 메서드를 override해 파생 클래스를 등록합니다(예: `ConfigureInputLog` 에서 `builder.RegisterEntryPoint<ProjectInputLogger>(Lifetime.Singleton)`). 다른 클래스가 형식으로 주입받는 서비스는 원래 형식으로도 등록합니다: `NetworkStatusService` 는 `ConfigureNetwork` 에서 `builder.RegisterEntryPoint<ProjectNetworkStatusService>(Lifetime.Singleton).WithParameter(1.0f).As<NetworkStatusService>()`, `AppSettingsProvider` 는 `ConfigureSettings` 에서 `builder.Register<AppSettingsProvider, ProjectAppSettingsProvider>(Lifetime.Singleton)`.
- `ArduinoManager` 의 수신·송신 단계(`ReadSerialLoop`, `DrainSendQueue`, `HandleReadException` 등)와 `TcpLineClient`·`UdpCommandClient` 의 수신 단계는 작업 스레드에서 불립니다. override에서 Unity API를 부르지 마세요.
- `OptionsPanel` 은 `SystemCanvas` 가 직접 만들어 파생 클래스로 바꿀 수 없습니다. 탭과 줄은 `ConfigureOptions` 로 더합니다.
- 파생 클래스에서 같은 이름의 Unity 메시지(`Awake`·`Start` 등)를 `private void Awake()` 로 새로 만들면 템플릿 쪽이 불리지 않습니다(경고 CS0114). `protected override` 로 쓰고 `base` 를 부르세요. 특히 `Awake`·`OnEnable`·`OnDisable`·`OnDestroy`·`Construct` 는 base가 중복 인스턴스 걸러내기, 입력·이벤트 구독과 해제, 정리를 하므로 통째로 바꾸지 말고 base를 부른 뒤 덧붙이세요.

## 프로젝트 이벤트 브로커 등록

프로젝트 고유 MessagePipe 이벤트는 `RootLifetimeScope` 파생 클래스에서 `ConfigureProjectMessageBrokers`를 override해 등록합니다. 템플릿 브로커를 모두 등록한 뒤 `RegisterMessagePipe()`가 돌려준 `options`를 그대로 넘겨 주므로, 템플릿 목록을 복사할 필요가 없습니다.

```csharp
public class GameLifetimeScope : RootLifetimeScope
{
    protected override void ConfigureProjectMessageBrokers(IContainerBuilder builder, MessagePipeOptions options)
    {
        builder.RegisterMessageBroker<QuizAnsweredEvent>(options);
    }
}
```

> `ConfigureMessagePipe`를 override해 목록을 복사하지 마세요. `RegisterMessagePipe()`는 한 번만 부를 수 있어 복사본이 템플릿 목록 전체를 대신하게 되고, 템플릿이 나중에 브로커를 추가하면 그 이벤트를 구독하는 템플릿 컴포넌트가 컨테이너 빌드에서 해석에 실패합니다.

## InactivityTimer (비활동 타이머)

`Settings.json`의 `useInactivityTimer`/`resetTime`에 따라 일정 시간 입력이 없으면 `HuliacDev.App.InactivityTimeoutEvent`(MessagePipe 메시지)를 발행합니다. "최초 화면"이 별도 씬인지, 같은 씬의 첫 패널인지는 프로젝트마다 다르므로, 실제로 되돌아가는 로직(씬 로드, 패널 전환 등)은 이 이벤트를 `ISubscriber<InactivityTimeoutEvent>`로 구독해 프로젝트가 직접 구현합니다.

다른 선택 매니저와 동일하게, 씬에 `InactivityTimer` 컴포넌트를 두면(배치 자체가 사용 선언) `RootLifetimeScope`가 자동으로 찾아 등록합니다. VContainer로 런타임 생성하는 경우도 동작 방식은 동일하며, 두 경우 모두 이벤트 연결은 코드로만 가능합니다(런타임 스폰 특성상 인스펙터 연결은 지원하지 않음).

```csharp
public class PanelManager : MonoBehaviour
{
    private IDisposable _subscription;

    [Inject]
    public void Construct(ISubscriber<InactivityTimeoutEvent> subscriber)
    {
        _subscription = subscriber.Subscribe(_ => ReturnToFirstPanel());
    }

    private void OnDestroy()
    {
        _subscription?.Dispose();
    }

    private void ReturnToFirstPanel()
    {
        // 프로젝트별 복귀 로직
    }
}
```

`ApiManagerBase`를 함께 쓰는 프로젝트라면, 타임아웃으로 복귀했을 때 `move_idle_timeout` 로그가 자동으로 전송됩니다(`ApiManagerBase`가 `InactivityTimeoutEvent`를 직접 구독함). 종료 버튼처럼 사용자가 직접 첫 화면으로 돌아가는 일반적인 경우에는 `IPublisher<MoveIdleEvent>.Publish(new MoveIdleEvent())`를 호출하면 동일하게 `move_idle` 로그가 자동 전송됩니다(`ApiManagerBase`를 직접 참조할 필요 없음). 두 경우 모두 실제 화면 전환 로직과는 무관하므로, 위 `ReturnToFirstPanel` 같은 복귀 함수 안에서 로그를 직접 호출할 필요는 없습니다(아웃트로 등 특정 씬에서 타임아웃 시 정상 관람 완료로 집계하는 등 분기가 필요하면 `ApiManagerBase.OnInactivityTimeout()` / `OnMoveIdle()` 가상 메서드를 override).

마우스·펜·터치를 뺀 장치(키보드·조이스틱·게임패드 등)는 값이 실제로 바뀐 입력만 활동으로 봅니다. 조이스틱처럼 손대지 않아도 상태를 주기적으로 보내는 장치를 꽂아 둬도 타이머가 초기화되지 않으며, 축(스틱·트리거 등)은 마지막으로 활동으로 본 값에서 0.1 이상 움직여야 활동으로 봅니다(손대지 않은 축의 작은 흔들림은 무시). 마우스·펜·터치는 예전처럼 들어온 상태 이벤트를 모두 활동으로 봅니다. 값이 그대로인 채 누르고 있는 키나 끝까지 밀어 둔 스틱은 누른 순간 한 번만 활동으로 보므로, 오래 누르고 있는 조작이 있는 콘텐츠는 그동안 `Pause()` 를 씁니다.

### 대기화면 지정 (IdleScreen) — 필수

타이틀 같은 대기화면에서는 되돌아갈 곳이 없으므로 `InactivityTimeoutEvent` 와 `move_idle_timeout` 로그가 나가면 안 됩니다. 타이머는 어느 화면이 대기화면인지 모르므로 `InactivityTimer` 를 쓰는 프로젝트는 반드시 `IdleScreen` 컴포넌트로 알려 줍니다. 코드 연결이나 DI 등록은 필요 없고, 보이는 동안 타이머가 시간을 재지 않다가 벗어난 때부터 `resetTime` 전체를 다시 잽니다.

| 대기화면 구성 | 하는 일 |
|---|---|
| 타이틀 패널 | 그 패널 오브젝트에 `IdleScreen` 을 붙임. 패널을 `SetActive(false)` 나 같은 오브젝트의 `CanvasGroup.alpha = 0` 으로 숨기면 벗어난 것으로 봄 |
| 타이틀 씬 | 그 씬의 아무 오브젝트에 붙임. 씬이 내려가면 벗어난 것으로 봄 |
| 그 밖의 방법으로 숨기는 화면(부모의 CanvasGroup, 화면 밖으로 옮기기 등) | 들어갈 때 `InactivityTimer.SetOnIdleScreen(true)`, 벗어날 때 `SetOnIdleScreen(false)` 를 부름 |

- 관람 중에도 켜져 있는 오브젝트(캔버스 루트, 매니저, 패널로 화면을 바꾸는 씬의 빈 오브젝트 등)에는 붙이지 않습니다. 타이머가 계속 멈춰 무입력 복귀가 일어나지 않습니다.
- 대기화면에는 `Pause()`/`Resume()` 을 쓰지 않습니다. 영상이 끝날 때 부른 `Resume()` 이 대기화면의 멈춤까지 풀 수 있습니다. `IdleScreen` 은 따로 관리되어 `Resume()` 에 풀리지 않습니다.
- 확인: 대기화면에 들어가면 `[InactivityTimer] Idle screen shown. Timer is on hold.`, 벗어나면 `Idle screen hidden.` 로그가 남습니다. 대기화면을 한 번도 알리지 않은 채 타임아웃되면 `no idle screen has been shown` 경고가 한 번 남습니다.

### 일시 중지 (Pause/Resume)

긴 영상 재생처럼 입력 없이도 사용자가 실제로는 콘텐츠를 보고 있는 구간에서는 재생 시작/종료 시점에 `Pause()`/`Resume()`을 호출해 그동안 카운트가 멈추도록 합니다.

```csharp
[Inject] private InactivityTimer _inactivityTimer; // 씬 배치형이라면 선택 매니저처럼 IObjectResolver.ResolveOrDefault로 조회하는 것을 권장

void OnVideoStarted() => _inactivityTimer?.Pause();
void OnVideoFinished() => _inactivityTimer?.Resume();
```

## InputLogger (입력 로그)

키보드 키·마우스 버튼·조이스틱(게임패드 포함) 버튼을 누를 때마다 로그에 `[InputLogger] Pressed /Keyboard/space` 처럼 한 줄씩 남깁니다. 현장에서 버튼이 안 먹는다거나 무입력 복귀가 이상할 때 입력이 앱에 실제로 들어왔는지 로그 파일로 확인하는 용도입니다. 누를 때만 남기고 뗄 때·마우스 이동·스틱·터치는 남기지 않습니다(게임패드 트리거는 끝까지 당겨 눌림 기준을 넘으면 버튼으로 남김). 경로 앞부분이 장치 이름이라 조이스틱이 여러 대여도 어느 장치인지 알 수 있습니다. 그 버튼에 켜진 입력 액션이 묶여 있으면 `(action: System/ToggleInspector)` 처럼, 마우스로 uGUI를 눌렀으면 맨 위 오브젝트를 `(UI: 장면/Canvas/StartButton)` 처럼 같은 줄 끝에 붙여 무엇을 하려고 누른 것인지 보입니다. 눌러서 바뀐 결과는 그 기능 쪽 로그(로그 뷰어·인스펙터 열고 닫기, 인스펙터의 고르기·값 바꾸기)에 남습니다.

`RootLifetimeScope` 가 등록해 항상 켜져 있으며 씬 배치는 필요 없습니다. 남기지 않으려면 파생 스코프에서 `ConfigureInputLog` 를 빈 본문으로 override합니다.

## 효과음 미리 불러오기 (SoundManager.PreloadAsync)

`SoundManager`는 처음 트는 클립을 `StreamingAssets`에서 읽고 디코드한 뒤에야 재생합니다. 나레이션처럼 긴 효과음을 화면 연출과 같은 순간에 시작해야 하면, 앱을 켤 때나 그 장면에 들어가기 전에 `PreloadAsync`로 미리 읽어 두세요. 캐시에 있는 클립은 `PlaySFX`·`PlayBGM`이 읽기를 기다리지 않고 바로 재생합니다.

```csharp
// 클립이 캐시에 들어 있으면 true, 없는 키이거나 읽기에 실패하면 false (원인은 로그로 남음)
bool isLoaded = await _soundManager.PreloadAsync("narration", this.GetCancellationTokenOnDestroy());

// 나중에 연출을 시작할 때 같은 프레임에 재생됨
_soundManager.PlaySFX("narration");
```

- 키는 `Settings.json`의 `sounds[].key`입니다. BGM과 효과음이 같은 캐시를 쓰므로 BGM 키도 미리 읽을 수 있습니다.
- `SoundManager`가 사운드 목록을 읽기 전에 불러도(예: `GameManagerBase.OnSettingsLoaded`) 목록을 읽을 때까지 기다린 뒤 진행합니다. `SoundManager` 오브젝트가 꺼져 있어 목록을 읽지 못하면 넘긴 토큰이 취소될 때까지 기다리므로, 호출하는 쪽의 파괴 토큰(`this.GetCancellationTokenOnDestroy()`)을 넘기세요.
- 이미 캐시에 있으면 바로 `true`를 돌려주고, 같은 클립을 읽는 중이면 그 읽기를 함께 기다립니다.
- 넘긴 토큰이 취소되면 `OperationCanceledException`을 던집니다. 이미 시작한 읽기는 같은 클립을 기다리는 재생 요청과 공유되므로 멈추지 않고 끝까지 진행되어 캐시에 들어갑니다(사운드 목록을 기다리던 중에 취소되면 읽기를 시작하지 않습니다).
- 미리 읽은 클립은 다른 클립처럼 `ClearCache()`를 부를 때까지 메모리에 남습니다.
- `StopSFX()`는 모든 카테고리에서 재생 중인 효과음과 함께, 읽기를 기다리던 `PlaySFX` 요청도 취소합니다(읽기가 끝나도 재생하지 않음). 미리 불러오기는 취소하지 않습니다.

## 소리 카테고리와 출력 장치 (SoundManager)

`Settings.json` 의 `soundCategories` 로 소리를 역할별로 묶어 카테고리마다 볼륨과 출력 장치를 정합니다([Settings.json](SETTINGS.md)). BGM·효과음·영상 소리를 다른 스피커로 내야 하는 현장에서는 사운드 카드(USB 포함)를 꽂고, 옵션 패널 Settings 탭의 **Sound** 서브 탭에서 카테고리마다 장치를 고른 뒤 저장합니다.

```csharp
// Settings.json: "soundCategories": [{ "name": "Narration", "volume": 1.0 }],
//                "sounds": [{ "key": "guide", "clipPath": "Sounds/guide.wav", "category": "Narration" }]
_soundManager.PlaySFX("guide"); // Narration 카테고리의 볼륨·출력 장치로 틂
_soundManager.PlayBGM("bgm");   // 늘 BGM 카테고리
```

- Sound 서브 탭: `masterVolume`, 카테고리마다 볼륨·출력 장치(`<` `>` 로 기본 장치와 연결된 장치를 넘겨 고름)·**Test <카테고리> output** 버튼, 소리마다 볼륨이 있습니다. 시험음 버튼은 저장하지 않은 지금 고른 장치로 짧은 소리를 내 어느 스피커인지 확인하게 하며, 결과는 아래 상태 글자로 알립니다. 저장한 장치가 연결돼 있지 않으면 `(not connected)` 를 붙여 보이고, 다른 장치를 골랐다가 다시 고르면 저장한 장치로 돌아옵니다.
- 장치를 고른 카테고리는 `SoundManager` 자식 오브젝트의 AudioSource 소리를 필터(`AudioOutputRouter`)가 받아 `HuliacAudio.dll` 로 그 장치에 보내고, Unity 기본 출력에서는 지웁니다. AudioSource의 볼륨·음소거·페이드는 필터 앞에서 적용되므로 그대로 듣습니다. 버퍼 때문에 기본 장치보다 수십 ms 늦게 들리고, 장치 시계 차이는 한 프레임씩 버리거나 되풀이해 맞춥니다.
- 장치는 Windows 공유 모드로 엽니다. Unity 형식을 장치가 거절하면 장치 믹스 형식에 표본율만 Unity 값으로 바꿔 다시 엽니다.
- 영상 소리: `MediaPlayer`·`MediaPlaylist` 는 `SoundManager` 를 주입받으면(씬의 LifetimeScope에 등록돼 있으면 자동, 주입 없이 만든 재생기는 `Construct(logger, soundManager)`, 재생 목록은 `Construct(logger, playerLogger, soundManager)`) `SoundCategory`(기본 `Video`) 카테고리의 볼륨과 출력 장치를 따릅니다. 재생기의 `Volume` × 카테고리 `volume` × `masterVolume` × `SetMasterVolume` 으로 내고, `SoundManager` 의 음소거도 따릅니다(`SetBGMVolume`·`SetSFXVolume` 은 곱하지 않음). 재생기마다 다른 스피커로 내려면 `Settings.json` 의 `soundCategories` 에 카테고리를 더하고 재생기 Inspector의 **Sound Category** 에 그 이름을 적으며, 따르지 않게 하려면 비웁니다. `SoundManager` 가 설정을 읽기 전에 연 영상도 읽은 뒤 바로 그 볼륨·장치로 바뀝니다.
  - 장치로 보낸 영상 소리도 버퍼 때문에 수십 ms 늦게 들립니다(입 모양과 맞춰야 하는 영상은 확인하세요).
  - Unity `VideoPlayer` 백엔드는 카테고리를 따를 때 직접 출력(Direct) 대신 재생기 아래 VideoPlayer 자식 오브젝트에 만든 AudioSource로 소리를 냅니다(AudioListener가 있어야 들림).
- 연결된 장치 목록은 `AudioOutputDevices.GetDevices()` 로 읽습니다(Windows 외 플랫폼은 빈 목록). `SoundManager` 의 AudioSource는 모두 자식 오브젝트에 있으므로 `SoundManager` 와 같은 오브젝트에 AudioListener가 있어도 됩니다.

## 영상 재생기 (MediaPlayer)

`HuliacDev.Video.MediaPlayer` 는 영상 열기·재생·프레임 탐색을 한 API로 다룹니다. 지금 보이는 그림의 프레임 번호(`CurrentFrame`)를 알 수 있고, 탐색은 그 프레임의 그림이 화면용 텍스처에 올라온 뒤 끝납니다. 설계와 진행 단계는 [VIDEO_DESIGN.md](VIDEO_DESIGN.md)에 있습니다.

```csharp
// 씬: MediaPlayer 오브젝트 하나, 화면용 RawImage 에 MediaRawImage(player 칸에 재생기 연결)
CancellationToken cancellationToken = this.GetCancellationTokenOnDestroy();
MediaOpenOptions options = new MediaOpenOptions { AutoPlay = true };
bool isOpened = await _mediaPlayer.OpenAsync("Videos/Intro.mp4", options, cancellationToken);

_mediaPlayer.Events.Subscribe(e =>
{
    if (e.Type == MediaEventType.FinishedPlaying) ShowNextScreen();
}).AddTo(this);

// 반복 영상(Loop = true)은 끝에서 FinishedPlaying 대신 Looped 를 보냄

// 120번 프레임 그림이 올라올 때까지 기다림
await _mediaPlayer.SeekToFrameAsync(120, cancellationToken);
long shownFrame = _mediaPlayer.CurrentFrame;
```

- 상대 경로는 `StreamingAssets` 기준입니다. 파일이 없거나 `OpenTimeoutSeconds`(기본 30초) 안에 열리지 않으면 `false` 를 돌려주고 `LastError` 와 `MediaEventType.Error` 로 알립니다. 재생기 오브젝트가 꺼져 있는 동안(FFmpeg 백엔드는 `MediaPlayer` 컴포넌트만 꺼져도)은 열기가 진행되지 않으므로 이 시간도 세지 않습니다(꺼진 채로는 끝나지 않으니 그만두려면 넘긴 토큰을 취소합니다). 여는 중에 재생기가 파괴되면 `false` 를 돌려줍니다.
- 같은 재생기로 다시 열면 앞의 영상을 닫고 엽니다. 열고 있던 `OpenAsync` 는 `false` 를 돌려줍니다.
- 화면 출력: UI는 `MediaRawImage`(`DefaultTexture` 가 비어 있으면 그림이 없는 동안 RawImage를 꺼 클릭도 받지 않으므로, 버튼에 붙일 때는 `Texture2D.blackTexture` 등을 넣음), 3D 오브젝트는 `MediaToMaterial`(머티리얼 텍스처 속성 이름 지정), 다른 효과에 넘길 텍스처가 필요하면 `MediaToRenderTexture`(`targetTexture` 를 비우면 영상 크기의 텍스처를 `Output` 으로 내줌. FFmpeg 백엔드면 복사하지 않고 재생기의 텍스처를 그대로 내주므로 영상을 열 때와 닫은 직후에 `Output` 을 다시 읽을 것. 닫은 뒤에는 마지막 그림의 복사본이 들어 있음)를 붙입니다.
- 소리: `MediaOpenOptions.AudioSource` 를 넣으면 그 AudioSource로, 비우면 재생기가 직접 냅니다. `Volume`·`IsMuted` 로 바꿉니다. 씬에 `SoundManager` 가 있으면 `SoundCategory`(기본 `Video`) 카테고리의 볼륨과 출력 장치를 따릅니다([소리 카테고리와 출력 장치](#소리-카테고리와-출력-장치-soundmanager)).
  - FFmpeg 백엔드는 넣은 AudioSource의 클립을 무음 클립으로 바꿔 재생하고 그 위에 소리를 채웁니다(닫으면 멈추고 원래 클립·반복 설정을 되돌림). `Volume`·`IsMuted` 는 AudioSource의 `volume`·`mute` 와 따로 곱해집니다.
  - FFmpeg 백엔드는 배속이 1이 아니면 소리를 내지 않습니다. 재생을 시작하거나 탐색한 뒤에는 소리가 나올 때까지(오디오 버퍼 지연, 보통 0.02~0.1초) 그림이 멈춰 있다가 함께 움직입니다. 반복(`MediaOpenOptions.Loop`·`IsLooping`)할 때는 그림과 소리가 끊기지 않고 이어지고, 재생 중에 반복을 켜도 됩니다(끝나기 몇 프레임 안에서 켜면 소리가 잠깐 끊길 수 있음). 영상 길이 뒤의 소리는 나오지 않습니다.
- 백엔드: 기본(`Auto`)은 패키지에 든 FFmpeg DLL을 쓸 수 있으면 FFmpeg로, 아니면 Unity `VideoPlayer` 로 엽니다. `UnityVideo` 는 늘 Unity `VideoPlayer`(코덱이 OS의 Media Foundation에 따름), `Ffmpeg` 는 FFmpeg를 쓸 수 없으면 경고를 남기고 Unity `VideoPlayer` 로 엽니다.
  - WebM(VP8·VP9, 알파 포함)·AV1·H.265·ProRes(4444 알파 포함)·MPEG-1/2/4·MJPEG·DNxHD처럼 `VideoPlayer` 가 열지 못하거나 알파를 잃는 영상에 씁니다. 알파 영상은 RawImage에 그대로 투명하게 나옵니다.
  - `CurrentFrame` 이 보이는 그림과 정확히 맞습니다(Unity 백엔드는 한 프레임 어긋날 수 있음).
  - 소리: AAC·MP3·Opus·Vorbis·FLAC·PCM·AC-3를 냅니다.
  - HAP(HAP·HAP Alpha·HAP Q·HAP Q Alpha·HAP R, 보통 mov)은 CPU로 압축(Snappy)만 풀고 블록 압축 텍스처 그대로 GPU에 올립니다. 모든 프레임이 키프레임이라 탐색이 빠르고 4K도 CPU 부하가 낮지만, 파일이 커서(4K30이면 초당 수백 MB) SSD에 두세요. 알파만 담은 HAP은 열지 못합니다.
  - HAP 밖의 코덱은 CPU로 디코딩합니다. 16스레드 CPU에서 4K30 영상을 2배속까지 끊김 없이 재생했지만, 4K 영상 여러 개를 동시에 틀면 부하를 확인하세요.
  - Windows x64·Direct3D 11에서만 씁니다. DLL을 불러오지 못하면 경고를 남기고 Unity 백엔드로 엽니다. 패키지를 새 버전으로 바꾼 뒤에는 Editor를 다시 켜세요.
  - DLL은 이 백엔드를 쓰지 않아도 모든 Windows 빌드에 들어갑니다. 앱을 배포할 때 패키지의 `Third Party Notices.md` 와 `Native~/licenses/` 를 함께 넣으세요(FFmpeg LGPL 고지).
- 프레임 추출: `ExtractFrameAsync(frame, cancellationToken)` 은 그 프레임으로 탐색한 뒤 그 그림을, `CaptureFrameAsync(cancellationToken)` 은 지금 보이는 그림을 새 `Texture2D`(RGBA32, 위아래가 바로 섬)로 GPU에서 비동기로 읽어 옵니다. 썸네일·저장·분석용이며, 돌려받은 텍스처는 쓰고 나서 `Destroy` 하세요. 아직 첫 그림이 없거나, 탐색·읽기에 실패하거나 취소되면 `null` 이고, Unity 백엔드는 탐색처럼 가까운 프레임일 수 있습니다.
- 재생 통계: `Statistics` 에 재생 중 올라온 그림 수(`PresentedFrames`), 앞으로 넘어가며 건너뛴 프레임 수(`SkippedFrames`, 탐색·반복은 빼고 셈), 최근 1초의 초당 그림 수(`MeasuredFrameRate`)가 있습니다. `ResetStatistics()` 로 0으로 돌립니다. 현장 PC에서 영상이 끊기는지 볼 때 로그로 남기세요.
- 외부 시계 동기화: 여러 PC·여러 화면의 영상을 맞출 때, 따라가는 쪽에서 재생 중 매 프레임 `SyncToTime(기준 시각)` 을 부릅니다(기준 시각은 네트워크로 받은 마스터의 `CurrentTime` 에 전송 지연과 받은 뒤 흐른 시간을 더한 값 등). 0.5초 이상 어긋나면 탐색하고, 그보다 작으면 배속을 최대 10% 바꿔 천천히 맞춥니다. 반복 영상은 길이로 나눈 나머지로 맞추고, 부르지 않는 프레임이 생기면 `PlaybackRate` 로 돌아갑니다. FFmpeg 백엔드는 배속이 1이 아니면 소리를 내지 않으므로 소리는 마스터에서만 내세요.
- 재생 목록(`MediaPlaylist`): 영상 여러 개를 차례로 틀고 바뀔 때 크로스페이드합니다(`CrossfadeSeconds`, 0이면 바로 바꿈). 영상 하나를 넣고 `loop` 를 켜면 반복 지점에서 멈칫 없이 이어집니다(재생기 두 개를 번갈아 씀). 그림은 `Output` RenderTexture에 그리므로 RawImage·머티리얼에 직접 넣습니다.

  ```csharp
  // 씬: MediaPlaylist 오브젝트 하나(targetTexture에 RenderTexture 연결), 화면용 RawImage
  _rawImage.texture = _playlist.Output; // targetTexture를 연결했으므로 처음부터 그것
  // 첫 항목 알림은 PlayAsync가 돌아오기 전에 나가므로 먼저 구독함
  _playlist.ItemStarted.Subscribe(index => _logger.ZLogInformation($"Item {index} started")).AddTo(this);
  string[] paths = { "Videos/Intro.mp4", "Videos/Loop.webm" };
  bool isPlaying = await _playlist.PlayAsync(paths, new MediaOpenOptions(), true, cancellationToken);
  ```

  - `targetTexture` 를 비우면 `Output` 은 첫 그림이 올라온 뒤에 생기고, 크기가 다른 영상으로 넘어가면 새로 만들어집니다. 이때는 RawImage에 매 프레임 `Output` 을 다시 넣으세요.
  - 열지 못한 항목은 건너뜁니다(로거를 주입했으면 경고를 남김). `MediaOpenOptions` 의 `Backend`·`Volume`·`Muted`·`OpenTimeoutSeconds` 만 쓰고, 소리는 재생기마다 직접 냅니다(`AudioSource` 는 쓰지 않음). 소리 카테고리는 재생 목록의 `SoundCategory`(Inspector **Sound Category**, 기본 `Video`)를 두 재생기에 넘깁니다.
  - 크로스페이드 동안 두 영상을 함께 디코딩하므로, 4K 두 개를 동시에 풀 수 있는지 확인하세요. `CurrentPlayer` 로 지금 영상의 `CurrentFrame`·통계를 볼 수 있습니다.
- 열려 있는 `MediaPlayer` 의 GameObject를 껐다 켜면 `Play` 를 부르지 않아도 보던 프레임에서 이어집니다(재생 중이었으면 재생, 멈췄거나 끝났으면 그 그림 그대로). Unity 백엔드는 켤 때 영상을 다시 준비하므로 그림이 돌아올 때까지 0.1~2초쯤 걸립니다(해상도와 프레임 위치에 따라 다름). 그동안 `Texture` 가 null이라 `MediaRawImage` 는 `DefaultTexture`(비었으면 RawImage를 끔), `MediaToMaterial` 은 Inspector의 `defaultTexture`(없으면 머티리얼의 원래 텍스처)를 보이고, `MediaToRenderTexture` 와 `MediaPlaylist` 의 `Output` 에는 마지막 그림이 남습니다. `FirstFrameReady` 는 다시 보내지 않습니다.
- 배경 영상을 반복 지점의 멈칫 없이 계속 틀려면 FFmpeg 백엔드(기본)에서는 `MediaPlayer` 를 `MediaOpenOptions.Loop = true` 로 열면 됩니다(네이티브가 처음 부분을 미리 디코딩함). Unity 백엔드로 열어야 하거나 재생기 두 개를 번갈아 쓰고 싶으면 `MediaPlaylist` 에 영상 하나를 넣고 `loop` 를 켭니다(`CrossfadeSeconds = 0`).

  ```csharp
  _playlist.CrossfadeSeconds = 0f;
  await _playlist.PlayAsync(new[] { "Videos/Background.mp4" }, new MediaOpenOptions { Muted = true }, true, this.GetCancellationTokenOnDestroy());
  // 화면에서 내릴 때
  _playlist.Stop();
  ```

### 옛 VideoManager에서 옮기기

26.12.6-7에서 `VideoManager`·`SeamlessVideoLoop` 를 지웠습니다. `VideoManager` 는 씬에 하나 두고 Unity `VideoPlayer` 를 넘겨 다루는 매니저였고, `MediaPlayer` 는 영상마다 하나씩 붙이는 재생기입니다.

| 옛 코드 | 새 코드 |
|---|---|
| `[Inject] VideoManager` | 영상마다 `MediaPlayer` 컴포넌트를 두고 Inspector로 연결(또는 `GetComponent`). 로그를 남기려면 그 오브젝트를 LifetimeScope의 Auto Inject Game Objects에 넣거나 `builder.RegisterComponent(...)` 로 주입받게 함(주입이 없으면 로그 없이 동작) |
| `ResolvePlayableUrl(path)` | 필요 없음. `OpenAsync` 에 URI(`file:///`)가 아니라 StreamingAssets 기준 상대 경로나 절대 경로를 넘김. `.webm` 옆 `.mp4` 로 바꿔 여는 자동 대체는 없으므로 실제 파일 이름을 적음(FFmpeg 백엔드는 WebM을 그대로 엶) |
| `WireRawImageAndRenderTexture(vp, raw, size)` | RawImage에 `MediaRawImage` 를 붙이고 `Player` 연결. 정해진 크기의 RenderTexture가 필요하면 `MediaToRenderTexture` |
| `PrepareAndPlayAsync(vp, url, audioSource, volume, token)` | `OpenAsync(path, new MediaOpenOptions { AutoPlay = true, AudioSource = audioSource, Volume = volume }, token)`(재생을 시작했는지 `bool` 로 돌려줌) |
| `PlaySeamlessLoopAsync(vp, raw, url, token)` · `StopSeamlessLoop(vp)` | 씬에 `MediaPlaylist` 를 두고 `CrossfadeSeconds = 0`, `PlayAsync(new[] { path }, new MediaOpenOptions { Muted = true }, true, token)` · `Stop()`. RawImage에는 `Output` 을 넣음(`targetTexture` 를 비웠으면 매 프레임 다시 넣음) |
| `ReleaseOrphanedRenderTextures()` | 필요 없음. 재생기가 텍스처를 만들고 닫거나 파괴할 때 해제함 |
| `UIManager.SetVideo` | 그대로 씀. 안에서 `MediaPlayer`·`MediaRawImage` 를 붙임. 그림은 `setting.size` 에 맞춰 늘어나므로(옛 VideoPlayer처럼 비율을 맞추지 않음) `size` 를 영상 비율과 같게 둠. 텍스처는 영상 원본 해상도라 작은 칸에 4K 영상을 넣어도 VRAM은 4K만큼 씀. 소리는 대상의 AudioSource가 아니라 재생기가 직접 냄. 첫 그림 전·열기 실패 때는 빈 기본 텍스처(`Texture2D.blackTexture`)로 RawImage를 켜 둠. `fileName` 의 `.webm`→`.mp4` 자동 대체는 없음 |

- 씬·프리팹(`GameLifetimeScope` 등)에 붙어 있던 `VideoManager` 컴포넌트는 Missing Script가 되므로 지웁니다.
- AVPro Video와 함께 쓰는 파일에서는 `MediaPlayer`·`MediaPlaylist` 이름이 겹치므로 `using MediaPlayer = HuliacDev.Video.MediaPlayer;` 처럼 별칭을 씁니다.
- `VideoPlayer.errorReceived` 대신 `MediaPlayer.Events` 의 `MediaEventType.Error` 를 구독합니다. 끝남은 `FinishedPlaying`, 반복은 `Looped` 입니다.

## 외부 API 호출 로깅 (wavespeed, GPT 등)

프로젝트 내에서 외부 API를 호출할 때 사내 로깅 서버(`Settings.json`의 `apiUrl`)로 호출 및 반환 상태를 전송해야 하는 경우 세 가지 방식 중 상황에 맞춰 사용할 수 있습니다.
- **호출 규격:** `Call API {http://apiaddress+parameter}`
- **반환 규격:** `Return OK` (성공) / `Return fail` 또는 `Return fail: {실패 사유}` (실패, 사유를 알 수 있을 때만 덧붙음)

```csharp
// 방법 1: 래퍼 메서드로 자동 전송 (호출 전 "Call API ~", 성공 시 "Return OK",
// 예외 발생 시 "Return fail: {예외 메시지}" — 예외 메시지는 자동으로 채워지며,
// 메시지에 URL 쿼리 스트링이 있으면 API 키/토큰 유출 방지를 위해 제거 후 전송됨).
// 로그는 대기열에 넣기만 하므로 API 호출이 늦어지지 않고, 서버에는 Call → Return 순서로 도착함.
WavespeedResult response = await _apiManager.ExecuteWithExternalApiLoggingAsync(
    "https://api.wavespeed.ai/v1/task?user=123",
    async () => await CallWavespeedAsync());

// 방법 2: ApiManagerBase 직접 호출 (실패 사유는 두 번째 인자로 직접 전달).
// 로그 메서드는 대기열에 넣고 바로 돌아오므로 await 해도 API 호출이 늦어지지 않음(전송 완료를 기다리지 않음).
// 대기열이 넣은 순서대로 보내므로 두 로그도 Call → Return 순서로 도착함.
await _apiManager.SendExternalApiCallLogAsync("https://api.openai.com/v1/chat/completions");
(bool success, string errorReason) = await CallGptAsync();
await _apiManager.SendExternalApiReturnLogAsync(success, errorReason);

// 방법 3: MessagePipe 이벤트 발행 (ApiManagerBase를 직접 참조하지 않는 경우)
_externalApiCallPublisher.Publish(new ExternalApiCallEvent("https://api.openai.com/v1/chat/completions"));
_externalApiReturnPublisher.Publish(new ExternalApiReturnEvent(true));
_externalApiReturnPublisher.Publish(new ExternalApiReturnEvent(false, "HTTP 500"));
```

idle(`move_idle`·`move_idle_timeout`)과 외부 API 로그는 `ApiManagerBase` 마다 하나인 대기열을 거쳐 나갑니다. 시작·종료 로그는 대기열을 거치지 않습니다.

- 로그 메서드(`SendMoveIdleLogAsync`·`SendMoveIdleTimeoutLogAsync`·`SendExternalApi*LogAsync`)는 대기열에 넣고 바로 돌아옵니다. `await` 해도 전송이 끝났다는 뜻이 아니며, 서버가 503을 돌려주거나 응답하지 않아도 호출한 쪽은 멈추지 않습니다. 다른 스레드에서 불러도 됩니다.
- 전송 루프 하나가 넣은 순서대로 하나씩 보내므로 서버에는 호출 순서대로 도착합니다. 로그마다 실패하면 처음을 포함해 10번까지 3초 간격으로 보내 보고, 시도마다 10초 안에 응답이 없으면 실패로 봅니다. 하나씩 보내므로 서버가 실패하는 동안에는 앞 로그의 시도가 모두 끝나야 다음 로그를 보내고, 그만큼 늦게 도착합니다(서버가 받은 시각이 실제보다 늦어짐). 서버가 10초 넘게 늦게 응답하면 같은 로그가 두 번 기록될 수 있습니다.
- 기다리는 로그가 100개(`MaxPendingLogCount` 를 override해 바꿈)를 넘으면 가장 오래된 것부터 버리고 앱 로그에 경고를 남깁니다.
- 로그 메서드에 넘긴 `CancellationToken` 이 보내기 전에 취소되면 그 로그는 보내지 않습니다. 보내기 시작한 로그는 그 뒤에 토큰이 취소돼도 끝까지 보냅니다. 그래서 `ExecuteWithExternalApiLoggingAsync` 에 넘긴 토큰이 Call 로그를 보내기 전에 취소되면 Call 로그 없이 Return 로그만 남을 수 있습니다(Return 로그는 토큰과 상관없이 보냅니다).
- 앱을 끌 때 종료 로그를 보내기 시작하거나 `ApiManagerBase` 가 파괴되면, 기다리던 로그는 버리고 보내는 중인 로그도 취소하며, 그 뒤에 부른 로그 메서드는 앱 로그에 경고만 남기고 보내지 않습니다. 종료할 때는 종료 로그가 서버에 마지막으로 도착하고 시간 상한(`ExitLogTimeoutSeconds`, 기본 5초)을 온전히 쓰게 하기 위함입니다. 그래서 로그 메서드를 `await` 한 직후 앱을 끄면 그 로그가 서버에 도착하지 않을 수 있습니다. 프로젝트가 `Application.wantsToQuit` 에서 false를 돌려 종료를 취소한다면(확인 창 등) 그 처리기를 `ApiManagerBase` 보다 먼저 등록하고 풀지 마세요. `ApiManagerBase` 는 `OnEnable` 에서 등록하므로 `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]` 메서드에서 등록합니다(VContainer 루트 LifetimeScope 가 `BeforeSceneLoad` 에 만들어질 수 있어 그보다 이른 시점을 씁니다). 늦게 등록하면 종료 로그를 보낸 뒤(최대 `ExitLogTimeoutSeconds` 뒤)에야 그 처리기가 불리고, 취소해도 종료 로그는 이미 나갔으며 다음에 끌 때 다시 보내지 않고, 대기열도 닫힌 채로 앱이 계속 돌아갑니다.

## 전송 전 인터넷 연결 확인

`ApiRetryUtil`은 보내기 전에 인터넷에 나갈 수 있는지 확인하고, 나갈 수 없으면 재시도 없이 바로 실패를 돌려줍니다. `NetworkStatusService`도 같은 판정을 씁니다.

- 네트워크 어댑터가 끊겼으면 보내지 않습니다.
- Windows에서는 작업 표시줄의 지구본 아이콘을 정하는 Windows의 판정도 읽습니다. 공유기에는 연결됐지만 인터넷이 끊긴 경우("인터넷 없음")에도 보내지 않습니다. 네트워크 요청 없이 Windows가 가진 값을 읽기만 합니다.
- Windows가 아직 판정하지 못했거나 판정을 읽을 수 없는 환경(Windows 10 2004 이전, Windows가 아닌 환경)에서는 막지 않고 어댑터만 봅니다.
- `ApiManagerBase`의 시작 로그(`start`)는 Windows 판정으로 거르지 않고 보냅니다. Windows가 "인터넷 연결됨"이라고 하지 않는 동안(인터넷 없음 또는 판정 전) 시작 로그가 성공하면 그 현장에서는 Windows 판정을 믿을 수 없는 것으로 보고, Windows가 "인터넷 연결됨"이라고 할 때까지 어댑터만 봅니다. 외부 확인 주소를 막은 망이나 같은 LAN 안 서버로만 보내는 현장을 위한 동작이며, `apiUrl`로 보내는 로그(시작 로그와 아래 확인 전송)가 아닌 요청의 성공은 이 근거로 쓰지 않습니다.
- 시작 로그가 실패했거나(부팅 때 네트워크 어댑터가 아직 연결되지 않았으면 재시도 없이 바로 실패), 보정이 풀린 뒤 다시 막히면 idle·외부 API 로그 하나를 `InternetProbeIntervalSeconds`(기본 300초)마다 한 번 Windows 판정으로 거르지 않고 보내 봅니다. 이 확인 전송은 재시도하지 않으며, 닿으면 시작 로그와 같은 방식으로 보정합니다.
  - 종료 로그는 종료를 늦추지 않도록 확인 전송에 쓰지 않습니다. 보낼 idle·외부 API 로그가 없으면 확인하지 않습니다.
  - 간격을 바꾸려면 `ApiManagerBase`를 상속한 클래스에서 `InternetProbeIntervalSeconds`를 override하세요. 인터넷이 정말 없으면 확인할 때마다 실패 로그가 남습니다.
  - 에디터·Development 빌드는 로그를 실제로 보내지 않으므로 보정되지 않습니다.
- 같은 LAN 안 서버처럼 인터넷 없이 닿는 서버로 보내는 요청은 `apiUrl` 여부와 관계없이 `SendGetRequestWithRetryAsync`·`GetTextWithRetryAsync`에 `requireInternetAccess: false`를 넘기세요. 넘기지 않으면 인터넷이 없는 망에서는 보정되기 전까지 요청을 보내지 않습니다.
- `NetworkStatusService`의 `IsConnected`도 같은 판정이라, 인터넷 없이 LAN 서버만 쓰는 현장에서는 시작 로그나 확인 전송으로 보정되기 전까지 끊긴 것으로 보입니다. 그런 현장에서 LAN 연결 여부가 필요하면 `Application.internetReachability`를 직접 보세요.

## 응답이 필요한 API 호출 (ApiRetryUtil.GetTextWithRetryAsync)

사용자 확인·진행도 조회처럼 응답 본문을 해석해야 하는 API는 `GetTextWithRetryAsync`로 호출합니다. 재시도 간격·횟수와 네트워크 미연결 판정(위 "전송 전 인터넷 연결 확인")은 로그 전송용 `SendGetRequestWithRetryAsync`와 같고, 성공하면 `(true, 본문)`, 네트워크 미연결이거나 재시도를 모두 소진하면 `(false, null)`을 돌려줍니다.

```csharp
(bool isSuccess, string responseText) result = await ApiRetryUtil.GetTextWithRetryAsync(
    url, "user check", _logger, this.GetCancellationTokenOnDestroy(), maxAttemptCount: 3);

if (result.isSuccess)
{
    UserCheckResponse response = JsonUtility.FromJson<UserCheckResponse>(result.responseText);
}
```

- `SendGetRequestWithRetryAsync`와 달리 기본값으로 **에디터·Development 빌드에서도 실제로 전송**해 개발 중에 서버 응답을 확인할 수 있습니다. 운영 서버에 기록이 남는 요청이라 개발 중에는 보내면 안 되면 `skipInEditorAndDevelopmentBuild: true`를 넘기세요.
- HTTP 4xx를 포함한 모든 실패를 재시도합니다. '없는 사용자'를 404로 알리는 API라면 `maxAttemptCount`를 줄여 응답을 오래 기다리지 않게 하세요.
- 시도 한 번이 `attemptTimeoutSeconds`(기본 10초, `ApiRetryUtil.DefaultAttemptTimeoutSeconds`)를 넘기면 그 시도를 실패로 보고 재시도합니다. 연결만 받고 응답하지 않는 서버에서도 무기한 기다리지 않으며, 0 이하를 넘기면 시간 제한을 두지 않습니다.
- 성공 로그는 기본적으로 Information으로 남습니다. 사용자 확인처럼 자주 부르는 API는 `successLogLevel: LogLevel.Debug`(또는 `LogLevel.None`)로 낮추세요. 실패·재시도 로그는 그대로 남습니다.

## 랜 장치 연결 (UdpCommandClient · TcpLineClient)

랜선으로 연결한 아두이노 같은 장치와 주고받는 클라이언트입니다. USB 시리얼 장치는 `ArduinoManager`를 씁니다. 장치가 명령을 받기만 하고 받았다는 표시로 같은 문자열을 돌려주면 `UdpCommandClient`, 장치가 TCP 서버로 접속을 받아 상태를 줄 단위로 보내면 `TcpLineClient`를 씁니다. 둘 다 MonoBehaviour가 아닌 일반 클래스라 LifetimeScope에 등록해 주입받고, 컨테이너가 정리될 때 `Dispose`됩니다.

```csharp
builder.Register<UdpCommandClient>(Lifetime.Singleton);
builder.Register<TcpLineClient>(Lifetime.Singleton);
```

주소·포트처럼 현장에서 바꾸는 값은 `Settings.json`이 아니라 프로젝트의 목적별 JSON(예: `StreamingAssets/DeviceSettings.json`)에 두고 읽어서 넘깁니다.

```csharp
// UDP: 장치가 받은 명령을 보낸 쪽 IP·포트로 그대로 돌려줘야 함(이 클라이언트의 포트는 실행마다 바뀜)
_udp.SetTarget(settings.host, settings.port);   // IP 주소만
bool isAcknowledged = await _udp.SendAsync("1_enter");   // 결과가 필요 없으면 .Forget()

// TCP: 앱 시작 때 한 번 Connect하면 끊겨도 알아서 다시 접속함
_tcp.OnDataReceived.Subscribe(line => HandleLine(line)).AddTo(ref _disposables);
_tcp.OnConnected.Subscribe(_ => ShowDeviceReady()).AddTo(ref _disposables);
_tcp.Connect(settings.host, settings.port);
_tcp.Send("S2\n");   // 줄 끝 문자는 붙이지 않으므로 장치가 줄 단위로 받으면 직접 붙임
```

- 명령은 ASCII로 보내고 받습니다(한글 등은 '?'로 바뀜).
- `UdpCommandClient`는 메인 스레드에서만 부릅니다. 받기가 처음 보낸 호출의 스레드 문맥으로 이어지므로, 그래야 `OnDataReceived`도 메인 스레드에서 옵니다. 응답은 앞뒤 공백을 빼고 비교하므로 줄 끝 문자가 붙어 돌아와도 되지만, 같은 명령을 연달아 보내면 앞 명령의 늦은 응답을 뒤 명령의 응답으로 볼 수 있습니다.
- `UdpCommandClient`는 응답이 없으면 `ReplyTimeoutMs`(기본 3초)마다 `MaxSendAttempts`(기본 3번)까지 보내므로, 장치가 같은 명령을 두 번 받아도 문제없게 만들거나(같은 상태로 두는 명령 등) 대기 시간을 장치의 처리 시간보다 넉넉히 잡습니다. 앱이 끝날 때 장치를 원래 상태로 돌릴 명령은 `Dispose` 전에 `SendAsync`로 넣어 두면 응답을 기다리지 않고 한 번 보냅니다.
- `TcpLineClient`는 첫 접속이 실패해도 같은 간격 규칙으로 계속 다시 접속하므로 `Connect`를 한 번만 부릅니다(다시 부르면 간격이 처음으로 돌아감). 랜선이 빠진 것은 약 12초 안에 알아챕니다.
- `TcpLineClient`는 끊긴 동안의 `Send`를 쌓아 두지 않고 false를 돌려줍니다. 다시 접속한 뒤 예전 명령으로 장치가 움직이지 않게 하려는 것이므로, 접속 뒤에 필요한 명령은 `OnConnected`에서 다시 보냅니다.
- `OnConnected`·`OnDisconnected`는 다음 프레임에 오므로, 버튼 입력처럼 그보다 먼저 올 수 있는 호출에서 장치를 움직이는 명령을 보내기 전에는 `IsConnected`와 `ConnectionId`(접속될 때마다 1씩 늘어나는 번호)를 읽어 처리한 접속과 같은지 확인합니다. 메인 스레드가 오래 멈춘 사이 끊겼다가 다시 접속까지 끝나면 `IsConnected`만으로는 알 수 없습니다.

## 창 포커스 복구 (WindowFocusRestorer, Windows 전용)

전시 앱을 전체 화면으로 켜 두고 USB 바코드·QR 스캐너를 키보드 장치로 읽는 경우를 위한 기능입니다. Windows는 키보드 입력을 포커스가 있는 창에만 보내므로, 알림·업데이트 창·다른 프로그램이 포커스를 가져가면 누가 화면을 터치할 때까지 스캐너 입력이 앱에 들어오지 않습니다. Input System의 Background Behavior로는 해결되지 않습니다(키보드 장치는 백그라운드 입력을 받지 못함).

`RootLifetimeScope`가 `WindowFocusRestorer`를 자동으로 만들므로 씬 배치나 등록 코드는 필요 없습니다. 앱이 포커스를 잃으면 `focusRestoreDelay`초 뒤 앱 창을 다시 앞으로 가져오고, 포커스가 돌아올 때까지 `focusRestoreRetryInterval`초마다 다시 시도합니다. Unity는 포커스가 있다고 보는데 실제로는 다른 창이 키 입력을 받는 경우도 있어(예: [자동 재시작](#자동-재시작-autorestartwatchdog-windows-전용) 감시가 다시 켠 앱은 Windows가 앞으로 내보내지 않아, 화면에 보여도 한 번 클릭하기 전까지 키 입력이 다른 창으로 감), 1초마다 실제 포그라운드 창이 앱의 창인지 확인해 다른 프로그램의 창이면 같은 방법으로 되찾습니다(앱 시작 1초 뒤부터). 보조 디스플레이 창(`Display.Activate`)처럼 앱의 다른 창이 앞에 있을 때는 이 확인으로 되찾지 않고, Unity가 포커스를 잃었다고 알릴 때만 되찾습니다.

- **Windows 스탠드얼론 빌드에서만 동작합니다.** 에디터와 다른 플랫폼에서는 아무것도 하지 않습니다.
- **앱을 켜면 켜진 상태로 시작하고, `F` 키(ToggleFocusRestore)로 끄고 켭니다.** 유지보수 중 다른 프로그램을 써야 하면 앱에서 `F`를 눌러 끄고, 끝나면 다시 눌러 켭니다. 같은 키로 [자동 재시작](#자동-재시작-autorestartwatchdog-windows-전용)의 Alt+F4 재시작도 함께 끄고 켭니다. 앱을 다시 시작하면 켜진 상태로 돌아갑니다. 끄고 켤 때 로그가 남고, 화면 위쪽에 켜짐·꺼짐이 2초 동안 표시됩니다(끌 때는 다시 켜는 키도 함께 표시). `ON`은 초록, `OFF`는 빨강으로 표시합니다. 둘째 줄에는 자동 재시작 감시 상태(`Watchdog: watching`·`starting`·`off`, 각각 초록·노랑·빨강)와 감시가 무엇을 다시 켜는지가 나옵니다. 로그에는 색 없이 남습니다. 앱을 켠 직후 감시가 뜨는 몇 초 동안은 "Watchdog: starting (restarts apply once it is watching)"으로, 이때는 Alt+F4를 다시 켜지 않고 크래시도 감시가 앱을 잡기 전이면 다시 켜지지 않을 수 있습니다. 예: 끄면 "Watchdog: watching (still restarts after crash or hang)"로 크래시·응답 없음 재시작은 남아 있음을 알리고, 감시가 없으면(autoRestart 꺼짐, 에디터, 감시 실행 실패·종료) "Watchdog: off (disabled, Editor or not running - see AutoRestart.log)". 두 줄은 각각 줄바꿈 없이 한 줄로 보이도록 상자 너비를 가장 긴 줄에 맞추고(화면 너비의 90%까지), 그래도 넘치는 해상도에서는 글자를 줄입니다(기본 크기의 60%, 최소 16까지. 더 줄여야 하면 줄을 바꿈). 꺼 둔 동안 포커스를 잃으면 "꺼져 있어 창을 되돌리지 않는다"는 로그가 남습니다.
- `Settings.json`에서는 타이밍만 조정합니다([SETTINGS.md](SETTINGS.md) 참고). 파일을 읽지 못하면 기본 타이밍(3초/3초)으로 동작합니다.
- Player Settings의 **Run In Background**가 켜져 있어야 합니다. 꺼져 있으면 포커스를 잃은 동안 플레이어가 멈춰 복구할 수 없으며, 시작 시 경고 로그가 남습니다.
- Windows의 포그라운드 잠금 때문에 `SetForegroundWindow`만으로는 거부되는 경우가 많아, 현재 포그라운드 창의 스레드에 입력을 잠시 붙여(`AttachThreadInput`) 창을 올립니다. 단 포그라운드 창이 응답 없음 상태면 붙이지 않습니다(멈춘 창과 입력을 공유하면 앱도 함께 멈출 수 있음). 그래도 잠금 화면, UAC 확인 창, 관리자 권한으로 실행된 창이 앞에 있으면 Windows가 막을 수 있습니다. 실패하면 포커스를 잃을 때마다 처음 한 번만 경고 로그를 남기고 계속 재시도합니다.
- 앱 종료 중에는 시도하지 않습니다.

### 항상 위 (alwaysOnTop, 선택)

시작 프로그램 폴더 등으로 여러 프로그램을 함께 켜면 실행 순서와 창이 뜨는 순서가 보장되지 않아, 나중에 뜬 다른 프로그램 창이 앱 화면을 가릴 수 있습니다. 포커스 복구는 `focusRestoreDelay`초 뒤에야 창을 되돌리고, 포그라운드 잠금으로 거부되면 계속 가려질 수 있습니다. `Settings.json`에 `"alwaysOnTop": true`를 적으면 앱 창을 항상 위(Topmost)로 두어 다른 창이 앱 위로 올라오지 못하게 합니다.

- 기본값은 꺼짐(`false`)이며, 생략하면 기존 동작과 같습니다. `Settings.json`을 읽지 못해 대체 설정으로 동작할 때도 꺼집니다.
- 앱을 시작할 때 한 번 읽으므로, 값을 바꾸면 앱을 다시 시작해야 합니다(`AppSettingsProvider.ReloadAsync`로 다시 읽어도 반영되지 않으며, 포커스 복구 타이밍도 같습니다).
- 포커스 복구와 함께 동작합니다. 항상 위는 화면 가림만 막고 키보드 포커스는 옮기지 않으므로, 스캐너 입력은 계속 포커스 복구가 되찾습니다.
- **`F` 키(ToggleFocusRestore)로 포커스 복구와 함께 끄고 켭니다.** 켜 두면 작업 관리자·오류 창·다른 프로그램도 앱 뒤에 가려지므로, 점검할 때는 `F`로 끄고 작업한 뒤 다시 켜세요. 화면 위쪽에는 "Focus restore and always on top ON/OFF"(자동 재시작 감시가 지켜보고 있으면 "Focus restore, always on top and Alt+F4 restart ON/OFF")가 표시되고, 앱을 다시 시작하면 켜진 상태로 돌아갑니다. 앱을 끌 때는 `F`로 끈 뒤 Alt+F4를 누릅니다.
- `Display.Activate`로 연 보조 디스플레이 창에도 함께 적용하고, `F`로 끌 때도 함께 풉니다. 보조 창을 열면 메인 창의 항상 위가 풀리기도 하므로, 1초마다 확인해 항상 위가 아닌 창만 다시 적용합니다.
- 이미 항상 위인 다른 창(화상 키보드, '항상 위' 옵션을 켠 작업 관리자 등)과는 순서를 다투지 않으므로, 그런 창이 나중에 뜨면 앱 위에 보일 수 있습니다. 잠금 화면과 UAC 확인 창도 앱 위에 뜹니다.
- Windows 스탠드얼론 빌드에서만 동작하며, 에디터에서는 적용하지 않습니다.

> **바코드·QR 스캐너 주의:** 스캐너는 읽은 값을 키 입력으로 보내므로, 값에 대문자 `F`가 있으면 포커스 복구(항상 위를 켰으면 항상 위도 함께)와 Alt+F4 재시작이 꺼집니다(`D`·`I`·`M`·`O` 단축키도 같은 문제가 있습니다). 스캐너를 쓰는 프로젝트는 [단축키](#단축키-기본-제공)의 예시처럼 Ctrl 조합으로 바꾸세요. 스캐너는 Ctrl을 보내지 않습니다.

## 자동 재시작 (AutoRestartWatchdog, Windows 전용)

현장용 빌드가 크래시하거나 강제로 꺼지거나 '응답 없음'으로 멈췄을 때, 그리고 Alt+F4로 껐을 때 앱을 다시 실행합니다. `Settings.json`에 아래처럼 적으면 켜집니다. 키가 없으면 꺼져 있어 기존 동작과 같습니다.

```json
"autoRestart": { "enabled": true, "hangRestartSeconds": 30, "restartDelaySeconds": 5 }
```

`RootLifetimeScope`가 `AutoRestartWatchdog`를 자동으로 만들므로 씬 배치나 등록 코드, 현장 PC의 설치·작업 스케줄러 등록은 필요 없습니다. 앱이 시작할 때 감시 스크립트(`AutoRestartWatchdog.ps1`, `persistentDataPath`에 매번 새로 씀)를 창 없는 PowerShell로 띄우고, 감시 스크립트가 앱 프로세스를 지켜봅니다.

- **종료 코드로 구분합니다.** 프로젝트 코드가 `QuitReason.Set(사유)`를 적고 `Application.Quit`으로 끝내면 종료 코드가 0이므로 다시 켜지지 않고 감시도 함께 끝납니다. 크래시(예: `0xC0000005`)와 `taskkill /F`처럼 프로세스를 바로 끝낸 경우(1)는 0이 아니므로 `restartDelaySeconds`초 뒤 같은 실행 파일과 인수로 다시 켭니다. 앱이 스스로 다시 켜져야 할 때는 아래 "프로젝트 코드에서 쓰기"의 `TryRequestRestart`를 씁니다. `Application.Quit(코드)`만 부르면 씬에 `ApiManagerBase`가 있거나 감시가 지켜보고 Alt+F4 재시작이 켜져 있을 때 그 코드가 아니라 Alt+F4와 같은 종료 코드로 끝납니다. 직접 0이 아닌 코드로 끝내려면 `QuitReason.Set(사유, 코드)`를 먼저 부릅니다.
- **Alt+F4도 다시 켭니다.** 사유를 적지 않은 종료(Alt+F4·창 닫기)는 종료 코드 76(`AltF4ExitCode`)으로 끝나 `restartDelaySeconds`초 뒤 다시 켜집니다. 점검하려고 앱을 끌 때는 `F` 키로 먼저 끕니다(화면 위쪽에 "... and Alt+F4 restart OFF" 표시). 그러면 Alt+F4가 종료 코드 0으로 끝나 다시 켜지지 않고, 앱을 다시 켜면 켜진 상태로 돌아갑니다. `F` 키(`WindowFocusRestorer`)가 없는 프로젝트(`ConfigureWindowFocus`를 빈 본문으로 override 등)는 끌 방법이 없으므로 Alt+F4를 다시 켜지 않습니다. `ConfigureInputBindings`에서 ToggleFocusRestore 바인딩을 지우면 끌 키 없이 Alt+F4 재시작이 켜지므로, 지우지 말고 다른 키로 바꿉니다. 프로젝트 코드가 일부러 앱을 끌 때는 `QuitReason.Set(사유)`를 먼저 부릅니다. 부르지 않고 `Application.Quit()`만 부르면 Alt+F4로 보고 다시 켭니다. Alt+F4 재시작으로 끝낼 때는 앱 로그에 "Closed with Alt+F4 ... while Alt+F4 restart is on"을 남깁니다. Windows가 종료·로그오프 중이면 종료를 미루지 않고 다시 켜지도 않습니다. Run In Background가 꺼진 프로젝트에서 포커스가 없을 때 창을 닫으면(작업 표시줄 등) 미룬 종료를 다시 끝낼 수 없으므로 다시 켜지 않고 끕니다. 씬마다 `RootLifetimeScope`를 상속한 스코프를 두는 구성에서는 새 스코프가 포커스 복구와 같이 켜진 상태로 시작합니다.
- **서버 로그:** `ApiManagerBase`를 쓰면 감시가 다시 켠 실행은 시작 로그를 `start (auto restart)`로, 같은 날 사람이 다시 켠 실행은 `start (user restart)`로, 그날 처음 켠 실행은 `start`로 보냅니다. 종료 로그는 `end (Alt + F4)`·`end (Monitor Reconnect)`처럼 사유를 괄호에 넣습니다.
- **응답 없음:** 창이 Windows에 '응답 없음'으로 판정된 상태(메시지를 5초 넘게 처리하지 못함)가 `hangRestartSeconds`초 이어지면 강제로 끄고 다시 켭니다. 큰 씬·영상 로딩으로 잠깐 막혀도 걸리지 않도록 기본 30초이며, 0이면 이 감지를 끕니다. 강제로 끈 프로세스가 끝난 것을 확인한 뒤에만 다시 켜므로(끝나지 않으면 판정 시간 뒤 다시 강제 종료를 시도) Player Settings의 **Force Single Instance**와 부딪치지 않습니다.
- **켜자마자 계속 끝나면** 앱이 60초 안에 끝나는 일이 이어질 때 두 번째부터 재시작 간격을 두 배씩 늘립니다(5초 → 10초 → 20초 …, 최대 10분). 크래시마다 Unity가 덤프를 남기므로 설정 오류 등으로 시작하자마자 죽는 상태에서 디스크가 차지 않게 하기 위함입니다. 60초 넘게 실행되면 간격이 원래대로 돌아옵니다.
- Windows가 종료·로그오프 중이면 다시 켜지 않습니다.
- 다시 켠 앱도 같은 감시 스크립트가 계속 지켜봅니다. 다시 켜진 앱은 시작 로그에 "Restarted by the watchdog ... (exit code -1073741819 (0xC0000005))"처럼 이유를 경고로 남기고(코드에서는 `RestartReason`), 감시를 또 띄우지 않습니다.
- 감시 스크립트가 시작·재시작·종료한 시각과 이유는 앱 로그 폴더(`persistentDataPath/Logs`)의 `AutoRestart.log`에 남습니다.
- 값은 앱을 시작할 때 감시 스크립트에 넘기므로, 바꾸면 `F`로 Alt+F4 재시작을 끄고 Alt+F4로 끈 뒤 다시 켜야 반영됩니다. 크래시로 다시 켜진 동안에는 처음 띄운 감시의 값이 그대로 쓰입니다.
- 점검 등으로 앱을 끄려면 `F`로 Alt+F4 재시작을 끈 뒤 Alt+F4를 누릅니다.
- 작업 관리자의 '작업 끝내기'는 앱이 응답하면 창 닫기와 같은 종료 요청을 보내는 것으로 보여(같은 Windows API `EndTask`로 시험), Alt+F4와 같이 `F`로 끄지 않았으면 다시 켜집니다. 앱이 응답하지 않을 때는 강제로 끝나므로 다시 켜지고, 응답 없음 감지도 따로 동작합니다.
- 크래시가 이어져 재시작을 기다리는 동안에는 끌 앱 창이 없습니다. 이때 재시작을 멈추려면 감시 스크립트를 끝냅니다. 작업 관리자 **세부 정보** 탭의 열 머리글을 오른쪽 클릭해 **명령줄** 열을 켜고, 명령줄에 `AutoRestartWatchdog.ps1`이 있는 `powershell.exe`를 끝냅니다. `autoRestart.enabled`를 false로 바꾸는 것만으로는 이미 떠 있는 감시가 멈추지 않습니다.
- 재시작을 기다리는 동안 앱을 직접 켜도 됩니다. 직접 켠 앱이 감시를 새로 띄우고, 대기가 끝나 예전 감시가 실행한 앱은 Player Settings의 **Force Single Instance** 때문에 곧바로 정상 종료(종료 코드 0)되므로 예전 감시도 함께 끝납니다. 이때 이미 떠 있는 앱 창이 한 번 앞으로 올 수 있습니다. 감시는 기다리는 동안 앱이 켜졌는지 확인하지 않으므로, Force Single Instance를 끈 프로젝트에서는 앱이 두 개 뜹니다.
- 그룹 정책으로 PowerShell 스크립트 실행을 막아 둔 PC에서는 감시가 뜨지 않을 수 있습니다. 앱을 켠 뒤 `AutoRestart.log`에 "Watching" 줄이 생기는지 확인합니다.
- `Settings.json`을 읽지 못해 대체 설정으로 동작할 때는 감시를 띄우지 않습니다.
- PC 재부팅 뒤 앱을 켜는 일은 하지 않습니다. 기존처럼 시작 프로그램 등으로 켭니다.
- 감시 스크립트만 작업 관리자에서 끄면 그 앱 실행 동안에는 감시가 없습니다. 다음에 앱이 시작될 때 다시 띄웁니다.
- Windows 스탠드얼론 빌드에서만 동작하며, 에디터에서는 띄우지 않습니다. 기능을 아예 빼려면 `ConfigureAutoRestart`를 빈 본문으로 override합니다.

**프로젝트 코드에서 쓰기:** `AutoRestartWatchdog`의 정적 API로 상태를 읽고 재시작을 요청합니다. 환경 변수 이름을 복사해 읽지 않습니다(템플릿이 이름을 바꾸면 컴파일 오류 없이 어긋납니다).

| API | 설명 |
|-----|------|
| `WasRestarted` / `RestartReason` | 이번 실행이 감시가 다시 켠 실행인지와 그 이유(`"exit code -1073741819 (0xC0000005)"`, `"not responding for 30s"`, `"restart requested by the app (exit code 75)"`, `"closed with Alt+F4 (exit code 76)"`). 다시 켠 실행이 아니면 false / null |
| `IsWatching` | 감시가 지금 이 앱을 지켜보는지. 감시를 띄운 직후 감시가 앱을 잡을 때까지(보통 몇 초), 꺼져 있거나 에디터이거나 감시 실행에 실패했거나 감시가 끝났으면 false |
| `WaitUntilWatchingAsync(token)` | 감시를 띄울지와 띄운 감시가 지켜보기 시작했는지가 정해질 때까지 기다린 뒤 `IsWatching`을 돌려줌. `ConfigureAutoRestart`를 빈 본문으로 override하면 끝나지 않으므로 시간 제한 토큰을 넘김. 토큰이 취소되면 `OperationCanceledException`이고, 그 뒤 코드는 취소가 일어난 스레드에서 이어지므로 시간 제한은 `CancelAfterSlim`(PlayerLoop에서 취소)으로 검 |
| `TryRequestRestart(reason)` | 감시가 지켜보고 있으면 종료 코드 75(`RestartRequestedExitCode`)로 끝내 `restartDelaySeconds`초 뒤 다시 켜지게 하고 true. 지켜보고 있지 않거나 다른 종료(`QuitReason.Set`으로 사유를 적은 종료·Alt+F4)가 이미 진행 중이면 끄지 않고 false. 종료 로그에는 `end ({reason})`로 남음 |

```csharp
// 예: 모니터가 다시 연결되면 앱을 다시 켜서 해상도를 새로 잡음. 앱 시작 직후에도 부를 수 있으면 먼저 감시 결과를 기다림.
// 시간 제한은 CancelAfterSlim으로 걸어 메인 스레드(PlayerLoop)에서 취소되게 함. CancelAfter는 스레드 풀 타이머에서 취소하므로
// 시간이 다 되면 아래 코드가 메인 스레드 밖에서 이어지고, 그 뒤에 화면을 바꾸는 등 Unity API를 부르면 오류가 남.
using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(destroyCancellationToken);
using IDisposable timeoutTimer = timeout.CancelAfterSlim(TimeSpan.FromSeconds(30), DelayType.Realtime);
(bool isCanceled, bool isWatching) = await AutoRestartWatchdog.WaitUntilWatchingAsync(timeout.Token).SuppressCancellationThrow();

// 다시 켜진 뒤 같은 이유로 계속 재시작하지 않도록, 감시가 다시 켠 실행이면 한 번 더 요청하지 않음.
if (!isCanceled && isWatching && !AutoRestartWatchdog.WasRestarted)
{
    AutoRestartWatchdog.TryRequestRestart("Monitor Reconnect");
}
```

앱이 60초 안에 다시 요청하는 일이 이어지면 크래시와 같이 재시작 간격을 두 배씩 늘립니다. 프로젝트가 직접 `Application.wantsToQuit`에서 false를 돌려 종료를 취소(확인 창 등)한다면 취소할 때 `QuitReason.Clear()`를 부릅니다. 부르지 않으면 종료가 진행 중인 상태로 남아 `TryRequestRestart`가 계속 false를 돌려주고, 이후 종료의 종료 코드도 의도와 달라집니다(예: `ApiManagerBase`가 있으면 `F`로 끈 뒤 Alt+F4로 꺼도 다시 켜지고, 없으면 `F`를 켜 둔 Alt+F4도 다시 켜지지 않음).

## 옵션 패널 (O 키)

`O` 키를 누르면 `SystemCanvas` 위에 옵션 패널이 열리고, 다시 누르거나 **Close**를 누르면 닫힙니다. 열려 있는 동안에는 화면 전체가 어둡게 덮여 뒤의 UI 버튼이 눌리지 않습니다(SystemCanvas가 sortingOrder 30000으로 맨 위). uGUI를 거치지 않는 입력(키보드 단축키, `Mouse.current` 를 직접 읽는 코드, `OnMouseDown`)은 막지 않습니다. 마우스로 조작하도록 커서가 보이고, 닫으면 열 때 상태로 돌아갑니다. 씬에 EventSystem이 있어야 누를 수 있습니다(없으면 열 때 경고 로그).

- **Settings 탭(기본)**: 열 때마다 `Settings.json`을 새로 읽어 역할별 서브 탭에 보여 줍니다. 순서는 파일의 키 순서가 아니라 아래 순서로 고정이고, 배열(`soundCategories`·`sounds`·`fonts`)만 적은 순서를 따릅니다.
  - **General**: `useInactivityTimer`·`resetTime`·`targetFrameRate`·`useHardwareDecoding`
  - **Window**: `focusRestoreDelay`·`focusRestoreRetryInterval`·`alwaysOnTop`
  - **Auto restart**: `autoRestart`(켜기, 응답 없음 판정 시간, 재시작 대기 시간)
  - **Sound**: `masterVolume`, 카테고리마다 볼륨·출력 장치·시험음 버튼, `sounds[].volume`([소리 카테고리와 출력 장치](#소리-카테고리와-출력-장치-soundmanager))
  - **Server**: `apiUrl` 글자 칸(Enter나 칸 밖을 누르면 적용, 앞뒤 공백은 지움)
  - **Fonts**: `fonts[key]`(주소)를 읽기 전용으로 보여 주며 패널에서 바꾸지 않음
  - **Project**: 프로젝트가 `SettingsTab` 에 더한 항목. 항목이 있을 때만 버튼이 보임
- **Save and restart**: 파일에 저장한 뒤 [자동 재시작](#자동-재시작-autorestartwatchdog-windows-전용) 감시가 지켜보고 있으면 앱을 다시 켭니다(`TryRequestRestart("options saved")`, 서버 로그 `end (options saved)`). 설정을 읽는 매니저들은 시작할 때 한 번만 읽으므로 다시 켜야 모든 값이 적용됩니다. 감시가 꺼져 있거나 에디터면 끄지 않고 "Saved. Restart the app to apply."만 보여 줍니다. 저장하지 않고 닫으면 바꾼 값은 버려집니다.
- 저장하면 파일 전체를 다시 씁니다. 들여쓰기와 줄바꿈 문자는 원래 파일에 맞추고 소수는 `1.3` 처럼 짧게 적지만, 한 줄로 적은 객체는 여러 줄로 펼쳐지고 키 순서는 `Settings` 클래스의 순서로 바뀝니다. `Settings` 클래스에 없는 키는 지워지고, 생략했던 키는 지금 값으로 적힙니다. 미지정 값(`hangRestartSeconds` 생략, `restartDelaySeconds`·`focusRestoreDelay` 0 등)은 실제로 쓰이던 기본값(30초, 5초, 3초)으로 적혀 동작은 같습니다.
- 파일을 읽지 못하면(없음, 형식 오류) 항목 없이 안내만 보이고 저장 버튼이 막혀, 고칠 수 있는 파일을 기본값으로 덮어쓰지 않습니다.

프로젝트 옵션은 `GameManagerBase.ConfigureOptions`를 override해 더합니다. `Start`에서 한 번 불립니다. 항목은 값을 읽는 getter와 바꾸는 setter로 연결하고, 패널을 열거나 탭을 고를 때마다 getter로 다시 그립니다(항목을 더할 때도 getter를 한 번 부름). setter는 조작할 때 바로 불리므로 값을 적용하거나 저장하는 일은 setter가 맡습니다(Settings.json 저장 버튼에는 포함되지 않음).

```csharp
public class GameManager : GameManagerBase
{
    [SerializeField] private GameObject debugOverlay;
    [SerializeField] private float cameraSpeed = 1f;
    [SerializeField] private float startDelay = 2f;

    protected override void ConfigureOptions(OptionsPanel options)
    {
        // 새 탭
        OptionsTab camera = options.AddTab("Camera");
        camera.AddSlider("Speed", 0.1f, 3f, () => cameraSpeed, value => cameraSpeed = value);
        camera.AddStepper("Start delay (s)", 0f, 10f, 0.5f, () => startDelay, value => startDelay = value);
        camera.AddButton("Reset camera", ResetCamera);

        // 기본 Settings 탭의 Project 서브 탭에 더하기
        options.SettingsTab.AddToggle("Show debug overlay", () => debugOverlay.activeSelf, value => debugOverlay.SetActive(value));
    }

    private void ResetCamera()
    {
        // 프로젝트의 카메라 초기화
    }
}
```

- `AddToggle(label, getter, setter)`: 켜기·끄기
- `AddSlider(label, min, max, getter, setter)`: 끌어서 정하는 연속 값(소수 둘째 자리까지 표시하고, setter에도 소수 둘째 자리로 반올림한 뒤 `min`~`max` 안으로 자른 값을 넘김)
- `AddStepper(label, min, max, step, getter, setter)`: `-`·`+` 버튼으로 `step`씩 바꾸는 값. `step`의 배수로 맞추고 `min`~`max` 안으로 자릅니다. 가운데 숫자를 누르면 키보드로 직접 적을 수 있고, 이때는 `step`의 배수로 맞추지 않고 보이는 자릿수로 반올림한 뒤 `min`~`max` 안으로 자릅니다. 버튼으로 바꾼 값과 적은 값 모두 보이는 만큼만 setter에 넘깁니다(간격이 정수면 정수, 아니면 소수 둘째 자리. 그래서 `step` 은 0.01 이상으로, `min`·`max` 는 보이는 자릿수로 잡음)
- `AddText(label, getter)`: 값을 보여 주기만 하는 글자(주소·경로·버전 등). 빈 값은 `(empty)`
- `AddInput(label, getter, setter, lines = 1)`: 글자를 적어 바꾸는 입력 칸(주소·이름·목록 등). `lines` 가 2 이상이면 그 줄 수만큼 높고 Enter로 줄을 바꾸는 여러 줄 칸입니다. 한 줄 칸의 Enter나 칸 밖을 누르면(다른 버튼·탭·패널 닫기 포함, 여러 줄 칸의 Enter는 줄바꿈) setter가 불리고, Escape로 취소했거나 글자가 그대로면 불리지 않습니다. 적는 동안에는 `O` 키가 패널을 닫지 않고 D·I·M·F 단축키도 실행되지 않습니다. `lines` 가 1보다 작으면 `ArgumentOutOfRangeException` 을 던집니다
- `AddSecretInput(label, getter, setter)`: API 키·비밀번호처럼 가려야 하는 한 줄 입력 칸. 값은 `●` 로 가려 보이고 가려 있는 동안은 복사할 수 없으며, 옆의 눈 버튼을 누를 때만 보입니다. 패널을 닫거나 다른 탭을 고르거나, 서브 탭 안의 칸이면 다른 서브 탭을 고를 때 다시 가립니다. 값을 로그에 남기지 않는 일은 setter가 맡습니다
- `AddPreview(label, getter, height, visibleChanged = null)`: 카메라 화면처럼 바뀌는 그림(`Texture`)을 `height` 높이의 칸에 비율대로 보여 주고 그 `RawImage` 를 돌려줍니다. 줄이 보이는 동안 매 프레임 getter를 부르므로 만들어 둔 텍스처를 돌려주기만 하고, null이면 `(no image)` 를 보입니다. 돌려준 `RawImage` 의 `uvRect` 로 좌우를 뒤집거나 그 자식으로 UI를 더해 그림 위에 겹쳐 그립니다(그림이 없으면 함께 숨음). 줄이 숨어 있는 동안에는 getter를 부르지 않습니다. `visibleChanged` 는 줄이 보이기 시작하면 true, 숨으면 false로 불려 보일 때만 카메라를 켜는 데 씁니다. 처음에는 false로 불리지 않으므로 카메라는 꺼 둔 채 시작합니다. `height` 가 60보다 작으면 `ArgumentOutOfRangeException` 을 던집니다
- `AddChoice(label, options, getter, setter)`: 정해진 목록에서 하나를 고르는 값(출력 장치, 모드 이름 등). 고른 글자 양옆의 `<` `>` 로 앞뒤 항목을 고르고, 끝에서 넘기면 반대쪽 끝으로 돌아갑니다. getter·setter는 `options` 의 번호(0부터)를 주고받고, getter가 범위 밖 번호를 주면 `(none)` 으로 보입니다. `options` 는 만들 때 복사합니다. 비어 있으면 `ArgumentException` 을 던집니다
- `AddButton(label, onClick)`: 누르면 실행
- `Refresh()`: 그 탭의 항목을 getter로 다시 그립니다. 버튼·토글 콜백이나 비동기 작업이 같은 탭의 다른 값(`AddText` 상태 글 등)을 바꾼 뒤 부르면 패널을 닫지 않고도 바뀐 값이 보입니다. 적는 중인 입력 칸은 덮지 않고, 보이는 서브 탭도 함께 다시 그립니다. `options.SettingsTab.Refresh()` 는 Project 서브 탭의 프로젝트 항목만 다시 그려 `Settings.json` 항목의 저장 안 한 값이 그대로 남습니다
- 글자 입력 칸에 적는 중인지는 `TextInputFocus.IsTyping` 으로 압니다. 프로젝트의 한 글자 단축키도 이 값이 true면 무시하면 적는 글자와 함께 실행되지 않습니다
- `AddSubTab(title)`: 탭 아래에 서브 탭을 더하고 `OptionsTab` 을 돌려줍니다. 서브 탭 버튼은 탭 줄 아래에 한 줄 더 생기고, 고른 서브 탭의 항목만 보입니다(처음 더한 서브 탭이 먼저 보임). 탭에 직접 더한 항목은 어느 서브 탭에서든 그 위에 늘 보입니다. `AddTab` 으로 만든 탭에서만 쓸 수 있고, `SettingsTab`(Settings 탭의 Project 서브 탭)이나 서브 탭에서 부르면 `InvalidOperationException` 을 던집니다
- `options.AddFooterButton(tab, label, onClick)`: `AddTab` 으로 만든 탭에 아래 줄 버튼을 하나 더하고 그 `Button` 을 돌려줍니다. 그 탭을 골랐을 때만 닫기 버튼 바로 왼쪽(Settings 탭의 **Save and restart** 자리)에 보입니다. 프로젝트 탭의 저장 버튼을 Settings 탭과 같은 자리에 둘 때 쓰고, 누를 수 있는지는 돌려받은 `Button.interactable` 로 정합니다. `SettingsTab`·서브 탭이면 `ArgumentException`, 한 탭에 두 번 더하면 `InvalidOperationException` 을 던집니다
- 탭이나 서브 탭이 줄 너비를 넘으면 줄이 창 밖으로 나가지 않고 잘려 보이며, 줄 아래에 얇은 가로 스크롤바가 나타납니다. 줄을 좌우로 끌거나 마우스 휠을 굴리거나 스크롤바를 끌어 넘깁니다

```csharp
// 카메라가 여럿이라 항목이 많을 때 서브 탭으로 나누기
OptionsTab cameras = options.AddTab("Cameras");
cameras.AddToggle("Use cameras", () => useCameras, value => useCameras = value); // 모든 서브 탭 위에 보임

OptionsTab front = cameras.AddSubTab("Front");
front.AddSlider("Exposure", 0f, 2f, () => frontExposure, value => frontExposure = value);

OptionsTab rear = cameras.AddSubTab("Rear");
rear.AddSlider("Exposure", 0f, 2f, () => rearExposure, value => rearExposure = value);

// 글자 값, 가릴 키, 보면서 맞추는 미리보기
OptionsTab server = options.AddTab("Server");
server.AddInput("Server URL", () => serverUrl, value => serverUrl = value);
server.AddInput("Places (one per line)", () => string.Join("\n", places), value => places = value.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries), 4);
server.AddSecretInput("API key", () => apiKey, value => apiKey = value);
RawImage view = rear.AddPreview("Rear camera", () => rearCameraTexture, 300f, isVisible => rearCamera.enabled = isVisible);
view.uvRect = new Rect(1f, 0f, -1f, 1f); // 좌우 반전
```

```csharp
// 버튼이 바꾼 상태 글을 바로 보이기
OptionsTab device = options.AddTab("Device");
device.AddText("Status", () => status);
device.AddButton("Test connection", () =>
{
    status = TestConnection() ? "Connected" : "Failed";
    device.Refresh();
});

// 저장 버튼을 닫기 버튼 옆(아래 줄)에 두기
options.AddFooterButton(device, "Save and restart", SaveAndRestart);

// 열 때 저장된 값을 읽고, 저장하지 않고 닫으면 바꾼 값을 버리기
editing = LoadSavedValues(); // 항목을 더할 때도 getter가 불리므로 먼저 채움
device.AddInput("Device name", () => editing.name, value => editing.name = value);
options.OpenChanged.Subscribe(_ => editing = LoadSavedValues()).AddTo(this);
```

- 다른 컴포넌트에서는 `SystemCanvas.Options`로 같은 패널을 받습니다. 열고 닫기는 `Open`·`Close`·`Toggle`, 상태는 `IsOpen`, 열리고 닫히는 알림은 `OpenChanged`(열리면 true, 닫히면 false)입니다. true는 항목을 그리기 전에, false는 적던 입력 칸의 setter가 불린 뒤에 나갑니다. true 알림 안에서 `Close` 를 부르면 패널이 열리지 않습니다. 이때 뒤에 구독한 쪽은 false를 true보다 먼저 받으므로, 구독이 여럿이면 열려 있는지는 알림 값 대신 `IsOpen` 으로 확인합니다.

## 단축키 (기본 제공)

| 키 | 동작 (System 맵 액션) |
|---|---|
| `D` | [로그 뷰어](#로그-뷰어와-런타임-인스펙터-d-i-키) 토글 (ToggleDebug) |
| `I` | [런타임 인스펙터](#로그-뷰어와-런타임-인스펙터-d-i-키) 토글 (ToggleInspector) |
| `M` | 커서 표시 토글 (ToggleMouse) |
| `F` | 창 포커스 복구 끄기/켜기, `alwaysOnTop`을 켰으면 항상 위도, 자동 재시작 감시가 있으면 Alt+F4 재시작도 함께 (ToggleFocusRestore) |
| `O` | [옵션 패널](#옵션-패널-o-키) 열기/닫기 (ToggleOptions) |

> 기본 바인딩은 `Runtime/Input/TemplateInputActions.inputactions`에 있습니다. 패키지 파일을 고치지 말고, 프로젝트의 `RootLifetimeScope` 파생 클래스에서 `ConfigureInputBindings`를 override해 바꾸세요. 컨테이너가 `TemplateInputActions`를 만든 직후, 어떤 컴포넌트가 받아 켜기 전에 호출됩니다.

```csharp
public class GameLifetimeScope : RootLifetimeScope
{
    protected override void ConfigureInputBindings(TemplateInputActions inputActions)
    {
        // 다른 키 하나로 바꾸기
        inputActions.System.ToggleDebug.ApplyBindingOverride("<Keyboard>/f12");

        // Ctrl+F 조합으로 바꾸기 (스캐너 입력과 겹치지 않게)
        InputAction toggleFocus = inputActions.System.ToggleFocusRestore;
        toggleFocus.ChangeBinding(0).Erase();
        toggleFocus.AddCompositeBinding("OneModifier")
            .With("Modifier", "<Keyboard>/ctrl")
            .With("Binding", "<Keyboard>/f");
    }
}
```

> `RootLifetimeScope`를 쓰지 않거나 `ConfigureCoreComponents`에서 `TemplateInputActions` 등록을 뺀 프로젝트는 `GameManagerBase`가 입력 액션을 직접 만들므로 이 override가 적용되지 않고, 포커스 복구 토글 키(`F`)와 옵션 패널 토글 키(`O`)도 동작하지 않습니다(포커스 복구는 켜진 채로 동작, 옵션 패널은 코드에서 `SystemCanvas.Options` 로만 열 수 있음). 이때 `alwaysOnTop`을 켜면 항상 위도 끌 수 없으므로 시작할 때 경고 로그가 남습니다.

## 로그 뷰어와 런타임 인스펙터 (D, I 키)

둘 다 서드파티 없이 IMGUI로 그리며, 닫아 둔 동안에는 그리지 않습니다. 열어 둔 화면의 글자 입력 칸에 적는 동안에는 D·I·M 등 한 글자 단축키가 동작하지 않습니다(`TextInputFocus.IsTyping`).

**로그 뷰어(`LogViewer`, D 키)** — 화면 전체에 Unity 로그를 보여 줍니다.

- 위 도구 모음: `Clear`(지우기), `Collapse`(같은 로그 묶기), `Clear On Load`(켜 두면 Single 모드로 장면을 바꿀 때마다 지워 지금 장면의 로그만 보임. Additive로 더할 때는 그대로), `Time`·`Scene`·`Memory`·`FPS`(줄마다 그 로그가 들어온 순간의 값 표시, 버튼 아이콘 아래 글은 지금 값), `Graph`(아래 칸을 로그별 FPS·메모리 그래프로. FPS는 초록 점, 메모리는 파란 점, 맨 아래 작은 막대는 로그 종류 색. 높이와 위·아래 줄의 Max·Min, 아래 줄의 Avg는 보관 중인 전체 로그 기준이라 옆으로 넘겨도 바뀌지 않음. 칸을 누르면 그 로그를 골라 위 목록이 그 줄로 스크롤됨), 검색 칸, `Copy`(고른 로그를 클립보드로. 글자 칸에 적는 중이 아니면 Ctrl+C도 같음. 고른 로그가 없으면 Ctrl+C는 아무것도 안 함), `Save`(`persistentDataPath/logs.txt` 로 저장), `Info`(앱 버전, 빌드한 컴퓨터와 시각(`Build`, 빌드할 때 `StreamingAssets/build_info` 에 저절로 씀), 기기·그래픽·메모리·OS·시각 정보, 도구 모음 버튼 숨기기, 화면 크기(한 줄 높이 16~64, 글자는 그 절반)), 오른쪽에 로그·경고·오류 거르기와 개수, `Close`. 도구 모음 버튼은 아이콘을 위에, 이름(`Time`·`Scene`·`Memory`·`FPS` 는 지금 값, 거르기 버튼은 개수)을 아래에 두어 폭을 줄였고, 켜진 토글은 파란 바탕이 됨. 세로 모니터처럼 버튼이 한 줄에 다 들어가지 않으면 여러 줄로 감싸고(거르기·`Close` 는 마지막 줄 오른쪽 끝), 화면이 세로면 로그 한 줄을 두 줄 높이로 줄바꿈해 보여 줌.
- 줄을 누르면 아래 칸에 스택 추적, 맨 아래 줄에 그 로그의 시각·장면·메모리·FPS가 보입니다. 누른 채 끌면 스크롤됩니다(터치 화면).
- 로그와 기록이 20MB(`maxSizeMb`)를 넘으면 모두 지우고 그 사실을 첫 줄에 남깁니다. 보기 설정은 PlayerPrefs(`HuliacDev.LogViewer.*`)에 남고, 열림 상태는 남기지 않아 앱을 켜면 늘 닫혀 있습니다.
- 정보 화면의 `User` 줄에는 `LogViewer.UserData` 에 넣은 글(설치 장소 등)이 보입니다. 코드에서는 `Show`·`Hide`·`Toggle`·`Clear`·`SaveToFile` 을 부를 수 있습니다.

**런타임 인스펙터(`RuntimeInspectorPanel`, I 키)** — `SystemCanvas` 의 `Container` 자리(오른쪽)에 위는 하이어라키, 아래는 인스펙터를 Unity 에디터(어두운 테마)처럼 그립니다. 캔버스 배율을 따릅니다.

- 창 크기: 왼쪽 가장자리를 끌면 폭, 아래 가장자리를 끌면 높이, 왼쪽 아래 모서리는 둘 다 바뀝니다(오른쪽·위는 그대로). `Inspector` 탭을 위아래로 끌면 하이어라키와 인스펙터의 나눔이 바뀝니다. 가장자리나 탭을 두 번 누르면 처음 크기로 돌아갑니다. `Hierarchy` 탭 줄 오른쪽 `Aa` 슬라이더로 글자·줄 크기(한 줄 높이 16~64)를 바꿉니다. 모두 PlayerPrefs(`HuliacDev.RuntimeInspector.*`)에 남고, 해상도가 바뀌어 창이 화면 밖으로 나가면 안으로 들입니다.
- 로그: 고른 오브젝트(`Selected 장면/경로`), 바꾼 값(`Set 오브젝트.컴포넌트.멤버 = 값`, 글자 입력·끌기는 멈춘 뒤 한 줄), 켜고 끄기, 컴포넌트 더하기·빼기, 버튼 메서드를 `[RuntimeInspector]` 로 남깁니다. I 키로 열고 닫은 것은 `[GameManagerBase]` 가 남깁니다.

- 하이어라키: 불러온 장면과 DontDestroyOnLoad. 누르면 고르고, Ctrl은 더하기·빼기, Shift는 범위. 검색 칸에 이름 일부를 적으면 맞는 오브젝트만 보입니다. 길게 누른 뒤 끌어서 인스펙터의 오브젝트 참조 칸에 놓으면 그 오브젝트(또는 그 형식의 컴포넌트)가 들어갑니다. 맨 아래 줄은 고른 오브젝트의 경로입니다.
- 인스펙터: GameObject의 켜기·이름·태그·레이어, 컴포넌트 켜기·`Remove`·`Add Component`. public이거나 `[SerializeField]` 인 필드와 getter가 public이고 setter가 있는(읽고 쓰는) 속성을 보이며, `[HideInInspector]`·`[NonSerialized]`·`[Obsolete]` 는 뺍니다. Transform은 Local Position·Local Euler Angles·Local Scale만 보입니다.
- 값 칸: 숫자는 이름을 누른 채 좌우로 끌어도 바뀌고 `[Range]` 는 슬라이더, enum(플래그 포함)·레이어·오브젝트 참조는 고르기 창, Color는 색 고르기 창, 배열·List는 `Size` 로 크기 바꾸기, `[Serializable]` 클래스·구조체는 5단계까지 펼칩니다. 참조 칸의 `→` 는 그 오브젝트로 갑니다. `[Tooltip]` 은 이름 위에 마우스를 두면 보입니다.
- 매개변수 없는 메서드에 `[InspectorButton("라벨")]`(`HuliacDev.Debugging`)을 붙이면 그 컴포넌트 아래에 버튼이 생깁니다. 예외가 나면 로그로 남깁니다.

```csharp
using HuliacDev.Debugging;

public class QuizController : MonoBehaviour
{
    [InspectorButton("Reset Score")]
    private void ResetScore() { ... }
}
```

## 에디터 메뉴

### 스택 패키지 업데이트 (Tools > Update Stack Packages)

이 템플릿 스택의 UPM 패키지(VContainer, UniTask, MessagePipe, R3, ZLogger, ZString, NuGetForUnity, MCP for Unity, 이 패키지)만 골라 최신으로 올리고, 이어서 NuGetForUnity 창의 **Updates** 탭에 뜨는 NuGet 패키지(정식 버전)를 모두 올립니다. URP·Input System·Addressables처럼 프로젝트가 버전을 고정한 UPM 패키지는 건드리지 않습니다.

- UPM 패키지는 한 번의 요청으로 함께 올립니다. 하나씩 올리면 패키지가 바뀔 때마다 다시 컴파일되어 다음 요청이 "exclusive access" 오류로 실패하거나 남은 순서가 사라졌습니다.
- UPM 업데이트로 다시 컴파일되더라도 NuGet 업데이트는 컴파일이 끝난 뒤 이어서 실행됩니다.
- NuGetForUnity는 패키지를 다시 설치할 때 의존성을 최소 버전으로 다시 깔아, 먼저 올린 의존성이 도로 내려갈 수 있습니다(예: ZLogger 2.6.0을 설치하며 `System.IO.Hashing`이 8.0.0으로). 그래서 업데이트가 없을 때까지 최대 3번 올리고, 마지막에 한 번 더 확인합니다. 그래도 남으면 경고를 남깁니다.
- NuGetForUnity가 없는 프로젝트에서는 NuGet 단계를 건너뜁니다.
- 결과는 콘솔에 `[PackageUpdater]`로 남습니다. 업데이트 뒤에는 컴파일 오류와 테스트를 확인하세요.

### 빌드와 보관 (Build > Windows Build)

Build Settings의 씬 목록과 **Development Build** 설정으로 Windows 64비트 빌드를 **임시 빌드 폴더**의 `HuliacDevBuild/<프로젝트 폴더 이름>/`(`<Product Name>.exe`)에 만들고, 성공하면 이어서 아래를 한 뒤 그 폴더를 지웁니다. 그래서 프로젝트 폴더에는 빌드가 남지 않습니다. 임시 빌드 폴더는 기본이 `%TEMP%` 이고(빌드는 `%TEMP%/HuliacDevBuild/<프로젝트 폴더 이름>/`) Preferences에서 바꿀 수 있습니다(아래). 그 폴더가 있는 드라이브에 빌드 크기만큼, `%TEMP%` 가 있는 드라이브(보통 C:)에 보관 zip 크기만큼 여유 공간이 필요합니다.

- 보관이나 복사가 실패했거나 아무 데도 옮기지 않았으면(복사를 건너뜀) 빌드를 지우지 않고 남기며, 위치를 콘솔 경고로 알립니다(복사 실패는 창에도 적습니다). 남긴 빌드는 다음에 임시 빌드 폴더로 빌드할 때(보관이나 복사할 곳이 있을 때) 비웁니다. 빌드 자체가 실패해도 만들다 만 파일이 남으며, 다음 빌드 때 같이 비웁니다. 임시 빌드 폴더를 바꾸면 이전 폴더에 남은 빌드는 직접 지웁니다.
- 보관 폴더도 복사 폴더도 쓸 수 없으면(보관 없이 빌드를 고르고, 복사 폴더가 비었거나 '복사 안 함'이거나 그 폴더가 없음) 빌드가 남을 곳이 없으므로 프로젝트의 `Build/` 폴더에 만들고 그대로 둡니다.
- 이전 빌드의 파일이 섞이지 않도록 빌드 전에 빌드 폴더를 비우므로, 프로젝트의 `Build/` 폴더에는 다른 파일을 두지 않습니다(빌드한 앱이 실행 중이라 비우지 못하면 알리고 멈춥니다). 예전 버전이 만든 `Build/` 폴더는 지워도 됩니다.

1. **빌드 보관 폴더**가 정해져 있으면 `<보관 폴더>/<프로젝트 폴더 이름>/<YYMMDD>-<N>/`에 버전 관리용 zip(`<프로젝트 폴더 이름>_v<bundleVersion>.zip`)과 `BuildInfo.txt`(버전, 빌드 시각과 그날 몇 번째 빌드인지, git 브랜치·커밋, 커밋하지 않은 변경이 있었는지. git 값은 빌드 전에 읽음)를 둡니다. N은 그날 몇 번째로 보관한 빌드인지이며(예: `261103-1`, `261103-2`), 빌드마다 새 폴더를 만들어 이전 보관본을 덮어쓰지 않습니다.
2. **복사 폴더**가 정해져 있고 그 폴더가 있으면(드라이브가 연결돼 있으면) '빌드 뒤 복사' 설정에 따라 묻거나 바로 `<복사 폴더>/<프로젝트 폴더 이름>/`에 빌드 폴더를 압축 없이 복사합니다(현장 PC로 옮길 빌드, 항상 최신 빌드만 둠). 복사 전에 `<복사 폴더>/<프로젝트 폴더 이름>/`을 비우므로 그 폴더에 따로 넣어 둔 파일도 지워집니다. 다른 프로그램이 그 폴더의 파일을 쓰고 있어 비우지 못하면 복사하지 않고 오류 로그를 남깁니다. 묻는 창(**Copy Build**)에서 **Don't ask again**을 체크하면 누른 버튼(**Copy** / **Skip**)에 따라 '항상 복사'나 '복사 안 함'으로 바뀝니다. 보관이 실패해도 복사는 합니다.

Unity가 함께 만드는 현장에 보내면 안 되는 폴더(`*_BurstDebugInformation_DoNotShip`, IL2CPP의 `*_BackUpThisFolder_ButDontShipItWithYourGame`)는 zip과 복사에서 모두 뺍니다. 임시 빌드 폴더에 빌드했으면 이 폴더들도 빌드와 함께 지워집니다.

보관 폴더, 복사 폴더, '빌드 뒤 복사'(매번 묻기 / 항상 복사 / 복사 안 함), 임시 빌드 폴더는 **Edit > Preferences > HuliacDev Build**(또는 **Build > Setting**)에서 정합니다. 팀원·PC마다 다를 수 있어 프로젝트가 아니라 그 PC의 Unity 환경설정(EditorPrefs)에 저장되며, 그 PC의 모든 프로젝트가 같은 값을 씁니다. 보관 폴더가 정해지지 않았거나 찾을 수 없으면(드라이브가 연결되지 않음) 빌드 전에 **Open Settings** / **Build Without Archiving** / **Cancel** 중에서 고릅니다. 임시 빌드 폴더는 비우거나 **기본값** 버튼을 누르면 `%TEMP%` 로 돌아갑니다. 빌드할 때마다 그 아래 `HuliacDevBuild/<프로젝트 폴더 이름>/` 을 통째로 비우므로(정한 폴더 바로 아래의 같은 이름 폴더는 건드리지 않음), `HuliacDevBuild` 폴더에는 다른 파일을 두지 않습니다. 직접 정한 폴더가 없거나(드라이브가 연결되지 않음), 경로가 잘못됐거나, 프로젝트·보관·복사 폴더와 겹치면 빌드하지 않고 알립니다. 이 경로들은 저장소에 들어가지 않으므로, 저장소를 받은 팀원은 처음 빌드할 때 자기 경로를 정합니다.

- 설치 태그는 붙이지 않습니다. 현장에 설치한 버전은 `BuildInfo.txt`의 커밋을 보고 따로 태그합니다.
- 빌드할 때 URP가 URP 에셋의 셰이더 필터 값(`m_Prefilter…`)을 프로젝트에서 쓰는 기능에 맞춰 다시 쓰므로, 처음 빌드하면 URP 에셋이 바뀐 것으로 보일 수 있습니다. 설정이 같으면 Development 여부와 관계없이 다음 빌드도 같은 값을 쓰므로 한 번 커밋해 두면 다시 생기지 않습니다. 되돌리면 빌드할 때마다 다시 생기고, 다음 빌드의 `BuildInfo.txt`에 커밋하지 않은 변경으로 남습니다.
- 보관·복사 없이 프로젝트의 `Build/`에 빌드할 때를 위해 프로젝트의 `.gitignore`에 `/[Bb]uild/`가 있어야 빌드 결과가 git에 들어가지 않습니다.
