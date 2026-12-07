using System;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace HuliacDev.Video
{
    /// <summary>
    /// 네이티브 DLL(HuliacVideo.dll)의 P/Invoke 선언. 함수·구조체 배치는 Native~/src/hv_api.h 와 맞춤.
    /// <para>
    /// DLL이 없거나 버전이 다르거나 그래픽 API가 Direct3D 11이 아니면 IsAvailable이 false라 재생기는 Unity VideoPlayer 백엔드를 씀.
    /// Unity는 한 번 불러온 네이티브 DLL을 내리지 못하므로, DLL이 바뀐 패키지로 올린 뒤에는 Editor를 다시 켜야 함.
    /// </para>
    /// </summary>
    internal static class FfmpegNative
    {
        public const int ExpectedVersion = 5;
        // HV_Open의 flags: 하드웨어 디코딩을 먼저 시도함
        private const int OpenHardware = 1;

        public const int StateOpening = 0;
        public const int StateReady = 1;
        public const int StateError = 2;

        public const int LayoutPlanar = 0;
        public const int LayoutSemiplanar = 1;
        public const int LayoutCompressed = 2;

        public const int HapNone = 0;
        public const int HapDxt1 = 1;
        public const int HapDxt5 = 2;
        public const int HapYcocg = 3;
        public const int HapYcocgAlpha = 4;
        public const int HapBc7 = 5;

        public const int MatrixBt601 = 0;
        public const int MatrixBt709 = 1;
        public const int MatrixBt2020 = 2;

        // 프로세스에 올라온 모듈 이름(Editor에서 DLL이 두 번 올라왔는지 볼 때 씀).
        public const string DllFileName = DllName + ".dll";

        private const string DllName = "HuliacVideo";
        private const int ErrorBufferSize = 512;

        private static readonly byte[] ErrorBuffer = new byte[ErrorBufferSize];
        private static string _unavailableReason;
        private static bool _isChecked;
        private static bool _isAvailable;

        /// <summary>
        /// 영상 정보(hv_api.h 의 HvInfo). codecName 32바이트는 long 네 개로 받음.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct Info
        {
            public double Duration;
            public double FrameRate;
            public long FrameCount;
            public long CodecName0;
            public long CodecName1;
            public long CodecName2;
            public long CodecName3;
            public int Width;
            public int Height;
            public int HasAudio;
            public int Layout;
            public int PlaneCount;
            public int BitDepth;
            public int ChromaShiftX;
            public int ChromaShiftY;
            public int HasAlpha;
            public int ColorMatrix;
            public int FullRange;
            public int HardwareDecoding;
            public int HapFormat;
        }

        /// <summary>
        /// 재생 상태(hv_api.h 의 HvStatus).
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct Status
        {
            public long PresentedFrame;
            public long SettledFrame;
            public int State;
            public int EndOfStream;
        }

        /// <summary>
        /// 네이티브 백엔드를 쓸 수 있는지. 처음 부를 때 DLL을 불러 버전과 그래픽 API를 확인함.
        /// </summary>
        public static bool IsAvailable
        {
            get
            {
                if (!_isChecked) Check();
                return _isAvailable;
            }
        }

        /// <summary>
        /// IsAvailable이 false인 이유. 쓸 수 있으면 null.
        /// </summary>
        public static string UnavailableReason
        {
            get
            {
                if (!_isChecked) Check();
                return _unavailableReason;
            }
        }

        /// <summary>
        /// UTF-8 경로로 영상을 열기 시작함. 0보다 큰 번호를 돌려주며 실패하면 0.
        /// 소리는 audioSampleRate·audioChannels 형식으로 받으며, audioChannels가 0이면 디코딩하지 않음.
        /// useHardware면 하드웨어 디코딩(D3D11VA)을 먼저 시도하고, 못 쓰는 영상·장치면 네이티브가 소프트웨어 디코딩으로 엶.
        /// </summary>
        public static int Open(string path, bool useHardware, int audioSampleRate, int audioChannels)
        {
            if (string.IsNullOrEmpty(path)) return 0;

            byte[] bytes = Encoding.UTF8.GetBytes(path + "\0");
            return HV_Open(bytes, useHardware ? OpenHardware : 0, audioSampleRate, audioChannels);
        }

        /// <summary>
        /// 네이티브 오류 문자열을 읽음. 오류 경로에서만 쓰므로 문자열을 새로 만듦.
        /// </summary>
        public static string GetError(int id)
        {
            int length = HV_GetError(id, ErrorBuffer, ErrorBufferSize);
            return length > 0 ? Encoding.UTF8.GetString(ErrorBuffer, 0, length) : "Unknown native error";
        }

        /// <summary>
        /// Info에 담긴 코덱 이름을 문자열로 바꿈.
        /// </summary>
        public static string GetCodecName(in Info info)
        {
            byte[] bytes = new byte[32];
            WriteLong(bytes, 0, info.CodecName0);
            WriteLong(bytes, 8, info.CodecName1);
            WriteLong(bytes, 16, info.CodecName2);
            WriteLong(bytes, 24, info.CodecName3);
            int length = Array.IndexOf(bytes, (byte)0);
            return Encoding.ASCII.GetString(bytes, 0, length < 0 ? bytes.Length : length);
        }

        /// <summary>
        /// DLL을 불러 버전과 그래픽 API를 확인함.
        /// </summary>
        private static void Check()
        {
            _isChecked = true;
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11)
            {
                _unavailableReason = "Graphics API is not Direct3D 11";
                return;
            }

            try
            {
                int version = HV_GetVersion();
                if (version != ExpectedVersion)
                {
                    _unavailableReason = Cysharp.Text.ZString.Concat("Native DLL version ", version, " does not match ", ExpectedVersion, " (restart the Editor after updating the package)");
                    return;
                }
            }
            catch (DllNotFoundException)
            {
                _unavailableReason = "HuliacVideo.dll is missing";
                return;
            }
            catch (EntryPointNotFoundException)
            {
                _unavailableReason = "HuliacVideo.dll is outdated";
                return;
            }

            _isAvailable = true;
        }

        /// <summary>
        /// long 하나를 리틀 엔디언 바이트로 씀.
        /// </summary>
        private static void WriteLong(byte[] bytes, int offset, long value)
        {
            for (int i = 0; i < 8; i++) bytes[offset + i] = (byte)(value >> (i * 8));
        }

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        private static extern int HV_GetVersion();

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        private static extern int HV_Open(byte[] utf8Path, int flags, int audioSampleRate, int audioChannels);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern void HV_Close(int id);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int HV_GetState(int id);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int HV_GetInfo(int id, out Info info);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int HV_GetStatus(int id, out Status status);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        private static extern int HV_GetError(int id, byte[] buffer, int bufferSize);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern void HV_RequestFrame(int id, long frame);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int HV_GetPlaneViews(int id, IntPtr[] views, int viewCount);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr HV_GetRenderEventFunc();

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern void HV_SetClock(int id, double time, double rate, double latency);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern void HV_SetAudioGain(int id, float gain);

        // 반복 재생. 켜면 네이티브가 끝에서 처음으로 되감아 이어서 디코딩하고, 프레임 번호·소리 시각을 반복마다 이어서 셈.
        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern void HV_SetLoop(int id, int loop);

        // 오디오 스레드에서 부름. float 배열은 고정(pin)돼 복사 없이 넘어감.
        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int HV_ReadAudio(int id, [In, Out] float[] buffer, int frames, int channels);
    }
}
