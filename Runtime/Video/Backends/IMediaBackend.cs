using System;
using UnityEngine;

namespace HuliacDev.Video
{
    /// <summary>
    /// 백엔드가 재생기에 알리는 일. 재생기만 구현하며, 대리자 대신 인터페이스로 받아 열 때마다 할당하지 않음.
    /// </summary>
    internal interface IMediaBackendListener
    {
        /// <summary>
        /// 열기가 끝나 재생할 수 있게 됨.
        /// </summary>
        void OnBackendPrepared(IMediaBackend source);

        /// <summary>
        /// 반복하지 않는 영상이 끝까지 재생됨.
        /// </summary>
        void OnBackendFinished(IMediaBackend source);

        /// <summary>
        /// 반복 영상이 처음으로 돌아감.
        /// </summary>
        void OnBackendLooped(IMediaBackend source);

        /// <summary>
        /// 열기·디코딩 중 오류가 남.
        /// </summary>
        void OnBackendError(IMediaBackend source, string message);
    }

    /// <summary>
    /// 영상 하나를 열어 디코딩하는 백엔드. MediaPlayer 안에서만 씀.
    /// </summary>
    internal interface IMediaBackend : IDisposable
    {
        MediaBackendKind Kind { get; }

        /// <summary>
        /// 열린 영상을 하드웨어 디코딩(D3D11VA)으로 풀고 있음. 열기 전이거나 알 수 없으면 false.
        /// </summary>
        bool IsHardwareDecoding { get; }

        bool IsPrepared { get; }

        bool IsPlaying { get; }

        /// <summary>
        /// 탐색을 요청했고 아직 그 그림이 올라오지 않음.
        /// </summary>
        bool IsSeeking { get; }

        MediaInfo Info { get; }

        /// <summary>
        /// 지금 보이는 그림의 텍스처. 첫 그림이 올라오기 전에는 null이어야 함(빈 텍스처를 내주면 출력 컴포넌트가 검은 그림을 보임).
        /// </summary>
        Texture Texture { get; }

        MediaTextureLayout TextureLayout { get; }

        /// <summary>
        /// Texture에 올라와 있는 그림의 프레임 번호. 첫 그림이 올라오기 전에는 -1.
        /// </summary>
        long TextureFrame { get; }

        /// <summary>
        /// 경로의 파일을 열기 시작함. 끝나면 리스너의 OnBackendPrepared 나 OnBackendError 가 불림.
        /// </summary>
        void Open(string path, MediaOpenOptions options);

        void Play();

        void Pause();

        void SeekToFrame(long frame);

        /// <summary>
        /// 끝나지 않은 탐색을 기다리지 않기로 하고 IsSeeking을 풂. 재생기가 탐색 시간 초과 때 부름.
        /// </summary>
        void CancelSeek();

        void SetLooping(bool loop);

        void SetPlaybackRate(float rate);

        void SetVolume(float volume);

        void SetMuted(bool muted);

        /// <summary>
        /// 소리를 deviceId 출력 장치로 보냄(AudioOutputRouter). null이면 Unity 기본 출력으로 냄. 열기 전·후 언제든 부를 수 있고,
        /// 소리가 아직 없으면(첫 그림 전) 소리를 내기 시작할 때 적용함. AudioSource로 소리를 내지 않으면(Unity VideoPlayer의 Direct 출력) 무시함.
        /// </summary>
        void SetAudioDevice(string deviceId);

        /// <summary>
        /// 매 프레임 재생기의 Update에서 불림.
        /// </summary>
        void Update();
    }
}
