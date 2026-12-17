# Settings.json

현장에서 바꾸는 `StreamingAssets/Settings.json`의 키 설명입니다. 개요는 [README](../README.md)에 있습니다.

```json
{
  "useInactivityTimer": true,
  "resetTime": 90,
  "targetFrameRate": 60,
  "focusRestoreDelay": 3,
  "focusRestoreRetryInterval": 3,
  "alwaysOnTop": false,
  "useHardwareDecoding": false,
  "autoRestart": { "enabled": true, "hangRestartSeconds": 30, "restartDelaySeconds": 5 },
  "apiUrl": "https://example.com/api/log?device=1&message=",
  "fonts": [
    { "key": "title", "address": "Fonts/NotoSans-Bold" },
    { "key": "body",  "address": "Fonts/NotoSans-Regular" }
  ],
  "masterVolume": 1.0,
  "soundCategories": [
    { "name": "BGM",       "volume": 0.8, "deviceId": "", "deviceName": "" },
    { "name": "SFX",       "volume": 1.0, "deviceId": "{0.0.0.00000000}.{…}", "deviceName": "Speakers (2- USB Audio Device)" },
    { "name": "Video",     "volume": 1.0, "deviceId": "", "deviceName": "" },
    { "name": "Narration", "volume": 1.0, "deviceId": "", "deviceName": "" }
  ],
  "sounds": [
    { "key": "bgm",   "clipPath": "Sounds/bgm.mp3",   "volume": 0.6 },
    { "key": "click", "clipPath": "Sounds/click.wav", "volume": 1.0 },
    { "key": "guide", "clipPath": "Sounds/guide.wav", "volume": 1.0, "category": "Narration" }
  ]
}
```

- 앱 안에서는 `O` 키 [옵션 패널](USAGE.md#옵션-패널-o-키)의 Settings 탭으로 값을 바꾸고 저장할 수 있습니다. 저장하면 파일 전체를 다시 쓰며(이 문서에 없는 키는 지워지고, 들여쓰기와 줄바꿈 문자는 원래 파일을 따르지만 한 줄로 적은 객체는 여러 줄로 펼쳐짐), 앱을 다시 켜야 적용됩니다.
- 키를 생략해도 오류는 나지 않고 `false`, `0`, 빈 값으로 읽히며, 각 키의 동작은 아래와 같습니다. 모르는 키는 무시합니다. 키 이름은 대소문자를 구분하므로 `ResetTime`처럼 잘못 적으면 오류 없이 생략한 것과 같습니다.
- `Settings.json`을 읽지 못하면(파일 없음, 빈 파일, 끝 쉼표 같은 형식 오류) 오류 로그를 남기고 **비활동 타이머만 켠 대체 설정**(`resetTime` 90초, `AppSettingsProvider.FallbackResetTimeSeconds`)으로 동작합니다. 효과음·폰트·`alwaysOnTop`·`autoRestart`·`apiUrl`은 적용되지 않고 `targetFrameRate`도 값이 없어 수직 동기화가 켜지므로, 콘솔이나 로그 파일에 "Failed to load Settings.json"이 보이면 파일을 고치고 앱을 다시 시작하세요.
- `useInactivityTimer`가 `true`이고 `resetTime`(초)이 0보다 크면 `InactivityTimer`가 활성화됩니다. 둘 중 하나라도 생략하면 꺼집니다(`useInactivityTimer`만 켜고 `resetTime`을 생략하면 경고 로그가 남습니다).
- `targetFrameRate`는 값을 지정하면 `vSyncCount`를 0으로 끄고 해당 FPS로 제한합니다. 0 이하(또는 생략)면 `vSyncCount`를 1로 켜서 프레임을 고정하지 않고 모니터 주사율을 따르며, 이때 품질 레벨의 `vSyncCount`는 쓰지 않습니다. 수직 동기화가 꺼져 있으면 영상처럼 화면 전체가 움직이는 장면에서 찢어짐이 보일 수 있으므로, 이런 앱은 0을 쓰세요. 고주사율 모니터에서는 0일 때 그만큼 더 많이 그리므로, 찢어짐보다 발열·전력 소모가 더 중요하면 30~60 사이 값을 지정하세요. 수직 동기화가 켜져 있으면 `Application.targetFrameRate`가 무시되어 다른 제한이 없으므로, 그래픽 드라이버가 수직 동기화를 강제로 끄면 프레임이 제한되지 않습니다.
- `focusRestoreDelay`(초)는 포커스를 잃은 뒤 첫 복구 시도까지 기다리는 시간, `focusRestoreRetryInterval`(초)은 포커스가 돌아오지 않았을 때 다시 시도하는 간격입니다. 0 이하(또는 생략)면 기본값 3초를 쓰고, 1초 미만 양수는 1초로 올려 적용합니다. 기능을 켜고 끄는 키는 Settings.json에 없고 `F` 키로 전환합니다([창 포커스 복구](USAGE.md#창-포커스-복구-windowfocusrestorer-windows-전용) 참고).
- `alwaysOnTop`이 `true`면 Windows 스탠드얼론 빌드에서 앱 창을 항상 위로 둡니다. 생략하면 `false`(끔)이며, 점검할 때는 `F` 키로 포커스 복구와 함께 끕니다([항상 위](USAGE.md#항상-위-alwaysontop-선택) 참고).
- `useHardwareDecoding`이 `true`면 `UIManager`가 여는 영상(`VideoSetting`)을 그래픽카드의 영상 디코더(Direct3D 11)로 풀어 CPU 사용을 줄입니다. 생략하면 `false`(끔)입니다. mp4(H.264·HEVC) 같은 압축 영상을 여러 개 틀 때 쓰고, 그래픽카드가 풀 수 없는 영상(알파, 홀수 크기, 지원하지 않는 코덱)과 HAP은 켜도 지금처럼 풉니다. 그래픽 API가 Direct3D 11이 아니면 켜도 쓰이지 않으며, 실제로 쓰였는지는 `MediaPlayer.IsHardwareDecoding`으로 봅니다. 코드에서 `MediaPlayer`를 직접 여는 영상은 `MediaOpenOptions.HardwareDecoding`으로 따로 정합니다.
- `autoRestart.enabled`가 `true`면 Windows 스탠드얼론 빌드에서 크래시·강제 종료·응답 없음·Alt+F4 뒤 앱을 다시 켭니다(Alt+F4 재시작은 `F` 키로 끔). 생략하면 꺼짐입니다. `hangRestartSeconds`(응답 없음 판정 시간)는 생략하면 30초, 0이면 응답 없음 감지를 끄고, 10초 미만은 10초로 올립니다. `restartDelaySeconds`는 0 이하(또는 생략)면 5초, 1초 미만은 1초로 올리고 600초보다 크면 600초로 줄입니다([자동 재시작](USAGE.md#자동-재시작-autorestartwatchdog-windows-전용) 참고).
- `apiUrl`은 `ApiManagerBase`가 로그를 보낼 서버 주소입니다. `message=`까지 포함한 전체 주소를 적으면 로그 내용을 뒤에 이어 붙여 GET으로 보냅니다. 생략하면 보내지 않습니다. 옵션 패널 Settings 탭의 글자 칸으로도 바꿀 수 있습니다.
- `fonts`·`sounds`를 생략하면 등록되는 폰트·사운드가 없습니다. `sounds[].volume`을 생략하면 1.0입니다.
- 소리 볼륨은 세 단계로 곱합니다: `sounds[].volume`(소리끼리의 균형) × 카테고리 `volume` × `masterVolume`(전체). 소리가 많을 때 전체나 BGM·효과음·영상만 키우고 줄이려면 소리마다 고치지 말고 `masterVolume` 이나 카테고리 `volume` 을 고칩니다. 모두 0~1이고 생략하면 1.0입니다. 프로젝트 코드가 `SoundManager.SetMasterVolume`·`SetBGMVolume`·`SetSFXVolume` 으로 정한 값은 여기에 한 번 더 곱합니다.
- `soundCategories` 는 소리를 역할(BGM, SFX, 영상, 나레이션 등)로 묶어 카테고리마다 볼륨과 **출력 장치(스피커·사운드 카드)** 를 정합니다. `BGM`·`SFX`·`Video` 는 늘 있으며 생략하면 볼륨 1·Windows 기본 장치로 더해집니다. 이름은 대소문자를 가리지 않고, 이름이 없거나 겹치는 항목은 경고를 남기고 뺍니다. `PlayBGM` 은 늘 BGM 카테고리, `PlaySFX` 는 `sounds[].category`(비우면 SFX, 없는 이름이면 경고 후 SFX) 카테고리로 틉니다. 영상 재생기(`MediaPlayer`·`MediaPlaylist`)는 씬에 `SoundManager` 가 있으면 `SoundCategory`(기본 `Video`, 없는 이름이면 경고 후 Video) 카테고리의 볼륨과 출력 장치를 따릅니다(`sounds[].volume` 대신 재생기의 `Volume` 을 곱함).
- 출력 장치는 옵션 패널 Sound 서브 탭에서 연결된 장치 목록 중에 고르면 `deviceId`(Windows 장치 ID)와 `deviceName` 이 적힙니다. 둘 다 비우면 Windows 기본 장치입니다. 앱을 켤 때 `deviceId` 장치가 없으면 이름이 같은 장치를 쓰고(USB 장치를 다른 단자에 꽂으면 ID가 바뀔 수 있음), 그것도 없으면 경고를 남기고 그 장치가 연결될 때까지 그 카테고리 소리를 내지 않습니다(다른 스피커로 새지 않게). 켜진 뒤 장치를 뽑았다 같은 단자에 다시 꽂으면 이어서 나고, 다른 단자에 꽂아 ID가 바뀌었으면 앱을 다시 켜야 이름으로 다시 찾습니다. `deviceId` 없이 `deviceName` 만 적었는데 그 장치가 없으면 기본 장치로 냅니다. 장치 고르기는 Windows(스탠드얼론·Editor)에서만 되며, 기본 장치가 아닌 장치로 내는 소리는 버퍼를 거쳐 수십 ms 늦게 들립니다.
- `fonts[].address`는 **Addressables 주소**이고, `sounds[].clipPath`는 **StreamingAssets 기준 상대 경로**입니다.
- `fonts[].key`는 자유롭게 명명할 수 있으며 `TextSetting.fontName`에서 이 키로 참조합니다.
