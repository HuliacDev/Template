using System;
using System.Collections.Generic;

namespace HuliacDev.UI
{
    /// <summary>
    /// 소리 출력 장치 하나. Id는 Windows가 장치마다 정한 값으로 같은 단자에 꽂혀 있는 동안 바뀌지 않고, Name은 Windows 소리 설정에 보이는 이름.
    /// </summary>
    public readonly struct AudioOutputDevice
    {
        /// <summary>Windows 장치 ID. Settings.json의 soundCategories[].deviceId에 적는 값.</summary>
        public readonly string Id;

        /// <summary>Windows 소리 설정에 보이는 장치 이름.</summary>
        public readonly string Name;

        /// <summary>Windows 기본 출력 장치인지.</summary>
        public readonly bool IsDefault;

        /// <summary>
        /// ID, 이름, 기본 장치 여부로 구성함.
        /// </summary>
        public AudioOutputDevice(string id, string name, bool isDefault)
        {
            Id = id;
            Name = name;
            IsDefault = isDefault;
        }
    }

    /// <summary>
    /// PC에 연결된 소리 출력 장치(스피커·사운드 카드) 목록. SoundManager가 카테고리를 장치에 연결하고, 옵션 패널이 고를 장치를 보여 주는 데 씀.
    /// Windows(스탠드얼론·Editor)에서만 목록을 읽으며, 다른 플랫폼이나 HuliacAudio.dll을 쓸 수 없으면 빈 목록을 돌려줌.
    /// </summary>
    public static class AudioOutputDevices
    {
        private const int NameBufferChars = 512;

        /// <summary>장치를 골라 내보낼 수 있는지(Windows이고 HuliacAudio.dll을 쓸 수 있음).</summary>
        public static bool IsSupported => AudioOutputNative.IsAvailable;

        /// <summary>
        /// 지금 켜져 있는 출력 장치 목록을 새로 읽음. 장치를 꽂거나 뽑은 뒤 다시 부르면 바뀐 목록이 나옴.
        /// 목록을 읽을 때 문자열을 새로 만드므로 매 프레임 부르지 않음.
        /// </summary>
        public static IReadOnlyList<AudioOutputDevice> GetDevices()
        {
            if (!AudioOutputNative.IsAvailable) return Array.Empty<AudioOutputDevice>();

            int count = AudioOutputNative.HA_RefreshDevices();
            if (count <= 0) return Array.Empty<AudioOutputDevice>();

            int defaultIndex = AudioOutputNative.HA_GetDefaultDeviceIndex();
            char[] buffer = new char[NameBufferChars];
            List<AudioOutputDevice> devices = new List<AudioOutputDevice>(count);
            for (int i = 0; i < count; i++)
            {
                string id = ReadString(i, buffer, true);
                if (string.IsNullOrEmpty(id)) continue;

                devices.Add(new AudioOutputDevice(id, ReadString(i, buffer, false) ?? id, i == defaultIndex));
            }

            return devices;
        }

        /// <summary>
        /// 저장한 ID·이름으로 목록에서 장치를 찾음. ID가 같은 장치를 먼저 찾고, 없으면 이름이 같은 장치를 찾음
        /// (USB 장치를 다른 단자에 꽂으면 ID가 바뀔 수 있기 때문). 찾으면 목록 번호, 없으면 -1.
        /// </summary>
        public static int FindIndex(IReadOnlyList<AudioOutputDevice> devices, string deviceId, string deviceName)
        {
            if (devices == null) return -1;

            if (!string.IsNullOrEmpty(deviceId))
            {
                for (int i = 0; i < devices.Count; i++)
                {
                    if (string.Equals(devices[i].Id, deviceId, StringComparison.OrdinalIgnoreCase)) return i;
                }
            }

            if (!string.IsNullOrEmpty(deviceName))
            {
                for (int i = 0; i < devices.Count; i++)
                {
                    if (string.Equals(devices[i].Name, deviceName, StringComparison.Ordinal)) return i;
                }
            }

            return -1;
        }

        /// <summary>
        /// 목록 index 번째 장치의 ID나 이름을 읽음. 칸보다 길면 큰 칸으로 다시 읽음.
        /// </summary>
        private static string ReadString(int index, char[] buffer, bool isId)
        {
            int length = isId
                ? AudioOutputNative.HA_GetDeviceId(index, buffer, buffer.Length)
                : AudioOutputNative.HA_GetDeviceName(index, buffer, buffer.Length);
            if (length < 0) return null;

            if (length >= buffer.Length)
            {
                char[] larger = new char[length + 1];
                length = isId
                    ? AudioOutputNative.HA_GetDeviceId(index, larger, larger.Length)
                    : AudioOutputNative.HA_GetDeviceName(index, larger, larger.Length);
                return length < 0 ? null : new string(larger, 0, Math.Min(length, larger.Length - 1));
            }

            return new string(buffer, 0, length);
        }
    }
}
