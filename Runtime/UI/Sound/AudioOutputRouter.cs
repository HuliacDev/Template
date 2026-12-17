using System;
using System.Threading;
using UnityEngine;

namespace HuliacDev.UI
{
    /// <summary>
    /// 같은 오브젝트의 AudioSource 소리를 Unity 기본 출력 대신 고른 출력 장치로 보내는 필터. SoundManager가 카테고리마다 붙임.
    /// <para>
    /// 오디오 스레드(OnAudioFilterRead)에서 받은 소리를 HuliacAudio.dll 출력에 넣고, Unity 쪽 소리는 무음으로 바꿔 기본 장치에서는 나오지 않게 함.
    /// 장치는 네이티브가 열며, 없거나 뽑히면 다시 꽂힐 때까지 무음으로 기다림. 거치는 버퍼 때문에 기본 출력보다 수십 ms 늦게 들림.
    /// </para>
    /// </summary>
    [AddComponentMenu("")]
    internal sealed class AudioOutputRouter : MonoBehaviour
    {
        private string _deviceId;
        private long _framesWritten;
        // 오디오 스레드가 읽으므로 volatile. 0이면 출력이 없어(다시 여는 중) 버림
        private volatile int _handle;
        private volatile bool _isRouting;

        /// <summary>보내는 장치 ID. 비어 있으면 Windows 기본 장치.</summary>
        public string DeviceId => _deviceId;

        /// <summary>지금까지 장치 출력에 넣은 프레임 수. 테스트·진단용.</summary>
        public long FramesWritten => Interlocked.Read(ref _framesWritten);

        /// <summary>아직 장치로 보내지 않고 쌓여 있는 프레임 수. 출력이 없으면 -1. 테스트·진단용.</summary>
        public int BufferedFrames
        {
            get
            {
                int handle = _handle;
                return handle > 0 ? AudioOutputNative.HA_GetBufferedFrames(handle) : -1;
            }
        }

        /// <summary>Route가 성공해 이 AudioSource 소리를 기본 출력 대신 장치 출력으로 보내고 있는지(장치가 아직 없어도 true).</summary>
        public bool IsRouting => _isRouting;

        /// <summary>장치로 내보내는 중인지(장치를 열었음). 장치를 여는 중이거나 없으면 false.</summary>
        public bool IsRunning
        {
            get
            {
                int handle = _handle;
                return handle > 0 && AudioOutputNative.HA_GetOutputState(handle) == AudioOutputNative.StateRunning;
            }
        }

        /// <summary>
        /// deviceId 장치(비어 있으면 Windows 기본 장치)로 보내기 시작함. 이 뒤로 이 AudioSource 소리는 기본 출력에서 나오지 않음.
        /// HuliacAudio.dll을 쓸 수 없거나 출력을 만들 수 없으면(출력 수 한도, 쓸 수 없는 Unity 출력 형식) false를 돌려주고 보내지 않음.
        /// </summary>
        public bool Route(string deviceId)
        {
            if (!AudioOutputNative.IsAvailable) return false;

            _deviceId = deviceId ?? string.Empty;
            if (!_isRouting)
            {
                AudioSettings.OnAudioConfigurationChanged += OnAudioConfigurationChanged;
            }

            _isRouting = true;
            if (Reopen()) return true;

            AudioSettings.OnAudioConfigurationChanged -= OnAudioConfigurationChanged;
            _isRouting = false;
            return false;
        }

        /// <summary>
        /// target 오브젝트의 소리를 deviceId 장치로 보내도록 router를 맞추고, 쓸 필터를 돌려줌. 같은 장치로 이미 보내고 있으면 그대로 둠.
        /// deviceId가 null이거나 출력을 만들 수 없으면 router를 떼고 null을 돌려줌(소리는 Unity 기본 출력으로 남).
        /// 필터는 소리를 채우는 다른 필터보다 뒤에 있어야 하므로, 그 필터를 붙인 뒤에 부름.
        /// </summary>
        public static AudioOutputRouter Apply(AudioOutputRouter router, GameObject target, string deviceId)
        {
            if (deviceId != null)
            {
                if (router && router._isRouting && string.Equals(router._deviceId, deviceId, StringComparison.OrdinalIgnoreCase)) return router;

                if (!router) router = target.AddComponent<AudioOutputRouter>();
                if (router.Route(deviceId)) return router;
            }

            Remove(router);
            return null;
        }

        /// <summary>
        /// 보내기를 멈추고 필터를 지움. Destroy는 프레임 끝에 일어나고 한 번도 켜진 적 없는 오브젝트에서는 OnDestroy가 불리지 않으므로,
        /// 먼저 멈춰 네이티브 출력을 닫고 같은 프레임에 붙인 새 필터나 기본 출력으로 소리가 바로 가게 함.
        /// 켜진 적 없는 오브젝트와 함께 이미 파괴된 필터(OnDestroy가 불리지 않음)도 출력을 닫음.
        /// </summary>
        public static void Remove(AudioOutputRouter router)
        {
            if (ReferenceEquals(router, null)) return;

            router.Stop();
            if (router) Destroy(router);
        }

        /// <summary>
        /// 출력을 닫음. 파괴될 때 불림.
        /// </summary>
        private void OnDestroy()
        {
            Stop();
        }

        /// <summary>
        /// 보내기를 멈추고 출력을 닫음. 이 뒤로 소리는 그대로 통과함(Unity 기본 출력).
        /// </summary>
        private void Stop()
        {
            if (_isRouting)
            {
                AudioSettings.OnAudioConfigurationChanged -= OnAudioConfigurationChanged;
            }

            _isRouting = false;
            Close();
        }

        /// <summary>
        /// Unity 출력 설정(표본율·스피커 구성)이 바뀌면(기본 장치를 바꾼 경우 등) 새 형식으로 다시 엶.
        /// </summary>
        private void OnAudioConfigurationChanged(bool deviceWasChanged)
        {
            if (_isRouting) Reopen();
        }

        /// <summary>
        /// 지금 Unity 출력 형식으로 장치 출력을 다시 엶. 출력을 만들었으면 true(장치가 아직 없어도 연결될 때까지 기다리는 출력이면 true).
        /// </summary>
        private bool Reopen()
        {
            Close();

            int sampleRate = AudioSettings.outputSampleRate;
            AudioSettings.GetDSPBufferSize(out int bufferLength, out int _);
            int channels = SpeakerChannels(AudioSettings.speakerMode);
            if (sampleRate <= 0 || bufferLength <= 0) return false;

            _handle = AudioOutputNative.HA_OpenOutput(string.IsNullOrEmpty(_deviceId) ? null : _deviceId, sampleRate, channels, bufferLength);
            return _handle > 0;
        }

        /// <summary>
        /// 장치 출력을 닫음. 오디오 스레드가 넣는 중이면 네이티브가 끝날 때까지 기다림.
        /// </summary>
        private void Close()
        {
            int handle = _handle;
            _handle = 0;
            if (handle > 0) AudioOutputNative.HA_CloseOutput(handle);
        }

        /// <summary>
        /// 오디오 스레드: 소리를 장치 출력에 넣고 Unity 쪽은 무음으로 바꿈. 출력을 다시 여는 중에도 기본 장치로 새지 않게 무음으로 둠.
        /// </summary>
        private void OnAudioFilterRead(float[] data, int channels)
        {
            if (!_isRouting) return;

            int handle = _handle;
            if (handle > 0 && channels > 0)
            {
                int written = AudioOutputNative.HA_Write(handle, data, data.Length / channels, channels);
                if (written > 0) Interlocked.Add(ref _framesWritten, written);
            }

            Array.Clear(data, 0, data.Length);
        }

        /// <summary>
        /// Unity 스피커 구성의 채널 수. OnAudioFilterRead가 받는 채널 수와 같음.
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
    }
}
