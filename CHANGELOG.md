# Changelog
모든 주요 변경 사항을 이 파일에 기록합니다.

## [Unreleased]

## [26.12.24-2] - 2026-12-24

`HuliacVideo.dll` 이 바뀌었으므로 패키지를 올린 뒤 Editor를 다시 켜야 합니다.

### Changed

- **Breaking: UIManager 이미지 불러오기**(`Runtime/UI/UIManager.cs`): 이미지를 메인 스레드에서 풀어 큰 이미지를 처음 띄울 때 화면이 멈추던 것을, Unity의 작업 스레드에서 풀게 함(`UnityWebRequestTexture`). 7200x2160 PNG·JPG에서 가장 긴 프레임이 약 280~330ms에서 60~80ms로 줄고, 다 불러올 때까지의 시간은 약 100ms 늘어남. 결과 텍스처의 크기·형식·밉맵(없음)은 전과 같음. 네트워크 공유 경로와 `%`·`+` 가 든 경로는 전처럼 메인 스레드에서 풂(UnityWebRequest가 읽지 못함). `compress` 를 켠 이미지의 압축은 전처럼 메인 스레드에서 함. 재정의용 메서드 `ReadSpriteBytesAsync` 를 `LoadTextureAsync(path, isReadable, cancellationToken)` 로 바꿈(재정의하지 않은 프로젝트는 고칠 것 없음). 테스트 17건.
- **MediaToRenderTexture**(`Runtime/Video/Display/MediaToRenderTexture.cs`): FFmpeg 백엔드이고 `targetTexture` 를 비워 두었으면 재생기의 RenderTexture를 한 번 더 복사하지 않고 그대로 `Output` 으로 내보냄(4K에서 그래픽 메모리 약 32MB와 새 그림마다 복사 한 번이 줄어듦). 닫으면 전처럼 마지막 그림이 남지만, 영상을 열고 닫을 때 `Output` 이 다른 텍스처로 바뀌므로 그때마다 다시 읽어야 함. 컴포넌트만 꺼도 그림이 멈추지 않음. 테스트 6건.
- **FFmpeg 백엔드 디코딩**(`Native~/src/movie.cpp`): 소프트웨어 디코더가 내놓은 그림을 큐에 넣을 때 한 번 더 복사하던 것을 참조로 붙잡게 함(4K30 H.264에서 CPU 시간 약 10%, 메모리 약 48MB 감소).

### Fixed

- **FFmpeg 백엔드 앞으로 건너뛰기**(`Native~/src/movie.cpp`): 1초 안쪽으로 앞으로 탐색하거나 재생이 뒤처졌을 때, 이미 지난 그림이 큐 6장을 채워 디코딩 속도와 상관없이 화면 갱신마다 6장씩만 따라잡고 그 사이 그림이 비치던 것. 지난 그림은 큐에 쌓지 않게 함(4K 30fps에서 29장 앞으로 탐색: H.264 약 70ms → 37ms).
- **HAP 앞으로 건너뛰기**(`Native~/src/movie.cpp`): 모든 프레임을 바로 찾아갈 수 있는데도 1초 안쪽이면 사이 프레임을 모두 풀던 것. 소리가 나오는 중이 아니면 바로 그 프레임으로 감(4K에서 29장 앞으로 탐색: 약 68ms → 18ms). 위 두 항목 테스트 20건.

## [26.12.24-1] - 2026-12-24

### Added

- **IdleScreen**(`Runtime/Core/IdleScreen.cs`), **InactivityTimer.SetOnIdleScreen·IsOnIdleScreen**(`Runtime/Core/InactivityTimer.cs`): 타이틀 같은 대기화면에서도 시간이 지나면 `InactivityTimeoutEvent` 가 발행되어 `move_idle_timeout` 로그가 나가던 것을 프로젝트마다 `Pause()` 로 막아야 했고 빠뜨려도 드러나지 않았음. 대기화면 패널이나 대기화면 씬의 오브젝트에 `IdleScreen` 을 붙이면 보이는 동안 타이머가 시간을 재지 않고, 벗어난 때부터 `resetTime` 전체를 다시 잼. 오브젝트를 끄거나 같은 오브젝트의 `CanvasGroup` alpha를 0으로 하면 벗어난 것으로 보고, 다른 방법으로 숨기는 화면은 `SetOnIdleScreen(bool)` 로 알림. `Pause()`/`Resume()` 과 따로 관리되어 영상이 끝나 `Resume()` 을 불러도 풀리지 않음. 테스트 7건 추가.

### Changed

- **InactivityTimer 대기화면 미지정 경고**(`Runtime/Core/InactivityTimer.cs`): 앱을 켠 뒤 대기화면이 한 번도 보이지 않은 채 타임아웃되면 `no idle screen has been shown` 경고를 한 번 남김. 대기화면에 들어가고 벗어날 때도 로그를 남겨, `IdleScreen` 을 늘 켜져 있는 오브젝트에 붙여 타이머가 계속 멈춰 있는 경우를 알아볼 수 있음. 대기화면에서 `Pause()` 를 부르던 프로젝트는 그대로 동작하지만 경고가 남으므로, 대기화면용 `Pause()`/`Resume()` 을 지우고 `IdleScreen` 으로 바꾸기를 권함.

## [26.12.21-8] - 2026-12-21

### Fixed

- **RuntimeInspector 하이어라키 클릭**(`Runtime/Debugging/HierarchyView.cs`): 26.12.21-7에서 고친 뒤에도 캔버스 배율이 1보다 큰 Player 빌드에서 하이어라키의 오브젝트 이름을 눌러도 골라지지 않던 것. 목록에서 보이는 구간인지 보는 검사가 스크롤 뷰 밖에서 바꾼 화면 좌표와 스크롤 뷰 안에서 바꾼 화면 좌표를 비교했는데, `GUI.matrix` 배율이 걸린 Player에서는 둘이 맞지 않았음. 화면 좌표를 쓰지 않고 스크롤 뷰 안 좌표로 보이는 구간을 비교함. 검증 프로젝트에 배율 2로 고정한 시험 씬을 만들어 Player 빌드에서 이름을 눌러 골라지는 것을 확인.

## [26.12.21-7] - 2026-12-21

### Fixed

- **RuntimeInspector 하이어라키 클릭**(`Runtime/Debugging/HierarchyView.cs`, `DebugGui.cs`): 캔버스 배율이 1보다 큰 해상도(큰 화면의 Player 빌드 등)에서 하이어라키의 게임 오브젝트 이름을 눌러도 골라지지 않고 접기 화살표만 눌리던 것. 목록의 클릭 영역을 화면 좌표로 바꿀 때 시작점에만 `GUI.matrix` 배율이 적용되고 크기는 그대로여서 영역이 실제보다 작게 잡혔음. 두 모서리를 모두 바꾸는 `DebugGui.GUIToScreenRect` 를 추가해 하이어라키 목록과 로그 뷰어 검색 칸에 씀.

## [26.12.21-6] - 2026-12-21

### Fixed

- **DebugGui Player 빌드 실패**(`Runtime/Debugging/DebugGui.cs`): Editor에만 있는 `GUIStyleState.scaledBackgrounds` 를 그대로 써서 26.12.21-1 이후 버전으로 Windows Player를 빌드하면 `error CS1061` 로 컴파일이 실패하던 것. 해당 줄을 `#if UNITY_EDITOR` 로 감쌈(Player에는 이 값이 없어 지울 것도 없음). 검증 프로젝트를 Windows Player로 빌드해 확인.

### Changed

- **LogViewer 그래프 칸 폭**(`Runtime/Debugging/LogViewerGUI.cs`): 로그 한 칸의 폭을 8px에서 12px로 더 넓혀 원하는 로그를 누르기 쉽게 함. 한 화면에 보이는 로그 수는 8px 때의 3분의 2.

## [26.12.21-5] - 2026-12-21

### Changed

- **LogViewer 그래프 칸 폭**(`Runtime/Debugging/LogViewerGUI.cs`): 그래프에서 로그 한 칸의 폭을 4px에서 8px로 넓혀 원하는 로그를 누르기 쉽게 함. 한 화면에 보이는 로그 수는 절반이 되고, 나머지는 옆으로 넘겨 봄.

## [26.12.21-4] - 2026-12-21

### Added

- **LogViewer 세로 화면 대응**(`Runtime/Debugging/LogViewerGUI.cs`): 세로 모니터처럼 도구 모음 버튼이 한 줄에 다 들어가지 않으면, 옆으로 끌어 넘기던 것 대신 필요한 만큼 여러 줄로 감싸 모든 버튼이 보임(로그·경고·오류 거르기와 `Close` 는 마지막 줄 오른쪽 끝). FPS·시간·개수 글자에 따라 줄 나눔이 깜빡이지 않게 버튼 폭은 글자 크기가 같은 동안 늘기만 함(`Clear` 를 누르면 다시 잼). 화면이 세로(높이 > 폭)면 로그 한 줄을 두 줄 높이로 줄바꿈해 보여 줌(두 줄을 넘는 글은 잘리고, 고르면 아래 칸에 전체). 가로 화면은 예전과 같음.
- **LogViewer 그래프 평균**(`Runtime/Debugging/LogViewerGUI.cs`, `LogStore.cs`): 그래프 아래 줄 Min 오른쪽에 보관 중인 전체 로그의 `Avg FPS`·평균 메모리를 표시함(FPS는 잰 로그만 셈). 테스트 1건 추가(`LogStoreTests`: 전체 범위·평균과 Clear 뒤 다시 세기).

### Changed

- **LogViewer 그래프 높이**(`Runtime/Debugging/LogViewerGUI.cs`, `LogStore.cs`): 그래프 높이와 Max·Min을 보이는 구간이 아니라 보관 중인 전체 로그의 최솟값·최댓값에 맞춰, 옆으로 넘겨도 위아래 범위가 바뀌지 않음. 그래프 칸을 누르면 위 목록이 그 로그(묶어 보기면 그 묶음)로 스크롤됨.

### Fixed

- **LogViewer 그래프 FPS 저하**(`Runtime/Debugging/LogViewerGUI.cs`): 그래프가 로그마다 점·막대를 `GUI.DrawTexture` 로 따로 그려, 로그가 화면 폭(약 500개)만큼 쌓이면 그래프를 켠 동안 FPS가 크게 떨어지던 것(Editor에서 약 300 → 140). 점을 텍스처 하나에 그려 두고 로그·스크롤·고른 로그·크기가 바뀔 때만(새 로그는 0.1초에 한 번까지) 다시 그림.

## [26.12.21-3] - 2026-12-21

### Changed

- **LogViewer 배경 투명도**(`Runtime/Debugging/DebugGui.cs`): D 키 로그 뷰어의 배경과 로그 줄 알파를 예전 Reporter 이미지와 같은 0.64로 낮춰(예전 0.96·1) 뒤 화면이 비쳐 보임. 줄이 있는 자리는 배경과 겹쳐 약 0.87. 짝수·홀수 줄의 밝기 차이도 예전처럼 약 0.07로 키움(홀수 줄 0.19 → 0.22). 도구 모음·고른 줄과 I 키 인스펙터는 그대로.

## [26.12.21-2] - 2026-12-21

### Added

- **LogViewer Ctrl+C**(`Runtime/Debugging/LogViewerGUI.cs`): D 키로 연 로그 뷰어에서 로그를 하나 고른 뒤 Ctrl+C(macOS는 Cmd+C)를 누르면 `Copy` 버튼처럼 그 로그의 내용과 스택을 클립보드로 복사함. 검색 칸이나 런타임 인스펙터 입력 칸에 적는 중이거나 정보 화면에서는 동작하지 않고, 고른 로그가 없으면 클립보드를 덮어쓰지 않음.

### Fixed

- **LogViewer 그래프 Min FPS**(`Runtime/Debugging/LogViewer.cs`, `LogViewerGUI.cs`, `LogStore.cs`): 앱을 켠 직후 FPS를 처음 재기 전(약 0.25초)에 들어온 로그가 FPS 0으로 기록돼 그래프의 Min FPS가 늘 0.0이 되던 것. 그런 로그는 FPS 없음(`LogSample.NoFps`, 줄·아래 칸에 `-`)으로 두고 그래프의 최소·최대와 점에서 뺌. 테스트 1건 추가.

## [26.12.21-1] - 2026-12-21

### Added

- **LogViewer**(`Runtime/Debugging/LogViewer.cs`, `LogViewerGUI.cs`, `LogStore.cs`, `DebugGui.cs`): 서드파티 Reporter를 대신하는 앱 안 로그 뷰어(D 키)를 템플릿 코드로 직접 만듦. Reporter의 기능(지우기, 같은 로그 묶기, 장면을 바꾸면 지우기, 줄마다 시각·장면·메모리·FPS, 검색, 복사, `persistentDataPath/logs.txt` 저장, 기기 정보 화면, 로그·경고·오류 거르기와 개수, 글자 크기, 끌어서 스크롤)을 IMGUI로 다시 만들고, 원본에서 켤 방법이 없던 FPS·메모리 그래프를 도구 모음 `Graph` 로 켤 수 있게 함(FPS 초록 점, 메모리 파란 점, 위·아래 줄의 같은 색 글자가 최댓값·최솟값). 도구 모음 버튼(아이콘 위, 이름·지금 값·개수 아래)·로그 줄·정보 화면에는 직접 그린 흰색 아이콘(`Runtime/Debugging/Resources/HuliacDev/LogViewer/*.png`, `LogViewerIcons`)을 상태 색으로 칠해 붙임(같은 이름의 64px PNG로 바꿔 넣을 수 있고, 다시 그리는 스크립트는 `Runtime/Debugging/Icons~/make_icons.py`). 같은 문장·스택이라도 로그 종류가 다르면 따로 묶음. 로그는 다른 스레드에서 받아 Update에서 넣고, 기록이 20MB(`maxSizeMb`)를 넘으면 모두 지움. 화면 맨 위에 그리지 않는 Graphic(`RaycastBlocker`)을 깔아 열려 있는 동안 뒤의 uGUI가 눌리지 않음. 공개 API `Show`·`Hide`·`Toggle`·`Clear`·`SaveToFile`·`UserData`. 테스트 8건(`LogStoreTests`: 종류별 개수, 묶어 보기, 종류가 다르면 따로 묶기, 종류·검색 거르기, 메모리 상한, 다른 스레드 로그, Clear, Clear가 넣기 전 로그도 버림).
- **BuildInfoWriter**(`Editor/BuildInfoWriter.cs`): Reporter처럼 빌드할 때마다 `Assets/StreamingAssets/build_info` 에 `Build from <컴퓨터 이름> at <빌드 시각>` 을 씀(예전 Reporter는 컴파일할 때마다 썼음). 로그 뷰어 정보 화면의 `Build` 줄이 이 파일을 읽어 현장 빌드가 언제 어느 컴퓨터에서 만들어졌는지 보여 줌(Editor에서는 `Editor` 와 마지막 빌드 정보). 빌드마다 바뀌는 파일이라 소비 프로젝트 `.gitignore` 에 `/Assets/StreamingAssets/build_info` 와 그 `.meta` 를 둘 것(0_Startup 기준 `.gitignore` 에는 이미 있음).
- **RuntimeInspectorPanel**(`Runtime/Debugging/RuntimeInspectorPanel.cs`, `HierarchyView.cs`, `InspectorView.cs`, `InspectorMembers.cs`, `InspectorPopup.cs`): 서드파티 RuntimeInspector·RuntimeHierarchy를 대신하는 런타임 하이어라키·인스펙터(I 키)를 IMGUI로 직접 만듦. `SystemCanvas` 의 `Container` 자리에 위는 하이어라키(장면·DontDestroyOnLoad, 검색, Ctrl·Shift 여러 개 고르기, 길게 눌러 끌어서 참조 넣기), 아래는 인스펙터(GameObject 켜기·이름·태그·레이어, 컴포넌트 켜기·Remove·Add Component, 숫자·문자열·enum·플래그·Color(색 고르기 창)·벡터·Rect·Bounds·오브젝트 참조·배열·List·중첩 클래스 편집, `[Range]` 슬라이더, `[Tooltip]`)를 그리고 캔버스 배율을 따름. 보이는 멤버 규칙은 플러그인과 같음(public·`[SerializeField]` 필드, getter가 public인 읽고 쓰는 속성, Transform은 위치·회전·크기만, `Renderer.material` 등 사본을 만드는 속성 숨김). Unity 에디터 어두운 테마처럼 그림(Hierarchy·Inspector 탭, 테두리 있는 입력 칸, 체크박스, 접기 삼각형, 오른쪽 ▼가 있는 고르는 칸, 컴포넌트 사이 선). 왼쪽·아래 가장자리를 끌어 창 크기를, `Inspector` 탭을 끌어 나눔을, `Aa` 슬라이더로 글자·줄 크기(16~64)를 바꾸고 PlayerPrefs `HuliacDev.RuntimeInspector.*` 에 남김(두 번 누르면 처음 크기). 고르기·값 바꾸기(같은 칸을 이어 바꾸면 멈춘 뒤 한 줄)·켜고 끄기·컴포넌트 더하기/빼기·버튼 메서드를 `[RuntimeInspector]` 로그로 남김. 테스트 12건(`InspectorMembersTests`: 노출 규칙, 숨은 필드, 속성이 안 보이면 같은 이름 필드를 보임, Transform, Renderer, 버튼 메서드, 기반 클래스의 private 버튼, 값 읽고 쓰기, 이름 띄어 쓰기 4건).
- **InspectorButtonAttribute**(`Runtime/Debugging/InspectorButtonAttribute.cs`): 매개변수 없는 메서드에 `[InspectorButton("라벨")]` 을 붙이면 런타임 인스펙터의 그 컴포넌트 아래에 버튼이 생김.

### Changed
- **템플릿 매니저·서비스 19개**(`GameManagerBase`, `InactivityTimer`, `InputLogger`, `AutoRestartWatchdog`, `WindowFocusRestorer`, `UIManager`, `SoundManager`, `FadeManager`, `OptionsPanel`(SystemCanvas가 직접 만들어 아직 바꿔 끼울 수 없음), `ArduinoManager`, `ApiManagerBase`, `NetworkStatusService`, `TcpLineClient`, `UdpCommandClient`, `MediaPlayer`, `MediaPlaylist`, `SystemCanvas`, `LogRetentionService`, `AppSettingsProvider`): 프로젝트에서 동작을 바꿀 수 있게 `sealed` 를 풀고 인스턴스 메서드를 모두 `virtual` 로 바꿈(public은 `public virtual`, private 단계와 Unity 메시지는 `protected virtual`). `WindowFocusRestorer`·`LogRetentionService`·`AutoRestartWatchdog` 의 인터페이스 명시 구현(`IStartable.Start`·`ITickable.Tick`·`IDisposable.Dispose`)도 `public virtual` 로 바꿈. private 중첩 형식·내부 백엔드를 주고받는 메서드 21개만 private으로 남김. 파생 클래스에 같은 이름의 private Unity 메시지(`Awake` 등)가 있으면 경고 CS0114가 나며 동작은 예전과 같음(`protected override` 로 바꾸고 `base` 를 부를 것). docs/USAGE.md에 "템플릿 매니저·서비스 확장" 절을 더함.
- **InputLogger**(`Runtime/Core/InputLogger.cs`): 누른 버튼에 묶인 켜진 입력 액션(`(action: 맵/액션)`)과 마우스로 누른 자리의 맨 위 uGUI 오브젝트(`(UI: 장면/경로)`)를 `Pressed` 줄 끝에 붙여, 키·클릭이 무엇을 하려던 것인지 로그만 보고 알 수 있게 함. 해당하는 것이 없으면 예전과 같은 줄. `GameManagerBase` 는 D·I 키로 로그 뷰어·인스펙터를 열고 닫을 때 그 결과를 남김. 테스트 1건(`InputLoggerTests`: 켜진 액션만 붙임).

- **D 키**(`Runtime/Core/GameManagerBase.cs`): **동작 변경:** 예전에는 Reporter의 작은 조작 막대를 켜고 끄던 것을, 이제 로그 뷰어 화면 전체를 바로 열고 닫음.
- **GameManagerBase.reporter**(`Runtime/Core/GameManagerBase.cs`): Inspector 필드가 `LogViewer logViewer` 로 바뀜. `[FormerlySerializedAs("reporter")]` 이고 Reporter 스크립트 GUID를 `LogViewer` 가 이어받아 기존 씬·프리팹의 연결은 그대로 유지됨(private 필드라 코드 수정은 필요 없음).
- **TextInputFocus.IsTyping**(`Runtime/UI/TextInputFocus.cs`): 로그 뷰어 검색 칸이나 인스펙터 입력 칸에 적는 동안에도 참을 돌려줘 D·I 같은 한 글자 단축키가 동작하지 않음.

### Removed

- **Runtime/ThirdParty**: **Breaking:** 서드파티 Reporter(LogViewer)와 RuntimeInspector·RuntimeHierarchy를 패키지에서 뺌. `SystemCanvas.prefab` 의 `Container` 아래 RuntimeHierarchy·RuntimeInspector 프리팹 대신 `RuntimeInspectorPanel` 이 붙음. Reporter·ReporterMessageReceiver 스크립트의 GUID를 `LogViewer`·`LogViewerGUI` 가 이어받아 기존 씬·프리팹의 Reporter 오브젝트는 그대로 새 로그 뷰어가 됨. 소비 프로젝트 코드에서 `Reporter`·`RuntimeInspectorNamespace`(`RuntimeInspectorButton` 등)를 쓰면 `HuliacDev.Debugging` 의 `LogViewer`·`InspectorButton` 으로 바꿀 것. 로그 뷰어 보기 설정은 PlayerPrefs 키가 `HuliacDev.LogViewer.*` 로 바뀌어 한 번 기본값으로 돌아가고, 열림 상태는 저장하지 않아 앱을 켜면 늘 닫혀 있음.

## [26.12.18-1] - 2026-12-18

### Added

- **InputLogger**(`Runtime/Core/InputLogger.cs`, `Runtime/App/RootLifetimeScope.cs`): 현장에서 버튼이 안 먹거나 무입력 복귀가 이상할 때 입력이 앱에 들어왔는지 알 수 없던 것을 고침. 키보드 키·마우스 버튼·조이스틱(게임패드 포함) 버튼을 누를 때마다 `[InputLogger] Pressed <컨트롤 경로>` 한 줄을 Information으로 남김(경로 앞부분이 장치 이름이라 조이스틱이 여러 대여도 구분됨). 뗄 때, 누르고 있는 동안 다시 오는 같은 상태 보고, 마우스 이동·스틱·축, 터치스크린·펜은 남기지 않음(게임패드 트리거는 눌림 기준을 넘으면 버튼으로 남김). 새 `RootLifetimeScope.ConfigureInputLog` 가 엔트리포인트로 등록해 모든 프로젝트에서 항상 켜지며, 끄려면 이 메서드를 빈 본문으로 override함. 테스트 5건(`InputLoggerTests`: 네 장치의 버튼마다 한 줄, 누르고 있는 동안의 보고와 뗄 때는 남기지 않음, 아날로그 트리거는 눌림 기준을 넘을 때만, 전체 상태 이벤트에서 새로 눌린 키만, 마우스 이동·스틱·터치는 남기지 않음).

### Fixed

- **InactivityTimer 조이스틱 상태 보고**(`Runtime/Core/InactivityTimer.cs`): 손대지 않아도 상태를 주기적으로 보내는 조이스틱을 꽂아 두면 보고마다 타이머가 초기화되어 무입력 복귀가 일어나지 않던 것을 고침. Input System은 값이 바뀌었는지 보지 않고 장치 보고마다 `InputSystem.onEvent` 를 부르는데, 타이머가 모든 이벤트에서 초기화했기 때문. **동작 변경:** 이제 마우스·펜·터치(Pointer)를 뺀 장치(키보드·조이스틱·게임패드 등)는 상태 이벤트 가운데 지금 상태와 달라진 컨트롤(Input System이 잡음으로 표시한 컨트롤 제외)이 있을 때만 활동으로 보고, 축(스틱·트리거·키를 포함한 버튼 값)은 마지막으로 활동으로 본 값에서 0.1 이상 움직였을 때만 활동으로 봄. 축마다 기준값을 두어 보고 하나하나는 작게 움직이는 느린 조작도 누적해 잡음(장치를 뽑거나 포커스를 잃어 리셋되면 기준값을 비움). 마우스·펜·터치스크린은 손대지 않으면 보고를 보내지 않으므로 예전처럼 들어온 상태 이벤트를 모두 활동으로 봄(터치는 형식이 달라 바뀐 컨트롤을 셀 수 없고, 마우스 휠은 이벤트 없이 0으로 돌아가 기준값 비교로는 같은 방향으로 계속 굴리는 것을 놓침). 값이 그대로인 채 누르고 있는 키·끝까지 밀어 둔 스틱은 누른 순간 한 번만 활동으로 봄. 장치 연결·해제·글자 입력(Text) 같은 상태 이벤트가 아닌 이벤트는 더 이상 타이머를 초기화하지 않음(글자를 칠 때 함께 오는 키 상태 이벤트로 초기화됨). 테스트 8건(`InactivityTimerTests`: 조이스틱·DualShock4의 같은 상태 보고(전체 상태 이벤트)만 오면 발동, 문턱보다 작은 축 흔들림이면 발동, 천천히 움직인 축·조이스틱 버튼·터치와 마우스 이동·같은 방향으로 계속 굴리는 휠·장치 리셋 뒤 다시 누른 키는 발동을 늦춤). 조이스틱 같은 상태 보고와 축 흔들림은 고치기 전 코드에서, DualShock4 같은 상태 보고는 모든 상태 콜백 장치를 활동으로 보던 중간 구현에서 실패하는 것을 확인함.

## [26.12.17-3] - 2026-12-17

### Added

- **OptionsPanel.AddFooterButton**(`Runtime/UI/Options/OptionsPanel.cs`): 프로젝트 탭의 저장 버튼을 탭 맨 위 항목으로만 둘 수 있어 Settings 탭의 **Save and restart**(닫기 버튼 옆)와 자리가 달랐던 것을 고침. `AddTab` 으로 만든 탭에 아래 줄 버튼을 하나 더하고 `Button` 을 돌려주며, 그 탭을 골랐을 때만 닫기 버튼 바로 왼쪽에 보임. `SettingsTab`·서브 탭이면 `ArgumentException`, 한 탭에 두 번이면 `InvalidOperationException`. 테스트 2건(`OptionsPanelTests`: 그 탭에서만 닫기 버튼 왼쪽에 보이고 누르면 불림, 쓸 수 없는 탭·중복·빈 값 예외).

## [26.12.17-2] - 2026-12-17

### Added

- **MediaPlayer·MediaPlaylist 소리 카테고리**(`Runtime/Video/MediaPlayer.cs`, `Runtime/Video/MediaPlaylist.cs`, `Runtime/Video/Backends/`): 영상 소리가 SoundManager 카테고리 밖이라 전체 볼륨으로 함께 줄이거나 다른 스피커로 낼 수 없던 것을 고침. 씬에 `SoundManager` 가 있으면 `SoundCategory`(Inspector **Sound Category**, 기본 `Video`) 카테고리의 볼륨(카테고리 `volume` × `masterVolume` × `SetMasterVolume`, 음소거면 0)을 `Volume` 에 곱하고 고른 출력 장치로 보냄. FFmpeg 백엔드는 소리를 채우는 필터 뒤에 `AudioOutputRouter` 를 붙이고(닫으면 뗌), Unity `VideoPlayer` 백엔드는 카테고리를 따를 때 직접 출력(Direct) 대신 재생기 아래 VideoPlayer 자식 오브젝트에 만든 AudioSource로 소리를 냄. `SoundManager` 가 설정을 읽기 전에 연 영상도 읽은 뒤 바로 그 볼륨·장치로 바뀜. 주입 없이 만든 재생기용 `MediaPlayer.Construct(logger, soundManager)`, 재생 목록용 `MediaPlaylist.Construct(logger, playerLogger, soundManager)` 를 더함(`UIManager.SetVideo` 가 만드는 재생기에도 넘김, `Runtime/UI/UIManager.cs`). 테스트 4건(`MediaPlayerSoundCategoryTests`, 두 백엔드와 켜진 적 없이 파괴된 재생기의 구독 풀기).
- **SoundManager.GetCategoryOutput·OutputChanged**(`Runtime/UI/SoundManager.cs`): SoundManager 밖에서 소리를 내는 재생기가 카테고리 볼륨·출력 장치를 받고(없는 카테고리는 경고 후 Video), 카테고리 설정 적용·`SetMasterVolume`·`SetMute` 때 알림받는 공개 API. 테스트 1건(`MediaPlayerSoundCategoryTests`).

### Changed

- **영상 소리가 SoundManager 볼륨·음소거를 따름**(`Runtime/Video/MediaPlayer.cs`): **동작 변경:** 이 버전으로 올리면 씬에 `SoundManager` 가 있는 프로젝트의 영상 소리에 `Settings.json` 의 `masterVolume` 과 `SoundManager.SetMasterVolume`·`SetMute` 가 적용됨. 영상을 틀 때 BGM을 줄이려고 `SetMute`·`SetMasterVolume` 을 쓰던 프로젝트는 영상 소리도 함께 줄어드므로 `StopBGM`·`SetBGMVolume` 으로 바꾸거나 재생기의 `SoundCategory` 를 비울 것. Unity `VideoPlayer` 백엔드로 여는 영상은 AudioSource로 소리를 내므로 AudioListener가 있어야 들림(없는 씬이면 `SoundCategory` 를 비울 것).
- **기본 Video 카테고리**(`Runtime/Data/TemplateData.cs`): BGM·SFX처럼 `Video` 카테고리가 늘 있어(빠졌으면 SFX 바로 뒤에 더함) 옵션 패널 Sound 서브 탭에 보이고, 옵션 패널로 저장하면 `soundCategories` 에 적힘. 볼륨 1·기본 장치라 그 자체로는 동작이 같음. 기존 테스트 2건(`SoundManagerCategoryTests`, `OptionsPanelTests`)을 세 카테고리에 맞춤.
- **MediaPlayer·MediaPlaylist 주입 메서드**(`Runtime/Video/MediaPlayer.cs`, `Runtime/Video/MediaPlaylist.cs`): `[Inject]` 메서드가 `IObjectResolver` 를 더 받아 씬에 있으면 `SoundManager` 를 찾음. 직접 부르던 `Construct(logger)`·`Construct(logger, playerLogger)` 는 기본 인수로 그대로 컴파일됨(카테고리는 따르지 않음).

## [26.12.17-1] - 2026-12-17

### Added

- **SoundManager 소리 카테고리와 출력 장치**(`Runtime/UI/SoundManager.cs`, `Runtime/Data/TemplateData.cs`, `Runtime/UI/Sound/`): 소리가 많아지면 볼륨을 하나씩 맞춰야 하고, BGM과 효과음을 다른 스피커(USB 사운드 카드 등)로 낼 수 없던 것을 고침. `Settings.json` 에 전체 볼륨 `masterVolume` 과 `soundCategories`(카테고리 `name`·`volume`·`deviceId`·`deviceName`)를 더하고, `sounds[].category` 로 효과음의 카테고리를 정함. `BGM`·`SFX` 카테고리는 늘 있고(`SoundCategorySetting.WithBuiltIns`), `PlayBGM` 은 BGM, `PlaySFX` 는 소리의 카테고리(비우면 SFX, 없는 이름이면 이름마다 한 번 경고 후 SFX)로 틂. 최종 볼륨은 `sounds[].volume` × 카테고리 볼륨 × `masterVolume` × 기존 `SetBGMVolume`/`SetSFXVolume` × `SetMasterVolume`. 장치를 고른 카테고리는 그 AudioSource의 소리를 필터(`AudioOutputRouter`)가 받아 새 네이티브 DLL `Runtime/Plugins/Windows/x86_64/HuliacAudio.dll`(`Native~/src/audio/`, WASAPI 공유 모드)로 그 장치에 보내고 Unity 기본 출력에서는 지움. 장치 시계 차이는 한 프레임씩 버리거나 되풀이해 맞추고, 장치가 Unity 형식을 거절하면 장치 믹스 형식에 표본율만 바꿔 다시 열며, 장치가 사라지면 1초마다 다시 열어 다시 꽂으면 이어서 냄. 시작할 때 `deviceId` → 같은 `deviceName` 순으로 찾고, 둘 다 없으면 경고를 남기고 그 장치가 연결될 때까지 소리를 내지 않음(`deviceName` 만 적었으면 기본 장치). 연결된 장치 목록은 공개 `AudioOutputDevices.GetDevices()`(`AudioOutputDevice`: `Id`·`Name`·`IsDefault`). 패키지를 갱신한 뒤에는 Editor를 다시 켜야 새 DLL이 올라감. Windows(스탠드얼론·Editor) 전용이며 다른 플랫폼과 DLL 버전이 맞지 않을 때는 경고 후 모두 기본 장치로 냄. 기본 장치가 아닌 장치로 내는 소리는 수십 ms 늦게 들림. 테스트 8건(`SoundManagerCategoryTests` 6건, `AudioOutputRouterTests` 2건: 없는 장치로 보내면 Unity 출력이 무음, 연결된 장치로 보낸 소리가 쌓이지 않고 빠져나감).
- **OptionsPanel Sound 서브 탭과 OptionsTab.AddChoice**(`Runtime/UI/Options/OptionsPanel.cs`, `Runtime/UI/Options/OptionsTab.cs`): Settings 탭 Sound 서브 탭에 `masterVolume`, 카테고리마다 볼륨·출력 장치·**Test <카테고리> output** 시험음 버튼(저장하지 않은 지금 고른 장치로 짧은 소리를 내 어느 스피커인지 확인), 소리마다 볼륨을 둠. 장치는 새 공개 `AddChoice(label, options, getter, setter)`(목록에서 `<` `>` 로 고르고 끝에서 돌아감, 범위 밖이면 `(none)`)로 고르며, 저장한 장치가 없으면 `(not connected)` 로 보임. 테스트 2건(Sound 서브 탭 항목과 저장, AddChoice 넘기기).

### Changed

- **OptionsPanel Settings 탭 서브 탭**(`Runtime/UI/Options/OptionsPanel.cs`): 항목이 많아 한 화면에 길게 늘어서던 Settings 탭을 역할별 서브 탭 General·Window·Auto restart·Sound·Server·Fonts·Project로 나눔. **동작 변경:** 프로젝트가 `SettingsTab` 에 더한 항목은 Settings.json 항목 아래가 아니라 Project 서브 탭에 보이며, 그 버튼은 항목이 있을 때만 보임. `SettingsTab` 은 여전히 `AddSubTab` 을 부를 수 없음. 테스트 1건(서브 탭 구성)과 기존 테스트 3건을 서브 탭 구조에 맞춤.
- **SoundManager AudioSource 위치**(`Runtime/UI/SoundManager.cs`): **Breaking:** BGM·효과음 AudioSource를 `SoundManager` 오브젝트가 아니라 자식 오브젝트(`BGM Loop`, `BGM`, `SFX`, 카테고리 이름)에 만듦. 카테고리마다 따로 출력 장치로 보내고, 같은 오브젝트의 AudioListener 필터와 섞이지 않게 하기 위함. 소비 프로젝트에서 `GetComponent<AudioSource>()` 로 SoundManager의 소스를 찾던 코드는 `GetComponentsInChildren<AudioSource>()` 로 바꿀 것.
- **Settings.json 저장 키**(`Runtime/Data/TemplateData.cs`): 옵션 패널로 저장하면 `masterVolume`·`soundCategories`(생략했으면 BGM·SFX 기본값)·`sounds[].category` 가 새로 적힘. 값은 기본값이라 동작은 같음.

## [26.12.14-1] - 2026-12-14

### Changed

- **OptionsTab 숫자 항목 반올림**(`Runtime/UI/Options/OptionsTab.cs`): 옵션 패널의 증감 항목(`AddStepper`)과 슬라이더(`AddSlider`)가 화면에 보이는 자릿수보다 긴 소수를 setter에 넘겨 저장하던 것을 고침. 예전에는 간격 0.05인 증감 칸에 `1.357` 을 적으면 `1.36` 이 보이는데 setter는 `1.357` 을 받았고, 슬라이더는 `0.73` 이 보이는데 끌던 값(`0.734561` 등)을 그대로 넘겼음. Settings 탭 기본 항목(`Settings.json`)도 같은 경로라 저장 파일에 긴 소수가 남았음. **동작 변경:** 이제 보이는 만큼만 넘김. 증감 항목은 입력 칸에 적은 값을 전처럼 `step` 의 배수로 맞추지 않되 보이는 자릿수(간격이 1 이상 정수면 정수, 아니면 소수 둘째 자리)로 반올림한 뒤 `min`~`max` 로 자르고, 버튼으로 바꾼 값도 `step` 배수로 맞춘 뒤 같은 자릿수로 반올림함(0.1씩 더해 생기던 오차도 남지 않음). 슬라이더는 소수 둘째 자리로 반올림한 뒤 범위로 잘라 넘김. 반올림은 .5를 0에서 먼 쪽으로 보내므로, 정수 항목에 `8.5` 를 적으면 예전(`Mathf.Round`, 짝수 쪽 `8`)과 달리 `9` 가 됨. 표시 형식과 반올림 자릿수는 상수 하나(`ShownDecimals`)로 함께 정함. **Breaking:** 그래서 `step` 을 0.01보다 작게 잡으면 버튼으로 더한 값이 반올림돼 바뀌지 않거나 고르지 않게 바뀌므로, 그런 항목이 있는 프로젝트는 `step` 을 0.01 이상으로 바꿀 것. 또 반올림한 뒤 범위로 자르므로 `min`·`max` 도 보이는 자릿수로 잡을 것(더 길면 끝값에서 긴 소수가 넘어감). 공개 API 시그니처는 그대로임. `docs/USAGE.md` 도 고침. `OptionsPanelTests` 에 2건

## [26.12.13-2] - 2026-12-13

### Added

- **BuildMenuPreferences 임시 빌드 폴더**(`Editor/BuildMenuPreferences.cs`, `Editor/BuildMenu.cs`): 26.12.13-1에서 보관·복사할 빌드를 늘 `%TEMP%/HuliacDevBuild` 에 만들어, 보관·복사가 실패하거나 빌드가 실패해 남은 빌드가 보이지 않는 C: 드라이브에 쌓이던 것을 고를 수 있게 함. Edit > Preferences > HuliacDev Build에 **임시 빌드 폴더** 칸을 더해 그 아래 `HuliacDevBuild/<프로젝트 폴더 이름>/` 에 빌드함. 비우거나 새 **기본값** 버튼을 누르면 `%TEMP%` 로 돌아가 전과 같은 `%TEMP%/HuliacDevBuild/<프로젝트 폴더 이름>/` 을 씀. 빌드할 때마다 그 폴더를 통째로 비우므로 정한 폴더 바로 아래가 아니라 `HuliacDevBuild` 아래에 두어 같은 이름의 다른 폴더를 지우지 않게 했고, 직접 정한 폴더가 없거나(드라이브 분리), 경로가 잘못됐거나, 프로젝트 폴더 이름이 비었거나(드라이브 루트에서 연 프로젝트), 프로젝트·보관·복사 폴더와 겹치면 빌드하지 않고 창으로 알림. 다른 설정처럼 EditorPrefs에 PC별로 저장되며 그 PC의 모든 프로젝트가 같은 값을 씀. `docs/USAGE.md` 도 고침. 에디터 메뉴라 테스트는 추가하지 않음

## [26.12.13-1] - 2026-12-13

### Changed

- **BuildMenu 빌드 위치**(`Editor/BuildMenu.cs`): `Build > Windows Build` 가 프로젝트 루트의 `Build/` 폴더에 빌드해, 보관·복사가 끝난 뒤에도 빌드 크기만 한 폴더가 프로젝트에 남던 것을 바꿈. 이제 보관 폴더나 복사 폴더가 있으면 `%TEMP%/HuliacDevBuild/<프로젝트 폴더 이름>/` 에 빌드하고, 보관이나 복사가 됐고 실패한 단계가 없으면 지움. 보관·복사가 실패했거나 아무 데도 옮기지 않았으면(복사를 건너뜀) 빌드를 남기고 위치를 콘솔 경고로 알리며(복사 실패 창에도 적음), 다음에 임시 폴더로 빌드할 때 비움. 보관 폴더도 복사 폴더도 쓸 수 없으면(보관 없이 빌드를 고르고 복사가 꺼져 있거나 복사 폴더가 없음) 빌드가 남을 곳이 없으므로 전처럼 프로젝트의 `Build/` 에 만들고 둠. 임시 폴더가 있는 드라이브(보통 C:)에 빌드와 보관 zip 크기만큼 여유 공간이 필요함. **동작 변경:** 보관·복사할 곳이 있으면 빌드 뒤 프로젝트의 `Build/` 에서 exe를 실행하거나 그 폴더를 가져가던 방식은 이제 쓸 수 없으므로 복사 폴더나 보관 zip을 쓸 것(Burst·IL2CPP의 배포하지 않는 폴더도 빌드와 함께 지워짐). 예전 버전이 만든 프로젝트의 `Build/` 폴더는 지우지 않으므로 필요 없으면 손으로 지울 것. `docs/USAGE.md` 도 고침. 에디터 메뉴라 테스트는 추가하지 않음

## [26.12.12-7] - 2026-12-12

### Changed

- **ApiManagerBase 단발성 로그 대기열**(`Runtime/Network/ApiManagerBase.cs`): 사내 로그 서버(`apiUrl`)가 503을 돌려주거나 응답하지 않으면, `SendMoveIdleLogAsync`·`SendMoveIdleTimeoutLogAsync`·`SendExternalApiCallLogAsync`·`SendExternalApiReturnLogAsync`(`Success`·`Fail` 포함)를 await 한 코드가 재시도(처음을 포함해 기본 10번, 3초 간격. 연결만 받고 응답하지 않는 서버에서는 시도마다 시간 제한이 없어 더 오래) 동안 멈추던 것을 고침. 외부 AI API 호출 직전에 Call 로그를 await 하면 관람객 흐름 전체가 그만큼 멈췄음. **동작 변경:** 이 메서드들은 로그를 인스턴스마다 하나인 대기열에 넣고 바로 돌아오므로, await 해도 전송이 끝났다는 뜻이 아님. 시그니처는 그대로라 소비 프로젝트가 고칠 것은 없음(아래 종료를 취소하는 `wantsToQuit` 처리기의 등록 순서만 예외). 다만 로그를 await 한 직후 앱을 끄거나 `ApiManagerBase` 를 파괴하면 그 로그가 버려지거나 취소될 수 있음(종료 로그만 마지막 전송을 보장함). 전송 루프 하나가 넣은 순서대로 하나씩 보내 서버에 도착하는 순서가 호출 순서와 같음(전에는 `ExecuteWithExternalApiLoggingAsync` 의 Call → Return 만 지켰음). 하나씩 보내므로 서버가 실패하는 동안에는 앞 로그의 시도가 모두 끝나야 다음 로그를 보내고 그만큼 늦게 도착하며(서버가 받은 시각이 실제보다 늦어짐), 기다리는 로그가 새 `MaxPendingLogCount`(기본 100, override 가능)를 넘으면 가장 오래된 것부터 버리고 경고를 남김. 연결만 받고 응답하지 않는 서버에 한 로그가 묶여 뒤 로그가 모두 막히지 않게, 단발성 로그는 시도마다 10초 제한을 둠(서버가 10초 넘게 늦게 응답하면 같은 로그가 두 번 기록될 수 있음). 넘긴 토큰은 보내기 전에 취소되면 그 로그를 건너뛰는 데 씀(보내기 시작한 로그는 토큰이 취소돼도 끝까지 보냄. 전에는 보내는 중에도 재시도를 멈췄음). 그래서 `ExecuteWithExternalApiLoggingAsync` 에 넘긴 토큰이 Call 로그를 보내기 전에 취소되면 Return 로그만 남을 수 있음. 종료 로그를 보내기 시작하거나 파괴되면 기다리던 로그는 버리고 보내는 중인 로그도 취소하며, 그 뒤에 부른 로그 메서드는 경고만 남기고 보내지 않음. 종료할 때 종료 로그가 마지막에 도착하고 시간 상한(`ExitLogTimeoutSeconds`, 기본 5초)을 온전히 쓰게 하기 위함임. 그래서 `Application.wantsToQuit` 에서 종료를 취소하는 처리기(확인 창 등)를 `ApiManagerBase` 보다 늦게 등록한 프로젝트는 `RuntimeInitializeOnLoadMethod(AfterAssembliesLoaded)` 에서 먼저 등록하도록 바꿀 것. 늦으면 종료 로그를 보낸 뒤에야 그 처리기가 불려 종료 로그가 이미 나가고 다음 종료 때 다시 보내지 않던 것(전부터 있던 동작)에 더해, 이제는 대기열이 닫혀 idle·외부 API 로그도 끊김(`QuitReason` 주석에도 적음). 다른 스레드에서 불러도 됨. `ExecuteWithExternalApiLoggingAsync` 는 대기열에 넣기만 하도록 단순해졌고, 실패 사유의 쿼리 스트링 제거와 Return 로그가 호출자 토큰 취소로 빠지지 않는 동작은 그대로임. README·`docs/USAGE.md` 의 로깅 설명도 고침. 새 `ApiManagerBaseLogQueueTests` 에 7건

## [26.12.12-6] - 2026-12-12

### Fixed

- **UnityVideoBackend 다시 켜기**(`Runtime/Video/Backends/UnityVideoBackend.cs`, 새 `Runtime/Video/Backends/UnityVideoHost.cs`, `Runtime/Video/MediaPlayer.cs` 의 `OnEnable` 삭제): `MediaPlayer` 컴포넌트가 꺼진 채 오브젝트를 껐다 켜면, 풀린 `VideoPlayer` 준비를 컴포넌트가 켜질 때까지 다시 시작하지 않던 것을 고침(26.12.12-5의 알려진 제한). 그래서 이 상태로 여는 중이면 열기 시간 제한이 흘러 시간 초과로 끝났음. 이제 `VideoPlayer` 와 같은 자식 오브젝트에 붙은 내부 컴포넌트가 다시 켜짐을 알려, 재생기 컴포넌트와 상관없이 다시 준비함. 이미 열린 영상도 컴포넌트가 꺼진 채 오브젝트를 껐다 켜면 그 자리에서 보던 프레임으로 돌아가고 재생 중이었으면 이어 재생함(전에는 컴포넌트를 켤 때까지 멈춤). 다만 목표 프레임 알림이 오지 않는 드문 경우는 대신 끝내 주는 시간 처리가 컴포넌트의 `Update` 에서 돌므로, 컴포넌트를 켤 때까지 마무리가 미뤄짐. 다시 켜진 프레임에는 `MediaPlayer.Update` 와의 순서에 상관없이 다시 준비를 먼저 함. 테스트 1건(Unity 백엔드)
- **MediaPlayer·MediaPlaylist 켜진 적 없이 파괴**(`Runtime/Video/MediaPlayer.cs`, `Runtime/Video/MediaPlaylist.cs`): 한 번도 켜진 적 없이 여는 중에 파괴되면 상태가 `Opening` 으로 남고 `State`·`Events`(재생 목록은 `ItemStarted`·`Finished`) 스트림이 끝나지 않던 것을 고침(켜진 적 없는 오브젝트는 `OnDestroy` 가 불리지 않음). 이제 파괴될 때와 같이 `Closed` 로 바꾸고 스트림을 끝냄(넘긴 토큰이 파괴와 같은 프레임에 취소돼도 같음). 테스트 2건 보강(`MediaPlayerTests` 두 백엔드, `MediaPlaylistTests`)

## [26.12.12-5] - 2026-12-12

### Fixed

- **MediaPlayer 열기 시간 제한**(`Runtime/Video/MediaPlayer.cs`): 26.12.12-4에서 재생기가 꺼져 있는 동안 시간 제한을 세지 않게 하면서, 컴포넌트만 꺼진(`enabled = false`, 오브젝트는 켜짐) Unity 백엔드도 세지 않게 된 것을 고침. Unity 백엔드는 자식 `VideoPlayer` 가 스스로 준비하므로 오브젝트가 켜져 있으면 시간을 셈. FFmpeg 백엔드는 이 컴포넌트의 `Update` 에서 준비하므로 전처럼 컴포넌트가 꺼지면 세지 않음. 알려진 제한: Unity 백엔드로 여는 중에 컴포넌트가 꺼진 채 오브젝트를 껐다 켜면, 풀린 준비를 컴포넌트가 켜질 때까지 다시 시작하지 않아 시간 초과로 끝날 수 있음(26.12.12-4 이전과 같은 결과). 테스트 1건(두 백엔드)
- **MediaPlayer·MediaPlaylist 켜진 적 없는 오브젝트 파괴**(`Runtime/Video/MediaPlayer.cs`, `Runtime/Video/MediaPlaylist.cs`): 한 번도 켜진 적 없는 `MediaPlaylist` 가 첫 영상을 여는 중에 파괴되면, 다음 항목을 이미 파괴된 재생기로 열려다 `MissingReferenceException` 이 나던 것을 고침(켜진 적 없는 오브젝트는 `OnDestroy` 가 불리지 않음). 이제 파괴된 재생기의 `OpenAsync` 는 바로 `false` 를 돌려주고, 재생 목록은 경고 없이 `false` 로 끝남. 테스트 1건(`MediaPlaylistTests`)

## [26.12.12-4] - 2026-12-12

### Fixed

- **MediaPlayer 열기 시간 제한**(`Runtime/Video/MediaPlayer.cs`): 꺼진 오브젝트에서 연 영상이나, 여는 중에 꺼진 영상은 꺼져 있는 동안 준비가 진행되지 않는데도 `OpenTimeoutSeconds`(기본 30초)가 흘러 `Open timed out` 오류가 나던 것을 고침. 이제 꺼져 있는 동안에는 시간 제한을 세지 않고, 켜면 이어서 열림. 그래서 `MediaPlaylist` 를 시작 직후나 영상이 넘어간 직후(다음 영상을 여는 중)에 끄고 오래 두어도, 켜면 다음 영상으로 넘어감(전에는 그 항목을 건너뛰거나 목록이 멈춤). 꺼진 채로 둔 열기를 그만두려면 `OpenAsync` 에 넘긴 토큰을 취소할 것. 여는 중에 재생기가 파괴되면(켜진 적 없이 파괴돼 `OnDestroy` 가 불리지 않은 경우 포함) 백엔드를 놓고 `false` 를 돌려줌. `MediaOpenOptions.OpenTimeoutSeconds` 요약 주석과 `docs/USAGE.md` 에도 적음. 테스트 3건(`MediaPlayerTests` 2건은 두 백엔드, `MediaPlaylistTests` 1건)

## [26.12.12-3] - 2026-12-12

### Fixed

- **MediaPlayer 껐다 켜기(Unity VideoPlayer 백엔드)**(`Runtime/Video/Backends/UnityVideoBackend.cs`, `Runtime/Video/MediaPlayer.cs`): 열려 있는 `MediaPlayer` 의 GameObject(부모 포함)를 껐다 켜면 그림이 사라지고, 재생 중이던 영상은 상태만 `Playing` 인 채 멈추던 것을 고침. 켠 뒤 `Play` 를 불러도 준비 알림(`MetaDataReady`·`ReadyToPlay`)이 다시 나가며 첫 프레임에서 멈췄음. 이제 FFmpeg 백엔드처럼 켜기만 하면 보던 프레임으로 돌아가, 재생 중이던 영상은 이어 재생하고 멈춘 영상·끝난 영상은 그 그림과 상태를 유지하며 준비 알림을 다시 보내지 않음. Unity `VideoPlayer` 는 꺼지면 준비가 풀려 다시 열어야 하므로 그림이 돌아올 때까지 시간이 걸리고(개발 PC에서 1080p30 H.264 0.1~0.4초, 4K60 H.264 0.1~2.3초, 프레임 위치에 따라 다름), 그동안 `Texture` 는 null, `CurrentFrame` 은 -1, `CurrentTime` 은 0임. 그림이 돌아와도 `FirstFrameReady` 는 다시 보내지 않으므로, `Texture` 를 직접 쓰는 코드는 매 프레임 다시 읽을 것(출력 컴포넌트는 알아서 다시 넣음). 켠 뒤 `Play` 나 탐색을 직접 부르던 코드는 그대로 둬도 되지만, 다시 오는 `ReadyToPlay` 를 기다리던 코드는 기다림을 뺄 것. 꺼져 있는 동안 요청한 탐색은 켠 뒤 그 프레임으로 감(시간이 초과돼 `SeekToFrameAsync` 가 false를 돌려줬어도). 꺼져 있는 동안 파일이 없어졌으면 켤 때 `Error` 가 됨(`OpenAsync` 로 다시 열 것). 알려진 문제: 4K60 H.264에서 드물게(약 190번 중 2~3번) `VideoPlayer` 가 끝에 닿았다고 잘못 알려 반복 영상이 처음부터 재생되므로, 자주 껐다 켜는 화면은 FFmpeg 백엔드(기본)를 쓸 것. FFmpeg 백엔드의 동작은 바뀌지 않음. 테스트 7건(`MediaPlayerTests`, 6건은 두 백엔드에서 실행)
- **FfmpegBackend Editor 비정상 종료**(`Runtime/Video/Backends/FfmpegBackend.cs`): Unity 백엔드로 튼 영상을 닫은 직후(약 0.1초 안) FFmpeg 백엔드로 처음 영상을 열면 Editor가 로그 없이 꺼지던 것(힙 손상 `0xc0000374`)을 고침. DLL이 두 번 올라왔는지 세려고 읽던 `Process.Modules` 가, 그사이 Media Foundation DLL이 내려가면 Mono의 힙을 깨뜨렸음. Windows API로 모듈 이름을 직접 읽게 바꿈. Editor에서만 도는 검사라 빌드에는 없던 문제임. 꺼지던 조합을 다시 실행해 모두 정상으로 끝나는 것과, DLL을 일부러 두 번 올리면 "Restart the Editor" 오류가 그대로 나오는 것을 확인함(테스트는 추가하지 않음. 실패하면 테스트 실행기까지 꺼짐)

## [26.12.12-2] - 2026-12-12

### Fixed

- **MediaPlayer.Texture(Unity VideoPlayer 백엔드)**(`Runtime/Video/Backends/UnityVideoBackend.cs`): 영상을 연 뒤 첫 그림이 올라오기 전에 빈 텍스처를 내주어, `MediaPlaylist` 를 시작할 때 `Output` 이 한 프레임 검게 그려지던 것을 고침. 이제 문서대로 첫 그림 전에는 null임. 그동안 `MediaRawImage` 는 `DefaultTexture`(없으면 RawImage를 끔), `MediaToMaterial` 은 Inspector의 `defaultTexture`(없으면 머티리얼의 원래 텍스처)를 보이고, `MediaToRenderTexture` 는 첫 그림부터 복사함. Unity 백엔드는 `OpenAsync` 가 끝난 직후에도 `Texture` 가 null일 수 있으므로, `Texture` 를 직접 쓰는 코드는 `FirstFrameReady` 알림을 기다릴 것. FFmpeg 백엔드는 바뀌지 않음. 테스트 2건(`MediaPlayerTests`, `MediaPlaylistTests`)

## [26.12.12-1] - 2026-12-12

### Added

- **OptionsTab.Refresh**(`Runtime/UI/Options/OptionsTab.cs`): 탭의 항목을 getter로 다시 그리는 메서드를 프로젝트가 부를 수 있게 공개함. 버튼·토글 콜백이나 비동기 작업이 같은 탭의 다른 값(`AddText` 상태 글 등)을 바꿔도 패널을 닫았다 열어야 보였고, 그러면 Settings 탭의 저장 안 한 값이 파일 값으로 돌아갔음. 적는 중인 입력 칸(글자·증감 항목)은 덮지 않고, 보이는 서브 탭도 함께 다시 그림. `SettingsTab.Refresh()` 는 프로젝트가 더한 항목만 다시 그려 저장 안 한 값이 남음. 슬라이더 setter가 값을 다듬고(반올림 등) 불러도 숫자 글자에 다듬은 값이 보임. 테스트 2건(`OptionsPanelTests`)
- **OptionsPanel.OpenChanged**(`Runtime/UI/Options/OptionsPanel.cs`): 패널이 열리면 true, 닫히면 false를 알리는 `Observable<bool>`. 프로젝트 탭이 열 때 값을 새로 읽거나 닫을 때 저장 안 한 값을 버리려고 프레임마다 `IsOpen` 을 확인하지 않아도 됨. true는 항목을 그리기 전에, false는 적던 입력 칸의 setter가 불린 뒤에 나감. true 알림 안에서 `Close` 를 부르면 패널이 열리지 않음. 테스트 2건(`OptionsPanelTests`)
- **GameManagerBase 루트 스코프 파괴 알림**(`Runtime/Core/GameManagerBase.cs`): `RootLifetimeScope` 를 씬에 둔 프로젝트에서 씬이 바뀌면 컨테이너가 함께 정리되어, 씬을 넘어 남는 매니저의 `D`·`I`·`M`·`O` 키와 이벤트(무입력 복귀 등)가 아무 흔적 없이 멈췄음(실행해서 확인함). 이 구성은 지원하지 않으므로 동작은 그대로이고, 씬이 바뀐 뒤 원인과 고칠 곳을 오류 로그로 한 번 남김. 스코프를 프리팹으로 만들어 VContainerSettings 의 Root Lifetime Scope 로 지정하면 생기지 않음. `docs/INSTALL.md` 7번에 방법을 더함. 테스트 2건(`GameManagerRootScopeTests`)

### Changed

- **JsonLoader.Save·SaveAsync**(`Runtime/Utils/JsonLoader.cs`, `JsonTextStyle.cs`): 기존 파일이 있으면 들여쓰기(공백 수·탭)와 줄바꿈 문자(파일 끝 줄바꿈 포함)를 거기에 맞추고, `float` 값을 `1.2999999523162842` 대신 `1.3` 처럼 짧게 적음. 옵션 패널에서 값 하나를 바꿔 저장하면 파일 전체가 diff로 잡히고, 손으로 고치는 운영자가 숫자를 알아보기 어려웠음. `float` 필드는 다시 읽으면 정확히 같은 값임. 정수는 그대로 적음. `double` 값도 그대로 적지만, `float` 에 정확히 담기고 표기가 크게 짧아지면(`1.3f` 를 넣은 경우 등) 짧게 적혀 `float` 정밀도 안에서 달라질 수 있음. 한 줄로 적은 객체는 전처럼 여러 줄로 펼쳐짐. 파일이 없거나 한 줄로 적은 파일이면 전처럼 공백 4칸으로 씀. 테스트 7건(`JsonLoaderTests`)

### Fixed

- **OptionsTab 입력 칸·증감 항목**(`Runtime/UI/Options/OptionsTab.cs`): 칸을 누르기만 하고 적지 않은 사이 값이 밖에서 바뀌면, 칸에서 나올 때 보이던 옛 값이 setter로 들어가 새 값을 되돌리던 것을 막음. 보이던 글자 그대로면 setter를 부르지 않음. 테스트 1건(`OptionsPanelTests`)
- **패키지 테스트가 길어지면 한꺼번에 실패하던 것**(`Tests/Runtime/TestRunSetup.cs`): 루트 스코프가 자동으로 뜨는 프로젝트에서 전체 PlayMode 테스트가 `resetTime` 보다 길어지면, 무입력 복귀가 테스트 실행기가 든 씬을 다시 불러와 테스트가 겹쳐 돌며 "Unhandled log"·"Expected log did not appear" 로 실패했음. 테스트를 시작할 때 프로젝트의 무입력 타이머를 멈춤

## [26.12.8-3] - 2026-12-08

### Changed

- **OptionsPanel Settings 탭의 apiUrl**(`Runtime/UI/Options/OptionsPanel.cs`): 읽기 전용 글자 대신 `AddInput` 글자 칸으로 보여 패널에서 주소를 고치고 [Save and restart]로 저장함. 운영자가 서버 로그 주소를 바꾸려고 StreamingAssets의 `Settings.json` 을 직접 열지 않게 하려는 것. 상태 글자를 주소 뒤에 바로 붙여 보내므로 앞뒤 공백은 지워 적용함. `fonts[key]` 주소는 그대로 읽기 전용. 테스트 1건(`OptionsPanelTests`)

## [26.12.8-2] - 2026-12-08

### Added

- **OptionsTab.AddInput**(`Runtime/UI/Options/OptionsTab.cs`, `OptionsUi.cs`): 글자를 적어 바꾸는 입력 칸 항목(주소·이름·목록처럼 숫자가 아닌 값). `lines` 가 2 이상이면 그 줄 수만큼 높고 Enter로 줄을 바꾸는 여러 줄 칸. 한 줄 칸의 Enter나 칸 밖을 누르면(다른 버튼·탭·패널 닫기 포함) setter를 부르고, Escape로 취소했거나 글자가 그대로면 부르지 않음. 적는 동안에는 패널을 다시 그려도 적던 글자를 덮지 않음. 운영자가 StreamingAssets JSON을 직접 열지 않고 글자 값까지 패널에서 고치게 하려는 것. 테스트 1건(`OptionsPanelTests`)
- **OptionsTab.AddSecretInput**(`Runtime/UI/Options/OptionsTab.cs`, `OptionsUi.cs`): API 키처럼 가려야 하는 한 줄 입력 칸. 값은 `●` 로 가려 보이고(가린 동안 복사 불가), 옆의 눈 버튼을 누를 때만 보이며 줄이 숨으면(패널 닫기, 다른 탭·서브 탭 고르기) 다시 가림. 눈 아이콘은 패키지에 그림 파일을 넣지 않도록 코드로 그림. 테스트 1건(`OptionsPanelTests`)
- **OptionsTab.AddPreview**(`Runtime/UI/Options/OptionsTab.cs`): 카메라 화면처럼 바뀌는 그림을 보여 주는 칸을 더하고 그 `RawImage` 를 돌려줌. 줄이 보이는 동안 매 프레임 getter로 그림을 받아 정한 높이의 칸에 비율대로 맞추고, 그림이 없으면 `(no image)` 를 보임. 돌려준 `RawImage` 로 좌우 반전(`uvRect`)이나 그림 위 겹쳐 그리기를 하고, `visibleChanged` 로 보일 때만 카메라 등을 켬. 값만 보고 알기 어려운 영역·위치를 그림을 보며 맞추려는 것. 줄이 숨어 있으면 getter를 부르지 않고, getter 예외는 한 번만 남김. 테스트 2건(`OptionsPanelTests`)
- **OptionsRowEvents**(`Runtime/UI/Options/OptionsRowEvents.cs`, internal): 항목 줄이 보이는 동안의 프레임과 보이고 숨는 때를 항목에 알리는 컴포넌트
- **TextInputFocus**(`Runtime/UI/TextInputFocus.cs`): 글자 입력 칸(uGUI·TMP)에 적는 중인지 알려 주는 `IsTyping`. 프로젝트 단축키도 같은 확인에 씀. 테스트 1건(`OptionsPanelTests`)

### Fixed

- **GameManagerBase**·**WindowFocusRestorer**·**SystemCanvas** 단축키(`Runtime/Core/GameManagerBase.cs`, `WindowFocusRestorer.cs`, `Runtime/Utils/SystemCanvas.cs`): 글자 입력 칸(uGUI·TMP, 옵션 패널과 프로젝트 화면 모두)에 적는 중에는 D(Reporter)·I(인스펙터)·M(커서)·F(포커스 복원)·O(옵션 패널) 키를 단축키로 쓰지 않음. 주소·키·이름을 적을 때 그 글자가 단축키로도 실행되던 것을 막음

## [26.12.8-1] - 2026-12-08

### Added

- **OptionsTab.AddSubTab**(`Runtime/UI/Options/OptionsTab.cs`): 프로젝트가 `OptionsPanel.AddTab` 으로 만든 탭 아래에 서브 탭을 더함. 서브 탭 버튼은 탭 줄 아래에 한 줄 더 생기고 고른 서브 탭의 항목만 보이며, 탭에 직접 더한 항목은 어느 서브 탭에서든 그 위에 늘 보임. 항목이 많은 탭(카메라 여러 대 등)을 나누는 용도이며, Settings 탭과 서브 탭에서 부르면 `InvalidOperationException` 을 던짐. 테스트 2건(`OptionsPanelTests`)

### Changed

- **OptionsPanel 탭 줄**(`Runtime/UI/Options/OptionsPanel.cs`, `OptionsUi.cs`): 탭이 많아 줄 너비를 넘으면 창 밖으로 튀어나가지 않고 줄 안에서 잘려 보이며, 줄을 좌우로 끌거나 마우스 휠(아래로 굴리면 오른쪽)·가로 스크롤바로 넘김(서브 탭 줄도 같음). 가로 전용 기본 `ScrollRect` 는 휠 방향이 반대라 새 `TabStripScrollRect` 로 뒤집음. 스크롤바는 넘칠 때만 보이고, 탭 줄 높이는 스크롤바 자리만큼(8) 늘어남. 테스트 1건(`OptionsPanelTests`)

## [26.12.7-6] - 2026-12-07

### Changed

- **OptionsTab.AddStepper**(`Runtime/UI/Options/OptionsTab.cs`, `OptionsUi.cs`): 증감 항목의 가운데 숫자를 누르면 키보드로 값을 직접 적을 수 있음(`-`·`+` 버튼은 그대로). Enter를 누르거나 칸 밖을 누르면 적용하며, 버튼과 달리 `step` 의 배수로 맞추지 않고 `min`~`max` 로만 자름(간격이 정수인 항목은 정수로). 비어 있거나 숫자가 아니면 바꾸지 않고 지금 값으로 돌아감. Settings 탭의 `resetTime`·`targetFrameRate` 등 숫자 항목에 모두 적용됨. 입력 칸에 적는 동안에는 옵션 패널 토글 키가 패널을 닫지 않음(`SystemCanvas`). 테스트 1건(`OptionsPanelTests`)

## [26.12.7-5] - 2026-12-07

### Added

- **OptionsPanel**(`Runtime/UI/Options/OptionsPanel.cs`, `OptionsTab.cs`, `OptionsUi.cs`): 운영자가 `O` 키로 여는 옵션 패널을 `SystemCanvas` 아래에 더함. Settings 탭은 `Settings.json` 을 열 때마다 다시 읽어 템플릿 키(`useInactivityTimer`·`resetTime`·`targetFrameRate`·`focusRestoreDelay`·`focusRestoreRetryInterval`·`alwaysOnTop`·`useHardwareDecoding`·`autoRestart`·`sounds[].volume`)를 토글·증감·슬라이더로, 글자 값(`fonts[]` 주소·`apiUrl`)은 읽기 전용으로 보여 주고, "Save and restart" 로 파일에 저장한 뒤 자동 재시작 감시가 지켜보면 앱을 다시 켬(`AutoRestartWatchdog.TryRequestRestart`, 감시가 없으면 직접 다시 켜라고 안내). 매니저들이 시작할 때 한 번만 설정을 읽으므로 씬을 다시 불러오지 않고 재시작으로 적용함. 비어 있는 값(-1·0)은 실제로 쓰이는 기본값으로 보여 주고, 읽기에 실패한 파일은 저장 버튼을 막아 덮어쓰지 않음. 열려 있는 동안 화면 전체를 60% 어둡게 덮어 뒤 UI가 눌리지 않고, 열면 커서를 보이고 닫으면 원래대로 돌림. 프로젝트 항목의 getter가 예외를 던져도 오류만 남기고 다른 항목과 파일 읽기는 계속함. 테스트 10건(`OptionsPanelTests`)
- **GameManagerBase.ConfigureOptions**(`Runtime/Core/GameManagerBase.cs`): 프로젝트가 옵션 패널에 탭(`options.AddTab`)이나 항목(`options.SettingsTab`)을 더하는 가상 훅. `Start` 에서 한 번 불리며, 항목은 `AddToggle`·`AddSlider`·`AddStepper`·`AddText`(읽기 전용)·`AddButton` 에 getter·setter를 넘겨 만들고 값의 적용·저장은 setter가 맡음(Settings.json 저장에는 포함되지 않음). `SystemCanvas` 가 등록되지 않았으면 경고만 남김. 사용법은 `docs/USAGE.md` "옵션 패널 (O 키)"
- **SystemCanvas.Options**(`Runtime/Utils/SystemCanvas.cs`)와 입력 액션 **System/ToggleOptions**(`Runtime/Input/TemplateInputActions.inputactions`, 기본 `O`): 패널은 처음 읽거나 키를 누를 때 만들며, 키는 다른 단축키처럼 `RootLifetimeScope.ConfigureInputBindings` 에서 바꾸거나 지울 수 있음. `TemplateInputActions` 가 등록되지 않았으면 키 없이 `Options` 로만 쓸 수 있고 경고를 남김. 테스트 1건(`TemplateInputBindingTests`)

### Changed

- **SystemCanvas.Construct**(`Runtime/Utils/SystemCanvas.cs`): 시그니처가 `Construct(ILogger<SystemCanvas>)` 에서 `Construct(ILogger<SystemCanvas>, IObjectResolver)` 로 바뀜. VContainer가 주입하므로 보통은 고칠 것이 없고, 테스트 등에서 직접 부르던 코드만 resolver를 함께 넘겨야 함
- 바코드·RFID 스캐너처럼 키보드로 입력하는 장치가 `O` 를 보내면 옵션 패널이 열림. 그런 장치를 쓰거나 프로젝트 코드가 이미 `O` 키를 쓰는 프로젝트는 `D`·`I`·`M`·`F` 와 같이 `ConfigureInputBindings` 에서 `O` 바인딩을 바꾸거나 지울 것

## [26.12.7-4] - 2026-12-07

### Fixed

- **FfmpegBackend**(`Runtime/Video/Backends/FfmpegBackend.cs`, `FfmpegNative.cs`): Editor를 켠 채 패키지를 새 커밋으로 갱신하면 FFmpeg 백엔드의 모든 영상이 30초 뒤 `Open timed out` 으로 실패하던 것을, 열자마자 `HuliacVideo.dll is loaded twice … Restart the Editor` 오류로 알리게 고침. 패키지 폴더 경로가 바뀌어 `HuliacVideo.dll` 이 새 경로에서 한 번 더 올라가는데, 그 사본은 `UnityPluginLoad` 를 받지 못해 그래픽 장치가 없고 첫 그림을 올리지 못함(네이티브 상태는 Ready). Editor에서만 프로세스에 올라온 DLL 사본 수를 세며(도메인마다 한 번) 빌드에는 영향이 없음. 패키지를 갱신한 뒤에는 Editor를 다시 켜야 영상이 열림(README). 소비 프로젝트에서 사본 3개인 Editor는 오류가 바로 나오고 다시 켠 Editor(사본 1개)는 그대로 열리는 것을 확인했고 테스트는 추가하지 않음(DLL을 두 번 올리는 상황을 테스트로 만들 수 없음)

## [26.12.7-3] - 2026-12-07

### Fixed

- **Reporter 로그 뷰어**(`Runtime/ThirdParty/LogViewer/Reporter/Images/reporterScrollerSkin.guiskin`): 로그가 쌓여도 오른쪽 세로 스크롤바(와 그래프의 가로 스크롤바)가 보이지 않던 것을 고침. 스크롤바 스킨이 원본 에셋의 텍스처 GUID를 그대로 가리키고 있었는데, 패키지의 이미지 `.meta`는 따로 새로 만들어져 GUID가 달라서 스크롤바 배경·썸·화살표 텍스처 8개가 모두 비어(투명하게) 그려졌음. 스킨이 지금 이미지(`scroller_*.png`)를 가리키도록 바꿈. 검증 프로젝트에서 스킨을 불러 8개 텍스처가 수정 전에는 모두 비어 있고 수정 뒤에는 모두 연결되는 것을 확인.

## [26.12.7-2] - 2026-12-07

### Fixed

- **`ArduinoManager.RebootDeviceAsync`**: 연결한 뒤 처음 부르면 보드가 리셋되지 않던 것을 고침. 보드는 DTR이 꺼졌다 켜질 때 리셋되는데, 연결된 포트는 DTR이 이미 켜져 있어 켜기 → 끄기 순서로는 리셋 펄스가 생기지 않았음(끈 채로 끝나 두 번째 호출부터만 리셋됨). 끄기 → 0.1초 → 켜기로 바꿔 매번 리셋되고 DTR은 켠 채로 끝남. 리셋 직전에 수신 버퍼를 비워, 리셋 전에 받던 줄 조각이 부팅 뒤 첫 줄에 붙지 않음. 실제 보드(Uno)에서 재부팅을 두 번 불러 부팅 때 보내는 줄이 두 번 다 오는 것을 확인(고치기 전에는 두 번째만 옴).

## [26.12.7-1] - 2026-12-07

### Fixed

- **`ArduinoManager`** 수신: 줄이 들어오는 도중에 읽기 대기(0.5초)가 끝나면 그 줄의 앞부분이 사라지던 것(Mono의 `SerialPort.ReadLine`이 시간 초과 때 읽던 내용을 버림)을, 받은 바이트를 직접 줄로 나눠(`LineBuffer`) 잃지 않게 고침. 실제 보드(Uno, 115200)에서 줄 중간에 0.8초 쉬는 출력이 뒷부분만 오던 것이 온전히 옴. `'
'`만으로 끝난 줄도 한 줄로 보고, 4,096자를 넘는 줄은 버리고 경고를 남김.
- **`ArduinoManager.Send`**: 쓰기가 끝날 때까지 부른 스레드(보통 메인 스레드)를 멈추던 것을, 스레드 풀에서 보낸 순서대로 쓰게 바꿈. 같은 보드에서 60자 100번 보내기가 메인 스레드 532ms → 0.5ms. 보내기를 기다리는 메시지는 256개까지 두고 넘으면 새 메시지를 버리며 경고를 한 번 남김. `Disconnect`·파괴·앱 종료 때는 기다리던 메시지를 최대 0.5초 기다려 내보낸 뒤 닫고, 읽기 오류로 끊기거나 `RebootDeviceAsync`를 시작하면 버림(다음 연결·부트로더 구간으로 넘어가지 않음).

## [26.12.6-14] - 2026-12-06

### Fixed

- **영상 재생기 하드웨어 디코딩**(`Native~/src/movie.cpp`): 재생 중 그래픽 장치가 바뀌면 그림이 멈춘 채 오류 없이 재생 위치만 나아가던 것을, 오류 상태(`MediaState.Error`)로 알리도록 고침. 다시 열면 새 장치로 열림. 네이티브 함수·구조체는 그대로라 DLL 버전은 5 그대로지만, DLL 파일이 바뀌었으므로 Editor를 다시 켜야 새 DLL이 올라옴.
- **`UIManager.SetVideo`**·**`AppSettingsProvider`**: 이미 정리된 설정 제공자에 설정을 요청하면 예외로 영상을 열지 않던 것을, 하드웨어 디코딩 없이 열도록 고침(정리된 뒤의 `GetAsync`는 몇 번째 호출이든 `ObjectDisposedException`).
- **`UIManagerTests`**: 설정을 읽는 중에 부른 `SetVideo`가 읽은 뒤 여는지, 정리된 설정 제공자에도 여는지 확인하는 테스트 2건 추가.

## [26.12.6-13] - 2026-12-06

### Added

- **`Settings.useHardwareDecoding`**(`Settings.json`): `true`면 **`UIManager`**가 여는 영상(`VideoSetting`)을 하드웨어 디코딩(`MediaOpenOptions.HardwareDecoding`)으로 엶. 빌드한 뒤 PC의 CPU·그래픽카드에 맞춰 켜고 끄려는 것이며, 생략하면 꺼짐이라 기존 동작과 같음. 앱 시작 직후 설정을 아직 읽는 중에 `SetVideo`를 부르면 읽기가 끝난 뒤 엶(읽은 뒤에는 전처럼 부른 자리에서 바로 엶). 테스트 2건.

## [26.12.6-12] - 2026-12-06

### Added
- **FFmpeg 백엔드의 하드웨어 디코딩(D3D11VA) 옵션 `MediaOpenOptions.HardwareDecoding`(`Runtime/Video/MediaTypes.cs`, `MediaPlayer.cs`, `MediaPlaylist.cs`, `Backends/`, `Native~/src/movie.cpp`·`plugin.cpp`·`hv_api.h`, `Runtime/Plugins/Windows/x86_64/HuliacVideo.dll`):** 기본은 꺼져 있고(지금처럼 소프트웨어 디코딩), 켜면 H.264·HEVC·VP9·AV1을 GPU로 풂(그래픽 API가 Direct3D 11일 때). 4K 영상 여러 개를 함께 틀어 CPU가 모자랄 때 씀: 노트북 GPU에서 4K30 H.264 4개를 함께 틀 때 프로세스 CPU 사용이 약 7.7코어 → 2.5코어(빠진 프레임 없음). GPU가 풀지 못하는 영상(알파 WebM·ProRes·HAP, 지원하지 않는 프로파일·크기, 가로·세로가 홀수)은 소프트웨어 디코딩으로 열리며, 실제로 쓰였는지는 `MediaPlayer.IsHardwareDecoding` 으로 확인함. `MediaPlaylist` 도 이 옵션을 넘김. 테스트 21건 추가(1024x512 시험 영상 3개 포함).
  - Unity의 D3D11 장치를 디코더와 함께 쓰므로 옵션을 켠 영상을 처음 열 때 장치의 다중 스레드 보호를 켬.
  - 네이티브 DLL 버전이 5로 바뀌었으므로 패키지를 이 버전으로 바꾼 뒤에는 Editor를 다시 켤 것(다시 켜기 전에는 DLL 버전이 달라 Unity 백엔드로 엶).

### Changed
- **HAP 청크를 여러 스레드로 나눠 풂(`Native~/src/hap.cpp`):** 청크로 나눠 인코딩한 HAP(`-chunks N`)을 한 스레드에서 차례로 풀던 것을, 모든 HAP 영상이 함께 쓰는 작업 스레드(논리 코어 수 - 1, 최대 7개)와 나눠 풂. 4K HAP(DXT1, 청크 16개) 한 프레임을 푸는 시간이 0.81ms → 0.22ms(16스레드 노트북 CPU, 푼 결과는 같음). 청크 없이 인코딩한 HAP과 256KB보다 작은 텍스처는 그대로 차례로 풂.

## [26.12.6-11] - 2026-12-06

### Changed
- **Breaking: `FadeManager.FadeOutAsync`·`FadeInAsync` 가 `UniTask<bool>` 을 돌려줌(`Runtime/UI/FadeManager.cs`):** 페이드가 끝까지 갔으면 `true`, 다른 전환 중이라 무시됐거나 취소됐으면 `false`. 취소돼도 정상 반환이라 호출자가 페이드가 끝난 줄 알고 씬 전환 등으로 넘어가던 것을 반환값으로 구별할 수 있음. `await` 만 하던 코드는 그대로 두면 되고, 반환값을 `UniTask` 변수에 담거나 `UniTask.WhenAll` 에 다른 `UniTask` 와 함께 넘기던 코드는 `.AsUniTask()` 를 붙이거나 형식을 바꿔야 함. 테스트 1건 추가.
- **Build 메뉴의 복사가 옆 폴더에 다 복사한 뒤 바꿈(`Editor/BuildMenu.cs`, `BuildMenuPreferences.cs`):** 대상 폴더를 먼저 비우고 하나씩 복사해, 중간에 실패하면(드라이브 분리·용량 부족) 지난 빌드도 없이 반쪽만 남았음. `<대상>.copying` 에 다 복사한 뒤 지난 빌드를 `<대상>.previous` 로 옮기고 새 빌드를 제자리에 둔 다음 지난 빌드를 지움. 실패하면 지난 빌드와 새 빌드가 어디에 남았는지 대화상자로 알림(배치 모드에서는 콘솔 오류만). 복사하는 동안 복사 드라이브에 빌드 하나만큼 여유 공간이 더 필요함.
- **`MediaPlayer` 가 로거를 주입받지 않았으면 실패를 `Debug.LogWarning` 으로 남김(`Runtime/Video/MediaPlayer.cs`):** 씬에 직접 둔 재생기와 `MediaPlaylist` 의 자식 재생기는 파일 없음·열기·탐색 실패가 로그에 남지 않았음. `MediaPlaylist` 가 열지 못하는 항목을 건너뛰는 정상 경로에서도 나오므로 오류가 아니라 경고로 남김.
- **FFmpeg 백엔드가 네이티브 영상을 스레드 풀에서 닫음(`Runtime/Video/Backends/FfmpegBackend.cs`):** `Close()`·`Dispose` 가 메인 스레드에서 디코더 스레드가 끝나기를 기다려 재생 목록이 앞 영상을 닫을 때 프레임이 멈출 수 있었음. 텍스처는 닫힌 뒤 메인 스레드에서 보내는 렌더 이벤트에서 놓음. 재생 중 종료를 되풀이하는 실기 확인은 하지 않음.
- **FFmpeg 백엔드가 프레임 수나 길이를 모르는 영상을 열기 실패로 처리함(`Runtime/Video/Backends/FfmpegBackend.cs`):** 오류 없이 첫 프레임에 멈춘 채 재생 중 상태로 남았음.
- **`JsonLoader.SaveAsync` 가 쓰기·플러시·파일 교체를 스레드 풀에서 함(`Runtime/Utils/JsonLoader.cs`):** 큰 파일을 저장할 때 메인 스레드가 디스크를 기다리지 않음. 끝나면 메인 스레드로 돌아오므로, 메인 스레드 밖에서 부르던 코드도 저장 뒤에는 메인 스레드에서 이어짐. 동기 `Save` 는 그대로.
- **`GameManagerBase.IsOriginal` 추가(`Runtime/Core/GameManagerBase.cs`):** 파생 클래스가 자신이 중복으로 떠서 곧 파괴될 인스턴스인지 확인할 수 있음.
- **`UIManager` 가 폰트 키의 에셋 종류가 텍스트 종류와 다르면 경고를 남김(`Runtime/UI/UIManager.cs`):** legacy Text에 TMP 폰트 키(또는 그 반대)를 주면 로그 없이 대기열에만 남았음. `SetButton` summary에 프로젝트 리스너는 `SetButton` 뒤에 붙이라는 안내를 넣음(`RemoveAllListeners` 가 먼저 붙인 리스너를 지움).

### Fixed
- **Play 중 스크립트 컴파일로 도메인이 다시 올라오면 FFmpeg 백엔드가 열어 둔 네이티브 영상(작업 스레드·디코더·텍스처)이 Editor를 끌 때까지 남던 것(`Runtime/Video/Backends/FfmpegBackend.cs`):** 에디터에서 열린 번호를 기억해 어셈블리 리로드 직전에 닫음.
- **오디오 장치가 바뀌면(HDMI 재연결 등) FFmpeg 백엔드의 소리가 돌아오지 않을 수 있던 것(`Runtime/Video/Backends/FfmpegBackend.cs`):** `AudioSettings.OnAudioConfigurationChanged` 에서 소리 출력을 다시 재생함. 실기 확인은 하지 않음.
- **`ArduinoManager.RebootDeviceAsync` 를 겹쳐 부르면 재부팅이 겹치던 것과, 재부팅 실패가 수동 해제로 처리돼 자동 재연결이 꺼지던 것(`Runtime/Hardware/ArduinoManager.cs`):** 재부팅 중의 호출은 무시하고, 실패하면 자동 재연결이 이어지는 해제로 처리함. `Send` 실패 경고는 실패가 이어지는 동안 한 번만 남기고, 읽기 루프의 줄마다 붙던 `Thread.Sleep(1)` 을 뺌. 보드 없이 코드로만 확인함.
- **`ApiManagerBase` 의 종료 로그 시간 제한이 스레드 풀 타이머로 취소돼 종료 호출이 메인 스레드 밖에서 불릴 수 있던 것(`Runtime/Network/ApiManagerBase.cs`):** `CancelAfterSlim`(실시간)으로 PlayerLoop에서 취소함.
- **`UIManagerTests` 의 버튼 효과음 테스트 2건이 앞 테스트가 남긴 싱글턴 때문에 순서에 따라 실패하던 것(`Tests/Runtime/UIManagerTests.cs`):** SetUp에서 `UIManager`·`SoundManager` 의 싱글턴 가드를 초기화함.
- **`docs/VIDEO_DESIGN.md` 의 `CurrentFrame` 설명:** FFmpeg 백엔드는 재생 중에 화면 그림보다 한 프레임 늦게 읽힐 수 있다는 것을 적음(멈춤·탐색 완료 뒤에는 같음).

## [26.12.6-10] - 2026-12-06

### Changed
- **`UIManager` 가 `TextSetting.isBold` 를 적용함(`Runtime/UI/UIManager.cs`):** JSON에 적어도 읽는 코드가 없어 효과가 없었음. `true` 면 legacy Text는 Bold(기울임이면 BoldAndItalic), TMP는 Bold를 더하고, `false` 면 프리팹에 정해 둔 글자 모양을 그대로 둠. 기존 JSON에 `isBold: true` 가 있던 글자는 굵어짐.
- **`ArduinoManager` 가 받은 줄 끝의 `\r` 을 떼고 발행함(`Runtime/Hardware/ArduinoManager.cs`):** `SerialPort.NewLine` 기본값이 `\n` 이라 `Serial.println` 이 보낸 줄이 `"BTN1\r"` 로 와서 구독자의 문자열 비교가 조용히 실패했음. 프로젝트에서 직접 `Trim` 하던 코드는 그대로 두어도 됨.

### Fixed
- **Build 메뉴의 복사가 프로젝트나 빌드 폴더를 지울 수 있던 것(`Editor/BuildMenu.cs`):** 복사 대상 `<복사 폴더>/<프로젝트 폴더 이름>` 을 통째로 비운 뒤 복사하는데, 복사 폴더를 프로젝트의 상위 폴더로 정하면 대상이 프로젝트 자신이 됐음. 대상이 프로젝트·빌드 폴더와 같거나 서로 안에 있으면, 또는 프로젝트 폴더 이름이 비면 오류를 남기고 복사하지 않음.
- **`StateMachine` 의 `Enter` 안에서 다시 전환하면 `StateChanged` 가 안쪽 전환을 두 번 내고 바깥 전환은 내지 않던 것(`Runtime/Core/StateMachine.cs`):** 발행할 때 속성을 다시 읽지 않고 그 전환의 (이전, 새) 상태를 그대로 냄. 안쪽 전환이 먼저 나가므로 지금 상태는 `CurrentState` 로 확인함. 테스트 1건 추가.
- **같은 Image에 `UIManager.SetImage` 를 연달아 부르면 늦게 읽힌 앞 그림이 뒤 그림을 덮어쓰던 것(`Runtime/UI/UIManager.cs`):** Image마다 마지막 요청을 기억해 그 요청의 그림만 적용함.
- **`ArduinoManager` 의 연결 재시도 대기와 `RebootDeviceAsync` 대기가 `Time.timeScale` 을 따라 0이면 끝나지 않던 것(`Runtime/Hardware/ArduinoManager.cs`):** 실시간 대기로 바꿈(자동 재연결 대기는 이미 실시간).
- **`ArduinoManager` 자동 재연결이 스캔 중 예외 한 번으로 영영 멈추던 것(`Runtime/Hardware/ArduinoManager.cs`):** 취소가 아닌 예외는 경고를 남기고 다음 간격에 다시 시도함. 읽기 스레드는 백그라운드 스레드로 만들어 종료를 붙잡지 않게 함.
- **FFmpeg 백엔드로 소리를 내는 재생기 오브젝트를 껐다 켜면 소리가 돌아오지 않던 것(`Runtime/Video/Backends/FfmpegAudioOutput.cs`):** 켜질 때 멈춰 있는 AudioSource를 다시 재생함. 실기 확인은 하지 않음.
- **`MediaPlaylist.Stop` 이 취소 뒤에 필드를 다시 읽어 해제하던 것(`Runtime/Video/MediaPlaylist.cs`):** 필드를 먼저 비우고 취소·해제함(동작 같음).

## [26.12.6-9] - 2026-12-06

### Changed
- **FFmpeg 백엔드가 반복할 때 영상 디코더를 비우지 않고 이어서 디코딩함(`Native~/src/movie.cpp`, `movie.h`, `Runtime/Plugins/Windows/x86_64/HuliacVideo.dll`):** 파일 끝에서 디코더를 비우고 다시 시작하느라 프레임 스레드가 다시 차는 동안 늦던 4K H.264의 반복 지점이 늘 45~55ms이던 것이 대부분 약 33ms(보통 프레임과 같음)가 됨(다섯 번 측정 중 한 번은 40~57ms). 디코더에 남은 앞 반복 프레임이 먼저 나오고, 파일 안 번호가 줄어든 첫 프레임부터 다음 반복으로 셈. 탐색 직후·첫 그림 전·끝난 뒤 반복을 켠 경우·시각 없는 영상 등에는 예전처럼 비운 뒤 되감음.
- **FFmpeg 백엔드가 영상 길이 뒤의 소리를 반복과 상관없이 버림(`Native~/src/movie.cpp`):** 재생은 영상 끝에서 끝나므로 영상보다 긴 소리 꼬리(AAC 끝 패딩 등)는 나오지 않음.

### Fixed
- **FFmpeg 백엔드에서 반복 없이 연 영상의 끝 가까이에서 반복을 켜면 첫 반복 지점에서 AAC 소리가 약 9ms 끊기던 것(`Native~/src/movie.cpp`):** 소리 디코더를 파일 끝을 읽을 때가 아니라 마지막 그림이 큐에서 빠질 때 비워, 30fps 시험 영상에서 끝나기 6프레임(0.2초) 전에 켜도 AAC·Opus·PCM 모두 끊기지 않음(3프레임 전이면 10ms 안팎 끊길 수 있음).
- **Unity `VideoPlayer` 백엔드에서 배속 재생 직후 멈추고 탐색하면 목표 앞 그림에서 탐색이 끝나던 것(`Runtime/Video/Backends/UnityVideoBackend.cs`):** 멈춘 채 탐색하면 VideoPlayer가 키프레임부터 목표 앞 그림을 차례로 올리는데 그 첫 그림에서 끝냈음(4배속 반복 직후 `Pause` → `SeekToFrameAsync(20)` 에서 3번이 보임). 멈춘 상태에서는 목표 프레임이 올 때까지 기다리고, 새 그림이 0.5초 동안 오지 않으면 그때 끝냄.

## [26.12.6-8] - 2026-12-06

### Changed
- **FFmpeg 백엔드의 반복이 끊기지 않음(`Native~/src/movie.cpp`, `Runtime/Plugins/Windows/x86_64/HuliacVideo.dll`, `Runtime/Video/Backends/FfmpegBackend.cs`, `FfmpegNative.cs`):** 반복(`MediaOpenOptions.Loop`·`IsLooping`)을 켜면 네이티브가 파일 끝에 닿을 때 처음으로 되감아 다음 반복의 그림과 소리를 미리 디코딩함(프레임 번호·소리 시각은 반복마다 이어서 셈, 새 함수 `HV_SetLoop`). 30fps 영상에서 반복 지점의 마지막 그림이 머무는 시간이 1080p H.264 약 100ms → 33ms, 1080p VP9 약 110ms → 35ms, 4K HAP 약 50ms → 33ms, 4K H.264 250~285ms → 45~55ms(디코딩이 실시간에 가까워 한 프레임쯤 늦음)로 줄고, 반복할 때 빠지던 약 0.1초의 소리가 이어짐(AAC·Opus·PCM 시험 영상에서 2ms 넘는 무음 없음). 그래서 FFmpeg 백엔드에서는 `MediaPlayer` 하나를 반복으로 열기만 해도 배경 영상이 끊김 없이 반복됨.
  - 네이티브 DLL 버전이 4로 바뀌었으므로 패키지를 이 버전으로 바꾼 뒤에는 Editor를 다시 켤 것(다시 켜기 전에는 DLL 버전이 달라 Unity 백엔드로 엶).
- **`MediaPlaylist` 가 섞지 않고 넘어갈 때(`CrossfadeSeconds` 0) 지금 영상이 끝나는 그 프레임에 바로 다음 영상으로 바꿈(`Runtime/Video/MediaPlaylist.cs`):** 끝남을 다음 프레임에 확인하던 것을 재생기 상태 알림으로 바꿔, 반복 지점의 마지막 그림이 머무는 시간이 50~80ms(첫 그림을 건너뛰기도 함) → 약 33ms가 됨. 이때 `ItemStarted` 는 앞 영상 재생기의 상태가 끝남으로 바뀌는 알림(그 재생기의 Update) 안에서 바로 불림.

### Fixed
- **FFmpeg 백엔드에서 재생을 시작하거나 재생 중 탐색한 뒤 첫 그림이 다른 프레임의 절반 시간만 보이던 것(`Runtime/Video/Backends/FfmpegBackend.cs`):** 재생 시계를 그 프레임 구간의 시작으로 맞춤.

## [26.12.6-7] - 2026-12-06

### Added
- **`MediaRawImage.DefaultTexture` 속성(`Runtime/Video/Display/MediaRawImage.cs`):** 그림이 없을 때 보여 줄 텍스처를 코드에서 정함. 비어 있으면 그동안 RawImage를 꺼 클릭도 받지 않음.

### Removed
- **옛 영상 매니저 `VideoManager`·`SeamlessVideoLoop`·`SeamlessLoopTimer` 제거(`Runtime/UI/`):** Unity `VideoPlayer` 를 넘겨 다루던 매니저 대신 영상마다 붙이는 `MediaPlayer` 를 씀. `RootLifetimeScope` 는 `VideoManager` 를 더 등록하지 않음. 관련 시험 `VideoManagerTests`·`SeamlessVideoLoopTests`·`SeamlessLoopTimerTests` 도 지움.
  - **Breaking:** `VideoManager` 를 쓰던 코드는 `docs/USAGE.md` 의 "옛 VideoManager에서 옮기기" 표대로 옮길 것(`ResolvePlayableUrl`·`ReleaseOrphanedRenderTextures` 는 필요 없음, `WireRawImageAndRenderTexture` → `MediaRawImage`, `PrepareAndPlayAsync` → `OpenAsync`(`AutoPlay`), `PlaySeamlessLoopAsync` → 영상 하나를 반복하는 `MediaPlaylist`). 씬·프리팹에 붙어 있던 `VideoManager` 컴포넌트는 Missing Script가 되므로 지울 것. `.webm` 옆 `.mp4` 로 바꿔 여는 자동 대체는 없어졌으므로 실제 파일 이름을 적을 것.

### Changed
- **영상 재생기 형식 이름을 `Movie*` 에서 `Media*` 로 바꿈(`Runtime/Video/`):** `MoviePlayer` → `MediaPlayer`, `MoviePlaylist` → `MediaPlaylist`, `MovieOpenOptions` → `MediaOpenOptions`, `MovieState`·`MovieInfo`·`MovieEvent`·`MovieEventType`·`MovieBackendKind`·`MovieStatistics`·`MovieTextureLayout`·`MoviePixelFormat` → `Media*`, `MovieRawImage`·`MovieToMaterial`·`MovieToRenderTexture` → `Media*`, `IMovieBackend` → `IMediaBackend`, 섞기 셰이더 → `Hidden/HuliacDev/Video/MediaCrossfade`. Unity `VideoPlayer` 와 이름이 겹치지 않게 하고, 매니저가 아니라 영상마다 하나씩 붙이는 재생기임을 드러내려는 것.
  - **Breaking:** 코드의 형식 이름을 바꿀 것. 파일 GUID는 그대로라 씬·프리팹의 컴포넌트 연결은 유지됨. AVPro Video와 함께 쓰는 파일은 `MediaPlayer`·`MediaPlaylist` 이름이 겹치므로 `using MediaPlayer = HuliacDev.Video.MediaPlayer;` 처럼 별칭을 쓸 것.
- **`UIManager.SetVideo` 가 `MediaPlayer` 로 재생함(`Runtime/UI/UIManager.cs`):** 대상에 RawImage·`MediaPlayer`·`MediaRawImage` 를 붙이고 `fileName` 을 자동 재생으로 엶(FFmpeg 백엔드라 WebM 등도 열림). 첫 그림 전이나 열지 못했을 때는 빈 기본 텍스처(`Texture2D.blackTexture`)로 RawImage(버튼이면 클릭)를 켜 둠.
  - **Breaking:** 그림은 `size` 크기의 RenderTexture에 비율을 맞춰 그리던 것과 달리 `size` 에 맞춰 늘어나므로 `size` 를 영상 비율과 같게 둘 것. 텍스처는 영상 원본 해상도라 작은 칸에 4K 영상을 넣어도 VRAM은 4K만큼 씀. 소리는 대상의 AudioSource(믹서 출력 등)가 아니라 재생기가 직접 `volume` 으로 냄. `fileName` 의 `.webm`→`.mp4` 자동 대체는 없으므로 실제 파일 이름을 적을 것. `UIManager.Construct` 는 `VideoManager` 대신 `ILogger<MediaPlayer>` 를 받음.

## [26.12.6-6] - 2026-12-06

### Added
- **영상 재생 목록 `MoviePlaylist` 추가(`Runtime/Video/MoviePlaylist.cs`, `Runtime/Video/Resources/HuliacDev/MovieCrossfade.shader`):** 4단계 중 4b. 영상 여러 개를 차례로(`loop` 를 켜면 반복) 재생하고, 다음 영상으로 넘어갈 때 `CrossfadeSeconds`(기본 0.5초, 0이면 바로) 동안 그림과 소리를 섞음. 자식 `MoviePlayer` 두 개를 번갈아 써서 다음 영상을 첫 그림에서 멈춘 채 미리 열어 두므로, 영상 하나를 반복할 때도 반복 지점에서 멈칫하지 않음. 그림은 `Output` RenderTexture(또는 연결한 `targetTexture`)에 그리고, `ItemStarted`·`Finished` 알림과 `CurrentIndex`·`CurrentPlayer`를 제공함. 열지 못한 항목은 건너뜀. 새 `MoviePlaylistTests` 9건. 기존 `VideoManager`는 `UIManager`가 의존하고 있어 그대로 둠.

## [26.12.6-5] - 2026-12-06

### Added
- **영상 재생기에 프레임 추출·재생 통계·외부 시계 동기화 추가(`Runtime/Video/MoviePlayer.cs`, `MovieTypes.cs`):** 4단계 중 4a. `ExtractFrameAsync(frame)`·`CaptureFrameAsync()`는 그 프레임(또는 지금 보이는 그림)을 위아래가 바로 선 새 `Texture2D`(RGBA32)로 GPU에서 비동기로 읽어 옴(쓰고 나서 `Destroy`). `Statistics`(`MovieStatistics`)는 재생 중 올라온 그림 수, 탐색·반복을 뺀 건너뛴 프레임 수, 최근 1초의 초당 그림 수를 알려 주고 `ResetStatistics()`로 0으로 돌림. `SyncToTime(time)`을 재생 중 매 프레임 부르면 외부 시계(여러 PC·화면의 마스터 재생 위치)를 따라감: 0.5초 이상 어긋나면 탐색, 그 안은 배속을 최대 10% 바꿔 맞추며 `PlaybackRate`는 그대로 둠(배속이 바뀌는 동안 FFmpeg 백엔드는 소리를 내지 않음). 새 `MoviePlayerFeatureTests` 6건.

## [26.12.6-4] - 2026-12-06

### Added
- **영상 재생기 FFmpeg 백엔드가 HAP 영상을 엶(`Native~/src/hap.cpp`·`movie.cpp`, `Runtime/Plugins/Windows/x86_64/HuliacVideo.dll`, `Runtime/Video/Backends/FfmpegBackend.cs`·`FfmpegNative.cs`, `Runtime/Video/Resources/HuliacDev/YuvToRgba.shader`):** 3단계 중 HAP 경로(3b). HAP·HAP Alpha·HAP Q·HAP Q Alpha·HAP R(압축 없음·Snappy·청크 묶음)을 FFmpeg 디코더 대신 직접 풀어 블록 압축 텍스처(BC1·BC3·BC7·BC4) 그대로 GPU에 올리고 셰이더로 RGBA RenderTexture에 그림(HAP Q는 YCoCg → RGB). 모든 프레임이 키프레임이라 프레임 탐색이 정확하고 빠르며, mov 안의 소리 트랙도 냄. Snappy 1.3.1(BSD-3)을 DLL에 정적 링크하고 고지를 `Third Party Notices.md`·`Native~/licenses/snappy-COPYING.txt`에 더함. 새 시험 영상 6개(`Tests/Runtime/Media~/frame_index_hap*.mov`, `audio_tone_hap.mov`)로 `MoviePlayerCodecTests`(HAP 5종 탐색, HAP Alpha 알파)와 `MoviePlayerAudioTests`(HAP Q + PCM 소리)에 8건을 더함. HAP Q Alpha·HAP R은 FFmpeg 인코더가 없어 시험 영상이 없음.
  - 네이티브 DLL 버전이 3으로 바뀌었으므로 패키지를 이 버전으로 바꾼 뒤에는 Editor를 다시 켤 것(다시 켜기 전에는 DLL 버전이 달라 Unity 백엔드로 엶).
  - 4K HAP은 초당 수백 MB를 읽으므로 SSD에 둘 것.

## [26.12.6-3] - 2026-12-06

### Added
- **영상 재생기 FFmpeg 백엔드가 소리를 냄(`Native~/src/`, `Runtime/Plugins/Windows/x86_64/HuliacVideo.dll`, `Runtime/Video/Backends/FfmpegBackend.cs`·`FfmpegNative.cs`·새 `FfmpegAudioOutput.cs`):** 3단계 중 오디오(3a). AAC·MP3·Opus·Vorbis·FLAC·PCM·AC-3를 디코딩해 Unity 출력 형식(샘플레이트·스피커 채널)으로 바꾸고, `MovieOpenOptions.AudioSource`(없으면 재생기 아래에 만든 AudioSource)에 붙인 필터로 냄. 재생 시계는 영상 쪽이 기준이며, 소리는 매 프레임 받은 시계에 맞춰 45ms 넘게 어긋나면 버리거나 무음을 넣어 맞춤. 재생을 시작하거나 탐색이 끝나면 오디오 버퍼 지연(보통 0.02~0.1초)만큼 그림을 멈춰 두어 첫 소리와 그림이 함께 나옴. 멈춤·탐색 중에는 소리를 내지 않고, 배속이 1이 아니면 무음. `Volume`·`IsMuted`는 소리 데이터에 곱하므로 지정한 AudioSource의 `volume`·`mute`와 따로 적용됨. 지정한 AudioSource는 클립을 무음 클립으로 바꿔 반복 재생하고, 닫으면 멈추고 원래 클립·반복 설정을 되돌림. 반복 재생할 때는 처음 약 0.1초의 소리가 빠질 수 있음. 새 `MoviePlayerAudioTests` 9건(재생·멈춤·음소거·탐색·재생 시간만큼 소리·소리 없는 영상·지정한 AudioSource)과 시험 영상 2개(`audio_tone_aac.mp4`, `audio_tone_opus.webm`).
  - 패키지를 이 버전으로 바꾼 뒤에는 Editor를 다시 켤 것(네이티브 DLL 버전이 2로 올라, 이미 불러온 1버전 DLL로는 FFmpeg 백엔드를 쓰지 않고 Unity 백엔드로 내려감).

### Changed
- **`MovieBackendKind.Auto`가 FFmpeg 백엔드를 먼저 고름(`Runtime/Video/MoviePlayer.cs`):** FFmpeg 백엔드가 소리를 내게 되어, 네이티브 DLL을 쓸 수 있으면(Windows x64, Direct3D 11) FFmpeg로, 아니면 경고 없이 Unity `VideoPlayer`로 엶. 26.12.6-1·-2에서 기본값으로 연 영상이 이제 FFmpeg로 열리므로, Unity 백엔드가 필요하면 `Backend = MovieBackendKind.UnityVideo`로 고를 것. HAP 영상은 아직 FFmpeg 백엔드로 열지 못함.

## [26.12.6-2] - 2026-12-06

### Added
- **영상 재생기 FFmpeg 백엔드 추가(`Runtime/Video/Backends/FfmpegBackend.cs`, `FfmpegNative.cs`, `Runtime/Plugins/Windows/x86_64/HuliacVideo.dll`, `Runtime/Video/Resources/HuliacDev/YuvToRgba.shader`):** Unity `VideoPlayer`가 열지 못하거나 알파를 잃는 영상을 같은 `MoviePlayer` API로 재생하는 2단계. `MovieOpenOptions.Backend = MovieBackendKind.Ffmpeg`로 고르며, 컨테이너 MP4·MOV·MKV·WebM·AVI·MPEG-TS와 코덱 H.264·H.265·VP8·VP9(10비트 포함)·AV1·ProRes(4444 알파 포함)·MPEG-1/2/4·MJPEG·DNxHD를 디코딩하고 VP8·VP9 WebM 알파와 ProRes 4444 알파를 살림. 디코딩은 작업 스레드의 CPU 소프트웨어 디코더가 맡고 YUV 평면을 GPU 셰이더로 RGBA로 바꿈(16스레드 CPU에서 4K30 1배속·2배속을 60Hz 화면으로 재생할 때 모든 프레임이 올라옴). 재생 시계는 C#이 맡아 `CurrentFrame`이 보이는 그림과 정확히 맞고(허용 오차 0), 프레임 탐색은 그 프레임 그림이 올라온 뒤 끝남. 아직 소리는 내지 않으며(3단계), 그래서 `Auto`는 계속 Unity 백엔드를 씀. DLL을 불러오지 못하거나 버전이 다르거나 그래픽 API가 Direct3D 11이 아니면 경고를 남기고 Unity 백엔드로 엶. 네이티브 소스와 빌드 스크립트는 `Native~/`(설명 `Native~/README.md`), 정적 링크한 FFmpeg 9.1(LGPL)·libvpx·dav1d 고지와 라이선스 원문은 `Third Party Notices.md`·`Native~/licenses/`에 있음. 새 `MoviePlayerCodecTests` 10건(코덱 7종 열기·정확한 탐색, 알파 3종)과 시험 영상 6개(`Tests/Runtime/Media~/`), `MoviePlayerTests`를 백엔드별로 나눠 FFmpeg 백엔드로도 돌리고 끝남 알림 안에서 닫는 시험 1건을 더함(백엔드마다 19건).
  - **배포:** DLL(약 13.8MB)이 모든 Windows 빌드에 들어감. FFmpeg 백엔드를 쓰지 않아도 DLL이 들어가므로, 이 패키지를 쓰는 Windows 앱을 배포할 때는 `Third Party Notices.md`와 `Native~/licenses/`를 함께 넣을 것. H.264·H.265는 나라에 따라 특허 사용료 대상일 수 있음.
  - 패키지를 이 버전으로 바꾼 뒤에는 Editor를 다시 켤 것(이미 불러온 네이티브 DLL은 Editor를 끄기 전까지 바뀌지 않음).

## [26.12.6-1] - 2026-12-06

### Added
- **영상 재생기 `MoviePlayer`와 화면 출력 컴포넌트 추가(`Runtime/Video/`, 네임스페이스 `HuliacDev.Video`):** 지금 보이는 그림의 프레임 번호를 알 수 없고 프레임 탐색이 끝난 때를 알기 어렵던 `VideoPlayer`를 대신할 공통 API의 1단계. `OpenAsync`(StreamingAssets 기준 상대 경로, 열기 시간 제한·취소, 다시 열면 앞의 열기는 `false`), `Play`·`Pause`·`Stop`, 반복·배속·음량·음소거, `SeekAsync`·`SeekToFrameAsync`(그 프레임 그림이 텍스처에 올라온 뒤 끝남), `CurrentFrame`·`CurrentTime`(보이는 그림 기준), R3 `State`·`Events`(준비·첫 그림·끝남·반복·탐색·오류 등)를 제공함. 화면 출력은 `MovieRawImage`(RawImage), `MovieToMaterial`(머티리얼 텍스처 속성, 기본 `_BaseMap`), `MovieToRenderTexture`(새 그림이 올라올 때만(Unity 백엔드는 그 뒤 0.2초까지) RGBA RenderTexture로 복사). 디코딩은 내부 백엔드가 맡으며 지금은 Unity `VideoPlayer`(APIOnly) 백엔드만 있음. FFmpeg 네이티브 백엔드(WebM 알파·HAP 등)는 다음 버전에서 같은 API 아래 더할 예정이고 설계는 `docs/VIDEO_DESIGN.md`에 있음. 기존 `VideoManager`는 그대로 둠. 새 `MoviePlayerTests` 18건(60fps로 묶어 실행, 프레임 번호를 그려 넣은 시험 영상 `Tests/Runtime/Media~/frame_index_h264.mp4`로 보이는 그림과 `CurrentFrame` 일치, 열기만 했을 때 첫 그림, 멈춘 상태 탐색, 겹친 탐색, 탐색 중 `Stop`, 끝남 뒤 탐색·재생, 반복, 위아래 방향, 열기 취소·겹친 열기·취소된 토큰, 알림 안에서 다시 닫기, 한글·공백 경로 확인). 셸 스크립트가 Windows에서 CRLF로 바뀌지 않도록 `.gitattributes`에 `*.sh eol=lf`를 둠.

## [26.12.3-2] - 2026-12-03

### Added
- **`M` 키(커서 표시 토글)에 상태 표시 추가(`Runtime/Core/GameManagerBase.cs`):** 원격 제어 프로그램으로 보면 커서가 실제 화면과 다르게 그려질 수 있어, 키를 눌러 커서가 보이게 됐는지 숨겨졌는지 알기 어려웠음. 누를 때마다 화면 위쪽에 `Mouse cursor SHOWN`(초록)·`Mouse cursor HIDDEN`(빨강)을 2초 동안 보여 주고(`F` 키와 같은 `StatusMessageOverlay`), 같은 내용을 Information 로그로 남김. 표시용 오브젝트(`CursorStatusOverlay`)는 처음 누를 때 한 번 만들고 매니저가 파괴될 때 함께 지움. 테스트에서 부르도록 `ToggleCursorVisibility`를 `private`에서 `internal`로 바꿈. 새 `GameManagerCursorToggleTests` 2건.

## [26.12.3-1] - 2026-12-03

PC 예약 종료는 이제 패키지 밖의 원격 관리 프로그램(Huliac Remote)이 맡으므로, 패키지의 종료 스케줄러와 편집 도구를 모두 뺌.

### Removed
- **예약 종료 기능 제거(`Runtime/Core/ShutdownScheduler.cs`, `Runtime/Data/TemplateData.cs`, `Runtime/App/RootLifetimeScope.cs`, `Runtime/Utils/QuitReason.cs`):** `ShutdownSettings.json`을 읽어 정한 시각에 Windows `shutdown`을 예약하고 앱을 끄던 `ShutdownScheduler`와 그 설정 클래스(`ShutdownSetting`·`ShutdownDaySchedule`·`ShutdownDateOverride`), 종료 직전에 발행하던 `BeforeShutdownEvent`와 그 브로커 등록, 종료 사유 상수 `QuitReason.ShutdownScheduler`를 지움. 서버 종료 로그 `end (Shutdown Scheduler)`는 더 이상 나가지 않음(Windows 종료로 앱이 끝나면 다른 창 닫기와 같이 `end (Alt + F4)`). 이 상수를 쓰던 `QuitReasonTests` 2건은 일반 사유 문자열로 바꾸고 `ApiLogMessageTests`의 해당 확인 1줄은 뺌.
  - **Breaking:** 씬에 둔 `ShutdownScheduler` 컴포넌트는 Missing Script가 되므로 지울 것. `BeforeShutdownEvent`를 구독하거나 `QuitReason.ShutdownScheduler`·`ShutdownSetting`을 참조하던 코드는 컴파일 오류가 나므로 지울 것. `Assets/StreamingAssets/`의 `ShutdownSettings.json`·`ShutdownScheduleEditor.exe`·`ShutdownBackupGuard.ps1`은 더 이상 쓰지 않으니 지울 것. 작업 스케줄러 백업을 등록해 둔 현장 PC는 새 빌드를 넣기 전에 편집 도구의 **작업 스케줄러 삭제**(또는 작업 스케줄러에서 `shutdown-backup` 작업 삭제)로 백업을 지울 것. 남겨 두면 그 폴더에 시간표와 가드 스크립트가 있는 동안 Huliac Remote와 따로 정한 시각에 PC를 끄고, 파일을 지운 뒤에는 실패하는 작업으로 남음.
- **종료 스케줄 편집 도구 제거(`Tools~/ShutdownScheduleEditor/`, `Editor/ShutdownScheduleEditorBuilder.cs`):** `ShutdownSettings.json` 편집 프로그램과 작업 스케줄러 백업(가드 스크립트, `end_kill (Task Scheduler)` 로그), 그 프로그램을 게시하던 `Tools > Build Shutdown Scheduler Exe` 메뉴를 지움.

### Changed
- **Windows 빌드 메뉴를 다시 하나로 합침(`Editor/BuildMenu.cs`):** 지울 종료 스케줄러 파일이 없어져 `With / Without Shutdown Scheduler` 하위 메뉴를 없애고 26.11.26-1 이전처럼 `Build > Windows Build`를 누르면 바로 빌드함. `BuildInfo.txt`의 `종료 스케줄러:` 줄도 뺌. 편집기 메뉴라 자동 테스트는 추가하지 않음.
  - **Breaking:** 메뉴 경로 `Build/Windows Build/With Shutdown Scheduler`·`Build/Windows Build/Without Shutdown Scheduler`가 없어짐. `EditorApplication.ExecuteMenuItem`이나 Shortcut Manager에서 이 경로를 쓰던 프로젝트는 `Build/Windows Build`로 바꿀 것.

## [26.11.26-1] - 2026-11-26

### Added
- **종료 스케줄러를 뺀 Windows 빌드 추가(`Editor/BuildMenu.cs`):** 예약 종료를 쓰지 않는 PC에 보낼 빌드를 손으로 파일을 지우지 않고 만들 수 있게 함. `Build > Windows Build > Without Shutdown Scheduler`는 빌드에 성공한 뒤 결과물의 `<Product Name>_Data/StreamingAssets/`에서 `ShutdownSettings.json`, `ShutdownScheduleEditor.exe`, `ShutdownBackupGuard.ps1`, `ShutdownBackup.log`를 지우고(있는 것만, 읽기 전용 속성은 풀고 지움) 보관·복사를 이어서 함. 지우지 못하거나 데이터 폴더를 찾지 못하면 보관·복사를 하지 않음. 프로젝트의 원본 파일은 건드리지 않으며, 시간표가 없는 앱의 `ShutdownScheduler`는 경고만 남기고 동작하지 않음. 작업 스케줄러 백업을 등록해 둔 PC에 이 빌드를 넣을 때는 백업을 먼저 삭제할 것. 편집기 메뉴라 자동 테스트는 추가하지 않음.

### Changed
- **Windows 빌드 메뉴를 하위 메뉴 두 개로 나눔(`Editor/BuildMenu.cs`):** `Build > Windows Build`를 누르면 바로 빌드하던 것이 `With Shutdown Scheduler`(이전과 같은 빌드) / `Without Shutdown Scheduler` 중에서 고르게 됨. 보관한 `BuildInfo.txt`에 `종료 스케줄러: 포함`·`제외` 줄을 추가해 어느 빌드인지 남김.
  - **Breaking:** 메뉴 경로 `Build/Windows Build`가 없어짐. `EditorApplication.ExecuteMenuItem("Build/Windows Build")`로 빌드를 부르거나 Shortcut Manager에서 이 메뉴에 단축키를 걸어 둔 프로젝트는 `Build/Windows Build/With Shutdown Scheduler`(이전과 같은 빌드)로 바꿀 것.

## [26.11.24-1] - 2026-11-24

### Added
- **무음 배경 영상을 멈칫 없이 반복하는 `VideoManager.PlaySeamlessLoopAsync`·`StopSeamlessLoop` 추가(`Runtime/UI/VideoManager.cs`, `Runtime/UI/SeamlessVideoLoop.cs`, `Runtime/UI/SeamlessLoopTimer.cs`):** `VideoPlayer`의 반복(`isLooping`)은 끝에서 되감는 동안 마지막 프레임이 더 오래 보여(30fps mp4, 60Hz 빌드 실측에서 평소 2번 대신 매번 4번·67ms, 0번 프레임은 건너뜀) 반복할 때마다 멈칫했음. 같은 영상을 재생기 두 개로 번갈아 틀고, 쉬는 재생기를 첫 프레임에서 멈춰 두었다가 마지막 프레임이 한 프레임 길이만큼 보이면 `RawImage`의 텍스처를 바꿔 이어 재생함(같은 실측에서 마지막·첫 프레임 모두 매번 2번. H.264, B프레임, 오디오 트랙이 있는 mp4, VP8에서 확인. 4K는 창 없는 배치 모드로만 확인). 쉬는 재생기가 준비되지 않았으면 되감아 이어 재생하며 5초 뒤 다시 준비시키고, 보이는 두 번째 재생기에 오류가 나면 원래 재생기의 반복으로 이어 재생함. 길이를 알 수 없는 영상은 경고를 남기고 `isLooping`으로 재생함. 소리는 끄며 디코더와 RenderTexture가 하나씩 더 듦. 프로젝트에 복사해 쓰던 `SeamlessVideoLoop`는 지우고 이 API로 바꿀 수 있음(매 프레임 `Tick` 호출이 필요 없음). 새 `SeamlessVideoLoopTests` 15건(실제 영상 재생), `SeamlessLoopTimerTests` 6건.

### Changed
- **`VideoManager.PrepareAndPlayAsync`가 같은 `VideoPlayer`의 반복 재생을 먼저 멈춤(`Runtime/UI/VideoManager.cs`):** `PlaySeamlessLoopAsync`로 반복 중인 `VideoPlayer`에 일반 재생(`UIManager.SetVideo` 포함)을 시작하면 이전 영상과 번갈아 나오지 않게 함. 반복을 쓰지 않으면 동작은 그대로임.

## [26.11.19-1] - 2026-11-19

### Fixed
- **자동 재시작 감시가 다시 켠 앱이 키 입력을 받지 못하던 문제 수정(`Runtime/Core/WindowFocusRestorer.cs`):** 숨은 PowerShell(감시)이 켠 앱은 Windows가 앞으로 내보내지 않아, 화면에 보여도 한 번 클릭하기 전까지 키 입력(단축키·스캐너)이 다른 창으로 갔음. 이때 Unity는 포커스가 있다고 봐(`Application.isFocused` true) 포커스 복구가 시도하지 않았음. 1초마다 실제 포그라운드 창(`GetForegroundWindow`)이 이 앱의 창인지 확인해, 아니면 포커스를 잃은 것처럼 `focusRestoreDelay`초 뒤 되찾고, 돌아왔으면 대기를 끝냄. Unity가 포커스를 얻었다고 알려도 실제 포그라운드가 이 앱의 창이 아니면(복구 시도가 거부된 경우 등) 계속 기다려, 대기가 풀렸다 다시 시작되며 경고가 되풀이되지 않게 함. 보조 디스플레이 창(`Display.Activate`) 등 이 앱의 다른 창이 앞에 있으면 이 확인은 아무것도 하지 않고 예전처럼 Unity의 포커스 이벤트를 따름(그 창으로 키 입력이 가는지는 알 수 없기 때문). 막 켜진 창을 Windows가 활성화하기 전에 잘못 판단하지 않도록 첫 확인은 시작 1초 뒤에 하고, 항상 위는 시작할 때 바로 적용함. 항상 위 재확인과 같은 1초 주기로 돎. 포커스 복구를 `F`로 꺼 두면 확인하지 않음. Windows 빌드에서만 도는 코드라 테스트를 추가하지 않음.

### Changed
- **`F` 키 표시의 켜짐·꺼짐에 색을 입힘(`Runtime/Core/WindowFocusRestorer.cs`, `Runtime/Core/StatusMessageOverlay.cs`):** `ON`은 초록, `OFF`는 빨강, 감시 상태 줄의 `watching`·`starting`·`off`는 초록·노랑·빨강으로 그려 한눈에 구분되게 함. 표시 상자가 IMGUI 리치 텍스트(`<color>`)를 그리도록 `richText`를 켬. 로그에는 색 태그를 넣지 않음. `WindowFocusRestorerTests`에 1건 추가.

## [26.11.18-5] - 2026-11-18

### Changed
- **응답 없음 판정 시간의 키 이름을 `hangRestartSeconds`로 되돌림(`Runtime/Data/TemplateData.cs`, `Runtime/Core/AutoRestartPolicy.cs`, `Runtime/Core/AutoRestartWatchdog.cs`):** 26.11.18-4에서 바꾼 `autoRestartSeconds`는 감시 전체의 시간처럼 읽혀, 원래 뜻(창이 '응답 없음'으로 몇 초 이어지면 다시 켤지)이 드러나는 원래 이름으로 되돌림. 기본값 30초는 그대로이며, 예전 키를 읽던 처리와 경고는 필요 없어져 뺌. `AutoRestartPolicyTests`의 키 선택 테스트를 빼고 0으로 끄는 경우를 기본값 테스트에 넣음.
  - **Breaking:** 26.11.18-4에 맞춰 `autoRestartSeconds`를 적은 프로젝트는 `hangRestartSeconds`로 되돌릴 것(그대로 두면 무시되고 기본값 30초를 씀).

## [26.11.18-4] - 2026-11-18

### Changed
- **응답 없음 판정 시간의 키 이름을 `autoRestartSeconds`로 바꾸고 기본값을 30초로 줄임(`Runtime/Data/TemplateData.cs`, `Runtime/Core/AutoRestartPolicy.cs`, `Runtime/Core/AutoRestartWatchdog.cs`):** `Settings.json`의 `autoRestart.hangRestartSeconds`를 `autoRestart.autoRestartSeconds`로 바꿈. 생략했을 때의 기본값은 60초에서 30초로 줄여, 멈춘 앱을 더 빨리 다시 켬(Windows가 응답 없음으로 판정하는 5초를 더하면 약 35초). 새 키가 없으면 예전 키를 읽고 이름을 바꾸라는 경고를 남김. 이름만 바꾸면 예전 키로 감지를 꺼 둔(0) 현장이 조용히 30초 감지로 켜지기 때문. `AutoRestartPolicyTests`에 1건 추가.
  - **Breaking:** `hangRestartSeconds`를 적지 않은 프로젝트는 응답 없음 판정이 60초에서 30초로 빨라짐. 큰 씬·영상 로딩으로 30초 넘게 멈추는 앱은 `autoRestartSeconds`를 늘릴 것. `hangRestartSeconds`를 적은 프로젝트는 지금은 그 값으로 동작하지만 키 이름을 `autoRestartSeconds`로 바꿀 것.

## [26.11.18-3] - 2026-11-18

### Changed
- **`F` 키 표시의 각 줄이 한 줄로 보이게 함(`Runtime/Core/StatusMessageOverlay.cs`):** 상자 너비가 화면의 60%로 고정이라 포커스 복구 줄(특히 끌 때 "... OFF - press F to turn them back on")이 두세 줄로 접혔음. 상자 너비를 가장 긴 줄에 맞추고(화면 너비의 90%까지), 그래도 넘치면 글자를 비례해 줄여 포커스 줄과 감시 줄이 각각 한 줄로 보이게 함. 기본 크기의 60%(최소 16) 아래로는 줄이지 않고 그때는 줄을 바꿈. `WindowFocusRestorerTests`에 1건 추가.

## [26.11.18-2] - 2026-11-18

### Changed
- **`F` 키 표시에 자동 재시작 감시 상태 줄 추가(`Runtime/Core/WindowFocusRestorer.cs`, `Runtime/Core/AutoRestartWatchdog.cs`, `Runtime/Core/StatusMessageOverlay.cs`):** 토글할 때 화면 위쪽 둘째 줄과 로그에 감시 상태(`Watchdog: watching`·`starting`·`off`)와 감시가 무엇을 다시 켜는지를 적음(예: 끄면 "Watchdog: watching (still restarts after crash or hang)", 감시가 앱을 잡기 전 몇 초는 "Watchdog: starting (restarts apply once it is watching)", 감시가 없으면 "Watchdog: off (disabled, Editor or not running - see AutoRestart.log)"). 점검하려고 `F`로 꺼도 크래시·응답 없음 재시작은 남는다는 것을 알 수 있게 하기 위함. 응답 없음 감지를 끈 감시(`hangRestartSeconds` 0)면 hang을 빼고 적음. 감시가 다시 켠 앱은 그사이 바뀐 `Settings.json`이 아니라 지켜보는 감시의 값을 따르도록, 감시 스크립트가 판정 시간을 환경 변수로 넘김. 표시 상자 높이를 메시지 줄 수에 맞게 늘림(한 줄이면 예전과 같음). `WindowFocusRestorerTests`·`AutoRestartPolicyTests`에 1건씩 추가.

## [26.11.18-1] - 2026-11-18

현장에서 앱을 끄는 방법을 Alt+F4 하나로 모음. 숨은 종료 버튼을 없애고, 자동 재시작 감시가 Alt+F4로 끈 앱도 다시 켜며, 점검할 때는 `F` 키로 끈 뒤 Alt+F4로 끔. 서버 로그 문구도 누가 켜고 껐는지 구분되게 바꿈.

### Changed
- **Alt+F4로 끈 앱도 자동 재시작 감시가 다시 켬(`Runtime/Core/AutoRestartWatchdog.cs`, `Runtime/Utils/QuitReason.cs`, `Runtime/Network/ApiManagerBase.cs`):** 감시(`autoRestart.enabled`)가 지켜보는 동안 사유 없이 끝나는 종료(Alt+F4·창 닫기·작업 관리자 '작업 끝내기')를 새 종료 코드 76(`AltF4ExitCode`)으로 끝내, 감시가 `restartDelaySeconds`초 뒤 다시 켬(`RestartReason`은 "closed with Alt+F4 (exit code 76)"). Unity는 진행 중인 종료의 코드를 바꿀 수 없어, 감시가 지켜보기 시작하면 `Application.wantsToQuit` 처리기를 붙여 이 종료를 한 번 미뤘다가 76으로 다시 끝냄(`ApiManagerBase`가 있으면 그쪽이 종료 로그를 보낸 뒤 같은 코드로 끝냄). 점검할 때 `F` 키로 끄면 예전처럼 종료 코드 0으로 끝나 다시 켜지지 않음. `F` 키(`WindowFocusRestorer`·`TemplateInputActions`)가 없는 구성은 끌 방법이 없으므로 Alt+F4를 다시 켜지 않음. Windows 종료·로그오프 중이거나, Run In Background가 꺼진 채 포커스 없이 창을 닫으면(PlayerLoop가 멈춰 다시 끝낼 수 없음) 미루지 않고 다시 켜지 않음. 다시 켜는 코드로 끝낼 때는 앱 로그에 남겨, 다시 켜진 뒤에도 앞 실행의 로그에서 Alt+F4로 끈 것을 알 수 있음. `QuitReasonTests`에 1건, `AutoRestartPolicyTests`에 2건 추가.
  - **Breaking:** 프로젝트 코드가 `QuitReason.Set(사유)` 없이 `Application.Quit()`만 불러 앱을 끄면 Alt+F4로 보고 감시가 다시 켬. 일부러 끄는 코드는 `QuitReason.Set(사유)`를 먼저 부를 것.
  - **Breaking:** `QuitReason.User`를 `QuitReason.AltF4`(값 "Alt + F4")로 바꿈.
- **`F` 키(ToggleFocusRestore)가 Alt+F4 재시작도 함께 끄고 켬(`Runtime/Core/WindowFocusRestorer.cs`):** 앱 시작 시 켜져 있고, 끄면 포커스 복구·항상 위와 함께 Alt+F4 재시작도 꺼짐. 감시가 지켜보고 있거나 지켜보기 시작하는 중이면 화면 위쪽 표시와 로그에 함께 적음(예: "Focus restore, always on top and Alt+F4 restart OFF - press F to turn them back on"). 씬마다 스코프를 두는 구성에서 새 스코프가 옛 스코프보다 먼저 시작돼도 옛 스코프가 사라지며 Alt+F4 재시작을 끄지 않음. 새 `WindowFocusRestorerTests`에 4건(테스트 어셈블리에 VContainer 참조 추가).
- **서버 로그 문구 변경(`Runtime/Network/ApiManagerBase.cs`, `Tools~/ShutdownScheduleEditor/TaskSchedulerIntegration.cs`):** 같은 날 다시 켠 시작 로그를 사람이 켰는지 감시가 켰는지 나눠 `start (user restart)`·`start (auto restart)`로 보냄(감시가 켠 실행은 그날 처음이어도 `start (auto restart)`, 그날 처음 사람이 켜면 그대로 `start`). 종료 로그는 "by"를 빼고 `end (Alt + F4)`·`end (Shutdown Scheduler)`·`end ({TryRequestRestart의 reason})`로, 작업 스케줄러 백업은 `end_kill (Task Scheduler)`로 보냄. 새 `ApiLogMessageTests`에 2건.
  - **Breaking:** 서버에서 문구로 집계하던 곳은 새 문구로 바꿀 것(`start (restart)`, `end (by User)`, `end (by Shutdown Scheduler)`, `end_kill (by Task Scheduler)`는 더 오지 않음). 작업 스케줄러 문구는 예약 종료 편집 도구를 다시 빌드해 백업 작업을 다시 등록해야 현장 PC의 가드 스크립트에 반영됨.

### Removed
- **숨은 종료 버튼 `GameCloser`와 `Settings.json`의 `closeSetting` 제거(`Runtime/Utils/GameCloser.cs`·`CloseSettingResolver.cs`, `Runtime/Data/TemplateData.cs`, `Runtime/Prefabs/SystemCanvas.prefab`, `Runtime/App/RootLifetimeScope.cs`):** 앱은 `F` 키로 Alt+F4 재시작을 끈 뒤 Alt+F4로 끔. `SystemCanvas` 프리팹의 `GameClose` 자식을 지우고 `RootLifetimeScope`가 더는 등록하지 않음. `QuitReason.GameCloser` 상수와 `GameCloserTests`(23건)도 지움. `ConsecutiveClickCounter`는 운영자용 숨은 버튼에 쓰도록 남김.
  - **Breaking:** 씬·프리팹에 `GameCloser`를 직접 붙인 프로젝트는 Missing Script가 되므로 그 컴포넌트를 지울 것(`SystemCanvas` 프리팹을 그대로 쓰면 할 일 없음). `GameCloser`를 상속하거나 `QuitReason.GameCloser`·`CloseSetting`을 참조한 코드는 지울 것. `Settings.json`의 `closeSetting` 키는 무시되므로 지울 것.

## [26.11.10-5] - 2026-11-10

### Added
- **`TcpLineClient.ConnectionId` 추가(`Runtime/Network/TcpLineClient.cs`):** 접속될 때마다 1씩 늘어나는 번호(아직 접속한 적이 없으면 0)를 백그라운드에서 바로 바꿔 공개함. 접속 이벤트는 다음 프레임에 메인 스레드로 오므로, 메인 스레드가 오래 멈춘 사이 끊겼다가 다시 접속까지 끝나면 `IsConnected`만으로는 접속이 바뀐 것을 알 수 없었음. 버튼 입력처럼 이벤트보다 먼저 오는 호출에서 `IsConnected`와 이 번호를 함께 읽으면, 예전 접속을 기준으로 장치를 움직이는 명령을 새 접속에 보내기 전에 바뀐 접속을 처리할 수 있음. `IsConnected`가 true로 보이면 이 번호도 새 값으로 보이게 접속 표시 전에 올림. `TcpLineClientTests`에 테스트 1건 추가.

## [26.11.10-4] - 2026-11-10

### Added
- **랜 장치용 UDP 명령 클라이언트 `UdpCommandClient` 추가(`Runtime/Network/UdpCommandClient.cs`):** 랜으로 연결해 UDP로 명령을 받는 장치(아두이노 등)에 짧은 명령 문자열을 보내고, 장치가 같은 문자열을 보낸 쪽 IP·포트로 돌려주는지로 받았는지 확인함. `ReplyTimeoutMs`(기본 3000ms, 최소 100ms) 안에 돌아오지 않으면 `MaxSendAttempts`(기본 3, 첫 전송 포함)까지 다시 보내고, `SendAsync`가 받았으면 true·끝내 못 받으면 false를 돌려줌(기다리지 않고 Forget해도 끝까지 보냄). 명령은 넣은 순서대로 하나씩 응답을 확인하며 보내고(앞 명령의 응답이나 시간 초과 전에는 뒤 명령을 보내지 않음), 응답이 없는 명령 뒤에 다음 명령이 기다리면 다시 보내지 않고 넘어가 장치가 꺼진 동안 뒤 명령이 밀리지 않음(보내기 자체가 실패한 시도는 넘어가지 않고 다시 보냄). 응답은 앞뒤 공백을 빼고 비교해 줄 끝 문자가 붙은 명령도 알아보며, 같은 명령을 연달아 보내면 앞 명령의 늦은 응답을 뒤 명령의 응답으로 볼 수 있음(돌려주는 문자열만으로는 구별할 수 없음). 다시 보낸 뒤에 응답이 오면 장치가 같은 명령을 여러 번 받았을 수 있다고 경고하고, 보낸 명령과 받은 응답은 Information 로그로 남김. 장치가 먼저 보낸 패킷(버튼 입력 등)과 응답은 `OnDataReceived`로 발행하며, 메인 스레드에서 쓰면 메인 스레드에서 발행됨(받기가 처음 보낸 호출의 SynchronizationContext로 이어지므로 메인 스레드에서만 부름). 주소는 `SetTarget`으로 정하며 IP 주소만 받고(이름 풀이를 기다리지 않게) 잘못된 주소면 이전 주소를 유지함. 이미 넣은 명령은 넣을 때의 주소로 감. `Dispose` 때 진행 중이던 명령의 대기를 바로 끝내고, 차례를 기다리던 명령(종료 명령 등)을 응답을 기다리지 않고 한 번씩 보낸 뒤 닫음. 실제 현장 프로젝트의 UDP 아두이노 코드에서 장치 로직을 뺀 통신 부분을 일반화함. `UdpCommandClientTests`에 테스트 10건 추가(루프백 가짜 장치).
- **랜 장치용 TCP 줄 클라이언트 `TcpLineClient` 추가(`Runtime/Network/TcpLineClient.cs`):** TCP 서버로 동작하는 장치에 `Connect(host, port)`로 접속을 유지하며 줄 단위로 받고(`OnDataReceived`, "\r"·"\n" 모두 줄 끝, 빈 줄 제외, ASCII 밖 바이트는 '?', `MaxLineLength`(기본 256자)를 넘는 줄은 버리고 경고), `Send`로 문자열을 ASCII 그대로 보냄(줄 끝 문자를 붙이지 않음). 첫 접속이 실패하거나 끊기면 `ReconnectIntervalMs`(기본 1초, 최소 1초)에서 두 배씩 늘려 `ReconnectMaxIntervalMs`(기본 30초)에서 멈추는 간격으로 계속 다시 접속하고, 접속이 5초 넘게 유지된 뒤 끊겼을 때만 처음 간격으로 돌아옴(받자마자 끊는 장치에 1초마다 붙었다 끊기지 않게). 접속 대기는 `ConnectTimeoutMs`(기본 3초, 최소 0.5초). 랜선이 빠진 것은 TCP keepalive(2초 뒤 1초 간격, Windows는 10번 확인)로 약 12초 안에 알아챔. 접속 중에 `Connect`를 다시 부르면 이전 접속을 닫고 새 주소로 접속하며, 멈춘 이전 접속은 이벤트·줄을 더 발행하지 않음. 소켓은 백그라운드 작업이 다뤄 메인 스레드를 막지 않고, `OnConnected`·`OnDisconnected`·`OnDataReceived`는 메인 스레드에서 발행함(`ArduinoManager`와 같은 모양, 지금 상태는 `IsConnected`). 끊긴 동안 보낸 문자열은 보내지 않고 false를 돌려주며(경고는 다시 접속될 때까지 한 번만 남김), 끊길 때 아직 보내지 못한 문자열은 버려 다시 접속한 뒤 예전 명령으로 장치가 움직이지 않게 함. 실패 이유는 바뀔 때만, 다시 접속하면 몇 번 만에 얼마나 걸렸는지 남김. 실제 현장 프로젝트의 TCP 아두이노 코드에서 장치 로직을 뺀 통신 부분을 일반화함. `TcpLineClientTests`에 테스트 9건, 줄 나누기 `LineBufferTests`에 5건 추가(루프백 가짜 장치).

## [26.11.10-3] - 2026-11-10

### Added
- **`ArduinoManager.HandshakeTimeoutMs` 추가(`Runtime/Hardware/ArduinoManager.cs`):** 포트마다 핸드셰이크를 기다리는 시간(기본 `DefaultHandshakeTimeoutMs` 3000ms, 최소 500ms). 모든 포트를 동시에 확인하므로 스캔 한 번은 포트 수와 상관없이 보통 이 시간 안에 끝나고(열기가 막히는 포트가 있으면 최대 2초 더), 맞는 포트를 찾으면 그때 바로 끝남.

### Changed
- **`ArduinoManager`가 모든 포트를 동시에 확인함(`Runtime/Hardware/ArduinoManager.cs`):** 핸드셰이크 대기가 보드 부팅 때문에 3초로 길어져, 포트를 차례로 확인하면 응답 없는 포트(내장 COM, 블루투스 가상 포트 등)마다 3초씩 늦어졌음(아두이노 앞에 그런 포트가 4개면 시도마다 약 12초). 포트마다 확인 스레드를 띄워 동시에 열고, 맞는 포트가 나오면 바로 연결하며 나머지 포트는 닫음. 첫 연결과 자동 재연결 모두 포트 수와 상관없이 약 1.7초에 연결됨. 맞는 포트를 찾거나 취소되면 나머지 열린 포트가 닫힐 때까지(약 0.1초) 기다린 뒤 돌아와, 이어지는 스캔이 아직 닫히지 않은 포트와 다투지 않음. 열기(`Open`)가 오래 걸리는 포트(범위 밖 블루투스 포트 등)는 그때 기다리지 않아 연결·해제가 늦어지지 않으며, 그 포트는 열기가 끝나면 스스로 닫고 그때까지 다음 스캔이 건너뜀(재시도마다 멈춘 스레드가 쌓이지 않게). 맞는 포트가 없을 때도 핸드셰이크 대기에 2초를 더한 시간을 넘겨 기다리지 않음. 예전처럼 맞는 포트를 찾은 뒤 남은 포트를 열지 않는 대신 모든 포트를 한 번씩 열므로, 프로젝트 코드가 따로 쓰는 다른 아두이노가 아직 열려 있지 않으면 스캔 때 함께 리셋됨(이미 열려 있으면 접근 거부로 건너뜀). 핸드셰이크가 맞는 포트가 둘이면 포트 이름 순서가 아니라 먼저 응답한 포트에 연결함. 맞는 포트를 찾은 직후 오브젝트가 파괴되면 `ConnectAsync`가 예외 없이 끝나던 것도 다른 파괴 취소처럼 `OperationCanceledException`을 전달함.

### Fixed
- **`ArduinoManager`가 포트를 열 때 리셋되는 보드(Uno·Nano 계열)에 연결하지 못하던 문제 수정(`Runtime/Hardware/ArduinoManager.cs`):** 포트를 열면 DTR 때문에 보드가 리셋되고 부트로더를 거쳐 스케치가 첫 줄을 보내기까지 약 1.7초가 걸리는데(CH340 Uno 호환 보드에서 포트를 연 뒤 첫 줄까지 1655~1658ms, 3회 측정), 핸드셰이크를 0.5초만 기다려 다시 시도해도 매번 리셋 → 0.5초 → 포기를 되풀이하며 연결되지 않았음. 기다리는 시간을 늘리고(`HandshakeTimeoutMs`), 그 안에 들어온 줄을 차례로 확인해 리셋 직후의 깨진 첫 줄이나 다른 출력이 먼저 와도 핸드셰이크를 놓치지 않게 함. 줄은 한 바이트씩 읽어 직접 나누므로, Mono의 `ReadLine`처럼 기다림이 끊기는 순간 들어오던 줄의 앞부분을 버리지 않고 핸드셰이크 줄 뒤에 온 데이터는 연결 뒤 읽기 스레드가 받음. 대기가 길어진 만큼 수동 해제·파괴로 취소되면 0.1초 안에 스캔을 멈추고 포트를 닫음(해제한 뒤에도 포트를 점유하지 않게). 연결된 뒤 읽기 대기는 예전처럼 0.5초라 연결 해제 대기(0.6초)보다 먼저 끝남. 실제 장치(CH340 Uno 호환)로 확인함: 핸드셰이크를 계속 보내는 스케치와 부팅 때 한 번만 보내는 스케치 모두 약 1.7초 만에 연결, 수신·송신(에코), `RebootDeviceAsync` 뒤 수신, 수동 해제 뒤 재연결 안 됨, `ConnectAsync` 연속 호출, 연결 중 해제, 틀린 핸드셰이크의 실패 이유 로그. 시리얼 장치가 필요해 자동 테스트는 추가하지 않음.
- **`VideoManager`가 프로젝트가 연결한 RenderTexture까지 파괴하던 문제 수정(`Runtime/UI/VideoManager.cs`):** `WireRawImageAndRenderTexture`(`UIManager.SetVideo`가 부름)가 VideoPlayer에 이미 있던 `targetTexture`를 누가 만들었는지 보지 않고 `Release`·`Destroy`해, Inspector에서 RenderTexture 에셋을 연결해 둔 VideoPlayer에 쓰면 같은 에셋을 쓰는 다른 화면까지 깨졌음. 이 매니저가 그 VideoPlayer용으로 만든 텍스처만 해제하고, 프로젝트 텍스처나 다른 VideoPlayer가 아직 쓰는 텍스처는 연결만 새 텍스처로 바꿈(다른 VideoPlayer용 텍스처는 그쪽이 더 쓰지 않으면 `ReleaseOrphanedRenderTextures`가 회수함). `VideoManagerTests`에 테스트 2건 추가.
- **Reporter 로그 뷰어가 닫힌 동안에도 매 프레임 FPS 문자열을 만들던 것 수정(`Runtime/ThirdParty/LogViewer/Reporter/Reporter.cs`):** 화면을 닫아 둔 동안에도 `Update`마다 `fps.ToString`으로 프레임당 약 36바이트를 할당했음. 화면이 보일 때만 만들고(여는 프레임에도 최신 값을 그리도록 표시 처리 뒤에 둠), 닫힌 동안에는 로그가 들어올 때 그때의 FPS를 만들어 로그마다 기록되는 FPS 값은 예전과 같음. 외부에서 들여온 코드의 화면 표시라 테스트는 추가하지 않음.

## [26.11.10-2] - 2026-11-10

코딩 스킬(`unity-stack-scaffold`·`unity-network-protocol`) 기준으로 패키지 전체를 점검해 나온 결함과 규칙 위반을 고침. 동작이 바뀌지 않는 정리(필드 선언 순서, 빠진 summary 주석, 테스트 코드의 `GetComponent`·null 비교 방식)는 아래에 따로 적지 않음.

### Changed
- **`ApiManagerBase.ExecuteWithExternalApiLoggingAsync`가 로그 전송을 기다리지 않음(`Runtime/Network/ApiManagerBase.cs`):** "Call API" 로그 전송이 끝나야 실제 API를 불러, 로그 서버가 오류를 내면 실제 호출이 재시도(최대 10회, 3초 간격)만큼 약 27초 늦어지고 응답하지 않으면 무기한 멈췄음. 두 로그를 뒤에서 보내 API 호출과 결과 반환이 늦어지지 않게 하고, Return 로그는 Call 로그 전송이 끝난 뒤 보내 서버 로그의 순서를 지킴. 메서드가 돌아올 때 Return 로그는 아직 보내는 중일 수 있으며, 성공 Return 로그는 호출자가 곧바로 토큰을 취소해도 빠지지 않도록 파괴 토큰으로 보냄. README의 직접 호출 예시(방법 2)도 로그를 `Forget`으로 보내도록 바꿈. 에디터에서는 로그를 보내지 않아 자동 테스트는 추가하지 않음.
- **`ArduinoManager` 자동 재연결 간격을 늘려 가도록 바꿈(`Runtime/Hardware/ArduinoManager.cs`):** 끊긴 뒤 3초 고정 간격으로 끝없이 포트를 스캔했음. `AutoReconnectIntervalMs`(기본 3초)를 첫 간격으로 실패할 때마다 두 배로 늘려 새 속성 `AutoReconnectMaxIntervalMs`(기본 30초, 첫 간격이 더 크면 첫 간격)에서 멈추고, 다시 끊기면 첫 간격부터 시작함. 간격은 1초 아래로 내려가지 않으며(0 이하 설정으로 쉬지 않고 스캔하지 않게), `Time.timeScale`과 관계없이 실시간으로 기다림. 재연결 성공 로그에 몇 번 만에, 얼마나 걸려 연결됐는지 남김. 첫 연결(`ConnectAsync`)은 시도마다 남기던 정보 로그를 없애고, 모두 실패하면 마지막 스캔의 포트별 실패 이유(다른 프로그램이 점유, 핸드셰이크 없음, 다른 응답)를 경고에 함께 남김. `expectedHandshake`가 비어 있으면 스캔하지 않고 오류를 남김(예전에는 줄을 보내는 아무 포트에나 연결됐음). 수신 데이터 발행과 읽기 스레드 종료 대기 구간에 ProfilerMarker(`ArduinoManager.DispatchMessage`, `ArduinoManager.JoinReadThread`)를 넣음. `ArduinoManagerTests`에 테스트 2건 추가(간격 계산).
  - **Breaking:** `ConnectAsync`에 빈 `expectedHandshake`를 넘겨 아무 장치에나 연결하던 프로젝트는 장치가 보내는 핸드셰이크 문자열을 넘길 것.
- **`UIManager`가 새로 붙이는 표시용 Graphic의 `raycastTarget`을 끔(`Runtime/UI/UIManager.cs`):** `SetImage`·`SetText`·`SetTMPText`·`SetVideo`가 붙인 Image·Text·TextMeshProUGUI·RawImage가 기본값대로 `raycastTarget`이 켜져 있어, 입력을 받지 않는 이미지·글자가 아래 버튼의 클릭을 가로채고 터치마다 레이캐스트 검사 대상이 늘었음. 새로 붙일 때만 끄고(대상에 Button 등 Selectable이 있으면 켬), 버튼 배경 Image는 클릭을 받는 대상이라 켬. 이미 있던 컴포넌트의 값은 바꾸지 않되, `SetButton`이 Button을 새로 붙일 때는 그 오브젝트의 Graphic을 켜서 `SetImage` 뒤에 `SetButton`을 해도 클릭을 받음. 꺼진 오브젝트에 `SetTMPText`로 붙인 TextMeshProUGUI는 켜질 때 TMP가 TMP Settings 값으로 다시 덮어쓸 수 있음. 이미지 디코딩·압축 구간에 ProfilerMarker(`UIManager.CreateSprite`)를 넣음. `UIManagerTests`에 테스트 1건 추가.
  - **Breaking:** `Set*`로 만든 이미지·글자에 EventTrigger 등으로 클릭을 받던 프로젝트는 그 컴포넌트의 `raycastTarget`을 직접 켜거나 Button을 붙일 것.
- **`JsonLoader`가 대상 파일 교체를 짧게 재시도함(`Runtime/Utils/JsonLoader.cs`):** 저장할 때 임시 파일과 대상 파일을 바꾸는 순간 백신·파일 감시·동기화 도구가 대상 파일을 잠깐 열고 있으면 "바꿀 파일을 열 수 없습니다"로 저장이 실패했음(검증 프로젝트 테스트에서도 가끔 실패). 파일·폴더가 없는 경우를 뺀 입출력 오류와 접근 거부면 100ms 간격으로 최대 3번 시도함. 또 내용을 다 쓴 뒤 교체만 실패했는데 대상 파일이 없어졌으면(교체 도중 대상만 지워지는 Windows 오류) 임시 파일까지 지워 저장 내용을 모두 잃던 것을, 임시 파일을 대상 자리로 옮기고 옮기지 못하면 남겨 두도록 고침. 동기 `Load`도 내용이 비어 있으면 비동기 경로처럼 경고를 남김.
- **`ShutdownScheduler`가 확인 주기마다 문자열을 만들지 않음(`Runtime/Core/ShutdownScheduler.cs`):** 15초마다 요일 이름과 오늘 날짜 문자열(특정 날짜 설정이 있으면 출처 문자열까지)을 새로 만들었음. 요일은 미리 만든 표를 쓰고 날짜·출처 문자열은 날짜가 바뀔 때만 만듦(InvariantCulture라 그레고리력이 아닌 시스템 문화권에서도 설정 날짜와 맞음). 동작은 같음.

### Fixed
- **`SoundManager`가 BGM 페이드 중 다시 페이드·정지·재생하면 NullReferenceException이 나던 문제 수정(`Runtime/UI/SoundManager.cs`):** `CancelFadeRoutine`이 `Cancel()`을 부르면 트윈 Kill을 거쳐 페이드의 `finally`가 동기로 실행돼 필드를 비우는데, 이어서 같은 필드로 `Dispose()`를 불러 예외가 났음(`FadeOutBGM` 중 `PlayBGM`이면 새 BGM이 재생되지 않음). 필드를 먼저 지역 변수로 옮기고 비운 뒤 취소·해제함. 설정의 `sounds` 항목에 키가 없거나 중복되면 조용히 건너뛰던 것도 경고를 남김. `SoundManagerTests`에 테스트 1건 추가(이 환경에서 AudioSource가 재생되지 않으면 결론 없음).
- **`ArduinoManager`가 수동으로 끊은 직후 다시 연결되던 문제 수정(`Runtime/Hardware/ArduinoManager.cs`):** 자동 재연결이나 첫 연결(`ConnectAsync`)의 포트 스캔이 진행 중일 때 `Disconnect()`를 부르면, 이미 돌던 핸드셰이크가 성공해 다시 연결되고 `OnConnected`가 발행됐음. 수동 해제가 두 스캔을 모두 멈추고(첫 연결은 예외 없이 끝남, 파괴로 인한 취소만 예전처럼 `OperationCanceledException`), 스캔 결과를 반영하기 전에 취소 여부를 확인해 포트를 닫음. `ConnectAsync`를 연달아 부르면 앞선 호출을 멈추게 한 뒤 그 스캔이 포트를 닫고 끝날 때까지 기다렸다가 스캔하고(두 스캔이 같은 포트를 동시에 열다 접근 거부로 실패하던 것), 기다리는 사이 더 새 호출이 오면 스캔하지 않음. 자동 재연결이 도는 중에 `ConnectAsync`를 불러도 재연결 스캔과 같은 차례를 거쳐 두 스캔이 포트를 다투지 않게 했으며(재연결은 계속 돌아, 이 연결이 실패해도 장치가 돌아오면 다시 연결됨), 다른 경로로 이미 연결됐으면 남은 재시도를 돌며 실패 경고를 남기지 않음. 읽기 오류로 끊긴 순간 수동 해제가 겹치면 자동 재연결이 시작되던 것과, 재부팅을 기다리는 사이 끊기면 해제된 포트를 만져 "reboot failed" 경고가 나던 것도 고침. 첫 연결·재부팅 대기 중 오브젝트가 파괴될 때 파괴 토큰을 얻다가 예외가 날 수 있던 것도 시작할 때 한 번 얻어 두도록 고침.
- **`UIManager`가 같은 이름의 버튼에 처음 설정한 효과음을 계속 쓰던 문제 수정(`Runtime/UI/UIManager.cs`):** 클릭 콜백을 버튼 이름만으로 캐시해, 씬마다 같은 이름 버튼(예: "Back")의 효과음이 달라도 처음 효과음이 났음. 이름과 효과음 키가 모두 같을 때만 재사용함. 또 대상에 다른 Graphic이 이미 있으면 `AddComponent`가 null을 돌려줘 NullReferenceException이 나거나 조용히 건너뛰던 것(`SetImage`·`SetText`·`SetTMPText`·`SetVideo`, 버튼 배경)을 붙이지 않고 경고를 남기도록 고침. 설정의 `fonts` 항목에 키·주소가 없거나 키가 중복되면 경고를 남김. `UIManagerTests`에 테스트 2건 추가.
- **`ApiManagerBase` 이벤트 핸들러가 보내는 로그가 파괴 뒤에도 재시도를 이어 가던 것 수정(`Runtime/Network/ApiManagerBase.cs`):** idle·외부 API 이벤트로 보내는 로그에 파괴 토큰을 넘김.
- **설정을 읽지 못했을 때 조용히 넘어가던 곳에 로그를 남김(`Runtime/Core/InactivityTimer.cs`, `Runtime/Network/ApiRetryUtil.cs`):** `InactivityTimer`는 설정을 읽지 못하면 "useInactivityTimer is false"로 남기던 것을 읽지 못했다는 경고로 바꿈. `ApiRetryUtil`은 시도 횟수를 0 이하로 넘기면 로그 없이 실패하던 것을 최소 1번 보내도록 바꿈.

## [26.11.10-1] - 2026-11-10

### Added
- **자동 재시작 감시 상태와 재시작 이유를 읽는 공개 API, 재시작 요청 API 추가(`Runtime/Core/AutoRestartWatchdog.cs`, `Runtime/Core/AutoRestartPolicy.cs`):** 이번 실행이 감시가 다시 켠 것인지 알려면 프로젝트가 internal인 환경 변수 이름(`HULIACDEV_AUTORESTART_REASON`)을 복사해 읽어야 해서, 템플릿이 이름을 바꾸면 컴파일 오류 없이 재시작 반복 방지 같은 판단이 틀어졌음. 또 앱은 감시가 떠서 자기를 잡았는지 알 수 없어, 설정만 보고 0이 아닌 코드로 끝내면 감시 실행이 실패했거나 아직 앱 핸들을 열기 전(시작 직후 몇 초)일 때 앱이 꺼진 채 남았음. 정적 API `WasRestarted`·`RestartReason`(다시 켠 이유, 아니면 null), `IsWatching`(감시가 지금 앱을 지켜보는지. 감시 프로세스가 끝났으면 false), `WaitUntilWatchingAsync(token)`(감시를 띄울지와 지켜보기 시작했는지가 정해질 때까지 기다림), `TryRequestRestart(reason)`(지켜보고 있으면 종료 코드 `RestartRequestedExitCode`(75)로 끝내 다시 켜지게 하고 true, 지켜보지 않거나 다른 종료(숨은 종료 버튼·예약 종료·Alt+F4)가 이미 진행 중이면 끄지 않고 false)를 추가함. 감시 스크립트는 앱 핸들을 연 뒤 앱이 만들어 둔 이벤트(`Local\HuliacDev.AutoRestart.Ready.<앱 PID>`, 명령줄 인수 `-ReadyEventName`)에 신호를 주고, 앱은 그 신호를 받아야 지켜보는 것으로 봄(신호 대기는 스코프가 먼저 파기돼도 앱이 끝날 때까지 이어감). 다시 켜진 앱이 기존 감시를 찾을 때는 프로세스 이름 대신 감시가 사는 동안 열어 두는 이벤트(`Local\HuliacDev.AutoRestart.Alive.<감시 PID>`)로 확인하고 감시 핸들을 열어 두어, 감시가 끝난 뒤 PID가 다른 PowerShell에 재사용돼도 지켜보는 것으로 잘못 보지 않음. 종료 코드 75는 `AutoRestart.log`와 다시 켠 앱의 `RestartReason`에 "restart requested by the app (exit code 75)"로 남음. 다시 켜진 앱의 시작 경고 문구를 "ended abnormally"에서 "ended"로 바꿈(요청한 재시작도 같은 문구로 남기 때문). README "자동 재시작"에 "프로젝트 코드에서 쓰기"를 적음. `AutoRestartPolicyTests`에 테스트 6건 추가(이벤트 이름과 스크립트의 신호·신호 위치, 감시 생존 이벤트 이름 일치, 재시작 요청 코드와 스크립트 분기 일치, 빈 재시작 이유는 null, 다른 종료가 진행 중이면 요청을 받지 않음, 지켜보지 않으면 요청해도 끄지 않고 종료 사유·코드를 바꾸지 않음)하고 명령줄 인수 테스트에 `ReadyEventName`을 더함.
  - **Breaking:** 감시 스크립트 명령줄에 `-ReadyEventName`이 추가되고 `AutoRestartPolicy.BuildWatchdogArguments`(internal)의 매개변수가 바뀜. 감시 스크립트는 앱이 시작할 때마다 새로 쓰므로 소비 프로젝트가 고칠 것은 없음. 다만 이전 버전 감시가 떠 있는 채로(크래시 뒤 재시작 대기 중) 새 빌드로 바꾸면, 이전 감시가 다시 켠 새 앱이 생존 이벤트를 찾지 못해 감시를 하나 더 띄우므로, 빌드를 바꿀 때는 앱을 정상 종료(Alt+F4 등)해 감시를 끝낸 뒤 바꿀 것. 환경 변수 이름을 복사해 읽던 프로젝트는 `AutoRestartWatchdog.WasRestarted`·`RestartReason`으로 바꿀 것.

### Changed
- **`VideoManager.PrepareAndPlayAsync`가 재생을 시작했는지 돌려줌(`Runtime/UI/VideoManager.cs`):** 반환형이 `UniTask`라 호출부가 재생이 시작됐는지 알려면 `VideoPlayer.isPrepared`·`isPlaying`을 다시 확인해야 했고, 준비 중 오류와 준비 완료가 같은 프레임에 오면 재생하지 않았는데도 `isPrepared`가 true라 성공으로 볼 수 있었음. `UniTask<bool>`로 바꿔 재생을 시작했으면 true, 인자가 잘못됐거나 준비 중 오류·시간 초과(30초)·취소로 재생하지 않았으면 false를 돌려줌(실패 사유는 지금처럼 로그에 남음). 준비 완료와 취소가 같은 프레임에 오면 재생하지 않음. 준비 중에 VideoPlayer 오브젝트만 파괴되면 대기 루프가 파괴된 오브젝트의 `isPrepared`를 읽어 예외가 나던 것도 false를 돌려주도록 고침. `VideoManagerTests`에 테스트 3건 추가(잘못된 인자, 없는 영상 파일, 준비 중 파괴). 오류와 준비 완료가 같은 프레임에 오는 경우는 오류를 먼저 보는 순서로 막으며, 재현이 어려워 테스트로는 확인하지 않음.
  - **Breaking:** 이 메서드를 메서드 그룹으로 `Func<…, UniTask>` 대리자에 넘기던 코드는 컴파일되지 않으므로 람다로 감싸거나 `Func<…, UniTask<bool>>`로 바꿀 것. `await`·`.Forget()`·`UniTask` 변수에 담는 코드(암시적 변환)는 그대로 동작함.

### Fixed
- **`ApiManagerBase`가 종료 로그를 보낸 뒤 종료 코드를 0으로 바꾸던 문제 수정(`Runtime/Network/ApiManagerBase.cs`, `Runtime/Utils/QuitReason.cs`):** 종료 로그를 보내려고 `wantsToQuit`으로 종료를 미뤘다가 인수 없는 `Application.Quit()`으로 다시 끝내, `autoRestart`를 켠 빌드에서 0이 아닌 코드로 끝내도 감시가 일부러 끈 것으로 보고 다시 켜지 않았음. 그래서 앱이 스스로 다시 켜져야 할 때는 프로세스를 직접 끝내야 해서 종료 로그도 보내지 못했음. Unity는 처음 `Application.Quit(코드)`에 넘긴 값을 알려주지 않으므로 `QuitReason`에 종료 코드(`ExitCode`, 기본 0)와 `Set(reason, exitCode)`를 추가하고, `ApiManagerBase`가 `Application.Quit(QuitReason.ExitCode)`로 다시 끝내게 함. 사유만 적는 `Set(reason)`(숨은 종료 버튼·예약 종료)은 종료 코드를 0으로 되돌림. 종료가 진행 중인지 알려 주는 `IsQuitRequested`(`Set`을 불렀거나 `ApiManagerBase`가 종료를 미룬 뒤 true)와, 프로젝트가 직접 `wantsToQuit`에서 종료를 취소할 때 부르는 `Clear()`를 추가함(부르지 않으면 취소된 종료의 코드가 남아 이후 Alt+F4로 끌 때 그 코드로 끝남). 도메인 리로드를 끈 에디터에서도 이전 플레이의 값이 남지 않도록 플레이를 시작할 때 되돌림. 위의 `TryRequestRestart`가 이 경로를 씀. `ApiManagerBase`를 쓰는 프로젝트에서 `Application.Quit(코드)`만 부르면 이전처럼 0으로 끝나므로, 0이 아닌 코드로 끝내려면 먼저 `QuitReason.Set(사유, 코드)`를 부르거나 재시작이 목적이면 `TryRequestRestart`를 쓸 것. `QuitReasonTests`에 테스트 4건 추가.

## [26.11.4-3] - 2026-11-04

### Removed
- **WebGL 지원 코드 제거(`Runtime/Hardware/ArduinoManager.cs`, `Runtime/Utils/GameCloser.cs`, `Runtime/App/RootLifetimeScope.cs`):** 더 이상 WebGL로 빌드하지 않아 `ArduinoManager`의 WebGL 스텁, `GameCloser`의 WebGL 분기, 파일 로깅 조건의 `!UNITY_WEBGL`을 지우고 주석과 `JsonLoader` 로그의 WebGL 언급을 정리함. Windows·Android 빌드에서 컴파일되는 코드는 바뀌지 않고, Android도 쓰는 URL 경로 처리(`JsonLoader`·`UIManager`·`SoundManager`)는 그대로 둠. 동작이 바뀌지 않아 테스트는 추가하지 않고 기존 테스트로 확인함.
  - **Breaking:** WebGL 빌드는 더 이상 지원하지 않음. WebGL 빌드가 필요한 프로젝트는 이전 버전을 쓸 것.

## [26.11.4-2] - 2026-11-04

### Removed
- **쓰지 않는 `Settings.warningTime`·`Settings.fadeTime` 필드 제거(`Runtime/Data/TemplateData.cs`):** 경고 단계·전환 연출용으로 예약해 뒀지만 어느 코드도 읽지 않아 `Settings.json`에 적어도 효과가 없었음. README의 설정 예시·설명과 테스트의 임시 설정 JSON에서도 지움. 동작이 바뀌지 않아 테스트는 추가하지 않고 기존 테스트로 확인함.
  - **Breaking:** 코드에서 `settings.warningTime`·`settings.fadeTime`을 읽는 프로젝트는 컴파일되지 않으므로 그 참조를 지울 것. `Settings.json`에 남은 두 키는 무시되므로 동작에 영향이 없고, 함께 지워도 됨.

## [26.11.4-1] - 2026-11-04

### Changed
- **`targetFrameRate`가 0 이하(또는 생략)면 수직 동기화를 켜도록 바꿈(`Runtime/Core/GameManagerBase.cs`, `Runtime/Data/TemplateData.cs`):** 값을 지정하면 수직 동기화가 꺼져 영상처럼 화면 전체가 움직이는 장면에 찢어짐이 보일 수 있고, 0 이하면 아무것도 바꾸지 않아 활성 품질 레벨의 `vSyncCount`가 0일 때(기본 Performant) 수직 동기화도 프레임 제한도 없이 1000프레임 넘게 돌았음. 이제 0 이하면 `vSyncCount`를 1로 켜서 모니터 주사율을 따르고, 값을 지정했을 때의 동작(수직 동기화 끔, 해당 FPS로 제한)은 그대로임. `Settings.json`을 읽지 못해 쓰는 대체 설정도 값이 0이라 같은 동작을 함. 찢어짐을 없애려는 프로젝트는 `targetFrameRate`를 0으로 바꾸면 되고, 값을 그대로 둔 프로젝트는 바뀌지 않음. 적용할 때 수직 동기화가 켜졌는지 꺼졌는지 로그(`VSync on`/`VSync off`)로 남김. README 설명을 맞추고 테스트 4건을 추가함(`Tests/Runtime/GameManagerFrameRateTests.cs`).
  - **Breaking:** `targetFrameRate`를 0 이하로 두거나 생략한 프로젝트는 품질 레벨의 `vSyncCount`를 더 이상 따르지 않음. 코드에서 `Application.targetFrameRate`를 직접 넣는 프로젝트도 수직 동기화가 켜지면 그 값이 무시되므로 `Settings.json`의 `targetFrameRate`로 옮길 것. 프레임 무제한이나 `vSyncCount` 2 이상이 필요하면 `ApplyFrameRateSettings`를 override할 것.

## [26.11.3-5] - 2026-11-03

### Changed
- **Build 메뉴 이름과 빌드 중 창 문구를 영어로 바꿈(`Editor/BuildMenu.cs`, `Editor/BuildCopyPromptWindow.cs`, `Editor/BuildMenuPreferences.cs`):** 로그는 영어로 통일했지만 Build 메뉴 항목과 빌드·압축·복사 중에 뜨는 창은 한국어였음. 메뉴를 **Build > Windows Build**(이전 "Windows 빌드 후 보관")와 **Build > Setting**(이전 "설정...")으로 바꾸고, 켜진 씬이 없을 때·`Build/`를 비우지 못할 때·보관 폴더가 없을 때의 대화상자(Open Settings / Build Without Archiving / Cancel), 보관·압축·복사 진행 표시(Archiving Build, Compressing, Copying Build), 복사 확인 창(Copy Build, Don't ask again, Copy / Skip)을 영어로 바꿈. Preferences 화면(HuliacDev Build)과 `BuildInfo.txt` 항목 이름은 그대로 둠. README의 메뉴·버튼 이름을 맞춤. 에디터 UI라 테스트는 추가하지 않고, 검증 프로젝트에서 컴파일(오류 0), Build 메뉴 항목 두 개, 복사 확인 창의 영어 문구가 창 크기 안에 들어가는 것을 확인함.
  - **Breaking:** 메뉴 경로가 바뀌어 `EditorApplication.ExecuteMenuItem("Build/Windows 빌드 후 보관")`처럼 메뉴 경로로 부르던 자동화는 `"Build/Windows Build"`로 바꿀 것.

## [26.11.3-4] - 2026-11-03

### Changed
- **에디터·도구 로그를 영어로 통일(`Editor/BuildMenu.cs`, `Editor/PackageUpdater.cs`, `Editor/ShutdownScheduleEditorBuilder.cs`, `Runtime/ThirdParty/LogViewer/Reporter/Reporter.cs`, `Tools~/ShutdownScheduleEditor/TaskSchedulerIntegration.cs`):** 런타임 로그는 영어로 통일했지만, 에디터 메뉴의 콘솔 로그(`[BuildMenu]`, `[PackageUpdater]`, `[ShutdownScheduleEditorBuilder]`), Reporter에 덧붙인 경고 한 줄, 작업 스케줄러 백업 스크립트가 남기는 로그 파일 문구는 한국어로 남아 섞였음. 모두 영어로 바꿈(예: "All NuGet packages are up to date.", "Build finished: …"). 메뉴·대화상자·설정 화면 같은 UI 문구와 `BuildInfo.txt` 항목 이름(설치 기록에서 읽음)은 그대로 둠. 백업 스크립트 로그는 각 프로젝트에서 종료 스케줄 편집기를 다시 만들고(Tools > Build Shutdown Scheduler Exe) 작업 스케줄러를 갱신해야 바뀜. 콘솔 문구에 기대던 자동화가 있으면 새 문구로 맞출 것. 문구만 바뀌어 테스트는 추가하지 않고, 검증 프로젝트 컴파일(오류 0)과 종료 스케줄 편집기 빌드(오류·경고 0)를 확인함.

## [26.11.3-3] - 2026-11-03

### Fixed
- **`BuildMenu`가 빌드 중 다시 쓰인 파일까지 '커밋하지 않은 변경'으로 적던 문제 수정(`Editor/BuildMenu.cs`):** `BuildInfo.txt`의 git 커밋·브랜치·커밋하지 않은 변경을 보관할 때(빌드가 끝난 뒤) 읽어, 빌드 중 URP가 URP 에셋의 셰이더 필터 값(`m_Prefilter…`)을 다시 쓰면 모두 커밋하고 빌드해도 "있음"으로 적혔고, 이 기록을 보고 설치 태그를 붙이는 쪽이 매번 멈췄음. 빌드 전에 읽어 둔 값을 쓰도록 바꿔 빌드에 들어간 내용이 커밋돼 있었는지만 남기고, 항목 이름에 "빌드 전"을 붙임. 빌드가 다시 쓴 URP 에셋 값은 설정이 같으면 Development 여부와 관계없이 다음 빌드에서도 같으므로(검증 프로젝트에서 연속 빌드·Development 켬/끔으로 확인) 한 번 커밋하면 다시 생기지 않는다는 안내를 README에 적음. 에디터 메뉴라 자동 테스트는 추가하지 않고, 검증 프로젝트에서 git 상태 읽기와 `BuildInfo.txt` 내용(커밋하지 않은 변경 목록, 저장소가 아닐 때 "알 수 없음")을 확인함.

## [26.11.3-2] - 2026-11-03

### Added
- **에디터 Build 메뉴 `BuildMenu`와 설정 `BuildMenuPreferences`·`BuildCopyPromptWindow` 추가(`Editor/BuildMenu.cs`, `Editor/BuildMenuPreferences.cs`, `Editor/BuildCopyPromptWindow.cs`):** 현장용 빌드를 File > Build Settings에서 손으로 만들고, 버전 관리용 보관과 현장 PC로 옮길 복사를 따로 하고 있었음. **Build > Windows 빌드 후 보관**은 Build Settings의 씬 목록과 Development 설정으로 Windows 64비트 빌드를 프로젝트의 `Build/<Product Name>.exe`에 만들고, 성공하면 빌드 보관 폴더의 `<프로젝트 폴더 이름>/<YYMMDD>-<N>/`(N은 그날 몇 번째로 보관한 빌드, 빌드마다 새 폴더)에 zip(`<프로젝트 폴더 이름>_v<bundleVersion>.zip`, 임시 폴더에 만든 뒤 복사하고 실패해도 임시 파일을 지움)과 `BuildInfo.txt`(버전, 빌드 시각과 그날 몇 번째 빌드인지, git 브랜치·커밋, 커밋하지 않은 변경 여부)를 둠. 복사 폴더가 정해져 있고 그 폴더가 있으면(드라이브가 연결돼 있으면) '빌드 뒤 복사' 설정에 따라 묻거나 바로 `<복사 폴더>/<프로젝트 폴더 이름>/`에 빌드 폴더를 압축 없이 복사함(그 폴더를 비운 뒤 최신 빌드만 둠, 보관이 실패해도 복사함). 이전 빌드 파일이 섞이지 않게 빌드 전에 `Build/`를 비우고(실행 중이라 못 비우면 알리고 멈춤), `*_DoNotShip`·IL2CPP `*_ButDontShipItWithYourGame` 폴더는 zip과 복사에서 뺌. 묻는 창의 **다시 묻지 않음**을 체크하면 누른 버튼에 따라 '항상 복사'·'복사 안 함'이 되고, **Edit > Preferences > HuliacDev Build**(또는 **Build > 설정...**)에서 두 폴더와 '빌드 뒤 복사'(매번 묻기/항상 복사/복사 안 함)를 정함. 경로는 팀원·PC마다 달라 프로젝트가 아니라 EditorPrefs에 저장함(그 PC의 모든 프로젝트가 같이 씀). 보관 폴더가 정해지지 않았거나 찾을 수 없으면 빌드 전에 설정 열기 / 보관 없이 빌드 / 취소를 물음. 설치 태그는 붙이지 않음. README에 "에디터 메뉴"를 적음. 에디터 메뉴라 자동 테스트는 추가하지 않고 검증 프로젝트에서 직접 시험함(보관 zip 항목 수가 빌드 폴더와 같고 `_DoNotShip` 제외, 같은 날 두 번 빌드하면 -1·-2 폴더에 따로 보관, 복사 폴더가 없을 때 건너뜀, 다시 묻지 않음 → 항상 복사 저장과 묻지 않고 복사, 설정 화면에서 매번 묻기로 되돌림).

### Changed
- **`PackageUpdater`(Tools > Update Stack Packages)가 NuGet 패키지도 올림(`Editor/PackageUpdater.cs`, `Editor/HuliacDev.Template.Editor.asmdef`):** ZLogger·R3는 UPM 패키지가 Unity 연동 레이어이고 구현 DLL은 NuGet에 있는데, 메뉴가 UPM 쪽만 올려 `com.cysharp.zlogger` 2.6.0과 NuGet `ZLogger` 2.5.10처럼 짝이 어긋났음. UPM 업데이트 뒤 NuGetForUnity 창의 Updates 탭과 같은 기준(정식 버전 중 설치된 것보다 새 버전)으로 NuGet 패키지를 모두 올림. NuGetForUnity가 패키지를 다시 설치하며 의존성을 최소 버전으로 다시 깔아 먼저 올린 의존성이 내려가는 경우(예: ZLogger 2.6.0 설치 때 `System.IO.Hashing` 10.x → 8.0.0)가 있어, 최대 3번 올리고 마지막에 한 번 더 확인해, 그래도 남으면 경고를 남김. Editor asmdef가 `NuGetForUnity`를 참조하고 `versionDefines`로 `HULIACDEV_NUGETFORUNITY`를 정의해, NuGetForUnity가 없는 프로젝트는 NuGet 단계를 건너뜀. README의 검증 버전을 ZLogger 2.6.0(UPM·NuGet), `Microsoft.*`·`System.Text.Json`·`System.Threading.Channels` 10.0.14로 올림(검증 프로젝트에서 이 버전으로 PlayMode 151/151 통과).

### Fixed
- **`PackageUpdater`가 패키지를 하나씩 올려 한 번에 끝나지 않던 문제 수정(`Editor/PackageUpdater.cs`):** 패키지마다 `Client.Add`를 불러, 하나가 끝날 때마다 다시 해석·컴파일되면서 다음 요청이 "exclusive access" 오류로 실패하거나 도메인 리로드로 남은 순서가 사라져 메뉴를 여러 번 실행해야 했음. `Client.AddAndRemove` 한 번으로 모두 올리고, UPM 업데이트로 다시 컴파일되어 완료 콜백을 놓쳐도 `SessionState`에 남긴 표시로 리로드 뒤 NuGet 단계를 이어서 실행함. 검증 프로젝트에서 메뉴를 한 번 실행해 UPM(ZLogger 2.6.0 등)과 NuGet이 함께 올라가는 것을 확인함.

## [26.11.3-1] - 2026-11-03

### Added
- **비정상 종료 시 자동 재시작 `AutoRestartWatchdog` 추가(`Runtime/Core/AutoRestartWatchdog.cs`, `Runtime/Core/AutoRestartPolicy.cs`, `Runtime/Data/TemplateData.cs`, `Runtime/App/RootLifetimeScope.cs`):** 현장용 빌드가 크래시하거나 강제로 꺼지거나 '응답 없음'으로 멈추면 누가 다시 켤 때까지 화면이 비어 있었음. `Settings.json`에 `"autoRestart": { "enabled": true }`를 적으면 Windows 스탠드얼론 빌드에서 앱이 시작할 때 감시 스크립트(`persistentDataPath/AutoRestartWatchdog.ps1`, 이 클래스에 든 문자열을 매번 새로 씀)를 창 없는 PowerShell로 띄움. 감시 스크립트는 앱의 종료 코드로 구분해, 숨은 종료 버튼·예약 종료·Alt+F4·창 닫기처럼 `Application.Quit`으로 끝난 경우(0)는 다시 켜지 않고 함께 끝나고, 크래시(`0xC0000005` 등)·`taskkill /F` 같은 강제 종료(1)는 `restartDelaySeconds`(기본 5초, 최대 600초)초 뒤 같은 실행 파일과 인수로 다시 켬. 창이 Windows에 '응답 없음'으로 판정된 상태가 `hangRestartSeconds`(기본 60초, 0이면 끔, 최소 10초)초 이어지면 강제로 끄고 다시 켬. 앱이 60초 안에 끝나는 일이 이어지면 두 번째부터 간격을 두 배씩 늘리고(최대 10분, 크래시 덤프로 디스크가 차지 않게), Windows가 종료·로그오프 중이면 다시 켜지 않음. 다시 켠 앱도 같은 감시가 계속 지켜보며, 다시 켜진 앱은 환경 변수로 받은 이유를 시작 로그에 경고로 남기고 감시를 또 띄우지 않음. 감시의 시작·재시작·종료 시각과 이유는 로그 폴더의 `AutoRestart.log`에 남음. 키가 없거나 `Settings.json`을 읽지 못한 대체 설정이면 꺼져 있어 기존 동작과 같고, 에디터에서는 띄우지 않으며, `RootLifetimeScope.ConfigureAutoRestart`를 빈 본문으로 override하면 뺄 수 있음. README에 "자동 재시작"을 적음. `AutoRestartPolicyTests`에 테스트 5건 추가(판정 시간·대기 시간 기본값과 보정·상한, 명령줄 인수 이름·값과 스크립트 param 선언 일치, 환경 변수 이름 일치)하고 `AppSettingsProviderTests`의 대체 설정 테스트에 꺼짐 확인을 더함. 감시 스크립트 동작은 Windows 빌드에서 직접 시험함(`taskkill /F`·크래시·응답 없음은 다시 켜지고, 숨은 종료 버튼·예약 종료·창 닫기는 다시 켜지지 않음, 연속으로 일찍 끝날 때 5→10→20초로 늘어남). 작업 관리자의 '작업 끝내기'는 앱이 응답하면 창 닫기와 같은 종료 요청을 보내는 것으로 보여(같은 Windows API `EndTask`로 시험) 다시 켜지지 않으며, README에 적음.

## [26.10.30-1] - 2026-10-30

### Fixed
- **`ApiRetryUtil`·`ApiManagerBase`가 인터넷이 끊겨도 네트워크 어댑터만 연결돼 있으면 전송 전 확인을 통과하던 문제 수정(`Runtime/Network/ApiRetryUtil.cs`, `Runtime/Network/InternetConnectivity.cs`, `Runtime/Network/InternetAccessJudge.cs`, `Runtime/Network/ApiManagerBase.cs`):** 전송 전 확인이 `Application.internetReachability`만 봤는데, 이 값은 네트워크 어댑터가 연결돼 있는지만 알려 줘서 공유기에는 연결됐지만 인터넷이 끊긴 경우(작업 표시줄의 지구본 아이콘)에도 연결됨으로 나왔음. 그래서 인터넷이 없으면 보내지 않으려던 확인이 동작하지 않고, 시작·idle·외부 API 로그는 기본 재시도(10번, 3초 간격)를, 종료 로그는 3번 재시도를 다 돈 뒤에야 실패했음. Windows에서는 지구본 아이콘을 정하는 Windows의 판정(`iphlpapi.dll`의 `GetNetworkConnectivityHint`)을 함께 읽어, 연결 없음·로컬만·캡티브 포털이면 "Windows reports no internet access; skipping send" 경고를 남기고 재시도 없이 실패를 돌려줌. 네트워크 요청 없이 Windows가 가진 값을 읽기만 함. Windows가 아직 판정하지 못했거나(부팅 직후) 판정을 읽을 수 없으면(Windows 10 2004 이전, Windows가 아닌 환경. 읽지 못하면 경고를 한 번 남김) 막지 않고 이전처럼 어댑터만 봄. Windows 판정이 틀리는 망(외부 확인 주소를 막은 망, 같은 LAN 안 서버로만 보내는 현장)을 위해 `ApiManagerBase`의 시작 로그는 Windows 판정으로 거르지 않고 보내며, Windows가 "인터넷 연결됨"이라고 하지 않는 동안(인터넷 없음 또는 판정 전) 시작 로그가 성공하면 Windows가 "인터넷 연결됨"이라고 할 때까지 그 판정을 무시함(인터넷 없음 판정을 무시하기 시작할 때 경고를 남김. `apiUrl`로 보내는 로그가 아닌 요청의 성공은 근거로 쓰지 않음). 시작 로그가 실패했거나(시작할 때 어댑터가 연결되지 않았으면 재시도 없이 실패) 보정한 뒤 Windows가 "인터넷 연결됨"으로 판정해 보정이 풀린 다음 다시 막히면, idle·외부 API 로그 하나를 `InternetProbeIntervalSeconds`(기본 300초, `ApiManagerBase`에서 override 가능)마다 한 번 판정으로 거르지 않고 재시도 없이 보내 보고("sending this log once to check whether the server is reachable" 로그), 닿으면 같은 방식으로 보정함. 종료 로그는 종료를 늦추지 않도록 확인 전송에 쓰지 않으며, 보낼 로그가 없으면 확인하지 않음. 에디터·Development 빌드는 로그를 실제로 보내지 않으므로 보정되지 않음. `SendGetRequestWithRetryAsync`·`GetTextWithRetryAsync`에 Windows 판정을 건너뛰는 매개변수 `requireInternetAccess`(기본 true)를 추가하고, README에 "전송 전 인터넷 연결 확인"을 적음. `InternetAccessJudgeTests`에 테스트 11건 추가(어댑터 끊김, 인터넷 없음 판정, 판정 불가, 시작 로그 도달 후 판정 무시, 다시 인터넷 연결됨이면 판정 복귀, 인터넷 연결됨 판정 중의 도달, 판정 전 도달, 막혀 있지 않으면 확인 전송 안 함, 간격마다 확인 전송, 판정 무시 중·해제 뒤의 확인 전송, Windows 값 변환. 어댑터만 보던 예전 동작으로 바꾸면 6건, 확인 전송의 간격 확인을 없애면 1건, 막혀 있는지 확인을 없애면 2건이 실패함을 확인. Windows API 결과는 환경마다 달라 검증하지 않고, 시작 로그·확인 전송 경로는 에디터에서 전송을 건너뛰어 테스트하지 않음). `ApiRetryUtilTests`는 로컬 파일·루프백 주소만 쓰므로 `requireInternetAccess: false`로 불러 인터넷이 없는 PC에서도 돌게 함.
  - **Breaking:** 같은 LAN 안 서버처럼 인터넷 없이 닿는 서버에 `ApiRetryUtil`로 요청하는 프로젝트는, 인터넷이 없는 망에서 판정이 보정되지 않는 동안(`apiUrl`이 비어 있거나 에디터·Development 빌드면 계속, 시작 로그가 실패하면 확인 전송이 닿을 때까지) 요청이 나가지 않음. 그런 요청에는 `apiUrl` 여부와 관계없이 `requireInternetAccess: false`를 넘길 것. 시작 로그로 하는 판정 보정은 `ApiManagerBase`의 기본 `SendStartupLogAsync`에서만 동작하므로, 이 메서드를 override해 시작 로그를 직접 보내는 프로젝트는 확인 전송이 닿을 때까지 보정되지 않음.

### Changed
- **`NetworkStatusService`가 Windows의 인터넷 판정을 반영(`Runtime/Network/NetworkStatusService.cs`):** 연결 여부를 어댑터만으로 정해, 인터넷이 끊겨도 `IsConnected`가 true였고 `OnNetworkLost`가 발행되지 않았음. 이제 `ApiRetryUtil`과 같은 판정을 써서, 어댑터가 연결돼 있어도 Windows가 "인터넷 없음"으로 판정하면 `CurrentReachability`가 `NotReachable`, `IsConnected`가 false가 되고, 연결된 적이 있으면 `OnNetworkLost`를 발행함. 시작할 때 남기는 로그에 어댑터 값과 Windows 판정을 함께 적음(예: "Initial reachability: NotReachable (adapter: ReachableViaLocalAreaNetwork, Windows hint: NoInternet)". 판정을 읽지 못하면 그 이유를 Warning으로 적음). `NetworkStatusServiceTests`의 초기 상태 기대값을 같은 판정으로 바꿈.
  - **Breaking:** 인터넷 없이 같은 LAN 안 서버만 쓰는 현장에서는 시작 로그나 확인 전송으로 판정이 보정되기 전까지(`apiUrl`이 비어 있거나 에디터·Development 빌드면 계속) `IsConnected`가 false이고 `OnNetworkRestored`도 오지 않음. 그런 현장에서 `IsConnected`로 오프라인 화면을 띄우거나 요청을 막는 프로젝트는 LAN 연결 여부를 `Application.internetReachability`로 직접 볼 것.

## [26.10.19-1] - 2026-10-19

### Added
- **`SoundManager.PreloadAsync` 추가(`Runtime/UI/SoundManager.cs`):** 처음 트는 클립은 StreamingAssets에서 읽고 디코드한 뒤에야 재생되는데 미리 읽어 둘 방법이 없어, 나레이션 같은 긴 효과음을 화면 연출과 같은 순간에 시작하려 해도 앱을 켠 뒤 첫 재생은 읽는 시간만큼 늦었음. 지정한 키의 클립을 미리 읽어 캐시에 넣는 `PreloadAsync(string key, CancellationToken cancellationToken = default)`를 추가해, 이후 `PlaySFX`·`PlayBGM`이 읽기를 기다리지 않고 그 자리에서 재생되게 함. 클립이 캐시에 들어 있으면 true, 없는 키이거나 읽기에 실패하면 false를 반환함(원인은 이전과 같은 경고·오류 로그). `SoundManager`가 `Settings.json`의 사운드 목록을 읽기 전에 부르면 목록을 읽을 때까지 기다림(`GameManagerBase.OnSettingsLoaded`는 같은 설정을 기다리지만 `SoundManager`와 어느 쪽이 먼저 이어질지 정해져 있지 않음. `SoundManager` 오브젝트가 꺼져 있어 목록을 읽지 못하면 넘긴 토큰이 취소될 때까지 기다림). 같은 클립을 읽는 중이면 그 읽기를 함께 기다리며, 넘긴 토큰이 취소되면 `OperationCanceledException`을 던지되, 이미 시작한 읽기는 같은 클립을 기다리는 재생 요청과 공유되므로 멈추지 않고 캐시에 들어감(사운드 목록을 기다리던 중에 취소되면 읽기를 시작하지 않음). 미리 읽은 클립도 `ClearCache()`로 해제함. README에 사용 예시를 적음. `SoundManagerTests`에 테스트 3건 추가(미리 읽은 클립은 파일을 지워도 `PlaySFX`가 다시 읽지 않음. 재생 전에 캐시를 비우도록 테스트를 바꾸면 실패함을 확인. 읽지 못한 클립이면 false 반환. 기다리던 호출자가 취소하면 `OperationCanceledException`을 받고 이미 시작한 읽기는 캐시에 들어감. 읽기를 호출자 토큰으로 취소하도록 바꾸면 실패함을 확인. 사운드 목록을 기다리는 경로는 DI와 `Settings.json` 없이 재현할 수 없어 테스트하지 않음).

### Fixed
- **클립 로드 중에 `SoundManager.StopSFX`를 불러도 로드가 끝나면 효과음이 재생되던 문제 수정(`Runtime/UI/SoundManager.cs`):** 캐시에 없는 효과음은 읽기를 마친 뒤 재생되는데, BGM은 `_currentBGMKey`로 그 사이의 정지·교체를 확인하는 반면 효과음은 확인하지 않아 `StopSFX`로 정지한 뒤에 효과음이 뒤늦게 재생됐음. `StopSFX`를 부른 횟수를 세어, 읽기를 기다리는 사이 `StopSFX`가 불렸으면 그 전에 들어온 `PlaySFX` 요청은 재생하지 않고 Information 로그("SFX request stopped while loading; skipped")를 남김. 캐시에 있던 클립의 재생과 `PreloadAsync`의 읽기는 영향을 받지 않음. `SoundManagerTests`에 테스트 1건 추가(로드 중 `StopSFX` 뒤 재생을 건너뛰는지 확인. 수정을 되돌리면 실패함을 확인. 로드가 요청 직후 끝나 경합을 만들 수 없으면 결론 없음으로 처리).

## [26.10.16-1] - 2026-10-16

### Added
- **`WindowFocusRestorer`에 창을 항상 위로 두는 옵션 `alwaysOnTop` 추가(`Runtime/Core/WindowFocusRestorer.cs`, `Runtime/Data/TemplateData.cs`, `Runtime/Data/AppSettingsProvider.cs`):** 시작 프로그램 폴더 등으로 여러 프로그램을 함께 켜면 실행 순서와 창이 뜨는 순서가 보장되지 않아 나중에 뜬 다른 프로그램 창이 앱 화면을 가렸고, 포커스 복구는 `focusRestoreDelay`초 뒤에야 창을 되돌리며 포그라운드 잠금으로 거부되면 계속 가려질 수 있었음. `Settings.json`의 `alwaysOnTop`을 true로 적으면 `SetWindowPos(HWND_TOPMOST)`로 이 프로세스의 Unity 창(`Display.Activate`로 연 보조 디스플레이 창 포함)을 모두 항상 위로 두고, 나중에 열린 창이나 풀린 상태를 잡도록 1초마다 확인해 항상 위가 아닌 창만 다시 적용함(이미 항상 위인 다른 창과는 순서를 다투지 않음). 켜 두면 작업 관리자·오류 창도 가려지므로 `ToggleFocusRestore` 키(기본 `F`)가 포커스 복구와 항상 위를 함께 끄고 켜며, 이때 화면 표시는 "Focus restore and always on top ON/OFF"로 바뀜. 생략하면 false(끔)라 기존 동작과 같고, `Settings.json`을 읽지 못한 대체 설정에서도 꺼짐(대체 설정 오류 로그에 함께 적음). `TemplateInputActions`가 등록되지 않아 끄는 키를 쓸 수 없는 구성에서 켜면 시작할 때 경고를 남기고, 컨테이너가 파기되면 항상 위를 풂. 값은 앱을 시작할 때 한 번 읽으므로 바꾸면 다시 시작해야 함. Windows 스탠드얼론 빌드 전용이며 에디터에서는 적용하지 않음. `FocusRestoreScheduleTests`에 키 이름과 기본값을 확인하는 테스트 1건을 추가하고, `AppSettingsProviderTests`의 대체 설정 테스트에 꺼짐 확인을 더함(user32 호출 경로는 테스트하지 않음).

## [26.10.12-1] - 2026-10-12

### Added
- **`RootLifetimeScope.ConfigureProjectMessageBrokers` 추가(`Runtime/App/RootLifetimeScope.cs`):** `ConfigureMessagePipe`가 `RegisterMessagePipe()`로 받은 `options`를 파생 클래스에 넘기지 않아, 프로젝트 이벤트 브로커 하나를 더하려 해도 템플릿 등록 목록 전체를 복사해 override해야 했음(`RegisterMessagePipe()`는 한 번만 불러야 함). 템플릿이 브로커를 추가하면 복사본이 낡아, 새 이벤트를 구독하는 템플릿 컴포넌트가 컨테이너 빌드에서 해석에 실패했음. 템플릿 브로커를 모두 등록한 직후 `options`를 넘겨 호출하는 가상 메서드를 두고(기본 구현은 아무것도 등록하지 않음), README에 사용 예시를 적음. `ConfigureMessagePipe`를 override하지 않은 프로젝트의 동작은 같음. 이미 `ConfigureMessagePipe`를 복사해 override한 프로젝트는 프로젝트 브로커만 이 메서드로 옮기고 override를 지우면 템플릿 목록을 따라가게 됨. DI 등록 훅이라 테스트는 추가하지 않음.
- **`ApiRetryUtil.GetTextWithRetryAsync`에 시도별 제한 시간과 성공 로그 수준 추가(`Runtime/Network/ApiRetryUtil.cs`):** 요청에 시간 제한이 없어, 연결만 받고 응답하지 않는 서버에서는 호출자 토큰에 시간 제한이 없으면 무기한 기다렸음. 또 성공할 때마다 Information 로그를 남겨, 사용자 확인처럼 자주 부르는 API에서는 로그가 많아졌음. 매개변수 `attemptTimeoutSeconds`(기본 10초, `ApiRetryUtil.DefaultAttemptTimeoutSeconds`, 0 이하면 시간 제한 없음)를 추가해 시도마다 `UnityWebRequest.timeout`을 걸고, 시간이 지나면 그 시도를 실패로 보고 재시도함. 매개변수 `successLogLevel`(기본 `LogLevel.Information`)로 성공 로그 수준을 `Debug`나 `None`으로 낮출 수 있음(실패·재시도 로그는 그대로). `SendGetRequestWithRetryAsync`는 바뀌지 않음: 시작·종료 로그는 서버가 늦게 응답할 때 시간 초과로 재시도하면 같은 로그가 중복 기록될 수 있어 이전처럼 시간 제한 없이 보냄. `ApiRetryUtilTests`에 테스트 1건 추가(Accept를 부르지 않는 로컬 TcpListener로 응답 없는 서버를 흉내 내, 제한 시간 1초 뒤 실패를 반환함을 확인. 수정 전 코드에서는 5초 안에 끝나지 않아 실패함을 확인).
  - **Breaking:** `GetTextWithRetryAsync`를 부르는 기존 코드는 이제 시도 한 번이 10초를 넘기면 실패로 보고 재시도함. 응답에 10초 넘게 걸리는 API는 `attemptTimeoutSeconds`를 늘리거나 0으로 넘길 것.
- **`WindowFocusRestorer` 토글 시 화면에 상태 표시(`Runtime/Core/WindowFocusRestorer.cs`, `Runtime/Core/StatusMessageOverlay.cs`):** 포커스 복구를 `ToggleFocusRestore` 키로 끄고 켜도 로그에만 남아, 유지보수 뒤 꺼 둔 채 잊기 쉬웠음. 토글하면 화면 위쪽 가운데에 "Focus restore ON" 또는 "Focus restore OFF - press F to turn it back on"을 2초 동안 표시함(키 이름은 `ConfigureInputBindings`로 바꾼 바인딩을 따름). 표시는 새 내부 컴포넌트 `StatusMessageOverlay`가 IMGUI로 그려 씬·프리팹 배치가 필요 없고, Screen Space Overlay 캔버스보다 위에 그려지며, 표시 시간이 지나면 컴포넌트를 꺼 OnGUI 호출 비용이 남지 않음. 오버레이는 처음 토글할 때 만들고 서비스가 파기될 때 함께 파괴함. IMGUI 기본 글꼴로 그려 영문으로 표시함. 화면 표시라 테스트는 추가하지 않음.

### Fixed
- **Settings.json을 읽지 못하면 숨은 종료 버튼이 화면 가운데를 가리던 문제 수정(`Runtime/Prefabs/SystemCanvas.prefab`):** 대체 설정에는 `closeSetting`이 없어 `GameCloser`가 위치·투명도를 적용하지 않는데, 프리팹 기본값이 화면 가운데의 흰색 불투명 150x150 버튼이라 최상단 `SystemCanvas`(sortingOrder 30000)에 떠서 모든 화면의 가운데 터치를 가렸고, 관람객이 그 자리를 연타하면 앱이 꺼졌음(재현: `Settings.json` 끝에 쉼표를 넣고 빌드 실행). 프리팹의 `GameClose` 기본값을 README 예시와 같은 좌상단(앵커·피벗 (0,1))·투명(알파 0)으로 바꿈. 크기 150x150과 클릭 조건(3초 안에 10번)은 그대로이고, 투명해도 Raycast Target이 켜져 있어 누를 수 있음. `closeSetting`에 `position`·`imageAlpha`를 적은 프로젝트는 결과가 같음. `GameCloserTests`에 테스트 1건 추가(프리팹의 종료 버튼이 구석에 투명하게 놓여 있는지 확인. 수정 전 프리팹에서는 앵커 (0.5, 0.5)로 실패함을 확인).
  - **Breaking:** `closeSetting`의 `position`·`imageAlpha`를 적지 않고 프리팹 기본값(가운데, 흰색)에 기대던 프로젝트는 종료 버튼이 좌상단에 투명하게 놓임. 다른 위치가 필요하면 `closeSetting.position`에 적을 것. 씬에서 위치·색을 재정의한 `SystemCanvas` 인스턴스는 기존 값이 유지됨.
- **`JsonLoader.TryLoadAsync`/`LoadAsync`가 파일이 없을 때 취소를 확인하지 않던 문제 수정(`Runtime/Utils/JsonLoader.cs`):** 로컬 파일이 없으면 await 없이 `(false, new T())`를 돌려줘, 이미 취소된 토큰으로 호출해도 예외 없이 기본값이 와서 문서의 "취소되면 OperationCanceledException"과 달랐고, 파괴된 호출부가 기본값으로 초기화를 이어갈 수 있었음. 메서드를 시작할 때 `ThrowIfCancellationRequested()`로 확인해, 어느 경로로 끝나든 취소가 먼저 전달되게 함. 취소된 토큰이면 "JSON file not found" 경고도 남지 않음. `JsonLoaderTests`에 테스트 2건 추가(`TryLoadAsync`·`LoadAsync`로 없는 파일을 취소된 토큰으로 읽기. 둘 다 수정 전 코드에서 실패함을 확인).
- **`WindowFocusRestorer`를 꺼 둔 상태에서도 창을 되돌린다는 로그가 남던 문제 수정(`Runtime/Core/WindowFocusRestorer.cs`):** `ToggleFocusRestore`로 꺼 두면 시도하지 않는데도 포커스를 잃을 때 "Will bring the window back in Ns" 로그가 남아, 로그만 보고는 왜 창이 돌아오지 않는지 알 수 없었음. 꺼져 있으면 "Focus restore is off (ToggleFocusRestore key), so the window will not be brought back."을 남김. Windows 스탠드얼론 빌드 전용 경로라 테스트는 추가하지 않음.
- **`WindowFocusRestorer`가 응답 없는 창에 입력을 붙이지 않도록 수정(`Runtime/Core/WindowFocusRestorer.cs`):** 창을 앞으로 가져올 때 현재 포그라운드 창의 스레드에 `AttachThreadInput`으로 입력을 붙이는데, 두 스레드가 입력 상태를 공유하게 되어 그 창이 응답 없음(멈춤) 상태면 앱의 메인 스레드도 입력 처리에서 함께 멈출 수 있음(현장에서 재현하지는 못했고, 입력 공유의 동작에 근거한 예방 조치임). 붙이기 전에 `IsHungAppWindow`로 확인해 응답 없는 창이면 붙이지 않고 `BringWindowToTop`·`SetForegroundWindow`만 시도하며, 거부되면 다음 재시도 때 다시 확인함. user32 호출이라 테스트는 추가하지 않음.

## [26.10.10-2] - 2026-10-10

### Added
- **`JsonLoader.TryLoadAsync` 추가(`Runtime/Utils/JsonLoader.cs`):** `LoadAsync`는 파일이 없거나 형식이 잘못돼도(끝 쉼표 등) `new T()`를 돌려줘, 호출부가 '읽기 실패'와 '파일에 false·0이 적혀 있음'을 구별할 수 없었음. 읽기 결과를 `(bool isSuccess, T data)`로 돌려주는 `TryLoadAsync`(StreamingAssets 기본 오버로드 포함)를 추가해, 파일 없음·빈 파일·형식 오류·URL 요청 실패는 `isSuccess` false와 null이 아닌 `new T()`로, 정상 파일은 true와 읽은 값으로 반환함. 실패 원인 로그는 이전과 같음(파일 없음·요청 실패는 경고, 형식 오류는 오류). `LoadAsync`는 이제 `TryLoadAsync`의 값만 돌려주는 래퍼이며, 빈 파일(또는 `null`만 적힌 파일)이면 이전과 달리 "JSON file is empty" 경고를 남김(반환값은 같음). `JsonLoaderTests`에 테스트 4건 추가(정상 파일, 형식 오류, 파일 없음, 빈 파일).
- **연속 클릭 판정 클래스 `ConsecutiveClickCounter` 추가(`Runtime/Utils/ConsecutiveClickCounter.cs`, `Runtime/Utils/GameCloser.cs`):** `GameCloser`의 "첫 클릭부터 제한 시간 안에 N번 누르면 동작" 판정이 `OnClicked` 안에 묶여 있어, 같은 방식의 숨은 버튼(예: 운영자용 설정 화면 진입)을 만드는 프로젝트가 판정 로직을 다시 짜야 했음. 판정을 공개 순수 C# 클래스로 분리함. `RegisterClick(time, targetCount, timeWindow)`가 클릭을 기록하고 목표 횟수에 도달한 클릭에서 true를 반환하며, 시각은 호출부가 넘김(보통 `Time.unscaledTime`). 목표 횟수와 제한 시간은 호출할 때마다 넘겨 `Settings.json`으로 값이 바뀌어도 카운터와 어긋나지 않게 함. `GameCloser`는 이 클래스를 쓰도록 바꿨으며 동작은 같음(제한 시간이 지난 뒤의 클릭은 새 1회차, 정확히 제한 시간째 클릭은 인정, 목표에 도달한 다음 클릭은 1회차부터). `ConsecutiveClickCounterTests`에 테스트 5건 추가(목표 도달, 제한 시간 초과 시 새 1회차, 제한 시간 경계, 도달 후 다시 셈, 첫 클릭 시각 기록).
- **`ApiRetryUtil.GetTextWithRetryAsync` 추가(`Runtime/Network/ApiRetryUtil.cs`):** `SendGetRequestWithRetryAsync`는 성공 여부만 돌려주고 에디터·Development 빌드에서는 전송 자체를 건너뛰어, 응답 본문을 해석해야 하는 API(사용자 확인·진행도 조회 등)는 재시도·시간 초과 로직을 프로젝트에서 따로 구현해야 했고 개발 중 실제 서버로 확인할 방법도 없었음. 응답 본문을 `(bool isSuccess, string responseText)`로 돌려주는 메서드를 추가함(성공 시 본문, 네트워크 미연결이나 재시도 소진 시 `(false, null)`, 취소 시 `OperationCanceledException`). 재시도 간격·횟수·네트워크 미연결 판정은 기존 메서드와 같은 루프를 공유함. 기본값으로는 에디터·Development 빌드에서도 실제로 전송하며, 운영 서버에 기록이 남는 요청이면 `skipInEditorAndDevelopmentBuild: true`로 두 환경에서만 건너뜀. 기존 `SendGetRequestWithRetryAsync`의 동작은 바뀌지 않음. 재시도는 HTTP 4xx를 포함한 모든 실패에 적용되므로, '없는 사용자'를 404로 알리는 API는 재시도를 모두 소진한 뒤에 실패가 돌아옴(`maxAttemptCount`로 조정). `ApiRetryUtilTests`에 테스트 3건 추가(file:// URL로 서버 없이 검증: 에디터에서도 본문 반환, 건너뛰기 선택 시 미전송, 재시도 소진 시 실패. 네트워크 미연결로 판정되는 환경에서는 판정 불가로 표시).

### Changed
- **`JsonLoader.SaveAsync`/`Save`가 성공 여부를 반환(`Runtime/Utils/JsonLoader.cs`):** 쓰기 실패(읽기 전용 폴더, 권한 없음, 디스크 부족 등)를 로그로만 남겨, 설정 저장 결과를 화면에 보여 주려면 저장 직후 파일을 다시 읽어 비교해야 했음. `SaveAsync`는 `UniTask<bool>`, `Save`는 `bool`을 반환하도록 바꿈(성공 true, 실패 시 오류 로그와 false, URL 기반 StreamingAssets처럼 저장할 수 없는 경로도 false). `JsonLoaderTests`의 원격 경로 `Save` 테스트가 false 반환도 확인하도록 보강함.
  - **Breaking:** `await JsonLoader.SaveAsync(...)`, `JsonLoader.Save(...)`처럼 호출하는 기존 코드는 그대로 컴파일됨(`UniTask<bool>`은 `UniTask`로 암시적 변환됨). 메서드 그룹을 `Func<..., UniTask>`·`Action<...>` 같은 대리자에 직접 대입한 코드만 반환 형식을 맞춰야 함.

### Fixed
- **`Settings.json`을 읽지 못하면 비활동 복귀가 조용히 꺼지던 문제 수정(`Runtime/Data/AppSettingsProvider.cs`):** 파일이 없거나 형식이 잘못되면 `JsonLoader`가 `new Settings()`를 돌려줘 `useInactivityTimer=false`·`resetTime=0`·`sounds=null`이 되어, 비활동 복귀와 효과음이 꺼졌고 로그는 영어 경고 한 줄과 "Disabled (useInactivityTimer is false)"뿐이라 운영자가 일부러 끈 것과 구별되지 않았음. `TryLoadAsync`로 읽기 실패를 구분해, 실패하면 오류 로그("Failed to load Settings.json. Using fallback settings ...")를 남기고 비활동 타이머만 켠 대체 설정(`resetTime` = `AppSettingsProvider.FallbackResetTimeSeconds`, 90초)을 씀. 효과음·폰트·`closeSetting`은 파일 없이는 복구할 수 없어 대체 설정에서도 비어 있음. `ReloadAsync`도 같은 규칙을 따름. 파일을 읽었다면 `useInactivityTimer=false`가 그대로 적용됨. `AppSettingsProviderTests`에 테스트 2건 추가(읽기 실패 시 대체 설정, 읽기 성공 시 파일의 false 유지).
  - **Breaking:** `Settings.json`이 없거나 깨진 채로 운영하던 프로젝트는 이제 입력이 90초 없으면 `InactivityTimeoutEvent`가 발행됨. 비활동 복귀를 쓰지 않으려면 `Settings.json`을 올바르게 두고 `useInactivityTimer`를 false로 적을 것.
- **`JsonLoader`가 취소를 삼키던 문제 수정(`Runtime/Utils/JsonLoader.cs`):** `LoadAsync`가 `OperationCanceledException`도 잡아 `new T()`를 돌려줘, `GetCancellationTokenOnDestroy()` 토큰으로 로드하는 동안 씬을 다시 불러오면 파괴된 컴포넌트가 기본값으로 초기화를 이어가다 이미 해제된 R3 Subject·StateMachine에 접근해 `ObjectDisposedException`이 나고 null 경고가 연쇄로 남았음. `LoadAsync`·`TryLoadAsync`·`SaveAsync`가 취소되면 기본값을 돌려주거나 "저장 실패" 오류를 남기지 않고 `OperationCanceledException`을 다시 던지도록 함. 그 결과 `AppSettingsProvider`가 파기되면(진행 중이던 로드 취소) `GetAsync`를 기다리던 호출부에도 대체 설정 대신 취소가 전달됨. 템플릿 안의 호출부(`AppSettingsProvider`, `ShutdownScheduler`, `GetAsync`를 쓰는 매니저들)는 모두 이미 이 예외를 잡음. `JsonLoaderTests`에 테스트 2건 추가(`LoadAsync` 취소, `SaveAsync` 취소 시 기존 파일 유지).
  - **Breaking:** 취소된 토큰으로 `LoadAsync`·`SaveAsync`를 호출하는 프로젝트 코드는 `OperationCanceledException`을 받음. `async UniTaskVoid` 메서드에서는 UniTask가 이 예외를 무시하므로 메서드가 그 자리에서 끝나며(의도한 동작), `try`/`catch (Exception)`으로 감싼 곳은 취소를 오류로 기록하지 않도록 `catch (OperationCanceledException)`을 앞에 둘 것.
- **`JsonLoader.SaveAsync`/`Save` 도중 끊기면 파일이 비거나 잘리던 문제 수정(`Runtime/Utils/JsonLoader.cs`):** 대상 파일을 바로 덮어써(`WriteAllTextAsync`) 저장 도중 전원이 꺼지거나 디스크가 가득 차면 파일이 비거나 잘린 채 남고, 다음 실행부터 기본값으로 읽혔음(예: 관리자 비밀번호가 조용히 기본값으로 돌아감). 같은 폴더의 임시 파일(`<파일 이름>.json.tmp`)에 먼저 쓰고 `Flush(true)`로 디스크까지 반영한 뒤, 대상 파일이 있으면 `File.Replace`로 한 번에 바꾸고 없으면 이름만 바꾸도록 함. 쓰기·교체에 실패하거나 취소되면 임시 파일을 지우고 기존 파일은 그대로 둠. Unity는 `.tmp` 파일을 임포트하지 않으므로 에디터의 StreamingAssets에 잠시 생겨도 `.meta`가 만들어지지 않음. 인코딩은 이전과 같은 BOM 없는 UTF-8. `JsonLoaderTests`에 테스트 3건 추가(`SaveAsync` 성공 시 임시 파일 미잔류, `SaveAsync`·`Save` 쓰기 실패 시 기존 파일 유지).
- **패키지를 받을 때마다 Reporter 빈 폴더 경고가 나던 문제 수정(`Runtime/ThirdParty/LogViewer/Reporter/Test.meta`):** 빈 `Test` 폴더의 `.meta`만 있고 git에는 빈 폴더가 남지 않아, git URL로 패키지를 받는 프로젝트가 새 커밋을 받거나 PackageCache를 지울 때마다 ".meta exists but its folder ... can't be found, and has been created" 경고가 남았음. 쓰지 않는 빈 폴더라 `.meta`를 삭제함.

## [26.10.10-1] - 2026-10-10

### Added
- **창 포커스 복구 서비스 `WindowFocusRestorer` 추가(`Runtime/Core/WindowFocusRestorer.cs`, `Runtime/Core/FocusRestoreSchedule.cs`, `Runtime/App/RootLifetimeScope.cs`):** 전체 화면으로 켜 둔 앱이 알림·업데이트 창·다른 프로그램에 포커스를 빼앗기면, Windows가 키보드 입력을 포커스가 있는 창에만 보내 키보드형 USB 바코드·QR 스캐너 입력이 누가 화면을 터치할 때까지 끊겼음(Input System의 Background Behavior로는 키보드 장치의 백그라운드 입력을 받을 수 없음). 앱이 포커스를 잃으면(`Application.focusChanged`) 설정한 시간 뒤 앱 창을 다시 앞으로 가져오고, 포커스가 돌아올 때까지 일정 간격으로 다시 시도함. Windows 포그라운드 잠금 때문에 `SetForegroundWindow`만으로는 거부되는 경우가 많아, 현재 포그라운드 창의 스레드에 `AttachThreadInput`으로 입력을 잠시 붙인 채 `BringWindowToTop`·`SetForegroundWindow`를 호출하고 바로 분리함(최소화된 경우에만 `ShowWindow(SW_RESTORE)`). 창 핸들은 포커스가 있을 때 `GetActiveWindow`로 기억하고, 한 번도 포커스를 얻지 못한 채 시작된 경우에는 이 프로세스의 Unity 플레이어 창(`UnityWndClass`)을 프로세스 ID로 찾음. 실패하면 포커스를 잃을 때마다 처음 한 번만 경고를 남김. Windows 스탠드얼론 빌드에서만 동작하고(`UNITY_STANDALONE_WIN && !UNITY_EDITOR`), 앱 종료 중에는 시도하지 않음. `RootLifetimeScope.ConfigureWindowFocus`가 엔트리포인트로 자동 등록하므로 씬 배치나 등록 코드는 필요 없음. 시작 시 켜져 있고, 운영자가 유지보수 중 다른 프로그램을 쓸 수 있도록 새 입력 액션 `System/ToggleFocusRestore`(기본 `F` 키)로 끄고 켬(앱을 다시 시작하면 켜진 상태). `Settings.json`에는 타이밍만 둠: `focusRestoreDelay`(첫 시도까지 대기, 초)와 `focusRestoreRetryInterval`(재시도 간격, 초), 0 이하·생략 시 기본값 3초, 1초 미만 양수는 1초로 올림. user32 호출은 테스트할 수 없어 '언제 다시 시도할지' 판단을 순수 클래스 `FocusRestoreSchedule`로 분리하고 `FocusRestoreScheduleTests`에 테스트 9건 추가(포커스 이탈 전 미시도, 대기 시간 뒤 첫 시도, 재시도 간격, 포커스 복귀 시 중단, 중복 이탈 기록, 재이탈 시 초기화, 실패 보고 1회, 설정 값 보정, Settings.json 키). Run In Background가 꺼져 있으면 포커스를 잃은 동안 플레이어가 멈춰 동작할 수 없으므로 시작 시 경고함.
  - **Breaking:** Windows 스탠드얼론 빌드에서는 업데이트만으로 이 기능이 켜짐. 다른 창이 앞에 뜨면 3초 뒤 앱이 다시 앞으로 오므로, 유지보수 중에는 `F`로 끌 것. 기능을 아예 쓰지 않으려면 `RootLifetimeScope` 파생 클래스에서 `ConfigureWindowFocus`를 빈 본문으로 override할 것.
  - **Breaking:** `F` 키가 포커스 복구 토글에 쓰이므로, 프로젝트가 `F` 키를 다른 용도로 쓰거나 키보드형 스캐너로 대문자 `F`가 든 값을 읽으면 포커스 복구가 꺼지거나 켜짐. 아래 `ConfigureInputBindings`로 다른 키나 Ctrl+F 같은 조합으로 바꿀 것(스캐너는 Ctrl을 보내지 않음).
- **`RootLifetimeScope.ConfigureInputBindings` 추가(`Runtime/App/RootLifetimeScope.cs`):** 기본 단축키(`System` 맵의 ToggleDebug `D`·ToggleInspector `I`·ToggleMouse `M`·ToggleFocusRestore `F`)를 패키지 파일을 고치지 않고 프로젝트에서 바꿀 수 있도록, 컨테이너가 `TemplateInputActions`를 만든 직후 어떤 소비자가 받아 켜기 전에 호출하는 가상 메서드를 둠(기본 구현은 아무것도 바꾸지 않음). README에 단일 키 교체(`ApplyBindingOverride`)와 Ctrl+F 조합 교체 예시를 적음. `TemplateInputBindingTests`에 테스트 2건 추가(기본 `F` 바인딩, Ctrl+F로 바꾼 뒤 `F` 단독 입력에는 실행되지 않음).

### Fixed
- **Reporter 로그 뷰어가 앱 실행 내내 메모리를 늘리던 문제 수정(`Runtime/ThirdParty/LogViewer/Reporter/Reporter.cs`):** `AddLog`가 로그 문장·스택 문자열을 `cachedString` 사전에 넣는데, 로그 용량이 `maxSize`(기본 20MB)를 넘거나 지우기를 누를 때 부르는 `Clear()`는 이 사전을 비우지 않았음. `RootLifetimeScope`의 Unity 콘솔 로그가 줄마다 시각 접두사를 붙여 거의 모든 줄이 새 키가 되므로, 로그를 많이 남기는 앱에서는 용량 계산(`logsMemUsage`)이 0으로 돌아간 뒤에도 사전이 계속 커지고 크기를 늘릴 때마다 큰 배열을 다시 할당했음. `Clear()`에서 `cachedString`도 비우도록 함(사전 용량은 유지되어 다음 주기에 다시 늘리지 않음). `logsMemUsage`는 새 문자열을 캐시 몫과 로그 몫으로 두 번 더하고 객체 오버헤드는 빼는 근사치지만, 이제 합산한 메모리를 `Clear()`가 모두 해제하므로 상한 역할은 맞게 됨. 나머지 컬렉션(`logs`·`collapsedLogs`·`currentLog`·`logsDic`·`samples`)은 `Clear()`에서 비워지고, `threadedLogs`는 매 프레임 비워짐. 회귀 테스트는 추가하지 않음: `cachedString`·`AddLog`·`Clear`가 모두 private이고 사전 크기를 드러내는 공개 동작이 없으며, `GC.GetTotalMemory` 측정은 결과가 흔들려 회귀를 잡지 못하고, 외부 코드에 테스트용 API를 넣거나 새 리플렉션을 쓰는 것은 저장소 규칙에 어긋나기 때문.

## [26.10.9-1] - 2026-10-09

### Fixed
- **`VideoManager.WireRawImageAndRenderTexture` 영상용 RenderTexture의 불필요한 깊이 버퍼 제거(`Runtime/UI`):** 영상 텍스처를 24비트 깊이 버퍼와 함께 만들었는데, `VideoPlayer`는 디코딩한 프레임을 `targetTexture`에 복사만 하고 `RawImage`는 색만 샘플링해 깊이 테스트가 일어나지 않으므로 깊이 버퍼는 VRAM만 차지했음(1920x1080 기준 장당 약 8MB 이상, 영상 레이어를 여러 장 쓰는 화면에서는 수십 MB. 확인한 에디터 환경에서는 24비트 요청이 32비트 깊이로 잡혔음). 깊이 0으로 만들도록 바꿈. `UIManager.SetVideo`를 포함해 템플릿 안에서는 이 텍스처를 깊이가 필요한 용도로 쓰지 않으므로 영상 표시 결과는 같음. `VideoManagerTests`에 테스트 1건 추가(깊이 24에서 실패하고 0에서 통과함을 확인).
  - **Breaking:** 반환된 `RenderTexture`를 카메라 렌더 타깃(`Camera.targetTexture`) 등 깊이 버퍼가 필요한 용도로 함께 쓰던 프로젝트는 깊이 테스트에 기대던 렌더링 결과가 달라질 수 있으므로, 그 용도에는 깊이를 지정한 `RenderTexture`를 따로 만들어 써야 함.

## [26.9.25-3] - 2026-09-25

### Fixed
- **`InactivityTimerTests`가 실제 입력에 따라 간헐적으로 실패하던 문제 수정(`Tests/Runtime`):** `InactivityTimer`는 `InputSystem.onEvent`로 모든 장치의 입력을 받아 타이머를 초기화하는데, 테스트가 실제 입력 환경에서 돌아 실행 중 마우스·키보드 입력이 들어오면 타이머가 초기화되어 결과가 흔들렸음(예: 타임아웃 뒤 입력으로 이벤트가 다시 발동해 '재입력 없이 다시 발동함' 실패). Input System의 `InputTestFixture`를 상속해 실제 장치 입력을 차단한 가상 입력 환경에서 실행하도록 바꿈(상속하므로 테스트 준비가 실패해도 픽스처 정리가 실행되어 Input System이 가상 환경에 남지 않음). 준비 단계에서 가상 환경에 실제 장치가 없는지 확인해 격리가 깨지면 바로 드러나게 하고, 발동 지연을 검증하는 테스트의 타이밍 여유를 약 70ms에서 0.4초로 늘려 에디터 부하에도 흔들리지 않게 함. 테스트 어셈블리에 `Unity.InputSystem`·`Unity.InputSystem.TestFramework` 참조를 추가했으므로, 템플릿 테스트를 돌리는 프로젝트에는 Input System 테스트 픽스처 어셈블리가 필요함(Input System 1.19.0에서 확인). 이전에는 실제 입력 때문에 검증할 수 없던 '입력이 들어오면 발동이 늦춰진다'를 가상 키보드로 검증하는 테스트 1건을 추가함(입력 구독을 빼면 실패함을 확인). 런타임 동작 변화는 없음.

## [26.9.25-2] - 2026-09-25

### Fixed
- **`GameCloser` closeSetting의 일부 필드만 빼면 그 필드가 0으로 덮어써지던 문제 수정(`Runtime/Utils`, `Runtime/Data/TemplateData.cs`):** 26.9.25-1은 `numToClose`가 양수면 `closeSetting` 전체를 적용해, JSON에서 `resetClickTime`·`imageAlpha`·`position` 중 일부만 빼면 그 필드가 0으로 인스펙터 기본값을 덮어썼음(26.9.25-1 항목에 적은 한계). `JsonUtility`가 JSON에 없는 필드(중첩 객체 키가 통째로 없는 경우 포함)에 필드 초기값을 남긴다는 점을 테스트로 확인하고, `CloseSetting`의 초기값을 "미지정" 표시값(`resetClickTime = -1`, `imageAlpha = -1`, `position = (-1, -1)`)으로 둠. 이제 JSON에 적은 필드만 적용하고 빠진 필드는 인스펙터 기본값을 유지함. 표시값은 정상 값과 겹치지 않게 골라, 투명도 0(숨은 버튼)과 위치 (0,0)(좌하단)은 그대로 적용됨. `numToClose`가 없거나 0 이하이면 이전처럼 설정 전체를 무시하고 경고를 남기며, 모든 필드를 올바르게 적은 기존 설정 파일은 결과가 같음. `GameCloserTests`에 테스트 5건 추가(JsonUtility 초기값 유지 동작, 키 누락, null, `numToClose`만 지정, 0을 포함한 전체 지정).
  - **Breaking:** JSON에서 `imageAlpha`·`position`·`resetClickTime`을 빼 두고 0으로 적용되는 것(예: 투명도 0으로 버튼 숨기기, 좌하단 배치)에 기대던 프로젝트는 이제 인스펙터 값이 쓰이므로, 해당 필드를 JSON에 명시해야 함. 명시했더라도 잘못된 값(아래 경고 항목)은 이제 적용되지 않음(예: 이전에는 `imageAlpha` 1.5가 그대로 들어갔음). 코드에서 `new CloseSetting()`을 만들어 직렬화하면 표시값(-1)이 기록됨.
- **`GameCloser` 설정 실수를 조용히 넘기던 문제 수정(`Runtime/Utils`):** `resetClickTime` 0 이하, `imageAlpha`·`position`의 0~1 범위 이탈, `position`의 한 성분만 지정한 경우를 필드별로 적용하지 않고 원인을 경고로 남기도록 함. 또 위치·투명도를 적용할 `RectTransform`·`Image`가 없으면 경고하고, 적용 로그에는 실제로 JSON 값이 적용됐는지(`PositionFromJson`/`AlphaFromJson`)를 남기도록 함(이전에는 컴포넌트가 없어 적용되지 않아도 적용된 값처럼 기록됐음). `resetClickTime`은 최소 1초로 제한해, 0보다 크고 1초보다 짧은 값은 1초로 올려 적용하고 경고함(0.003처럼 잘못 적으면 사람이 제시간에 누를 수 없어 현장에서 앱을 끌 방법이 사라짐). 또 최종 적용된 클릭 횟수가 3회 미만이면, 값이 JSON(`numToClose`)에서 왔든 인스펙터에서 왔든 관람객이 우연히 눌러 앱이 꺼질 수 있어 경고함(값은 그대로 적용). 또 해석에 실패한 결과(클릭 횟수 0)가 적용되면 숨은 버튼을 한 번만 눌러도 앱이 종료되므로, 클릭 횟수가 0 이하인 결과는 적용하지 않고 오류를 남기도록 방어함. JSON에 표시값(-1)을 직접 적으면 미지정과 구분되지 않는다는 설계 한계도 테스트로 고정함. `GameCloserTests`에 테스트 17건 추가(위치 한 성분만 지정, 잘못된 값, 표시값이 아닌 음수, 표시값 직접 기입, 제한 시간 1초 미만·이상, `numToClose` 3회 미만 적용, 최종 클릭 횟수 오터치 위험 판정, 인스펙터 값 최소값 미만·이상, 클릭 횟수·제한 시간 최종 값 계산, 클릭 횟수 0 결과 거부, 적용한 클릭 횟수만큼 눌러야 종료, 클릭 횟수 0 결과 적용 시 한 번 클릭에 종료되지 않음, 컴포넌트 적용 3건).
  - **Breaking:** 0보다 크고 1초보다 짧은 `resetClickTime`은 이제 1초로 올려 적용됨. `position`에는 -1을 좌표로 쓸 수 없음(미지정 표시값과 구분되지 않아 한 성분만 지정한 것으로 경고됨).

### Changed
- **`GameCloser` 설정 해석 로직을 순수 계산 유틸리티로 분리(`Runtime/Utils/CloseSettingResolver.cs`):** `CloseSetting`에서 적용할 값만 골라내는 계산(미지정 판정, 범위 검증)을 Unity 오브젝트·`AppSettingsProvider`·인스펙터 값에 의존하지 않는 `internal` 정적 클래스 `CloseSettingResolver`로 옮김. 결과는 미지정·잘못된 필드를 null로 두는 nullable 값과 JSON 문제 플래그(`CloseSettingIssues`)로 돌려주고(인스펙터 값 보정 내역은 `InspectorValueCorrections`로 구분), `GameCloser`는 경고를 남긴 뒤 값이 있는 필드만 `RectTransform`/`Image`에 적용함. 또 `QuitApplication`을 `protected virtual`로 바꿔, 파생 클래스가 종료 방식을 바꿀 수 있게 함(테스트는 이를 이용해 실제로 앱을 끄지 않고 클릭 횟수 적용을 검증함). 26.9.25-1에서 가짜 설정을 넣을 방법이 없어 생략했던 회귀 테스트를 새 리플렉션 없이 작성하기 위함이며, 테스트 어셈블리 접근을 위해 `Runtime/AssemblyInfo.cs`에 `InternalsVisibleTo("HuliacDev.Template.Tests")`를 추가함. 표시값은 `CloseSetting.UnsetValue` 공개 상수 하나로 정의해 필드 초기값과 판정이 함께 쓰도록 함(공개 API 변화는 이 상수 추가와 `GameCloser.QuitApplication`의 `protected virtual` 전환뿐).
- **설정 데이터의 "미지정" 표기 규칙 문서화(`Runtime/Data/TemplateData.cs`):** 0이 의미 없는 필드는 "0 이하면 미지정"(`TextSetting.fontSize`, `CloseSetting.numToClose`), 0이 정상 값일 수 있는 필드는 "초기값 표시값 -1"(`CloseSetting`의 나머지 필드)로 나뉘는 규칙을 파일 상단에 적어, 새 필드를 추가할 때 따르도록 함.
- **`GameCloser` 인스펙터 최소값 지정과 프리팹 제한 시간 수정(`Runtime/Utils/GameCloser.cs`, `Runtime/Prefabs/SystemCanvas.prefab`):** 인스펙터에서 클릭 횟수는 1 미만, 제한 시간은 1초 미만으로 설정할 수 없도록 `[Min]`을 붙임. `[Min]`은 인스펙터에서 편집할 때만 동작해 이미 저장된 값(씬 재정의 등)은 바뀌지 않으므로, 실행 시 `Start`에서도 같은 최소값으로 올리고 경고를 남김. `SystemCanvas.prefab`의 GameCloser 제한 시간은 새 최소값(1초)에 맞춰 0.5초에서 3초(코드 기본값)로 바꿈(클릭 횟수 10회는 유지). 0.5초 안에 10번 누르기는 사실상 불가능해, `closeSetting`이 없으면 앱을 끌 수 없었음. **Breaking:** `Settings.json`에 `closeSetting`이 없는 프로젝트는 이제 3초 안에 10번 누르면 앱이 종료됨. 씬에서 이 값을 재정의한 인스턴스는 기존 값이 유지됨.

## [26.9.25-1] - 2026-09-25

### Fixed
- **`SoundManager` 늦게 끝난 BGM 로드가 정지·교체 요청을 덮어쓰던 문제 수정(`Runtime/UI`):** 캐시에 없는 BGM은 다운로드 완료 후 무조건 재생되어, 로드 중 `StopBGM`/`FadeOutBGM`을 호출하면 정지한 BGM이 되살아나고, 로드 중 다른 BGM을 요청하면 늦게 도착한 이전 BGM이 새 BGM을 덮어썼음. 재생 직전에 이 요청이 아직 현재 BGM(`_currentBGMKey`)인지 확인해 무효가 된 요청은 건너뜀. 또 `FadeOutBGM`은 재생 중인 BGM이 없으면 키를 지우기 전에 반환해, 부팅 직후 첫 로드 중에 호출하면 로드가 끝난 뒤 BGM이 재생됐음. 키를 먼저 지우고, 재생 중이 아닐 때는 페이드 루틴만 시작하지 않도록 순서를 바꿈. `SoundManagerTests`에 회귀 테스트 2건 추가(로드 중 `StopBGM`, 첫 로드 중 `FadeOutBGM`; 둘 다 수정 전 코드에서 실패함을 확인). "캐시된 BGM으로 교체" 시나리오는 같은 확인 한 줄을 공유하지만, 이 에디터 환경에서 로드가 동기적으로 끝나 재현이 불가능해 테스트로 고정하지 못함.
- **`UIManager.SetButton` 배경이 있는 버튼에 텍스트가 붙지 않던 문제 수정(`Runtime/UI`):** 자식에 `Text`가 없으면 버튼 자신에 `Text`를 추가했는데, 이미 배경 `Image`가 붙어 있으면 `Graphic` 계열 컴포넌트 충돌로 `AddComponent`가 null을 반환해 텍스트가 조용히 사라졌음. 버튼 텍스트를 버튼 자신 → 직계 자식 `"Text"`(`UIManager.ButtonTextChildName`) → 그 밖의 직계 자식 순으로 찾고, 각 단계에서 legacy `Text`와 `TMP_Text`를 함께 확인함(`TMP_Text`는 기존 TMP 설정 경로로 적용). 모두 없을 때만 legacy `"Text"` 자식을 새로 만듦. Unity 메뉴가 만드는 `"Text (Legacy)"`(UI > Legacy > Button)와 `"Text (TMP)"`(UI > Button - TextMeshPro) 자식도 그대로 재사용함. 금지 API인 `GetComponentInChildren`도 제거함. `UIManagerTests`에 테스트 3건 추가.
  - **Breaking:** 텍스트 탐색 범위가 "하위 계층 전체"에서 "버튼 자신과 직계 자식"으로 좁아짐. `Text`/`TMP_Text`가 손자 이하 계층에만 있는 버튼은 `"Text"` 자식이 새로 생겨 글자가 겹침. 소비 프로젝트는 이런 버튼의 텍스트 오브젝트를 버튼의 직계 자식으로 옮겨야 함.
- **`ArduinoManager` 연결 해제 경합으로 인한 NullReferenceException 방지(`Runtime/Hardware`):** `IsConnected`와 `Send`가 `_serialPort` 필드를 검사와 사용 시점에 따로 읽어, 그 사이 읽기 스레드의 연결 해제가 필드를 null로 바꾸면 NRE가 날 수 있었음. 필드를 지역 변수에 한 번 복사해 검사·사용하도록 수정함.
- **`SoundManager.PlayBGM`/`PlaySFX` 무시된 요청에 경고 로그 추가(`Runtime/UI`):** 키 조회 실패 시 로그 없이 반환해 키 오타나 설정 로드 전 호출의 원인을 알 수 없었음. 설정 로드 전인지 미등록 키인지 구분해 경고를 남기고, null/빈 키로 인한 `ArgumentNullException`도 막음. `SoundManagerTests`에 테스트 1건 추가.
- **`GameCloser` 설정 누락 시 인스펙터 기본값이 0으로 덮어써지던 문제 수정(`Runtime/Utils`):** `JsonUtility`는 `Settings.json`에 `"closeSetting"` 키가 없어도 null 대신 모든 값이 0인 기본 인스턴스를 만들어, 클릭 횟수·제한 시간·투명도·위치가 0으로 인스펙터 기본값을 덮어썼음. null 검사 대신 `numToClose <= 0`이면 누락으로 판정해 인스펙터 기본값을 유지하고, 사용 중인 기본값과 함께 경고를 남기도록 함(`Settings` 자체가 null인 경우도 같은 경고). 단, `numToClose`가 양수면 `closeSetting` 전체(`resetClickTime`, `imageAlpha`, `position`)를 적용하므로 JSON에서 일부 필드만 빼면 그 필드는 0으로 덮어써짐. 설정을 `AppSettingsProvider`로만 받아 가짜 설정을 넣으려면 새 리플렉션이나 공개 API 변경이 필요해 회귀 테스트는 추가하지 않음.
- **`UIManager` 텍스트 설정에서 `fontSize`를 빼면 글자가 사라지던 문제 수정(`Runtime/UI`, `Runtime/Data/TemplateData.cs`):** `TextSetting.fontSize`의 기본값이 0이라, JSON에서 이 필드를 빼면 글자 크기 0이 적용되어 텍스트가 보이지 않았음. 이번 `SetButton` 수정으로 기존 `"Text (Legacy)"`·`"Text (TMP)"` 버튼에도 텍스트 설정이 적용되면서 더 쉽게 드러나게 됨. `ApplyTextSettings`와 `ApplyTMPTextSettings`에서 `fontSize <= 0`이면 미지정으로 보고 기존 글자 크기를 유지하도록 함. `SetButton`뿐 아니라 두 메서드를 쓰는 모든 텍스트 설정 경로(`SetText`, `SetTMPText`, `SetButton`)에 적용되는 동작 변화임. `UIManagerTests`에 테스트 2건 추가(legacy `Text`, `TMP_Text`).
  - **Breaking:** `fontSize`에 0을 넣어 글자를 숨기던 프로젝트는 더 이상 글자가 숨겨지지 않으므로, 텍스트 오브젝트를 비활성화하는 방식으로 바꿔야 함.

### Changed
- **`VideoManager.ReleaseOrphanedRenderTextures` 씬 탐색 제거(`Runtime/UI`):** `FindObjectsByType<VideoPlayer>`로 씬 전체를 뒤지던 것을, 텍스처를 연결할 때 기록한 소유 `VideoPlayer`가 살아 있고 아직 그 텍스처를 쓰는지만 확인하도록 바꿈(스킬 0번 씬 탐색 금지). 플레이어가 다른 텍스처로 바뀐 경우도 회수 대상에 포함됨. 반대로, 매니저가 만든 텍스처를 호출부가 다른 `VideoPlayer`에 옮겨 쓰는 경우에는 사용 중이어도 회수됨(이전에는 씬의 어느 플레이어든 쓰고 있으면 유지됐음). `VideoManagerTests`에 테스트 1건 추가.
- **`JsonLoader.LoadAsync`/`SaveAsync`에 선택적 로거 인자 추가(`Runtime/Utils`):** 정적 클래스라 로거를 주입받지 못해 실패 로그가 항상 `Debug.Log`로 나가던 것을, 호출자가 `ILogger`를 넘기면 ZLogger로 남기도록 함. 넘기지 않으면 기존과 동일하게 Unity 콘솔로 출력함. `AppSettingsProvider`(생성자 주입 추가)와 `ShutdownScheduler`가 자신의 로거를 넘김. 기존 호출부는 수정 없이 동작함. VContainer는 생성자 매개변수 기본값을 쓰지 않으므로, `ConfigureLogging`을 override한 소비 프로젝트는 `ILogger<>`를 계속 등록해야 `AppSettingsProvider`가 해석됨(기본 `RootLifetimeScope`는 이미 등록함).
- **`PackageUpdater` `var` 제거(`Editor`):** 2곳을 명시 타입으로 교정함.
- **`SoundManager` 테스트 헬퍼 공용화(`Tests/Runtime`):** `UIManagerTests`의 private 리플렉션 헬퍼(사운드 설정 등록, 로거 주입)를 `SoundManagerTestHelper`로 옮겨 `SoundManagerTests`와 함께 재사용함(새 리플렉션 코드 추가 없음).
- **`UIManagerTests.버튼_클릭시_buttonSound가_SoundManager로_전달된다` 순서 의존 제거(`Tests/Runtime`):** "로컬 파일 미존재 실패는 동기적으로 확정된다"는 가정에 기대 프레임을 넘기지 않던 테스트가, 앞선 테스트에서 실제 오디오를 로드하면 실패 로그를 놓쳤음. `[UnityTest]`로 바꿔 두 매니저의 `Start()` 오류를 먼저 흘려보낸 뒤 클릭하고 실시간으로 잠시 기다리도록 함(`LogAssert.Expect`는 등록 순서대로 대조하므로 로그 순서를 고정함).

## [26.9.23-2] - 2026-09-23

### Fixed
- **`unity-stack-scaffold` 스킬 컨벤션 위반 2건 수정(`Runtime/UI`, `Runtime/Network`):** `VideoManager.WaitUntilPreparedAsync` 튜플 반환 구조분해에 `var`를 쓰던 것을 명시적 타입(`(bool isSuccess, string errorMessage)`)으로 교정. `ApiManagerBase`의 종료/시작/공통 로그 URL 조립 3곳이 같은 클래스 안에서 `ZString.Concat`을 쓰는 다른 곳과 달리 `+` 문자열 연결을 쓰던 것을 `ZString.Concat`으로 통일.
- **PlayMode 테스트 무한 대기 가드 누락 보완(`Tests/Runtime`):** `AppSettingsProviderTests`(4곳)와 `ConcurrentLoadTests`(1곳)가 `FadeManagerTests`/`InactivityTimerTests`와 달리 실시간 타임아웃 가드 없이 `UniTask<T>`를 직접 `await`하던 것을, 제네릭 `AwaitWithRealtimeTimeout<T>` 헬퍼를 추가해 결함이 있는 구현에서 테스트가 무한 대기로 러너를 막지 않도록 보완.

## [26.9.23-1] - 2026-09-23

### Fixed
- **`SingletonGuardTests` PlayMode 동기 실행 시 fake-null 검증 실패 수정(`Tests/Runtime`):** `DestroyUtil.SafeDestroy(go1)`는 PlayMode에서 `Object.Destroy`를 호출하여 오브젝트 파괴를 프레임 종료 시까지 지연시킴. 이로 인해 동기 `[Test]` 메서드 내 동일 프레임에서 후속 인스턴스를 검사할 때 이전 인스턴스가 아직 파괴되지 않아 중복으로 판정되던 문제 수정. `UnityEngine.Object.DestroyImmediate(go1)`를 호출하여 즉시 fake-null 상태가 되도록 교정함.
- **`InactivityTimerTests` 외부 씬 싱글톤 존재 시 단위 테스트 격리 실패 수정(`Tests/Runtime`):** `RootLifetimeScope` 등 외부 프로젝트 환경에서 이미 `InactivityTimer` 싱글톤이 동작 중인 경우, 단위 테스트에서 생성한 테스트 인스턴스가 중복으로 판정 및 파괴되어 의존성 미주입 로그 검증 등이 누락되던 문제 수정. `SetUp` 및 `TearDown`에 `SingletonGuard<InactivityTimer>.ResetForTesting()`을 추가하여 테스트 환경 간 독립성을 확보함.

## [26.9.22-4] - 2026-09-22

### Fixed
- **`SingletonGuard<T>` 제네릭 Unity 오브젝트의 가짜 null(fake null) 감지 및 자가 복구 실패 수정(`Runtime/Utils`):** `_instance`가 제네릭 타입 `T`(`where T : MonoBehaviour`)일 때 C# 컴파일러가 `UnityEngine.Object`의 오버로드된 `==`/`!=` 연산자 대신 참조 비교(`ceq`)를 적용하여, 이전 인스턴스가 파괴되었지만 C# 참조가 남아 있는 fake null 상태를 감지하지 못하던 문제 수정. 이로 인해 에디터 Domain Reload 비활성화 환경 등에서 이전 인스턴스가 파괴된 후 새 인스턴스가 생성될 때 정상 인스턴스가 중복으로 잘못 판정되어 파괴되는 현상(매니저 증발 및 `InactivityTimerTests` 등 6건의 단위 테스트 실패)이 발생했음. `IsInstantiated`와 `CheckDuplicate`에서 `_instance`를 `(Object)`로 명시적 캐스팅하여 `UnityEngine.Object`의 수명주기 비교 연산자가 적용되도록 교정함. 단위 테스트 63건 전체 통과(기존 실패 6건 해소).

## [26.9.22-3] - 2026-09-22

### Fixed
- **`JsonLoader`, `UIManager`의 웹 요청 실패 처리가 동작하지 않던 문제 수정(`Runtime/Utils`, `Runtime/UI`):** `SendWebRequest().WithCancellation(...)`은 결과가 `Success`가 아니면 `UnityWebRequestException`을 던지므로, 뒤따르던 `request.result` 검사와 그 안의 경고 로그·폴백 반환이 도달 불가능한 코드였음. 그 결과 `JsonLoader`는 "Failed to fetch JSON" 경고 대신 바깥 catch의 "Failed to parse JSON async"가 찍혀 원인을 오인하게 했고, `UIManager.ReadSpriteBytesAsync`는 "Image not found" 경고와 `null` 반환 경로가 죽어 예외가 호출부로 그대로 전파됐음. `SoundManager`가 이미 같은 문제를 겪고 예외 처리로 고쳤던 패턴에 맞춰 `catch (UnityWebRequestException)`으로 통일함.

### Changed
- **`NetworkStatusService` 도달성 상태를 R3 `ReactiveProperty`로 전환(`Runtime/Network`):** 도달성은 이벤트가 아니라 상태이므로 `Subject` 대신 `ReactiveProperty`로 보유하도록 바꿈. 늦게 구독한 소비자도 구독 즉시 현재 네트워크 상태를 받게 되어, 구독 시점에 따라 상태를 모르던 공백이 사라짐. **Breaking:** `OnReachabilityChanged`(`Observable<NetworkReachability>`)가 `Reachability`(`ReadOnlyReactiveProperty<NetworkReachability>`)로 교체됨. 소비 프로젝트는 해당 참조를 `Reachability`로 바꿔야 하며, 구독 시 초기값이 한 번 더 발행되는 점을 고려해야 함. `CurrentReachability`와 `IsConnected`는 그대로 동작함. `OnNetworkLost`/`OnNetworkRestored`는 실제 이벤트이므로 `Subject`를 유지함.
- **`UnityWebRequest` 대기 방식을 `ToUniTask`로 통일(`Runtime/Utils`, `Runtime/UI`, `Runtime/Network`):** `WithCancellation`과 혼용하던 것을 `ToUniTask(cancellationToken: ...)` 하나로 맞춰 DOTween 대기 규약과 동일한 관용구만 남김. `ApiRetryUtil`은 실패를 `UnityWebRequestException`으로 받아 `e.Error`를 재시도 로그에 남기도록 정리함.
- **코딩 규칙 정합성 일괄 정리(`Runtime`, `Tests`):** `var` 사용 제거(런타임 1곳, 테스트 25곳), Unity 오브젝트 null 검사를 암시적 bool로 통일(`SoundManager`의 `AudioSource` 2곳, `RootLifetimeScope`, `ArduinoManager`). 템플릿 코드가 파생 프로젝트의 참조 예시가 되므로 규칙 위반을 남기지 않기 위함.
- **모든 메서드에 summary 주석 보강(`Runtime` 전반, 35곳):** `Awake`/`OnEnable`/`OnDestroy` 등 생명주기 메서드와 오버로드 축약형을 포함해 누락분을 채움. `ArduinoManager` 8곳, `UIManager`·`InactivityTimer` 각 5곳, `JsonLoader`·`GameManagerBase` 각 4곳 등.
- **반복 실행되는 문자열 조합을 `ZString`으로 전환(`Runtime/UI`, `Runtime/Utils`, `Runtime/Network`):** 스프라이트 캐시 키(`UIManager`), `.json` 확장자 보정(`JsonLoader`), 외부 API 호출·실패 로그 메시지(`ApiManagerBase`)의 문자열 보간을 `ZString.Concat`으로 교체해 호출마다 발생하던 할당을 줄임. 앱 수명당 한 번만 실행되거나 날짜 서식이 필요한 조합(로그 파일명, 시작/종료 로그)은 대상에서 제외함.
- **`UIManager`의 인자 검증 실패 시 경고 로그 추가:** `SetImage`/`SetText`/`SetTMPText`/`SetVideo`가 `target`이나 설정이 null일 때 조용히 반환하던 것을 `SetButton`과 동일하게 경고를 남기도록 통일함. 씬 연결 누락이 콘솔에 드러나지 않아 코드를 뒤져야 하던 문제를 방지함.

- **선택적 의존성 주입을 `ResolveOrDefault`로 교체(`Runtime/Core`, `Runtime/Network`):** `GameManagerBase.Construct`의 `TemplateInputActions`와 `ApiManagerBase.Construct`의 외부 API 이벤트 구독자를 매개변수 기본값(`= null`)이 아니라 `IObjectResolver.ResolveOrDefault`로 조회하도록 바꿈. 이 VContainer 버전은 주입 시 C# 기본값을 참조하지 않고 무조건 컨테이너에서 해석하므로, 해당 타입이 등록돼 있지 않으면 `null`이 들어오는 대신 해석 예외가 발생해 바로 아래의 폴백(`?? new TemplateInputActions()`)이 정작 필요한 상황에서 도달하지 못했음(26.9.22의 `NetworkStatusService` `float` 기본값 버그와 동일한 원인). **Breaking:** 두 `Construct`의 시그니처가 바뀌었으므로, 이를 override하거나 직접 호출하는 파생 클래스는 마지막 매개변수를 `IObjectResolver`로 맞춰야 함.
- **`<param>`/`<returns>` 태그 제거(`Runtime` 전반, 30곳):** 스킬 11번 규약에 맞춰 제거하고, 반환값 의미나 매개변수 주의사항처럼 필요한 내용은 summary 본문으로 옮김(`SingletonGuard.CheckDuplicate`의 조기 반환 규약, `AppSettingsProvider.GetAsync`의 취소 토큰 범위 등).
- **`UIManager`의 인자 검증 로그 상세화:** `target`과 설정 중 무엇이 null인지 구분하고 반대쪽 식별자(`target.name` 또는 `setting.name`)를 함께 남기도록 바꿔, UI 요소가 많은 환경에서 누락된 오브젝트를 콘솔만으로 찾을 수 있게 함.

### Performance
- **`PacketUtility` 마샬링을 `GCHandle` 고정 방식으로 전환(`Runtime/Network`):** `Marshal.AllocHGlobal`로 비관리 메모리를 잡고 `Marshal.Copy`로 옮기던 것을, 대상 바이트 배열을 `GCHandle.Alloc(..., Pinned)`로 고정해 그 자리에서 직접 읽고 쓰도록 바꿈. 패킷마다 발생하던 비관리 힙 할당/해제와 중간 복사가 사라짐.
- **`UIManager` 스프라이트 캐시 키 중복 생성 제거(`Runtime/UI`):** `LoadSpriteAsync`와 `DecodeSpriteAsync`가 동일한 캐시 키 문자열을 각각 만들던 것을 호출자가 계산해 넘기도록 바꿔, 압축 스프라이트 로드마다 발생하던 문자열 할당 1회를 없앰.

## [26.9.22-2] - 2026-09-22

### Added
- **`IState`, `StateMachine` FSM 유틸리티 추가(`Runtime/Core`):** `IState`, `IState<TContext>` 인터페이스와 GC Allocation 없는 상태 머신 `StateMachine`, `StateMachine<TContext>` 구현. 상태 진입(`Enter`), 갱신(`Update`), 탈퇴(`Exit`) 생명주기와 동일 상태 재진입 무시, 그리고 R3 기반의 상태 변경 스트림(`StateChanged`, `(Previous, Current)` 발행)을 제공함. 상태 전환은 미리 만들어 둔 인스턴스를 `ChangeState(state)`로 직접 넘기는 방식이라 전환마다 딕셔너리 조회나 힙 할당이 없음. 스트림 해제를 위해 `IDisposable`을 구현함. 단위 테스트(`StateMachineTests`) 7건 추가.
- **`PacketUtility` 고정 바이트 패킹 유틸리티 추가(`Runtime/Network`):** 하드웨어 센서, 시리얼 통신, 네트워크 소켓용 `[StructLayout(LayoutKind.Sequential, Pack = 1)]` 구조체와 바이트 버퍼 간의 직렬화/역직렬화 지원. 메모리 재사용을 위한 버퍼 오프셋 기반 API 제공. 단위 테스트(`PacketUtilityTests`) 4건 추가.

### Changed
- **`FadeManager` 풀스크린 투명 캔버스 절전(Sleep) 모드 적용(`Runtime/UI`):** 페이드가 끝난 평상시(`alpha == 0`)에 `Canvas.enabled = false`로 캔버스를 완전히 휴면시켜 불필요한 GPU 오버드로우 및 렌더링 낭비 제거. 페이드 시작 시 캔버스를 활성화하고 완료 시 비활성화함. 단위 테스트 검증 추가.
- **`GameManagerBase` 입력 액션(`TemplateInputActions`) DI 주입 전환(`Runtime/Core`, `Runtime/App`):** `RootLifetimeScope`에 `TemplateInputActions`를 싱글톤으로 등록하고, `GameManagerBase.Construct`에서 DI로 주입받도록 개선(미주입 시 자체 생성 폴백 유지). `OnDestroy` 시 람다 누수 방지를 위한 명시적 핸들러 구독 해제 및 소유권 기반 수명주기 해제 처리.

## [26.9.22] - 2026-09-22

### Fixed
- **`NetworkStatusService` DI 등록 실패로 컨테이너 빌드 전체가 막히던 버그 수정:** `RootLifetimeScope.ConfigureNetwork`가 `builder.RegisterEntryPoint<NetworkStatusService>(Lifetime.Singleton).AsSelf()`로만 등록해, 생성자의 `float checkIntervalSeconds = 1.0f` 매개변수를 해석하지 못해 `VContainerException: No such registration of type: System.Single`이 발생했음. 이 프로젝트가 쓰는 VContainer 1.19.0은 생성자 주입 시 C# 기본값(optional parameter)을 지원하지 않아, `float`가 컨테이너에 등록돼 있지 않으면 기본값이 있어도 무조건 해석 실패함. 컨테이너 빌드 자체가 막혀 `GameManagerBase`/`GameCloser`/`ApiManagerBase`/`InactivityTimer` 등 나머지 컴포넌트까지 "Dependencies were not injected" 경고가 연쇄로 발생했음. `.WithParameter(1.0f)`를 추가해 값을 명시적으로 전달하도록 수정함.

## [26.9.21-6] - 2026-09-21

### Removed
- **`[Obsolete] GameManagerBase<T>` 제네릭 호환 클래스 제거:** 비제네릭 `GameManagerBase`로 전환된 뒤 하위 호환을 위해 남겨뒀던 제네릭 베이스 클래스를 삭제함. **Breaking:** 아직 `class GameManager : GameManagerBase<GameManager>` 형태로 이 클래스를 상속하는 소비 프로젝트가 있다면 컴파일이 깨지므로, `: GameManagerBase`(비제네릭)로 상속부를 먼저 고쳐야 함. README의 씬 구성 예시도 비제네릭 `GameManagerBase` 기준으로 갱신함.

## [26.9.21-5] - 2026-09-21

### Changed
- **`PackageUpdater`(Tools/Update Stack Packages) 업데이트 대상을 스택 패키지로 한정:** 기존 `Tools/Update All Packages`는 설치된 UPM 패키지를 전부 대상으로 삼아, 프로젝트별로 버전을 고정해둔 패키지(Addressables, Input System, URP 등)까지 의도치 않게 끌어올리는 문제가 있었음. `PackageUpdater.TargetPackageNames` 화이트리스트를 추가해 MCP for Unity, MessagePipe, MessagePipe.VContainer, R3, UniTask, ZLogger, VContainer, NugetForUnity, ZString, 그리고 템플릿 자신(`com.huliacdev.template`)만 대상으로 좁힘. 메뉴 이름도 실제 동작을 반영해 `Tools/Update Stack Packages`로 변경함.

## [26.9.21-4] - 2026-09-21

### Changed
- **패키지 이름 변경: Wonjeong Template → HuliacDev Template:** `package.json`의 `name`(`com.wonjeong.template` → `com.huliacdev.template`, UPM 규약상 소문자만 허용되어 소문자로 정규화함)과 `displayName`을 변경함. C# 루트 네임스페이스도 `Wonjeong.*` → `HuliacDev.*`로 전면 변경(모든 Runtime/Editor/Tests 코드의 `namespace`/`using`, asmdef 3종의 `name`/`rootNamespace`/`references`, 벤더링된 `Reporter` 코드의 네임스페이스 포함 — `GameManagerBase`가 이를 네임스페이스 상대 참조로 쓰고 있어 함께 바꾸지 않으면 컴파일이 깨짐). asmdef 파일명도 `Wonjeong.Template(.Tests/.Editor).asmdef` → `HuliacDev.Template(.Tests/.Editor).asmdef`로 변경(내부 GUID는 `.meta` 파일과 함께 그대로 보존해 기존 참조가 깨지지 않도록 함). README의 설치/테스트 노출 예시도 새 패키지 ID로 갱신함. **저작권 고지(`LICENSE.md`)와 `package.json`의 `author`(실제 작성자 개인명·이메일)는 브랜드명이 아니므로 변경하지 않음.** 과거 CHANGELOG 항목들도 당시 기록이므로 그대로 둠.
- **Breaking:** 이 패키지를 참조하는 모든 소비 프로젝트에서 `manifest.json`의 `com.wonjeong.template` 항목(및 `testables`)을 `com.huliacdev.template`로 수동으로 바꿔야 하고, 이 패키지를 상속/참조하던 프로젝트 코드의 `using Wonjeong.*;`도 `using HuliacDev.*;`로 바꿔야 함. `Template_Dev`는 함께 갱신함.

## [26.9.21-2] - 2026-09-21

### Changed
- **`LogRetentionService` ZLogger 전환 및 로그 영어 통일:** 다른 모든 매니저와 달리 `Debug.LogWarning`을 직접 호출하고 메시지도 한국어로 남아있던 것을, `ILogger<LogRetentionService>` 주입(`RootLifetimeScope.ConfigureLogRetention`에서 팩토리로 전달)과 `ZLogWarning` 호출로 바꾸고 메시지를 영어로 통일함. 로거가 없는 경우(직접 `new`한 테스트 등)를 대비해 기존처럼 `Debug.LogWarning` 폴백은 유지함.
- **`GameManagerBase`, `SystemCanvas`를 `SingletonGuard<T>`로 통일:** 26.9.15-2에서 매니저 8종(FadeManager/UIManager/SoundManager/VideoManager/InactivityTimer/ShutdownScheduler/ApiManagerBase/ArduinoManager)을 `SingletonGuard<T>`로 일원화할 때 누락됐던 이 두 클래스도 동일하게 전환함. 특히 `GameManagerBase`는 기존에 `Start()`를 `_isOriginal`로 가드하지 않아, 중복 생성된 인스턴스가 `Destroy()` 예약 후 같은 프레임에 `Start()`가 실행되어 `LoadSettingsAsync` 등이 중복 수행될 여지가 있었음. `SingletonGuard`가 중복 인스턴스를 즉시 `enabled = false`로 만들어 `Start()` 자체가 실행되지 않으므로 이 문제도 함께 해소됨.
- **싱글톤 가드 중복 코드 정리:** `InactivityTimer`, `ShutdownScheduler`, `FadeManager`의 `OnDestroy()`에 `SingletonGuard.Release(...)` 뒤에 남아있던 `if (!_isOriginal) return;`(뒤에 아무 코드도 없어 아무 동작도 하지 않던 죽은 코드)를 제거함.

## [26.9.21] - 2026-09-21

### Changed
- **`ApiManagerBase` 외부 API 실패 로그에 실패 사유 포함 지원:** `SendExternalApiReturnLogAsync`/`SendExternalApiReturnFailLogAsync`/`OnExternalApiReturn`에 `string failReason = null` 매개변수를 추가하고, `ExternalApiReturnEvent`에도 `FailReason` 프로퍼티를 추가함. 실패 사유가 있으면 "Return fail: {failReason}" 형태로, 없으면 기존과 동일하게 "Return fail"만 전송됨. `ExecuteWithExternalApiLoggingAsync`(제네릭/비제네릭)는 `catch`에서 잡은 예외의 `Message`를 자동으로 실패 사유에 채워 전송함(기존에는 예외 정보 없이 "Return fail"만 전송했음). 이때 예외 메시지에 실패한 요청의 URL이 쿼리 스트링(API 키·토큰 등이 담길 수 있는 자리)째로 포함돼 사내 로그 서버로 그대로 전송되는 것을 막기 위해, 자동 캡처되는 예외 메시지 경로에 한해 `SanitizeFailReason`으로 쿼리 스트링을 제거한 뒤 전송함(호출자가 `failReason`을 직접 넘기는 경로는 호출자가 내용을 통제하므로 대상이 아님). **Breaking:** (1) `SendExternalApiReturnLogAsync`/`SendExternalApiReturnFailLogAsync`를 `cancellationToken`을 위치 인자로 직접 넘겨 호출하던 코드는 매개변수 순서 변경(신규 `failReason`이 그 자리에 삽입됨)으로 다시 컴파일해야 함. (2) `protected virtual void OnExternalApiReturn(bool isSuccess)`를 override하던 파생 클래스도 시그니처가 `(bool isSuccess, string failReason = null)`로 바뀌어 컴파일 에러(CS0115)가 발생하므로 override 시그니처를 함께 갱신해야 함.

## [26.9.15-2] - 2026-09-15

### Added
- **`SingletonGuard<T>` 싱글톤 중복 방어 및 수명주기 관리 유틸리티 추가(`Runtime/Utils`):** 매니저 계층 8종에서 반복되던 중복 방지 보일러플레이트를 단일 제네릭 유틸리티로 일원화. 중복 생성된 인스턴스 발생 시 즉시 `enabled = false` 처리하여 파괴 프레임 동안 `Start()`/`Update()`가 실행되는 것을 차단하고 `DestroyUtil.SafeDestroy`로 안전하게 파괴함. 에디터 Domain Reload 비활성화 환경을 고려한 `_instance` 기반 자가 복구(Self-healing) 메커니즘 및 단위 테스트(`SingletonGuardTests`) 6건 추가.
- **`NetworkStatusService` 실시간 네트워크 모니터링 서비스 추가(`Runtime/Network`):** R3 기반의 네트워크 도달성 변경(`OnReachabilityChanged`), 연결 끊김(`OnNetworkLost`), 연결 복구(`OnNetworkRestored`) 스트림 제공. 오프라인 독립형 키오스크 환경에서 시작 시 불필요한 끊김 알림이 발생하지 않도록 초기 오프라인 상태 감지 및 `_hasEverConnected` 이력 방어 로직 적용. 서비스 `Dispose` 시 안전한 `OnCompleted` 발행 보장. `RootLifetimeScope.ConfigureNetwork`를 통해 VContainer 싱글톤 엔트리포인트로 등록.
- **`ArduinoManager` 연결 끊김 감지 및 자동 재연결(`AutoReconnect`) 지원(`Runtime/Hardware`):** `OnConnected`, `OnDisconnected` R3 스트림 추가. 시리얼 읽기 예외(케이블 분리 등) 발생 시 예외 격리(try-catch) 및 메인 스레드 마샬링 디스패치를 통해 안전하게 `AutoReconnectIntervalMs` 주기로 백그라운드 재연결 자동 수행.
- **`UIManager` TextMeshPro(`SetTMPText`) 및 텍스처 VRAM 압축(`compress`) 옵션 지원(`Runtime/UI`):** `SetTMPText` 메서드 추가 및 `TMP_FontAsset` 비동기 프리로드/적용 지원. `SetImage`/`LoadSpriteAsync`/`DecodeSpriteAsync`에 `bool compress = false` 매개변수를 추가하여 런타임 이미지 디코드 시 VRAM 압축 옵션 제공.
- **`SoundManager` 볼륨 제어 및 음소거 지원(`Runtime/UI`):** `MasterVolume`, `BGMVolume`, `SFXVolume`, `IsMuted`, `SetMasterVolume`, `SetBGMVolume`, `SetSFXVolume`, `SetMute`, `ToggleMute` API 추가. BGM 및 SFX 재생 시 세부 볼륨 배율 및 음소거 상태 즉시 반영. DOTween BGM 페이드 진행 중 볼륨 덮어쓰기 충돌 방어 적용.
- **`FadeManager` 페이드 색상 커스텀 및 SortingOrder 설정 지원(`Runtime/UI`):** `FadeInAsync`/`FadeOutAsync`에 `Color? color = null` 지원(호출 시 색상 생략 시 검은색 기본값 자동 복귀). Canvas 렌더링 우선순위를 제어할 수 있는 `SortingOrder` 프로퍼티 추가.
- **`AppSettingsProvider.ReloadAsync` 추가(`Runtime/Data`):** 런타임에 `Settings.json` 파일이 변경되었을 때 설정을 비동기로 다시 읽고 캐시를 원자적으로 갱신하는 기능 제공.
- **`GameManagerBase.OnSettingsLoaded` 가상 훅 추가(`Runtime/Core`):** 설정 로드가 완료된 시점에 파생 클래스에서 추가 초기화를 수행할 수 있는 확장 가상 메서드 제공.
- **`JsonLoader`의 `JsonStorageLocation` enum 추가 및 `persistentDataPath` 지원(`Runtime/Utils`):** `StreamingAssets` 및 `PersistentData` 위치를 지원하여 런타임 쓰기 가능 경로로의 저장 및 로드 유연성 확보.

### Changed
- **매니저 계층 8종의 `DontDestroyOnLoad` 중복 생성 방어 일원화:** `FadeManager`, `UIManager`, `SoundManager`, `VideoManager`, `InactivityTimer`, `ShutdownScheduler`, `ApiManagerBase`, `ArduinoManager`에 `SingletonGuard<T>`를 일원화 적용. 중복 인스턴스가 파괴 대기 중 같은 프레임에서 `Start()` 등을 실행해 생기는 부작용(시작 로그 중복 전송 등)을 방어하고, `DestroyUtil.SafeDestroy`를 호출해 에디터/테스트 모드 파괴 일관성 확보.
- **`UIManager` 폰트 큐잉 및 대기열 로직 제네릭화:** `Text`와 `TMP_Text`의 폰트 대기열/적용 로직을 `AssignOrQueueFontGeneric` 및 `QueuePendingGeneric`, `ApplyPendingFontsGeneric`으로 통합하여 코드 중복 제거.
- **`GameManagerBase<T>` 순수 DI 전환 및 제네릭 제거:** `GameManagerBase`로 제네릭을 제거하여 순수 DI 패턴으로 전환하고, 기존 프로젝트 코드 호환성을 위해 `[Obsolete] GameManagerBase<T>` 클래스 유지.
- **`VideoManager.ReleaseOrphanedRenderTextures()` 성능 최적화:** 루프 내부에서 $O(N \times M)$으로 반복되던 씬 전수 검색을 루프 밖 1회 $O(N + M)$ 검색으로 최적화하여 씬 전환 시 병목 해소.
- **`ApiRetryUtil` 웹 요청 루프 내 예외 격리:** `UnityWebRequest` 실행 구간을 try-catch로 감싸 네트워크 예외(DNS 실패, 소켓 오류 등) 발생 시에도 재시도 루프가 조기 중단되지 않고 지연 대기 후 정상 재시도하도록 개선.
- **`JsonLoader`의 `.json` 확장자 자동 부착:** `Save`/`SaveAsync`에서 `.json` 확장자 누락 시 자동으로 부착하여 `Load`와의 동작 일관성 확보.

## [26.9.15] - 2026-09-15

### Added
- **`LogRetentionService` 추가(`Runtime/Utils`):** 오래된 로그 파일 정리 책임을 `RootLifetimeScope`에서 분리한 VContainer 엔트리포인트(`IStartable`/`IDisposable`). 로깅 프로바이더 구성("무엇을 어떻게 남길지")과 파일 정리("오래된 것을 언제 지울지")가 한 메서드(`ConfigureLogging`)에 섞여 있던 것을 `ConfigureLogRetention`으로 나눠, 정리 정책을 로깅 설정과 독립적으로 바꿀 수 있게 하고 순수 정리 로직(`CleanupOldLogs`)을 MonoBehaviour나 컨테이너 없이 단위 테스트할 수 있게 함. `LogRetentionServiceTests` 7건 추가(보관 기간 초과 파일 삭제, 최근 파일 보존, 무관한 파일 미삭제, 디렉터리 부재 시 예외 없음, 레거시 GameLog.txt 만료 삭제 및 최근 파일 보존, 파일 잠금 시 예외 격리).

### Changed
- **빌드 환경 파일 로깅을 회전(Rolling) 방식으로 전환(`RootLifetimeScope`):** 단일 `GameLog.txt`에 무한 append하던 `AddZLoggerFile`을 `AddZLoggerRollingFile`로 교체함. 몇 주~몇 달 무중단으로 도는 키오스크에서 로그 파일 하나가 회전/용량 제한 없이 계속 커져 디스크를 잠식하던 문제를 해결함. **날짜(일) 단위 회전 + 개별 파일 10MB 상한**을 적용하여, 하루에도 로그가 많으면 `GameLog_yyyy-MM-dd_000.txt`, `_001.txt`처럼 시퀀스로 분할됨. 로그 레벨·문구·타임스탬프 프리픽스(`yyyy-MM-dd HH:mm:ss | `) 포맷은 기존과 동일하게 유지함. `LogDirectory`, `LogRollingSizeKB`, `LogRetentionDays`를 `protected`로 열어 파생 스코프에서 프로젝트 환경에 맞게 커스텀할 수 있도록 개선함.
- **오래된 로그 파일 자동 정리(보관 기간 30일) 추가:** ZLogger 2.5.10의 rolling provider는 파일을 새로 만들 뿐 오래된 파일을 지우지 않아(보관 개수/기간 옵션 미지원), 회전만으로는 날짜별 파일이 계속 쌓여 디렉터리 총량이 여전히 무한정 커짐. 이를 보완하기 위해 마지막 기록 시각이 30일을 지난 `GameLog_*.txt` 및 이전 버전의 레거시 `GameLog.txt`를 삭제하는 `LogRetentionService`를 추가함. **시작 시 1회 정리 후 24시간마다 반복**하며, 메인 스레드 프레임 드랍(Hitch)을 방지하기 위해 파일 I/O는 **ThreadPool 백그라운드 스레드에서 비동기**로 수행됨. 특정 파일이 외부 프로세스에 의해 잠겨 있어도 전체 정리가 중단되지 않도록 파일 단위로 예외를 격리함. 서비스 수명은 `Application.exitCancellationToken`에 묶여 앱 종료 시 정리됨. (에디터/WebGL은 기존과 동일하게 파일 로깅 대상에서 제외)

## [26.9.7] - 2026-09-07

### Added
- **`ApiManagerBase` 비활동 타임아웃 및 idle 핸들러 가상 메서드(`OnInactivityTimeout`, `OnMoveIdle`) 추가:** `OnEnable` 내부에서 람다식으로 `SendMoveIdleTimeoutLogAsync().Forget()`과 `SendMoveIdleLogAsync().Forget()`을 직접 호출하던 구조를 `protected virtual void OnInactivityTimeout()` 및 `protected virtual void OnMoveIdle()` 가상 메서드로 분리함. 아웃트로(마지막 씬)에서 비활동 타임아웃 발생 시 중도 이탈(`move_idle_timeout`) 대신 정상 관람 완료(`move_idle`)로 집계해야 하는 등, 특정 씬이나 조건별로 로그 전송 방식을 분기해야 할 때 파생 클래스에서 리플렉션 없이 override하여 커스텀할 수 있도록 개선함.
- **외부 API(wavespeed, gpt 등) 호출 및 반환 로깅 규격 지원(`ApiManagerBase`, `RootLifetimeScope`):** 프로젝트 내에서 외부 API를 호출할 때 사내 로깅 서버(`Settings.json`의 `apiUrl`)로 상태 메시지를 전송하는 규칙(`Call API {url}`, `Return OK`, `Return fail`)을 지원함. `RootLifetimeScope`에 `ExternalApiCallEvent(RequestUrl)` 및 `ExternalApiReturnEvent(IsSuccess)` MessagePipe 이벤트를 추가해 디커플링된 이벤트 발행을 지원하며, `ApiManagerBase`에 직접 호출 메서드(`SendExternalApiCallLogAsync`, `SendExternalApiReturnLogAsync`), 가상 핸들러(`OnExternalApiCall`, `OnExternalApiReturn`), 그리고 비동기 작업을 감싸 로그 전송을 자동화하는 래퍼(`ExecuteWithExternalApiLoggingAsync`, null 인자 방어 및 작업 취소 시 실패 로그 유실 방지 처리 포함)를 함께 제공함.

### Changed
- **패키지 설명(`package.json`)에서 WebGL 호환 문구 제거:** `description` 필드에 포함되어 있던 `Windows/WebGL 동시 호환.` 문구를 제거함.

## [26.9.5] - 2026-09-03

### Added
- **`ShutdownScheduleEditor.exe` 원클릭 빌드 메뉴 추가(`Editor/ShutdownScheduleEditorBuilder.cs`, `Tools/Build Shutdown Scheduler Exe`):** `Tools~/ShutdownScheduleEditor`는 self-contained 단일 파일로 게시하면 약 150MB라 git에 커밋하지 않고 필요할 때 로컬에서 `dotnet publish`로 새로 만들어 각 프로젝트의 `StreamingAssets`에 수동으로 복사해 왔음. 이 과정을 Unity 에디터 메뉴 하나로 자동화함(`PackageUpdater`와 동일한 `Tools/` 메뉴 컨벤션).

  패키지 자신의 경로를 하드코딩하지 않고 `PackageInfo.FindForAssembly`로 조회함 — Git 소스로 설치하면 `Library/PackageCache/com.wonjeong.template@<커밋해시>/` 형태라 해시가 패키지 갱신마다 바뀌기 때문. `dotnet` SDK가 PATH에 없으면 명확한 에러로 즉시 중단하고, `dotnet publish`는 표준 출력/에러를 비동기 이벤트로 읽어(동기 `ReadToEnd`가 출력량이 많을 때 일으킬 수 있는 파이프 버퍼 교착을 피함) 동기적으로 대기함. 완료되면 게시 결과물을 호출한 프로젝트의 `Assets/StreamingAssets/ShutdownScheduleEditor.exe`로 덮어쓰기 복사하고 `AssetDatabase.Refresh()`로 반영함.

## [26.9.4] - 2026-09-03

> **⚠️ Breaking:** `InactivityTimer.OnInactivityTimeout`과 `ShutdownScheduler.OnBeforeShutdown`이 `UnityEvent`에서 MessagePipe 메시지(`InactivityTimeoutEvent`/`BeforeShutdownEvent`)로 바뀌었습니다. 두 프로퍼티가 제거되어 더 이상 인스펙터나 `.AddListener`로 연결할 수 없고, 코드에서 `IPublisher<T>`/`ISubscriber<T>`로만 연결 가능합니다.

### Changed
- **`InactivityTimer`/`ShutdownScheduler`를 UnityEvent에서 MessagePipe로 전환:** 두 컴포넌트 모두 `RootLifetimeScope`(`GameLifetimeScope` 프리팹의 자식)가 플레이 시 런타임으로 스폰하는 구조라 인스펙터에 미리 배치할 수 없었고, 결국 항상 코드로만 `.AddListener`를 호출해 왔음. 인스펙터 연결이라는 UnityEvent 고유의 이점이 애초에 없었으므로, 이 프로젝트가 이미 전역 이벤트 표준으로 쓰는 MessagePipe(`InspectorEvent`와 동일한 패턴)로 통일함. `RootLifetimeScope`에 `InactivityTimeoutEvent`/`BeforeShutdownEvent` 두 구조체와 브로커 등록을 추가하고, 각 컴포넌트는 `IPublisher<T>`를 주입받아 `Publish`로 발행함.
- **`ApiManagerBase`가 `InactivityTimeoutEvent`/`MoveIdleEvent`를 직접 구독:** 기존에는 `RootLifetimeScope.ConfigureOptionalComponents`가 `InactivityTimer`와 `ApiManagerBase`가 둘 다 씬에 있을 때 `RegisterBuildCallback`으로 둘을 수동으로 연결했음. 이 글루 코드를 제거하고, 대신 `ApiManagerBase`가 `ISubscriber<InactivityTimeoutEvent>`를 주입받아 `OnEnable`에서 직접 구독(`OnDisable`에서 구독 해제)해 `move_idle_timeout` 로그를 자동으로 보내도록 옮김 — 종료 로그 구독(`Application.wantsToQuit`)과 동일한 생명주기로 관리되어 일관성이 생기고, `RootLifetimeScope`가 두 컴포넌트의 존재 여부를 서로 알아야 할 필요가 없어짐. 일반적인 idle 복귀(예: 콘텐츠 종료 버튼)로 보내던 `move_idle` 로그도 동일한 패턴으로 맞춰, 새로 추가한 `MoveIdleEvent`를 `ApiManagerBase`가 함께 구독함 — 프로젝트 코드는 `ApiManagerBase`를 직접 참조하지 않고 `IPublisher<MoveIdleEvent>.Publish`만 호출하면 됨(기존 `SendMoveIdleLogAsync()` 직접 호출도 계속 지원).

## [26.9.3] - 2026-09-02

### Added
- **프로그램 종료 시 서버 종료 로그 전송 추가(`ApiManagerBase`):** 시작 로그("Program started"/"Program restarted")와 짝이 되도록, 앱이 종료될 때 `Settings.json`의 `apiUrl`로 "Program exited" 상태 메시지를 전송함. `apiUrl`이 비어 있으면 생략하고, 네트워크 자체가 연결되어 있지 않으면 즉시 포기하며, 실패 시 재시도하는 정책은 `ApiRetryUtil`을 그대로 재사용하므로 시작 로그와 동일함.

  `OnApplicationQuit`이 아니라 `Application.wantsToQuit`을 사용함. `OnApplicationQuit`에서 전송을 시작하면 요청은 나가더라도 응답을 받기 전에 프로세스가 사라져 로그가 유실되기 때문. `wantsToQuit`에서 `false`를 반환해 종료를 한 번 보류시키고, 전송이 끝난 뒤 다시 종료를 진행함(전송 성공·실패·시간 초과와 무관하게 `finally`에서 반드시 종료를 재개하므로 로그 때문에 종료가 막히지 않음).

  다만 종료를 보류하는 시간은 짧아야 함 — 사용자가 종료를 기다리는 상황인 데다, OS가 시작한 종료(작업 스케줄러의 `shutdown`, 시스템 종료 등)에서는 Windows가 앱을 기다려주는 시간이 `WaitToKillAppTimeout`으로 제한되어 그 안에 끝내지 못하면 어차피 강제 종료됨. 그래서 시작 로그(3초 x 10회)보다 훨씬 짧은 기본값(1초 x 3회, 전체 상한 5초)을 쓰고, 프로젝트별로 조정할 수 있도록 `ExitLogMaxAttemptCount`/`ExitLogRetryDelaySeconds`/`ExitLogTimeoutSeconds`를 `protected virtual` 프로퍼티로 노출함. 에디터의 플레이 모드 종료는 `Application.Quit()`으로 재개되지 않으므로 `GameCloser`와 동일하게 `EditorApplication.isPlaying = false`로 분기함. 전송이 동기적으로 즉시 끝나는 경우(에디터·네트워크 미연결) 종료 재개가 `wantsToQuit`의 반환보다 앞서지 않도록 한 프레임 양보한 뒤 진행함.

- **예약 종료 스케줄러(`ShutdownScheduler`) 추가:** `Runtime/Core/ShutdownScheduler.cs`를 신설하고 `RootLifetimeScope.ConfigureOptionalComponents`에 기존 선택 매니저와 동일한 `RegisterIfPresentInScene` 패턴으로 자동 등록함(씬에 배치하지 않으면 조용히 비활성이므로 기존 프로젝트에는 동작 변화가 없음). StreamingAssets의 `ShutdownSettings.json`을 읽어 요일별·날짜별 예정 시각에 도달하면, 서버에 종료 로그를 보낸 뒤 Windows `shutdown` 명령으로 PC를 종료함.

  종료를 작업 스케줄러에 전적으로 맡기지 않고 앱이 직접 거는 이유는 **순서를 통제하기 위함**임. 외부에서 종료 신호가 오면 Windows가 앱의 정리를 기다려주는 시간이 `WaitToKillAppTimeout`으로 제한되어, 종료 로그 전송이 그 안에 끝나지 못하면 유실될 수 있음. 앱이 스스로 시각을 판단하면 `shutdown` 명령의 지연 시간(`-t`)만큼 여유를 확보한 뒤 정상 종료 절차를 태울 수 있어 이 경합이 사라짐.

  동작 순서는 마무리 이벤트 실행 → `shutdown` 명령으로 OS 종료 예약 → `Application.Quit()`임. 종료 로그를 이 클래스가 직접 보내지 않고 위의 `ApiManagerBase` 종료 로그 경로에 맡기는 이유는, 양쪽에서 보내면 예약 종료 때만 로그가 두 번 기록되기 때문. `shutdown`이 지연 시간을 두고 OS 종료를 예약하므로 그 사이에 `ApiManagerBase`가 로그를 끝까지 보낼 시간이 확보됨.

  로드는 `JsonLoader.LoadAsync`를 재사용함. 종료 직전에 페이드아웃·저장 등 프로젝트별 마무리를 끼워 넣을 수 있도록 `UnityEvent onBeforeShutdown`을 인스펙터에 노출하고, 런타임 생성 시에도 연결할 수 있게 `OnBeforeShutdown` 프로퍼티로 공개함(`InactivityTimer`와 동일한 패턴).

  예정 시각이 이미 지난 뒤에 앱이 시작된 경우(운영자가 밤에 키오스크를 재시작한 상황 등)에는 그날을 이미 처리한 것으로 표시해 건너뜀 — 그렇지 않으면 켜자마자 다시 꺼져 현장에서 손을 쓸 수 없게 됨. 확인 주기(기본 15초)는 인스펙터로 조정 가능하되 0 이하로 설정해도 프레임마다 도는 폭주가 되지 않도록 1초 하한을 둠. 에디터와 Windows 이외 플랫폼에서는 실제 종료 대신 무엇을 실행했을지만 로그로 남김.

- **종료 스케줄 데이터 구조(`ShutdownSetting`) 추가:** `Runtime/Data/TemplateData.cs`에 `ShutdownDaySchedule`(요일별 `enabled`/`time`), `ShutdownDateOverride`(특정 날짜 `date`/`enabled`/`time`), 이를 담는 `ShutdownSetting`(월~일 + `dateOverrides` + `shutdownArguments`)을 추가함. `Settings.json`에 합치지 않고 StreamingAssets의 **별도 파일 `ShutdownSettings.json`**(이 클래스가 파일의 루트)로 분리한 이유는, 현장에서 종료 시각만 수정할 때 다른 설정 파일을 건드릴 일이 없도록 하기 위함. `dateOverrides`에 등록된 날짜는 그날의 요일별 기본 스케줄보다 우선 적용됨(특정 월요일 하루만 휴무로 지정하거나 시각을 늦추는 용도). `shutdownArguments`는 기본값 `-s -f -t 45`이며, 지연 시간을 두는 것은 종료 로그 전송이 끝날 시간을 확보하기 위함(`-r`로 바꾸면 재부팅).

- **종료 스케줄 편집기(`Tools~/ShutdownScheduleEditor`) 추가:** `ShutdownSettings.json`을 편집하는 독립 실행형 Windows GUI 도구(.NET 8 WinForms). Unity가 설치되지 않은 전시 현장 PC에서도 쓸 수 있도록 Unity 패키지 어셈블리(Runtime/Editor asmdef)와 완전히 분리된 프로젝트로 두었으며, 런타임에는 포함되지 않음. `파일 > 프로젝트에서 열기`로 Unity 프로젝트 루트·`Assets`·`StreamingAssets` 중 어느 폴더를 선택해도 `StreamingAssets/ShutdownSettings.json` 위치를 찾아내고, 파일이 없으면 확인 후 기본값(전 요일 비활성, 월요일 09:10·나머지 요일 17:35)으로 생성함. 요일별 종료 여부·시각, 특정 날짜 재정의(달력 입력 + 중복 날짜 덮어쓰기 확인 + 날짜순 자동 정렬), 종료 명령 인수를 편집할 수 있음. 잘못된 형식이 들어갈 여지를 없애기 위해 날짜 목록은 직접 편집을 막고 입력 줄로만 등록하도록 했으며, 저장 시 이 도구가 다루지 않는 키는 원본 그대로 보존함(루트를 통째로 교체하지 않고 편집 대상 키만 덮어씀).

- **작업 스케줄러 백업 연동(`도구 > 작업 스케줄러 백업`) 추가:** 앱 자체가 멈춰 `ShutdownScheduler`가 동작하지 못하는 경우를 대비해, 예정 시각 +N분(기본 5분)에 PC를 끄는 Windows 작업 스케줄러 항목을 등록·해제하는 기능. 가드 스크립트는 유니티와 무관한 별도 `powershell.exe` 프로세스로 실행되므로 앱이 프리징·크래시 상태여도 동작함.

  작업 스케줄러의 트리거는 "요일 + 시각" 반복은 표현할 수 있어도 **"특정 날짜는 제외"를 표현할 수 없어**, 요일 트리거만 걸면 휴무일로 지정한 날에도 백업이 PC를 꺼버림. 그래서 트리거는 시각을 잡는 역할만 하고 실제 종료 여부는 실행 시점에 `ShutdownBackupGuard.ps1`(등록 시 설정 파일 옆에 자동 생성)이 `ShutdownSettings.json`을 다시 읽어 판단하도록 함 — 특정 날짜 규칙을 바꿔도 작업을 재등록할 필요가 없음(요일·시각 변경 시에는 재등록 필요). 실행 기록은 설정 파일 옆 `ShutdownBackup.log`에 남음.

  가드가 실행 시점에 파일을 다시 읽는 덕분에 "잘못 꺼지는" 방향의 변경(특정 날짜를 휴무로 지정, 요일 끄기)은 재등록 없이 반영되지만, 반대로 시각을 바꾸거나 새로 종료를 켜는 변경은 트리거 자체가 옛날 값이거나 아예 없어 **백업이 조용히 동작하지 않는 상태**가 됨. 이를 눈치채지 못하는 것이 가장 위험하므로, 백업이 등록된 상태에서 스케줄을 저장하면 작업 스케줄러도 갱신할지 물어보고, 수락 시 기존에 등록된 지연 시간(`-DelayMinutes` 값을 되읽음)을 그대로 유지한 채 재등록함.

  등록되는 작업 이름은 `shutdown-backup`이며, 로그온 세션에 의존하지 않도록 `S4U` 로그온 유형("사용자의 로그온 여부에 관계없이 실행" + "암호를 저장하지 않습니다. 이 작업은 로컬 리소스에만 액세스할 수 있습니다")과 `HighestAvailable` 실행 수준("가장 높은 수준의 권한으로 실행")으로 등록함. 자동 로그인이 풀려 있어도 백업이 동작해야 하고, 로컬에서 `shutdown`만 실행하므로 네트워크 자원 접근 제약은 문제가 되지 않음. 이 두 설정은 승격 없이 등록되지 않으므로 등록·해제는 UAC 승격(`ShellExecute`의 `runas`)으로 수행하며, 사용자가 승격을 취소하면(`ERROR_CANCELLED`) 변경 없이 안내만 함. 승격은 출력 리디렉션을 지원하지 않아 실패 시 종료 코드만 표시됨. 상태 조회는 읽기 전용이라 승격 없이 수행함.

  놓친 트리거를 다음 부팅 직후에 따라잡는 `StartWhenAvailable`은 **끔** — 켜져 있어야 할 트리거를 놓쳤다는 것은 그 시각에 PC가 이미 꺼져 있었다는 뜻이므로, 따라잡으면 아침에 켠 키오스크를 그대로 다시 끄는 사고가 남. 종료 시각 + 지연 시간이 자정을 넘기면 트리거가 다음 날로 밀려 가드가 엉뚱한 요일의 스케줄을 보게 되므로 등록 시 막고 안내함.

- **작업 스케줄러 백업 경로에도 종료 로그 전송:** 유니티가 멈춰서 `ApiManagerBase`의 정상 종료 로그 경로를 타지 못한 경우, 가드 스크립트(`ShutdownBackupGuard.ps1`)가 같은 폴더의 `Settings.json`에서 `apiUrl`을 직접 읽어 종료 로그를 전송함. 유니티 프로세스와 무관한 PowerShell 프로세스라 유니티가 멈춘 상태에서도 전송을 시도할 수 있고, 정상 종료 로그와 구분되는 메시지를 쓰므로 두 경로가 겹쳐도 중복 기록되지 않음.

- **종료 로그에 종료 주체 구분 추가(`QuitReason`):** `Runtime/Utils/QuitReason.cs`를 신설함. `Application.wantsToQuit` 자체는 누가 종료를 요청했는지 알려주지 않으므로, 종료를 직접 발동시키는 쪽(`ShutdownScheduler`, `GameCloser`)이 `Application.Quit()` 직전에 자기 이름을 정적 상태에 남기고, `ApiManagerBase`가 종료 로그 전송 시 이를 메시지에 반영함. 아무도 기록하지 않은 채 종료되는 경우(Alt+F4, 창 닫기 버튼처럼 OS가 직접 발생시키는 종료)는 사용자가 직접 닫은 것이므로 기본값 `User`로 남음. 최종적으로 `Program exited (by User)` / `(by GameCloser)` / `(by ShutdownScheduler)` / `(by TaskScheduler)` 네 가지로 구분되어, 서버 로그만 보고도 어떤 경로로 종료됐는지 알 수 있음.

- **종료 스케줄 편집기 exe/창 아이콘 적용:** `Irem_Icon.png`를 16/32/48/256px 멀티 해상도 `app.ico`로 변환해 `ApplicationIcon`으로 등록함. exe 파일 자체의 아이콘(탐색기)과 실행 중인 창의 제목표시줄·작업표시줄 아이콘은 별개라, `Form.Icon`에 exe에 구운 아이콘을 추출해 명시적으로 지정함.

### Fixed
- **종료 스케줄 편집기 레이아웃이 고DPI 모니터에서 깨지던 문제 수정:** PerMonitorV2 DPI 인식이 폰트는 모니터별로 정확히 키워주지만, 코드에 하드코딩된 픽셀 크기(FlowLayoutPanel/GroupBox의 고정 `Height`, `TableLayoutPanel`의 `Absolute` 컬럼, `DateTimePicker`/`NumericUpDown`의 고정 `Width`)는 그대로라 폰트가 커진 모니터에서 라벨이 줄바꿈되거나 값이 잘리는 문제가 있었음(예: "월요일"이 두 줄로 줄바꿈, "09:10"이 "09:1"로 잘림).

  고정 `Height`는 전부 `AutoSize`로 바꾸고, 라벨/체크박스처럼 내용 기반 AutoSize를 지원하는 컨트롤은 `TableLayoutPanel` 컬럼도 `Absolute`에서 `AutoSize`로 바꿔 자동으로 맞춰지게 함. `DateTimePicker`/`NumericUpDown`처럼 내용 기반 AutoSize를 지원하지 않는 컨트롤은 `OnLoad`에서 실제 폰트로 표본 텍스트 폭을 직접 측정(`TextRenderer.MeasureText`)해 `Width`를 계산함.

  다른 DPI의 모니터로 창을 드래그하면 `OnLoad`는 다시 호출되지 않으므로 `OnDpiChanged`를 오버라이드해 폭을 다시 계산하도록 했고, 위쪽 고정 영역(요일별 스케줄 등)이 커진 폰트만큼 늘어나는데 창 자체 크기가 그대로면 `Dock=Fill`인 "특정 날짜" 영역이 밀려 안 보이는 문제가 있어, 고정 영역들의 실측 높이를 합산해 부족하면 창 높이를 직접 늘리도록 함(Windows가 제안하는 `DpiChangedEventArgs.SuggestedRectangle`은 폰트 기준 커스텀 레이아웃까지 정확히 반영하지 못해 그대로 신뢰하지 않음).

  참고로 `AutoScaleMode.Dpi`를 `Program.cs`의 `ApplicationConfiguration.Initialize()`가 이미 설정한 PerMonitorV2와 함께 쓰면 두 스케일링 메커니즘이 충돌해 창이 절반 크기로 줄어드는 것을 실측으로 확인함 — 그래서 `AutoScaleMode`는 건드리지 않고 위 방식으로 해결함.

### Changed
- **저장 시 백업 스케줄러 자동 갱신:** 백업이 이미 등록된 상태에서 저장하면 "갱신할까요?" 확인창 없이 곧바로 함께 갱신하도록 바꿈. 확인창 자체가 깜빡하고 지나치기 쉬운 지점이라, 시각을 바꾸거나 새로 종료를 켠 변경이 백업에 반영되지 않는 사고가 재발했었음. 저장 = 백업도 최신 상태로 확정, 이 규칙 하나만 기억하면 되도록 함(대가로 백업이 등록되어 있으면 저장마다 UAC 승격 창이 뜸).

- **서버 로그 메시지 규칙을 외부 로깅 명세에 맞춰 재정리(Breaking):** 기존 "Program started"/"Program restarted"/"Program exited (by X)" 문자열을 명세가 요구하는 형식으로 전면 교체함. 서버가 이 정확한 문자열로 파싱하므로 이전 값에 의존하는 서버/대시보드 쪽도 함께 갱신해야 함.
  - 시작: `start` / `start (restart)`
  - 종료: `end (by User)` / `end (by GameCloser)` / `end (by Shutdown Scheduler)`
  - 종료(강제): 유니티가 멈춰 작업 스케줄러 백업이 대신 끈 경우만 `end`가 아니라 `end_kill (by Task Scheduler)` — 정상 종료와 강제 종료를 서버 로그만으로 구분하기 위함
  - idle 화면 진입: `move_idle` / `move_idle_timeout`

  `QuitReason`(`Runtime/Utils/QuitReason.cs`)의 문자열 값을 표기 규칙에 맞춰 공백 포함 형태("Shutdown Scheduler")로 바꿨고, `ApiManagerBase`에 idle 로그 전송용 공개 메서드 `SendMoveIdleLogAsync()`/`SendMoveIdleTimeoutLogAsync()`를 추가함. "최초 화면"이 프로젝트마다 다르므로 일반적인 idle 복귀(`move_idle`)는 프로젝트 코드가 해당 지점에서 직접 호출해야 하지만, `InactivityTimer`의 타임아웃(`move_idle_timeout`)은 두 컴포넌트 모두 표준 컴포넌트라 프로젝트마다 다를 이유가 없으므로 `RootLifetimeScope`가 씬에 `InactivityTimer`와 `ApiManagerBase`가 함께 있을 때 자동으로 연결함(`RegisterIfPresentInScene`가 등록 여부를 `bool`로 반환하도록 변경해, 둘 다 있을 때만 연결하도록 판단).

## [26.9.2] - 2026-09-02

### Added
- **비활동 타이머(`InactivityTimer`) 추가:** `Runtime/Core/InactivityTimer.cs`를 신설하고 `RootLifetimeScope.ConfigureOptionalComponents`에 기존 선택 매니저와 동일한 `RegisterIfPresentInScene` 패턴으로 자동 등록함. "최초 화면"이 별도 씬인지 같은 씬의 첫 패널인지는 프로젝트마다 다르므로, 이 컴포넌트는 언제 타임아웃됐는지만 감지하고 실제 복귀 로직은 인스펙터에 노출된 `UnityEvent`(`On Inactivity Timeout`)에 프로젝트가 원하는 메서드를 연결해 구현하도록 함(코드 작성 없이 인스펙터 연결만으로도 사용 가능). 입력 감지는 특정 UI 위에 전체 화면 캐처를 깔아 다른 UI의 입력을 가로채는 부작용을 피하기 위해 New Input System의 전역 이벤트(`InputSystem.onEvent`)를 사용하여, 화면 어디를 눌러도(마우스/터치/키보드) 활동으로 인식함. 타임아웃 이후에는 다음 입력이 들어올 때까지 다시 발동하지 않아 키오스크의 대기(어트랙트) 화면 패턴에 맞음. `Settings.json`에 `useInactivityTimer`(bool) 필드를 추가했으며, 기존에 미사용 상태로 남아있던 `resetTime`(초)을 타임아웃 시간으로 재사용함. `useInactivityTimer`가 `false`이거나 `resetTime`이 0 이하이면 비활성화되어 기존 프로젝트에는 동작 변화가 없음. 같은 그룹으로 예약돼 있던 `warningTime`/`fadeTime`은 이번 범위에 포함하지 않고 향후 경고 단계·전환 연출 기능을 위해 남겨둠. 긴 영상 재생처럼 입력이 없어도 사용자가 실제로는 콘텐츠를 보고 있는 구간까지 타임아웃으로 처리하면 안 되므로, `Pause()`/`Resume()`을 추가해 카운트를 일시 중지할 수 있게 함. `Resume()`은 정지 중 흐른 실제 시간을 그대로 반영하는 대신(재생이 끝나자마자 곧바로 타임아웃되는 것을 막기 위해) 재개 시점을 새 활동으로 취급해 `ResetTimer()`로 카운트를 처음부터 다시 시작함. 설정 로드가 끝나면 타이머 활성 여부와(활성 시) 몇 초로 설정됐는지를 정보 로그로 남겨, 프로그램 시작 시 콘솔만으로 실제 적용된 타임아웃 값을 바로 확인할 수 있게 함. PR 리뷰 반영: (1) `AppSettingsProvider` 미주입 시 `_logger`도 함께 `null`이라 에러 로그 없이 조용히 중단되던 문제를, 다른 매니저와 동일하게 `_logger == null`일 때 `Debug.LogError` 폴백을 추가해 해결함. (2) `onInactivityTimeout`이 `private`이라 코드에서 리스너를 등록할 수 없던 것을, `public UnityEvent OnInactivityTimeout => onInactivityTimeout;` 프로퍼티로 노출함 — 특히 이 컴포넌트를 씬에 미리 배치하지 않고 VContainer로 런타임에 생성해 쓰는 경우 인스펙터에 참조를 미리 꽂아둘 수 없으므로, 이 코드 경로가 유일한 연결 수단이 됨. (3) 리플렉션 없이 외부에서 상태를 확인할 수 있도록 읽기 전용 `IsEnabled`/`IsPaused` 프로퍼티를 추가함. 테스트(`InactivityTimerTests`)도 `onInactivityTimeout` 리플렉션 대신 `OnInactivityTimeout` 프로퍼티를 사용하도록 정리하고, 새로 추가된 미주입 폴백 로그를 각 테스트 코루틴에서 `LogAssert.Expect`로 기대하도록 보강함.

## [26.8.24] - 2026-08-24

### Added
- **프로그램 시작 시 서버 시작 로그 전송(`ApiManagerBase`) 추가:** `Runtime/Network/ApiManagerBase.cs`를 신설하고 `RootLifetimeScope.ConfigureOptionalComponents`에 씬 존재 기반으로 자동 등록함(기존 선택 매니저와 동일한 `RegisterIfPresentInScene` 패턴, 파생 클래스도 다형적으로 탐지됨). `Settings.json`에 `apiUrl` 필드를 추가했으며, 이 값은 `idx_content_device`/`uid` 등 콘텐츠별 쿼리 파라미터가 서버에서 이미 발급되어 `message=` 까지 포함된 URL 형태이므로, 클라이언트는 상태 메시지("Program started"/"Program restarted")만 이어붙여 GET 요청을 보냄. 날짜·시간은 서버가 수신 시점에 자동 기록하므로 클라이언트에서는 보내지 않음. 같은 날 재실행 시 "재시작"으로 구분하기 위해 마지막 전송 성공 날짜를 `PlayerPrefs`에 저장(전송 실패 시에는 갱신하지 않아, 다음 재실행에도 여전히 "시작"으로 기록됨). `apiUrl`이 비어 있으면 아무 동작도 하지 않으며, `Application.internetReachability`로 네트워크 자체가 연결되어 있지 않은 경우(전시장에 인터넷이 아예 없는 콘텐츠) 요청을 시도하지 않고 즉시 포기해 30초(3초 x 10회)를 허비하지 않도록 함. 네트워크는 연결돼 있으나 전송이 실패하는 경우에는 3초 간격으로 최대 10회까지 재시도하고 그래도 실패하면 로그만 남기고 포기하여 전시/키오스크 환경에서 네트워크 장애로 앱 실행이 막히는 일이 없도록 함. 에디터/디벨롭 빌드에서는 매 플레이·테스트마다 서버로 로그가 나가 실제 운영 로그를 오염시키지 않도록 `#if UNITY_EDITOR || DEVELOPMENT_BUILD`로 실제 전송을 생략하고, 대신 무엇을 보냈을지를 동일한 ZLogger 패턴으로 콘솔에 남김. 콘텐츠마다 시작 로그 외에 서로 다른 API를 추가로 호출해야 하는 경우가 있어, 네트워크 확인·재시도·에디터 스킵 정책을 `protected UniTask<bool> SendGetRequestWithRetryAsync(url, logLabel, ct)`로 분리해 `ApiManagerBase`를 상속한 프로젝트별 클래스에서 재사용할 수 있게 함(`Start()`도 virtual이라 override 후 `base.Start()`로 시작 로그를 유지한 채 추가 호출을 덧붙일 수 있음).

- **`JsonLoader`에 동기 `Load<T>`/`Save<T>` 추가:** 비동기 컨텍스트를 쓸 수 없는 초기화 극초반이나 에디터 툴링 코드를 위한 동기 버전. 원격 경로(WebGL/Android URL 기반 StreamingAssets)에서는 동기 I/O 자체가 불가능하므로 `IsRemotePath`로 막고 에러 로그만 남긴 뒤 기본값을 반환함. 그 외 동작(파일 없음 경고, 파싱 실패 시 폴백)은 기존 `LoadAsync`/`SaveAsync`와 동일하게 유지.
- **`UIManager`의 `ButtonSetting.buttonSound` 사운드 연동:** 버튼 클릭 시 `buttonSound`가 비어 있지 않고 `SoundManager`가 씬에 존재하면 `SoundManager.PlaySFX(key)`를 자동 호출하도록 연결함. `SoundManager`는 선택 매니저라 씬에 없을 수 있으므로, `UIManager.Construct`에서 `IObjectResolver.ResolveOrDefault<SoundManager>()`로 조회함(예외 없이 null이 되고, 클릭 시 사운드 재생만 건너뜀). VContainer의 요청/필수 의존성 목록(`ILogger`, `VideoManager`, `AppSettingsProvider`)에 새 필수 파라미터를 추가하는 대신, 컨테이너 자체(`IObjectResolver`)를 주입받아 선택적으로 조회하는 방식이라 `RootLifetimeScope`는 수정할 필요가 없었음.
- **`AppSettingsProvider.GetAsync`의 스레드 안전성 보강:** `_isLoadStarted` 확인과 `_loadTask` 생성이 원자적이지 않아, 서로 다른 스레드에서 동시에 최초 호출이 들어오면 둘 다 확인을 통과해 `LoadAsync`를 중복 시작할 수 있었음. 동기적인 확인·대입 구간만 `lock`으로 묶어 해결함(`await`는 `lock` 블록 안에 쓸 수 없으므로 대기는 잠금 밖에서 수행).
- **에디터/테스트 모드 안전 파괴 유틸리티(`DestroyUtil.SafeDestroy`) 추가:** `Runtime/Utils/DestroyUtil.cs` 신설. `Application.isPlaying` 여부에 따라 `Object.Destroy`/`Object.DestroyImmediate`를 분기해, EditMode 테스트나 에디터 툴링에서 `Destroy`를 호출할 때 발생하던 "Destroy can only be called from the main thread or from Play mode" 경고(및 실제로는 파괴되지 않는 문제)를 방지함. `UIManager.ClearSpriteCache`/`SoundManager.ClearCache`/`VideoManager.ReleaseOrphanedRenderTextures` 등 캐시 해제 경로의 `Destroy` 호출을 모두 교체함.
- **테스트 보강:** `JsonLoaderTests.cs` 신설(동기 Load/Save 정상 동작, 파일 없음, 원격 경로 방어 4건). `UIManagerTests`에 버튼 클릭 시 `buttonSound`가 `SoundManager.PlaySFX`로 실제 전달되는지(로드 실패 로그로 간접 검증), `SoundManager`가 없어도 예외가 나지 않는지 2건 추가. 테스트 어셈블리(`Wonjeong.Template.Tests.asmdef`)가 ZLogger 콘솔 로거를 직접 구성할 수 있도록 `ZLogger.Unity` 참조와 `Microsoft.Extensions.Logging(.Abstractions)`/`ZLogger` 사전컴파일 DLL 참조를 추가함.

### Fixed
- **`SoundManager`의 사운드 로드 실패 처리가 실제로는 도달 불가능했던 문제 수정:** `ExecuteDownloadAsync`가 `www.SendWebRequest().ToUniTask()`의 결과가 실패이면 `www.result` 값을 확인하는 대신 `UnityWebRequestException`을 던지는데, 기존 코드는 이를 잡지 않고 `www.result != Success`만 검사했음 — 즉 의도했던 "실패 시 에러 로그를 남기고 null 반환" 경로가 한 번도 실행되지 못하고, 대신 처리되지 않은 예외가 fire-and-forget 경로에서 콘솔에 그대로 노출되고 있었음(버튼 사운드 연동 테스트를 작성하며 발견함). `UnityWebRequestException`을 잡아 동일한 로그로 남기도록 수정.
- **`UIManagerTests`에 남아있던 오래된 한국어 로그 정규식 수정:** 이전 변경(런타임 로그 영어 통일)으로 `UIManager`의 의존성 누락 메시지가 영어로 바뀌었는데, 회귀 테스트의 `LogAssert.Expect` 정규식(`"의존성이 주입되지 않았습니다"`)이 갱신되지 않아 실패하고 있었음. `"Dependencies were not injected"`로 수정.

### Changed
- **런타임 로그 메시지를 전부 영어로 통일:** `ApiManagerBase`, `GameManagerBase`, `GameCloser`, `UIManager`, `SoundManager`, `FadeManager`의 `ZLog*`/`Debug.Log*` 출력 문자열을 영어로 변경함. 템플릿은 여러 콘텐츠/클라이언트가 소비하므로 콘솔·파일 로그가 국제적으로 읽힐 수 있어야 하기 때문. 코드 주석(XML 문서 포함)은 기존과 동일하게 한국어를 유지함.

### Fixed
- **`ApiManagerBase` 코드 리뷰 반영:** (1) 재시도 대기(`UniTask.Delay`)가 `Time.timeScale`에 종속돼 있어 일시정지 중 재시도 루프가 무한정 멈추던 문제를 `DelayType.UnscaledDeltaTime`으로 수정(FadeManager에서 겪었던 동일한 종류의 소프트락). (2) `FadeManager`/`SoundManager`/`UIManager`/`VideoManager`와 달리 파괴 방지 로직이 없어 씬 리로드마다 시작 로그가 실제로 중복 전송되던 문제를 `Awake()`의 `DontDestroyOnLoad`로 수정. (3) `AppSettingsProvider` 미주입 시 예외가 완전히 무음으로 삼켜지던 문제를 다른 매니저와 동일한 null 체크·폴백 로그 패턴으로 수정. (4) `#pragma warning disable/restore CS1998`이 메서드 전체를 감싸 향후 다른 실수까지 가려질 수 있던 범위를 에디터/디벨롭 빌드 컴파일 변형에만 한정. (5) 재사용 가능한 재시도 로직(`SendGetRequestWithRetryAsync`)을 시작 로그 기능과 분리해 `Runtime/Network/ApiRetryUtil.cs`(정적 유틸리티)로 추출 — 시작 로그를 원치 않는 소비자도 `ApiManagerBase`를 상속하지 않고 바로 호출 가능. (6) `GameManagerBase<T>`와의 일관성을 위해 `ApiManagerBase`를 `abstract`로 변경(프로젝트별 파생 클래스를 씬에 배치하는 것이 정식 사용법). 이에 따라 `Template_Dev`에도 `GameManager`와 동일한 패턴으로 빈 파생 클래스 `ApiManager : ApiManagerBase`를 추가하고, 씬에서 구체 클래스가 없는 `ApiManagerBase`를 직접 참조하던 컴포넌트를 새 클래스로 교체함.

## [26.8.21] - 2026-08-21

### Added
- **`Settings.json`을 통한 목표 프레임 레이트(`targetFrameRate`) 설정 추가:** `Settings` 클래스에 `targetFrameRate` 필드를 추가하고, `GameManagerBase.LoadSettingsAsync`에서 설정 로드가 완료된 시점에 `ApplyFrameRateSettings`(virtual)를 호출해 적용함. 값이 0 이하(미설정)면 아무것도 바꾸지 않아 기존 `QualitySettings` 기본값(품질 레벨별 `vSyncCount`)을 그대로 따르므로 기존 프로젝트에는 동작 변화가 없음. 값을 지정하면 `QualitySettings.vSyncCount = 0`으로 끈 뒤 `Application.targetFrameRate`를 적용함(`vSyncCount`가 켜진 상태로는 `targetFrameRate`가 무시되고 디스플레이 주사율에 종속되기 때문). 전시/키오스크처럼 장시간 구동되는 환경에서 디스플레이 주사율을 넘는 프레임을 그리며 낭비되는 GPU 자원·발열·전력 소모를 줄이는 것이 목적이며, 프로젝트별로 다른 정책이 필요하면 `ApplyFrameRateSettings`를 override하여 재정의할 수 있음.

## [26.7.24] - 2026-07-24

### Added
- **로그 타입별 스택 트레이스 정책(`LogStackTraceConfig`) 전역 적용:** 부팅 시(`RuntimeInitializeOnLoadMethod`) `Application.SetStackTraceLogType`을 로그 타입별로 설정하여, 일반 로그(Info/`LogType.Log`)는 스택 트레이스를 제거(메시지 자체는 콘솔·player.log·파일 로그에 그대로 유지)하고 Warning/Error/Exception/Assert는 스택 트레이스(`ScriptOnly`)를 유지함. 정보성 로그(플레이 기록 등)에 붙던 노이즈 스택을 없애고, 로그마다 발생하던 스택 캡처 비용(CPU 스택 워크 + GC 할당)을 일반 로그에서 제거해 로그가 잦거나 WebGL/모바일 타깃일 때의 프레임 히칭 요인을 줄임. 모든 프로젝트에서 수동 호출 없이 자동 적용되며, 특정 프로젝트가 다른 정책이 필요하면 이후 `SetStackTraceLogType`을 다시 호출해 덮어쓸 수 있음.
- **패키지 일괄 업데이터(`PackageUpdater`) 추가:** 에디터 메뉴 `Tools > Update All Packages`로 프로젝트에 설치된 UPM 패키지를 한 번에 최신화함. Git 패키지는 동일 URL로 재추가해 최신 커밋으로 갱신하고, 레지스트리 패키지는 현재 에디터와 호환되는 최신 버전(`versions.latestCompatible`)으로만 올림(`versions.latest`는 호환성을 무시해 Unity 6 전용 버전까지 끌어오므로 사용하지 않음). BuiltIn/Embedded 패키지는 제외. 이를 담기 위해 Editor 전용 어셈블리 `Wonjeong.Template.Editor`(`Editor/` 폴더)를 신설함.

### Changed
- **ZLogger Unity 콘솔 출력의 수동 스택(`PrettyStacktrace`) 비활성화:** ZLogger의 Unity 콘솔 프로바이더는 스택을 자체적으로 캡처해 메시지에 붙이며, 그 여부를 `RuntimeInitializeLoadType.SubsystemRegistration`(가장 이른 RuntimeInitialize 단계) 시점에 한 번 캐싱해 결정함. 이 때문에 `LogStackTraceConfig`의 실행 시점을 아무리 앞당겨도 ZLogger의 캐싱을 앞지를 수 없어, ZLog* 일반 로그에는 스택 제거가 반영되지 않았음. `RootLifetimeScope.ConfigureLogging`에서 `ZLoggerUnityDebugOptions.PrettyStacktrace = false`로 ZLogger의 수동 스택을 끄고 스택 정책을 Unity 네이티브 `SetStackTraceLogType`에 위임하여 해결함(Unity는 이 값을 런타임에 매 로그마다 읽으므로 캐싱 타이밍과 무관). 결과적으로 `ZLogInformation`은 스택 없이 메시지만, `ZLogWarning`/`ZLogError`는 실제 호출부까지의 스택을 출력함. Warning/Error의 스택은 ZLogger의 정리된 형식 대신 Unity 네이티브 형식으로 표시되며 상단에 ZLogger 프레임이 일부 포함되지만, 실제 호출 라인은 그대로 추적·하이퍼링크됨.

## [26.7.23] - 2026-07-22

### Added
- **`RootLifetimeScope` 공통 씬 컴포넌트 등록 일원화:** 모든 프로젝트에 공통으로 포함되는 `SystemCanvas`, `GameCloser`를 루트 스코프의 `ConfigureCoreComponents`(virtual)에서 등록. 프로젝트별 파생 스코프마다 반복하던 등록 코드를 제거함. 예외적으로 이 컴포넌트들을 쓰지 않는 프로젝트는 해당 메서드를 override하여 제외 가능.
- **선택 매니저 씬 존재 기반 자동 등록:** `FadeManager`/`UIManager`/`SoundManager`/`VideoManager`/`ArduinoManager`는 프로젝트에 따라 쓰거나 안 쓰므로, 스코프가 속한 씬에 존재할 때만 자동 등록하는 `RegisterIfPresentInScene<T>`를 도입(`ConfigureOptionalComponents`). "씬에 배치하는 행위 = 사용 선언"이 되어, 파생 스코프에서 등록을 누락해 발생하던 미주입 NRE와 씬에 없는 컴포넌트를 등록해 컨테이너 빌드가 실패하는 문제를 모두 방지함. 존재 검사는 전역 검색(`FindAnyObjectByType`)이 아닌 스코프 씬의 루트만 대상으로 하여 `RegisterComponentInHierarchy`의 탐색 범위와 일치시킴.
  - **주의:** `UIManager`는 `VideoManager`를 필수 주입받으므로, `UIManager`를 배치하는 씬에는 `VideoManager`도 함께 배치해야 함.

## [26.7.22] - 2026-07-22

> **⚠️ 설치 요구사항 추가:** 본 버전부터 **DOTween**(에셋스토어)이 필수 의존성입니다. DOTween은 UPM/Git 배포가 없어 `package.json`의 `dependencies`로 선언할 수 없으므로, 소비 프로젝트에서 아래 절차를 수동으로 수행해야 합니다.
> 1. 에셋스토어에서 DOTween 임포트 후 셋업 (`Tools > Demigiant > DOTween Utility Panel`)
> 2. 동일 패널에서 **Create ASMDEF** 실행 (`DOTween.Modules` 어셈블리 생성)
> 3. `Player Settings > Scripting Define Symbols`에 `UNITASK_DOTWEEN_SUPPORT` 추가

### Added
- **DOTween 도입:** 연출(트윈) 라이브러리로 DOTween을 채택. `Wonjeong.Template.asmdef`에 `DOTween.Modules`, `UniTask.DOTween` 참조를 추가하여 패키지 코드에서 트윈과 UniTask 연동(`ToUniTask`, `CancellationToken` 전파)을 사용할 수 있게 함. 이후 신규 연출은 `DOxxx(...).SetUpdate(true).ToUniTask(cancellationToken: ct)` 패턴을 표준으로 함.

### Changed
- **`FadeManager` 페이드 로직을 DOTween 트윈으로 전환:** `unscaledDeltaTime` 수동 누적 + `Mathf.Lerp` 루프를 `CanvasGroup.DOFade(...)`로 대체. timeScale=0 소프트락 방지는 `SetUpdate(true)`(독립 업데이트)가 담당하며, `TweenCancelBehaviour.KillAndCancelAwait`로 취소 시 `OperationCanceledException`을 던지게 하여 기존 취소 처리 흐름(페이드아웃 취소 시 입력 차단 해제 등)을 그대로 유지함. 이징은 기존 동작과 동일한 `Ease.Linear`. 기존 회귀 테스트(`FadeManagerTests` — timeScale=0 완료 보장 3건) 통과 확인.
- **`SoundManager` BGM 페이드아웃을 DOTween 트윈으로 전환:** 동일한 방식으로 `AudioSource.DOFade(0f, duration).SetUpdate(true)` 적용. CTS 생성/파기 및 취소 처리 구조는 변경 없음.
- **`FadeManager`의 불필요한 `CanvasScaler` 제거:** 페이드 캔버스에 기준 해상도 1920x1080의 `CanvasScaler`를 붙이고 있었으나, 페이드 이미지는 풀스트레치 앵커(0~1)로 캔버스 전체를 따라가므로 스케일러 유무와 무관하게 모든 해상도에서 화면 전체를 덮음. "특정 해상도 전용"이라는 오해를 부르는 무의미한 설정이므로 제거하고 의도를 주석으로 명시함.

## [26.7.21] - 2026-07-21

> **⚠️ Breaking:** `Settings.json`의 `fontMap` 스키마가 `fonts` 배열로 변경되었습니다. 기존 프로젝트는 아래 "마이그레이션" 항목을 참고하여 JSON을 수정해야 폰트가 적용됩니다.

### Added
- **패키지 메타데이터 정비:** `package.json`에 `dependencies`(`com.unity.addressables`, `com.unity.inputsystem`), `license`, `keywords`, 상세 `description`을 추가. 기존에는 의존성 선언이 전혀 없어 새 프로젝트에 설치 시 컴파일 에러가 발생했음.
- **`README.md` 추가:** 설치 절차(OpenUPM 스코프 레지스트리 → 서드파티 5종 → 본 패키지), 구조 개요, `Settings.json` 스키마 예시, WebGL 제약 표를 문서화. VContainer/UniTask/ZLogger/R3/MessagePipe는 스코프 레지스트리 없이는 해석에 실패하므로 `dependencies`에 넣지 않고 수동 설치 절차로 분리함.
- **`LICENSE.md` 추가:** MIT 라이선스 및 내장 서드파티(RuntimeInspector, Reporter) 고지.
- **`AppSettingsProvider` 추가:** `Settings.json` 로드를 일원화하는 싱글톤 제공자. `RootLifetimeScope`에 등록되며, 공유 소스로 `Task<Settings>`를 사용해 여러 소비자가 같은 프레임에 동시 요청해도 안전하게 결과를 공유함. 호출자별 취소 토큰은 `AttachExternalCancellation`으로 격리하여 한 소비자의 취소가 다른 소비자에게 전파되지 않음.
- **`UIManager.ClearSpriteCache()` 공개 API 추가:** 스프라이트 캐시를 명시적으로 해제하는 수단. 자동 축출(LRU)은 의도적으로 적용하지 않음 — 화면에 표시 중인 `Image`가 참조하는 스프라이트를 임의 파괴하면 해당 UI가 렌더링되지 않는 더 심각한 문제가 발생하기 때문임.

### Changed
- **`Settings.json` 4중 로드 제거:** `GameManagerBase`, `UIManager`, `SoundManager`, `GameCloser`가 각각 독립적으로 동일 파일을 읽던 구조를 `AppSettingsProvider` 주입으로 통합. WebGL에서 HTTP 요청 4회가 1회로 줄고, 로드 완료 시점이 달라 발생하던 초기화 순서 비결정성이 해소됨.
- **설정 로드 시점을 `Awake` → `Start`로 이전:** VContainer의 의존성 주입은 `Awake` 이후에 완료되므로, 주입받은 `AppSettingsProvider`를 `Awake`에서 사용하면 널 참조가 발생함. `UIManager`/`SoundManager`의 로드 호출을 `Start`로 옮기고, 이 과정에서 `UIManager`의 `_fontsLoadedStarted` 이중 가드가 불필요해져 제거됨.
- **`FontMaps` → `FontSetting[]` 스키마 전환:** `font1`~`font9` 고정 필드 9개 + 9-way switch 구조를 배열 기반으로 변경. 폰트 추가 시 3곳(데이터 클래스·로드 호출·키 검증)을 수정해야 하던 것이 JSON 수정만으로 가능해짐. 키 이름도 `font1` 같은 고정값이 아닌 자유 명명(`title`, `body` 등)이 가능함. 기존 `SoundSetting[]`과 패턴이 통일됨.
- **`Reporter`(LogViewer) 위치 이동:** `Runtime/LogViewer/` → `Runtime/ThirdParty/LogViewer/`. RuntimeInspector와 벤더 코드 배치를 통일함. `.meta`를 함께 이동하여 GUID가 유지되므로 프리팹/씬 참조는 영향 없음.

### Fixed
- **`GameManagerBase`의 정적 플래그 미복구 수정:** `_isInstantiated`가 `OnDestroy`에서 해제되지 않아, Enter Play Mode Options에서 Domain Reload를 비활성화한 경우 재생 2회차부터 `GameManager`가 자기 자신을 파괴하던 문제. `SystemCanvas`에 이미 적용되어 있던 `_isOriginal` 패턴을 동일하게 이식함.
- **`JsonLoader`의 널 폴백이 실제로 동작하지 않던 문제 수정:** `where T : new()` 제약과 "Null 발생 방지" 주석에도 불구하고 `JsonUtility.FromJson<T>`의 반환값이 그대로 전달되어, JSON 내용이 비어 있거나 `"null"`일 때 널이 반환될 수 있었음. 두 로드 경로 모두에 `?? new T()` 폴백을 적용함.
- **`GameCloser`의 `_logger?.` 잔재 수정:** 26.5.17에서 ZLogger의 보간 문자열 핸들러(`ref struct`)와 널 조건부 연산자 충돌 때문에 명시적 널 체크로 일괄 변경했으나 1곳이 누락되어 있었음.
- **`SoundManager`의 재생 중 오디오 파괴 문제 수정:** 캐시가 `MAX_CACHE_COUNT`(20)를 넘으면 `Destroy(oldClip)`을 호출했는데, 해당 클립이 `AudioSource.clip`으로 재생 중인지 확인하지 않아 **BGM이 재생 도중 무음으로 끊길 수 있었음**(에러 로그 없이 발생). BGM은 보통 가장 먼저 캐시에 등록되어 축출 1순위가 되므로 실제로 걸리기 쉬운 구조였음. 또한 `Dictionary.Keys.First()`는 열거 순서를 보장하지 않아(`Remove` 후 빈 슬롯 재사용) "가장 오래된 항목 삭제"라는 주석과 달리 사실상 임의 항목을 축출하고 있었음.
  - `_clipCache`에 담기는 키는 `Settings.json`의 `sounds[]` 목록으로 이미 상한이 정해져 있어 무한 증가하지 않으므로, 자동 축출 로직(`ManageCacheCapacity`, `MAX_CACHE_COUNT`)을 제거하고 기존 `ClearCache()` 공개 API로 해제 시점을 호출자가 결정하도록 변경. `UIManager.ClearSpriteCache()`와 동일한 방침.

### Migration
`StreamingAssets/Settings.json`의 폰트 설정을 아래와 같이 변경해야 합니다.

```jsonc
// 변경 전
"fontMap": { "font1": "Fonts/Bold", "font2": "Fonts/Regular" }

// 변경 후 — key는 자유롭게 명명 가능
"fonts": [
  { "key": "font1", "address": "Fonts/Bold" },
  { "key": "font2", "address": "Fonts/Regular" }
]
```
`TextSetting.fontName`이 참조하는 값은 `fonts[].key`입니다. 기존 키 이름(`font1` 등)을 그대로 두면 씬/JSON의 다른 부분은 수정할 필요가 없습니다.

### Removed
- **`LogSaver` 제거:** 더 이상 사용하지 않는 기능이므로 삭제. 로그 파일 저장은 `RootLifetimeScope`의 ZLogger 파일 출력(`AddZLoggerFile`)이 대체하며, SMTP 메일 발송 기능은 폐기됨. 자격증명(`senderEmail`/`senderPassword`)을 `[SerializeField]`로 보관하던 구조가 함께 제거되어 씬/프리팹 직렬화 및 빌드 산출물에 평문 노출되던 위험도 해소됨.
- **`CoroutineData` 제거:** 26.5.17의 UniTask 전면 마이그레이션으로 코루틴이 사라지면서 `WaitForSeconds` 캐시가 불필요해짐. 참조처 없음.
- **`TimestampLogHandler` 제거:** ZLogger의 `SetPrefixFormatter` 기반 타임스탬프 출력과 역할이 중복되며 `Attach()` 호출처가 없어 삭제.
- **`JsonLoader.Load<T>` (동기 버전) 제거:** WebGL에서 원리상 동작 불가하여 에러 로그만 반환하던 데드 코드. 모든 호출부가 이미 `LoadAsync`를 사용 중이므로 API 표면에서 제외.

## [26.7.6] - 2026-07-06
### Added
- **WebGL 플랫폼 지원:** 목표 플랫폼(Windows)의 기존 동작은 유지하면서, 기획 검수용 WebGL 빌드(Play.unity.com 업로드)가 가능하도록 템플릿 전체를 Windows/WebGL 동시 호환 구조로 전환.
- **`ArduinoManager` WebGL 스텁 구현:** WebGL에서 빌드 자체가 불가능한 `System.IO.Ports`(SerialPort)와 `Thread` 사용 코드를 전처리기로 분리하고, 동일한 공개 API를 제공하는 스텁 클래스를 추가. 호출부 코드 수정 없이 컴파일되며, 연결 시도 시 경고 로그만 출력함.

### Changed
- **`JsonLoader` 플랫폼 분기 로드:** StreamingAssets 경로가 URL인 플랫폼(WebGL, Android)에서는 `UnityWebRequest`, 로컬 경로에서는 기존 `File` I/O로 JSON을 로드하도록 분기 처리. 동기 `Load`는 WebGL에서 원리상 불가능하므로 에러 로그 후 기본값을 반환하며, `SaveAsync`는 StreamingAssets가 읽기 전용인 플랫폼에서 저장 불가 가드 추가.
- **`UIManager` / `SoundManager` 비동기 설정 로드 전환:** 동기 `JsonLoader.Load` 호출을 `LoadAsync` 기반으로 전환. `UIManager`는 설정 로드 완료 시점에 폰트 프리로드를 시작하도록 변경.
- **`UIManager` 이미지 로드 WebGL 대응:** Sprite 로드 시 URL 경로면 `UnityWebRequest`, 로컬 경로면 `File` I/O를 사용하도록 `ReadSpriteBytesAsync`로 분리.
- **`RootLifetimeScope` 로깅 분기:** ZLogger 파일 로깅(`AddZLoggerFile`)을 WebGL에서 제외하고 Unity 콘솔 로그만 사용하도록 변경 (브라우저 개발자 도구에서 확인 가능).
- **`LogSaver` WebGL 비활성화:** 로컬 파일 저장 및 SMTP 메일 발송(소켓/스레드 기반)이 WebGL에서 불가능하므로 해당 기능을 전처리기로 비활성화.
- **`GameCloser` WebGL 종료 처리:** 브라우저에서 `Application.Quit()`이 동작하지 않으므로 WebGL 분기에서는 안내 로그만 출력.

### Fixed
- **`SoundManager` 오디오 URI 생성 오류 수정:** 오디오 로드 시 무조건 `file://` 접두어를 붙여 WebGL(이미 `https://` URL)에서 경로가 깨지던 문제를 로컬 경로일 때만 접두어를 붙이도록 수정.
- **`LogSaver` WebGL 메모리 누적 방지:** WebGL에서는 로그를 저장하거나 발송할 수 없어 버퍼가 소비될 곳이 없음에도 `HandleLog`가 계속 등록되어 `_logBuffer`가 세션 내내 무제한으로 쌓이던 문제를, 로그 수집 구독 자체를 건너뛰도록 수정.

## [26.6.2] - 2026-06-02
### Changed
- **`ArduinoManager` DTR 활성화:** `dtrEnable`을 `true`로 변경하여 시리얼 연결 시 DTR 신호를 활성화.
- **씬 로드 로그 출력 주체 이전:** 기존 `Reporter`에서 로드된 씬 이름을 출력하던 방식을 제거하고, `GameManagerBase`의 `SceneManager.sceneLoaded` 이벤트에서 ZLogger로 씬 이름과 로드 모드를 출력하도록 변경.

## [26.5.17] - 2026-05-17
### Added
- **VContainer (DI) 시스템 도입:** 전역 싱글톤(`Instance`) 패턴을 걷어내고 `RootLifetimeScope` 및 `TestLifetimeScope`를 통한 의존성 주입(Dependency Injection) 체계 구축. 아키텍처 결합도 대폭 완화.
- **ZLogger 기반 Zero-GC 로깅 적용:** 기존 `Debug.Log`를 제거하고, 메모리 가비지(GC) 할당이 없는 ZLogger를 코어 시스템 전체에 도입.
- **R3 기반 반응형 스트림 구축:** `ArduinoManager`에 R3(`ObserveOnMainThread`)를 적용하여, 백그라운드 스레드와 유니티 메인 스레드 간의 데이터 전달 시 발생하는 스레드 충돌을 안전하게 방지.

### Changed
- **전면적인 비동기(UniTask) 마이그레이션:** 프레임 드랍의 주범이던 `Coroutine`을 제거하고, `JsonLoader`, `FadeManager`, `UIManager`, `SoundManager`, `VideoManager` 등 파일 I/O 및 연출 로직을 모두 `UniTask`로 전환.
- **`GameCloser` 데이터 주도(Data-Driven) 설계:** 인스펙터 리플렉션(UnityEvent)을 제거하고 Awake 시점에 코드로 이벤트를 직접 바인딩하여 속도 최적화 및 좀비 이벤트 방지.
  - 정규화 좌표(Normalized Coordinates) 기반으로 `Settings.json`을 읽어들여 런타임에 위치, 클릭 횟수, 타임 윈도우, 투명도를 동기화하도록 수정.
- **`SystemCanvas` 캡슐화 및 독립:** 외부 접근을 차단하고 스스로 생명주기(DontDestroyOnLoad)와 최상단 렌더링(Sorting Order 30000)을 관리하도록 변경.
- **입력 시스템(Input System) 충돌 방지:** `GameManagerBase`의 입력을 New Input System으로 통일하고, 씬(Scene)의 구형 EventSystem 모듈과 충돌하지 않도록 처리.
- **리소스 메모리 및 VRAM 누수 방지:**
    - `SoundManager`: 캐시 용량 제한(MAX_CACHE_COUNT) 적용.
    - `VideoManager`: `RenderTexture` 동적 생성 후 파괴 시 완벽한 `Release` 처리.
    - `UIManager`: 비동기 다운로드 이미지(`Sprite`) 및 폰트 `Addressables` 핸들 완전 해제 로직 강화.

### Fixed
- **ZLogger 컴파일 에러 해결:** 보간 문자열 핸들러(`ref struct`)와 Null 조건부 연산자(`?.`) 간의 C# 문법 충돌로 인한 컴파일 에러를 명시적 널 체크(`if (obj != null)`)로 일괄 수정.
- **UI 클릭 이벤트 무시 현상 수정:** 캔버스 동적 생성 시 `GraphicRaycaster` 컴포넌트가 누락되어 클릭(터치)이 씹히는 현상 원천 차단 (`SystemCanvas` 로직 보완).

## [26.4.30] - 2026-05-13
### Changed
- 메서드 복잡도를 개선하여 향후 유지보수를 향상 시킴.
- GetComponent를 TryGetComponent로 변경하여 성능 오버헤드를 방지함.

## [26.4.30] - 2026-04-30
### Changed
- `GameManager`를 `GameManagerBase<T>` 기반의 제네릭 싱글톤 상속 구조로 리팩토링하여 인스턴스 관리 일관성 확보 및 중복 코드 제거

## [26.4.29] - 2026-04-29
### Added
- 런타임 디버깅 및 UI 트랜스폼 조작을 위한 Runtime Inspector & Hierarchy 에셋 템플릿 내장

### Changed
- `GameManagerBase`에 'I' 키를 통한 런타임 인스펙터 토글 기능 추가 및 창 닫힘 감지용 `OnInspectorClosed` 이벤트 브로드캐스트 구현 (컨트롤러 자동 저장 결합도 완화)

## [26.4.21] - 2026-04-21
### Changed
- `GameManager`를 타 프로젝트에서 안전하게 상속받아 확장할 수 있도록 `GameManagerBase` 기반 클래스로 구조 변경
- `ArduinoManager`의 통신 로직을 정비하고, 유연한 재사용을 위해 이벤트 기반 설계(Observer Pattern)로 의존성 완전 분리

## [26.4.17] - 2026-04-17
### Fixed
- 로그 데이터가 100개 이상 누적될 시 `Reporter` UI에서 스크롤바 썸(Thumb)이 0픽셀로 수렴하여 사라지는 렌더링 버그 수정

## [26.3.23] - 2026-03-23
### Fixed
- 씬 전환 시 `TimestampLogHandler`가 이중으로 래핑(Decorator Leak)되어 타임스탬프가 중복 출력되는 버그 수정

## [26.3.12] - 2026-03-12
### Added
- 런타임 로그 캡처 및 로컬 파일 덤프 시 각 로그 메시지에 타임스탬프를 자동 기록하는 기능 추가