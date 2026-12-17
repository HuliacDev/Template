using HuliacDev.UI;
using UnityEngine;
using UnityEngine.Video;

namespace HuliacDev.Video
{
    /// <summary>
    /// Unity VideoPlayer로 영상을 재생하는 백엔드. 네이티브 DLL 없이 동작하는 대비용이며, 프레임 탐색은 근사임.
    /// 부하가 크면 텍스처 내용이 TextureFrame보다 몇 프레임 늦게 바뀔 수 있음(정확한 맞춤은 FFmpeg 백엔드).
    /// <para>
    /// VideoPlayer는 재생기 아래 자식 오브젝트에 만들고 APIOnly로 써서 RenderTexture 복사 없이 VideoPlayer.texture를 그대로 내보냄.
    /// </para>
    /// <para>
    /// VideoPlayer는 오브젝트가 꺼지면 준비가 풀려 텍스처와 위치를 잃으므로, 다시 켜지면 준비부터 다시 해 보던 프레임과 재생 여부로 되돌림.
    /// </para>
    /// </summary>
    internal sealed class UnityVideoBackend : IMediaBackend
    {
        private const string HostObjectName = "UnityVideoBackend";
        // seekCompleted 뒤 새 그림 알림(frameReady)이 오지 않을 때(같은 프레임으로 탐색 등) 끝난 것으로 볼 때까지 기다릴 시간(초).
        // Update 횟수로 세면 프레임이 빠른 화면에서 큰 영상의 디코딩보다 먼저 끝나므로 시간으로 셈.
        private const float SeekFallbackSeconds = 0.5f;
        // 보낸 탐색의 seekCompleted가 이 시간(초) 안에 오지 않으면 오지 않는 것으로 보고 다음 탐색을 보냄.
        // 4K 긴 GOP 영상처럼 느린 탐색을 끊고 겹쳐 보내지 않게 넉넉히 두되, 재생기의 탐색 시간 제한(5초)보다는 짧게 둠.
        private const float PlayerSeekTimeoutSeconds = 3f;

        private readonly IMediaBackendListener _listener;
        private readonly GameObject _host;
        private readonly VideoPlayer _player;
        private readonly VideoPlayer.EventHandler _onPrepared;
        private readonly VideoPlayer.EventHandler _onLoopPoint;
        private readonly VideoPlayer.EventHandler _onSeekCompleted;
        private readonly VideoPlayer.ErrorEventHandler _onError;
        private readonly VideoPlayer.FrameReadyEventHandler _onFrameReady;
        private AudioSource _audioSource;
        // 소리를 고른 출력 장치로 보내는 필터. 보내지 않으면 null
        private AudioOutputRouter _audioRouter;
        // 소리를 보낼 출력 장치 ID. null이면 Unity 기본 출력
        private string _audioDeviceId;
        private MediaInfo _info;
        // 텍스처에 실제로 올라온 마지막 프레임 번호(frameReady). VideoPlayer.frame은 탐색 목표로 먼저 바뀌므로 쓰지 않음.
        private long _readyFrame = -1;
        // 다시 준비한 뒤 돌아갈 프레임. 그림이 올라온 적이 없으면 -1.
        private long _restoreFrame = -1;
        // 마지막으로 요청받은 탐색 목표
        private long _seekTarget = -1;
        // VideoPlayer에 실제로 보낸 탐색 목표. 탐색은 한 번에 하나만 보냄.
        private long _issuedTarget = -1;
        private float _volume = 1f;
        // seekCompleted 뒤 남은 대기 시간(초)
        private float _seekSettleSeconds;
        // VideoPlayer에 탐색을 보낸 뒤 seekCompleted를 기다린 시간(초)
        private float _playerSeekSeconds;
        private bool _isPrepared;
        private bool _isSeeking;
        private bool _isSeekCompleted;
        // 보낸 탐색이 끝나기 전에 다른 목표가 들어와 기다리는 중인지
        private bool _isSeekPending;
        // VideoPlayer가 아직 seekCompleted를 보내지 않은 탐색이 있는지(재생기 쪽 탐색을 끝내도 VideoPlayer는 계속 처리함)
        private bool _isPlayerSeeking;
        // 재생을 요청받았고 멈추거나 끝나지 않았는지
        private bool _isPlayRequested;
        // 준비가 풀려 다시 준비하고 보던 프레임으로 돌아가는 중인지. 그동안 텍스처를 내보내지 않음.
        private bool _isRestoring;
        // VideoPlayer 오브젝트가 다시 켜졌고 아직 준비가 풀렸는지 확인하지 않았는지
        private bool _isHostEnableReported;
        // 오류가 났는지. 다시 켜져도 준비를 다시 하지 않음.
        private bool _hasFailed;
        private bool _isMuted;
        private bool _isDisposed;
        // AudioSource를 받지 않아도 VideoPlayer 오브젝트의 AudioSource로 소리를 낼지(나중에 출력 장치를 바꿀 수 있게)
        private readonly bool _isAudioSourceOutput;

        /// <summary>
        /// parent 아래에 VideoPlayer를 가진 자식 오브젝트를 만들고 이벤트를 연결함. audioSourceOutput이면 AudioSource를 받지 않아도
        /// 직접 출력(Direct) 대신 VideoPlayer 오브젝트에 만든 AudioSource로 소리를 내어 SetAudioDevice로 출력 장치를 바꿀 수 있게 함.
        /// </summary>
        public UnityVideoBackend(Transform parent, IMediaBackendListener listener, bool audioSourceOutput = false)
        {
            _listener = listener;
            _isAudioSourceOutput = audioSourceOutput;
            _host = new GameObject(HostObjectName);
            _host.transform.SetParent(parent, false);
            _player = _host.AddComponent<VideoPlayer>();
            _player.playOnAwake = false;
            _player.waitForFirstFrame = true;
            _player.skipOnDrop = true;
            _player.renderMode = VideoRenderMode.APIOnly;
            _player.source = VideoSource.Url;
            // 텍스처에 올라온 그림의 프레임 번호를 알려면 frameReady가 필요함(프레임마다 알림 비용이 듦).
            _player.sendFrameReadyEvents = true;
            // 재생기 컴포넌트가 꺼져 있어도 이 오브젝트가 다시 켜지면 풀린 준비를 다시 시작하도록 같은 오브젝트에서 알림받음.
            _host.AddComponent<UnityVideoHost>().Bind(this);

            _onPrepared = HandlePrepared;
            _onLoopPoint = HandleLoopPoint;
            _onSeekCompleted = HandleSeekCompleted;
            _onError = HandleError;
            _onFrameReady = HandleFrameReady;
            _player.prepareCompleted += _onPrepared;
            _player.loopPointReached += _onLoopPoint;
            _player.seekCompleted += _onSeekCompleted;
            _player.errorReceived += _onError;
            _player.frameReady += _onFrameReady;
        }

        public MediaBackendKind Kind => MediaBackendKind.UnityVideo;

        // VideoPlayer는 디코딩 방식을 알려 주지 않음
        public bool IsHardwareDecoding => false;

        public bool IsPrepared => _isPrepared;

        // 꺼져 있거나 보던 프레임으로 돌아가는 동안에는 VideoPlayer가 멈춰 있으므로, 돌아간 뒤 재생할지를 돌려줌.
        public bool IsPlaying => _isPrepared && _player && (_player.isPrepared && !_isRestoring ? _player.isPlaying : _isPlayRequested);

        public bool IsSeeking => _isSeeking;

        public MediaInfo Info => _info;

        // VideoPlayer.texture는 준비가 끝나면 첫 그림이 올라오기 전에도 빈(검은) 텍스처로 있으므로, 그때까지는 내보내지 않음.
        // 되돌아가는 동안 올라오는 처음 그림도 내보내지 않음.
        public Texture Texture => _isPrepared && !_isRestoring && _player && _readyFrame >= 0 ? _player.texture : null;

        // APIOnly 텍스처도 Unity 텍스처 좌표 기준으로 바로 서 있음(D3D11에서 확인).
        public MediaTextureLayout TextureLayout => new MediaTextureLayout(MediaPixelFormat.Rgba, false, false);

        public long TextureFrame => _isPrepared && !_isRestoring && _player && _player.texture ? _readyFrame : -1;

        /// <summary>
        /// 파일 경로를 file URI로 바꿔 VideoPlayer 준비를 시작함.
        /// </summary>
        public void Open(string path, MediaOpenOptions options)
        {
            // file URI로 바꾸면 한글·공백이 %XX로 바뀌므로 절대 경로를 그대로 넘김.
            _player.url = path;
            _player.isLooping = options.Loop;
            _volume = Mathf.Clamp01(options.Volume);
            _isMuted = options.Muted;
            _audioSource = options.AudioSource;
            if (!_audioSource && _isAudioSourceOutput)
            {
                _audioSource = _host.AddComponent<AudioSource>();
                _audioSource.playOnAwake = false;
                _audioSource.spatialBlend = 0f;
                _audioSource.priority = 0;
            }

            ConfigureAudio();
            if (_audioSource) _audioRouter = AudioOutputRouter.Apply(_audioRouter, _audioSource.gameObject, _audioDeviceId);
            _player.Prepare();
        }

        /// <summary>
        /// 재생을 시작하거나 이어 감. 보던 프레임으로 돌아가는 중이면 돌아간 뒤 재생함.
        /// </summary>
        public void Play()
        {
            if (!_isPrepared) return;

            _isPlayRequested = true;
            // 준비가 풀린 VideoPlayer에 Play를 부르면 처음부터 재생하므로 부르지 않음.
            if (!_isRestoring && _player.isPrepared) _player.Play();
        }

        /// <summary>
        /// 재생을 멈춤. 지금 보이는 그림은 그대로 둠.
        /// </summary>
        public void Pause()
        {
            if (!_isPrepared) return;

            _isPlayRequested = false;
            _player.Pause();
        }

        /// <summary>
        /// frame 으로 옮기기를 요청함. 그 프레임 그림이 올라오거나, 재생 중이면 seekCompleted 뒤 새 그림이 올라오면 탐색이 끝난 것으로 봄.
        /// <para>
        /// VideoPlayer는 끝나지 않은 탐색 위에 다시 탐색하면 뒤 요청을 버리거나 앞 탐색의 완료 알림이 섞이므로,
        /// 앞 탐색의 seekCompleted가 오기 전에 들어온 목표는 기다렸다가 그때 보냄.
        /// </para>
        /// </summary>
        public void SeekToFrame(long frame)
        {
            if (!_isPrepared) return;

            _seekTarget = frame;
            if (!_player.isPrepared)
            {
                // 오브젝트가 꺼져 준비가 풀렸음. 다시 준비한 뒤 이 목표로 탐색함.
                _isSeeking = true;
                return;
            }

            if (_isSeeking)
            {
                if (_isPlayerSeeking) _isSeekPending = frame != _issuedTarget;
                // VideoPlayer 쪽은 끝나고 그림을 기다리는 중이면 같은 목표는 다시 보내지 않고 그대로 기다림.
                else if (frame != _issuedTarget) IssueSeek(frame);
                return;
            }

            // 멈춘 채 이미 보이고 VideoPlayer 위치도 같은 프레임이면 알림이 오지 않을 수 있으므로 바로 끝난 것으로 봄.
            if (!_isPlayerSeeking && frame == _readyFrame && frame == _player.frame && !_player.isPlaying) return;

            _isSeeking = true;
            if (_isPlayerSeeking)
            {
                _isSeekPending = true;
                return;
            }

            IssueSeek(frame);
        }

        /// <summary>
        /// 탐색 완료를 더 기다리지 않음. 보던 프레임으로 돌아가는 탐색이었으면 돌아가기를 끝냄.
        /// 준비가 풀려 있어 보내지 못한 탐색이었으면 그 목표를, 다시 준비한 뒤 돌아갈 프레임으로 남김.
        /// </summary>
        public void CancelSeek()
        {
            if (_isSeeking && _player && !_player.isPrepared)
            {
                _restoreFrame = _seekTarget;
                _isRestoring = true;
            }

            _isSeeking = false;
            _isSeekCompleted = false;
            _isSeekPending = false;
            _seekSettleSeconds = 0f;
            if (_isRestoring && _player && _player.isPrepared) EndRestore();
        }

        /// <summary>
        /// VideoPlayer 오브젝트가 다시 켜졌음(UnityVideoHost.OnEnable). 이때는 VideoPlayer가 아직 켜지지 않았을 수 있어 표시만 남김.
        /// </summary>
        public void ReportHostEnabled()
        {
            _isHostEnableReported = true;
        }

        /// <summary>
        /// 다시 켜졌다는 표시가 있으면 준비가 풀렸는지 보고 다시 준비함. 이 백엔드의 Update와 UnityVideoHost.Update 가운데 먼저 도는 쪽이 한 번 처리함.
        /// </summary>
        public void HandleHostEnabled()
        {
            if (!_isHostEnableReported) return;

            _isHostEnableReported = false;
            if (!_isDisposed && !_hasFailed && _player && !_player.isPrepared) PrepareAgain();
        }

        /// <summary>
        /// 끝에서 처음으로 돌아갈지 정함.
        /// </summary>
        public void SetLooping(bool loop)
        {
            _player.isLooping = loop;
        }

        /// <summary>
        /// 재생 배속을 바꿈. VideoPlayer는 0 이하를 받지 않으므로 아주 작은 값으로 막음.
        /// </summary>
        public void SetPlaybackRate(float rate)
        {
            _player.playbackSpeed = Mathf.Max(0.01f, rate);
        }

        /// <summary>
        /// 음량을 0~1로 바꿈.
        /// </summary>
        public void SetVolume(float volume)
        {
            _volume = Mathf.Clamp01(volume);
            ApplyVolume();
        }

        /// <summary>
        /// 소리를 끄거나 켬.
        /// </summary>
        public void SetMuted(bool muted)
        {
            _isMuted = muted;
            ApplyVolume();
        }

        /// <summary>
        /// seekCompleted가 오지 않거나, 온 뒤 새 그림 알림이 오지 않으면 정한 시간 뒤 다음으로 넘어감.
        /// </summary>
        public void Update()
        {
            // 다시 켜진 프레임이면 탐색 시간 판단보다 먼저 다시 준비함.
            HandleHostEnabled();
            if (_isPlayerSeeking)
            {
                _playerSeekSeconds += Time.unscaledDeltaTime;
                if (_playerSeekSeconds >= PlayerSeekTimeoutSeconds) OnPlayerSeekEnded();
                return;
            }

            if (!_isSeeking || !_isSeekCompleted) return;

            _seekSettleSeconds -= Time.unscaledDeltaTime;
            if (_seekSettleSeconds <= 0f) CancelSeek();
        }

        /// <summary>
        /// VideoPlayer 이벤트를 끊고 자식 오브젝트를 파괴함.
        /// </summary>
        public void Dispose()
        {
            if (_isDisposed) return;

            _isDisposed = true;
            _isPrepared = false;
            // 받은 AudioSource에 붙인 필터는 떼고(VideoPlayer 오브젝트가 먼저 지워졌어도), 직접 만든 AudioSource는 VideoPlayer 오브젝트와 함께 지움.
            AudioOutputRouter.Remove(_audioRouter);
            _audioRouter = null;
            if (!_player) return;

            _player.prepareCompleted -= _onPrepared;
            _player.loopPointReached -= _onLoopPoint;
            _player.seekCompleted -= _onSeekCompleted;
            _player.errorReceived -= _onError;
            _player.frameReady -= _onFrameReady;
            _player.Stop();
            if (_host) UnityEngine.Object.Destroy(_host);
        }

        /// <summary>
        /// 오브젝트가 꺼져 풀린 준비를 다시 시작함. 열려 있던 영상이면 보던 프레임을 기억해 두고, 준비가 끝나면 그리로 돌아감(HandlePrepared).
        /// </summary>
        private void PrepareAgain()
        {
            if (_isPrepared)
            {
                // 돌아가는 중에 또 꺼졌거나 꺼진 동안 탐색이 취소됐으면, 이미 기억한 프레임을 그대로 씀.
                if (!_isRestoring) _restoreFrame = _readyFrame;
                _isRestoring = true;
                _readyFrame = -1;
                // 꺼지기 전에 보낸 탐색은 끝났다는 알림이 오지 않음. 기다리던 목표(_seekTarget)는 준비가 끝난 뒤 다시 보냄.
                _isPlayerSeeking = false;
                _isSeekPending = false;
                _isSeekCompleted = false;
            }

            _player.Prepare();
        }

        /// <summary>
        /// 보던 프레임으로 돌아왔음. 텍스처를 다시 내보내고, 재생 중이던 영상이면 이어 재생함.
        /// </summary>
        private void EndRestore()
        {
            _isRestoring = false;
            if (_isPlayRequested) _player.Play();
        }

        /// <summary>
        /// VideoPlayer에 탐색을 보냄.
        /// </summary>
        private void IssueSeek(long frame)
        {
            _issuedTarget = frame;
            _isSeekPending = false;
            _isSeekCompleted = false;
            _seekSettleSeconds = 0f;
            _isSeeking = true;
            _isPlayerSeeking = true;
            _playerSeekSeconds = 0f;
            _player.frame = frame;
        }

        /// <summary>
        /// VideoPlayer 쪽 탐색이 끝났음(seekCompleted 또는 시간 초과). 기다리는 목표가 있으면 이제 보냄.
        /// 없으면 보낸 목표의 그림이 이미 올라왔는지 보고 끝내거나, 다음 새 그림을 기다림.
        /// </summary>
        private void OnPlayerSeekEnded()
        {
            _isPlayerSeeking = false;
            if (!_isSeeking) return;

            if (_isSeekPending)
            {
                IssueSeek(_seekTarget);
                return;
            }

            _isSeekCompleted = true;
            _seekSettleSeconds = SeekFallbackSeconds;
        }

        /// <summary>
        /// 소리를 보낼 출력 장치를 정함. AudioSource로 소리를 내지 않으면(Direct 출력) 무시함.
        /// </summary>
        public void SetAudioDevice(string deviceId)
        {
            _audioDeviceId = deviceId;
            if (_isDisposed || !_audioSource) return;

            _audioRouter = AudioOutputRouter.Apply(_audioRouter, _audioSource.gameObject, _audioDeviceId);
        }

        /// <summary>
        /// 소리 출력 방식을 정함. AudioSource가 있으면 그쪽으로, 없으면 VideoPlayer가 직접 냄.
        /// </summary>
        private void ConfigureAudio()
        {
            _player.controlledAudioTrackCount = 1;
            if (_audioSource)
            {
                _player.audioOutputMode = VideoAudioOutputMode.AudioSource;
                _player.EnableAudioTrack(0, true);
                _player.SetTargetAudioSource(0, _audioSource);
            }
            else
            {
                _player.audioOutputMode = VideoAudioOutputMode.Direct;
                _player.EnableAudioTrack(0, true);
            }

            ApplyVolume();
        }

        /// <summary>
        /// 저장해 둔 음량과 음소거를 출력 방식에 맞게 적용함.
        /// </summary>
        private void ApplyVolume()
        {
            if (_audioSource)
            {
                _audioSource.volume = _volume;
                _audioSource.mute = _isMuted;
                return;
            }

            if (!_player || _player.audioOutputMode != VideoAudioOutputMode.Direct) return;

            _player.SetDirectAudioVolume(0, _volume);
            _player.SetDirectAudioMute(0, _isMuted);
        }

        /// <summary>
        /// 준비가 끝나면 영상 정보를 읽어 재생기에 알림. 다시 준비한 것이면 알리지 않고 기다리던 탐색 목표나 보던 프레임으로 돌아감.
        /// </summary>
        private void HandlePrepared(VideoPlayer source)
        {
            _info = new MediaInfo(
                source.length,
                source.frameRate,
                (long)source.frameCount,
                (int)source.width,
                (int)source.height,
                source.audioTrackCount > 0);
            _isPrepared = true;
            ApplyVolume();
            // 한 번도 재생하지 않은 VideoPlayer는 탐색해도 그림을 디코딩하지 않으므로, 멈춘 채 시작해 첫 그림과 탐색 그림이 올라오게 함.
            source.Pause();
            if (!_isRestoring)
            {
                _listener.OnBackendPrepared(this);
                return;
            }

            // 돌아가는 탐색도 _seekTarget에 적어, 끝나기 전에 또 꺼지면 같은 프레임으로 다시 돌아가게 함.
            if (!_isSeeking) _seekTarget = _restoreFrame;
            if (_seekTarget >= 0) IssueSeek(_seekTarget);
            else EndRestore();
        }

        /// <summary>
        /// 끝에 닿으면 반복 여부에 따라 반복 또는 끝남을 알림.
        /// </summary>
        private void HandleLoopPoint(VideoPlayer source)
        {
            if (source.isLooping)
            {
                _listener.OnBackendLooped(this);
            }
            else
            {
                _isPlayRequested = false;
                _listener.OnBackendFinished(this);
            }
        }

        /// <summary>
        /// VideoPlayer 쪽 탐색이 끝났음. 이 뒤에 새 그림이 올라오면(frameReady) 탐색 완료로 봄.
        /// </summary>
        private void HandleSeekCompleted(VideoPlayer source)
        {
            if (_isPlayerSeeking) OnPlayerSeekEnded();
        }

        /// <summary>
        /// 텍스처에 새 그림이 올라오면 프레임 번호를 기록하고, 탐색 중이면 끝났는지 판단함.
        /// </summary>
        private void HandleFrameReady(VideoPlayer source, long frameIdx)
        {
            _readyFrame = frameIdx;
            // 기다리는 목표가 있으면 seekCompleted가 와서 그 목표를 보낼 때까지 끝내지 않음.
            if (!_isSeeking || _isSeekPending) return;
            if (frameIdx == _issuedTarget)
            {
                CancelSeek();
                return;
            }

            if (!_isSeekCompleted) return;
            // 재생 중이면 목표 뒤 그림으로 넘어가 있을 수 있으므로 seekCompleted 뒤 첫 그림에서 끝냄.
            if (_player.isPlaying)
            {
                CancelSeek();
                return;
            }

            // 멈춘 채 탐색하면 VideoPlayer가 키프레임부터 목표 앞 그림을 차례로 올리므로(배속 재생 직후 등) 목표가 올 때까지 기다림.
            // 그림이 더 오지 않으면 Update의 대기 시간이 지나 끝냄.
            _seekSettleSeconds = SeekFallbackSeconds;
        }

        /// <summary>
        /// VideoPlayer 오류를 재생기에 알림.
        /// </summary>
        private void HandleError(VideoPlayer source, string message)
        {
            _hasFailed = true;
            // CancelSeek이 돌아가기를 끝내며 재생을 시작하지 않게 함.
            _isPlayRequested = false;
            CancelSeek();
            _isPlayerSeeking = false;
            _listener.OnBackendError(this, message);
        }
    }
}
