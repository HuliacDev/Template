# TODO

<!-- Template 패키지에서 고쳐야 할 것. 다른 Unity 프로젝트에서 작업하다가 Template의 문제나 개선점을 발견하면 "할 일"에 적는다. -->
<!-- 형식: - [ ] 할 일 — 발견일: YYYY-MM-DD. 공개 저장소이므로 프로젝트 이름 대신 증상과 재현 조건을 일반적으로 적는다. -->
<!-- 고칠 때는 Template의 브랜치 → PR → 머지 흐름을 따르고, 끝나면 [x]로 바꾸고 완료일과 PR 번호를 붙여 "완료"로 옮긴다. -->

## 진행 중

## 할 일

- [ ] 영상 재생기 실기 확인(남은 것): 하드웨어 디코딩(D3D11VA)을 전시 PC에서 오래 틀기, Intel GPU에서 하드웨어 디코딩, 여러 PC 동기화(`SyncToTime`). 하드웨어 디코딩 4K60 H.264 30분 반복 재생은 개발 PC의 NVIDIA GPU와 AMD 내장 그래픽에서 확인함(둘 다 초당 60프레임 유지, 빠진 프레임 1장, 메모리 증가 없음, 2026-12-12). 4K60 HAP·HAP Q, 4K60 HAP 두 개 동시, HAP·Unity 백엔드·하드웨어 디코딩 4K60 H.264를 함께 트는 것은 NVIDIA GPU 개발 PC에서 30초씩 확인함(건너뛴 프레임 0, 2026-12-12)
- [ ] 영상 재생기: Unity 백엔드에서 탐색한 뒤 재생하면 드물게 끝이 아닌데도 `VideoPlayer` 가 끝에 닿았다고 알림(`loopPointReached`). 반복 영상은 약 2초 멈췄다가 처음부터 재생됨. 4K60 H.264에서 탐색 뒤 재생 80번 중 1번, 껐다 켠 뒤 이어 재생 약 190번 중 2~3번. 반복하지 않는 영상이면 `Finished` 가 될 것으로 보임(확인 안 함). FFmpeg 백엔드는 이 알림을 쓰지 않음. 같은 PC에서 다시 재현하려고 탐색 뒤 재생 1100번(반복·반복 안 함, 멈춤 → 50프레임 뒤로 탐색 → 재생 순서 포함)을 돌렸지만 한 번도 나지 않아 고치지 못함. 재현되면 알림 직전 `frameReady` 번호와 `VideoPlayer.frame`·`time` 을 기록해 원인을 볼 것 — 발견일: 2026-12-12

## 완료

- [x] 서드파티 Reporter(D 키 로그 뷰어)·RuntimeInspector(I 키 인스펙터)를 템플릿이 직접 만든 IMGUI 도구(`Runtime/Debugging/`)로 바꿈, 입력 로그에 액션·UI 대상을 붙임, 매니저·서비스 메서드를 프로젝트에서 override할 수 있게 함 — 완료: 2026-12-21 (#129, #130, 26.12.21-1)
- [x] 키보드·마우스·조이스틱 버튼 입력 로그(`InputLogger`), 상태를 주기적으로 보내는 조이스틱이 무입력 타이머를 막던 것 — 완료: 2026-12-18 (#128, 26.12.18-1)
- [x] 영상(MediaPlayer·MediaPlaylist) 소리도 SoundManager 카테고리(기본 Video)의 볼륨과 출력 장치를 따름 — 완료: 2026-12-17 (26.12.17-2)
- [x] 소리 일괄 조절(`masterVolume`, 카테고리 볼륨)과 카테고리마다 출력 장치(스피커·사운드 카드) 고르기, 옵션 패널 Settings 탭을 역할별 서브 탭으로 나눔 — 완료: 2026-12-17 (26.12.17-1)
- [x] 옵션 패널 증감·슬라이더가 보이는 자릿수보다 긴 소수를 setter에 넘겨 저장하던 것(입력 칸·버튼·슬라이더 값을 보이는 자릿수로 반올림해 넘김, 형식과 자릿수는 상수 하나로) — 완료: 2026-12-14 (#124, 26.12.14-1)
- [x] 보관·복사할 빌드를 만드는 임시 빌드 폴더를 Preferences에서 정하게 함(`<폴더>/HuliacDevBuild/<프로젝트 폴더 이름>`, 비우거나 '기본값'이면 `%TEMP%`, 없거나 겹치면 빌드하지 않음) — 완료: 2026-12-13 (#123, 26.12.13-2)
- [x] `Build > Windows Build` 가 프로젝트 루트에 `Build/` 폴더를 만들어 보관·복사 뒤에도 빌드가 남던 것. 보관·복사할 곳이 있으면 `%TEMP%/HuliacDevBuild/<프로젝트 폴더 이름>/` 에 빌드하고 끝나면 지움(실패·건너뜀이면 남기고 위치를 알림, 보관·복사할 곳이 없으면 전처럼 `Build/`) — 완료: 2026-12-13 (#122, 26.12.13-1)
- [x] `ApiManagerBase`: 사내 로그 서버가 503을 돌려주거나 응답하지 않으면 idle·외부 API 로그를 await 한 코드가 재시도 동안 멈추던 것(인스턴스마다 하나인 대기열에 넣고 바로 돌아오며, 호출 순서대로 보내고 상한 100개) — 완료: 2026-12-12 (#121, 26.12.12-7)
- [x] 영상 재생기: `MediaPlaylist` 를 다음 영상을 여는 중에 끄고 열기 시간 제한을 넘겨 켜면 그 항목을 건너뛰거나 목록이 멈추던 것(꺼져 있는 동안 열기 시간 제한을 세지 않음) — 완료: 2026-12-12 (#118, 26.12.12-4)
- [x] 영상 재생기: Unity 백엔드로 연 `MediaPlayer` 의 GameObject를 껐다 켜면 그림이 사라지고 멈추던 것(보던 프레임과 재생 여부로 되돌림). 시험 중에 찾은, Unity 백엔드 영상을 닫은 직후 FFmpeg 백엔드를 처음 열면 Editor가 꺼지던 것도 고침 — 완료: 2026-12-12 (#117, 26.12.12-3)
- [x] Unity 백엔드로 연 영상이 첫 그림 전에 빈 텍스처를 내주어 `MediaPlaylist` 가 시작할 때 한 프레임 검게 그려지던 것 — 완료: 2026-12-12 (#116, 26.12.12-2)
- [x] 옵션 패널: 콜백이 바꾼 같은 탭의 값을 다시 그리는 공개 `OptionsTab.Refresh` 와, 열림·닫힘 알림 `OptionsPanel.OpenChanged` 를 더함 — 완료: 2026-12-12 (#115, 26.12.12-1)
- [x] `JsonLoader.Save`/`SaveAsync` 가 들여쓰기와 줄바꿈 문자를 기존 파일에 맞추고 `float` 을 `1.3` 처럼 짧게 적게 함 — 완료: 2026-12-12 (#115, 26.12.12-1)
- [x] 씬마다 `RootLifetimeScope` 를 두는 구성에서 씬이 바뀌면 D·I·M·O 키가 죽던 것. 실행해서 확인했고, 키뿐 아니라 이벤트(무입력 복귀)도 끊김. 컨테이너가 통째로 정리돼 되살릴 수 없으므로 지원하지 않는 구성으로 정하고, 원인과 고칠 곳을 오류 로그로 알리며 `docs/INSTALL.md` 7번에 VContainerSettings 루트 스코프 구성을 적음 — 완료: 2026-12-12 (#115, 26.12.12-1)
- [x] 루트 스코프가 자동으로 뜨는 프로젝트에서 전체 PlayMode 테스트가 길어지면 로그를 기대하는 테스트가 한꺼번에 실패하던 것. `resetTime` 이 지나 무입력 복귀가 테스트 실행기가 든 씬을 다시 불러온 것이 원인이라, 테스트를 시작할 때 무입력 타이머를 멈춤(`TestRunSetup`) — 완료: 2026-12-12 (#115, 26.12.12-1)
- [x] 옵션 패널에 글자 입력 칸(`AddInput`, 여러 줄 포함), 가린 키 입력 칸(`AddSecretInput`, 눈 버튼으로 보기), 그림 미리보기(`AddPreview`)를 더해 운영자가 설정 JSON 을 직접 열지 않고 글자 값과 화면을 보며 맞추는 값까지 고치게 함. 글자를 적는 중에는 D·I·M·F·O 단축키를 쓰지 않음(`TextInputFocus`) — 완료: 2026-12-08(26.12.8-2)
- [x] 옵션 패널 프로젝트 탭에 서브 탭(`OptionsTab.AddSubTab`)을 넣고, 탭·서브 탭이 많아 줄을 넘으면 좌우로 넘기게 함 — 완료: 2026-12-08(26.12.8-1)
- [x] 옵션 패널 증감 항목의 숫자를 눌러 키보드로 직접 입력(버튼은 유지, 범위 안으로만 자름) — 완료: 2026-12-07(26.12.7-6)
- [x] 운영자가 `O` 키로 여는 옵션 패널(`OptionsPanel`). Settings.json 템플릿 키를 고쳐 저장하면 앱을 다시 켜 적용하고, 프로젝트는 `GameManagerBase.ConfigureOptions` 로 탭·항목을 더함 — 완료: 2026-12-07(26.12.7-5)
- [x] Editor 를 켠 채 패키지를 새 커밋으로 갱신하면 FFmpeg 백엔드 영상이 모두 `Open timed out` 으로 실패하던 것(`HuliacVideo.dll` 이 새 경로에서 한 번 더 올라가 그래픽 장치를 받지 못함). Editor에서 DLL이 두 번 올라왔으면 열자마자 "Restart the Editor" 오류로 알리고 README에 갱신 뒤 재시작을 적음 — 완료: 2026-12-07(26.12.7-4)
- [x] Reporter 로그 뷰어의 스크롤바가 보이지 않던 것. 스크롤바 스킨(`reporterScrollerSkin.guiskin`)이 원본 에셋의 텍스처 GUID를 가리켜 텍스처 8개가 모두 비어 있었음. 지금 이미지의 GUID로 바꿈 — 완료: 2026-12-07
- [x] `ArduinoManager.RebootDeviceAsync` 가 연결 뒤 첫 호출에서 보드를 리셋하지 못하던 것(DTR을 끈 뒤 켜는 순서로 바꿈). 실제 보드(Uno)로 확인 — 완료: 2026-12-07
- [x] `ArduinoManager`: `ReadLine` 이 시간 초과 때 읽던 줄 앞부분을 버리던 것(받은 바이트를 `LineBuffer` 로 나눔), `Send` 가 메인 스레드에서 동기로 쓰던 것(스레드 풀에서 순서대로 씀). 실제 보드(Uno)로 고치기 전·후 확인 — 완료: 2026-12-07 (#106)
- [x] 영상 재생기: HAP 청크를 여러 스레드로 나눠 풀기, 하드웨어 디코딩(D3D11VA) 옵션 `MediaOpenOptions.HardwareDecoding` — 완료: 2026-12-06 (#103)
- [x] 패키지 점검에서 남겼던 항목: `FadeManager` 가 취소를 삼키던 것(완료 여부를 `UniTask<bool>` 로 돌려줌), Build 메뉴 복사가 중간에 실패하면 지난 빌드도 없어지던 것(옆 폴더에 복사한 뒤 바꾸고 대화상자로 알림), 주입받지 않은 `MediaPlayer` 의 실패 로그, FFmpeg 백엔드(길이 모르는 영상·오디오 장치 변경·`CurrentFrame` 문서·스레드 풀 닫기·도메인 리로드 정리), `ArduinoManager` 재부팅 재진입·실패 처리·`Send` 경고·`Thread.Sleep(1)`, `JsonLoader.SaveAsync` 스레드 풀 쓰기, `UIManager` 폰트 종류 경고·`SetButton` 안내, `GameManagerBase.IsOriginal`, `ApiManagerBase` 종료 로그 시간 제한, `UIManagerTests` 버튼 효과음 테스트 2건 — 완료: 2026-12-06 (#102)
- [x] Unity `VideoPlayer` 백엔드가 배속 재생 직후 멈추고 탐색하면 목표 앞 그림에서 탐색을 끝내던 것, FFmpeg 백엔드 4K H.264 반복 지점이 한 프레임쯤 늦던 것(영상 디코더를 비우지 않고 이어 씀), 끝 가까이에서 반복을 켜면 AAC 소리가 잠깐 끊기던 것 — 완료: 2026-12-06 (#100)
- [x] FFmpeg 백엔드 끊김 없는 반복(네이티브가 끝에서 처음으로 되감아 미리 디코딩, 그림·소리 모두)과 `MediaPlaylist` 섞지 않는 전환을 끝나는 프레임에 바로 하도록 고침, 재생 시작·탐색 뒤 첫 그림이 반만 보이던 것 — 완료: 2026-12-06 (#99)
- [x] 영상 재생기(`HuliacDev.Video`): 공통 API + Unity VideoPlayer·FFmpeg(LGPL, WebM·HAP 포함) 백엔드, 네이티브 DLL 포함. 설계 `docs/VIDEO_DESIGN.md`. 1단계 26.12.6-1, 2단계 26.12.6-2, 3단계 오디오 26.12.6-3·HAP 26.12.6-4, 4단계 프레임 추출·통계·외부 시계 26.12.6-5, `MediaPlaylist` 26.12.6-6, 옛 `VideoManager`·`SeamlessVideoLoop` 제거와 `Movie*` → `Media*` 이름 변경 26.12.6-7 — 완료: 2026-12-06 (#92~#98)
- [x] 원격 제어 프로그램으로는 `M` 키로 커서가 보이게 됐는지 알기 어려워, 누를 때마다 화면 위쪽에 `Mouse cursor SHOWN`·`HIDDEN` 을 2초 동안 표시하고 로그에 남김 — 완료: 2026-12-03 (#91)
- [x] PC 예약 종료를 패키지 밖(Huliac Remote)에서 관리하게 되어 `ShutdownScheduler`·`BeforeShutdownEvent`·`QuitReason.ShutdownScheduler`·종료 스케줄 편집 도구(`Tools~/ShutdownScheduleEditor`, `Tools > Build Shutdown Scheduler Exe`)를 지우고 `Build > Windows Build` 를 다시 메뉴 하나로 합침 — 완료: 2026-12-03 (#89)
- [x] 무음 배경 영상을 반복 지점의 멈칫 없이 이어 재생하는 기능(재생기 두 개를 번갈아 쓰는 `SeamlessVideoLoop`)을 패키지에 넣고 `VideoManager.PlaySeamlessLoopAsync` 한 번으로 쓰게 함 — 완료: 2026-11-24 (#87)
- [x] 다중 디스플레이(`Display.Activate`)에서 보조 디스플레이 창이 앞에 있을 때 키 입력이 앱에 들어가는지, 감시가 다시 켠 앱이 포그라운드를 되찾는지 실기 확인. 두 모니터 실기에서 보조 창을 클릭해도 Unity는 포커스를 잃었다고 보지 않았고(`focusChanged` 없음) 키 입력도 들어감. 감시 재시작 뒤 1초에 감지해 3초 뒤 되찾음("Focus returned after 1 restore attempt(s)"), 클릭 없이 단축키가 들음. `FindOwnUnityWindow` 가 보조 창을 고르는 경우도 키 입력에는 문제가 없어 고치지 않음 — 완료: 2026-11-19
- [x] 자동 재시작 감시가 다시 켠 앱이 화면에 보여도 포그라운드가 아니라 한 번 클릭하기 전까지 키 입력이 다른 창으로 가던 것(`Application.isFocused` 는 true라 포커스 복구가 시도하지 않음). 1초마다 실제 포그라운드를 확인해 되찾음. `F` 키 표시의 ON/OFF·감시 상태에 색을 입힘 — 완료: 2026-11-19 (#86)
- [x] 응답 없음 판정 키 이름을 `hangRestartSeconds` 로 되돌림(`autoRestartSeconds` 는 감시 전체의 시간처럼 읽힘, 기본 30초는 유지) — 완료: 2026-11-18 (#85)
- [x] 응답 없음 판정 키를 `autoRestartSeconds` 로 바꾸고 기본값을 30초로 줄임(예전 키 `hangRestartSeconds` 는 새 키가 없을 때만 읽고 경고) — 완료: 2026-11-18 (#84)
- [x] `F` 키 표시 상자가 화면 60%로 고정이라 포커스 줄이 두세 줄로 접히던 것. 상자 너비를 가장 긴 줄에 맞추고 넘치면 글자를 줄여 포커스 줄·감시 줄이 각각 한 줄로 보이게 함 — 완료: 2026-11-18 (#82)
- [x] `F` 키 표시에 자동 재시작 감시 상태(`Watchdog: watching|starting|off`)와 감시가 다시 켜는 경우를 둘째 줄로 추가해, `F`로 꺼도 크래시·응답 없음 재시작은 남는다는 것을 알 수 있게 함 — 완료: 2026-11-18 (#81)
- [x] 숨은 종료 버튼(`GameCloser`)·`closeSetting` 을 없애고 앱 끄기를 Alt+F4로 모음. 자동 재시작 감시가 Alt+F4로 끈 앱도 다시 켜고(종료 코드 76) `F` 키로 포커스 복구와 함께 끄고 켬. 서버 로그를 `start (user restart)`·`start (auto restart)`·`end (Alt + F4)`·`end (Shutdown Scheduler)`·`end_kill (Task Scheduler)` 로 바꿈 — 완료: 2026-11-18 (#80)
- [x] README "프로젝트 코드에서 쓰기"의 `WaitUntilWatchingAsync` 예시가 시간 제한을 `CancelAfter` 로 걸어, 시간이 다 되면 스레드 풀 타이머에서 취소되고 이어지는 코드가 메인 스레드 밖에서 돎(예시 자체는 그 뒤에 Unity API를 부르지 않아 문제없지만, 따라 쓴 프로젝트가 취소 뒤 화면을 바꾸면 메인 스레드 밖에서 Unity API를 부름). 예시를 `CancelAfterSlim`(PlayerLoop에서 취소)으로 바꾸고 이유를 README 표·예시와 메서드 summary에 적음 — 완료: 2026-11-10 (#77)
- [x] 랜선으로 연결하는 아두이노용 통신 클래스가 없어 프로젝트마다 UDP·TCP 코드를 따로 만들던 것. `UdpCommandClient`(명령·응답 확인·재전송)와 `TcpLineClient`(접속 유지·재접속·줄 단위 수신) 추가 — 완료: 2026-11-10 (#76)
- [x] `ArduinoManager` 스캔이 응답 없는 포트마다 핸드셰이크 대기(3초)만큼 늦어지던 것. 모든 포트를 동시에 확인하고, 핸드셰이크 줄을 받은 바이트로 직접 모아 경계에서 잃지 않게 함 — 완료: 2026-11-10 (#75)
- [x] `ArduinoManager` 가 포트를 열 때 리셋되는 보드(Uno·Nano 계열)에 연결하지 못하던 것(핸드셰이크 0.5초 대기 < 부팅 약 1.7초). 실제 장치로 확인 — 완료: 2026-11-10 (#75)
- [x] `VideoManager` 가 프로젝트가 연결한 RenderTexture까지 파괴하던 것 — 완료: 2026-11-10 (#75)
- [x] `Reporter.Update` 가 화면을 닫아 둔 동안에도 매 프레임 FPS 문자열을 만들던 것 — 완료: 2026-11-10 (#75)
- [x] 코딩 스킬 기준 패키지 점검 결과 정리: SoundManager 페이드 취소 NRE, 외부 API 로그가 실제 호출을 늦춤, ArduinoManager 재연결 간격·수동 해제 뒤 재연결, UIManager 버튼 효과음 캐시·Graphic 충돌·raycastTarget, 조용한 실패 로그, ProfilerMarker, 필드 순서·summary·테스트 코드 규칙. JsonLoaderTests 간헐 실패(File.Replace 잠금)는 교체 재시도로 고침 — 완료: 2026-11-10 (#74)
- [x] 감시가 다시 켠 실행인지·이유를 알려 주는 공개 API(`AutoRestartWatchdog.WasRestarted`·`RestartReason`) 추가. 환경 변수 이름을 복사해 읽지 않아도 됨 — 완료: 2026-11-10 (#73)
- [x] 감시가 앱을 지켜보는지 알려 주는 `IsWatching`·`WaitUntilWatchingAsync` 추가(감시가 앱 핸들을 연 뒤 이벤트로 신호), 지켜볼 때만 끝내는 재시작 요청 `TryRequestRestart` 추가 — 완료: 2026-11-10 (#73)
- [x] `ApiManagerBase` 가 종료 로그를 보낸 뒤 인수 없는 `Application.Quit()` 으로 끝내 종료 코드가 0으로 바뀌던 것. `QuitReason.ExitCode` 로 끝내도록 고침 — 완료: 2026-11-10 (#73)
- [x] `VideoManager.PrepareAndPlayAsync` 가 재생을 시작했는지 `UniTask<bool>` 로 돌려주도록 바꿈 — 완료: 2026-11-10 (#73)
- [x] 더 이상 빌드하지 않는 WebGL 코드 삭제(`ArduinoManager` 스텁, `GameCloser` 분기, 파일 로깅 조건, 주석). Android도 쓰는 URL 경로 처리는 유지 — 완료: 2026-11-04 (#72)
- [x] README를 코드와 대조해 정리: Api Compatibility Level 안내를 `.NET Framework`로, 빠져 있던 DOTween 설치 단계와 예약 종료·`apiUrl` 설명 추가, 없는 `Runtime/Logging` 폴더와 `AppSettings` 타입, 프로젝트 스코프 예시, 키를 생략했을 때의 동작 등 수정 — 완료: 2026-11-04
- [x] 어느 코드도 읽지 않아 `Settings.json` 에 적어도 효과가 없던 `Settings.warningTime`·`fadeTime` 제거 — 완료: 2026-11-04 (#71)
- [x] `targetFrameRate` 를 지정하면 수직 동기화가 꺼져 영상처럼 화면 전체가 움직이는 장면에 찢어짐이 보일 수 있고, 0 이하면 아무것도 바꾸지 않아 품질 레벨의 `vSyncCount` 가 0일 때 프레임 제한이 전혀 없던 것(빌드에서 1000프레임 이상). 0 이하면 수직 동기화를 켜도록 바꿈 — 완료: 2026-11-04 (#70)
- [x] Build 메뉴 항목(Windows 빌드 후 보관, 설정...)과 빌드·압축·복사 중에 뜨는 대화상자·진행 표시·복사 확인 창이 한국어였던 것. 메뉴를 Build > Windows Build / Build > Setting으로, 창 문구를 영어로 바꿈(Preferences 화면과 BuildInfo.txt는 그대로) — 완료: 2026-11-03 (#69)
- [x] 런타임 로그는 영어인데 에디터 메뉴(`[BuildMenu]`·`[PackageUpdater]`·`[ShutdownScheduleEditorBuilder]`) 콘솔 로그, Reporter 경고 한 줄, 작업 스케줄러 백업 스크립트 로그가 한국어로 섞여 있던 것. 영어로 통일(UI 문구와 BuildInfo.txt 항목 이름은 그대로) — 완료: 2026-11-03 (#68)
- [x] Build 메뉴가 BuildInfo.txt의 git 상태를 빌드가 끝난 뒤 읽어, 빌드 중 URP가 다시 쓴 URP 에셋의 셰이더 필터 값(`m_Prefilter…`)까지 "커밋하지 않은 변경"으로 적던 문제. 빌드 전에 읽어 둔 값을 쓰도록 바꾸고, 그 값은 한 번 커밋하면 다시 생기지 않는다는 안내를 README에 적음 — 완료: 2026-11-03 (#67)
- [x] README 자동 재시작 절에 재시작을 기다리는 동안 앱을 직접 켜면 어떻게 되는지가 없던 것. Force Single Instance 때문에 감시가 실행한 두 번째 앱이 바로 정상 종료되고 예전 감시도 끝나며, 끄면 앱이 두 개 뜬다는 설명을 추가(실제 빌드로 종료 코드 0 확인) — 완료: 2026-11-03 (#66)
- [x] 빌드를 Build Settings에서 손으로 만들고 버전 관리용 보관과 현장 PC로 옮길 복사를 따로 하던 것을 **Build > Windows 빌드 후 보관** 메뉴로 묶음(빌드 보관 폴더에 빌드마다 `<YYMMDD>-<N>` 폴더로 zip·`BuildInfo.txt`, 복사 폴더에 항상 최신 빌드 복사, 두 경로와 복사 방식은 Edit > Preferences > HuliacDev Build에서 PC별로 정함) — 완료: 2026-11-03 (#65)
- [x] `Tools > Update Stack Packages`가 UPM 패키지만 올려 ZLogger·R3의 UPM 연동 레이어와 NuGet 구현 DLL 버전이 어긋나고, 패키지를 하나씩 올리다 도메인 리로드로 순서가 끊겨 여러 번 실행해야 하던 문제. UPM은 한 번에 올리고 이어서 NuGet Updates 탭의 패키지도 올림(의존성이 내려가는 경우를 위해 반복 확인) — 완료: 2026-11-03 (#65)

- [x] 현장용 빌드가 크래시·강제 종료·응답 없음으로 끝나도 다시 켜지지 않던 문제. 앱이 시작할 때 숨은 PowerShell 감시 스크립트를 띄워 종료 코드가 0이 아니거나 응답 없음이 이어지면 다시 실행하는 `AutoRestartWatchdog` 추가(`Settings.json`의 `autoRestart`로 켬, 숨은 종료 버튼·예약 종료·창 닫기는 다시 켜지 않음) — 완료: 2026-11-03 (#64)

- [x] 전송 전 인터넷 확인이 `Application.internetReachability`(네트워크 어댑터 연결 여부)만 봐서, 공유기에는 연결됐지만 인터넷이 끊긴 경우(작업 표시줄 지구본 아이콘)에도 `Reachable`로 나오고 로그 전송이 재시도를 다 돈 뒤에야 실패하던 문제. Windows의 인터넷 판정(`GetNetworkConnectivityHint`)을 함께 보고, 판정이 틀리는 망을 위해 시작 로그가 판정과 다르게 서버에 닿으면 그 판정을 무시하도록 함. 시작 로그가 실패하면 idle·외부 API 로그를 5분에 한 번 거르지 않고 보내 다시 확인함 — 완료: 2026-10-30 (#63)

- [x] `SoundManager.PlaySFX`가 처음 트는 클립은 StreamingAssets에서 읽어 디코드한 뒤에야 재생되고 미리 불러오는 API가 없어 앱을 켠 뒤 첫 재생이 읽는 시간만큼 늦던 문제와, 읽는 중에 `StopSFX`를 불러도 읽기가 끝나면 그대로 재생되던 문제. 클립을 미리 읽어 캐시에 넣는 `PreloadAsync(key, token)`을 추가하고, `StopSFX` 호출 횟수로 로드를 기다리던 SFX 요청을 건너뛰도록 함 — 완료: 2026-10-19 (#62)

- [x] 여러 프로그램을 함께 켜면 창이 뜨는 순서가 보장되지 않아 나중에 뜬 다른 프로그램 창이 앱 화면을 가리던 문제. `Settings.json`의 `alwaysOnTop`으로 앱 창을 항상 위로 두는 옵션을 추가하고(기본 끔), `F` 키가 포커스 복구와 함께 끄고 켜도록 함 — 완료: 2026-10-16 (#61)
- [x] Settings.json을 읽지 못해 대체 설정에 `closeSetting`이 없으면, SystemCanvas 프리팹의 숨은 종료 버튼 기본값(화면 가운데, 흰색 불투명 150x150)이 최상단 캔버스에서 모든 화면의 가운데 터치를 가리고 연타하면 앱이 꺼지던 문제. 프리팹 기본값을 README 예시와 같은 좌상단·투명으로 바꿈 — 완료: 2026-10-12 (#60)
- [x] `JsonLoader.TryLoadAsync`(그리고 `LoadAsync`)가 로컬 파일이 없으면 취소 토큰을 확인하지 않고 기본값을 돌려주던 문제. 메서드 시작에서 `cancellationToken.ThrowIfCancellationRequested()`로 확인하도록 수정 — 완료: 2026-10-12 (#60)
- [x] `ApiRetryUtil.GetTextWithRetryAsync`가 요청에 시간 제한이 없어 응답하지 않는 서버를 무기한 기다리고, 성공할 때마다 Information 로그를 남기던 문제. 시도별 제한 시간 `attemptTimeoutSeconds`(기본 10초)와 성공 로그 수준 `successLogLevel`을 추가함(`SendGetRequestWithRetryAsync`는 중복 로그 우려로 그대로 둠) — 완료: 2026-10-12 (#60)
- [x] `WindowFocusRestorer`를 꺼 둔 상태에서도 "Will bring the window back" 로그가 남고 켜짐·꺼짐을 화면에서 알 수 없던 문제. 꺼진 상태의 로그 문구를 따로 두고, 토글하면 화면 위쪽에 상태를 2초 동안 표시함(`StatusMessageOverlay`) — 완료: 2026-10-12 (#60)
- [x] (추정) `WindowFocusRestorer`가 응답 없는 포그라운드 창의 스레드에 `AttachThreadInput`을 붙이면 앱 메인 스레드도 함께 멈출 수 있던 문제. 붙이기 전에 `IsHungAppWindow`로 확인해 응답 없는 창이면 붙이지 않음(현장 재현은 못 함) — 완료: 2026-10-12 (#60)
- [x] `RootLifetimeScope.ConfigureMessagePipe`가 `options`를 파생 클래스에 넘기지 않아 프로젝트 브로커를 더하려면 등록 목록 전체를 복사해야 했던 문제. 템플릿 브로커 등록 뒤 호출하는 훅 `ConfigureProjectMessageBrokers(IContainerBuilder, MessagePipeOptions)`를 추가함 — 완료: 2026-10-12 (#60)
- [x] `JsonLoader.LoadAsync`가 파일 없음·형식 오류에도 `new T()`를 돌려줘, `Settings.json`이 깨지면 비활동 복귀·효과음이 조용히 꺼지고 일부러 끈 것과 구별되지 않던 문제. 읽기 결과를 `(bool isSuccess, T data)`로 돌려주는 `TryLoadAsync`를 추가하고, `AppSettingsProvider`가 실패 시 오류 로그와 비활동 타이머(90초)를 켠 대체 설정을 쓰도록 함 — 완료: 2026-10-10 (#59)
- [x] `JsonLoader.SaveAsync`가 대상 파일을 바로 덮어써 저장 도중 끊기면 파일이 비거나 잘리던 문제. 임시 파일(`.tmp`)에 쓰고 `Flush(true)` 뒤 `File.Replace`로 교체하도록 수정(실패·취소 시 기존 파일 유지) — 완료: 2026-10-10 (#59)
- [x] `JsonLoader.LoadAsync`가 취소를 삼키고 `new T()`를 돌려줘 파괴된 호출부가 초기화를 이어가던 문제. `LoadAsync`·`TryLoadAsync`·`SaveAsync`가 `OperationCanceledException`을 다시 던지도록 수정 — 완료: 2026-10-10 (#59)
- [x] `JsonLoader.SaveAsync`/`Save`가 쓰기 실패를 호출자에게 알리지 않던 문제. `UniTask<bool>`/`bool`로 성공 여부를 반환하도록 수정 — 완료: 2026-10-10 (#59)
- [x] `Runtime/ThirdParty/LogViewer/Reporter/Test.meta`가 빈 폴더의 .meta라 git URL로 패키지를 받을 때마다 경고가 나던 문제. 쓰지 않는 폴더라 .meta 삭제 — 완료: 2026-10-10 (#59)
- [x] `GameCloser`의 "제한 시간 안에 N번 누르면 동작" 판정을 공개 순수 클래스 `ConsecutiveClickCounter`로 분리해 운영자용 숨은 버튼에 재사용할 수 있게 함(GameCloser 동작은 같음) — 완료: 2026-10-10 (#59)
- [x] `ApiRetryUtil`에 응답 본문을 돌려주는 `GetTextWithRetryAsync` 추가. 기본값으로 에디터·Development 빌드에서도 실제 전송하고, `skipInEditorAndDevelopmentBuild`로 건너뛸 수 있음 — 완료: 2026-10-10 (#59)
- [x] `TemplateInputActions`의 디버그 단축키(`D`·`I`·`M`·`F`)가 조합 없는 문자 키라 키보드형 바코드·QR 스캐너 입력과 겹치는 문제. 스캐너를 쓰는 특수한 경우에만 해당하므로 기본 바인딩은 유지하고, 해당 프로젝트는 `RootLifetimeScope.ConfigureInputBindings`를 override해 Ctrl 조합 등으로 바꾸기로 함(26.10.10-1에서 추가, README에 예시) — 완료: 2026-10-10 (코드 변경 없음)
- [x] `RootLifetimeScope.ConfigureWindowFocus`의 summary 주석이 "Settings.json의 useFocusRestore가 true일 때만 동작(기본값 꺼짐)"이라고 적혀 있으나, 실제로는 `useFocusRestore` 키가 없고 Windows 스탠드얼론 빌드에서 시작 시 켜지며 `F` 키(ToggleFocusRestore)로 끄고 켬. 주석을 보고 설정 파일에 `useFocusRestore`를 찾거나 기본값이 꺼져 있다고 오해할 수 있으니 실제 동작에 맞게 고칠 것 — 완료: 2026-10-10 (#58)
- [x] 패키지 전체 코드 주석을 실제 동작과 대조해 틀린 설명 정리: 삭제된 `GameManagerBase<T>` 참조, 실제와 다른 호출 경로·이벤트 발행 시점·로그 출력 방식, `PacketUtility`의 "박싱 없음" 설명(제네릭 Marshal API도 내부에서 박싱함), `DestroyUtil`의 Destroy 시점·오류 메시지, SoundManager·UIManager의 캐시·볼륨 설명, 테스트 주석 2건, README·package.json의 `ApiRetryUtil` "지수 백오프" 표기(실제는 고정 간격) — 완료: 2026-10-10 (#58)
- [x] Windows 전시 PC에서 알림·업데이트 창·다른 프로그램이 포커스를 가져가면, 키보드형 바코드·QR 스캐너 입력이 누가 화면을 터치할 때까지 앱에 들어오지 않음(Input System Background Behavior로는 해결 불가). 포커스를 잃으면 설정 시간 뒤 창을 다시 앞으로 가져오는 `WindowFocusRestorer` 추가(시작 시 켜짐, `F` 키로 끄고 켬, Settings.json은 타이밍만), 단축키를 프로젝트에서 바꾸는 `ConfigureInputBindings` 추가 — 완료: 2026-10-10 (#57)
- [x] Reporter 로그 뷰어의 `Clear()`가 `cachedString`을 비우지 않아, 줄마다 시각 접두사가 붙는 로그 환경에서 사전이 앱 실행 내내 커짐(로그를 많이 남기는 앱에서 하루 수십 MB, 사전 크기 변경 시 순간 끊김). `Clear()`에서 함께 비우도록 수정 — 완료: 2026-10-10 (#57)
- [x] `TemplateInputActions.cs` 생성 헤더가 Input System 1.14.2 기준으로 남아 있어, 패키지가 요구하는 1.19.0으로 로컬 경로 참조하면 열 때마다 파일이 다시 생성돼 변경으로 잡힘. 1.19.0 기준으로 다시 생성한 파일을 커밋 — 완료: 2026-10-09 (#56)
- [x] `VideoManager.WireRawImageAndRenderTexture`가 영상용 RenderTexture를 24비트 깊이 버퍼와 함께 만들어, 깊이 테스트가 없는 영상 표시에 VRAM만 낭비함(1920x1080 기준 장당 약 8MB 이상). 깊이 0으로 생성하도록 수정 — 완료: 2026-10-09 (#55)
