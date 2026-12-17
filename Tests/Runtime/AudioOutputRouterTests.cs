using System.Collections;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using HuliacDev.UI;
using Object = UnityEngine.Object;

namespace HuliacDev.Tests
{
    /// <summary>
    /// 카테고리 소리를 고른 출력 장치로 보내는 AudioOutputRouter를 검증.
    /// <para>
    /// 시험 중에 스피커에서 소리가 나지 않도록 없는 장치 ID로 보냄(네이티브는 장치가 생길 때까지 받은 소리를 버퍼에 담아 둠).
    /// 장치로 실제로 나가는지는 확인할 수 없어, 장치 출력에 넣은 프레임 수와 Unity 쪽에 남은 소리로 본다.
    /// </para>
    /// </summary>
    public class AudioOutputRouterTests
    {
        private const string MissingDeviceId = "{0.0.0.00000000}.{00000000-0000-0000-0000-000000000000}";
        private const float WaitSeconds = 5f;

        private GameObject _go;
        private GameObject _listenerGo;
        private AudioClip _clip;

        /// <summary>
        /// 네이티브 DLL이나 오디오 출력이 없으면 건너뛰고, (없으면) AudioListener를 만듦.
        /// </summary>
        [UnitySetUp]
        public IEnumerator SetUp()
        {
            if (!AudioOutputDevices.IsSupported) Assert.Ignore(AudioOutputNative.UnavailableReason);
            if (AudioSettings.outputSampleRate <= 0) Assert.Ignore("Audio output is disabled");

            if (!Object.FindObjectOfType<AudioListener>()) _listenerGo = new GameObject("AudioOutputRouterTestsListener", typeof(AudioListener));

            double dspStart = AudioSettings.dspTime;
            float waitStart = Time.realtimeSinceStartup;
            while (AudioSettings.dspTime == dspStart && Time.realtimeSinceStartup - waitStart < 1f) yield return null;
            if (AudioSettings.dspTime == dspStart) Assert.Ignore("Audio thread is not running");
        }

        /// <summary>
        /// 만든 오브젝트와 클립을 지움.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            if (_go) Object.DestroyImmediate(_go);
            if (_listenerGo) Object.DestroyImmediate(_listenerGo);
            if (_clip) Object.DestroyImmediate(_clip);
        }

        /// <summary>
        /// 보내기 시작하면 소리를 장치 출력에 넣고, Unity 기본 출력 쪽에는 무음만 남겨야 함(두 스피커에서 함께 나지 않게).
        /// </summary>
        [UnityTest]
        public IEnumerator 보내는_소리는_장치_출력에_넣고_기본_출력에서는_지운다() => UniTask.ToCoroutine(async () =>
        {
            AudioSource source = CreateLoopingSource(1f);
            AudioLevelProbe before = _go.AddComponent<AudioLevelProbe>();
            AudioOutputRouter router = _go.AddComponent<AudioOutputRouter>();
            AudioLevelProbe after = _go.AddComponent<AudioLevelProbe>();
            Assert.IsTrue(router.Route(MissingDeviceId), "HuliacAudio.dll을 쓸 수 있는데 보내지 않음");
            source.Play();

            await UniTask.WaitUntil(() => router.FramesWritten > 4800 && after.Blocks > 10).AwaitWithRealtimeTimeout(WaitSeconds, "장치 출력에 소리를 넣지 않음");
            Assert.Greater(before.Peak, 0.5f, "보낼 소리가 필터에 들어오지 않음");
            Assert.AreEqual(0f, after.Peak, "기본 출력 쪽에 소리가 남음");
        });

        /// <summary>
        /// 연결된 장치(Windows 기본 장치)로 보내면 장치를 열고, 넣은 소리가 쌓이지 않고 장치로 빠져나가야 함(시계 차이 보정 포함).
        /// 들리지 않도록 아주 작은 소리를 씀.
        /// </summary>
        [UnityTest]
        public IEnumerator 연결된_장치로_보내면_소리가_장치로_빠져나간다() => UniTask.ToCoroutine(async () =>
        {
            AudioOutputDevice device = default;
            foreach (AudioOutputDevice candidate in AudioOutputDevices.GetDevices())
            {
                if (candidate.IsDefault) device = candidate;
            }

            if (string.IsNullOrEmpty(device.Id)) Assert.Ignore("No output device is connected");

            AudioSource source = CreateLoopingSource(0.001f);
            AudioOutputRouter router = _go.AddComponent<AudioOutputRouter>();
            Assert.IsTrue(router.Route(device.Id));
            source.Play();

            await UniTask.WaitUntil(() => router.IsRunning && router.FramesWritten > 0).AwaitWithRealtimeTimeout(WaitSeconds, "장치를 열지 못했거나 소리를 넣지 않음");
            long startWritten = router.FramesWritten;
            await UniTask.Delay(2000, true);

            long written = router.FramesWritten - startWritten;
            Assert.Greater(written, AudioSettings.outputSampleRate, "2초 동안 넣은 소리가 너무 적음");
            int buffered = router.BufferedFrames;
            Assert.GreaterOrEqual(buffered, 0, "장치 출력이 닫힘");
            Assert.Less(buffered, AudioSettings.outputSampleRate / 4, "넣은 소리가 장치로 빠져나가지 않고 쌓임");
        });

        /// <summary>
        /// 진폭 amplitude의 440Hz 사인파 클립을 반복 재생하는 AudioSource를 만듦(재생은 부르는 쪽이 함).
        /// </summary>
        private AudioSource CreateLoopingSource(float amplitude)
        {
            int sampleRate = AudioSettings.outputSampleRate;
            float[] samples = new float[sampleRate];
            for (int i = 0; i < samples.Length; i++) samples[i] = amplitude * Mathf.Sin(2f * Mathf.PI * 440f * i / sampleRate);

            _clip = AudioClip.Create("AudioOutputRouterTestsTone", samples.Length, 1, sampleRate, false);
            _clip.SetData(samples, 0);

            _go = new GameObject("AudioOutputRouterTests");
            AudioSource source = _go.AddComponent<AudioSource>();
            source.clip = _clip;
            source.loop = true;
            source.playOnAwake = false;
            return source;
        }
    }
}
