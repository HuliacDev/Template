using System;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Logging;
using R3;
using UnityEngine;
using VContainer;
using ZLogger;

namespace HuliacDev.Video
{
    /// <summary>
    /// 영상 하나를 열고 재생·탐색하는 컴포넌트. 실제 디코딩은 백엔드(Unity VideoPlayer, FFmpeg)가 맡고, 화면에는 출력 컴포넌트
    /// (MovieRawImage, MovieToMaterial, MovieToRenderTexture)가 Texture를 가져가 그림.
    /// <para>
    /// CurrentFrame·CurrentTime은 디코더 시계가 아니라 지금 Texture에 올라와 있는 그림 기준이고, 탐색도 그 그림이 올라온 때 끝난 것으로 봄.
    /// </para>
    /// </summary>
    public sealed class MoviePlayer : MonoBehaviour, IMovieBackendListener
    {
        private const float SeekTimeoutSeconds = 5f;

        private readonly Subject<MovieEvent> _events = new Subject<MovieEvent>();
        private readonly ReactiveProperty<MovieState> _state = new ReactiveProperty<MovieState>(MovieState.Closed);
        private ILogger<MoviePlayer> _logger;
        private IMovieBackend _backend;
        private string _openedPath;
        private string _lastError;
        private long _lastTextureFrame = -1;
        private int _textureUpdateCount;
        private int _openVersion;
        private int _seekVersion;
        // 지금 Closing 알림을 보내는 중인 닫기의 버전. 없으면 -1
        private int _closingVersion = -1;
        private float _playbackRate = 1f;
        private float _volume = 1f;
        private bool _isLooping;
        private bool _isMuted;
        private bool _hasFirstFrame;
        private bool _isPrepared;
        private bool _isDestroyed;

        /// <summary>
        /// VContainer 의존성 주입. 로거 할당. 주입 없이 만든 재생기도 로그 없이 동작함.
        /// </summary>
        [Inject]
        public void Construct(ILogger<MoviePlayer> logger)
        {
            _logger = logger;
        }

        /// <summary>
        /// 상태. Closed → Opening → Ready → Playing ⇄ Paused → Finished, 실패하면 Error.
        /// </summary>
        public ReadOnlyReactiveProperty<MovieState> State => _state;

        /// <summary>
        /// 재생기 알림(준비, 시작, 첫 그림, 끝남, 반복, 탐색, 오류 등).
        /// </summary>
        public Observable<MovieEvent> Events => _events;

        /// <summary>
        /// 열고 있는 파일의 전체 경로. 열지 않았으면 null.
        /// </summary>
        public string OpenedPath => _openedPath;

        /// <summary>
        /// 마지막 오류 메시지. 없으면 null.
        /// </summary>
        public string LastError => _lastError;

        /// <summary>
        /// 지금 쓰는 백엔드. 열지 않았으면 Auto.
        /// </summary>
        public MovieBackendKind ActiveBackend => _backend != null ? _backend.Kind : MovieBackendKind.Auto;

        public bool IsPrepared => _isPrepared;

        public bool IsPlaying => _backend != null && _backend.IsPlaying;

        public bool IsSeeking => _backend != null && _backend.IsSeeking;

        public MovieInfo Info => _backend != null ? _backend.Info : default;

        /// <summary>
        /// 지금 보이는 그림의 RGBA 텍스처. 첫 그림이 올라오기 전에는 null. 영상을 닫으면 파괴될 수 있으므로 오래 들고 있지 말 것.
        /// </summary>
        public Texture Texture => _backend != null ? _backend.Texture : null;

        /// <summary>
        /// Texture를 그릴 때 알아야 할 배치(위아래 뒤집힘, 알파 유무).
        /// </summary>
        public MovieTextureLayout TextureLayout => _backend != null ? _backend.TextureLayout : default;

        /// <summary>
        /// 지금 보이는 그림의 프레임 번호. 첫 그림 전에는 -1.
        /// </summary>
        public long CurrentFrame => _backend != null ? _backend.TextureFrame : -1;

        /// <summary>
        /// 지금 보이는 그림의 시각(초). 첫 그림 전에는 0.
        /// </summary>
        public double CurrentTime
        {
            get
            {
                long frame = CurrentFrame;
                double frameRate = Info.FrameRate;
                return frame >= 0 && frameRate > 0d ? frame / frameRate : 0d;
            }
        }

        /// <summary>
        /// 새 그림이 Texture에 올라올 때마다 1씩 늘어남. 출력 컴포넌트가 다시 그릴지 판단할 때 씀.
        /// </summary>
        public int TextureUpdateCount => _textureUpdateCount;

        /// <summary>
        /// 끝에서 처음으로 돌아갈지. 열기 전에 바꾸면 다음에 열 때 적용됨.
        /// </summary>
        public bool IsLooping
        {
            get => _isLooping;
            set
            {
                _isLooping = value;
                if (_backend != null) _backend.SetLooping(value);
            }
        }

        /// <summary>
        /// 재생 배속(1이 원래 속도).
        /// </summary>
        public float PlaybackRate
        {
            get => _playbackRate;
            set
            {
                _playbackRate = value;
                if (_backend != null) _backend.SetPlaybackRate(value);
            }
        }

        /// <summary>
        /// 음량 0~1.
        /// </summary>
        public float Volume
        {
            get => _volume;
            set
            {
                _volume = Mathf.Clamp01(value);
                if (_backend != null) _backend.SetVolume(_volume);
            }
        }

        /// <summary>
        /// 소리를 끌지.
        /// </summary>
        public bool IsMuted
        {
            get => _isMuted;
            set
            {
                _isMuted = value;
                if (_backend != null) _backend.SetMuted(value);
            }
        }

        /// <summary>
        /// 영상을 열고 재생할 준비가 될 때까지 기다림. 열었으면 true, 파일이 없거나 오류·시간 초과·취소면 false(사유는 LastError와 로그).
        /// <para>
        /// path가 상대 경로면 StreamingAssets 기준으로 찾음. 열려 있던 영상은 먼저 닫음. options가 null이면 기본값을 씀.
        /// options의 Loop·Volume·Muted가 IsLooping·Volume·IsMuted를 덮어씀.
        /// </para>
        /// </summary>
        public async UniTask<bool> OpenAsync(string path, MovieOpenOptions options, CancellationToken cancellationToken)
        {
            if (_isDestroyed || cancellationToken.IsCancellationRequested) return false;

            int before = _openVersion;
            bool bumped = CloseCore();
            // Closing·상태 알림 구독자가 그 사이에 다른 영상을 열었으면(실패했어도) 그 결과를 살리고 이 열기는 그만둠.
            if (_openVersion != (bumped ? before + 1 : before)) return false;
            if (options == null) options = new MovieOpenOptions();
            _lastError = null;

            int version = ++_openVersion;
            string fullPath = ResolvePath(path);
            if (fullPath == null || !File.Exists(fullPath))
            {
                Fail(ZStringConcat("File not found: ", path));
                return false;
            }

            _openedPath = fullPath;
            _isLooping = options.Loop;
            _volume = Mathf.Clamp01(options.Volume);
            _isMuted = options.Muted;
            _state.Value = MovieState.Opening;
            // Opening 상태 구독자가 닫거나 다른 영상을 열었으면 백엔드를 만들지 않음.
            if (version != _openVersion) return false;
            _backend = CreateBackend(options.Backend);
            _backend.Open(fullPath, options);

            bool isOpened = await WaitUntilPreparedAsync(version, options.OpenTimeoutSeconds, cancellationToken);
            if (version != _openVersion) return false;
            if (!isOpened)
            {
                // 백엔드 오류로 끝났으면 상태(Error)와 사유는 두고 백엔드만 놓음.
                IMovieBackend failed = ReleaseBackend();
                if (failed != null) failed.Dispose();
                return false;
            }

            _backend.SetPlaybackRate(_playbackRate);
            if (options.AutoPlay) Play();
            return true;
        }

        /// <summary>
        /// 열린 영상을 닫고 텍스처를 놓음. 열려 있지 않으면 오류 상태만 Closed로 돌림.
        /// </summary>
        public void Close()
        {
            CloseCore();
        }

        /// <summary>
        /// Close 본체. 기다리는 열기·탐색을 끊으려고 버전을 올렸으면 true.
        /// </summary>
        private bool CloseCore()
        {
            if (_backend == null)
            {
                // 바깥 닫기의 Closing 알림 중에 다시 불렸으면 바깥 닫기가 백엔드를 놓고 Closed로 바꾸므로 아무것도 하지 않음.
                if (_openVersion == _closingVersion) return false;

                // 백엔드를 만들기 전(Opening 상태 알림 중)에 닫으면 그 열기를 그만두게 함.
                bool isOpening = _state.Value == MovieState.Opening;
                if (isOpening)
                {
                    _openVersion++;
                    _openedPath = null;
                }

                // 열린 영상이 없으면 그 밖의 버전은 그대로 둠.
                if (isOpening || _state.Value == MovieState.Error) _state.Value = MovieState.Closed;
                return isOpening;
            }

            int version = ++_openVersion;
            _seekVersion++;
            int previousClosing = _closingVersion;
            _closingVersion = version;
            // 알림 구독자가 다시 Close·OpenAsync를 불러도 같은 백엔드를 두 번 닫지 않게, 먼저 떼어 낸 뒤 알림을 보냄.
            IMovieBackend backend = ReleaseBackend();
            try
            {
                _events.OnNext(new MovieEvent(MovieEventType.Closing));
            }
            finally
            {
                try
                {
                    backend.Dispose();
                }
                finally
                {
                    _closingVersion = previousClosing;
                    // 알림 중에 새 영상을 열었으면(실패했어도) 그 상태를 덮어쓰지 않음.
                    if (version == _openVersion) _state.Value = MovieState.Closed;
                }
            }

            return true;
        }

        /// <summary>
        /// 재생을 시작하거나 이어 감. 끝난 영상이면 처음부터 다시 재생함.
        /// </summary>
        public void Play()
        {
            if (!_isPrepared) return;

            MovieState previous = _state.Value;
            if (previous == MovieState.Finished) _backend.SeekToFrame(0);
            _backend.Play();
            _state.Value = MovieState.Playing;
            _events.OnNext(new MovieEvent(previous == MovieState.Paused ? MovieEventType.Unpaused : MovieEventType.Started));
        }

        /// <summary>
        /// 재생을 멈춤. 지금 보이는 그림은 그대로 둠.
        /// </summary>
        public void Pause()
        {
            if (!_isPrepared || _state.Value != MovieState.Playing) return;

            _backend.Pause();
            _state.Value = MovieState.Paused;
            _events.OnNext(new MovieEvent(MovieEventType.Paused));
        }

        /// <summary>
        /// 재생을 멈추고 첫 프레임으로 돌아감.
        /// </summary>
        public void Stop()
        {
            if (!_isPrepared) return;

            // 기다리던 탐색이 처음으로 옮긴 결과를 자기 완료로 보지 않게 끊음.
            _seekVersion++;
            _backend.Pause();
            _backend.SeekToFrame(0);
            _state.Value = MovieState.Ready;
        }

        /// <summary>
        /// seconds 시각의 프레임으로 옮기고 그 그림이 올라올 때까지 기다림. SeekToFrameAsync와 같음.
        /// </summary>
        public UniTask<bool> SeekAsync(double seconds, CancellationToken cancellationToken)
        {
            double frameRate = Info.FrameRate;
            long frame = frameRate > 0d ? (long)Math.Floor(seconds * frameRate + 1e-6) : 0;
            return SeekToFrameAsync(frame, cancellationToken);
        }

        /// <summary>
        /// frame 으로 옮기고 그 그림이 Texture에 올라올 때까지 기다림. 끝났으면 true, 열려 있지 않거나 시간 초과·취소·다른 열기로 끊기면 false.
        /// <para>
        /// FFmpeg 백엔드는 요청한 프레임이 올라옴(그 번호의 프레임이 없는 구간·파일 끝에서는 그 앞 프레임). Unity VideoPlayer 백엔드는 가까운 프레임일 수 있음. 보이는 번호는 CurrentFrame으로 확인할 것.
        /// 재생 중이면 탐색 뒤에도 계속 재생함.
        /// </para>
        /// </summary>
        public async UniTask<bool> SeekToFrameAsync(long frame, CancellationToken cancellationToken)
        {
            if (!_isPrepared || cancellationToken.IsCancellationRequested) return false;

            long last = Math.Max(0L, Info.FrameCount - 1);
            long target = Math.Clamp(frame, 0L, last);
            int version = _openVersion;
            int seekVersion = ++_seekVersion;
            _events.OnNext(new MovieEvent(MovieEventType.StartedSeeking));
            // 알림 구독자가 닫거나 다른 탐색을 시작했으면 이 탐색은 하지 않음.
            if (version != _openVersion || seekVersion != _seekVersion || _backend == null) return false;

            _backend.SeekToFrame(target);
            // 끝난 영상을 옮기면 Play가 처음으로 되감지 않고 옮긴 곳부터 재생하게 멈춤 상태로 바꿈.
            if (_state.Value == MovieState.Finished) _state.Value = MovieState.Paused;

            float elapsed = 0f;
            try
            {
                while (version == _openVersion && seekVersion == _seekVersion && _backend != null && _backend.IsSeeking)
                {
                    if (elapsed >= SeekTimeoutSeconds)
                    {
                        if (_logger != null) _logger.ZLogWarning($"[MoviePlayer] Seek to frame {target} timed out after {SeekTimeoutSeconds}s: {_openedPath}");
                        // 끝나지 않은 탐색이 IsSeeking 을 계속 붙잡지 않게 풂.
                        _backend.CancelSeek();
                        return false;
                    }

                    await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
                    elapsed += Time.unscaledDeltaTime;
                }
            }
            catch (OperationCanceledException)
            {
                return false;
            }

            // 기다리는 동안 다른 탐색이 시작됐거나 백엔드 오류가 나면 이 탐색은 실패로 봄.
            if (version != _openVersion || seekVersion != _seekVersion || _state.Value == MovieState.Error) return false;

            // 탐색 결과 그림의 프레임 번호를 다음 Update보다 먼저 반영해, 완료 직후 읽는 TextureUpdateCount·CurrentFrame이 맞게 함.
            TrackTextureUpdate();
            _events.OnNext(new MovieEvent(MovieEventType.FinishedSeeking));
            return true;
        }

        /// <summary>
        /// 백엔드를 돌리고 새 그림이 올라왔는지 확인함.
        /// </summary>
        private void Update()
        {
            if (_backend == null) return;

            _backend.Update();
            // 끝남·반복·오류 알림을 받은 쪽이 닫았으면 백엔드가 없음.
            if (_backend == null) return;

            TrackTextureUpdate();
        }

        /// <summary>
        /// 영상을 닫고 알림 스트림을 끝냄.
        /// </summary>
        private void OnDestroy()
        {
            _isDestroyed = true;
            try
            {
                Close();
            }
            finally
            {
                _events.Dispose();
                _state.Dispose();
            }
        }

        /// <summary>
        /// 백엔드의 텍스처 프레임 번호가 바뀌었으면 갱신 횟수를 늘리고, 처음이면 첫 그림 알림을 보냄.
        /// </summary>
        private void TrackTextureUpdate()
        {
            long frame = _backend.TextureFrame;
            if (frame < 0 || frame == _lastTextureFrame) return;

            _lastTextureFrame = frame;
            _textureUpdateCount++;
            if (_hasFirstFrame) return;

            _hasFirstFrame = true;
            _events.OnNext(new MovieEvent(MovieEventType.FirstFrameReady));
        }

        /// <summary>
        /// 백엔드 준비가 끝나거나 실패할 때까지 기다림. 준비되면 true.
        /// </summary>
        private async UniTask<bool> WaitUntilPreparedAsync(int version, float timeoutSeconds, CancellationToken cancellationToken)
        {
            float elapsed = 0f;
            try
            {
                while (version == _openVersion && !_isPrepared && _state.Value == MovieState.Opening)
                {
                    if (elapsed >= timeoutSeconds)
                    {
                        // 준비되지 않은 영상이라 Closing 없이 백엔드를 먼저 놓고 오류를 알려(Opening → Error),
                        // 오류 알림에서 바로 다시 연 영상을 닫지 않게 함.
                        string path = _openedPath;
                        _openVersion++;
                        _seekVersion++;
                        IMovieBackend timedOut = ReleaseBackend();
                        try
                        {
                            if (timedOut != null) timedOut.Dispose();
                        }
                        finally
                        {
                            Fail(ZStringConcat("Open timed out: ", path));
                        }

                        return false;
                    }

                    await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
                    elapsed += Time.unscaledDeltaTime;
                }
            }
            catch (OperationCanceledException)
            {
                // 백엔드 오류로 이미 Error면 상태와 사유를 두고, 백엔드는 OpenAsync가 놓음.
                if (version == _openVersion && _state.Value != MovieState.Error) Close();
                return false;
            }

            return version == _openVersion && _isPrepared;
        }

        /// <summary>
        /// 백엔드를 떼어 내고 열린 영상 정보를 지움. 백엔드를 Dispose하지는 않고 돌려줌(없으면 null). 상태는 바꾸지 않음.
        /// </summary>
        private IMovieBackend ReleaseBackend()
        {
            IMovieBackend backend = _backend;
            _backend = null;
            _openedPath = null;
            _isPrepared = false;
            _hasFirstFrame = false;
            _lastTextureFrame = -1;
            return backend;
        }

        /// <summary>
        /// 요청한 백엔드를 만듦. Auto·Ffmpeg는 네이티브 DLL을 쓸 수 있으면 FFmpeg 백엔드, 아니면 Unity VideoPlayer.
        /// Ffmpeg를 골랐는데 쓸 수 없으면 이유를 경고로 남김.
        /// </summary>
        private IMovieBackend CreateBackend(MovieBackendKind kind)
        {
            if (kind != MovieBackendKind.UnityVideo)
            {
                if (FfmpegNative.IsAvailable) return new FfmpegBackend(transform, this);

                if (kind == MovieBackendKind.Ffmpeg && _logger != null)
                {
                    _logger.ZLogWarning($"[MoviePlayer] FFmpeg backend is not available ({FfmpegNative.UnavailableReason}); using Unity VideoPlayer: {_openedPath}");
                }
            }

            return new UnityVideoBackend(transform, this);
        }

        /// <summary>
        /// 상대 경로는 StreamingAssets 기준 전체 경로로 바꿈. 비어 있으면 null.
        /// </summary>
        private static string ResolvePath(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;

            return Path.IsPathRooted(path) ? Path.GetFullPath(path) : Path.GetFullPath(Path.Combine(Application.streamingAssetsPath, path));
        }

        /// <summary>
        /// 두 문자열을 이음. 실패 경로에서만 쓰므로 할당을 신경 쓰지 않음.
        /// </summary>
        private static string ZStringConcat(string a, string b)
        {
            return Cysharp.Text.ZString.Concat(a, b);
        }

        /// <summary>
        /// 오류 상태로 바꾸고 알림·로그를 남김.
        /// </summary>
        private void Fail(string message)
        {
            _lastError = message;
            _state.Value = MovieState.Error;
            if (_logger != null) _logger.ZLogError($"[MoviePlayer] {message}");
            _events.OnNext(new MovieEvent(MovieEventType.Error, message));
        }

        /// <summary>
        /// 백엔드 준비가 끝나면 정보·준비 알림을 보냄.
        /// </summary>
        void IMovieBackendListener.OnBackendPrepared(IMovieBackend source)
        {
            if (!ReferenceEquals(source, _backend) || _state.Value == MovieState.Error) return;

            int version = _openVersion;
            _isPrepared = true;
            _state.Value = MovieState.Ready;
            // 앞 알림(상태 포함)의 구독자가 닫거나 다시 열었으면 뒤 알림은 보내지 않음.
            if (version != _openVersion) return;
            _events.OnNext(new MovieEvent(MovieEventType.MetaDataReady));
            if (version == _openVersion) _events.OnNext(new MovieEvent(MovieEventType.ReadyToPlay));
        }

        /// <summary>
        /// 반복하지 않는 영상이 끝나면 끝남 상태로 바꿈.
        /// </summary>
        void IMovieBackendListener.OnBackendFinished(IMovieBackend source)
        {
            if (!ReferenceEquals(source, _backend) || _state.Value == MovieState.Error) return;

            int version = _openVersion;
            _state.Value = MovieState.Finished;
            if (version == _openVersion) _events.OnNext(new MovieEvent(MovieEventType.FinishedPlaying));
        }

        /// <summary>
        /// 반복 영상이 처음으로 돌아갔음을 알림.
        /// </summary>
        void IMovieBackendListener.OnBackendLooped(IMovieBackend source)
        {
            if (!ReferenceEquals(source, _backend) || _state.Value == MovieState.Error) return;

            _events.OnNext(new MovieEvent(MovieEventType.Looped));
        }

        /// <summary>
        /// 백엔드 오류를 오류 상태와 알림으로 바꿈. 오류 뒤에는 Play·탐색을 받지 않음(다시 열어야 함).
        /// </summary>
        void IMovieBackendListener.OnBackendError(IMovieBackend source, string message)
        {
            if (!ReferenceEquals(source, _backend)) return;

            _isPrepared = false;
            Fail(ZStringConcat("Playback error: ", message));
        }
    }
}
