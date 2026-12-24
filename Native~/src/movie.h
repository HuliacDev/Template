// 영상 하나: 작업 스레드에서 열고 디코딩해 프레임 큐를 채우고, 렌더 스레드에서 평면 텍스처로 올린다.
// 소리는 작업 스레드가 링 버퍼에 채우고 Unity 오디오 스레드가 재생 시계에 맞춰 꺼낸다.
#pragma once
#include <atomic>
#include <condition_variable>
#include <cstdint>
#include <deque>
#include <memory>
#include <mutex>
#include <string>
#include <thread>
#include <vector>

#include <d3d11.h>

#include "hap.h"
#include "hv_api.h"

struct AVBufferRef;
struct AVCodec;
struct AVFormatContext;
struct AVCodecContext;
struct AVFrame;
struct AVPacket;
struct SwrContext;

namespace hv
{
    // 디코딩한 프레임 한 장. 풀에서 꺼내 다시 쓴다.
    // FFmpeg 디코더가 내놓은 그림(CPU 평면 또는 하드웨어 디코딩의 GPU 표면)은 복사하지 않고 참조(source)로 붙잡고, 풀로 돌아갈 때 놓는다.
    // HAP 처럼 직접 푼 그림은 planes 에 둔다.
    struct DecodedFrame
    {
        DecodedFrame() = default;
        ~DecodedFrame();
        DecodedFrame(const DecodedFrame&) = delete;
        DecodedFrame& operator=(const DecodedFrame&) = delete;

        std::vector<uint8_t> planes[4];
        AVFrame* source = nullptr;
        int64_t index = -1;
        int32_t pitch[4] = {};
        int32_t rows[4] = {};
    };

    // 평면 하나의 텍스처 형식과 크기.
    struct PlaneDesc
    {
        DXGI_FORMAT format = DXGI_FORMAT_UNKNOWN;
        int32_t width = 0;
        int32_t height = 0;
        int32_t bytesPerPixel = 0;
    };

    // 모든 영상이 함께 쓰는 하드웨어 디코딩 장치 문맥을 놓는다(그래픽 장치가 사라질 때·플러그인을 내릴 때).
    void ReleaseSharedHardware();

    class Movie
    {
    public:
        // device 는 Unity 의 D3D11 장치(하드웨어 디코딩용, 없으면 nullptr). 영상이 닫힐 때까지 참조를 쥔다.
        Movie(std::string path, int32_t flags, int32_t audioSampleRate, int32_t audioChannels, ID3D11Device* device);
        ~Movie();

        Movie(const Movie&) = delete;
        Movie& operator=(const Movie&) = delete;

        void Start();
        void Stop();
        // Stop 뒤에 부른다: 디코더·파일과 쌓인 프레임을 놓는다(텍스처는 남김). 렌더 스레드가 소멸자에서 오래 멈추지 않게 닫는 쪽에서 미리 부른다.
        void ReleaseDecoder();
        int32_t State() const { return _state.load(); }
        bool GetInfo(HvInfo& info);
        void GetStatus(HvStatus& status);
        std::string Error();
        void RequestFrame(int64_t frame);
        int64_t PresentedFrame() const { return _presented.load(); }
        int32_t GetPlaneViews(void** views, int32_t viewCount);

        // 렌더 스레드: 요청한 프레임에 맞는 그림을 평면 텍스처로 올린다.
        void RenderUpdate(ID3D11Device* device);
        // 렌더 스레드: 텍스처를 놓는다(장치가 사라질 때).
        void ReleaseTextures();

        // 메인 스레드: 재생 시계와 소리 크기.
        void SetClock(double time, double rate, double latency);
        void SetAudioGain(float gain);
        // 메인 스레드: 반복 재생. 켜면 파일 끝에서 처음으로 되감아 이어서 디코딩한다(번호·시각은 반복마다 이어서 셈).
        void SetLoop(bool loop);
        // 오디오 스레드: 시계에 맞는 소리를 꺼낸다.
        int32_t ReadAudio(float* buffer, int32_t frames, int32_t channels);

    private:
        void Run();
        bool OpenFile();
        bool OpenVideoDecoder(bool hardware);
        bool AttachHardware(const AVCodec* decoder);
        bool FallBackToSoftware();
        bool DescribeHardwarePlanes();
        bool DescribePlanes();
        void DecodeLoop();
        void Seek(int64_t frame);
        bool ReceiveFrames();
        bool DecodeVideoPacket(AVPacket* packet);
        bool DescribeHap(const AVPacket* packet);
        bool DecodeHapPacket(const AVPacket* packet);
        // 요청한 그림이 올리지 않고 큐에서 뺀 것인지(_mutex를 잡고 부름)
        bool IsDropped(int64_t frame, int64_t presented) const;
        void EnqueueFrame(std::unique_ptr<DecodedFrame> frame);
        bool FinishVideo();
        bool RewindForLoop(bool flushVideo);
        int64_t LoopBase(int64_t frame) const; // 이어서 센 번호가 속한 반복의 첫 번호
        bool LocalIndex(int64_t local, int64_t& index); // 파일 안 번호를 이어서 센 번호로. 반복 중 끝 뒤 프레임이면 false
        bool OpenAudio();
        void DecodeAudioPacket(AVPacket* packet);
        void ReceiveAudioFrames();
        void ConvertAudio(const AVFrame* frame);
        void DrainAudio();
        void WriteAudio(const float* samples, int32_t frames, double time);
        void ClearAudio();
        void ClearPendingVideo();
        bool NeedAudio() const;
        void PushFrame(const AVFrame* frame, int64_t index);
        std::unique_ptr<DecodedFrame> TakeFromPool();
        void ReturnToPool(std::unique_ptr<DecodedFrame> frame);
        void Recycle(std::unique_ptr<DecodedFrame> frame); // _mutex 를 잡고 부름: 붙잡은 그림을 놓고 풀에 넣음
        void Fail(const std::string& message);
        bool EnsureTextures(ID3D11Device* device);
        void CloseFile();
        void UpdateSettled(int64_t requested);
        int64_t MapRequest(int64_t frame) const; // _mutex 를 잡고 부름
        static int InterruptCallback(void* opaque);

        static constexpr size_t QueueCapacity = 6;
        static constexpr int32_t MaxPendingRewinds = 8; // 디코더를 비우지 않고 되감은 뒤 새 반복 그림을 기다리는 최대 횟수(넘으면 비우고 확인)
        // 영상 큐가 차도 소리가 모자라면 패킷을 더 읽고, 그동안 나온 비디오 패킷은 이만큼까지 쌓아 둔다.
        // 개수와 바이트 중 먼저 닿는 쪽까지(소리 트랙이 영상보다 짧으면 끝까지 이만큼 쌓여 있으므로 프레임이 큰 코덱의 메모리를 막음).
        static constexpr size_t MaxPendingVideo = 240;
        static constexpr size_t MaxPendingBytes = 64u * 1024u * 1024u;

        std::string _path;
        std::string _error;
        std::thread _thread;
        std::mutex _mutex;
        std::condition_variable _wake;
        std::deque<std::unique_ptr<DecodedFrame>> _queue;
        std::vector<std::unique_ptr<DecodedFrame>> _pool;
        std::unique_ptr<DecodedFrame> _hapCandidate; // 작업 스레드: HAP 탐색 뒤 목표 앞에서 마지막으로 푼 프레임
        hap::Layout _hap;                            // HAP 텍스처 구성(READY 전에 정함)
        AVFormatContext* _format = nullptr;
        AVCodecContext* _codec = nullptr;
        AVBufferRef* _hwDevice = nullptr; // 하드웨어 디코딩 장치 문맥(모든 영상이 함께 쓰는 것의 참조)
        ID3D11Device* _device = nullptr;  // Unity 의 D3D11 장치(참조를 쥠)
        AVFrame* _frame = nullptr;
        AVFrame* _candidate = nullptr; // 작업 스레드: 탐색 뒤 목표 앞에서 마지막으로 디코딩한 프레임
        AVPacket* _packet = nullptr;
        AVCodecContext* _audioCodec = nullptr;
        AVFrame* _audioFrame = nullptr;
        SwrContext* _swr = nullptr;
        std::deque<AVPacket*> _pendingVideo; // 작업 스레드: 아직 디코더에 보내지 않은 비디오 패킷
        size_t _pendingBytes = 0;            // 작업 스레드: _pendingVideo 의 패킷 크기 합
        std::vector<float> _convert;         // 작업 스레드: 변환한 소리
        std::mutex _audioMutex;              // 아래 링 버퍼와 시계(오디오 스레드가 짧게 잡음)
        std::vector<float> _ring;            // 섞어 넣은 float 소리(_audioChannels 채널)
        double _ringTime = 0;                // 링의 읽을 위치에 있는 소리의 시각(초)
        double _clockTime = 0;               // 마지막으로 받은 재생 시계(초)
        double _clockRate = 0;
        double _clockLatency = 0;
        int64_t _clockStamp = 0;             // 시계를 받은 때(steady_clock 나노초)
        size_t _ringRead = 0;                // 읽을 위치(프레임)
        std::atomic<size_t> _ringCount{0};   // 쌓인 프레임 수(쓰기·읽기는 _audioMutex, 작업 스레드의 대기 판단은 잠금 없이 읽음)
        float _gain = 1.0f;
        ID3D11Texture2D* _textures[4] = {};
        ID3D11ShaderResourceView* _views[4] = {};
        HvInfo _info = {};
        PlaneDesc _planes[4] = {};
        double _timeBase = 0;
        int64_t _startPts = 0;
        int64_t _seekTarget = -1;   // 작업 스레드가 처리할 탐색. -1 이면 없음
        int64_t _skipUntil = 0;     // 탐색 뒤 이 번호 앞의 프레임은 버림
        int64_t _decodedUntil = -1; // 마지막으로 큐에 넣은 프레임
        int64_t _firstIndex = 0;    // 영상의 첫 프레임 번호(READY 전에 정함)
        int64_t _holeFrom = 0;      // 탐색으로 앞 프레임을 찾지 못한 구간 [_holeFrom, _holeTo)(_mutex)
        int64_t _holeTo = 0;
        int64_t _droppedFrom = -1;  // 올리지 않고 큐에서 뺀 그림의 번호 범위 [_droppedFrom, _droppedTo]. 없으면 -1(_mutex)
        int64_t _droppedTo = -1;
        int64_t _candidateIndex = 0; // 작업 스레드: _candidate 의 번호
        int64_t _lastIndex = -1;    // 작업 스레드: 마지막으로 디코딩한 번호(시각 없는 프레임용)
        int64_t _backoffTarget = -1; // 작업 스레드: _seekBackoff 를 센 탐색 목표
        int64_t _loopCount = 0;     // 작업 스레드: 지금 디코딩하는 반복 회차(프레임 번호에 더함)
        int64_t _lastLocal = INT64_MIN; // 작업 스레드: 마지막 프레임의 파일 안 번호(되감은 뒤 번호가 줄면 다음 반복으로 셈. INT64_MIN 이면 없음)
        int64_t _audioLoopCount = 0; // 작업 스레드: 소리의 반복 회차(되감은 뒤 소리 시각이 처음으로 되돌아갈 때 올림)
        double _audioTimeBase = 0;
        double _startSeconds = 0;     // 비디오 첫 시각(초). 소리 시각도 이것을 0으로 센다
        double _audioSkipUntil = 0;   // 작업 스레드: 탐색 뒤 이 시각 앞의 소리는 버림
        double _lastAudioTime = -1;   // 작업 스레드: 마지막으로 변환한 소리의 파일 안 시각(반복 회차 세기용, 음수면 없음)
        int64_t _swrInLayoutHash = 0; // 작업 스레드: 변환기를 만든 입력 형식(채널 수·형식·샘플레이트)
        std::atomic<int64_t> _requested{0};
        std::atomic<int64_t> _presented{-1};
        std::atomic<int64_t> _settled{-1};
        std::atomic<int32_t> _endOfStream{0};
        std::atomic<int32_t> _state{HV_STATE_OPENING};
        std::atomic<bool> _running{false};
        std::atomic<bool> _loop{false};
        std::atomic<bool> _clockRunning{false}; // 마지막으로 받은 재생 시계가 가고 있음(소리를 내는 중일 수 있음)
        int32_t _videoStream = -1;
        int32_t _audioStream = -1;
        int32_t _audioSampleRate = 0;
        int32_t _audioChannels = 0;
        int32_t _flags = 0;         // HvOpenFlags
        int32_t _pixelFormat = -1;
        DXGI_FORMAT _hwFormat = DXGI_FORMAT_UNKNOWN; // 하드웨어 디코딩: 표면을 복사해 둘 텍스처 형식(NV12·P010, READY 전에 정함)
        int _hwSwFormat = -1; // 하드웨어 디코딩: 첫 그림의 표면 픽셀 형식(AVPixelFormat). 재생 중 바뀌면 오류로 끝냄
        int32_t _seekBackoff = 0;   // 작업 스레드: 목표 앞에서 다시 탐색한 횟수
        int32_t _pendingRewinds = 0; // 작업 스레드: 디코더를 비우지 않고 되감았지만 새 반복의 그림이 아직 나오지 않은 횟수
        bool _endOfFile = false;     // 비디오를 끝까지 디코딩함(_mutex)
        bool _demuxEof = false;      // 작업 스레드: 파일을 끝까지 읽음
        bool _videoDrained = false;  // 작업 스레드: 영상 디코더에 끝(null 패킷)을 보냄. 이어서 넣으려면 비워야 함
        bool _audioDrained = false;  // 작업 스레드: 소리 디코더에 끝(null 패킷)을 보냄. 다시 받으려면 비워야 함
        bool _audioDrainPending = false; // 작업 스레드: 영상은 끝났고, 마지막 그림이 큐에서 빠지면 소리 디코더를 비움
        bool _audioRewound = false;  // 작업 스레드: 되감은 뒤 새 반복의 소리를 아직 받지 못함
        bool _freshSeek = false;    // 탐색한 뒤 첫 그림이 아직 올라오지 않음(_mutex)
        bool _seekLanding = false;  // 작업 스레드: 탐색 뒤 목표 이상의 첫 프레임을 아직 못 받음
        bool _texturesFailed = false;
        bool _isHap = false;        // FFmpeg 디코더 없이 패킷을 직접 풀어 블록 압축 텍스처로 올림
        bool _hardware = false;     // 작업 스레드: 지금 디코더가 하드웨어 디코딩으로 열림
        std::atomic<bool> _hardwareRejected{false}; // 디코더가 이 영상을 하드웨어로 풀 수 없다고 함(디코더 스레드가 세움)
    };
}
