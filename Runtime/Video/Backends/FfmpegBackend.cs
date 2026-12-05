using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace HuliacDev.Video
{
    /// <summary>
    /// 네이티브 DLL(FFmpeg)로 영상을 디코딩하는 백엔드. 재생 시계는 이 클래스가 맡아 매 프레임 보여 줄 프레임 번호를 네이티브에 요청함.
    /// <para>
    /// 네이티브가 렌더 스레드에서 YUV 평면 텍스처를 올리면, 같은 프레임 안에서 변환 셰이더로 RGBA RenderTexture에 그려 Texture로 내보냄.
    /// 렌더 이벤트 뒤에는 늘 변환을 하므로, 렌더 스레드가 따라잡은 뒤에는 TextureFrame(네이티브가 마지막으로 올린 프레임)과 Texture의 그림이 같음.
    /// 소리는 아직 내지 않음.
    /// </para>
    /// </summary>
    internal sealed class FfmpegBackend : IMovieBackend
    {
        private const string ShaderResourcePath = "HuliacDev/YuvToRgba";
        private const string SemiplanarKeyword = "HV_SEMIPLANAR";
        private const string AlphaKeyword = "HV_ALPHA";
        private const int MaxPlanes = 4;
        // 시간에서 프레임 번호를 구할 때 더하는 값(프레임 단위). 반 프레임을 더해 가장 가까운 프레임을 고름.
        // 프레임 경계에서 고르면 영상과 화면의 주사율이 같을 때(60fps 영상, 60Hz 화면) 프레임 시간의 작은 흔들림에도
        // 한 번은 같은 프레임, 다음엔 두 프레임 뒤를 골라 그림이 건너뜀.
        private const double FrameRounding = 0.5;

        private static readonly int PlaneUId = Shader.PropertyToID("_PlaneU");
        private static readonly int PlaneVId = Shader.PropertyToID("_PlaneV");
        private static readonly int PlaneAId = Shader.PropertyToID("_PlaneA");
        private static readonly int RangeId = Shader.PropertyToID("_HvRange");
        private static readonly int MatrixId = Shader.PropertyToID("_HvMatrix");
        private static readonly int BitScaleId = Shader.PropertyToID("_HvBitScale");
        private static Shader _shader;

        private readonly IMovieBackendListener _listener;
        private readonly Texture2D[] _planes = new Texture2D[MaxPlanes];
        private readonly IntPtr[] _views = new IntPtr[MaxPlanes];
        private readonly IntPtr _renderEvent;
        private FfmpegNative.Info _native;
        private RenderTexture _output;
        private Material _material;
        private MovieInfo _info;
        // 재생 위치(초). 재생 중이면 매 프레임 늘어남
        private double _time;
        private double _duration;
        private long _requestedFrame = -1;
        private long _seekTarget = -1;
        private int _id;
        private float _playbackRate = 1f;
        private bool _isPrepared;
        private bool _isPlaying;
        private bool _isSeeking;
        private bool _isLooping;
        private bool _hasFailed;
        private bool _isDisposed;

        /// <summary>
        /// 백엔드를 만듦. 영상은 Open에서 엶.
        /// </summary>
        public FfmpegBackend(IMovieBackendListener listener)
        {
            _listener = listener;
            _renderEvent = FfmpegNative.HV_GetRenderEventFunc();
        }

        public MovieBackendKind Kind => MovieBackendKind.Ffmpeg;

        public bool IsPrepared => _isPrepared;

        public bool IsPlaying => _isPrepared && _isPlaying;

        public bool IsSeeking => _isSeeking;

        public MovieInfo Info => _info;

        public Texture Texture => _isPrepared ? _output : null;

        public MovieTextureLayout TextureLayout => new MovieTextureLayout(MoviePixelFormat.Rgba, false, _native.HasAlpha != 0);

        public long TextureFrame
        {
            get
            {
                if (!_isPrepared) return -1;

                FfmpegNative.HV_GetStatus(_id, out FfmpegNative.Status status);
                return status.PresentedFrame;
            }
        }

        /// <summary>
        /// 네이티브에서 파일 열기를 시작함. 결과는 Update에서 확인함.
        /// </summary>
        public void Open(string path, MovieOpenOptions options)
        {
            _isLooping = options.Loop;
            _id = FfmpegNative.Open(path);
            if (_id <= 0) Fail("Native open failed");
        }

        /// <summary>
        /// 재생을 시작하거나 이어 감.
        /// </summary>
        public void Play()
        {
            if (!_isPrepared) return;

            // 끝에 멈춰 있던 영상을 다시 재생하면 처음부터.
            if (_time >= _duration) _time = 0d;
            _isPlaying = true;
        }

        /// <summary>
        /// 재생을 멈춤. 지금 보이는 그림은 그대로 둠.
        /// </summary>
        public void Pause()
        {
            _isPlaying = false;
        }

        /// <summary>
        /// frame 으로 옮김. 그 프레임 그림이 RGBA 텍스처에 그려지면 탐색이 끝남.
        /// </summary>
        public void SeekToFrame(long frame)
        {
            if (!_isPrepared) return;

            _seekTarget = Math.Max(0L, Math.Min(frame, _info.FrameCount - 1));
            _time = _seekTarget / _info.FrameRate;
            _isSeeking = true;
        }

        /// <summary>
        /// 탐색 완료를 더 기다리지 않음.
        /// </summary>
        public void CancelSeek()
        {
            _isSeeking = false;
            _seekTarget = -1;
        }

        /// <summary>
        /// 끝에서 처음으로 돌아갈지 정함.
        /// </summary>
        public void SetLooping(bool loop)
        {
            _isLooping = loop;
        }

        /// <summary>
        /// 재생 배속을 바꿈. 0 이하는 아주 작은 값으로 막음.
        /// </summary>
        public void SetPlaybackRate(float rate)
        {
            _playbackRate = Mathf.Max(0.01f, rate);
        }

        /// <summary>
        /// 소리는 아직 내지 않으므로 무시함(오디오는 다음 단계).
        /// </summary>
        public void SetVolume(float volume)
        {
        }

        /// <summary>
        /// 소리는 아직 내지 않으므로 무시함(오디오는 다음 단계).
        /// </summary>
        public void SetMuted(bool muted)
        {
        }

        /// <summary>
        /// 매 프레임: 열기 확인, 재생 시계 진행, 프레임 요청, 렌더 이벤트와 RGBA 변환.
        /// </summary>
        public void Update()
        {
            if (_isDisposed || _hasFailed || _id <= 0) return;

            if (!_isPrepared)
            {
                UpdateOpening();
                return;
            }

            FfmpegNative.HV_GetStatus(_id, out FfmpegNative.Status status);
            if (status.State == FfmpegNative.StateError)
            {
                Fail(FfmpegNative.GetError(_id));
                return;
            }

            // 상태는 앞 프레임의 렌더 이벤트 뒤 값이고, 그 이벤트 뒤에는 변환도 보냈음. 탐색한 프레임이 자리 잡았으면 탐색 끝.
            // 마지막으로 보낸 요청이 탐색 목표일 때만 봄(그 전 요청의 값으로 끝내지 않게).
            if (_isSeeking && _requestedFrame == _seekTarget && status.SettledFrame == _seekTarget) CancelSeek();

            AdvanceClock();
            // 끝남·반복 알림을 받은 쪽이 영상을 닫았으면 더 보내지 않음.
            if (_isDisposed) return;

            long frame = _isSeeking ? _seekTarget : FrameAt(_time);
            // 요청한 그림이 이미 자리 잡았으면(멈춰 있거나, 영상 fps보다 화면 주사율이 높아 같은 프레임이면) 렌더 이벤트·변환을 건너뜀.
            if (!_isSeeking && frame == _requestedFrame && status.SettledFrame == frame) return;

            _requestedFrame = frame;
            FfmpegNative.HV_RequestFrame(_id, frame);
            GL.IssuePluginEvent(_renderEvent, _id);
            BlitToOutput();
        }

        /// <summary>
        /// 평면 텍스처를 변환 셰이더로 RGBA 결과에 그림. 바뀐 RenderTexture.active는 되돌림(같은 프레임에 닫혀 결과를 놓을 때 오류가 나지 않게).
        /// </summary>
        private void BlitToOutput()
        {
            RenderTexture previous = RenderTexture.active;
            Graphics.Blit(_planes[0], _output, _material);
            RenderTexture.active = previous;
        }

        /// <summary>
        /// 네이티브 영상을 닫고 텍스처·머티리얼을 놓음. 네이티브 텍스처는 다음 렌더 이벤트에서 놓임.
        /// </summary>
        public void Dispose()
        {
            if (_isDisposed) return;

            _isDisposed = true;
            _isPrepared = false;
            for (int i = 0; i < MaxPlanes; i++)
            {
                if (_planes[i]) UnityEngine.Object.Destroy(_planes[i]);
                _planes[i] = null;
            }

            if (_output)
            {
                _output.Release();
                UnityEngine.Object.Destroy(_output);
            }

            if (_material) UnityEngine.Object.Destroy(_material);
            if (_id > 0)
            {
                FfmpegNative.HV_Close(_id);
                // 닫은 영상의 네이티브 텍스처를 렌더 스레드에서 놓게 함(음수 번호). 앞서 보낸 그리기 명령이 끝난 뒤 실행됨.
                GL.IssuePluginEvent(_renderEvent, -_id);
            }

            _id = 0;
        }

        /// <summary>
        /// 열기 중: 첫 프레임이 평면 텍스처에 올라올 때까지 렌더 이벤트를 보내고, 올라오면 텍스처를 감싸 준비를 알림.
        /// </summary>
        private void UpdateOpening()
        {
            int state = FfmpegNative.HV_GetState(_id);
            if (state == FfmpegNative.StateError)
            {
                Fail(FfmpegNative.GetError(_id));
                return;
            }

            if (state != FfmpegNative.StateReady) return;

            if (_native.PlaneCount == 0)
            {
                FfmpegNative.HV_GetInfo(_id, out _native);
                _info = new MovieInfo(_native.Duration, _native.FrameRate, _native.FrameCount, _native.Width, _native.Height, _native.HasAudio != 0);
                _duration = _native.FrameRate > 0d ? _native.FrameCount / _native.FrameRate : _native.Duration;
            }

            FfmpegNative.HV_GetStatus(_id, out FfmpegNative.Status status);
            if (status.PresentedFrame < 0 || FfmpegNative.HV_GetPlaneViews(_id, _views, MaxPlanes) < _native.PlaneCount)
            {
                FfmpegNative.HV_RequestFrame(_id, 0);
                GL.IssuePluginEvent(_renderEvent, _id);
                return;
            }

            if (!CreateTextures()) return;

            _requestedFrame = 0;
            BlitToOutput();
            _isPrepared = true;
            _listener.OnBackendPrepared(this);
        }

        /// <summary>
        /// 네이티브 평면 텍스처를 감싸는 Texture2D, 결과 RenderTexture, 변환 머티리얼을 만듦. 실패하면 오류를 알리고 false.
        /// </summary>
        private bool CreateTextures()
        {
            if (!_shader) _shader = Resources.Load<Shader>(ShaderResourcePath);
            if (!_shader)
            {
                Fail("YuvToRgba shader is missing");
                return false;
            }

            int chromaWidth = (_native.Width + (1 << _native.ChromaShiftX) - 1) >> _native.ChromaShiftX;
            int chromaHeight = (_native.Height + (1 << _native.ChromaShiftY) - 1) >> _native.ChromaShiftY;
            bool wide = _native.BitDepth > 8;
            bool semiplanar = _native.Layout == FfmpegNative.LayoutSemiplanar;
            for (int p = 0; p < _native.PlaneCount; p++)
            {
                bool isChroma = semiplanar ? p == 1 : p == 1 || p == 2;
                bool isPair = semiplanar && p == 1;
                TextureFormat format = isPair ? (wide ? TextureFormat.RG32 : TextureFormat.RG16) : (wide ? TextureFormat.R16 : TextureFormat.R8);
                Texture2D plane = Texture2D.CreateExternalTexture(
                    isChroma ? chromaWidth : _native.Width,
                    isChroma ? chromaHeight : _native.Height,
                    format, false, true, _views[p]);
                plane.hideFlags = HideFlags.HideAndDontSave;
                plane.filterMode = FilterMode.Bilinear;
                plane.wrapMode = TextureWrapMode.Clamp;
                _planes[p] = plane;
            }

            _output = new RenderTexture(_native.Width, _native.Height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            _output.name = "MovieFrame";
            _output.hideFlags = HideFlags.HideAndDontSave;
            _output.Create();

            _material = new Material(_shader);
            _material.hideFlags = HideFlags.HideAndDontSave;
            if (semiplanar)
            {
                _material.EnableKeyword(SemiplanarKeyword);
                _material.SetTexture(PlaneUId, _planes[1]);
            }
            else
            {
                _material.SetTexture(PlaneUId, _planes[1]);
                _material.SetTexture(PlaneVId, _planes[2]);
            }

            int alphaPlane = semiplanar ? 2 : 3;
            if (_native.HasAlpha != 0 && _native.PlaneCount > alphaPlane)
            {
                _material.EnableKeyword(AlphaKeyword);
                _material.SetTexture(PlaneAId, _planes[alphaPlane]);
            }

            ApplyColorParameters(semiplanar);
            return true;
        }

        /// <summary>
        /// 비트 깊이·범위·색 행렬에 맞는 변환 값을 머티리얼에 넣음.
        /// </summary>
        private void ApplyColorParameters(bool semiplanar)
        {
            int depth = Mathf.Clamp(_native.BitDepth, 8, 16);
            float maxValue = (1 << depth) - 1;
            float step = 1 << (depth - 8);
            // 평면 형식의 10비트 이상 값은 16비트 칸의 아래쪽에 있어 늘려 줌. 반평면(P010 등)은 위쪽에 있어 그대로.
            float bitScale = depth > 8 && !semiplanar ? 65535f / maxValue : 1f;
            Vector4 range = _native.FullRange != 0
                ? new Vector4(0f, 1f, (1 << (depth - 1)) / maxValue, 1f)
                : new Vector4(16f * step / maxValue, maxValue / (219f * step), 128f * step / maxValue, maxValue / (224f * step));

            Vector4 matrix;
            switch (_native.ColorMatrix)
            {
                case FfmpegNative.MatrixBt709:
                    matrix = new Vector4(1.5748f, -0.187324f, -0.468124f, 1.8556f);
                    break;
                case FfmpegNative.MatrixBt2020:
                    matrix = new Vector4(1.4746f, -0.164553f, -0.571353f, 1.8814f);
                    break;
                default:
                    matrix = new Vector4(1.402f, -0.344136f, -0.714136f, 1.772f);
                    break;
            }

            _material.SetFloat(BitScaleId, bitScale);
            _material.SetVector(RangeId, range);
            _material.SetVector(MatrixId, matrix);
        }

        /// <summary>
        /// 재생 중이면 시계를 진행하고, 끝에 닿으면 반복하거나 멈춤.
        /// </summary>
        private void AdvanceClock()
        {
            if (!_isPlaying || _isSeeking || _duration <= 0d) return;

            _time += Time.unscaledDeltaTime * _playbackRate;
            // FrameAt이 반 프레임 앞당겨 고르므로 끝도 반 프레임 앞에서 봄. 그래야 마지막·첫 프레임이 다른 프레임과 같은 시간만큼 보임.
            double half = FrameRounding / _info.FrameRate;
            if (_time < _duration - half) return;

            if (_isLooping)
            {
                // 반복 뒤 시각은 -half 부터 시작해 첫 프레임을 건너뛰지 않음.
                _time = (_time + half) % _duration - half;
                _listener.OnBackendLooped(this);
                return;
            }

            _time = _duration;
            _isPlaying = false;
            _listener.OnBackendFinished(this);
        }

        /// <summary>
        /// 시각(초)에 가장 가까운 프레임 번호. 끝을 넘으면 마지막 프레임.
        /// </summary>
        private long FrameAt(double time)
        {
            long frame = (long)Math.Floor(time * _info.FrameRate + FrameRounding);
            return Math.Max(0L, Math.Min(frame, _info.FrameCount - 1));
        }

        /// <summary>
        /// 오류를 한 번만 재생기에 알림.
        /// </summary>
        private void Fail(string message)
        {
            if (_hasFailed) return;

            _hasFailed = true;
            _isSeeking = false;
            _isPlaying = false;
            _listener.OnBackendError(this, message);
        }
    }
}
