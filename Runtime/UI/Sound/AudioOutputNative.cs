using System;
using System.Runtime.InteropServices;

namespace HuliacDev.UI
{
    /// <summary>
    /// 네이티브 DLL(HuliacAudio.dll)의 P/Invoke 선언. 함수 배치는 Native~/src/audio/ha_api.h 와 맞춤.
    /// <para>
    /// Unity는 출력 장치를 고를 수 없어, 고른 장치로 내보내는 일은 이 DLL이 Windows 오디오(WASAPI 공유 모드)로 맡음.
    /// DLL이 없거나(Windows가 아닌 플랫폼) 버전이 다르면 IsAvailable이 false라 모든 소리가 Unity 기본 출력(Windows 기본 장치)으로 나감.
    /// Unity는 한 번 불러온 네이티브 DLL을 내리지 못하므로, DLL이 바뀐 패키지로 올린 뒤에는 Editor를 다시 켜야 함.
    /// </para>
    /// </summary>
    internal static class AudioOutputNative
    {
        public const int ExpectedVersion = 1;

        public const int StateConnecting = 0;
        public const int StateRunning = 1;

        private const string DllName = "HuliacAudio";

        private static string _unavailableReason;
        private static bool _isChecked;
        private static bool _isAvailable;

        /// <summary>DLL을 쓸 수 있는지. 처음 부를 때 DLL을 불러 버전을 확인함.</summary>
        public static bool IsAvailable
        {
            get
            {
                if (!_isChecked) Check();
                return _isAvailable;
            }
        }

        /// <summary>쓸 수 없는 이유. 쓸 수 있으면 null.</summary>
        public static string UnavailableReason
        {
            get
            {
                if (!_isChecked) Check();
                return _unavailableReason;
            }
        }

        /// <summary>
        /// DLL을 불러 버전을 확인함. Windows가 아닌 플랫폼에서는 DLL을 부르지 않음.
        /// </summary>
        private static void Check()
        {
            _isChecked = true;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            try
            {
                int version = HA_GetVersion();
                if (version != ExpectedVersion)
                {
                    _unavailableReason = Cysharp.Text.ZString.Concat("HuliacAudio.dll version ", version, " does not match ", ExpectedVersion, " (restart the Editor after updating the package)");
                    return;
                }
            }
            catch (DllNotFoundException)
            {
                _unavailableReason = "HuliacAudio.dll is missing";
                return;
            }
            catch (EntryPointNotFoundException)
            {
                _unavailableReason = "HuliacAudio.dll is outdated";
                return;
            }
            catch (BadImageFormatException)
            {
                _unavailableReason = "HuliacAudio.dll is damaged or not built for this platform";
                return;
            }

            _isAvailable = true;
#else
            _unavailableReason = "Choosing an output device is supported only on Windows";
#endif
        }

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        private static extern int HA_GetVersion();

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int HA_RefreshDevices();

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        public static extern int HA_GetDeviceId(int index, [Out] char[] buffer, int bufferChars);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        public static extern int HA_GetDeviceName(int index, [Out] char[] buffer, int bufferChars);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int HA_GetDefaultDeviceIndex();

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        public static extern int HA_OpenOutput(string deviceId, int sampleRate, int channels, int blockFrames);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern void HA_CloseOutput(int handle);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int HA_Write(int handle, float[] data, int frames, int channels);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int HA_GetOutputState(int handle);

        [DllImport(DllName, CallingConvention = CallingConvention.Cdecl)]
        public static extern int HA_GetBufferedFrames(int handle);
    }
}
