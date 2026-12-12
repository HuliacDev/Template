using UnityEngine;

namespace HuliacDev.Video
{
    /// <summary>
    /// 영상을 실제로 디코딩하는 백엔드 종류.
    /// </summary>
    public enum MediaBackendKind
    {
        /// <summary>네이티브 DLL을 쓸 수 있으면 FFmpeg, 아니면 Unity VideoPlayer.</summary>
        Auto = 0,
        /// <summary>Unity VideoPlayer. 네이티브 DLL 없이 동작하지만 코덱이 OS에 묶이고 프레임 탐색이 근사임.</summary>
        UnityVideo = 1,
        /// <summary>FFmpeg 네이티브 DLL(Windows x64, Direct3D 11). 대부분의 코덱과 WebM 알파, 정확한 프레임 탐색. 쓸 수 없으면 경고를 남기고 Unity VideoPlayer로 내려감.</summary>
        Ffmpeg = 2,
    }

    /// <summary>
    /// 재생기의 현재 상태.
    /// </summary>
    public enum MediaState
    {
        Closed = 0,
        Opening = 1,
        /// <summary>열렸고 재생하지 않는 상태(처음 연 뒤, Stop 뒤).</summary>
        Ready = 2,
        Playing = 3,
        Paused = 4,
        /// <summary>반복하지 않는 영상이 끝까지 재생됨.</summary>
        Finished = 5,
        Error = 6,
    }

    /// <summary>
    /// 재생기가 내보내는 알림 종류.
    /// </summary>
    public enum MediaEventType
    {
        /// <summary>길이·해상도 등 정보를 읽음.</summary>
        MetaDataReady = 0,
        /// <summary>재생할 준비가 됨.</summary>
        ReadyToPlay = 1,
        Started = 2,
        /// <summary>열고 나서 첫 그림이 Texture에 올라옴.</summary>
        FirstFrameReady = 3,
        /// <summary>반복하지 않는 영상이 끝남.</summary>
        FinishedPlaying = 4,
        /// <summary>반복 영상이 처음으로 돌아감.</summary>
        Looped = 5,
        Paused = 6,
        Unpaused = 7,
        StartedSeeking = 8,
        FinishedSeeking = 9,
        Error = 10,
        Closing = 11,
    }

    /// <summary>
    /// 재생기가 내보내는 텍스처의 픽셀 형식. 백엔드가 YUV 등으로 디코딩해도 재생기 안에서 RGBA로 바꾸므로 지금은 Rgba 하나.
    /// </summary>
    public enum MediaPixelFormat
    {
        Rgba = 0,
    }

    /// <summary>
    /// 재생기가 내보내는 알림 한 건. 오류일 때만 Message 가 있음.
    /// </summary>
    public readonly struct MediaEvent
    {
        public readonly string Message;
        public readonly MediaEventType Type;

        /// <summary>
        /// 알림 종류와 메시지로 알림을 만듦.
        /// </summary>
        public MediaEvent(MediaEventType type, string message = null)
        {
            Message = message;
            Type = type;
        }
    }

    /// <summary>
    /// 연 영상의 정보. 열기 전에는 모든 값이 0.
    /// </summary>
    public readonly struct MediaInfo
    {
        public readonly double Duration;
        public readonly double FrameRate;
        public readonly long FrameCount;
        public readonly int Width;
        public readonly int Height;
        public readonly bool HasAudio;

        /// <summary>
        /// 영상 정보를 만듦.
        /// </summary>
        public MediaInfo(double duration, double frameRate, long frameCount, int width, int height, bool hasAudio)
        {
            Duration = duration;
            FrameRate = frameRate;
            FrameCount = frameCount;
            Width = width;
            Height = height;
            HasAudio = hasAudio;
        }
    }

    /// <summary>
    /// 재생 통계(MediaPlayer.Statistics). 영상을 열 때와 ResetStatistics에서 0으로 돌아가고, 닫은 뒤에도 남음(초당 그림 수는 0).
    /// </summary>
    public readonly struct MediaStatistics
    {
        /// <summary>재생 중에 Texture에 올라온 새 그림 수.</summary>
        public readonly long PresentedFrames;
        /// <summary>재생 중에 앞으로 넘어가며 보이지 않고 건너뛴 프레임 수. 탐색·반복으로 옮긴 것은 넣지 않음. 배속이 화면 주사율보다 빠르면 원래 늘어남.</summary>
        public readonly long SkippedFrames;
        /// <summary>재생 중 최근 1초 동안 초당 올라온 그림 수. 재생하지 않으면 0.</summary>
        public readonly double MeasuredFrameRate;

        /// <summary>
        /// 통계 값으로 만듦.
        /// </summary>
        public MediaStatistics(long presentedFrames, long skippedFrames, double measuredFrameRate)
        {
            PresentedFrames = presentedFrames;
            SkippedFrames = skippedFrames;
            MeasuredFrameRate = measuredFrameRate;
        }
    }

    /// <summary>
    /// 백엔드 텍스처를 화면에 그릴 때 필요한 정보(픽셀 형식, 위아래 뒤집힘, 알파 유무).
    /// </summary>
    public readonly struct MediaTextureLayout
    {
        public readonly MediaPixelFormat Format;
        public readonly bool FlipY;
        public readonly bool HasAlpha;

        /// <summary>
        /// 텍스처 배치 정보를 만듦.
        /// </summary>
        public MediaTextureLayout(MediaPixelFormat format, bool flipY, bool hasAlpha)
        {
            Format = format;
            FlipY = flipY;
            HasAlpha = hasAlpha;
        }
    }

    /// <summary>
    /// 영상을 열 때 쓰는 옵션.
    /// </summary>
    public sealed class MediaOpenOptions
    {
        /// <summary>소리를 이 AudioSource로 보냄. 없으면 백엔드가 직접 출력함. FFmpeg 백엔드는 이 AudioSource의 클립을 무음 클립으로 바꿔 반복 재생하고 그 위에 소리를 채움(닫으면 멈추고 원래 클립·반복 설정을 되돌림).</summary>
        public AudioSource AudioSource;
        /// <summary>열기를 기다리는 최대 시간(초). 재생기 오브젝트가 꺼져 있는 동안(FFmpeg 백엔드는 MediaPlayer 컴포넌트만 꺼져도)은 열기가 진행되지 않으므로 세지 않음(꺼진 채로는 끝나지 않으니 그만두려면 OpenAsync의 토큰을 취소).</summary>
        public float OpenTimeoutSeconds = 30f;
        public float Volume = 1f;
        public MediaBackendKind Backend = MediaBackendKind.Auto;
        public bool Loop;
        public bool AutoPlay;
        public bool Muted;
        /// <summary>
        /// FFmpeg 백엔드에서 하드웨어 디코딩(D3D11VA)을 먼저 시도함(H.264·HEVC·VP9·AV1, 그래픽 API가 Direct3D 11일 때).
        /// GPU가 풀지 못하는 영상(알파 WebM·ProRes·HAP, 지원하지 않는 프로파일·크기, 가로·세로가 홀수)은 소프트웨어 디코딩으로 열림.
        /// 4K 영상 여러 개를 함께 틀어 CPU가 모자랄 때 켬. 실제로 쓰였는지는 MediaPlayer.IsHardwareDecoding.
        /// </summary>
        public bool HardwareDecoding;
    }
}
