using UnityEngine;

namespace HuliacDev.Tests
{
    /// <summary>
    /// 같은 오브젝트의 AudioSource와 앞 필터를 거친 소리의 가장 큰 값을 재는 시험용 필터. 소리가 어느 소스로 얼마나 크게 나는지 확인하는 데 씀.
    /// </summary>
    internal sealed class AudioLevelProbe : MonoBehaviour
    {
        private volatile float _peak;
        private volatile int _blocks;

        /// <summary>지금까지 지나간 소리의 가장 큰 절댓값.</summary>
        public float Peak => _peak;

        /// <summary>지금까지 받은 오디오 블록 수.</summary>
        public int Blocks => _blocks;

        /// <summary>
        /// 오디오 스레드: 블록의 가장 큰 절댓값을 기록함.
        /// </summary>
        private void OnAudioFilterRead(float[] data, int channels)
        {
            float peak = _peak;
            for (int i = 0; i < data.Length; i++)
            {
                float value = Mathf.Abs(data[i]);
                if (value > peak) peak = value;
            }

            _peak = peak;
            _blocks++;
        }
    }
}
