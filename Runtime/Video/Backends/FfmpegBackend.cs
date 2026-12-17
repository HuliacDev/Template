using System;
using System.Runtime.InteropServices;
using Cysharp.Threading.Tasks;
using HuliacDev.UI;
using UnityEngine;
using UnityEngine.Rendering;

namespace HuliacDev.Video
{
    /// <summary>
    /// 네이티브 DLL(FFmpeg)로 영상을 디코딩하는 백엔드. 재생 시계는 이 클래스가 맡아 매 프레임 보여 줄 프레임 번호를 네이티브에 요청함.
    /// <para>
    /// 네이티브가 렌더 스레드에서 YUV 평면 텍스처를 올리면, 같은 프레임 안에서 변환 셰이더로 RGBA RenderTexture에 그려 Texture로 내보냄.
    /// 렌더 이벤트 뒤에는 늘 변환을 하므로, 렌더 스레드가 따라잡은 뒤에는 TextureFrame(네이티브가 마지막으로 올린 프레임)과 Texture의 그림이 같음.
    /// </para>
    /// <para>
    /// 소리는 네이티브가 디코딩해 FfmpegAudioOutput 필터로 AudioSource에 넘김. 재생 시계는 이 클래스의 시계가 기준이고,
    /// 네이티브는 매 프레임 받은 시계에 맞춰 소리를 꺼내며 어긋나면 소리를 버리거나 무음을 넣어 맞춤.
    /// 재생을 시작하거나 탐색이 끝나면 소리가 들릴 때까지의 지연만큼 그림을 멈춰 두어 첫 소리를 버리지 않음.
    /// </para>
    /// </summary>
    internal sealed class FfmpegBackend : IMediaBackend
    {
        private const string ShaderResourcePath = "HuliacDev/YuvToRgba";
        private const string SemiplanarKeyword = "HV_SEMIPLANAR";
        private const string AlphaKeyword = "HV_ALPHA";
        private const string RgbKeyword = "HV_RGB";
        private const string YcocgKeyword = "HV_YCOCG";
        private const int MaxPlanes = 4;
        // 시간에서 프레임 번호를 구할 때 더하는 값(프레임 단위). 반 프레임을 더해 가장 가까운 프레임을 고름.
        // 프레임 경계에서 고르면 영상과 화면의 주사율이 같을 때(60fps 영상, 60Hz 화면) 프레임 시간의 작은 흔들림에도
        // 한 번은 같은 프레임, 다음엔 두 프레임 뒤를 골라 그림이 건너뜀.
        private const double FrameRounding = 0.5;
        private const string AudioHostName = "MediaAudio";

        private static readonly int PlaneUId = Shader.PropertyToID("_PlaneU");
        private static readonly int PlaneVId = Shader.PropertyToID("_PlaneV");
        private static readonly int PlaneAId = Shader.PropertyToID("_PlaneA");
        private static readonly int RangeId = Shader.PropertyToID("_HvRange");
        private static readonly int MatrixId = Shader.PropertyToID("_HvMatrix");
        private static readonly int BitScaleId = Shader.PropertyToID("_HvBitScale");
        private static readonly int UvScaleId = Shader.PropertyToID("_HvUvScale");
        private static Shader _shader;

        private readonly IMediaBackendListener _listener;
        private readonly Transform _parent;
        private readonly Texture2D[] _planes = new Texture2D[MaxPlanes];
        private readonly IntPtr[] _views = new IntPtr[MaxPlanes];
        private readonly IntPtr _renderEvent;
        private FfmpegNative.Info _native;
        private RenderTexture _output;
        private Material _material;
        // 소리: 사용자가 준 AudioSource 또는 직접 만든 오브젝트의 AudioSource
        private AudioSource _userAudioSource;
        private AudioSource _audioSource;
        private GameObject _audioHost;
        private FfmpegAudioOutput _audioOutput;
        // 소리를 고른 출력 장치로 보내는 필터(FfmpegAudioOutput 뒤에 붙임). 보내지 않으면 null
        private AudioOutputRouter _audioRouter;
        private AudioClip _silence;
        // 사용자 AudioSource의 원래 클립(닫을 때 되돌림)
        private AudioClip _userClip;
        private MediaInfo _info;
        // 소리를 보낼 출력 장치 ID. null이면 Unity 기본 출력
        private string _audioDeviceId;
        // 재생 위치(초). 재생 중이면 매 프레임 늘어남
        private double _time;
        private double _duration;
        // 소리를 넘긴 뒤 들릴 때까지의 시간(초)
        private double _audioLatency;
        // 재생 시작·탐색 뒤 소리가 들릴 때까지 그림을 멈춰 둘 남은 시간(초)
        private double _audioHold;
        // 네이티브에 요청한 프레임 번호(반복마다 이어서 센 번호)
        private long _requestedFrame = -1;
        private long _seekTarget = -1;
        // 반복한 횟수 × 프레임 수. 네이티브는 반복 중에도 다음 반복을 이어서 디코딩하므로 번호를 이어서 셈
        private long _loopFrameBase;
        private int _id;
        private float _playbackRate = 1f;
        private float _volume = 1f;
        private bool _isPrepared;
        private bool _isPlaying;
        private bool _isSeeking;
        private bool _isLooping;
        private bool _isMuted;
        private bool _hasAudio;
        private bool _userLoop;
        private bool _hasFailed;
        private bool _isDisposed;

        /// <summary>
        /// 백엔드를 만듦. 영상은 Open에서 엶. AudioSource를 받지 않으면 소리를 낼 오브젝트를 parent 아래에 만듦.
        /// </summary>
        public FfmpegBackend(Transform parent, IMediaBackendListener listener)
        {
            _parent = parent;
            _listener = listener;
            _renderEvent = FfmpegNative.HV_GetRenderEventFunc();
        }

        public MediaBackendKind Kind => MediaBackendKind.Ffmpeg;

        public bool IsHardwareDecoding => _isPrepared && _native.HardwareDecoding != 0;

        public bool IsPrepared => _isPrepared;

        public bool IsPlaying => _isPrepared && _isPlaying;

        public bool IsSeeking => _isSeeking;

        public MediaInfo Info => _info;

        public Texture Texture => _isPrepared ? _output : null;

        public MediaTextureLayout TextureLayout => new MediaTextureLayout(MediaPixelFormat.Rgba, false, _native.HasAlpha != 0);

        public long TextureFrame
        {
            get
            {
                if (!_isPrepared) return -1;

                FfmpegNative.HV_GetStatus(_id, out FfmpegNative.Status status);
                // 네이티브 번호는 반복마다 이어서 세므로 영상 안 번호로 바꿈.
                long frame = status.PresentedFrame;
                return frame >= 0 && _info.FrameCount > 0 ? frame % _info.FrameCount : frame;
            }
        }

        /// <summary>
        /// 네이티브에서 파일 열기를 시작함. 결과는 Update에서 확인함.
        /// </summary>
        public void Open(string path, MediaOpenOptions options)
        {
            _isLooping = options.Loop;
            _volume = Mathf.Clamp01(options.Volume);
            _isMuted = options.Muted;
            _userAudioSource = options.AudioSource;
            int sampleRate = AudioSettings.outputSampleRate;
            int channels = sampleRate > 0 ? SpeakerChannels(AudioSettings.speakerMode) : 0;
#if UNITY_EDITOR
            // DLL은 생성자의 HV_GetRenderEventFunc에서 이미 올라와 있음. 두 번 올라왔으면 이 사본은 그래픽 장치를 받지 못해
            // 첫 그림이 올라오지 않으므로, 열기 시간 제한까지 기다리지 않고 바로 알림
            if (IsPluginLoadedTwice())
            {
                Fail("HuliacVideo.dll is loaded twice (the package was updated while the Editor was running). Restart the Editor");
                return;
            }
#endif
            _id = FfmpegNative.Open(path, options.HardwareDecoding, sampleRate, channels);
            if (_id <= 0)
            {
                Fail("Native open failed");
                return;
            }

#if UNITY_EDITOR
            RegisterOpenId(_id);
#endif
            ApplyGain();
            FfmpegNative.HV_SetLoop(_id, _isLooping ? 1 : 0);
        }

#if UNITY_EDITOR
        // 에디터에서 열려 있는 네이티브 영상 번호. Play 중 스크립트 컴파일처럼 OnDestroy 없이 도메인이 다시 올라오면 닫을 기회가 없어
        // 작업 스레드·디코더가 Editor를 끌 때까지 남으므로, 리로드 직전에 모두 닫음
        private static readonly System.Collections.Generic.HashSet<int> OpenIds = new System.Collections.Generic.HashSet<int>();
        // 한 번에 읽을 모듈 수. Editor에는 보통 수백 개가 올라와 있음
        private const int MaxModules = 4096;
        private const int MaxModuleNameLength = 260;

        // 이 프로세스에 올라온 네이티브 DLL 사본 수(0이면 아직 세지 못함). 도메인이 다시 올라오면 다시 셈
        private static int _pluginCopies;
        private static bool _isReloadHooked;

        /// <summary>
        /// 네이티브 DLL이 이 프로세스에 두 번 올라왔으면 true. Editor를 켠 채 패키지를 갱신하면 패키지 폴더 경로가 바뀌어
        /// 새 경로의 DLL이 한 번 더 올라가는데, 그 사본은 UnityPluginLoad를 받지 못해 그래픽 장치가 없고 렌더 이벤트가 아무것도 올리지 않음.
        /// 모듈 목록을 읽지 못하면 false(중복이면 열기 시간 제한으로 실패함).
        /// <para>
        /// Process.Modules는 쓰지 않음. 목록을 읽는 사이 다른 DLL이 내려가면(VideoPlayer를 지운 직후의 Media Foundation) Mono가 힙을 깨뜨려 Editor가 꺼짐.
        /// </para>
        /// </summary>
        private static bool IsPluginLoadedTwice()
        {
            if (_pluginCopies != 0) return _pluginCopies > 1;

            IntPtr process = GetCurrentProcess();
            IntPtr[] modules = new IntPtr[MaxModules];
            if (!K32EnumProcessModules(process, modules, modules.Length * IntPtr.Size, out int neededBytes)) return false;

            int count = Mathf.Min(neededBytes / IntPtr.Size, modules.Length);
            System.Text.StringBuilder name = new System.Text.StringBuilder(MaxModuleNameLength);
            for (int i = 0; i < count; i++)
            {
                // 그사이 내려간 모듈은 이름을 읽지 못하므로 건너뜀
                if (K32GetModuleBaseNameW(process, modules[i], name, name.Capacity) == 0) continue;
                if (string.Equals(name.ToString(), FfmpegNative.DllFileName, StringComparison.OrdinalIgnoreCase)) _pluginCopies++;
            }

            return _pluginCopies > 1;
        }

        /// <summary>
        /// 이 프로세스를 가리키는 가짜 핸들. 닫지 않아도 됨.
        /// </summary>
        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        /// <summary>
        /// 프로세스에 올라온 모듈의 핸들을 배열에 채움. neededBytes는 모두 담는 데 필요한 크기.
        /// </summary>
        [DllImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool K32EnumProcessModules(IntPtr process, [Out] IntPtr[] modules, int sizeBytes, out int neededBytes);

        /// <summary>
        /// 모듈의 파일 이름을 읽어 그 길이를 돌려줌. 이미 내려간 모듈이면 0.
        /// </summary>
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int K32GetModuleBaseNameW(IntPtr process, IntPtr module, System.Text.StringBuilder name, int size);

        private static void RegisterOpenId(int id)
        {
            OpenIds.Add(id);
            if (_isReloadHooked) return;

            _isReloadHooked = true;
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += CloseAllBeforeReload;
        }

        private static void CloseAllBeforeReload()
        {
            // 스레드 풀에서 닫는 중인 번호가 섞여 있어도 됨(이미 닫힌 번호는 네이티브가 무시함).
            // 렌더 이벤트 함수는 네이티브 쪽이라 리로드 뒤에도 유효하므로 텍스처를 놓는 이벤트도 보냄
            IntPtr renderEvent = FfmpegNative.HV_GetRenderEventFunc();
            foreach (int id in OpenIds)
            {
                FfmpegNative.HV_Close(id);
                GL.IssuePluginEvent(renderEvent, -id);
            }

            OpenIds.Clear();
        }
#endif

        /// <summary>
        /// 재생을 시작하거나 이어 감.
        /// </summary>
        public void Play()
        {
            if (!_isPrepared) return;

            // 끝에 멈춰 있던 영상을 다시 재생하면 처음부터.
            if (_time >= _duration) _time = 0d;
            if (!_isPlaying)
            {
                // 시계를 지금 보이는 프레임 구간의 시작으로 맞춰, 멈춰 있던 그림(처음이면 첫 그림)도 다른 프레임과 같은 시간만큼 보이게 함.
                // 프레임 구간 가운데에서 출발하면 첫 Update에 바로 다음 프레임으로 넘어가 그 그림이 반만 보임.
                _time = (FrameAt(_time) - FrameRounding) / _info.FrameRate;
                _audioHold = _hasAudio ? _audioLatency : 0d;
            }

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
            if (_id > 0) FfmpegNative.HV_SetLoop(_id, loop ? 1 : 0);
        }

        /// <summary>
        /// 재생 배속을 바꿈. 0 이하는 아주 작은 값으로 막음.
        /// </summary>
        public void SetPlaybackRate(float rate)
        {
            _playbackRate = Mathf.Max(0.01f, rate);
        }

        /// <summary>
        /// 소리 크기(0~1)를 바꿈. AudioSource의 volume은 건드리지 않고 소리 데이터에 곱함.
        /// </summary>
        public void SetVolume(float volume)
        {
            _volume = Mathf.Clamp01(volume);
            ApplyGain();
        }

        /// <summary>
        /// 음소거를 켜거나 끔. AudioSource의 mute는 건드리지 않음.
        /// </summary>
        public void SetMuted(bool muted)
        {
            _isMuted = muted;
            ApplyGain();
        }

        /// <summary>
        /// 소리를 보낼 출력 장치를 정함. 소리 출력을 이미 만들었으면 바로, 아니면 만들 때 적용함.
        /// </summary>
        public void SetAudioDevice(string deviceId)
        {
            _audioDeviceId = deviceId;
            if (_hasAudio && _audioSource) _audioRouter = AudioOutputRouter.Apply(_audioRouter, _audioSource.gameObject, _audioDeviceId);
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
            if (_isSeeking && _requestedFrame == _loopFrameBase + _seekTarget && status.SettledFrame == _requestedFrame)
            {
                long settled = _seekTarget;
                CancelSeek();
                if (_isPlaying)
                {
                    // 탐색한 그림도 다른 프레임과 같은 시간만큼 보이게 시계를 그 프레임 구간의 시작으로 맞춤(Play와 같음).
                    _time = (settled - FrameRounding) / _info.FrameRate;
                    // 탐색한 자리의 소리가 들릴 때까지 그림을 멈춰 둠.
                    _audioHold = _hasAudio ? _audioLatency : 0d;
                }
            }

            AdvanceClock();
            // 끝남·반복 알림을 받은 쪽이 영상을 닫았으면 더 보내지 않음.
            if (_isDisposed) return;

            if (_hasAudio)
            {
                // 그림을 멈춰 둔 동안은 소리 시계를 그만큼 앞에 두어, 남은 시간이 끝날 때 소리와 그림이 같은 자리에 오게 함.
                bool running = _isPlaying && !_isSeeking;
                // 소리 시각도 반복마다 이어서 셈(네이티브가 다음 반복의 소리를 미리 넣어 둠).
                double loopTime = _info.FrameRate > 0d ? _loopFrameBase / _info.FrameRate : 0d;
                FfmpegNative.HV_SetClock(_id, loopTime + _time - _audioHold * _playbackRate, running ? _playbackRate : 0d, _audioLatency);
            }

            long frame = _loopFrameBase + (_isSeeking ? _seekTarget : FrameAt(_time));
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
            // 오디오 스레드가 닫은 영상을 읽지 않게 먼저 끊음(닫은 번호를 읽어도 무음).
            if (_audioOutput) _audioOutput.MediaId = 0;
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
            if (_id > 0) CloseNativeAsync(_id, _renderEvent).Forget();

            _id = 0;
            ReleaseAudioOutput();
        }

        /// <summary>
        /// 네이티브 영상을 스레드 풀에서 닫음. HV_Close가 작업 스레드가 끝나기를 기다리고 디코더를 놓는 동안 프레임이 멈추지 않게 함
        /// (재생 목록은 다음 영상이 재생되는 중에 앞 영상을 닫음). 닫은 번호는 다른 스레드에서 읽어도 안전함(소리는 무음).
        /// 텍스처는 닫힌 뒤에 보내는 렌더 이벤트(음수 번호)에서 놓으므로 닫기가 끝난 다음 메인 스레드에서 보냄.
        /// 앱 종료 등으로 이어지지 못하면 텍스처는 네이티브가 그래픽 장치 종료 이벤트에서 놓음.
        /// 에디터에서는 닫기가 끝날 때까지 번호를 열린 목록에 남겨, 그 전에 스크립트가 다시 로드되면 리로드 훅이 닫게 함.
        /// </summary>
        private static async UniTaskVoid CloseNativeAsync(int id, IntPtr renderEvent)
        {
            await UniTask.RunOnThreadPool(() => FfmpegNative.HV_Close(id));
#if UNITY_EDITOR
            OpenIds.Remove(id);
#endif
            GL.IssuePluginEvent(renderEvent, -id);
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
                _info = new MediaInfo(_native.Duration, _native.FrameRate, _native.FrameCount, _native.Width, _native.Height, _native.HasAudio != 0);
                _duration = _native.FrameRate > 0d ? _native.FrameCount / _native.FrameRate : _native.Duration;
                // 프레임 수를 모르면 재생 시계가 나아가지 않아 첫 그림에 멈춘 채 재생 중으로 남으므로 열기 실패로 알림
                if (_native.FrameCount <= 0 || _duration <= 0d)
                {
                    Fail("Video has no frame count or duration");
                    return;
                }
            }

            FfmpegNative.HV_GetStatus(_id, out FfmpegNative.Status status);
            if (status.PresentedFrame < 0 || FfmpegNative.HV_GetPlaneViews(_id, _views, MaxPlanes) < _native.PlaneCount)
            {
                FfmpegNative.HV_RequestFrame(_id, 0);
                GL.IssuePluginEvent(_renderEvent, _id);
                return;
            }

            if (!CreateTextures()) return;

            if (_native.HasAudio != 0) CreateAudioOutput();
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

            if (_native.Layout == FfmpegNative.LayoutCompressed)
            {
                CreateHapTextures();
                return true;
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
                _planes[p] = CreatePlane(isChroma ? chromaWidth : _native.Width, isChroma ? chromaHeight : _native.Height, format, _views[p]);
            }

            CreateOutput();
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
        /// HAP 블록 압축 텍스처(가로·세로를 4의 배수로 올린 크기)를 감싸고, 실제 크기만큼만 읽는 변환 머티리얼을 만듦.
        /// </summary>
        private void CreateHapTextures()
        {
            int width = (_native.Width + 3) & ~3;
            int height = (_native.Height + 3) & ~3;
            TextureFormat colorFormat;
            switch (_native.HapFormat)
            {
                case FfmpegNative.HapDxt1:
                    colorFormat = TextureFormat.DXT1;
                    break;
                case FfmpegNative.HapBc7:
                    colorFormat = TextureFormat.BC7;
                    break;
                default:
                    colorFormat = TextureFormat.DXT5;
                    break;
            }

            _planes[0] = CreatePlane(width, height, colorFormat, _views[0]);
            if (_native.PlaneCount > 1) _planes[1] = CreatePlane(width, height, TextureFormat.BC4, _views[1]);

            CreateOutput();
            bool isYcocg = _native.HapFormat == FfmpegNative.HapYcocg || _native.HapFormat == FfmpegNative.HapYcocgAlpha;
            _material.EnableKeyword(isYcocg ? YcocgKeyword : RgbKeyword);
            if (_native.HasAlpha != 0)
            {
                _material.EnableKeyword(AlphaKeyword);
                if (_planes[1]) _material.SetTexture(PlaneAId, _planes[1]);
            }

            _material.SetFloat(BitScaleId, 1f);
            _material.SetVector(UvScaleId, new Vector4((float)_native.Width / width, (float)_native.Height / height, 0f, 0f));
        }

        /// <summary>
        /// 네이티브 텍스처를 감싸는 Texture2D를 만듦. 값은 그대로 읽음(색 변환은 셰이더가 함).
        /// </summary>
        private static Texture2D CreatePlane(int width, int height, TextureFormat format, IntPtr view)
        {
            Texture2D plane = Texture2D.CreateExternalTexture(width, height, format, false, true, view);
            plane.hideFlags = HideFlags.HideAndDontSave;
            plane.filterMode = FilterMode.Bilinear;
            plane.wrapMode = TextureWrapMode.Clamp;
            return plane;
        }

        /// <summary>
        /// 결과 RenderTexture와 변환 머티리얼을 만듦.
        /// </summary>
        private void CreateOutput()
        {
            _output = new RenderTexture(_native.Width, _native.Height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            _output.name = "MediaFrame";
            _output.hideFlags = HideFlags.HideAndDontSave;
            _output.Create();

            _material = new Material(_shader);
            _material.hideFlags = HideFlags.HideAndDontSave;
        }

        /// <summary>
        /// 비트 깊이·범위·색 행렬에 맞는 변환 값을 머티리얼에 넣음.
        /// </summary>
        private void ApplyColorParameters(bool semiplanar)
        {
            int depth = Mathf.Clamp(_native.BitDepth, 8, 16);
            float maxValue = (1 << depth) - 1;
            float step = 1 << (depth - 8);
            // 평면 형식의 10비트 이상 값은 16비트 칸의 아래쪽에 있어 늘려 줌.
            // 반평면(P010 등)은 위쪽에 있어 아래 빈 비트만큼만 맞춤(10비트: 1023 x 64 = 65472 가 1이 되게).
            float bitScale = 1f;
            if (depth > 8) bitScale = semiplanar ? 65535f / (maxValue * (1 << (16 - depth))) : 65535f / maxValue;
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

            double delta = Time.unscaledDeltaTime;
            if (_audioHold > 0d)
            {
                double held = Math.Min(_audioHold, delta);
                _audioHold -= held;
                delta -= held;
            }

            _time += delta * _playbackRate;
            // FrameAt이 반 프레임 앞당겨 고르므로 끝도 반 프레임 앞에서 봄. 그래야 마지막·첫 프레임이 다른 프레임과 같은 시간만큼 보임.
            double half = FrameRounding / _info.FrameRate;
            if (_time < _duration - half) return;

            if (_isLooping)
            {
                // 반복 뒤 시각은 -half 부터 시작해 첫 프레임을 건너뛰지 않음.
                double wrapped = _time + half;
                long loops = (long)Math.Floor(wrapped / _duration);
                _time = wrapped - loops * _duration - half;
                // 다음 반복의 번호로 요청함. 네이티브가 미리 디코딩해 둔 처음 그림이 바로 이어짐.
                _loopFrameBase += loops * _info.FrameCount;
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
        /// 소리를 낼 AudioSource에 필터를 붙이고 무음 클립을 반복 재생함. AudioSource가 없으면 parent 아래에 만듦.
        /// </summary>
        private void CreateAudioOutput()
        {
            int sampleRate = AudioSettings.outputSampleRate;
            int channels = SpeakerChannels(AudioSettings.speakerMode);
            if (sampleRate <= 0 || channels <= 0) return;

            AudioSource source = _userAudioSource;
            if (!source)
            {
                _audioHost = new GameObject(AudioHostName);
                _audioHost.transform.SetParent(_parent, false);
                source = _audioHost.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.spatialBlend = 0f;
                source.priority = 0;
            }

            else
            {
                _userClip = source.clip;
                _userLoop = source.loop;
            }

            _audioSource = source;
            _audioOutput = source.gameObject.AddComponent<FfmpegAudioOutput>();
            _audioOutput.MediaId = _id;
            // 장치로 보내는 필터는 소리를 채우는 FfmpegAudioOutput 뒤에 있어야 하므로 그 뒤에 붙임.
            if (_audioDeviceId != null) _audioRouter = AudioOutputRouter.Apply(null, source.gameObject, _audioDeviceId);
            // 필터가 불리도록 무음 클립을 반복 재생함. 길이는 1초.
            _silence = AudioClip.Create("MediaAudioSilence", sampleRate, channels, sampleRate, false);
            _silence.hideFlags = HideFlags.HideAndDontSave;
            source.clip = _silence;
            source.loop = true;
            source.Play();
            AudioSettings.OnAudioConfigurationChanged += OnAudioConfigurationChanged;

            AudioSettings.GetDSPBufferSize(out int bufferLength, out int bufferCount);
            _audioLatency = (double)bufferLength * bufferCount / sampleRate;
            _hasAudio = true;
        }

        /// <summary>
        /// 붙인 필터(소리, 장치 출력)와 무음 클립, 직접 만든 오브젝트를 지움. 사용자가 준 AudioSource는 멈추고 원래 클립·반복 설정을 되돌림.
        /// </summary>
        private void ReleaseAudioOutput()
        {
            if (_hasAudio) AudioSettings.OnAudioConfigurationChanged -= OnAudioConfigurationChanged;
            _hasAudio = false;
            if (_audioOutput) UnityEngine.Object.Destroy(_audioOutput);
            AudioOutputRouter.Remove(_audioRouter);
            if (_audioSource && !_audioHost && _audioSource.clip == _silence)
            {
                _audioSource.Stop();
                _audioSource.clip = _userClip;
                _audioSource.loop = _userLoop;
            }

            if (_audioHost) UnityEngine.Object.Destroy(_audioHost);
            if (_silence) UnityEngine.Object.Destroy(_silence);
            _audioOutput = null;
            _audioRouter = null;
            _audioSource = null;
            _audioHost = null;
            _silence = null;
            _userClip = null;
        }

        /// <summary>
        /// 오디오 장치·설정이 바뀌면(모니터 다시 연결 등) Unity가 오디오를 다시 만들며 재생 중이던 AudioSource를 멈추므로 다시 재생함.
        /// 출력 형식이 열 때와 달라져도 네이티브는 열 때의 형식으로 소리를 만듦(다시 열어야 맞음).
        /// </summary>
        private void OnAudioConfigurationChanged(bool deviceWasChanged)
        {
            if (_hasAudio && _audioSource && _audioSource.isActiveAndEnabled && !_audioSource.isPlaying)
            {
                _audioSource.Play();
            }
        }

        /// <summary>
        /// 소리 크기와 음소거를 네이티브에 넘김.
        /// </summary>
        private void ApplyGain()
        {
            if (_id > 0) FfmpegNative.HV_SetAudioGain(_id, _isMuted ? 0f : _volume);
        }

        /// <summary>
        /// 스피커 설정의 채널 수. 네이티브는 이 채널 수로 소리를 만듦.
        /// </summary>
        private static int SpeakerChannels(AudioSpeakerMode mode)
        {
            switch (mode)
            {
                case AudioSpeakerMode.Mono:
                    return 1;
                case AudioSpeakerMode.Quad:
                    return 4;
                case AudioSpeakerMode.Surround:
                    return 5;
                case AudioSpeakerMode.Mode5point1:
                    return 6;
                case AudioSpeakerMode.Mode7point1:
                    return 8;
                default:
                    return 2;
            }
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
            // 오류 뒤에는 Update가 시계를 넘기지 않으므로 소리를 바로 멈춤.
            if (_audioOutput) _audioOutput.MediaId = 0;
            _listener.OnBackendError(this, message);
        }
    }
}
