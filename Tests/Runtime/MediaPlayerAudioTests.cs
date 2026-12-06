using System;
using System.Collections;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using HuliacDev.Video;
using Object = UnityEngine.Object;

namespace HuliacDev.Tests
{
    /// <summary>
    /// FFmpeg 백엔드가 소리를 디코딩해 AudioSource로 내보내는지 검증.
    /// <para>
    /// 시험 영상(audio_tone_*)은 Tests/Runtime/Media~/make-test-media.sh 로 만든 프레임 번호 그림 + 440Hz 사인파(3초)다.
    /// 소리가 실제로 들리는지는 확인할 수 없어, 오디오 스레드의 필터가 네이티브에서 꺼낸 소리 프레임 수로 본다.
    /// </para>
    /// </summary>
    public class MediaPlayerAudioTests
    {
        private const float WaitSeconds = 10f;
        // 꺼냈다고 볼 소리 양(48kHz 기준 0.1초)
        private const long SomeFrames = 4800;

        private static readonly string[] AudioFiles =
        {
            "audio_tone_aac.mp4",
            "audio_tone_opus.webm",
            "audio_tone_hap.mov",
        };

        private GameObject _go;
        private GameObject _listenerGo;
        private GameObject _sourceGo;
        private MediaPlayer _player;
        private int _savedTargetFrameRate;
        private int _savedVSyncCount;

        /// <summary>
        /// 네이티브 DLL이나 오디오 출력이 없으면 건너뛰고, 재생기와(없으면) AudioListener를 만듦.
        /// 오디오 스레드가 돌지 않는 환경(소리 장치 없음 등)은 dspTime이 늘지 않으므로 건너뜀.
        /// </summary>
        [UnitySetUp]
        public IEnumerator SetUp()
        {
            // Ignore 해도 TearDown 이 돌므로 되돌릴 값을 먼저 저장함.
            _savedTargetFrameRate = Application.targetFrameRate;
            _savedVSyncCount = QualitySettings.vSyncCount;
            if (!FfmpegNative.IsAvailable) Assert.Ignore(FfmpegNative.UnavailableReason);
            if (AudioSettings.outputSampleRate <= 0) Assert.Ignore("Audio output is disabled");

            Application.targetFrameRate = 60;
            QualitySettings.vSyncCount = 0;
            if (!Object.FindObjectOfType<AudioListener>()) _listenerGo = new GameObject("MediaPlayerAudioTestsListener", typeof(AudioListener));
            _go = new GameObject("MediaPlayerAudioTests");
            _player = _go.AddComponent<MediaPlayer>();

            double dspStart = AudioSettings.dspTime;
            float waitStart = Time.realtimeSinceStartup;
            while (AudioSettings.dspTime == dspStart && Time.realtimeSinceStartup - waitStart < 1f) yield return null;
            if (AudioSettings.dspTime == dspStart) Assert.Ignore("Audio thread is not running");
        }

        /// <summary>
        /// 프레임 설정을 되돌리고 만든 오브젝트를 지움.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            Application.targetFrameRate = _savedTargetFrameRate;
            QualitySettings.vSyncCount = _savedVSyncCount;
            if (_go) Object.DestroyImmediate(_go);
            if (_sourceGo) Object.DestroyImmediate(_sourceGo);
            if (_listenerGo) Object.DestroyImmediate(_listenerGo);
        }

        /// <summary>
        /// 소리가 있는 영상은 재생 전에는 소리를 꺼내지 않고, 재생하면 꺼내야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 소리가_있는_영상은_재생하면_소리를_낸다([ValueSource(nameof(AudioFiles))] string file) => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenAsync(file, false), _player.LastError);
            Assert.AreEqual(MediaBackendKind.Ffmpeg, _player.ActiveBackend);
            Assert.IsTrue(_player.Info.HasAudio, "소리가 있다고 알리지 않음");

            FfmpegAudioOutput output = _go.GetComponentInChildren<FfmpegAudioOutput>();
            Assert.IsNotNull(output, "소리 출력을 만들지 않음");
            await UniTask.Delay(TimeSpan.FromSeconds(0.3), DelayType.Realtime);
            Assert.AreEqual(0, output.FramesRead, "재생하지 않았는데 소리를 꺼냄");

            _player.Play();
            await WaitForFramesAsync(output, SomeFrames, "재생해도 소리를 꺼내지 않음");
        });

        /// <summary>
        /// 재생한 시간만큼 소리를 꺼내야 함(시계에 맞추느라 소리를 크게 버리거나 무음을 끼우지 않음).
        /// </summary>
        [UnityTest]
        public IEnumerator 재생한_시간만큼_소리를_꺼낸다() => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenAsync(AudioFiles[0], false), _player.LastError);
            FfmpegAudioOutput output = _go.GetComponentInChildren<FfmpegAudioOutput>();
            _player.Play();
            await WaitForFramesAsync(output, 1, "재생해도 소리를 꺼내지 않음");

            long start = output.FramesRead;
            float startTime = Time.realtimeSinceStartup;
            await UniTask.Delay(TimeSpan.FromSeconds(1.5), DelayType.Realtime);
            double expected = (Time.realtimeSinceStartup - startTime) * AudioSettings.outputSampleRate;
            long read = output.FramesRead - start;
            Assert.That(read, Is.InRange((long)(expected * 0.8), (long)(expected * 1.2)), $"꺼낸 소리 {read}, 기대 {expected:F0}");
        });

        /// <summary>
        /// 소리가 없는 영상은 소리 출력을 만들지 않아야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 소리가_없는_영상은_소리_출력을_만들지_않는다() => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenAsync("frame_index_h264.mp4", false), _player.LastError);

            Assert.IsFalse(_player.Info.HasAudio);
            Assert.IsNull(_go.GetComponentInChildren<FfmpegAudioOutput>());
        });

        /// <summary>
        /// 음소거 중에는 소리를 내지 않고, 풀면 다시 내야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 음소거하면_소리를_내지_않고_풀면_다시_낸다() => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenAsync(AudioFiles[0], true), _player.LastError);
            FfmpegAudioOutput output = _go.GetComponentInChildren<FfmpegAudioOutput>();
            Assert.IsNotNull(output);

            _player.Play();
            await UniTask.Delay(TimeSpan.FromSeconds(0.5), DelayType.Realtime);
            Assert.AreEqual(0, output.FramesRead, "음소거인데 소리를 냄");

            _player.IsMuted = false;
            await WaitForFramesAsync(output, SomeFrames, "음소거를 풀어도 소리를 내지 않음");
        });

        /// <summary>
        /// 멈추면 소리를 더 꺼내지 않아야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 멈추면_소리를_꺼내지_않는다() => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenAsync(AudioFiles[0], false), _player.LastError);
            FfmpegAudioOutput output = _go.GetComponentInChildren<FfmpegAudioOutput>();
            _player.Play();
            await WaitForFramesAsync(output, SomeFrames, "재생해도 소리를 꺼내지 않음");

            _player.Pause();
            // 멈춤이 다음 Update에서 네이티브 시계로 넘어가고, 그 전에 시작한 오디오 콜백이 끝날 때까지 기다린 뒤 잼.
            await UniTask.Delay(TimeSpan.FromSeconds(0.2), DelayType.Realtime);
            long paused = output.FramesRead;
            await UniTask.Delay(TimeSpan.FromSeconds(0.5), DelayType.Realtime);
            Assert.AreEqual(paused, output.FramesRead, "멈췄는데 소리를 꺼냄");
        });

        /// <summary>
        /// 탐색한 뒤에도 그 자리부터 소리가 이어져야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 탐색한_뒤에도_소리가_이어진다([ValueSource(nameof(AudioFiles))] string file) => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenAsync(file, false), _player.LastError);
            FfmpegAudioOutput output = _go.GetComponentInChildren<FfmpegAudioOutput>();
            _player.Play();
            await WaitForFramesAsync(output, SomeFrames, "재생해도 소리를 꺼내지 않음");

            Assert.IsTrue(await _player.SeekToFrameAsync(45, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds), "탐색이 끝나지 않음");
            long sought = output.FramesRead;
            await WaitForFramesAsync(output, sought + SomeFrames, "탐색한 뒤 소리가 이어지지 않음");
        });

        /// <summary>
        /// 지정한 AudioSource로 소리를 내고, 닫으면 붙인 필터를 거두고 원래 클립·반복 설정을 되돌려야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 지정한_AudioSource로_소리를_내고_닫으면_되돌린다() => UniTask.ToCoroutine(async () =>
        {
            _sourceGo = new GameObject("MediaPlayerAudioTestsSource");
            AudioSource source = _sourceGo.AddComponent<AudioSource>();
            AudioClip original = AudioClip.Create("MediaPlayerAudioTestsClip", 4800, 1, 48000, false);
            source.clip = original;
            source.loop = false;
            MediaOpenOptions options = new MediaOpenOptions { Backend = MediaBackendKind.Ffmpeg, AudioSource = source };
            string path = Path.Combine(MediaPlayerTests.GetMediaFolder(), AudioFiles[0]);
            Assert.IsTrue(await _player.OpenAsync(path, options, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds), _player.LastError);

            FfmpegAudioOutput output = _sourceGo.GetComponent<FfmpegAudioOutput>();
            Assert.IsNotNull(output, "지정한 AudioSource에 필터를 붙이지 않음");
            Assert.IsNull(_go.GetComponentInChildren<FfmpegAudioOutput>(), "소리 출력을 따로 만듦");
            Assert.IsTrue(source.isPlaying);
            Assert.AreNotEqual(original, source.clip, "무음 클립으로 바꾸지 않음");
            _player.Play();
            await WaitForFramesAsync(output, SomeFrames, "재생해도 소리를 꺼내지 않음");

            _player.Close();
            await UniTask.Yield();
            Assert.IsFalse(source.isPlaying, "닫아도 AudioSource가 재생 중");
            Assert.AreEqual(original, source.clip, "닫아도 원래 클립으로 돌아오지 않음");
            Assert.IsFalse(source.loop, "닫아도 반복 설정이 돌아오지 않음");
            Assert.IsFalse(_sourceGo.GetComponent<FfmpegAudioOutput>(), "닫아도 필터가 남음");
            Object.Destroy(original);
        });

        /// <summary>
        /// FFmpeg 백엔드로 시험 영상을 엶.
        /// </summary>
        private UniTask<bool> OpenAsync(string file, bool muted)
        {
            MediaOpenOptions options = new MediaOpenOptions { Backend = MediaBackendKind.Ffmpeg, Muted = muted };
            string path = Path.Combine(MediaPlayerTests.GetMediaFolder(), file);
            return _player.OpenAsync(path, options, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds);
        }

        /// <summary>
        /// 필터가 꺼낸 소리가 frames 이상이 될 때까지 기다림.
        /// </summary>
        private static UniTask WaitForFramesAsync(FfmpegAudioOutput output, long frames, string failureMessage)
        {
            return UniTask.WaitUntil(() => output.FramesRead >= frames).AwaitWithRealtimeTimeout(WaitSeconds, failureMessage);
        }
    }
}
