using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.TestTools;
using HuliacDev.Video;

namespace HuliacDev.Tests
{
    /// <summary>
    /// MediaPlayer의 열기·재생·탐색·끝남·출력 검증. 백엔드(Unity VideoPlayer, FFmpeg)마다 같은 시험을 돌린다.
    /// <para>
    /// 시험 영상(Tests/Runtime/Media~/frame_index_h264.mp4)은 프레임마다 번호를 막대 8개로 그려 넣어, 텍스처를 읽으면
    /// 지금 보이는 그림의 프레임 번호를 알 수 있다. CurrentFrame이 "보이는 그림 기준"인지는 이 값과 비교해 확인한다.
    /// </para>
    /// </summary>
    [TestFixture(MediaBackendKind.UnityVideo)]
    [TestFixture(MediaBackendKind.Ffmpeg)]
    public class MediaPlayerTests
    {
        private const string MediaFolder = "Packages/com.huliacdev.template/Tests/Runtime/Media~";
        private const string H264File = "frame_index_h264.mp4";
        private const int VideoWidth = 128;
        private const int VideoHeight = 64;
        private const int FrameCount = 90;
        private const float WaitSeconds = 10f;
        // Unity VideoPlayer 백엔드는 부하가 크면 텍스처 내용이 프레임 번호보다 몇 프레임 늦게 바뀌므로 따라잡을 때까지 기다리는 시간
        private const float TextureCatchUpSeconds = 2f;
        // 7번 비트(128) 막대의 가운데. 90프레임 영상에서는 늘 검정이라, 이 열에서 흰색은 위쪽 흰 띠뿐임.
        private const int AlwaysBlackColumnX = 7 * 16 + 8;

        private readonly List<MediaEventType> _received = new List<MediaEventType>();
        private GameObject _go;
        private MediaPlayer _player;
        private System.IDisposable _subscription;
        private readonly MediaBackendKind _backend;
        private int _savedTargetFrameRate;
        private int _savedVSyncCount;

        /// <summary>
        /// 시험할 백엔드를 받음.
        /// </summary>
        public MediaPlayerTests(MediaBackendKind backend)
        {
            _backend = backend;
        }

        // Unity VideoPlayer 백엔드는 근사 탐색이라 한 프레임 차이까지 허용하고, FFmpeg 백엔드는 정확해야 함.
        private int FrameTolerance => _backend == MediaBackendKind.Ffmpeg ? 0 : 1;

        /// <summary>
        /// 재생기를 만들고 알림을 모음. 프레임은 실제 화면처럼 60fps로 묶음.
        /// batchmode에서 제한 없이 수천 fps로 돌면 Unity VideoPlayer가 알린 프레임과 텍스처 내용이 어긋남.
        /// </summary>
        [SetUp]
        public void SetUp()
        {
            // Ignore 해도 TearDown 이 돌므로 되돌릴 값을 먼저 저장함.
            _savedTargetFrameRate = Application.targetFrameRate;
            _savedVSyncCount = QualitySettings.vSyncCount;
            if (_backend == MediaBackendKind.Ffmpeg && !FfmpegNative.IsAvailable) Assert.Ignore(FfmpegNative.UnavailableReason);

            Application.targetFrameRate = 60;
            QualitySettings.vSyncCount = 0;
            _go = new GameObject("MediaPlayerTests");
            _player = _go.AddComponent<MediaPlayer>();
            _received.Clear();
            _subscription = _player.Events.Subscribe(e => _received.Add(e.Type));
        }

        /// <summary>
        /// 구독을 끊고 재생기를 지우고, 프레임 설정을 되돌림.
        /// </summary>
        [TearDown]
        public void TearDown()
        {
            Application.targetFrameRate = _savedTargetFrameRate;
            QualitySettings.vSyncCount = _savedVSyncCount;
            _subscription?.Dispose();
            if (_go) Object.DestroyImmediate(_go);
        }

        /// <summary>
        /// 없는 파일은 false를 돌려주고 오류 상태·알림을 남겨야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 없는_파일을_열면_false와_오류를_남긴다() => UniTask.ToCoroutine(async () =>
        {
            LogAssert.ignoreFailingMessages = true;
            bool opened = await _player.OpenAsync(Path.Combine(GetMediaFolder(), "missing.mp4"), NewOptions(false), CancellationToken.None)
                .AwaitWithRealtimeTimeout(WaitSeconds);
            LogAssert.ignoreFailingMessages = false;

            Assert.IsFalse(opened);
            Assert.AreEqual(MediaState.Error, _player.State.CurrentValue);
            Assert.IsNotNull(_player.LastError);
            CollectionAssert.Contains(_received, MediaEventType.Error);
        });

        /// <summary>
        /// 열면 영상 정보를 읽고 Ready 상태로 준비 알림을 보내야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 열면_영상_정보와_준비_알림이_온다() => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenTestVideoAsync(false));

            Assert.AreEqual(MediaState.Ready, _player.State.CurrentValue);
            Assert.AreEqual(_backend, _player.ActiveBackend);
            Assert.AreEqual(VideoWidth, _player.Info.Width);
            Assert.AreEqual(VideoHeight, _player.Info.Height);
            Assert.AreEqual(30d, _player.Info.FrameRate, 0.01d);
            Assert.AreEqual(FrameCount, _player.Info.FrameCount);
            CollectionAssert.Contains(_received, MediaEventType.MetaDataReady);
            CollectionAssert.Contains(_received, MediaEventType.ReadyToPlay);
        });

        /// <summary>
        /// 첫 그림이 올라오기 전에는 텍스처가 없고, 생긴 때부터 영상 그림이 들어 있어야 함. 빈 텍스처를 내주면 출력 컴포넌트가 검은 그림을 보임.
        /// </summary>
        [UnityTest]
        public IEnumerator 첫_그림이_올라온_뒤에_텍스처를_내준다() => UniTask.ToCoroutine(async () =>
        {
            OpenTestVideoAsync(false).Forget();
            await UniTask.WaitUntil(() => _player.Texture, PlayerLoopTiming.PostLateUpdate).AwaitWithRealtimeTimeout(WaitSeconds, "텍스처가 생기지 않음");

            Assert.GreaterOrEqual(_player.CurrentFrame, 0, "첫 그림 전에 텍스처를 내줌");
            await WaitForPictureAsync(() => _player.Texture);
        });

        /// <summary>
        /// 재생하지 않고 열기만 해도 첫 그림(0번) 알림이 와야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 열기만_해도_첫_그림_알림이_온다() => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenTestVideoAsync(false));

            await UniTask.WaitUntil(() => _received.Contains(MediaEventType.FirstFrameReady))
                .AwaitWithRealtimeTimeout(WaitSeconds, "재생하지 않으면 첫 그림 알림이 오지 않음");

            // Unity VideoPlayer는 멈춘 채 준비해도 한 프레임 더 디코딩할 때가 있음.
            Assert.LessOrEqual(_player.CurrentFrame, FrameTolerance);
            await AssertTextureShowsCurrentFrameAsync(() => _player.Texture);
        });

        /// <summary>
        /// 탐색을 기다리는 중에 Stop하면 그 탐색은 false로 끝나고 첫 프레임으로 돌아가야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 탐색_중에_Stop하면_탐색은_false다() => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenTestVideoAsync(false));

            UniTask<bool> seek = _player.SeekToFrameAsync(60, CancellationToken.None);
            _player.Stop();
            bool sought = await seek.AwaitWithRealtimeTimeout(WaitSeconds);

            Assert.IsFalse(sought);
            Assert.AreEqual(MediaState.Ready, _player.State.CurrentValue);
            float elapsed = 0f;
            while ((_player.CurrentFrame != 0 || _player.IsSeeking) && elapsed < WaitSeconds)
            {
                await UniTask.Yield();
                elapsed += Time.unscaledDeltaTime;
            }

            Assert.IsFalse(_player.IsSeeking, "Stop 뒤 탐색이 끝나지 않음");
            Assert.AreEqual(0, _player.CurrentFrame, "Stop 뒤 첫 프레임으로 돌아가지 않음");
        });

        /// <summary>
        /// 재생하면 첫 그림 알림이 오고 CurrentFrame이 지금 보이는 그림의 번호와 같아야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 재생하면_첫_그림이_오고_CurrentFrame이_보이는_그림과_같다() => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenTestVideoAsync(false));
            _player.Play();

            await UniTask.WaitUntil(() => _player.CurrentFrame >= 10).AwaitWithRealtimeTimeout(WaitSeconds, "재생해도 프레임이 넘어가지 않음");
            _player.Pause();
            await UniTask.DelayFrame(3);

            Assert.AreEqual(MediaState.Paused, _player.State.CurrentValue);
            CollectionAssert.Contains(_received, MediaEventType.Started);
            CollectionAssert.Contains(_received, MediaEventType.FirstFrameReady);
            await AssertTextureShowsCurrentFrameAsync(() => _player.Texture);
        });

        /// <summary>
        /// 재생 중에 오브젝트를 껐다 켜면 Play를 부르지 않아도 보던 곳부터 이어 재생하고, 다시 연 것처럼 알리지 않아야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 재생_중에_껐다_켜면_보던_곳부터_이어_재생한다() => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenTestVideoAsync(false));
            _player.PlaybackRate = 0.5f;
            _player.Play();
            await UniTask.WaitUntil(() => _player.CurrentFrame >= 20).AwaitWithRealtimeTimeout(WaitSeconds, "재생해도 프레임이 넘어가지 않음");

            long before = _player.CurrentFrame;
            await ToggleAsync();
            Assert.AreEqual(MediaState.Playing, _player.State.CurrentValue);
            long first = await WaitForFrameAsync();
            float start = Time.realtimeSinceStartup;
            await UniTask.WaitUntil(() => _player.CurrentFrame >= first + 15).AwaitWithRealtimeTimeout(WaitSeconds, "켠 뒤 그림이 넘어가지 않음");

            Assert.That(first, Is.InRange(before - FrameTolerance, before + 3), $"보던 곳({before})이 아닌 {first}부터 재생함");
            // 0.5배속이면 15프레임에 1초가 걸림. 원래 배속으로 돌아갔으면 0.5초.
            Assert.Greater(Time.realtimeSinceStartup - start, 0.75f, "켠 뒤 배속이 풀림");
            Assert.AreEqual(MediaState.Playing, _player.State.CurrentValue);
            Assert.AreEqual(1, _received.FindAll(type => type == MediaEventType.ReadyToPlay).Count, "준비 알림을 다시 보냄");
        });

        /// <summary>
        /// 껐다 켠 프레임에 바로 Play해도 처음이나 멈춤으로 돌아가지 않고 보던 곳부터 재생해야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 껐다_켜자마자_Play하면_보던_곳부터_재생한다() => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenTestVideoAsync(false));
            Assert.IsTrue(await _player.SeekToFrameAsync(30, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds));
            long before = _player.CurrentFrame;

            await ToggleAsync();
            _player.Play();
            Assert.IsTrue(_player.IsPlaying, "돌아가는 동안 IsPlaying이 false임");
            long first = await WaitForFrameAsync();
            await UniTask.WaitUntil(() => _player.CurrentFrame >= first + 10).AwaitWithRealtimeTimeout(WaitSeconds, "켠 뒤 Play해도 그림이 넘어가지 않음");

            Assert.That(first, Is.InRange(before - FrameTolerance, before + 10), $"보던 곳({before})이 아닌 {first}부터 재생함");
            Assert.AreEqual(MediaState.Playing, _player.State.CurrentValue);
        });

        /// <summary>
        /// 멈춘 영상은 껐다 켜도(다시 켜지는 도중에 또 꺼도) 같은 그림에서 멈춰 있어야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 멈춘_영상은_껐다_켜도_같은_그림이_보인다() => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenTestVideoAsync(false));
            // 탐색하지 않고 재생으로 옮겨, 예전 탐색 목표로 돌아가도 드러나게 함.
            _player.Play();
            await UniTask.WaitUntil(() => _player.CurrentFrame >= 20).AwaitWithRealtimeTimeout(WaitSeconds, "재생해도 프레임이 넘어가지 않음");
            _player.Pause();
            await UniTask.DelayFrame(5);
            long before = _player.CurrentFrame;

            // 같은 프레임 안에서 껐다 켜도 그림이 돌아와야 함.
            _go.SetActive(false);
            _go.SetActive(true);
            await UniTask.DelayFrame(2);
            await WaitForFrameAsync();

            // 준비 중에 또 끄고, 보던 프레임으로 돌아가는 탐색 중에 또 끔. 부하로 탐색 중인 때를 놓쳤으면 돌아온 뒤에 끔.
            await ToggleAsync();
            await UniTask.DelayFrame(2);
            await ToggleAsync();
            await UniTask.WaitUntil(() => _player.IsSeeking || _player.CurrentFrame >= 0).AwaitWithRealtimeTimeout(WaitSeconds, "보던 프레임으로 돌아가지 않음");
            await ToggleAsync();

            await WaitForFrameAsync();
            await UniTask.DelayFrame(10);
            long shown = await AssertTextureShowsCurrentFrameAsync(() => _player.Texture);
            Assert.LessOrEqual(Mathf.Abs((int)(shown - before)), FrameTolerance, $"보던 그림 {before}, 켠 뒤 {shown}");
            Assert.AreEqual(MediaState.Paused, _player.State.CurrentValue);
            Assert.IsFalse(_player.IsPlaying, "멈춘 영상을 재생함");
            Assert.IsFalse(_player.IsSeeking, "돌아온 뒤에도 탐색 중임");
        });

        /// <summary>
        /// 꺼진 오브젝트에서 연 영상은 꺼져 있는 동안 열기 시간 제한이 흐르지 않고, 켜면 열려야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 꺼진_동안에는_열기_시간_제한이_흐르지_않는다() => UniTask.ToCoroutine(async () =>
        {
            MediaOpenOptions options = NewOptions(false);
            options.OpenTimeoutSeconds = 2f;
            _go.SetActive(false);
            UniTask<bool> opening = _player.OpenAsync(GetTestVideoPath(), options, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds);
            await UniTask.Delay(3000, DelayType.UnscaledDeltaTime);
            Assert.AreEqual(MediaState.Opening, _player.State.CurrentValue, "꺼져 있는데 열기가 끝남");

            _go.SetActive(true);
            Assert.IsTrue(await opening, "켜도 열리지 않음");
            CollectionAssert.DoesNotContain(_received, MediaEventType.Error);
        });

        /// <summary>
        /// 컴포넌트만 꺼져 있으면 Unity 백엔드는 VideoPlayer가 계속 준비하므로 열기 시간 제한을 세고, FFmpeg 백엔드는 준비가 멈추므로 세지 않아야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 컴포넌트만_꺼져_있으면_열기가_진행되는_백엔드만_시간_제한을_센다() => UniTask.ToCoroutine(async () =>
        {
            MediaOpenOptions options = NewOptions(false);
            options.OpenTimeoutSeconds = 0.001f;
            _player.enabled = false;
            LogAssert.ignoreFailingMessages = true;
            UniTask<bool> opening = _player.OpenAsync(GetTestVideoPath(), options, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds);
            await UniTask.Delay(1000, DelayType.UnscaledDeltaTime);
            LogAssert.ignoreFailingMessages = false;
            if (_backend == MediaBackendKind.UnityVideo)
            {
                Assert.AreEqual(MediaState.Error, _player.State.CurrentValue, "시간 제한을 세지 않음");
                StringAssert.StartsWith("Open timed out", _player.LastError);
                Assert.IsFalse(await opening);
                return;
            }

            Assert.AreEqual(MediaState.Opening, _player.State.CurrentValue, "준비가 멈춘 동안 시간 제한을 셈");
            _player.Close();
            Assert.IsFalse(await opening);
        });

        /// <summary>
        /// 컴포넌트가 꺼진 채 Unity 백엔드로 여는 중에 오브젝트를 껐다 켜면, 풀린 준비를 다시 시작해 열려야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 컴포넌트가_꺼진_채_여는_중에_오브젝트를_껐다_켜도_열린다() => UniTask.ToCoroutine(async () =>
        {
            if (_backend != MediaBackendKind.UnityVideo) Assert.Ignore("FFmpeg 백엔드는 컴포넌트가 꺼져 있으면 열기가 진행되지 않음");

            MediaOpenOptions options = NewOptions(false);
            options.OpenTimeoutSeconds = 5f;
            _player.enabled = false;
            UniTask<bool> opening = _player.OpenAsync(GetTestVideoPath(), options, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds);
            _go.SetActive(false);
            await UniTask.Yield();
            _go.SetActive(true);

            Assert.IsTrue(await opening, "다시 준비하지 않아 시간 초과됨");
            CollectionAssert.DoesNotContain(_received, MediaEventType.Error);
        });

        /// <summary>
        /// 여는 중에 재생기가 파괴되면 예외 없이 false를 돌려줘야 함. 켜진 적 없는 재생기는 OnDestroy가 불리지 않아도 열기를 끝내고,
        /// 파괴될 때처럼 Closed로 바꾼 뒤 상태·이벤트 스트림을 끝내야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 여는_중에_파괴되면_예외_없이_false를_돌려준다() => UniTask.ToCoroutine(async () =>
        {
            UniTask<bool> opening = _player.OpenAsync(GetTestVideoPath(), NewOptions(false), CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds);
            Object.Destroy(_go);
            Assert.IsFalse(await opening, "켜진 재생기");

            GameObject inactive = new GameObject("NeverEnabled");
            inactive.SetActive(false);
            MediaPlayer player = inactive.AddComponent<MediaPlayer>();
            bool isStateCompleted = false;
            bool isEventsCompleted = false;
            using System.IDisposable state = player.State.Subscribe(_ => { }, _ => isStateCompleted = true);
            using System.IDisposable events = player.Events.Subscribe(_ => { }, _ => isEventsCompleted = true);
            try
            {
                opening = player.OpenAsync(GetTestVideoPath(), NewOptions(false), CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds);
                Object.Destroy(inactive);
                Assert.IsFalse(await opening, "켜진 적 없는 재생기");
                Assert.AreEqual(MediaState.Closed, player.State.CurrentValue);
                Assert.IsTrue(isStateCompleted, "상태 스트림이 끝나지 않음");
                Assert.IsTrue(isEventsCompleted, "이벤트 스트림이 끝나지 않음");

                // 토큰 취소와 파괴가 같은 프레임에 일어나도 파괴될 때처럼 정리해야 함.
                GameObject cancelled = new GameObject("NeverEnabledCancelled");
                cancelled.SetActive(false);
                MediaPlayer cancelledPlayer = cancelled.AddComponent<MediaPlayer>();
                bool isCancelledCompleted = false;
                using System.IDisposable cancelledState = cancelledPlayer.State.Subscribe(_ => { }, _ => isCancelledCompleted = true);
                using CancellationTokenSource cts = new CancellationTokenSource();
                opening = cancelledPlayer.OpenAsync(GetTestVideoPath(), NewOptions(false), cts.Token).AwaitWithRealtimeTimeout(WaitSeconds);
                cts.Cancel();
                Object.Destroy(cancelled);
                Assert.IsFalse(await opening, "취소와 함께 파괴된 재생기");
                Assert.IsTrue(isCancelledCompleted, "취소와 함께 파괴되면 상태 스트림이 끝나지 않음");
            }
            finally
            {
                if (inactive) Object.DestroyImmediate(inactive);
            }
        });

        /// <summary>
        /// 꺼져 있는 동안 요청한 탐색은 시간이 초과돼도, 켜면 그 프레임이 보여야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 꺼진_동안_시간_초과된_탐색도_켜면_그_프레임이_보인다() => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenTestVideoAsync(false));
            _go.SetActive(false);
            Assert.IsFalse(await _player.SeekToFrameAsync(50, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds), "꺼져 있는데 탐색이 끝남");

            _go.SetActive(true);
            await UniTask.WaitUntil(() => _player.CurrentFrame >= 50 - FrameTolerance).AwaitWithRealtimeTimeout(WaitSeconds, "켠 뒤 탐색한 프레임이 보이지 않음");
            long shown = await AssertTextureShowsCurrentFrameAsync(() => _player.Texture);
            Assert.LessOrEqual(Mathf.Abs((int)(shown - 50)), FrameTolerance, $"요청 50, 보이는 그림 {shown}");
        });

        /// <summary>
        /// 끝난 영상은 껐다 켜도 끝난 채 마지막 그림이 보이고, 그 뒤 Play하면 처음부터 재생해야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 끝난_영상은_껐다_켜도_끝난_채다() => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenTestVideoAsync(false));
            _player.PlaybackRate = 4f;
            _player.Play();
            await UniTask.WaitUntil(() => _player.State.CurrentValue == MediaState.Finished)
                .AwaitWithRealtimeTimeout(WaitSeconds, "끝까지 재생해도 Finished가 되지 않음");
            _player.PlaybackRate = 1f;
            // 마지막 그림은 끝남 알림보다 늦게 올라올 수 있음.
            await UniTask.DelayFrame(10);
            long last = _player.CurrentFrame;

            await ToggleAsync();
            await WaitForFrameAsync();
            await UniTask.DelayFrame(10);
            long shown = await AssertTextureShowsCurrentFrameAsync(() => _player.Texture);
            Assert.LessOrEqual(Mathf.Abs((int)(shown - last)), FrameTolerance, $"끝난 그림 {last}, 켠 뒤 {shown}");
            Assert.AreEqual(MediaState.Finished, _player.State.CurrentValue);
            Assert.AreEqual(1, _received.FindAll(type => type == MediaEventType.FinishedPlaying).Count, "끝남을 다시 알림");

            _player.Play();
            await UniTask.WaitUntil(() => _player.CurrentFrame >= 5 && _player.CurrentFrame < 60).AwaitWithRealtimeTimeout(WaitSeconds, "Play해도 처음부터 재생하지 않음");
        });

        /// <summary>
        /// 여는 중이나 탐색 중에 껐다 켜도 열기와 탐색이 끝나고, 준비 알림은 한 번만 나가야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 여는_중과_탐색_중에_껐다_켜도_끝까지_한다() => UniTask.ToCoroutine(async () =>
        {
            UniTask<bool> opening = OpenTestVideoAsync(false);
            // 컴포넌트만 껐다 켜면 준비 중인 VideoPlayer에 준비를 한 번 더 요청하게 됨(Unity는 알림을 한 번만 보냄).
            _player.enabled = false;
            _player.enabled = true;
            await UniTask.DelayFrame(1);
            await ToggleAsync();
            Assert.IsTrue(await opening, "여는 중에 껐다 켜면 열지 못함");
            await UniTask.DelayFrame(10);
            Assert.AreEqual(1, _received.FindAll(type => type == MediaEventType.ReadyToPlay).Count, "준비 알림을 다시 보냄");

            UniTask<bool> seeking = _player.SeekToFrameAsync(60, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds);
            await ToggleAsync();
            Assert.IsTrue(await seeking, "탐색 중에 껐다 켜면 탐색이 끝나지 않음");
            Assert.LessOrEqual(Mathf.Abs((int)(_player.CurrentFrame - 60)), FrameTolerance, $"요청 60, 보이는 그림 {_player.CurrentFrame}");
        });

        /// <summary>
        /// 꺼져 있는 동안 파일이 사라져 오류가 났으면, 다시 껐다 켜도 열지 않고 오류를 또 알리지 않아야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 다시_켤_때_오류가_난_영상은_또_껐다_켜도_오류를_다시_알리지_않는다() => UniTask.ToCoroutine(async () =>
        {
            if (_backend != MediaBackendKind.UnityVideo) Assert.Ignore("FFmpeg 백엔드는 파일을 연 채로 두어 켤 때 다시 열지 않음");

            string path = Path.Combine(Application.temporaryCachePath, "MediaPlayerTests_removed.mp4");
            File.Copy(GetTestVideoPath(), path, true);
            LogAssert.ignoreFailingMessages = true;
            try
            {
                Assert.IsTrue(await _player.OpenAsync(path, NewOptions(false), CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds));
                _go.SetActive(false);
                await UniTask.WaitUntil(() => TryDelete(path)).AwaitWithRealtimeTimeout(WaitSeconds, "꺼진 재생기가 파일을 놓지 않음");
                _go.SetActive(true);
                await UniTask.WaitUntil(() => _player.State.CurrentValue == MediaState.Error).AwaitWithRealtimeTimeout(WaitSeconds, "파일이 없는데 오류가 되지 않음");

                await ToggleAsync();
                await UniTask.Delay(500, DelayType.UnscaledDeltaTime);
                Assert.AreEqual(1, _received.FindAll(type => type == MediaEventType.Error).Count, "오류를 다시 알림");
            }
            finally
            {
                LogAssert.ignoreFailingMessages = false;
                _player.Close();
                TryDelete(path);
            }
        });

        /// <summary>
        /// 멈춘 상태에서 프레임을 탐색하면 그 근처 그림이 올라오고, CurrentFrame이 보이는 그림과 같아야 함.
        /// Unity VideoPlayer 백엔드는 근사 탐색이므로 한 프레임 차이까지 허용함.
        /// </summary>
        [UnityTest]
        public IEnumerator 멈춘_상태에서_탐색하면_그_프레임이_보인다() => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenTestVideoAsync(false));

            bool sought = await _player.SeekToFrameAsync(45, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds);

            Assert.IsTrue(sought, "탐색이 끝나지 않음");
            long shown = await AssertTextureShowsCurrentFrameAsync(() => _player.Texture);
            Assert.LessOrEqual(Mathf.Abs((int)(shown - 45)), FrameTolerance, $"요청 45, 보이는 그림 {shown}");
            CollectionAssert.Contains(_received, MediaEventType.StartedSeeking);
            CollectionAssert.Contains(_received, MediaEventType.FinishedSeeking);
        });

        /// <summary>
        /// 탐색이 끝나기 전에 다른 프레임으로 탐색하면 앞의 탐색은 false, 뒤의 탐색만 true여야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 탐색_중에_다시_탐색하면_앞의_탐색은_false다() => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenTestVideoAsync(false));

            UniTask<bool> first = _player.SeekToFrameAsync(30, CancellationToken.None);
            UniTask<bool> second = _player.SeekToFrameAsync(60, CancellationToken.None);
            (bool firstDone, bool secondDone) = await UniTask.WhenAll(first, second).AwaitWithRealtimeTimeout(WaitSeconds);

            Assert.IsFalse(firstDone);
            Assert.IsTrue(secondDone);
            Assert.LessOrEqual(Mathf.Abs((int)(_player.CurrentFrame - 60)), FrameTolerance, $"요청 60, 보이는 그림 {_player.CurrentFrame}");
        });

        /// <summary>
        /// 끝난 영상을 탐색한 뒤 Play하면 처음이 아니라 탐색한 곳부터 재생해야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 끝난_뒤_탐색하고_Play하면_그곳부터_재생한다() => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenTestVideoAsync(false));
            _player.PlaybackRate = 4f;
            _player.Play();
            await UniTask.WaitUntil(() => _player.State.CurrentValue == MediaState.Finished)
                .AwaitWithRealtimeTimeout(WaitSeconds, "끝까지 재생해도 Finished가 되지 않음");

            _player.PlaybackRate = 1f;
            Assert.IsTrue(await _player.SeekToFrameAsync(60, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds));
            Assert.AreEqual(MediaState.Paused, _player.State.CurrentValue);
            _player.Play();
            // 처음으로 되감았다면 앞쪽 프레임이, 아니면 60 다음 프레임이 먼저 보임.
            await UniTask.WaitUntil(() => _player.CurrentFrame > 62 || (_player.CurrentFrame >= 0 && _player.CurrentFrame < 30))
                .AwaitWithRealtimeTimeout(WaitSeconds, "재생해도 그림이 넘어가지 않음");

            Assert.Greater(_player.CurrentFrame, 62, "Play가 처음으로 되감음");
        });

        /// <summary>
        /// 이미 취소된 토큰으로 열면 열려 있던 영상을 닫지 않고 false를 돌려줘야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 취소된_토큰으로_열면_열린_영상을_건드리지_않는다() => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenTestVideoAsync(false));
            using CancellationTokenSource cts = new CancellationTokenSource();
            cts.Cancel();

            bool opened = await _player.OpenAsync(GetTestVideoPath(), NewOptions(false), cts.Token);

            Assert.IsFalse(opened);
            Assert.IsTrue(_player.IsPrepared);
            Assert.AreEqual(MediaState.Ready, _player.State.CurrentValue);
        });

        /// <summary>
        /// 반복하지 않는 영상은 끝까지 재생하면 Finished 상태와 끝남 알림이 와야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 반복하지_않는_영상은_끝나면_Finished가_된다() => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenTestVideoAsync(false));
            _player.PlaybackRate = 4f;
            _player.Play();

            await UniTask.WaitUntil(() => _player.State.CurrentValue == MediaState.Finished)
                .AwaitWithRealtimeTimeout(WaitSeconds, "끝까지 재생해도 Finished가 되지 않음");

            CollectionAssert.Contains(_received, MediaEventType.FinishedPlaying);
            CollectionAssert.DoesNotContain(_received, MediaEventType.Looped);
        });

        /// <summary>
        /// 끝남 알림 안에서 닫아도 예외 없이 닫힌 상태로 끝나야 함(같은 Update에서 백엔드를 더 쓰지 않음).
        /// </summary>
        [UnityTest]
        public IEnumerator 끝남_알림_중에_닫아도_Closed가_된다() => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenTestVideoAsync(false));
            using System.IDisposable closeOnFinish = _player.Events.Subscribe(e =>
            {
                if (e.Type == MediaEventType.FinishedPlaying) _player.Close();
            });
            _player.PlaybackRate = 4f;
            _player.Play();

            await UniTask.WaitUntil(() => _player.State.CurrentValue == MediaState.Closed)
                .AwaitWithRealtimeTimeout(WaitSeconds, "끝남 알림에서 닫아도 Closed가 되지 않음");
            // 닫은 Update 뒤에도 예외(LogAssert 가 잡음)가 없는지 몇 프레임 더 돌림.
            await UniTask.DelayFrame(3);

            CollectionAssert.Contains(_received, MediaEventType.FinishedPlaying);
            Assert.IsFalse(_player.IsPrepared);
        });

        /// <summary>
        /// 반복 영상은 끝에서 반복 알림을 보내고 계속 재생해야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 반복_영상은_끝에서_Looped를_보내고_계속_재생한다() => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenTestVideoAsync(true));
            _player.PlaybackRate = 4f;
            _player.Play();

            await UniTask.WaitUntil(() => _received.Contains(MediaEventType.Looped))
                .AwaitWithRealtimeTimeout(WaitSeconds, "반복 알림이 오지 않음");

            Assert.AreEqual(MediaState.Playing, _player.State.CurrentValue);
            Assert.IsTrue(_player.IsPlaying);

            // 처음 쪽으로 돌아가 그림이 실제로 계속 넘어가는지 확인함.
            await UniTask.WaitUntil(() => _player.CurrentFrame >= 0 && _player.CurrentFrame < FrameCount / 2)
                .AwaitWithRealtimeTimeout(WaitSeconds, "반복 뒤 처음 쪽 그림이 오지 않음");
            long restarted = _player.CurrentFrame;
            await UniTask.WaitUntil(() => _player.CurrentFrame > restarted)
                .AwaitWithRealtimeTimeout(WaitSeconds, "반복 뒤 그림이 넘어가지 않음");
        });

        /// <summary>
        /// 반복한 뒤에 탐색해도 그 프레임이 보여야 함(FFmpeg 백엔드는 반복마다 네이티브 프레임 번호를 이어서 셈).
        /// </summary>
        [UnityTest]
        public IEnumerator 반복한_뒤_탐색하면_그_프레임이_보인다() => UniTask.ToCoroutine(async () =>
        {
            // Unity VideoPlayer는 배속 재생 직후 멈추고 탐색하면 seekCompleted 뒤에 키프레임부터 목표 앞 그림을 차례로 올림.
            Assert.IsTrue(await OpenTestVideoAsync(true));
            _player.PlaybackRate = 4f;
            _player.Play();
            await UniTask.WaitUntil(() => _received.Contains(MediaEventType.Looped))
                .AwaitWithRealtimeTimeout(WaitSeconds, "반복 알림이 오지 않음");

            _player.Pause();
            _player.PlaybackRate = 1f;
            Assert.IsTrue(await _player.SeekToFrameAsync(20, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds), "탐색이 끝나지 않음");

            long shown = await AssertTextureShowsCurrentFrameAsync(() => _player.Texture);
            Assert.LessOrEqual(Mathf.Abs((int)(shown - 20)), FrameTolerance, $"요청 20, 보이는 그림 {shown}");

            // 탐색한 곳부터 이어서 재생되는지 확인함.
            _player.Play();
            await UniTask.WaitUntil(() => _player.CurrentFrame > 22)
                .AwaitWithRealtimeTimeout(WaitSeconds, "탐색 뒤 재생해도 그림이 넘어가지 않음");
        });

        /// <summary>
        /// 반복 없이 끝 가까이까지 재생한 뒤 반복을 켜면 끝에서 멈추지 않고 처음으로 이어져야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 끝_가까이에서_반복을_켜면_처음으로_이어진다() => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenTestVideoAsync(false));
            // 1배속으로 끝 0.5초 전에 켬(멈칫이 있어도 끝나기 전에 켜지게).
            _player.Play();
            await UniTask.WaitUntil(() => _player.CurrentFrame >= FrameCount - 15)
                .AwaitWithRealtimeTimeout(WaitSeconds, "끝 가까이까지 재생되지 않음");

            _player.IsLooping = true;
            await UniTask.WaitUntil(() => _received.Contains(MediaEventType.Looped))
                .AwaitWithRealtimeTimeout(WaitSeconds, "반복 알림이 오지 않음");
            await UniTask.WaitUntil(() => _player.CurrentFrame >= 0 && _player.CurrentFrame < FrameCount / 2)
                .AwaitWithRealtimeTimeout(WaitSeconds, "반복 뒤 처음 쪽 그림이 오지 않음");
            long restarted = _player.CurrentFrame;
            await UniTask.WaitUntil(() => _player.CurrentFrame > restarted)
                .AwaitWithRealtimeTimeout(WaitSeconds, "반복 뒤 그림이 넘어가지 않음");

            CollectionAssert.DoesNotContain(_received, MediaEventType.FinishedPlaying);
        });

        /// <summary>
        /// MediaToRenderTexture는 위아래를 바로 세운 RGBA 그림을 내보내야 함(위쪽 줄이 흰색).
        /// </summary>
        [UnityTest]
        public IEnumerator MediaToRenderTexture는_바로_선_그림을_내보낸다() => UniTask.ToCoroutine(async () =>
        {
            MediaToRenderTexture output = _go.AddComponent<MediaToRenderTexture>();
            output.Player = _player;
            Assert.IsTrue(await OpenTestVideoAsync(false));
            Assert.IsTrue(await _player.SeekToFrameAsync(20, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds));
            await UniTask.DelayFrame(2);

            RenderTexture rt = output.Output;
            Assert.IsTrue(rt, "RenderTexture가 만들어지지 않음");
            Assert.AreEqual(VideoWidth, rt.width);
            // 새 그림 뒤 추가 복사가 늦게 바뀐 텍스처 내용까지 RenderTexture에 옮기는지 확인함. 위아래 방향은 아래 픽셀로 따로 봄.
            await AssertTextureShowsCurrentFrameAsync(() => output.Output);
            Texture2D pixels = ReadPixels(rt);
            try
            {
                Assert.Greater(pixels.GetPixel(AlwaysBlackColumnX, VideoHeight - 4).grayscale, 0.5f, "위쪽 줄이 흰색이 아님(뒤집힘)");
                Assert.Less(pixels.GetPixel(AlwaysBlackColumnX, 4).grayscale, 0.5f, "아래쪽 줄이 흰색임(뒤집힘)");
            }
            finally
            {
                Object.DestroyImmediate(pixels);
            }
        });

        /// <summary>
        /// MediaToRenderTexture는 FFmpeg 백엔드의 텍스처를 복사하지 않고 그대로 내보내고, 닫으면 마지막 그림을 남기고, 다시 열면 새 텍스처로 바뀌어야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator MediaToRenderTexture는_닫은_뒤에도_마지막_그림을_남긴다() => UniTask.ToCoroutine(async () =>
        {
            MediaToRenderTexture output = _go.AddComponent<MediaToRenderTexture>();
            output.Player = _player;
            Assert.IsTrue(await OpenTestVideoAsync(false));
            Assert.IsTrue(await _player.SeekToFrameAsync(20, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds));
            await UniTask.DelayFrame(2);
            long shown = await AssertTextureShowsCurrentFrameAsync(() => output.Output);
            if (_backend == MediaBackendKind.Ffmpeg) Assert.AreSame(_player.Texture, output.Output, "그대로 내보내지 않고 복사함");

            _player.Close();
            await UniTask.DelayFrame(3);

            Assert.IsTrue(output.Output, "닫은 뒤 RenderTexture가 없음");
            Assert.AreEqual(shown, ReadFrameIndex(output.Output), "닫은 뒤 마지막 그림이 남지 않음");

            Assert.IsTrue(await OpenTestVideoAsync(false));
            Assert.IsTrue(await _player.SeekToFrameAsync(40, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds));
            await UniTask.DelayFrame(2);
            await AssertTextureShowsCurrentFrameAsync(() => output.Output);
            if (_backend == MediaBackendKind.Ffmpeg) Assert.AreSame(_player.Texture, output.Output, "다시 연 뒤 그대로 내보내지 않음");
        });

        /// <summary>
        /// Player를 비우면 앞 재생기의 텍스처를 계속 내보내지 않고 그때의 그림을 남겨야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator MediaToRenderTexture는_Player를_비우면_그때의_그림을_남긴다() => UniTask.ToCoroutine(async () =>
        {
            MediaToRenderTexture output = _go.AddComponent<MediaToRenderTexture>();
            output.Player = _player;
            Assert.IsTrue(await OpenTestVideoAsync(false));
            Assert.IsTrue(await _player.SeekToFrameAsync(20, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds));
            await UniTask.DelayFrame(2);
            long shown = await AssertTextureShowsCurrentFrameAsync(() => output.Output);

            output.Player = null;
            Assert.IsTrue(await _player.SeekToFrameAsync(40, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds));
            await UniTask.DelayFrame(2);

            Assert.AreEqual(shown, ReadFrameIndex(output.Output), "Player를 비운 뒤에도 앞 재생기의 그림이 바뀜");
        });

        /// <summary>
        /// targetTexture를 연결했으면 재생기의 텍스처를 그대로 내보내지 않고 그 텍스처에 복사해야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator MediaToRenderTexture는_연결한_텍스처에_복사한다() => UniTask.ToCoroutine(async () =>
        {
            RenderTexture target = new RenderTexture(VideoWidth, VideoHeight, 0, RenderTextureFormat.ARGB32);
            MediaToRenderTexture output = _go.AddComponent<MediaToRenderTexture>();
            typeof(MediaToRenderTexture).GetField("targetTexture", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(output, target);
            output.Player = _player;
            try
            {
                Assert.IsTrue(await OpenTestVideoAsync(false));
                Assert.IsTrue(await _player.SeekToFrameAsync(20, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds));
                await UniTask.DelayFrame(2);

                Assert.AreSame(target, output.Output);
                await AssertTextureShowsCurrentFrameAsync(() => target);
            }
            finally
            {
                Object.DestroyImmediate(output);
                Object.DestroyImmediate(target);
            }
        });

        /// <summary>
        /// 열기를 취소하면 false를 돌려주고 닫힌 상태로 남아야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 열기를_취소하면_false와_Closed가_된다() => UniTask.ToCoroutine(async () =>
        {
            using CancellationTokenSource cts = new CancellationTokenSource();
            UniTask<bool> open = _player.OpenAsync(GetTestVideoPath(), NewOptions(false), cts.Token);
            cts.Cancel();

            bool opened = await open.AwaitWithRealtimeTimeout(WaitSeconds);

            Assert.IsFalse(opened);
            Assert.AreEqual(MediaState.Closed, _player.State.CurrentValue);
            Assert.IsFalse(_player.IsPrepared);
        });

        /// <summary>
        /// 열기를 기다리는 중에 다른 영상을 열면 앞의 열기는 false를 돌려주고 뒤의 열기만 성공해야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 열기_중에_다시_열면_앞의_열기는_false다() => UniTask.ToCoroutine(async () =>
        {
            UniTask<bool> first = _player.OpenAsync(GetTestVideoPath(), NewOptions(false), CancellationToken.None);
            UniTask<bool> second = _player.OpenAsync(GetTestVideoPath(), NewOptions(false), CancellationToken.None);

            (bool firstOpened, bool secondOpened) = await UniTask.WhenAll(first, second).AwaitWithRealtimeTimeout(WaitSeconds);

            Assert.IsFalse(firstOpened);
            Assert.IsTrue(secondOpened);
            Assert.AreEqual(MediaState.Ready, _player.State.CurrentValue);
        });

        /// <summary>
        /// Closing 알림 안에서 다시 Close를 불러도 닫힌 상태로 끝나야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator Closing_알림_중에_다시_Close해도_Closed가_된다() => UniTask.ToCoroutine(async () =>
        {
            Assert.IsTrue(await OpenTestVideoAsync(false));
            using System.IDisposable reentry = _player.Events.Subscribe(e =>
            {
                if (e.Type == MediaEventType.Closing) _player.Close();
            });

            _player.Close();

            Assert.AreEqual(MediaState.Closed, _player.State.CurrentValue);
            Assert.IsFalse(_player.IsPrepared);
        });

        /// <summary>
        /// 열기 중인 영상을 닫는 Closing 알림 안에서 다시 Close를 불러도 새 열기는 성공해야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 열기_중_Closing_알림에서_다시_Close해도_새_열기는_성공한다() => UniTask.ToCoroutine(async () =>
        {
            using System.IDisposable reentry = _player.Events.Subscribe(e =>
            {
                if (e.Type == MediaEventType.Closing) _player.Close();
            });
            UniTask<bool> first = _player.OpenAsync(GetTestVideoPath(), NewOptions(false), CancellationToken.None);
            UniTask<bool> second = _player.OpenAsync(GetTestVideoPath(), NewOptions(false), CancellationToken.None);

            (bool firstOpened, bool secondOpened) = await UniTask.WhenAll(first, second).AwaitWithRealtimeTimeout(WaitSeconds);

            Assert.IsFalse(firstOpened);
            Assert.IsTrue(secondOpened);
            Assert.AreEqual(MediaState.Ready, _player.State.CurrentValue);
        });

        /// <summary>
        /// Opening 상태 알림 안에서 닫으면 그 열기는 false로 끝나고 닫힌 상태로 남아야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator Opening_알림_중에_닫으면_열기는_false다() => UniTask.ToCoroutine(async () =>
        {
            using System.IDisposable reentry = _player.State.Subscribe(s =>
            {
                if (s == MediaState.Opening) _player.Close();
            });

            bool opened = await _player.OpenAsync(GetTestVideoPath(), NewOptions(false), CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds);

            Assert.IsFalse(opened);
            Assert.AreEqual(MediaState.Closed, _player.State.CurrentValue);
            Assert.IsFalse(_player.IsPrepared);
        });

        /// <summary>
        /// 한글과 공백이 든 경로의 영상도 열고 첫 그림을 보여 줘야 함.
        /// </summary>
        [UnityTest]
        public IEnumerator 한글과_공백이_든_경로도_연다() => UniTask.ToCoroutine(async () =>
        {
            string folder = Path.Combine(Application.temporaryCachePath, "영상 시험 폴더");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "프레임 번호.mp4");
            File.Copy(GetTestVideoPath(), path, true);
            try
            {
                MediaOpenOptions options = NewOptions(false);
                Assert.IsTrue(await _player.OpenAsync(path, options, CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds));
                _player.Play();
                await UniTask.WaitUntil(() => _received.Contains(MediaEventType.FirstFrameReady))
                    .AwaitWithRealtimeTimeout(WaitSeconds, "첫 그림 알림이 오지 않음");
            }
            finally
            {
                _player.Close();
                try
                {
                    Directory.Delete(folder, true);
                }
                catch (IOException)
                {
                    // 재생기가 파일을 아직 놓지 않았으면 임시 폴더는 남겨 둠(다음 실행에서 덮어씀).
                }
            }
        });

        /// <summary>
        /// 시험 영상을 열고 결과를 돌려줌.
        /// </summary>
        private UniTask<bool> OpenTestVideoAsync(bool loop)
        {
            return _player.OpenAsync(GetTestVideoPath(), NewOptions(loop), CancellationToken.None).AwaitWithRealtimeTimeout(WaitSeconds);
        }

        /// <summary>
        /// 이 시험의 백엔드로 여는 옵션(소리 끔).
        /// </summary>
        private MediaOpenOptions NewOptions(bool loop)
        {
            return new MediaOpenOptions { Backend = _backend, Loop = loop, Muted = true };
        }

        /// <summary>
        /// 패키지 안 시험 영상 폴더의 전체 경로를 돌려줌.
        /// </summary>
        internal static string GetMediaFolder()
        {
            return Path.GetFullPath(MediaFolder);
        }

        /// <summary>
        /// 시험 영상의 전체 경로를 돌려줌.
        /// </summary>
        private static string GetTestVideoPath()
        {
            return Path.Combine(GetMediaFolder(), H264File);
        }

        /// <summary>
        /// 파일을 지움. 재생기가 아직 쥐고 있으면 지우지 못하고 false.
        /// </summary>
        private static bool TryDelete(string path)
        {
            try
            {
                File.Delete(path);
                return true;
            }
            catch (IOException)
            {
                return false;
            }
        }

        /// <summary>
        /// 재생기 오브젝트를 끄고 몇 프레임 뒤 다시 켬.
        /// </summary>
        private async UniTask ToggleAsync()
        {
            _go.SetActive(false);
            await UniTask.DelayFrame(5);
            _go.SetActive(true);
        }

        /// <summary>
        /// 텍스처가 있는 첫 그림이 보일 때까지 기다려 그 번호를 돌려줌.
        /// </summary>
        private async UniTask<long> WaitForFrameAsync()
        {
            await UniTask.WaitUntil(() => _player.CurrentFrame >= 0 && _player.Texture).AwaitWithRealtimeTimeout(WaitSeconds, "그림이 다시 올라오지 않음");
            return _player.CurrentFrame;
        }

        /// <summary>
        /// 텍스처에 보이는 그림의 번호가 CurrentFrame과 같아질 때까지 기다린 뒤 확인하고, 보이는 번호를 돌려줌.
        /// </summary>
        private async UniTask<long> AssertTextureShowsCurrentFrameAsync(System.Func<Texture> getTexture)
        {
            float elapsed = 0f;
            long shown = ReadFrameIndex(getTexture());
            while (shown != _player.CurrentFrame && elapsed < TextureCatchUpSeconds)
            {
                await UniTask.Yield();
                elapsed += Time.unscaledDeltaTime;
                shown = ReadFrameIndex(getTexture());
            }

            Assert.AreEqual(_player.CurrentFrame, shown, "CurrentFrame이 텍스처에 보이는 그림과 다름");
            return shown;
        }

        /// <summary>
        /// 텍스처를 읽어 그려진 프레임 번호를 돌려줌.
        /// </summary>
        internal static long ReadFrameIndex(Texture texture)
        {
            Assert.IsTrue(texture, "텍스처가 없음");
            RenderTexture rt = RenderTexture.GetTemporary(texture.width, texture.height, 0, RenderTextureFormat.ARGB32);
            Graphics.Blit(texture, rt);
            Texture2D pixels = ReadPixels(rt);
            RenderTexture.ReleaseTemporary(rt);
            try
            {
                return DecodeFrameIndex(pixels);
            }
            finally
            {
                Object.DestroyImmediate(pixels);
            }
        }

        /// <summary>
        /// 텍스처에 시험 영상 그림이 보일 때까지 기다림. 부하가 크면 내용이 첫 그림 알림보다 몇 프레임 늦게 바뀔 수 있어 바로 판단하지 않음.
        /// </summary>
        internal static UniTask WaitForPictureAsync(System.Func<Texture> getTexture)
        {
            return UniTask.WaitUntil(() => HasPicture(getTexture())).AwaitWithRealtimeTimeout(TextureCatchUpSeconds, "텍스처가 비어 있음");
        }

        /// <summary>
        /// 텍스처에 시험 영상 그림이 들어 있는지. 모든 프레임에 있는 흰 띠가 위나 아래 끝에 보이는지로 판단함(방향은 상관없음).
        /// </summary>
        private static bool HasPicture(Texture texture)
        {
            RenderTexture rt = RenderTexture.GetTemporary(texture.width, texture.height, 0, RenderTextureFormat.ARGB32);
            Graphics.Blit(texture, rt);
            Texture2D pixels = ReadPixels(rt);
            RenderTexture.ReleaseTemporary(rt);
            bool hasBand = pixels.GetPixel(AlwaysBlackColumnX, pixels.height - 4).grayscale > 0.5f || pixels.GetPixel(AlwaysBlackColumnX, 4).grayscale > 0.5f;
            Object.DestroyImmediate(pixels);
            return hasBand;
        }

        /// <summary>
        /// RenderTexture를 CPU 텍스처로 읽어 옴.
        /// </summary>
        internal static Texture2D ReadPixels(RenderTexture rt)
        {
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = rt;
            Texture2D pixels = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
            pixels.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            pixels.Apply(false);
            RenderTexture.active = previous;
            return pixels;
        }

        /// <summary>
        /// 막대 8개의 밝기로 프레임 번호를 되읽음. 세로 가운데 줄은 위아래가 뒤집혀도 막대 영역이라 방향과 상관없음.
        /// </summary>
        internal static long DecodeFrameIndex(Texture2D pixels)
        {
            int y = pixels.height / 2;
            int barWidth = pixels.width / 8;
            long value = 0;
            for (int bit = 0; bit < 8; bit++)
            {
                if (pixels.GetPixel(bit * barWidth + barWidth / 2, y).grayscale > 0.5f) value |= 1L << bit;
            }

            return value;
        }
    }
}
