using System;
using System.Collections.Generic;
using UnityEngine;

namespace HuliacDev.Data
{
    // "JSON에서 미지정" 표기 규칙 (JsonUtility는 null·키 없음을 표현하지 못하고, 빠진 필드에 C# 필드 초기값을 남김):
    // - 0이 의미 없는 값인 필드(글자 크기, 재시작 대기 시간 등)는 "0 이하면 미지정"으로 봄. 초기값은 따로 두지 않음.
    // - 0이 정상 값일 수 있는 필드(0이면 끄는 응답 없음 판정 시간 등)는 필드 초기값을 표시값 -1로 두고, 그 값이면 미지정으로 봄.
    // 새 설정 필드를 추가할 때도 이 둘 중 하나를 따르고, 필드 summary에 어느 규칙인지 적을 것.

    [Serializable]
    public class UISettingBase
    {
        public string name;
        public Vector2 position;
        public Vector2 size;
        public Vector3 rotation;
        public Vector3 scale = Vector3.one;
    }

    [Serializable]
    public enum UIImageType
    {
        Simple = 0,
        Sliced,
        Tiled,
        Filled
    }

    /// <summary>
    /// 비정상 종료 시 자동 재시작 설정(AutoRestartWatchdog, Windows 스탠드얼론 빌드 전용).
    /// Settings.json에서 키를 통째로 빼면 enabled가 false라 감시를 띄우지 않음(기존 동작과 같음).
    /// 값은 앱을 시작할 때 감시 스크립트에 넘기므로, 바꾸면 앱을 정상 종료한 뒤 다시 켜야 반영됨.
    /// </summary>
    [Serializable]
    public class AutoRestartSetting
    {
        /// <summary>
        /// "JSON에서 미지정"을 뜻하는 표시값. hangRestartSeconds는 0이 "끔"이라는 정상 값이라 이 값으로 미지정을 구분함.
        /// </summary>
        public const float UnsetValue = -1f;

        /// <summary>true면 앱 시작 시 감시 스크립트를 띄워, 앱이 정상 종료(종료 코드 0)가 아닌 이유로 끝나면 다시 실행함. 생략하면 false(끔).</summary>
        public bool enabled;

        /// <summary>
        /// 창이 Windows에 '응답 없음'으로 판정된 상태가 이 시간(초) 동안 이어지면 강제 종료 후 다시 실행함.
        /// 표시값 -1(생략)을 포함한 음수면 미지정으로 보고 기본값 30초를 쓰며, 0이면 응답 없음 감지를 끔. 10초 미만 양수는 10초로 올려 적용함.
        /// </summary>
        public float hangRestartSeconds = UnsetValue;

        /// <summary>앱이 끝난 뒤 다시 실행하기까지 기다리는 시간(초). 0 이하면 미지정으로 보고 기본값 5초를 씀. 1초 미만 양수는 1초로 올리고, 600초보다 크면 600초로 줄여 적용함.</summary>
        public float restartDelaySeconds;
    }

    // ---------------------- UISettingBase 상속-------------------------------
    
    [Serializable]
    public class ImageSetting : UISettingBase
    {
        public string sourceImage;
        public Color color = Color.white;
        public UIImageType type = UIImageType.Simple;
    }

    [Serializable]
    public class TextSetting : UISettingBase
    {
        public string text;
        public string fontName;
        /// <summary>
        /// 글자 크기. 0 이하면 미지정으로 보고 UIManager가 기존 글자 크기를 유지함
        /// (JSON에서 이 필드를 빼면 기본값 0이 들어오기 때문).
        /// </summary>
        public int fontSize;
        public Color fontColor = Color.white;
        public TextAnchor alignment = TextAnchor.MiddleCenter;
        public bool isBold;
    }

    [Serializable]
    public class VideoSetting : UISettingBase
    {
        public string fileName;
        public float volume;
    }

    [Serializable]
    public class ButtonSetting : UISettingBase
    {
        public ImageSetting buttonBackgroundImage;
        public TextSetting buttonText;
        public string buttonSound;
    }
    
    // --------------------------------------------------------------------

    /// <summary>
    /// 폰트 키와 Addressables 주소의 매핑.
    /// key는 TextSetting.fontName에서 참조하는 이름이며 자유롭게 명명할 수 있음.
    /// </summary>
    [Serializable]
    public class FontSetting
    {
        public string key;
        public string address;
    }

    [Serializable]
    public class SoundSetting
    {
        public string key;
        public string clipPath;
        public float volume = 1.0f;

        /// <summary>
        /// PlaySFX로 틀 때 쓰는 카테고리 이름(soundCategories[].name, 대소문자 무시). 카테고리가 출력 장치와 카테고리 볼륨을 정함.
        /// 비우면 SFX이며, 없는 이름이면 경고를 남기고 SFX로 틂. PlayBGM은 이 값과 상관없이 늘 BGM 카테고리로 틂.
        /// </summary>
        public string category;
    }

    /// <summary>
    /// 소리 카테고리(BGM, SFX, Video, 프로젝트가 더한 나레이션 등). 카테고리마다 볼륨과 출력 장치(스피커·사운드 카드)를 정함.
    /// BGM·SFX·Video는 늘 있으며, Settings.json에서 빼면 볼륨 1·기본 장치로 더해짐.
    /// </summary>
    [Serializable]
    public class SoundCategorySetting
    {
        /// <summary>PlayBGM이 쓰는 카테고리 이름.</summary>
        public const string Bgm = "BGM";

        /// <summary>카테고리를 정하지 않은 PlaySFX가 쓰는 카테고리 이름.</summary>
        public const string Sfx = "SFX";

        /// <summary>영상 재생기(MediaPlayer)가 기본으로 쓰는 카테고리 이름.</summary>
        public const string Video = "Video";

        /// <summary>카테고리 이름. sounds[].category에서 이 이름을 씀(대소문자 무시).</summary>
        public string name;

        /// <summary>이 카테고리 소리 전체에 곱하는 볼륨(0~1). 생략하면 1.</summary>
        public float volume = 1.0f;

        /// <summary>
        /// 출력 장치의 Windows ID(옵션 패널 Sound 서브 탭에서 고르면 적힘). deviceName과 함께 비우면 Windows 기본 장치로 냄.
        /// 앱을 켤 때 이 장치가 없으면 deviceName이 같은 장치를 쓰고(USB 장치를 다른 단자에 꽂으면 ID가 바뀔 수 있음),
        /// 그것도 없으면 경고를 남기고 이 장치가 연결될 때까지 이 카테고리 소리를 내지 않음(다른 스피커로 새지 않게).
        /// 앱이 켜진 뒤 장치를 뽑았다 다시 꽂으면 이어서 냄.
        /// </summary>
        public string deviceId;

        /// <summary>
        /// 출력 장치 이름. 사람이 알아보는 데 쓰고, deviceId가 없거나 그 장치가 없을 때 같은 이름의 장치를 찾는 데 씀.
        /// deviceId 없이 이름만 적었는데 그 이름의 장치가 없으면 경고를 남기고 Windows 기본 장치로 냄.
        /// </summary>
        public string deviceName;

        /// <summary>Windows 기본 장치가 아닌 장치를 골랐는지.</summary>
        public bool HasDevice => !string.IsNullOrEmpty(deviceId) || !string.IsNullOrEmpty(deviceName);

        /// <summary>
        /// 이름이 없거나 겹치는 카테고리를 빼고(앞의 것을 씀), BGM·SFX가 없으면 맨 앞에, Video가 없으면 SFX 바로 뒤에 더한 새 배열을 돌려줌.
        /// 빠진 항목은 skipped에 담아 부르는 쪽이 경고를 남기게 함. configured 배열 자체는 바꾸지 않음.
        /// </summary>
        public static SoundCategorySetting[] WithBuiltIns(SoundCategorySetting[] configured, List<string> skipped = null)
        {
            List<SoundCategorySetting> result = new List<SoundCategorySetting>();
            if (configured != null)
            {
                for (int i = 0; i < configured.Length; i++)
                {
                    SoundCategorySetting category = configured[i];
                    if (category == null || string.IsNullOrEmpty(category.name) || IndexOf(result, category.name) >= 0)
                    {
                        if (skipped != null) skipped.Add(category == null ? null : category.name);
                        continue;
                    }

                    result.Add(category);
                }
            }

            if (IndexOf(result, Sfx) < 0) result.Insert(0, new SoundCategorySetting { name = Sfx });
            if (IndexOf(result, Bgm) < 0) result.Insert(0, new SoundCategorySetting { name = Bgm });
            if (IndexOf(result, Video) < 0) result.Insert(IndexOf(result, Sfx) + 1, new SoundCategorySetting { name = Video });
            return result.ToArray();
        }

        /// <summary>
        /// 이름이 같은(대소문자 무시) 카테고리의 번호. 없으면 -1.
        /// </summary>
        private static int IndexOf(List<SoundCategorySetting> categories, string name)
        {
            for (int i = 0; i < categories.Count; i++)
            {
                if (string.Equals(categories[i].name, name, StringComparison.OrdinalIgnoreCase)) return i;
            }

            return -1;
        }
    }

    [Serializable]
    public class Settings
    {
        public bool useInactivityTimer;
        public float resetTime;

        /// <summary>
        /// 목표 프레임 레이트(FPS). 값을 지정하면 수직 동기화를 끄고 그 FPS로 제한함.
        /// 0 이하(미설정)면 수직 동기화를 켜서(vSyncCount 1) 프레임을 고정하지 않고 디스플레이 주사율을 따르며,
        /// 이때 품질 레벨의 vSyncCount는 쓰지 않음.
        /// 수직 동기화가 꺼져 있으면 영상처럼 화면 전체가 움직이는 장면에 찢어짐이 보일 수 있으므로 이런 앱은 0을 씀.
        /// 고주사율 디스플레이에서는 0일 때 그만큼 더 많이 그리므로, 찢어짐보다 발열·전력 소모가 더 중요하면
        /// 30~60 사이 값을 지정함.
        /// </summary>
        public int targetFrameRate;

        public FontSetting[] fonts;

        /// <summary>
        /// 모든 소리에 곱하는 전체 볼륨(0~1). 생략하면 1. 소리 하나의 최종 볼륨은 sounds[].volume × 카테고리 volume × masterVolume이며,
        /// 여기에 프로젝트가 SoundManager.SetMasterVolume 등으로 정한 값을 한 번 더 곱함.
        /// </summary>
        public float masterVolume = 1.0f;

        /// <summary>
        /// 소리 카테고리별 볼륨과 출력 장치. 생략하면 BGM·SFX 둘이 볼륨 1·Windows 기본 장치로 쓰임.
        /// </summary>
        public SoundCategorySetting[] soundCategories;

        public SoundSetting[] sounds;

        /// <summary>
        /// 프로그램 시작 로그를 전송할 서버 API URL.
        /// idx_content_device, uid 등 쿼리 파라미터가 서버 측에서 콘텐츠별로 이미 발급되어
        /// message= 까지 포함된 형태로 전달되므로, 여기에는 그 URL 전체를 그대로 저장하고
        /// ApiManager가 message 값만 이어붙여 GET 요청을 보냄. 비어 있으면 전송하지 않음.
        /// </summary>
        public string apiUrl;

        /// <summary>
        /// 앱 창이 포커스를 잃은 뒤 첫 복구를 시도하기까지 기다리는 시간(초)(WindowFocusRestorer, Windows 스탠드얼론 빌드 전용).
        /// 0 이하면 미지정으로 보고 기본값 3초를 씀. 1초 미만 양수는 1초로 올려 적용함.
        /// 기능 자체는 앱 시작 시 켜져 있고 ToggleFocusRestore 키(기본 F)로 끄고 켬.
        /// </summary>
        public float focusRestoreDelay;

        /// <summary>
        /// 포커스가 돌아오지 않았을 때 다시 시도하는 간격(초). 0 이하면 미지정으로 보고 기본값 3초를 씀.
        /// 1초 미만 양수는 1초로 올려 적용함.
        /// </summary>
        public float focusRestoreRetryInterval;

        /// <summary>
        /// true면 앱 창을 항상 위(Topmost)로 두어, 나중에 뜬 다른 프로그램 창이 앱 화면을 가리지 않게 함
        /// (WindowFocusRestorer, Windows 스탠드얼론 빌드 전용). 생략하면 false(끔)이며 기존 동작과 같음.
        /// 켜 두면 작업 관리자·오류 창도 앱 뒤에 가려지므로, 점검할 때는 ToggleFocusRestore 키(기본 F)로 포커스 복구와 함께 끔.
        /// </summary>
        public bool alwaysOnTop;

        /// <summary>
        /// true면 UIManager가 여는 영상(VideoSetting)을 그래픽카드의 영상 디코더(Direct3D 11)로 풀어 CPU 사용을 줄임
        /// (MediaOpenOptions.HardwareDecoding). 생략하면 false(끔)이며 기존 동작과 같음.
        /// 그래픽카드가 풀 수 없는 영상(알파, 홀수 크기, 지원하지 않는 코덱)과 HAP은 켜도 지금처럼 풂.
        /// </summary>
        public bool useHardwareDecoding;

        /// <summary>
        /// 크래시·강제 종료·응답 없음으로 앱이 끝나면 다시 실행하는 감시 설정(AutoRestartWatchdog, Windows 스탠드얼론 빌드 전용).
        /// 생략하면 꺼짐이며 기존 동작과 같음.
        /// </summary>
        public AutoRestartSetting autoRestart;
    }
}