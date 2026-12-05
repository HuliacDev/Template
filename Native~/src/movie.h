// 영상 하나: 작업 스레드에서 열고 디코딩해 프레임 큐를 채우고, 렌더 스레드에서 평면 텍스처로 올린다.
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

#include "hv_api.h"

struct AVFormatContext;
struct AVCodecContext;
struct AVFrame;
struct AVPacket;

namespace hv
{
    // 디코딩한 프레임 한 장의 평면 데이터(CPU). 풀에서 꺼내 다시 쓴다.
    struct DecodedFrame
    {
        std::vector<uint8_t> planes[4];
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

    class Movie
    {
    public:
        Movie(std::string path, int32_t flags);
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

    private:
        void Run();
        bool OpenFile();
        bool DescribePlanes();
        void DecodeLoop();
        void Seek(int64_t frame);
        bool ReceiveFrames();
        void PushFrame(const AVFrame* frame, int64_t index);
        std::unique_ptr<DecodedFrame> TakeFromPool();
        void ReturnToPool(std::unique_ptr<DecodedFrame> frame);
        void Fail(const std::string& message);
        bool EnsureTextures(ID3D11Device* device);
        void CloseFile();
        void UpdateSettled(int64_t requested);
        int64_t MapRequest(int64_t frame) const; // _mutex 를 잡고 부름
        static int InterruptCallback(void* opaque);

        static constexpr size_t QueueCapacity = 6;

        std::string _path;
        std::string _error;
        std::thread _thread;
        std::mutex _mutex;
        std::condition_variable _wake;
        std::deque<std::unique_ptr<DecodedFrame>> _queue;
        std::vector<std::unique_ptr<DecodedFrame>> _pool;
        AVFormatContext* _format = nullptr;
        AVCodecContext* _codec = nullptr;
        AVFrame* _frame = nullptr;
        AVFrame* _candidate = nullptr; // 작업 스레드: 탐색 뒤 목표 앞에서 마지막으로 디코딩한 프레임
        AVPacket* _packet = nullptr;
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
        int64_t _candidateIndex = 0; // 작업 스레드: _candidate 의 번호
        int64_t _lastIndex = -1;    // 작업 스레드: 마지막으로 디코딩한 번호(시각 없는 프레임용)
        int64_t _backoffTarget = -1; // 작업 스레드: _seekBackoff 를 센 탐색 목표
        std::atomic<int64_t> _requested{0};
        std::atomic<int64_t> _presented{-1};
        std::atomic<int64_t> _settled{-1};
        std::atomic<int32_t> _endOfStream{0};
        std::atomic<int32_t> _state{HV_STATE_OPENING};
        std::atomic<bool> _running{false};
        int32_t _videoStream = -1;
        [[maybe_unused]] int32_t _flags = 0; // 하드웨어 디코딩 켜기 등 열기 옵션(아직 없음)
        int32_t _pixelFormat = -1;
        int32_t _seekBackoff = 0;   // 작업 스레드: 목표 앞에서 다시 탐색한 횟수
        bool _endOfFile = false;
        bool _freshSeek = false;    // 탐색한 뒤 첫 그림이 아직 올라오지 않음(_mutex)
        bool _seekLanding = false;  // 작업 스레드: 탐색 뒤 목표 이상의 첫 프레임을 아직 못 받음
        bool _texturesFailed = false;
    };
}
