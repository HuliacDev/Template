# HuliacDev Template

전시·키오스크형 Unity 앱의 공통 기능을 모은 패키지(`com.huliacdev.template`)입니다. `Settings.json` 하나로 현장 설정을 제어하므로, 빌드한 뒤에도 코드 수정 없이 기획 변경에 대응할 수 있습니다.

## 주요 기능

- 현장 설정: `StreamingAssets/Settings.json` 하나로 효과음·폰트·무입력 복귀·프레임레이트·자동 재시작을 빌드한 뒤에도 바꿉니다.
- DI 구성: `RootLifetimeScope` 가 로깅·MessagePipe·설정·입력과 씬에 둔 공통 매니저(UI·Fade·Sound·Video, API 로그, Arduino, 무입력 타이머)를 등록하고, 프로젝트는 `GameManagerBase` 를 상속해 시작합니다.
- 현장 운영: 무입력 복귀, 키·마우스·조이스틱 버튼 입력 로그, 로그 파일 회전·30일 보관. Windows 빌드는 포커스를 잃은 창을 되찾고, 설정하면 창을 항상 위에 두거나(`alwaysOnTop`) 크래시·응답 없음·Alt+F4 뒤 자동으로 다시 켭니다(`autoRestart`).
- 장치·네트워크: 시리얼 아두이노(`ArduinoManager`), 랜 장치 UDP·TCP 클라이언트, 사내 로그 서버 전송(시작·종료·idle·외부 API)과 재시도, 인터넷 연결 상태 감시
- 에디터 메뉴: 스택 패키지 한 번에 업데이트, Windows 빌드 뒤 zip 보관·복사

## 기술 스택

- Unity 2022.3 이상(검증 2022.3.62f3), 플랫폼: Windows(주 대상) / Android
- 주요 라이브러리: VContainer, UniTask, MessagePipe, R3, ZLogger, ZString, DOTween, Input System, Addressables, TextMeshPro
- 디버그 도구: 앱 안 로그 뷰어(`LogViewer`, D 키), 런타임 하이어라키·인스펙터(`RuntimeInspectorPanel`, I 키). 서드파티 없이 IMGUI로 직접 만듦
- 라이선스: MIT

## 폴더 구조

```
Runtime/
├─ App/         RootLifetimeScope(DI 구성 진입점)
├─ Core/        GameManagerBase, InactivityTimer, IdleScreen, InputLogger, WindowFocusRestorer, AutoRestartWatchdog, StateMachine
├─ Data/        Settings 스키마, AppSettingsProvider
├─ Debugging/   LogViewer(로그 뷰어), RuntimeInspectorPanel(하이어라키·인스펙터), InspectorButton 속성
├─ Hardware/    ArduinoManager
├─ Input/       TemplateInputActions
├─ Network/     NetworkStatusService, ApiManagerBase, ApiRetryUtil, PacketUtility, UdpCommandClient, TcpLineClient
├─ Prefabs/     SystemCanvas(런타임 인스펙터, 옵션 패널)
├─ UI/          UIManager, SoundManager(소리 카테고리별 볼륨·출력 장치), FadeManager, OptionsPanel
├─ Utils/       JsonLoader, ConsecutiveClickCounter, SingletonGuard, LogRetentionService
├─ Video/       MediaPlayer(영상 재생기), MediaPlaylist(재생 목록·끊김 없는 반복), MediaRawImage, MediaToMaterial, MediaToRenderTexture, Unity·FFmpeg 백엔드
└─ Plugins/     HuliacVideo.dll(FFmpeg 백엔드), HuliacAudio.dll(소리 출력 장치 고르기) 네이티브 DLL, Windows x64
Native~/        HuliacVideo.dll·HuliacAudio.dll 소스와 빌드 스크립트(MSYS2), 라이선스 원문
Editor/         스택 패키지 업데이트, Windows 빌드·보관 메뉴와 설정
Tests/Runtime/  PlayMode 테스트
docs/           설치, 구조, 사용법, Settings.json 안내, 영상 재생기 설계, 에이전트 인계 기록(agents)
Third Party Notices.md  DLL에 정적 링크한 FFmpeg(LGPL)·libvpx·dav1d 고지(DLL이 모든 Windows 빌드에 들어가므로 앱을 배포할 때 함께 넣음)
```

클래스별 역할과 설계 원칙은 [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)에 있습니다.

## 사용법 및 설정

- 설치: Unity 레지스트리 밖의 의존성을 쓰므로 OpenUPM 스코프 레지스트리 등록 → UPM 의존성 → NuGet 코어 패키지(ZLogger·R3 구현 DLL 등) → DOTween → 이 패키지(Package Manager의 **Add package from git URL**) 순서로 설치합니다. 단계별 방법과 패키지를 개발할 때 쓰는 검증 프로젝트 구성은 [docs/INSTALL.md](docs/INSTALL.md)에 있습니다.
- 시작: 씬에 `Runtime/Prefabs/SystemCanvas.prefab`(런타임 인스펙터)을 둡니다. `RootLifetimeScope` 가 씬에서 찾아 등록하므로 없으면 컨테이너 빌드가 실패합니다. 프로젝트의 `GameManager` 는 `GameManagerBase` 를 상속하고, `RootLifetimeScope` 를 상속한 스코프에서 등록합니다. 씬을 바꾸는 프로젝트는 이 스코프를 `GameManager`·`SystemCanvas` 와 함께 프리팹 하나로 만들어 VContainerSettings 의 루트 스코프로 지정합니다([docs/INSTALL.md](docs/INSTALL.md#7-루트-스코프-등록-vcontainersettings)). 무입력 복귀, 효과음 미리 불러오기, 외부 API 로그, 랜 장치 연결, 자동 재시작 등 기능별 사용법은 [docs/USAGE.md](docs/USAGE.md)에 있습니다.
- 설정 파일: `Assets/StreamingAssets/Settings.json`(키 설명은 [docs/SETTINGS.md](docs/SETTINGS.md))
- 단축키(기본): `D` 로그 뷰어, `I` 런타임 인스펙터, `M` 마우스 커서 표시/숨김(누를 때마다 화면 위쪽에 `Mouse cursor SHOWN`·`HIDDEN` 을 2초 동안 표시), `F` 창 포커스 복구(와 항상 위, Alt+F4 재시작) 끄기/켜기, `O` 옵션 패널(Settings.json 값 조절 후 저장하면 앱 재시작, 프로젝트 탭은 `GameManagerBase.ConfigureOptions` 로 추가. [docs/USAGE.md](docs/USAGE.md#옵션-패널-o-키)). `F` 를 누르면 화면 위쪽에 첫 줄로 각 기능의 ON/OFF, 둘째 줄로 자동 재시작 감시 상태(`Watchdog: watching`·`starting`·`off`)를 2초 동안 보여 줍니다. 바코드·QR 스캐너를 쓰는 프로젝트는 `ConfigureInputBindings` 를 override해 Ctrl 조합으로 바꿉니다.
- 앱 끄기: 숨은 종료 버튼은 없습니다. `autoRestart` 를 켠 Windows 빌드는 Alt+F4로 꺼도 5초 뒤 다시 켜지므로, 점검할 때는 `F` 로 Alt+F4 재시작을 끈 뒤 Alt+F4를 누릅니다(크래시·응답 없음 재시작은 계속 켜져 있음). 프로젝트 코드가 일부러 끌 때는 `QuitReason.Set(사유)` 를 먼저 부릅니다.
- 서버 로그(`ApiManagerBase`): `Settings.json` 의 `apiUrl` 뒤에 상태를 붙여 보냅니다. 시작 `start`(그날 처음)·`start (user restart)`·`start (auto restart)`, 종료 `end (Alt + F4)`·`end (<QuitReason.Set 의 사유>)`, idle `move_idle`·`move_idle_timeout`, 외부 API `Call API …`·`Return OK`·`Return fail`. idle·외부 API 로그 메서드는 로그를 대기열에 넣고 바로 돌아오므로 `await` 해도 전송 완료를 뜻하지 않고 관람객 흐름을 멈추지 않습니다. 대기열은 넣은 순서대로 하나씩 보내 서버에 호출 순서대로 도착하며, 서버가 실패하는 동안에는 늦게 도착할 수 있고 기다리는 로그가 100개를 넘으면 오래된 것부터 버립니다([docs/USAGE.md](docs/USAGE.md#외부-api-호출-로깅-wavespeed-gpt-등)).
- 에디터 메뉴: `Tools > Update Stack Packages`(스택 UPM·NuGet 패키지 업데이트), `Build > Windows Build`(빌드, zip 보관, 복사 폴더에 복사. 경로는 `Edit > Preferences > HuliacDev Build`)
- 패키지 갱신: Editor를 켠 채 이 패키지를 새 커밋으로 갱신했으면 Editor를 다시 켭니다. 네이티브 DLL(`HuliacVideo.dll`)이 새 경로에서 한 번 더 올라가 FFmpeg 백엔드 영상이 열리지 않습니다(열면 `HuliacVideo.dll is loaded twice` 오류). `HuliacAudio.dll` 도 다시 켜야 새 DLL이 쓰입니다(버전이 다르면 출력 장치를 고르지 않고 기본 장치로 냄).
- 변경 기록: [CHANGELOG.md](CHANGELOG.md)
