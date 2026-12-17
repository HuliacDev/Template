using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using HuliacDev.Data;
using HuliacDev.UI;
using HuliacDev.Utils;
using Object = UnityEngine.Object;

namespace HuliacDev.Tests
{
    /// <summary>
    /// SoundManager의 소리 카테고리(Settings.json의 masterVolume·soundCategories·sounds[].category)를 검증.
    /// <para>
    /// 배경: 소리가 많아지면 하나씩 볼륨을 맞추기 번거롭고, BGM과 효과음을 다른 스피커로 내야 하는 현장이 있음.
    /// 카테고리 볼륨·전체 볼륨이 곱해지는지, 카테고리 효과음이 그 카테고리 소스로 나는지, 장치를 고른 카테고리에 출력 필터가 붙는지 확인함.
    /// 시험 중에 다른 장치로 소리가 나지 않도록 장치 ID는 없는 값을 씀.
    /// </para>
    /// </summary>
    public class SoundManagerCategoryTests
    {
        private const string MissingDeviceId = "{0.0.0.00000000}.{00000000-0000-0000-0000-000000000000}";
        private const float WaitSeconds = 5f;
        // 모노 클립을 2D 스테레오로 틀면 채널마다 1/√2배가 됨
        private const float MonoPanGain = 0.70710678f;

        private GameObject _go;
        private SoundManager _soundManager;
        private AudioClip _clip;

        [SetUp]
        public void SetUp()
        {
            SingletonGuard<SoundManager>.ResetForTesting();

            _go = new GameObject("SoundManagerCategoryTests");
            _soundManager = _go.AddComponent<SoundManager>();
            SoundManagerTestHelper.SetLogger(_soundManager);
            _go.AddComponent<AudioListener>();
        }

        [TearDown]
        public void TearDown()
        {
            if (_go) Object.DestroyImmediate(_go);
            SingletonGuard<SoundManager>.ResetForTesting();
            if (_clip) Object.DestroyImmediate(_clip);
        }

        /// <summary>
        /// 카테고리 목록은 BGM·SFX를 늘 앞에, Video를 SFX 바로 뒤에 두고(있으면 그 자리 그대로), 이름이 없거나 겹치는(대소문자 무시) 항목은 빼고 알려야 함.
        /// </summary>
        [Test]
        public void 카테고리_목록은_BGM과_SFX와_Video를_늘_갖고_잘못된_항목은_뺀다()
        {
            SoundCategorySetting[] omitted = SoundCategorySetting.WithBuiltIns(null);
            CollectionAssert.AreEqual(new[] { "BGM", "SFX", "Video" }, Names(omitted), "생략했을 때 BGM·SFX·Video가 아님");

            List<string> skipped = new List<string>();
            SoundCategorySetting[] configured =
            {
                new SoundCategorySetting { name = "Narration", volume = 0.5f },
                new SoundCategorySetting { name = "sfx", volume = 0.3f },
                null,
                new SoundCategorySetting { name = "" },
                new SoundCategorySetting { name = "NARRATION" },
            };
            SoundCategorySetting[] resolved = SoundCategorySetting.WithBuiltIns(configured, skipped);

            CollectionAssert.AreEqual(new[] { "BGM", "Narration", "sfx", "Video" }, Names(resolved), "빠진 BGM을 앞에, Video를 SFX 뒤에 더하고 나머지 순서를 지켜야 함");
            Assert.AreEqual(0.3f, resolved[2].volume, "적어 둔 SFX 설정을 쓰지 않음");
            Assert.AreEqual(3, skipped.Count, "빈 항목·이름 없음·겹치는 이름을 알리지 않음");
            Assert.AreEqual(5, configured.Length, "넘긴 배열을 바꿈");
        }

        /// <summary>
        /// BGM 볼륨은 sounds[].volume × BGM 카테고리 볼륨 × masterVolume × SetBGMVolume × SetMasterVolume이어야 함.
        /// </summary>
        [Test]
        public void BGM_볼륨은_카테고리와_전체_볼륨을_곱한다()
        {
            _soundManager.ApplyCategorySettings(new Settings
            {
                masterVolume = 0.8f,
                soundCategories = new[] { new SoundCategorySetting { name = "BGM", volume = 0.5f } },
            });
            _clip = AudioClip.Create("bgm", 4410, 1, 44100, false);
            SoundManagerTestHelper.SetCachedSound(_soundManager, "bgm", _clip, 0.5f, null);

            _soundManager.PlayBGM("bgm");
            Assert.AreEqual(0.5f * 0.5f * 0.8f, _soundManager.BgmSource.volume, 0.0001f, "카테고리·전체 볼륨을 곱하지 않음");

            _soundManager.SetBGMVolume(0.5f);
            _soundManager.SetMasterVolume(0.5f);
            Assert.AreEqual(0.5f * 0.5f * 0.8f * 0.5f * 0.5f, _soundManager.BgmSource.volume, 0.0001f, "실행 중에 정한 볼륨을 함께 곱하지 않음");
        }

        /// <summary>
        /// 카테고리를 정한 효과음은 그 카테고리 소스로 나고 카테고리·전체 볼륨을 곱해야 함. 다른 카테고리 소스로는 나지 않아야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 카테고리_효과음은_그_카테고리_소스로_볼륨을_곱해_튼다() => UniTask.ToCoroutine(async () =>
        {
            ExpectMissingSettingsProviderError();
            await SkipIfAudioUnavailableAsync();

            _soundManager.ApplyCategorySettings(new Settings
            {
                masterVolume = 0.5f,
                soundCategories = new[] { new SoundCategorySetting { name = "Narration", volume = 0.5f } },
            });
            _clip = CreateTone();
            SoundManagerTestHelper.SetCachedSound(_soundManager, "voice", _clip, 0.8f, "narration");

            AudioSource narration = _soundManager.GetCategorySource("Narration");
            Assert.IsNotNull(narration, "더한 카테고리의 소스를 만들지 않음");
            AudioLevelProbe narrationProbe = narration.gameObject.AddComponent<AudioLevelProbe>();
            AudioLevelProbe sfxProbe = _soundManager.GetCategorySource(SoundCategorySetting.Sfx).gameObject.AddComponent<AudioLevelProbe>();

            _soundManager.PlaySFX("voice");
            await UniTask.WaitUntil(() => narrationProbe.Blocks > 10 && sfxProbe.Blocks > 10).AwaitWithRealtimeTimeout(WaitSeconds, "오디오 블록이 지나가지 않음");

            Assert.AreEqual(0.8f * 0.5f * 0.5f * MonoPanGain, narrationProbe.Peak, 0.01f, "카테고리·전체 볼륨을 곱하지 않았거나 다른 소스로 남");
            Assert.AreEqual(0f, sfxProbe.Peak, "다른 카테고리 소스로 소리가 남");
        });

        /// <summary>
        /// 없는 카테고리를 정한 효과음은 경고를 남기고 SFX로 틀어야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 없는_카테고리_효과음은_경고하고_SFX로_튼다() => UniTask.ToCoroutine(async () =>
        {
            ExpectMissingSettingsProviderError();
            await SkipIfAudioUnavailableAsync();

            _soundManager.ApplyCategorySettings(new Settings());
            _clip = CreateTone();
            SoundManagerTestHelper.SetCachedSound(_soundManager, "beep", _clip, 1f, "Missing");
            AudioLevelProbe sfxProbe = _soundManager.GetCategorySource(SoundCategorySetting.Sfx).gameObject.AddComponent<AudioLevelProbe>();

            LogAssert.Expect(LogType.Warning, new Regex("Unknown sound category Missing"));
            _soundManager.PlaySFX("beep");
            await UniTask.WaitUntil(() => sfxProbe.Peak > 0.1f).AwaitWithRealtimeTimeout(WaitSeconds, "없는 카테고리 효과음이 SFX로 나지 않음");
        });

        /// <summary>
        /// 장치를 고른 카테고리는 효과음 소스(BGM이면 반복 소스도)에 출력 필터가 붙어야 하고, 그 장치가 없으면 기다린다는 경고를 남겨야 함.
        /// 이름만 적고 그 장치가 없으면 필터 없이 기본 장치로 내야 함.
        /// </summary>
        [Test]
        public void 장치를_고른_카테고리는_그_장치로_보낸다()
        {
            if (!AudioOutputDevices.IsSupported) Assert.Ignore(AudioOutputNative.UnavailableReason);

            LogAssert.Expect(LogType.Warning, new Regex("sound category BGM is not connected"));
            LogAssert.Expect(LogType.Warning, new Regex("No output device named Nowhere Speaker for sound category SFX"));
            _soundManager.ApplyCategorySettings(new Settings
            {
                soundCategories = new[]
                {
                    new SoundCategorySetting { name = "BGM", deviceId = MissingDeviceId, deviceName = "Gone Speaker" },
                    new SoundCategorySetting { name = "SFX", deviceName = "Nowhere Speaker" },
                },
            });

            Assert.IsTrue(_soundManager.BgmSource.TryGetComponent(out AudioOutputRouter loopRouter), "BGM 반복 소스를 장치로 보내지 않음");
            Assert.AreEqual(MissingDeviceId, loopRouter.DeviceId);
            Assert.IsTrue(_soundManager.GetCategorySource("BGM").TryGetComponent(out AudioOutputRouter _), "BGM 카테고리 효과음 소스를 장치로 보내지 않음");
            Assert.IsFalse(_soundManager.GetCategorySource("SFX").TryGetComponent(out AudioOutputRouter _), "없는 이름의 장치인데 기본 장치로 내지 않음");
        }

        /// <summary>
        /// 카테고리를 적지 않으면 BGM·SFX 소스가 자식 오브젝트에 있고 출력 필터는 붙지 않아야 함(기본 장치).
        /// </summary>
        [Test]
        public void 카테고리를_적지_않으면_기본_장치로_낸다()
        {
            _soundManager.ApplyCategorySettings(new Settings());

            Assert.AreNotEqual(_go, _soundManager.BgmSource.gameObject, "BGM 소스가 SoundManager 오브젝트에 있음");
            Assert.IsNotNull(_soundManager.GetCategorySource("BGM"));
            Assert.IsNotNull(_soundManager.GetCategorySource("sfx"), "카테고리 이름을 대소문자 무시로 찾지 않음");
            Assert.IsNull(_go.GetComponentInChildren<AudioOutputRouter>(), "장치를 고르지 않았는데 출력 필터가 붙음");
            Assert.IsFalse(_go.TryGetComponent(out AudioSource _), "SoundManager 오브젝트에 AudioSource가 남음(AudioListener와 같은 오브젝트일 수 있음)");
        }

        private static string[] Names(SoundCategorySetting[] categories)
        {
            string[] names = new string[categories.Length];
            for (int i = 0; i < categories.Length; i++) names[i] = categories[i].name;
            return names;
        }

        /// <summary>
        /// 진폭 1의 440Hz 모노 사인파 클립(1초)을 만듦.
        /// </summary>
        private static AudioClip CreateTone()
        {
            int sampleRate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 48000;
            float[] samples = new float[sampleRate];
            for (int i = 0; i < samples.Length; i++) samples[i] = Mathf.Sin(2f * Mathf.PI * 440f * i / sampleRate);

            AudioClip clip = AudioClip.Create("SoundManagerCategoryTestsTone", samples.Length, 1, sampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        /// <summary>
        /// 오디오 출력이 없거나 오디오 스레드가 돌지 않는 환경이면 건너뜀.
        /// </summary>
        private static async UniTask SkipIfAudioUnavailableAsync()
        {
            if (AudioSettings.outputSampleRate <= 0) Assert.Ignore("Audio output is disabled");

            double dspStart = AudioSettings.dspTime;
            float waitStart = Time.realtimeSinceStartup;
            while (AudioSettings.dspTime == dspStart && Time.realtimeSinceStartup - waitStart < 1f) await UniTask.Yield();
            if (AudioSettings.dspTime == dspStart) Assert.Ignore("Audio thread is not running");
        }

        /// <summary>
        /// DI 없이 생성했으므로 Start에서 설정 제공자 미주입 오류가 출력됨. 프레임을 넘기는 테스트는 이를 예상해 둠.
        /// </summary>
        private static void ExpectMissingSettingsProviderError()
        {
            LogAssert.Expect(LogType.Error, new Regex("AppSettingsProvider was not injected"));
        }
    }
}
