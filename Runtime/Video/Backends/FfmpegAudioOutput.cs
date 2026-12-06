using System;
using System.Threading;
using UnityEngine;

namespace HuliacDev.Video
{
    /// <summary>
    /// FFmpeg 백엔드의 소리를 AudioSource로 내보내는 필터. AudioSource와 같은 오브젝트에 붙어 오디오 스레드에서 네이티브 소리를 꺼냄.
    /// <para>
    /// AudioSource는 무음 클립을 반복 재생해 필터가 계속 불리게 하고, 실제 소리는 이 필터가 채움.
    /// 소리 크기·음소거는 네이티브가 소리 데이터에 곱하므로 AudioSource의 volume·mute와 따로 적용됨.
    /// </para>
    /// </summary>
    [AddComponentMenu("")]
    internal sealed class FfmpegAudioOutput : MonoBehaviour
    {
        private long _framesRead;
        // 오디오 스레드가 읽으므로 volatile. 0이면 무음
        private volatile int _mediaId;

        /// <summary>
        /// 소리를 꺼낼 네이티브 영상 번호. 0이면 무음.
        /// </summary>
        public int MediaId
        {
            get => _mediaId;
            set => _mediaId = value;
        }

        /// <summary>
        /// 지금까지 꺼낸 소리 프레임 수(무음 제외). 테스트·진단용.
        /// </summary>
        public long FramesRead => Interlocked.Read(ref _framesRead);

        /// <summary>
        /// 오브젝트를 껐다 켜면 AudioSource가 멈춘 채로 남아 필터가 불리지 않으므로 다시 재생함. 영상이 연결된 뒤(MediaId)에만.
        /// </summary>
        private void OnEnable()
        {
            if (_mediaId > 0 && TryGetComponent(out AudioSource source) && source.clip && !source.isPlaying)
            {
                source.Play();
            }
        }

        /// <summary>
        /// 오디오 스레드: 재생 시계에 맞는 소리로 버퍼를 채움.
        /// </summary>
        private void OnAudioFilterRead(float[] data, int channels)
        {
            int id = _mediaId;
            if (id <= 0 || channels <= 0)
            {
                Array.Clear(data, 0, data.Length);
                return;
            }

            int read = FfmpegNative.HV_ReadAudio(id, data, data.Length / channels, channels);
            if (read > 0) Interlocked.Add(ref _framesRead, read);
        }
    }
}
