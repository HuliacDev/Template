using System;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using HuliacDev.Data;
using HuliacDev.UI;
using Microsoft.Extensions.Logging;
using R3;
using UnityEngine;
using UnityEngine.Rendering;
using VContainer;
using ZLogger;

namespace HuliacDev.Video
{
    /// <summary>
    /// 영상 하나를 열고 재생·탐색하는 컴포넌트. 실제 디코딩은 백엔드(Unity VideoPlayer, FFmpeg)가 맡고, 화면에는 출력 컴포넌트
    /// (MediaRawImage, MediaToMaterial, MediaToRenderTexture)가 Texture를 가져가 그림.
    /// <para>
    /// CurrentFrame·CurrentTime은 디코더 시계가 아니라 지금 Texture에 올라와 있는 그림 기준이고, 탐색도 그 그림이 올라온 때 끝난 것으로 봄.
    /// </para>
    /// <para>
    /// SoundManager가 있으면(주입받거나 Construct로 넘김) 소리가 SoundCategory 카테고리(기본 Video)의 볼륨과 출력 장치를 따름.
    /// </para>
    /// </summary>
    public class MediaPlayer : MonoBehaviour, IMediaBackendListener
    {
        private const float SeekTimeoutSeconds = 5f;
        // 외부 시계와 이보다 멀면 탐색으로 맞춤(초).
        private const double SyncSeekSeconds = 0.5;
        // 외부 시계를 따라갈 때 배속을 바꾸는 최대 비율.
        private const double SyncMaxRateOffset = 0.1;
        // 재생 통계의 초당 그림 수를 재는 구간(초).
        private const double StatisticsWindowSeconds = 1.0;
        // Unity VideoPlayer 백엔드는 부하가 크면 텍스처 내용이 탐색 완료 알림보다 늦게 바뀌어, 프레임을 읽기 전에 이만큼 기다림(초).
        private const float UnityTextureCatchUpSeconds = 0.2f;

        [Tooltip("소리 카테고리(Settings.json의 soundCategories). SoundManager가 있으면 이 카테고리의 볼륨과 출력 장치를 따름. 비우면 따르지 않음.")]
        [SerializeField] private string soundCategory = SoundCategorySetting.Video;

        private readonly Subject<MediaEvent> _events = new Subject<MediaEvent>();
        private readonly ReactiveProperty<MediaState> _state = new ReactiveProperty<MediaState>(MediaState.Closed);
        private ILogger<MediaPlayer> _logger;
        private SoundManager _soundManager;
        private IDisposable _soundSubscription;
        private IMediaBackend _backend;
        private string _openedPath;
        private string _lastError;
        // 소리를 보낼 출력 장치 ID(SoundManager 카테고리). null이면 Unity 기본 출력
        private string _audioDeviceId;
        private double _measuredFrameRate;
        private double _statisticsWindowSeconds;
        // 외부 시계를 따라 탐색할 때 앞서 잡을 시간(초). 지난 동기화 탐색에 걸린 시간.
        private double _syncSeekLead;
        private long _lastTextureFrame = -1;
        private long _presentedFrames;
        private long _skippedFrames;
        private int _textureUpdateCount;
        private int _statisticsWindowFrames;
        // SyncToTime을 마지막으로 부른 Time.frameCount
        private int _syncFrame;
        private int _openVersion;
        private int _seekVersion;
        // 지금 Closing 알림을 보내는 중인 닫기의 버전. 없으면 -1
        private int _closingVersion = -1;
        private float _playbackRate = 1f;
        private float _volume = 1f;
        // SoundManager 카테고리 볼륨(음소거면 0). Volume에 곱해 백엔드에 넘김
        private float _categoryGain = 1f;
        // 외부 시계를 따라가느라 백엔드에 넣은 배속
        private float _nudgedRate;
        private bool _isLooping;
        private bool _isMuted;
        private bool _hasFirstFrame;
        private bool _isPrepared;
        private bool _isDestroyed;
        // 다음 새 그림은 탐색·처음으로 돌아가기 결과라 건너뛴 프레임으로 세지 않음.
        private bool _isStatisticsResync;
        // 외부 시계를 따라가느라 백엔드 배속을 PlaybackRate와 다르게 바꿔 둠.
        private bool _isRateNudged;
        // 외부 시계를 따라 탐색하는 중(끝날 때까지 SyncToTime은 맞추지 않음).
        private bool _isSyncSeeking;

        /// <summary>
        /// VContainer 의존성 주입. 로거와 씬에 있으면 SoundManager를 받음. 주입 없이 만든 재생기도 로그·카테고리 없이 동작함.
        /// </summary>
        [Inject]
        public virtual void Construct(ILogger<MediaPlayer> logger, IObjectResolver resolver)
        {
            Construct(logger, resolver.ResolveOrDefault<SoundManager>());
        }

        /// <summary>
        /// 주입 없이 만든 재생기에 로거와 SoundManager를 넣음(없으면 생략. null 리터럴은 주입용 오버로드와 겹쳐 컴파일되지 않음). SoundManager를 넣으면 소리가 SoundCategory 카테고리를 따름.
        /// </summary>
        public virtual void Construct(ILogger<MediaPlayer> logger, SoundManager soundManager = null)
        {
            _logger = logger;
            if (_soundSubscription != null) _soundSubscription.Dispose();
            _soundSubscription = null;
            _soundManager = soundManager;
            if (soundManager) _soundSubscription = soundManager.OutputChanged.Subscribe(this, static (_, player) => player.ApplySoundOutput());
            ApplySoundOutput();
        }

        /// <summary>
        /// 소리 카테고리(Settings.json의 soundCategories, 기본 Video). SoundManager가 있으면 이 카테고리의 볼륨(카테고리 volume × masterVolume ×
        /// SoundManager.SetMasterVolume, 음소거)을 Volume에 곱하고, 고른 출력 장치로 소리를 보냄. 비우면 따르지 않음(볼륨 그대로, Unity 기본 출력).
        /// 열린 영상에도 바로 적용됨. 다만 Unity VideoPlayer 백엔드는 카테고리 없이 연 영상의 출력 장치를 다음에 열 때부터 바꿈.
        /// </summary>
        public string SoundCategory
        {
            get => soundCategory;
            set
            {
                soundCategory = value;
                ApplySoundOutput();
            }
        }

        /// <summary>
        /// 상태. Closed → Opening → Ready → Playing ⇄ Paused → Finished, 실패하면 Error.
        /// </summary>
        public ReadOnlyReactiveProperty<MediaState> State => _state;

        /// <summary>
        /// 재생기 알림(준비, 시작, 첫 그림, 끝남, 반복, 탐색, 오류 등).
        /// </summary>
        public Observable<MediaEvent> Events => _events;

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
        public MediaBackendKind ActiveBackend => _backend != null ? _backend.Kind : MediaBackendKind.Auto;

        public bool IsPrepared => _isPrepared;

        public bool IsPlaying => _backend != null && _backend.IsPlaying;

        public bool IsSeeking => _backend != null && _backend.IsSeeking;

        public MediaInfo Info => _backend != null ? _backend.Info : default;

        /// <summary>
        /// 열린 영상을 하드웨어 디코딩(D3D11VA)으로 풀고 있음. MediaOpenOptions.HardwareDecoding을 켜도 장치·코덱이 맞지 않으면
        /// 소프트웨어로 열리므로 여기서 확인함. Unity VideoPlayer 백엔드는 알 수 없어 늘 false.
        /// </summary>
        public bool IsHardwareDecoding => _backend != null && _backend.IsHardwareDecoding;

        /// <summary>
        /// 지금 보이는 그림의 RGBA 텍스처. 첫 그림이 올라오기 전에는 null. 영상을 닫으면 파괴될 수 있으므로 오래 들고 있지 말 것.
        /// </summary>
        public Texture Texture => _backend != null ? _backend.Texture : null;

        /// <summary>
        /// Texture를 그릴 때 알아야 할 배치(위아래 뒤집힘, 알파 유무).
        /// </summary>
        public MediaTextureLayout TextureLayout => _backend != null ? _backend.TextureLayout : default;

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
        /// 재생 통계(올라온 그림 수, 건너뛴 프레임 수, 최근 초당 그림 수).
        /// </summary>
        public MediaStatistics Statistics => new MediaStatistics(_presentedFrames, _skippedFrames, _measuredFrameRate);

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
                // 외부 시계를 따라가던 배속은 덮였으므로 다음 SyncToTime이 다시 넣게 함.
                _isRateNudged = false;
                if (_backend != null) _backend.SetPlaybackRate(value);
            }
        }

        /// <summary>
        /// 음량 0~1. SoundManager 카테고리를 따르면 카테고리 볼륨을 곱해 냄(이 값은 그대로).
        /// </summary>
        public float Volume
        {
            get => _volume;
            set
            {
                _volume = Mathf.Clamp01(value);
                if (_backend != null) _backend.SetVolume(_volume * _categoryGain);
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
        public virtual async UniTask<bool> OpenAsync(string path, MediaOpenOptions options, CancellationToken cancellationToken)
        {
            // 켜진 적 없이 파괴되면 OnDestroy가 없어 _isDestroyed가 서지 않으므로 오브젝트도 확인함.
            if (_isDestroyed || !this || cancellationToken.IsCancellationRequested) return false;

            int before = _openVersion;
            bool bumped = CloseCore();
            // Closing·상태 알림 구독자가 그 사이에 다른 영상을 열었으면(실패했어도) 그 결과를 살리고 이 열기는 그만둠.
            if (_openVersion != (bumped ? before + 1 : before)) return false;
            if (options == null) options = new MediaOpenOptions();
            ResetStatistics();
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
            _state.Value = MediaState.Opening;
            // Opening 상태 구독자가 닫거나 다른 영상을 열었으면 백엔드를 만들지 않음.
            if (version != _openVersion) return false;
            ApplySoundOutput();
            _backend = CreateBackend(options.Backend);
            _backend.Open(fullPath, options);
            // 열기 실패를 동기로 알렸을 때 구독자가 닫거나 다른 영상을 열었으면 이 열기는 그만둠.
            if (version != _openVersion) return false;
            _backend.SetVolume(_volume * _categoryGain);
            _backend.SetAudioDevice(_audioDeviceId);

            bool isOpened = await WaitUntilPreparedAsync(version, options.OpenTimeoutSeconds, cancellationToken);
            if (version != _openVersion) return false;
            if (!isOpened)
            {
                // 백엔드 오류로 끝났으면 상태(Error)와 사유는 두고 백엔드만 놓음.
                IMediaBackend failed = ReleaseBackend();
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
        public virtual void Close()
        {
            CloseCore();
        }

        /// <summary>
        /// Close 본체. 기다리는 열기·탐색을 끊으려고 버전을 올렸으면 true.
        /// </summary>
        protected virtual bool CloseCore()
        {
            if (_backend == null)
            {
                // 바깥 닫기의 Closing 알림 중에 다시 불렸으면 바깥 닫기가 백엔드를 놓고 Closed로 바꾸므로 아무것도 하지 않음.
                if (_openVersion == _closingVersion) return false;

                // 백엔드를 만들기 전(Opening 상태 알림 중)에 닫으면 그 열기를 그만두게 함.
                bool isOpening = _state.Value == MediaState.Opening;
                if (isOpening)
                {
                    _openVersion++;
                    _openedPath = null;
                }

                // 열린 영상이 없으면 그 밖의 버전은 그대로 둠.
                if (isOpening || _state.Value == MediaState.Error) _state.Value = MediaState.Closed;
                return isOpening;
            }

            int version = ++_openVersion;
            _seekVersion++;
            int previousClosing = _closingVersion;
            _closingVersion = version;
            // 알림 구독자가 다시 Close·OpenAsync를 불러도 같은 백엔드를 두 번 닫지 않게, 먼저 떼어 낸 뒤 알림을 보냄.
            IMediaBackend backend = ReleaseBackend();
            try
            {
                _events.OnNext(new MediaEvent(MediaEventType.Closing));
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
                    if (version == _openVersion) _state.Value = MediaState.Closed;
                }
            }

            return true;
        }

        /// <summary>
        /// 재생을 시작하거나 이어 감. 끝난 영상이면 처음부터 다시 재생함.
        /// </summary>
        public virtual void Play()
        {
            if (!_isPrepared) return;

            MediaState previous = _state.Value;
            if (previous == MediaState.Finished)
            {
                _isStatisticsResync = _lastTextureFrame != 0;
                _backend.SeekToFrame(0);
            }

            _backend.Play();
            _state.Value = MediaState.Playing;
            _events.OnNext(new MediaEvent(previous == MediaState.Paused ? MediaEventType.Unpaused : MediaEventType.Started));
        }

        /// <summary>
        /// 재생을 멈춤. 지금 보이는 그림은 그대로 둠.
        /// </summary>
        public virtual void Pause()
        {
            if (!_isPrepared || _state.Value != MediaState.Playing) return;

            _backend.Pause();
            _state.Value = MediaState.Paused;
            _events.OnNext(new MediaEvent(MediaEventType.Paused));
        }

        /// <summary>
        /// 재생을 멈추고 첫 프레임으로 돌아감.
        /// </summary>
        public virtual void Stop()
        {
            if (!_isPrepared) return;

            // 기다리던 탐색이 처음으로 옮긴 결과를 자기 완료로 보지 않게 끊음.
            _seekVersion++;
            // 이미 첫 프레임이면 그림이 바뀌지 않아 재동기화가 풀리지 않으므로 세우지 않음. 앞 탐색이 세운 값은 지우지 않음.
            _isStatisticsResync |= _lastTextureFrame != 0 || _backend.IsSeeking;
            _backend.Pause();
            _backend.SeekToFrame(0);
            _state.Value = MediaState.Ready;
        }

        /// <summary>
        /// seconds 시각의 프레임으로 옮기고 그 그림이 올라올 때까지 기다림. SeekToFrameAsync와 같음.
        /// </summary>
        public virtual UniTask<bool> SeekAsync(double seconds, CancellationToken cancellationToken)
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
        public virtual async UniTask<bool> SeekToFrameAsync(long frame, CancellationToken cancellationToken)
        {
            if (!_isPrepared || cancellationToken.IsCancellationRequested) return false;

            long last = Math.Max(0L, Info.FrameCount - 1);
            long target = Math.Clamp(frame, 0L, last);
            int version = _openVersion;
            int seekVersion = ++_seekVersion;
            _events.OnNext(new MediaEvent(MediaEventType.StartedSeeking));
            // 알림 구독자가 닫거나 다른 탐색을 시작했으면 이 탐색은 하지 않음.
            if (version != _openVersion || seekVersion != _seekVersion || _backend == null) return false;

            _isStatisticsResync = true;
            _backend.SeekToFrame(target);
            // 끝난 영상을 옮기면 Play가 처음으로 되감지 않고 옮긴 곳부터 재생하게 멈춤 상태로 바꿈.
            if (_state.Value == MediaState.Finished) _state.Value = MediaState.Paused;

            float elapsed = 0f;
            try
            {
                while (version == _openVersion && seekVersion == _seekVersion && _backend != null && _backend.IsSeeking)
                {
                    if (elapsed >= SeekTimeoutSeconds)
                    {
                        if (_logger != null) _logger.ZLogWarning($"[MediaPlayer] Seek to frame {target} timed out after {SeekTimeoutSeconds}s: {_openedPath}");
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
            if (version != _openVersion || seekVersion != _seekVersion || _state.Value == MediaState.Error) return false;

            // 탐색 결과 그림의 프레임 번호를 다음 Update보다 먼저 반영해, 완료 직후 읽는 TextureUpdateCount·CurrentFrame이 맞게 함.
            TrackTextureUpdate();
            // 이미 보이던 프레임으로 옮겼으면 그림이 바뀌지 않으므로 여기서 재동기화를 끝냄. 아직 목표 그림이 아니면(늦게 올라옴) 다음 그림에서 끝냄.
            if (_lastTextureFrame == target) _isStatisticsResync = false;
            _events.OnNext(new MediaEvent(MediaEventType.FinishedSeeking));
            return true;
        }

        /// <summary>
        /// frame 으로 옮긴 뒤 그 그림을 새 Texture2D(RGBA32, 위아래 바로 섬)로 읽어 옴. 탐색·읽기에 실패하거나 취소되면 null.
        /// 돌려받은 텍스처는 쓰고 나서 Destroy할 것.
        /// Unity VideoPlayer 백엔드는 탐색처럼 가까운 프레임일 수 있고, 텍스처가 늦게 바뀌므로 0.2초 기다린 뒤 읽음(재생 중이면 그 사이 넘어간 그림).
        /// </summary>
        public virtual async UniTask<Texture2D> ExtractFrameAsync(long frame, CancellationToken cancellationToken)
        {
            if (!await SeekToFrameAsync(frame, cancellationToken)) return null;

            if (ActiveBackend == MediaBackendKind.UnityVideo)
            {
                int version = _openVersion;
                int seekVersion = _seekVersion;
                try
                {
                    await UniTask.Delay(TimeSpan.FromSeconds(UnityTextureCatchUpSeconds), DelayType.UnscaledDeltaTime, PlayerLoopTiming.Update, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    return null;
                }

                // 기다리는 동안 다른 영상을 열었거나 다른 곳으로 탐색했으면 그 그림을 돌려주지 않음.
                if (version != _openVersion || seekVersion != _seekVersion) return null;
            }

            return await CaptureFrameAsync(cancellationToken);
        }

        /// <summary>
        /// 지금 보이는 그림을 새 Texture2D(RGBA32, 위아래 바로 섬)로 읽어 옴. GPU에서 비동기로 읽어 메인 스레드를 멈추지 않음.
        /// 그림이 없거나 읽기에 실패하거나 취소되면 null. 돌려받은 텍스처는 쓰고 나서 Destroy할 것.
        /// </summary>
        public virtual async UniTask<Texture2D> CaptureFrameAsync(CancellationToken cancellationToken)
        {
            Texture source = Texture;
            if (!source || cancellationToken.IsCancellationRequested) return null;

            int width = source.width;
            int height = source.height;
            RenderTexture copy = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            try
            {
                // 그 순간의 그림을 복사본에 옮긴 뒤 읽으므로, 읽는 동안 재생이 이어져도 그림이 바뀌지 않음.
                RenderTexture previousActive = RenderTexture.active;
                if (TextureLayout.FlipY)
                {
                    Graphics.Blit(source, copy, new Vector2(1f, -1f), new Vector2(0f, 1f));
                }
                else
                {
                    Graphics.Blit(source, copy);
                }

                // 복사본을 해제할 때 활성 렌더 타깃으로 남아 있지 않게 되돌림.
                RenderTexture.active = previousActive;
                AsyncGPUReadbackRequest request = await AsyncGPUReadback.Request(copy, 0, TextureFormat.RGBA32).WithCancellation(cancellationToken);
                if (request.hasError || _isDestroyed) return null;

                Texture2D frame = new Texture2D(width, height, TextureFormat.RGBA32, false);
                frame.name = "MediaFrame";
                frame.LoadRawTextureData(request.GetData<byte>());
                frame.Apply(false);
                return frame;
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            catch (Exception e)
            {
                // UniTask는 읽기 오류(hasError)를 예외로 알림.
                if (_logger != null) _logger.ZLogWarning($"[MediaPlayer] Frame readback failed: {e.Message}");
                return null;
            }
            finally
            {
                RenderTexture.ReleaseTemporary(copy);
            }
        }

        /// <summary>
        /// 외부 시계(다른 PC의 재생 위치 등)를 따라감. 재생 중에 매 프레임 그 시계의 영상 시각(초)을 넘길 것.
        /// <para>
        /// 0.5초 이상 어긋나면 탐색하고(지난 동기화 탐색에 걸린 시간만큼 앞을 잡음), 그보다 작으면 배속을 최대 10% 바꿔 천천히 맞춤(한 프레임 안이면 원래 배속).
        /// 반복 영상은 시각을 길이로 나눈 나머지로 보고 가까운 쪽으로 맞춤. 부르지 않은 프레임이 있으면 PlaybackRate로 돌아감.
        /// 재생 중(Playing)에만 맞추므로 반복하지 않는 영상이 끝나면 다시 재생하지 않음. 동기화 탐색은 기다리던 SeekToFrameAsync를 끊고 탐색 알림을 냄.
        /// FFmpeg 백엔드는 배속이 1이 아니면 소리를 내지 않으므로 따라가는 쪽은 소리를 끄는 편이 좋음.
        /// </para>
        /// </summary>
        public virtual void SyncToTime(double targetTime)
        {
            if (!_isPrepared || _state.Value != MediaState.Playing || _backend.IsSeeking || _isSyncSeeking) return;

            double duration = Info.Duration;
            double frameRate = Info.FrameRate;
            if (duration <= 0d || frameRate <= 0d) return;

            _syncFrame = Time.frameCount;
            double target;
            double drift;
            if (_isLooping)
            {
                target = targetTime % duration;
                if (target < 0d) target += duration;
                drift = target - CurrentTime;
                if (drift > duration * 0.5) drift -= duration;
                else if (drift < -duration * 0.5) drift += duration;
            }
            else
            {
                target = Math.Clamp(targetTime, 0d, duration);
                drift = target - CurrentTime;
            }

            if (Math.Abs(drift) >= SyncSeekSeconds)
            {
                RestorePlaybackRate();
                SyncSeekAsync(target, duration).Forget();
                return;
            }

            // CurrentTime은 프레임 단위라 한 프레임 안의 차이는 맞은 것으로 봄.
            if (Math.Abs(drift) <= 1d / frameRate)
            {
                RestorePlaybackRate();
                return;
            }

            // 같은 배속을 매 프레임 다시 넣지 않음.
            float rate = (float)(_playbackRate * (1d + Math.Clamp(drift, -SyncMaxRateOffset, SyncMaxRateOffset)));
            if (_isRateNudged && rate == _nudgedRate) return;

            _backend.SetPlaybackRate(rate);
            _nudgedRate = rate;
            _isRateNudged = true;
        }

        /// <summary>
        /// 외부 시계를 따라 탐색함. 탐색하는 동안 외부 시계가 앞서 가므로 지난 동기화 탐색에 걸린 시간만큼 앞을 잡음.
        /// </summary>
        protected virtual async UniTaskVoid SyncSeekAsync(double target, double duration)
        {
            float start = Time.realtimeSinceStartup;
            double time = target + _syncSeekLead * _playbackRate;
            time = _isLooping ? time % duration : Math.Min(time, duration);
            // 백엔드가 탐색을 끝낸 프레임에 SyncToTime이 다시 탐색해 이 탐색을 끊지 않게, 기다림이 끝날 때까지 막음.
            _isSyncSeeking = true;
            bool isSought;
            try
            {
                isSought = await SeekAsync(time, destroyCancellationToken);
            }
            finally
            {
                _isSyncSeeking = false;
            }

            if (isSought) _syncSeekLead = Math.Min(Time.realtimeSinceStartup - start, SeekTimeoutSeconds);
        }

        /// <summary>
        /// 재생 통계를 0으로 돌림.
        /// </summary>
        public virtual void ResetStatistics()
        {
            _presentedFrames = 0;
            _skippedFrames = 0;
            _measuredFrameRate = 0d;
            _statisticsWindowSeconds = 0d;
            _statisticsWindowFrames = 0;
        }

        /// <summary>
        /// 백엔드를 돌리고 새 그림이 올라왔는지 확인함.
        /// </summary>
        protected virtual void Update()
        {
            if (_backend == null) return;

            // 외부 시계를 따라가다 SyncToTime을 부르지 않은 프레임이 있으면 원래 배속으로 돌아감.
            if (_isRateNudged && Time.frameCount - _syncFrame > 1) RestorePlaybackRate();
            _backend.Update();
            // 끝남·반복·오류 알림을 받은 쪽이 닫았으면 백엔드가 없음.
            if (_backend == null) return;

            TrackTextureUpdate();
            UpdateMeasuredFrameRate();
        }

        /// <summary>
        /// 외부 시계를 따라가느라 바꾼 백엔드 배속을 PlaybackRate로 되돌림.
        /// </summary>
        protected virtual void RestorePlaybackRate()
        {
            if (!_isRateNudged) return;

            _isRateNudged = false;
            if (_backend != null) _backend.SetPlaybackRate(_playbackRate);
        }

        /// <summary>
        /// 재생 중이면 최근 1초 동안의 초당 그림 수를 잼. 재생하지 않으면 0.
        /// </summary>
        protected virtual void UpdateMeasuredFrameRate()
        {
            if (_state.Value != MediaState.Playing)
            {
                _measuredFrameRate = 0d;
                _statisticsWindowSeconds = 0d;
                _statisticsWindowFrames = 0;
                return;
            }

            _statisticsWindowSeconds += Time.unscaledDeltaTime;
            if (_statisticsWindowSeconds < StatisticsWindowSeconds) return;

            _measuredFrameRate = _statisticsWindowFrames / _statisticsWindowSeconds;
            _statisticsWindowSeconds = 0d;
            _statisticsWindowFrames = 0;
        }

        /// <summary>
        /// 영상을 닫고 알림 스트림을 끝냄.
        /// </summary>
        protected virtual void OnDestroy()
        {
            DestroyCore();
        }

        /// <summary>
        /// 파괴될 때의 정리. 영상을 닫아 Closed를 알린 뒤 상태·이벤트 스트림을 끝냄.
        /// 켜진 적 없이 파괴되면 OnDestroy가 불리지 않으므로 여는 중이던 WaitUntilPreparedAsync가 대신 부름.
        /// </summary>
        protected virtual void DestroyCore()
        {
            if (_isDestroyed) return;

            _isDestroyed = true;
            if (_soundSubscription != null) _soundSubscription.Dispose();
            _soundSubscription = null;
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
        protected virtual void TrackTextureUpdate()
        {
            long frame = _backend.TextureFrame;
            if (frame < 0 || frame == _lastTextureFrame) return;

            long previous = _lastTextureFrame;
            _lastTextureFrame = frame;
            _textureUpdateCount++;
            CountPresentedFrame(previous, frame);
            if (_hasFirstFrame) return;

            _hasFirstFrame = true;
            _events.OnNext(new MediaEvent(MediaEventType.FirstFrameReady));
        }

        /// <summary>
        /// 재생 중 새 그림을 통계에 셈. 탐색·처음으로 돌아간 뒤의 첫 그림과 반복으로 뒤로 간 것은 건너뛴 프레임으로 보지 않음.
        /// </summary>
        protected virtual void CountPresentedFrame(long previous, long frame)
        {
            if (_isStatisticsResync)
            {
                // 탐색 중에 바뀐 그림은 넘기고, 탐색이 끝난 첫 그림에서 다시 세기 시작함.
                if (!_backend.IsSeeking) _isStatisticsResync = false;
                return;
            }

            if (_state.Value != MediaState.Playing) return;

            _presentedFrames++;
            _statisticsWindowFrames++;
            if (previous >= 0 && frame > previous + 1) _skippedFrames += frame - previous - 1;
        }

        /// <summary>
        /// 백엔드 준비가 끝나거나 실패할 때까지 기다림. 준비되면 true.
        /// 준비가 진행되지 않는 동안(IsOpeningProgressing)은 시간 제한도 세지 않음.
        /// </summary>
        protected virtual async UniTask<bool> WaitUntilPreparedAsync(int version, float timeoutSeconds, CancellationToken cancellationToken)
        {
            float elapsed = 0f;
            try
            {
                while (version == _openVersion && !_isPrepared && _state.Value == MediaState.Opening)
                {
                    if (elapsed >= timeoutSeconds)
                    {
                        // 준비되지 않은 영상이라 Closing 없이 백엔드를 먼저 놓고 오류를 알려(Opening → Error),
                        // 오류 알림에서 바로 다시 연 영상을 닫지 않게 함.
                        string path = _openedPath;
                        _openVersion++;
                        _seekVersion++;
                        IMediaBackend timedOut = ReleaseBackend();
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
                    // 기다리는 사이 닫히거나 다시 열렸으면 재생기를 만지지 않고 반복 조건에서 끝냄.
                    if (version != _openVersion) continue;
                    if (!this)
                    {
                        // 켜진 적 없이 파괴돼 OnDestroy가 불리지 않았음. 시간 제한도 세지 않으므로 여기서 파괴될 때처럼 정리하고 끝냄.
                        DestroyCore();
                        return false;
                    }

                    if (IsOpeningProgressing()) elapsed += Time.unscaledDeltaTime;
                }
            }
            catch (OperationCanceledException)
            {
                // 켜진 적 없이 파괴되면서 토큰도 취소됐으면 !this 분기를 건너뛰었으므로 여기서 파괴될 때처럼 정리함.
                if (!this) DestroyCore();
                // 백엔드 오류로 이미 Error면 상태와 사유를 두고, 백엔드는 OpenAsync가 놓음.
                else if (version == _openVersion && _state.Value != MediaState.Error) Close();
                return false;
            }

            return version == _openVersion && _isPrepared;
        }

        /// <summary>
        /// 지금 백엔드의 열기가 진행될 수 있는지. FFmpeg 백엔드는 이 컴포넌트의 Update에서 준비하므로 컴포넌트가 켜져 있어야 하고,
        /// Unity 백엔드는 자식 VideoPlayer가 스스로 준비하므로 오브젝트만 켜져 있으면 됨.
        /// </summary>
        protected virtual bool IsOpeningProgressing()
        {
            if (_backend != null && _backend.Kind == MediaBackendKind.UnityVideo) return gameObject.activeInHierarchy;

            return isActiveAndEnabled;
        }

        /// <summary>
        /// 백엔드를 떼어 내고 열린 영상 정보를 지움. 백엔드를 Dispose하지는 않고 돌려줌(없으면 null). 상태는 바꾸지 않음.
        /// </summary>
        private IMediaBackend ReleaseBackend()
        {
            IMediaBackend backend = _backend;
            _backend = null;
            _openedPath = null;
            _isPrepared = false;
            _hasFirstFrame = false;
            _lastTextureFrame = -1;
            _isStatisticsResync = false;
            _isRateNudged = false;
            _syncSeekLead = 0d;
            // 통계는 닫은 뒤에도 남기고(다음에 열 때 0으로), 초당 그림 수만 0으로 둠.
            _measuredFrameRate = 0d;
            return backend;
        }

        /// <summary>
        /// 요청한 백엔드를 만듦. Auto·Ffmpeg는 네이티브 DLL을 쓸 수 있으면 FFmpeg 백엔드, 아니면 Unity VideoPlayer.
        /// Ffmpeg를 골랐는데 쓸 수 없으면 이유를 경고로 남김.
        /// </summary>
        private IMediaBackend CreateBackend(MediaBackendKind kind)
        {
            if (kind != MediaBackendKind.UnityVideo)
            {
                if (FfmpegNative.IsAvailable) return new FfmpegBackend(transform, this);

                if (kind == MediaBackendKind.Ffmpeg && _logger != null)
                {
                    _logger.ZLogWarning($"[MediaPlayer] FFmpeg backend is not available ({FfmpegNative.UnavailableReason}); using Unity VideoPlayer: {_openedPath}");
                }
            }

            // 카테고리를 따르면 출력 장치를 나중에(설정을 읽은 뒤) 바꿀 수 있게 AudioSource로 소리를 냄.
            return new UnityVideoBackend(transform, this, IsSoundCategoryFollowed);
        }

        /// <summary>SoundManager가 있고 카테고리를 정해 소리가 카테고리를 따르는지.</summary>
        private bool IsSoundCategoryFollowed => _soundManager && !string.IsNullOrEmpty(soundCategory);

        /// <summary>
        /// SoundManager 카테고리의 볼륨과 출력 장치를 다시 받아 열린 백엔드에 넘김. 카테고리를 따르지 않으면 볼륨 그대로·Unity 기본 출력.
        /// 볼륨만 바뀐 알림(SetMasterVolume 등)에는 장치를 다시 넘기지 않음(장치 출력을 열지 못하는 환경에서 알림마다 다시 열지 않게).
        /// </summary>
        protected virtual void ApplySoundOutput()
        {
            // 켜진 적 없이 파괴된 재생기는 OnDestroy(DestroyCore)가 불리지 않으므로, 알림이 왔을 때 구독을 풂.
            if (!this)
            {
                if (_soundSubscription != null) _soundSubscription.Dispose();
                _soundSubscription = null;
                return;
            }

            string previousDeviceId = _audioDeviceId;
            _categoryGain = 1f;
            _audioDeviceId = null;
            if (IsSoundCategoryFollowed) _soundManager.GetCategoryOutput(soundCategory, out _categoryGain, out _audioDeviceId);
            if (_backend == null) return;

            _backend.SetVolume(_volume * _categoryGain);
            if (!string.Equals(previousDeviceId, _audioDeviceId, StringComparison.OrdinalIgnoreCase)) _backend.SetAudioDevice(_audioDeviceId);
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
        protected virtual void Fail(string message)
        {
            _lastError = message;
            _state.Value = MediaState.Error;
            if (_logger != null) _logger.ZLogError($"[MediaPlayer] {message}");
            // 주입받지 않은 재생기(씬에 직접 둔 것, MediaPlaylist의 자식)도 흔적이 남게 함. 열지 못하는 항목을 건너뛰는
            // MediaPlaylist에서는 정상 경로라 오류가 아니라 경고로 남김
            else Debug.LogWarning(ZStringConcat("[MediaPlayer] ", message));
            _events.OnNext(new MediaEvent(MediaEventType.Error, message));
        }

        /// <summary>
        /// 백엔드 준비가 끝나면 정보·준비 알림을 보냄.
        /// </summary>
        void IMediaBackendListener.OnBackendPrepared(IMediaBackend source)
        {
            if (!ReferenceEquals(source, _backend) || _state.Value == MediaState.Error) return;

            int version = _openVersion;
            _isPrepared = true;
            _state.Value = MediaState.Ready;
            // 앞 알림(상태 포함)의 구독자가 닫거나 다시 열었으면 뒤 알림은 보내지 않음.
            if (version != _openVersion) return;
            _events.OnNext(new MediaEvent(MediaEventType.MetaDataReady));
            if (version == _openVersion) _events.OnNext(new MediaEvent(MediaEventType.ReadyToPlay));
        }

        /// <summary>
        /// 반복하지 않는 영상이 끝나면 끝남 상태로 바꿈.
        /// </summary>
        void IMediaBackendListener.OnBackendFinished(IMediaBackend source)
        {
            if (!ReferenceEquals(source, _backend) || _state.Value == MediaState.Error) return;

            int version = _openVersion;
            _state.Value = MediaState.Finished;
            if (version == _openVersion) _events.OnNext(new MediaEvent(MediaEventType.FinishedPlaying));
        }

        /// <summary>
        /// 반복 영상이 처음으로 돌아갔음을 알림.
        /// </summary>
        void IMediaBackendListener.OnBackendLooped(IMediaBackend source)
        {
            if (!ReferenceEquals(source, _backend) || _state.Value == MediaState.Error) return;

            _events.OnNext(new MediaEvent(MediaEventType.Looped));
        }

        /// <summary>
        /// 백엔드 오류를 오류 상태와 알림으로 바꿈. 오류 뒤에는 Play·탐색을 받지 않음(다시 열어야 함).
        /// </summary>
        void IMediaBackendListener.OnBackendError(IMediaBackend source, string message)
        {
            if (!ReferenceEquals(source, _backend)) return;

            _isPrepared = false;
            Fail(ZStringConcat("Playback error: ", message));
        }
    }
}
