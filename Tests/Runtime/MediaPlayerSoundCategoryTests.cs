using System;
using System.Collections;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.TestTools;
using HuliacDev.Data;
using HuliacDev.UI;
using HuliacDev.Utils;
using HuliacDev.Video;
using Object = UnityEngine.Object;

namespace HuliacDev.Tests
{
    /// <summary>
    /// 영상 소리가 SoundManager 카테고리(기본 Video)의 볼륨과 출력 장치를 따르는지 검증.
    /// <para>
    /// 배경: 영상 소리도 BGM·효과음처럼 전체 볼륨으로 한꺼번에 맞추고, 다른 스피커로 내야 하는 현장이 있음.
    /// 장치 테스트는 다른 장치로 소리가 나지 않도록 없는 장치 ID를 씀(네이티브는 장치가 생길 때까지 받은 소리를 버퍼에 담아 둠).
    /// 볼륨 테스트는 기본 장치로 작은 시험음이 남(다른 영상 소리 테스트와 같음).
    /// </para>
    /// </summary>
    public class MediaPlayerSoundCategoryTests
    {
        private const string MissingDeviceId = "{0.0.0.00000000}.{00000000-0000-0000-0000-000000000000}";
        private const string ToneFile = "audio_tone_aac.mp4";
        private const float WaitSeconds = 10f;
        // 꺼냈다고 볼 소리 양(48kHz 기준 0.1초)
        private const long SomeFrames = 4800;

        private GameObject _soundGo;
        private GameObject _playerGo;
        private SoundManager _soundManager;
        private MediaPlayer _player;
        private int _savedTargetFrameRate;
        private int _savedVSyncCount;

        [SetUp]
        public void SetUp()
        {
            _savedTargetFrameRate = Application.targetFrameRate;
            _savedVSyncCount = QualitySettings.vSyncCount;
            SingletonGuard<SoundManager>.ResetForTesting();

            _soundGo = new GameObject("MediaPlayerSoundCategoryTestsSound");
            _soundManager = _soundGo.AddComponent<SoundManager>();
            SoundManagerTestHelper.SetLogger(_soundManager);
            _soundGo.AddComponent<AudioListener>();
            _playerGo = new GameObject("MediaPlayerSoundCategoryTestsPlayer");
            _player = _playerGo.AddComponent<MediaPlayer>();
        }

        [TearDown]
        public void TearDown()
        {
            Application.targetFrameRate = _savedTargetFrameRate;
            QualitySettings.vSyncCount = _savedVSyncCount;
            if (_playerGo) Object.DestroyImmediate(_playerGo);
            if (_soundGo) Object.DestroyImmediate(_soundGo);
            SingletonGuard<SoundManager>.ResetForTesting();
        }

        /// <summary>
        /// 카테고리 출력은 카테고리 volume × masterVolume × SetMasterVolume(음소거면 0)과 고른 장치여야 하고,
        /// 없는 카테고리는 경고를 남기고 Video를 써야 함. 바뀔 때마다 OutputChanged로 알려야 함.
        /// </summary>
        [Test]
        public void 카테고리_출력은_볼륨을_곱하고_바뀌면_알린다()
        {
            int changed = 0;
            using IDisposable subscription = _soundManager.OutputChanged.Subscribe(_ => changed++);

            bool isDeviceSupported = AudioOutputDevices.IsSupported;
            if (isDeviceSupported) LogAssert.Expect(LogType.Warning, new Regex("sound category Video is not connected"));
            _soundManager.ApplyCategorySettings(new Settings
            {
                masterVolume = 0.8f,
                soundCategories = new[] { new SoundCategorySetting { name = "Video", volume = 0.5f, deviceId = MissingDeviceId, deviceName = "Gone Speaker" } },
            });
            Assert.AreEqual(1, changed, "카테고리 설정을 적용해도 알리지 않음");

            _soundManager.GetCategoryOutput("video", out float gain, out string deviceId);
            Assert.AreEqual(0.5f * 0.8f, gain, 0.0001f, "카테고리·전체 볼륨을 곱하지 않음");
            Assert.AreEqual(isDeviceSupported ? MissingDeviceId : null, deviceId, "고른 장치를 돌려주지 않음");

            _soundManager.SetMasterVolume(0.5f);
            _soundManager.GetCategoryOutput("Video", out gain, out _);
            Assert.AreEqual(0.5f * 0.8f * 0.5f, gain, 0.0001f, "SetMasterVolume을 곱하지 않음");

            _soundManager.SetMute(true);
            _soundManager.GetCategoryOutput("Video", out gain, out _);
            Assert.AreEqual(0f, gain, "음소거인데 볼륨이 0이 아님");
            Assert.AreEqual(3, changed, "SetMasterVolume·SetMute를 알리지 않음");

            _soundManager.SetMute(false);
            LogAssert.Expect(LogType.Warning, new Regex("Unknown sound category Missing"));
            _soundManager.GetCategoryOutput("Missing", out gain, out deviceId);
            Assert.AreEqual(0.5f * 0.8f * 0.5f, gain, 0.0001f, "없는 카테고리가 Video 볼륨을 쓰지 않음");
            Assert.AreEqual(isDeviceSupported ? MissingDeviceId : null, deviceId, "없는 카테고리가 Video 장치를 쓰지 않음");
        }

        /// <summary>
        /// FFmpeg 백엔드 영상 소리는 카테고리 볼륨을 곱해 나야 하고, 볼륨이 바뀌면 재생 중에도 바로 따라야 함.
        /// 카테고리를 비우면 따르지 않아야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 영상_소리는_카테고리_볼륨을_곱하고_바뀌면_따른다() => UniTask.ToCoroutine(async () =>
        {
            ExpectMissingSettingsProviderError();
            await SkipIfUnavailableAsync(true);
            _soundManager.ApplyCategorySettings(new Settings
            {
                soundCategories = new[] { new SoundCategorySetting { name = "Video", volume = 0.5f } },
            });
            _player.Construct(null, _soundManager);

            Assert.IsTrue(await OpenAsync(MediaBackendKind.Ffmpeg), _player.LastError);
            Transform audioHost = _playerGo.GetComponentInChildren<FfmpegAudioOutput>().transform;
            Assert.IsFalse(audioHost.TryGetComponent(out AudioOutputRouter _), "장치를 고르지 않았는데 출력 필터가 붙음");
            _player.Play();
            float half = await MeasurePeakAsync(audioHost);

            _soundManager.SetMasterVolume(0.5f);
            float quarter = await MeasurePeakAsync(audioHost);
            Assert.AreEqual(0.5f, quarter / half, 0.05f, $"전체 볼륨을 바꿔도 따르지 않음({half} → {quarter})");

            _player.SoundCategory = string.Empty;
            float full = await MeasurePeakAsync(audioHost);
            Assert.AreEqual(2f, full / half, 0.1f, $"카테고리를 비워도 카테고리 볼륨을 곱함({half} → {full})");
            Assert.AreEqual(1f, _player.Volume, "카테고리 볼륨이 Volume 값을 바꿈");
        });

        /// <summary>
        /// 장치를 고른 카테고리면 영상 소리를 그 장치로 보내야 함. 필터는 소리를 채우는 FfmpegAudioOutput 뒤에 있어야 하고,
        /// 닫으면 지정한 AudioSource에서 떼야 함(다음에 열 때 순서가 뒤바뀌지 않게).
        /// </summary>
        [UnityTest]
        public IEnumerator 장치를_고른_카테고리면_영상_소리를_그_장치로_보낸다() => UniTask.ToCoroutine(async () =>
        {
            ExpectMissingSettingsProviderError();
            await SkipIfUnavailableAsync(true);
            if (!AudioOutputDevices.IsSupported) Assert.Ignore(AudioOutputNative.UnavailableReason);
            LogAssert.Expect(LogType.Warning, new Regex("sound category Video is not connected"));
            _soundManager.ApplyCategorySettings(new Settings
            {
                soundCategories = new[] { new SoundCategorySetting { name = "Video", deviceId = MissingDeviceId, deviceName = "Gone Speaker" } },
            });
            _player.Construct(null, _soundManager);

            GameObject sourceGo = new GameObject("MediaPlayerSoundCategoryTestsSource");
            sourceGo.transform.SetParent(_playerGo.transform, false);
            AudioSource source = sourceGo.AddComponent<AudioSource>();
            Assert.IsTrue(await OpenAsync(MediaBackendKind.Ffmpeg, source), _player.LastError);

            Component[] components = sourceGo.GetComponents<Component>();
            int outputIndex = Array.FindIndex(components, c => c is FfmpegAudioOutput);
            int routerIndex = Array.FindIndex(components, c => c is AudioOutputRouter);
            Assert.GreaterOrEqual(routerIndex, 0, "장치를 골랐는데 출력 필터를 붙이지 않음");
            Assert.Greater(routerIndex, outputIndex, "출력 필터가 소리를 채우는 필터보다 앞에 있음");
            AudioOutputRouter router = (AudioOutputRouter)components[routerIndex];
            Assert.AreEqual(MissingDeviceId, router.DeviceId);

            _player.Play();
            // 무음 클립 위에 소리를 채우므로 블록 수만 셈(소리 내용은 필터 순서와 AudioOutputRouterTests가 확인).
            await UniTask.WaitUntil(() => router.FramesWritten >= SomeFrames).AwaitWithRealtimeTimeout(WaitSeconds, "출력 필터에 소리 블록이 지나가지 않음");

            _player.Close();
            await UniTask.Yield();
            Assert.IsFalse(sourceGo.GetComponent<AudioOutputRouter>(), "닫아도 출력 필터가 남음");
        });

        /// <summary>
        /// Unity VideoPlayer 백엔드도 카테고리를 따르면 AudioSource로 소리를 내야 함(나중에 장치를 고를 수 있게).
        /// 그 소리가 필터를 거치고 카테고리 볼륨을 곱하는지, 장치를 고르면 출력 필터가 붙는지 확인함.
        /// </summary>
        [UnityTest]
        public IEnumerator Unity_백엔드도_카테고리를_따르면_AudioSource로_소리를_낸다() => UniTask.ToCoroutine(async () =>
        {
            ExpectMissingSettingsProviderError();
            await SkipIfUnavailableAsync(false);
            _soundManager.ApplyCategorySettings(new Settings
            {
                soundCategories = new[] { new SoundCategorySetting { name = "Video", volume = 0.5f } },
            });
            _player.Construct(null, _soundManager);

            Assert.IsTrue(await OpenAsync(MediaBackendKind.UnityVideo), _player.LastError);
            AudioSource source = _playerGo.GetComponentInChildren<AudioSource>();
            Assert.IsNotNull(source, "카테고리를 따르는데 AudioSource로 소리를 내지 않음");
            Assert.AreEqual(0.5f, source.volume, 0.0001f, "카테고리 볼륨을 곱하지 않음");

            _player.Play();
            float peak = await MeasurePeakAsync(source.transform);
            Assert.Greater(peak, 0.01f, "VideoPlayer 소리가 AudioSource 필터를 거치지 않음");

            if (!AudioOutputDevices.IsSupported) return;

            LogAssert.Expect(LogType.Warning, new Regex("sound category Video is not connected"));
            _soundManager.ApplyCategorySettings(new Settings
            {
                soundCategories = new[] { new SoundCategorySetting { name = "Video", deviceId = MissingDeviceId, deviceName = "Gone Speaker" } },
            });
            Assert.IsTrue(source.TryGetComponent(out AudioOutputRouter router), "설정을 읽은 뒤 장치를 골라도 출력 필터를 붙이지 않음");
            await UniTask.WaitUntil(() => router.FramesWritten >= SomeFrames).AwaitWithRealtimeTimeout(WaitSeconds, "영상 소리를 장치 출력에 넣지 않음");
        });

        /// <summary>
        /// 켜진 적 없이 파괴돼 OnDestroy가 불리지 않은 재생기는 다음 알림 때 SoundManager 구독을 풀어야 함(씬을 다시 불러올 때마다 쌓이지 않게).
        /// </summary>
        [Test]
        public void 켜진_적_없이_파괴된_재생기는_알림_때_구독을_푼다()
        {
            GameObject inactive = new GameObject("MediaPlayerSoundCategoryTestsInactive");
            inactive.SetActive(false);
            MediaPlayer player = inactive.AddComponent<MediaPlayer>();
            player.Construct(null, _soundManager);
            FieldInfo subscription = typeof(MediaPlayer).GetField("_soundSubscription", BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.IsNotNull(subscription.GetValue(player), "SoundManager를 넣었는데 구독하지 않음");

            Object.DestroyImmediate(inactive);
            Assert.IsNotNull(subscription.GetValue(player), "OnDestroy가 불려 알림 때 푸는 경로를 검증하지 못함");
            _soundManager.SetMasterVolume(0.5f);
            Assert.IsNull(subscription.GetValue(player), "파괴된 재생기의 구독이 남음");
        }

        /// <summary>
        /// 시험 영상(440Hz 사인파)을 엶.
        /// </summary>
        private UniTask<bool> OpenAsync(MediaBackendKind backend, AudioSource source = null)
        {
            MediaOpenOptions options = new MediaOpenOptions { Backend = backend, Loop = true, AudioSource = source };
            string path = Path.Combine(MediaPlayerTests.GetMediaFolder(), ToneFile);
            return _player.OpenAsync(path, options, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds);
        }

        /// <summary>
        /// 새 측정 필터를 target 맨 뒤에 붙여 0.5초 동안 지나간 소리의 가장 큰 값을 잼.
        /// </summary>
        private static async UniTask<float> MeasurePeakAsync(Transform target)
        {
            // 바뀐 볼륨이 오디오 스레드에 닿을 때까지 기다린 뒤 잼.
            await UniTask.Delay(TimeSpan.FromSeconds(0.2), DelayType.Realtime);
            AudioLevelProbe probe = target.gameObject.AddComponent<AudioLevelProbe>();
            await UniTask.Delay(TimeSpan.FromSeconds(0.5), DelayType.Realtime);
            Object.Destroy(probe);
            Assert.Greater(probe.Blocks, 5, "오디오 블록이 지나가지 않음");
            return probe.Peak;
        }

        /// <summary>
        /// FFmpeg DLL(필요하면)이나 오디오 출력이 없거나 오디오 스레드가 돌지 않으면 건너뜀.
        /// </summary>
        private static async UniTask SkipIfUnavailableAsync(bool needsFfmpeg)
        {
            if (needsFfmpeg && !FfmpegNative.IsAvailable) Assert.Ignore(FfmpegNative.UnavailableReason);
            if (AudioSettings.outputSampleRate <= 0) Assert.Ignore("Audio output is disabled");

            Application.targetFrameRate = 60;
            QualitySettings.vSyncCount = 0;
            double dspStart = AudioSettings.dspTime;
            float waitStart = Time.realtimeSinceStartup;
            while (AudioSettings.dspTime == dspStart && Time.realtimeSinceStartup - waitStart < 1f) await UniTask.Yield();
            if (AudioSettings.dspTime == dspStart) Assert.Ignore("Audio thread is not running");
        }

        /// <summary>
        /// DI 없이 생성한 SoundManager는 Start에서 설정 제공자 미주입 오류를 출력함. 프레임을 넘기는 테스트는 이를 예상해 둠.
        /// </summary>
        private static void ExpectMissingSettingsProviderError()
        {
            LogAssert.Expect(LogType.Error, new Regex("AppSettingsProvider was not injected"));
        }
    }
}
