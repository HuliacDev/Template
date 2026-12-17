using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace HuliacDev.UI
{
    /// <summary>
    /// 출력 장치 하나로 짧은 시험음을 내 어느 스피커인지 확인하게 함. 옵션 패널 Sound 서브 탭의 Test 버튼이 씀.
    /// Unity 오디오를 거치지 않고 HuliacAudio.dll로 바로 내므로 SoundManager 설정·볼륨과 상관없이 같은 크기로 들림.
    /// </summary>
    internal static class AudioOutputTestTone
    {
        private const int SampleRate = 48000;
        private const int Channels = 2;
        private const int ChunkFrames = 1200;
        // 버퍼에 이만큼 쌓여 있으면 다음 프레임까지 넣지 않음(시험음이 건너뛰지 않게)
        private const int MaxBufferedFrames = 4800;
        private const float ToneSeconds = 0.6f;
        private const float FadeSeconds = 0.01f;
        private const float Frequency = 880f;
        private const float Amplitude = 0.2f;
        private const float ConnectTimeoutSeconds = 3f;
        private const float DrainTimeoutSeconds = 2f;
        // 소리를 넣는 데 쓰는 최대 시간. 장치가 받아 가지 않으면(장치 버퍼가 아주 큰 경우 등) 이 시간 뒤 실패로 끝냄
        private const float WriteTimeoutSeconds = ToneSeconds + 2f;
        // 버퍼를 다 보낸 뒤 장치 버퍼가 비기를 기다리는 시간
        private const int TailMilliseconds = 100;

        /// <summary>
        /// deviceId 장치(비어 있으면 Windows 기본 장치)로 시험음을 내고, 끝까지 냈으면 true를 돌려줌.
        /// 장치가 없어 시간 안에 열리지 않거나 HuliacAudio.dll을 쓸 수 없으면 false.
        /// </summary>
        public static async UniTask<bool> PlayAsync(string deviceId, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!AudioOutputNative.IsAvailable) return false;

            int handle = AudioOutputNative.HA_OpenOutput(string.IsNullOrEmpty(deviceId) ? null : deviceId, SampleRate, Channels, ChunkFrames);
            if (handle <= 0) return false;

            try
            {
                float start = Time.realtimeSinceStartup;
                while (AudioOutputNative.HA_GetOutputState(handle) != AudioOutputNative.StateRunning)
                {
                    if (Time.realtimeSinceStartup - start > ConnectTimeoutSeconds) return false;
                    await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
                }

                float[] chunk = new float[ChunkFrames * Channels];
                int totalFrames = (int)(SampleRate * ToneSeconds);
                int written = 0;
                start = Time.realtimeSinceStartup;
                while (written < totalFrames)
                {
                    if (AudioOutputNative.HA_GetBufferedFrames(handle) >= MaxBufferedFrames)
                    {
                        if (Time.realtimeSinceStartup - start > WriteTimeoutSeconds) return false;
                        // 도중에 장치가 빠지면 버퍼가 줄지 않으므로 기다리지 않고 실패로 끝냄.
                        if (AudioOutputNative.HA_GetOutputState(handle) != AudioOutputNative.StateRunning) return false;
                        await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
                        continue;
                    }

                    int frames = Math.Min(ChunkFrames, totalFrames - written);
                    FillTone(chunk, written, frames, totalFrames);
                    AudioOutputNative.HA_Write(handle, chunk, frames, Channels);
                    written += frames;
                }

                start = Time.realtimeSinceStartup;
                while (AudioOutputNative.HA_GetBufferedFrames(handle) > 0 && Time.realtimeSinceStartup - start < DrainTimeoutSeconds)
                {
                    if (AudioOutputNative.HA_GetOutputState(handle) != AudioOutputNative.StateRunning) return false;
                    await UniTask.Yield(PlayerLoopTiming.Update, cancellationToken);
                }

                await UniTask.Delay(TailMilliseconds, true, PlayerLoopTiming.Update, cancellationToken);
                return true;
            }
            finally
            {
                AudioOutputNative.HA_CloseOutput(handle);
            }
        }

        /// <summary>
        /// 시험음의 firstFrame부터 frames만큼을 chunk에 채움. 앞뒤를 짧게 키우고 줄여 딸깍 소리가 나지 않게 함.
        /// </summary>
        private static void FillTone(float[] chunk, int firstFrame, int frames, int totalFrames)
        {
            float fadeFrames = SampleRate * FadeSeconds;
            for (int i = 0; i < frames; i++)
            {
                int frame = firstFrame + i;
                float envelope = Mathf.Min(1f, Mathf.Min(frame, totalFrames - 1 - frame) / fadeFrames);
                float value = Amplitude * envelope * Mathf.Sin(2f * Mathf.PI * Frequency * frame / SampleRate);
                for (int c = 0; c < Channels; c++) chunk[i * Channels + c] = value;
            }
        }
    }
}
