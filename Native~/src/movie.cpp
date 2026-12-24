#include "movie.h"

#include <algorithm>
#include <chrono>
#include <cmath>
#include <cstdio>
#include <cstring>

#include <d3d10.h>

extern "C"
{
#include <libavcodec/avcodec.h>
#include <libavformat/avformat.h>
#include <libavutil/channel_layout.h>
#include <libavutil/dict.h>
#include <libavutil/hwcontext.h>
#include <libavutil/hwcontext_d3d11va.h>
#include <libavutil/pixdesc.h>
#include <libswresample/swresample.h>
}

namespace hv
{
    namespace
    {
        // 디코더 위치보다 이만큼(초) 넘게 앞으로 건너뛰면 이어서 디코딩하지 않고 탐색한다.
        constexpr double ForwardSeekSeconds = 1.0;
        // HAP 은 모든 프레임이 키프레임이라 탐색하면 한 장만 풀면 된다. 소리가 나오는 중이 아니면 이보다(프레임) 멀 때 사이 프레임을 풀지 않고 탐색한다.
        constexpr int64_t HapForwardSeekFrames = 3;
        // 탐색한 키프레임이 목표보다 뒤에 떨어지면 이만큼(초)씩 앞에서 다시 탐색한다(최대 횟수).
        constexpr double SeekBackoffSeconds = 1.0;
        constexpr int32_t MaxSeekBackoff = 3;
        // 소리가 이만큼(초)보다 적게 쌓여 있으면 영상 큐가 차 있어도 패킷을 더 읽는다. 링은 AudioRingSeconds 만큼 담는다.
        constexpr double AudioTargetSeconds = 1.0;
        constexpr double AudioRingSeconds = 4.0;
        constexpr int32_t MaxAudioChannels = 8;
        // 재생 시계와 소리가 이만큼(초) 넘게 어긋나면 소리를 버리거나 무음을 넣어 맞춘다.
        constexpr double AudioSyncTolerance = 0.045;
        // 이어서 디코딩한 소리의 시각이 이만큼(초) 넘게 튀면 끊긴 것으로 보고 무음을 넣거나 겹친 앞부분을 버린다.
        constexpr double AudioGapSeconds = 0.1;
        // 메인 스레드가 이만큼(초) 넘게 시계를 넘기지 않으면(재생기를 끔, 오류, 긴 멈칫) 멈춘 것으로 본다.
        constexpr double ClockStaleSeconds = 0.5;

        int64_t NowNanoseconds()
        {
            return std::chrono::duration_cast<std::chrono::nanoseconds>(std::chrono::steady_clock::now().time_since_epoch()).count();
        }

        std::string AvError(int code)
        {
            char buffer[AV_ERROR_MAX_STRING_SIZE] = {};
            av_strerror(code, buffer, sizeof(buffer));
            return buffer;
        }

        // VP8·VP9 알파 WebM 은 FFmpeg 기본 디코더가 알파를 버리므로 libvpx 로, AV1 소프트웨어 디코딩은 dav1d 로 연다.
        // 하드웨어 디코딩이면 AV1 은 FFmpeg 의 av1 디코더(하드웨어 전용)로 연다. 알파 WebM 은 하드웨어로 풀면 알파가 없어지므로 그대로 libvpx.
        const AVCodec* FindDecoder(const AVStream* stream, bool hardware)
        {
            const AVCodecParameters* par = stream->codecpar;
            const AVDictionaryEntry* alpha = av_dict_get(stream->metadata, "alpha_mode", nullptr, 0);
            bool hasAlpha = alpha && std::strcmp(alpha->value, "1") == 0;
            if (par->codec_id == AV_CODEC_ID_VP8 && hasAlpha) return avcodec_find_decoder_by_name("libvpx");
            if (par->codec_id == AV_CODEC_ID_VP9 && hasAlpha) return avcodec_find_decoder_by_name("libvpx-vp9");
            if (par->codec_id == AV_CODEC_ID_AV1) return avcodec_find_decoder_by_name(hardware ? "av1" : "libdav1d");
            return avcodec_find_decoder(par->codec_id);
        }

        // 디코더가 D3D11VA 장치 문맥으로 하드웨어 디코딩을 할 수 있는지.
        bool SupportsD3D11(const AVCodec* decoder)
        {
            for (int i = 0;; i++)
            {
                const AVCodecHWConfig* config = avcodec_get_hw_config(decoder, i);
                if (!config) return false;
                if (config->device_type == AV_HWDEVICE_TYPE_D3D11VA && (config->methods & AV_CODEC_HW_CONFIG_METHOD_HW_DEVICE_CTX) &&
                    config->pix_fmt == AV_PIX_FMT_D3D11)
                    return true;
            }
        }

        // 디코더가 고를 수 있는 형식 가운데 D3D11 표면을 고른다. 없으면(이 영상의 프로파일·크기를 GPU 가 풀지 못함) 알리고 디코딩을 실패시켜
        // 작업 스레드가 소프트웨어 디코더로 다시 열게 한다. opaque 는 Movie 의 _hardwareRejected.
        AVPixelFormat GetHardwareFormat(AVCodecContext* context, const AVPixelFormat* formats)
        {
            for (const AVPixelFormat* format = formats; *format != AV_PIX_FMT_NONE; format++)
            {
                if (*format == AV_PIX_FMT_D3D11) return *format;
            }

            static_cast<std::atomic<bool>*>(context->opaque)->store(true);
            return AV_PIX_FMT_NONE;
        }

        // 하드웨어 디코딩 장치 문맥. Unity 의 D3D11 장치를 넘겨 만들고 모든 영상이 함께 쓴다(디코더끼리 같은 잠금을 씀).
        std::mutex g_hardwareLock;
        AVBufferRef* g_hardwareDevice = nullptr;
        ID3D11Device* g_hardwareDeviceOwner = nullptr; // 비교용(참조는 장치 문맥이 쥠)

        AVBufferRef* AcquireHardwareDevice(ID3D11Device* device)
        {
            std::lock_guard<std::mutex> lock(g_hardwareLock);
            if (g_hardwareDevice && g_hardwareDeviceOwner == device) return av_buffer_ref(g_hardwareDevice);

            av_buffer_unref(&g_hardwareDevice);
            g_hardwareDeviceOwner = nullptr;

            // 디코더(작업 스레드)와 Unity(렌더 스레드)가 같은 장치 문맥을 함께 쓰므로 장치 호출을 서로 막게 한다.
            ID3D10Multithread* multithread = nullptr;
            if (FAILED(device->QueryInterface(__uuidof(ID3D10Multithread), reinterpret_cast<void**>(&multithread))) || !multithread) return nullptr;
            multithread->SetMultithreadProtected(TRUE);
            multithread->Release();

            AVBufferRef* ref = av_hwdevice_ctx_alloc(AV_HWDEVICE_TYPE_D3D11VA);
            if (!ref) return nullptr;

            AVHWDeviceContext* context = reinterpret_cast<AVHWDeviceContext*>(ref->data);
            AVD3D11VADeviceContext* d3d11 = static_cast<AVD3D11VADeviceContext*>(context->hwctx);
            // 장치 문맥이 놓일 때 FFmpeg 가 Release 한다.
            device->AddRef();
            d3d11->device = device;
            if (av_hwdevice_ctx_init(ref) < 0)
            {
                // 장치가 영상 디코딩을 지원하지 않는다(ID3D11VideoDevice 없음).
                av_buffer_unref(&ref);
                return nullptr;
            }

            g_hardwareDevice = ref;
            g_hardwareDeviceOwner = device;
            return av_buffer_ref(g_hardwareDevice);
        }

        int32_t ColorMatrix(const AVFrame* frame)
        {
            switch (frame->colorspace)
            {
            case AVCOL_SPC_BT709:
                return HV_MATRIX_BT709;
            case AVCOL_SPC_BT2020_NCL:
            case AVCOL_SPC_BT2020_CL:
                return HV_MATRIX_BT2020;
            case AVCOL_SPC_SMPTE170M:
            case AVCOL_SPC_BT470BG:
            case AVCOL_SPC_FCC:
                return HV_MATRIX_BT601;
            default:
                return frame->height >= 720 ? HV_MATRIX_BT709 : HV_MATRIX_BT601;
            }
        }

        bool IsFullRange(const AVFrame* frame)
        {
            switch (frame->format)
            {
            case AV_PIX_FMT_YUVJ420P:
            case AV_PIX_FMT_YUVJ422P:
            case AV_PIX_FMT_YUVJ444P:
            case AV_PIX_FMT_YUVJ440P:
            case AV_PIX_FMT_YUVJ411P:
                return true;
            default:
                return frame->color_range == AVCOL_RANGE_JPEG;
            }
        }
    }

    void ReleaseSharedHardware()
    {
        std::lock_guard<std::mutex> lock(g_hardwareLock);
        av_buffer_unref(&g_hardwareDevice);
        g_hardwareDeviceOwner = nullptr;
    }

    DecodedFrame::~DecodedFrame()
    {
        av_frame_free(&source);
    }

    Movie::Movie(std::string path, int32_t flags, int32_t audioSampleRate, int32_t audioChannels, ID3D11Device* device)
        : _path(std::move(path)),
          _device(device),
          _audioSampleRate(audioSampleRate > 0 && audioChannels > 0 ? audioSampleRate : 0),
          _audioChannels(audioSampleRate > 0 && audioChannels > 0 ? std::min(audioChannels, MaxAudioChannels) : 0),
          _flags(flags)
    {
        if (_device) _device->AddRef();
    }

    Movie::~Movie()
    {
        Stop();
        ReleaseTextures();
        CloseFile();
        // 붙잡고 있던 GPU 표면을 장치보다 먼저 놓는다.
        _hapCandidate.reset();
        _queue.clear();
        _pool.clear();
        if (_device) _device->Release();
    }

    void Movie::ReleaseDecoder()
    {
        if (_thread.joinable()) return;

        CloseFile();
        std::lock_guard<std::mutex> lock(_mutex);
        _queue.clear();
        _pool.clear();
    }

    void Movie::Start()
    {
        _running = true;
        _thread = std::thread(&Movie::Run, this);
    }

    void Movie::Stop()
    {
        {
            std::lock_guard<std::mutex> lock(_mutex);
            _running = false;
        }
        _wake.notify_all();
        if (_thread.joinable()) _thread.join();
    }

    bool Movie::GetInfo(HvInfo& info)
    {
        if (_state.load() != HV_STATE_READY) return false;
        info = _info;
        return true;
    }

    void Movie::GetStatus(HvStatus& status)
    {
        status.presentedFrame = _presented.load();
        status.settledFrame = _settled.load();
        status.state = _state.load();
        status.endOfStream = _endOfStream.load();
    }

    std::string Movie::Error()
    {
        std::lock_guard<std::mutex> lock(_mutex);
        return _error;
    }

    void Movie::RequestFrame(int64_t frame)
    {
        if (_state.load() != HV_STATE_READY)
        {
            _requested = frame;
            return;
        }

        bool wake = false;
        {
            std::lock_guard<std::mutex> lock(_mutex);
            // 요청 번호는 탐색 판단과 같은 잠금 안에서 바꾼다(판단 전에 렌더 스레드가 새 번호로 자리 잡음을 내지 않게).
            _requested = frame;
            // 영상의 첫 프레임보다 앞은 첫 프레임으로 본다(첫 번호가 0보다 큰 영상에서 0을 요청해도 탐색을 되풀이하지 않게).
            frame = MapRequest(frame);
            // 탐색 뒤 첫 그림이 올라오기 전에는 올라와 있는 그림이 탐색 전 것이라 기준으로 쓰지 않는다.
            int64_t presented = _freshSeek ? -1 : _presented.load();
            if (_seekTarget >= 0)
            {
                wake = _seekTarget != frame;
                _seekTarget = frame;
            }
            else if (frame != presented)
            {
                int64_t lowest = _queue.empty() ? _decodedUntil + 1 : _queue.front()->index;
                int64_t forwardFrames = static_cast<int64_t>(ForwardSeekSeconds * _info.frameRate);
                // 탐색은 쌓인 소리를 버리므로 소리가 나오는 중에는 이어서 푼다. 앞 탐색의 그림이 올라오기 전에도 이어서 푼다
                // (요청이 계속 앞서 가면 탐색만 되풀이하고 그림이 올라오지 않음).
                if (_isHap && !_freshSeek && (_audioStream < 0 || !_clockRunning.load())) forwardFrames = std::min(forwardFrames, HapForwardSeekFrames);
                int64_t forwardLimit = _decodedUntil + forwardFrames;
                // 요청이 큐·앞으로 디코딩할 범위보다 앞이면 탐색한다. 다만 올라온 그림과 큐 사이(프레임이 빈 영상)는 올라온 그림을 그대로 쓴다.
                bool inGap = presented >= 0 && presented <= frame;
                bool behind = frame < lowest && !inGap;
                // 지난 그림이라 큐에서 뺀 자리로 되돌아가는 요청은, 앞뒤 그림이 남아 있어도 그 그림이 없으므로 탐색한다.
                // 렌더 스레드는 빈 구간을 옮기지 않은 요청 번호로 그림을 고르므로 두 번호를 모두 본다.
                if (IsDropped(frame, presented) || IsDropped(_requested.load(), presented)) behind = true;
                // 번호는 반복마다 이어서 세므로(재생 시계는 각 반복의 마지막 프레임까지만 요청) 멀리 앞이면 늘 탐색한다. 길이를 모르는 영상은 탐색하지 않는다.
                bool farAhead = frame > forwardLimit && _info.frameCount > 0;
                if (behind || farAhead)
                {
                    _seekTarget = frame;
                    wake = true;
                }
            }
        }

        if (wake) _wake.notify_all();
    }

    bool Movie::IsDropped(int64_t frame, int64_t presented) const
    {
        if (_droppedFrom < 0 || frame < _droppedFrom || frame == presented) return false;

        // 뺀 그림 뒤에는 늘 더 늦은 그림을 넣었으므로, 그 그림부터는 빠진 것이 없다.
        for (const std::unique_ptr<DecodedFrame>& queued : _queue)
        {
            if (queued->index == frame) return false;
            if (queued->index > _droppedTo) return frame < queued->index;
        }

        return frame <= _droppedTo;
    }

    int32_t Movie::GetPlaneViews(void** views, int32_t viewCount)
    {
        if (!views) return 0;
        int32_t count = std::min<int32_t>(viewCount, _info.planeCount);
        for (int32_t i = 0; i < count; i++)
        {
            if (!_views[i]) return 0;
            views[i] = _views[i];
        }

        return count;
    }

    void Movie::RenderUpdate(ID3D11Device* device)
    {
        if (_state.load() != HV_STATE_READY || !device) return;
        if (!EnsureTextures(device)) return;

        int64_t requested = _requested.load();
        std::unique_ptr<DecodedFrame> show;
        {
            std::lock_guard<std::mutex> lock(_mutex);
            if (_seekTarget >= 0)
            {
                _settled = -1;
                return;
            }

            // 요청한 번호 이하에서 가장 늦은 프레임을 고르고 그 앞의 것은 풀로 돌려준다.
            while (_queue.size() >= 2 && _queue[1]->index <= requested)
            {
                Recycle(std::move(_queue.front()));
                _queue.pop_front();
            }

            // 처음 열었거나 탐색한 뒤의 첫 그림은 요청 번호와 상관없이 올린다(목표 앞에 프레임이 없는 영상).
            bool first = _presented.load() < 0 || _freshSeek;
            if (!_queue.empty() && (_queue.front()->index <= requested || first))
            {
                show = std::move(_queue.front());
                _queue.pop_front();
                // 꺼낸 그림의 번호는 같은 잠금 안에서 바꾼다(업로드하는 동안 탐색 판단이 이전 번호를 보지 않게).
                // 업로드는 이 렌더 이벤트 안에서 끝나므로 뒤따르는 변환(Blit)은 늘 이 그림을 본다.
                _presented = show->index;
                if (show->index >= _droppedTo) _droppedFrom = _droppedTo = -1;
                _freshSeek = false;
            }
        }

        if (!show)
        {
            UpdateSettled(requested);
            return;
        }

        ID3D11DeviceContext* context = nullptr;
        device->GetImmediateContext(&context);
        if (show->source && show->source->format == AV_PIX_FMT_D3D11)
        {
            // 그래픽 장치가 바뀐 뒤(옛 장치의 표면)에는 복사하지 않는다: 다른 장치의 리소스끼리는 복사할 수 없다.
            // 그림이 멈춘 채 조용히 재생되지 않게 오류로 알린다(다시 열면 새 장치로 열림).
            if (!show->source->data[0] || !show->source->hw_frames_ctx || device != _device)
            {
                context->Release();
                ReturnToPool(std::move(show));
                Fail("Graphics device changed during hardware decoding");
                _wake.notify_all();
                return;
            }

            // 하드웨어 디코딩: 디코더 표면(텍스처 배열의 한 칸)을 GPU 안에서 우리 텍스처로 복사한다. 표면은 가로·세로가 올림된 크기라 그림 크기만큼만.
            // 장치 문맥은 이 표면이 붙잡고 있어, 영상을 닫는 중에도 살아 있다. 디코더와 같은 잠금 안에서 복사한다.
            AVHWFramesContext* frames = reinterpret_cast<AVHWFramesContext*>(show->source->hw_frames_ctx->data);
            AVD3D11VADeviceContext* d3d11 = static_cast<AVD3D11VADeviceContext*>(frames->device_ctx->hwctx);
            ID3D11Texture2D* surface = reinterpret_cast<ID3D11Texture2D*>(show->source->data[0]);
            UINT slice = static_cast<UINT>(reinterpret_cast<intptr_t>(show->source->data[1]));
            D3D11_BOX box = {0, 0, 0, static_cast<UINT>(_info.width), static_cast<UINT>(_info.height), 1};
            d3d11->lock(d3d11->lock_ctx);
            context->CopySubresourceRegion(_textures[0], 0, 0, 0, 0, surface, slice, &box);
            d3d11->unlock(d3d11->lock_ctx);
        }
        else
        {
            for (int32_t i = 0; i < _info.planeCount; i++)
            {
                const uint8_t* data = show->source ? show->source->data[i] : show->planes[i].data();
                context->UpdateSubresource(_textures[i], 0, nullptr, data, static_cast<UINT>(show->pitch[i]), 0);
            }
        }
        context->Release();

        ReturnToPool(std::move(show));
        UpdateSettled(requested);
        _wake.notify_all();
    }

    void Movie::SetClock(double time, double rate, double latency)
    {
        std::lock_guard<std::mutex> lock(_audioMutex);
        _clockTime = time;
        _clockRate = rate;
        _clockRunning = rate > 0;
        _clockLatency = std::max(0.0, latency);
        _clockStamp = NowNanoseconds();
    }

    void Movie::SetAudioGain(float gain)
    {
        std::lock_guard<std::mutex> lock(_audioMutex);
        _gain = std::clamp(gain, 0.0f, 1.0f);
    }

    void Movie::SetLoop(bool loop)
    {
        {
            std::lock_guard<std::mutex> lock(_mutex);
            _loop = loop;
            // 이미 끝까지 디코딩해 멈춰 있으면 작업 스레드가 되감게 한다(_demuxEof 가 남아 있어 다음 반복에서 FinishVideo 로 감).
            if (loop && _endOfFile && _seekTarget < 0) _endOfFile = false;
        }
        _wake.notify_all();
    }

    int32_t Movie::ReadAudio(float* buffer, int32_t frames, int32_t channels)
    {
        if (!buffer || frames <= 0 || channels <= 0) return 0;

        std::memset(buffer, 0, sizeof(float) * static_cast<size_t>(frames) * static_cast<size_t>(channels));
        if (_audioChannels <= 0) return 0;

        size_t written = 0;
        size_t remaining = 0;
        {
            std::lock_guard<std::mutex> lock(_audioMutex);
            // 멈춰 있으면 소리를 꺼내지 않는다.
            if (_ring.empty() || _clockRate <= 0) return 0;

            double elapsed = static_cast<double>(NowNanoseconds() - _clockStamp) * 1e-9;
            if (elapsed > ClockStaleSeconds) return 0;

            double rate = static_cast<double>(_audioSampleRate);
            size_t capacity = _ring.size() / static_cast<size_t>(_audioChannels);
            size_t count = _ringCount.load();
            // 이 버퍼의 첫 소리가 들릴 때의 재생 시각.
            double target = _clockTime + (elapsed + _clockLatency) * _clockRate;
            double diff = _ringTime - target;
            size_t lead = 0;
            if (count > 0 && diff > AudioSyncTolerance)
            {
                // 소리가 시계보다 앞섰다: 그만큼 무음을 먼저 낸다.
                lead = std::min<size_t>(static_cast<size_t>(frames), static_cast<size_t>(std::llround(diff * rate)));
            }
            else if (count > 0 && diff < -AudioSyncTolerance)
            {
                // 소리가 시계보다 늦었다: 늦은 만큼 버린다.
                size_t drop = std::min<size_t>(count, static_cast<size_t>(std::llround(-diff * rate)));
                _ringRead = (_ringRead + drop) % capacity;
                count -= drop;
                _ringTime += static_cast<double>(drop) / rate;
            }

            // 배속이 1이 아니면 소리는 무음으로 내고 시계만 따라간다.
            bool audible = std::fabs(_clockRate - 1.0) < 0.001 && _gain > 0.0f;
            size_t take = std::min<size_t>(count, static_cast<size_t>(frames) - lead);
            if (audible)
            {
                int32_t copyChannels = std::min(channels, _audioChannels);
                for (size_t i = 0; i < take; i++)
                {
                    const float* src = _ring.data() + ((_ringRead + i) % capacity) * static_cast<size_t>(_audioChannels);
                    float* dst = buffer + (lead + i) * static_cast<size_t>(channels);
                    for (int32_t c = 0; c < copyChannels; c++) dst[c] = src[c] * _gain;
                }

                written = take;
            }

            _ringRead = (_ringRead + take) % capacity;
            count -= take;
            _ringTime += static_cast<double>(take) / rate;
            _ringCount = count;
            remaining = count;
        }

        // 쌓인 소리가 줄었으면 작업 스레드가 패킷을 더 읽게 깨운다.
        if (remaining < static_cast<size_t>(_audioSampleRate * AudioTargetSeconds)) _wake.notify_all();
        return static_cast<int32_t>(written);
    }

    int64_t Movie::MapRequest(int64_t frame) const
    {
        // 첫 프레임 앞과 탐색으로 찾지 못한 빈 구간은 그 뒤의 첫 프레임으로 본다(같은 번호로 탐색을 되풀이하지 않게).
        // 첫 프레임은 반복마다 같은 자리에 있다.
        int64_t base = LoopBase(frame);
        frame = base + std::max(frame - base, _firstIndex);
        if (frame >= _holeFrom && frame < _holeTo) frame = _holeTo;
        return frame;
    }

    void Movie::UpdateSettled(int64_t requested)
    {
        std::lock_guard<std::mutex> lock(_mutex);
        int64_t presented = _presented.load();
        int64_t target = MapRequest(requested);
        bool drained = _endOfFile && _queue.empty();
        // 요청한 번호가 올라왔거나, 다음 프레임이 요청보다 뒤이거나(프레임 사이가 빈 영상), 더 올릴 프레임이 없으면 탐색이 끝난 것으로 본다.
        // 탐색 뒤 첫 그림이 아직 올라오지 않았으면 올라온 그림은 탐색 전 것이므로 끝나지 않았다.
        // 그림을 올리는 사이 요청이 바뀌었으면 큐가 새 요청에 맞춰져 이 번호로 판단할 수 없다(다음 렌더 이벤트에서 다시 봄).
        bool settled = requested == _requested.load() && _seekTarget < 0 && !_freshSeek && presented >= 0 &&
                       (presented == target || (!_queue.empty() && _queue.front()->index > target && presented <= target) || drained);
        _settled = settled ? requested : -1;
        _endOfStream = drained ? 1 : 0;
    }

    int Movie::InterruptCallback(void* opaque)
    {
        // 파일 열기·읽기 중에 닫으면 FFmpeg 가 기다리지 않고 빠져나오게 한다.
        return static_cast<Movie*>(opaque)->_running.load() ? 0 : 1;
    }

    void Movie::ReleaseTextures()
    {
        for (int32_t i = 0; i < 4; i++)
        {
            if (_views[i]) _views[i]->Release();
            if (_textures[i]) _textures[i]->Release();
            _views[i] = nullptr;
            _textures[i] = nullptr;
        }
    }

    void Movie::Run()
    {
        // 작업 스레드에서 예외가 새면 std::terminate 로 앱이 끝나므로 모두 잡아 오류 상태로 남긴다.
        try
        {
            if (!OpenFile())
            {
                CloseFile();
                return;
            }

            DecodeLoop();
        }
        catch (const std::exception& e)
        {
            try { Fail(std::string("Decoder error: ") + e.what()); } catch (...) {}
        }
        catch (...)
        {
            try { Fail("Decoder error"); } catch (...) {}
        }
    }

    bool Movie::OpenFile()
    {
        _format = avformat_alloc_context();
        if (!_format)
        {
            Fail("Out of memory");
            return false;
        }

        _format->interrupt_callback.callback = &Movie::InterruptCallback;
        _format->interrupt_callback.opaque = this;
        int ret = avformat_open_input(&_format, _path.c_str(), nullptr, nullptr);
        if (ret < 0)
        {
            Fail("Cannot open file: " + AvError(ret));
            return false;
        }

        ret = avformat_find_stream_info(_format, nullptr);
        if (ret < 0)
        {
            Fail("Cannot read stream info: " + AvError(ret));
            return false;
        }

        _videoStream = av_find_best_stream(_format, AVMEDIA_TYPE_VIDEO, -1, -1, nullptr, 0);
        if (_videoStream < 0)
        {
            Fail("No video stream");
            return false;
        }

        AVStream* stream = _format->streams[_videoStream];
        // HAP 은 FFmpeg 디코더(CPU에서 RGBA로 풂)를 쓰지 않고 패킷을 직접 풀어 블록 압축 그대로 올린다.
        _isHap = stream->codecpar->codec_id == AV_CODEC_ID_HAP || hap::IsHapTag(stream->codecpar->codec_tag);
        if (!_isHap && !OpenVideoDecoder((_flags & HV_OPEN_HARDWARE) != 0)) return false;

        AVRational rate = av_guess_frame_rate(_format, stream, nullptr);
        double frameRate = rate.num > 0 && rate.den > 0 ? av_q2d(rate) : 30.0;
        double duration = 0;
        if (stream->duration != AV_NOPTS_VALUE) duration = stream->duration * av_q2d(stream->time_base);
        else if (_format->duration != AV_NOPTS_VALUE) duration = _format->duration / static_cast<double>(AV_TIME_BASE);

        _timeBase = av_q2d(stream->time_base);
        _startPts = stream->start_time != AV_NOPTS_VALUE ? stream->start_time : 0;
        _startSeconds = _startPts * _timeBase;
        _info.duration = duration;
        _info.frameRate = frameRate;
        _info.frameCount = stream->nb_frames > 0 ? stream->nb_frames : static_cast<int64_t>(std::llround(duration * frameRate));
        _info.width = stream->codecpar->width;
        _info.height = stream->codecpar->height;
        if (_audioChannels > 0) _info.hasAudio = OpenAudio() ? 1 : 0;
        else _info.hasAudio = av_find_best_stream(_format, AVMEDIA_TYPE_AUDIO, -1, -1, nullptr, 0) >= 0 ? 1 : 0;

        // 쓰지 않는 스트림의 패킷은 읽지 않는다.
        for (unsigned int i = 0; i < _format->nb_streams; i++)
        {
            int32_t index = static_cast<int32_t>(i);
            if (index != _videoStream && index != _audioStream) _format->streams[i]->discard = AVDISCARD_ALL;
        }
        std::snprintf(_info.codecName, sizeof(_info.codecName), "%s", _isHap ? "hap" : _codec->codec->name);

        _frame = av_frame_alloc();
        _candidate = av_frame_alloc();
        _audioFrame = av_frame_alloc();
        _packet = av_packet_alloc();
        if (!_frame || !_candidate || !_audioFrame || !_packet)
        {
            Fail("Out of memory");
            return false;
        }

        return true;
    }

    bool Movie::OpenVideoDecoder(bool hardware)
    {
        AVStream* stream = _format->streams[_videoStream];
        // 하드웨어 디코딩은 가로·세로가 짝수일 때만 쓴다(NV12·P010 텍스처는 홀수 크기로 만들 수 없음).
        if (hardware && (!_device || ((stream->codecpar->width | stream->codecpar->height) & 1))) hardware = false;
        const AVCodec* decoder = FindDecoder(stream, hardware);
        if (hardware && (!decoder || !SupportsD3D11(decoder)))
        {
            hardware = false;
            decoder = FindDecoder(stream, false);
        }

        if (!decoder)
        {
            Fail(std::string("No decoder for codec ") + avcodec_get_name(stream->codecpar->codec_id));
            return false;
        }

        _codec = avcodec_alloc_context3(decoder);
        if (!_codec)
        {
            Fail("Out of memory");
            return false;
        }

        int ret = avcodec_parameters_to_context(_codec, stream->codecpar);
        if (ret < 0)
        {
            Fail("Cannot read codec parameters: " + AvError(ret));
            return false;
        }

        _hardware = hardware && AttachHardware(decoder);
        if (hardware && !_hardware)
        {
            // 장치 문맥을 만들지 못했다. 소프트웨어 디코더로 연다(AV1 은 디코더가 달라 처음부터 다시).
            avcodec_free_context(&_codec);
            return OpenVideoDecoder(false);
        }

        if (!_hardware)
        {
            _codec->thread_count = 0;
            _codec->thread_type = FF_THREAD_FRAME | FF_THREAD_SLICE;
        }

        ret = avcodec_open2(_codec, decoder, nullptr);
        if (ret < 0)
        {
            if (_hardware)
            {
                avcodec_free_context(&_codec);
                return OpenVideoDecoder(false);
            }

            Fail(std::string("Cannot open decoder ") + decoder->name + ": " + AvError(ret));
            return false;
        }

        return true;
    }

    bool Movie::AttachHardware(const AVCodec* decoder)
    {
        if (!_hwDevice) _hwDevice = AcquireHardwareDevice(_device);
        if (!_hwDevice) return false;

        _codec->hw_device_ctx = av_buffer_ref(_hwDevice);
        if (!_codec->hw_device_ctx) return false;

        _hardwareRejected = false;
        _codec->opaque = &_hardwareRejected;
        _codec->get_format = &GetHardwareFormat;
        // 디코더가 쓰는 표면 말고도 프레임 큐, 탐색 뒤 남겨 두는 한 장, 렌더 스레드가 복사 중인 한 장, 방금 받은 한 장이 표면을 붙잡는다.
        _codec->extra_hw_frames = static_cast<int>(QueueCapacity) + 4;
        // GPU 가 디코딩하므로 프레임 스레드는 표면만 더 쓴다.
        _codec->thread_count = 1;
        return true;
    }

    bool Movie::FallBackToSoftware()
    {
        // 첫 그림이 나오기 전에만 부른다: 하드웨어로 풀 수 없는 영상을 소프트웨어 디코더로 처음부터 다시 연다.
        avcodec_free_context(&_codec);
        _hardware = false;
        _hardwareRejected = false;
        if (!OpenVideoDecoder(false)) return false;

        int ret = av_seek_frame(_format, _videoStream, _startPts, AVSEEK_FLAG_BACKWARD);
        if (ret < 0)
        {
            Fail("Cannot rewind after hardware decoding failed: " + AvError(ret));
            return false;
        }

        std::snprintf(_info.codecName, sizeof(_info.codecName), "%s", _codec->codec->name);
        av_frame_unref(_frame);
        av_frame_unref(_candidate);
        ClearPendingVideo();
        _demuxEof = false;
        _videoDrained = false;
        _lastIndex = -1;
        _lastLocal = INT64_MIN;
        if (_audioCodec)
        {
            avcodec_flush_buffers(_audioCodec);
            _audioDrained = false;
            _audioDrainPending = false;
            swr_free(&_swr);
            ClearAudio();
            _lastAudioTime = -1;
        }

        return true;
    }

    bool Movie::DescribeHardwarePlanes()
    {
        // 디코더 표면은 NV12(8비트)나 P010(10비트): 밝기 평면과 색차(UV 섞임) 평면을 한 텍스처에 담고, 평면마다 뷰를 따로 만든다.
        if (!_frame->hw_frames_ctx) return false;

        AVHWFramesContext* frames = reinterpret_cast<AVHWFramesContext*>(_frame->hw_frames_ctx->data);
        bool wide = frames->sw_format == AV_PIX_FMT_P010;
        if (!wide && frames->sw_format != AV_PIX_FMT_NV12) return false;
        if ((_frame->width | _frame->height) & 1) return false;
        // 왼쪽·위를 잘라 내는 영상은 표면의 (0,0)부터 복사하면 어긋난다(하드웨어 프레임은 오른쪽·아래 자르기만 크기에 반영됨).
        if (_frame->crop_left || _frame->crop_top) return false;

        // 디코딩은 되지만 셰이더에서 읽을 수 없는 GPU 면(주로 P010) 텍스처를 만들기 전에 소프트웨어로 돌린다.
        DXGI_FORMAT surfaceFormat = wide ? DXGI_FORMAT_P010 : DXGI_FORMAT_NV12;
        UINT support = 0;
        if (!_device || FAILED(_device->CheckFormatSupport(surfaceFormat, &support)) || !(support & D3D11_FORMAT_SUPPORT_SHADER_SAMPLE)) return false;

        _hwFormat = surfaceFormat;
        _hwSwFormat = frames->sw_format;
        _planes[0].format = wide ? DXGI_FORMAT_R16_UNORM : DXGI_FORMAT_R8_UNORM;
        _planes[0].width = _frame->width;
        _planes[0].height = _frame->height;
        _planes[0].bytesPerPixel = wide ? 2 : 1;
        _planes[1].format = wide ? DXGI_FORMAT_R16G16_UNORM : DXGI_FORMAT_R8G8_UNORM;
        _planes[1].width = _frame->width / 2;
        _planes[1].height = _frame->height / 2;
        _planes[1].bytesPerPixel = wide ? 4 : 2;

        _pixelFormat = _frame->format;
        _info.width = _frame->width;
        _info.height = _frame->height;
        _info.layout = HV_LAYOUT_SEMIPLANAR;
        _info.planeCount = 2;
        _info.bitDepth = wide ? 10 : 8;
        _info.chromaShiftX = 1;
        _info.chromaShiftY = 1;
        _info.hasAlpha = 0;
        _info.colorMatrix = ColorMatrix(_frame);
        _info.fullRange = IsFullRange(_frame) ? 1 : 0;
        _info.hardwareDecoding = 1;
        return true;
    }

    bool Movie::DescribePlanes()
    {
        const AVPixFmtDescriptor* desc = av_pix_fmt_desc_get(static_cast<AVPixelFormat>(_frame->format));
        if (!desc || (desc->flags & (AV_PIX_FMT_FLAG_RGB | AV_PIX_FMT_FLAG_BE | AV_PIX_FMT_FLAG_HWACCEL | AV_PIX_FMT_FLAG_PAL)) ||
            (!(desc->flags & AV_PIX_FMT_FLAG_PLANAR) && desc->nb_components > 1) || desc->nb_components < 3)
        {
            Fail(std::string("Unsupported pixel format ") + (desc ? desc->name : "unknown"));
            return false;
        }

        int32_t depth = desc->comp[0].depth;
        int32_t bytes = depth > 8 ? 2 : 1;
        bool semiplanar = desc->nb_components >= 3 && desc->comp[1].plane == desc->comp[2].plane;
        int32_t planeCount = 0;
        for (int32_t i = 0; i < desc->nb_components; i++) planeCount = std::max<int32_t>(planeCount, desc->comp[i].plane + 1);

        int32_t chromaWidth = AV_CEIL_RSHIFT(_frame->width, desc->log2_chroma_w);
        int32_t chromaHeight = AV_CEIL_RSHIFT(_frame->height, desc->log2_chroma_h);
        for (int32_t p = 0; p < planeCount; p++)
        {
            bool isChroma = desc->nb_components >= 3 && (p == desc->comp[1].plane || p == desc->comp[2].plane);
            int32_t components = semiplanar && isChroma ? 2 : 1;
            PlaneDesc& plane = _planes[p];
            plane.width = isChroma ? chromaWidth : _frame->width;
            plane.height = isChroma ? chromaHeight : _frame->height;
            plane.bytesPerPixel = bytes * components;
            if (components == 2) plane.format = bytes == 2 ? DXGI_FORMAT_R16G16_UNORM : DXGI_FORMAT_R8G8_UNORM;
            else plane.format = bytes == 2 ? DXGI_FORMAT_R16_UNORM : DXGI_FORMAT_R8_UNORM;
        }

        _pixelFormat = _frame->format;
        _info.width = _frame->width;
        _info.height = _frame->height;
        _info.layout = semiplanar ? HV_LAYOUT_SEMIPLANAR : HV_LAYOUT_PLANAR;
        _info.planeCount = planeCount;
        _info.bitDepth = depth;
        _info.chromaShiftX = desc->log2_chroma_w;
        _info.chromaShiftY = desc->log2_chroma_h;
        _info.hasAlpha = (desc->flags & AV_PIX_FMT_FLAG_ALPHA) ? 1 : 0;
        _info.colorMatrix = ColorMatrix(_frame);
        _info.fullRange = IsFullRange(_frame) ? 1 : 0;
        _info.hardwareDecoding = 0;
        return true;
    }

    void Movie::DecodeLoop()
    {
        while (true)
        {
            int64_t seek = -1;
            bool videoRoom = false;
            bool queueEmpty = false;
            {
                std::unique_lock<std::mutex> lock(_mutex);
                // 오디오 스레드는 _mutex 없이 깨우므로 놓친 깨움에 대비해 짧게 기다린다.
                _wake.wait_for(lock, std::chrono::milliseconds(10), [this]
                {
                    return !_running || _seekTarget >= 0 || (_queue.size() < QueueCapacity && !_endOfFile) || NeedAudio();
                });
                if (!_running) return;
                seek = _seekTarget;
                videoRoom = _queue.size() < QueueCapacity && !_endOfFile;
                queueEmpty = _queue.empty();
            }

            if (seek >= 0)
            {
                Seek(seek);
                continue;
            }

            // 영상이 끝나 마지막 그림까지 큐에서 빠졌으면 소리 디코더에 남은 소리를 꺼낸다. 그 전에 반복을 켜면 비우지 않은 채 이어서 디코딩한다.
            if (_audioDrainPending && queueEmpty)
            {
                _audioDrainPending = false;
                if (!_audioDrained) DrainAudio();
            }

            // 소리 때문에 먼저 읽어 둔 비디오 패킷부터 디코딩한다.
            if (videoRoom && !_pendingVideo.empty())
            {
                AVPacket* pending = _pendingVideo.front();
                _pendingVideo.pop_front();
                _pendingBytes -= static_cast<size_t>(pending->size);
                bool ok = DecodeVideoPacket(pending);
                av_packet_free(&pending);
                if (!ok) return;
                continue;
            }

            if (_demuxEof)
            {
                if (videoRoom && !FinishVideo()) return;
                continue;
            }

            if (!videoRoom && !NeedAudio()) continue;

            int ret = av_read_frame(_format, _packet);
            if (ret == AVERROR_EOF || ret == AVERROR(EIO))
            {
                // 소리 디코더는 여기서 비우지 않고 FinishVideo 에서 정말 끝날 때만 비운다(반복으로 이어지면 비우지 않아야 AAC 등의 첫 출력이 작게 시작하지 않음.
                // 반복을 늦게 켜도 끝까지 읽은 시점에는 아직 비우지 않았으므로 소리가 끊기지 않음).
                _demuxEof = true;
                continue;
            }

            if (ret < 0)
            {
                Fail("Read error: " + AvError(ret));
                return;
            }

            if (_packet->stream_index == _videoStream)
            {
                if (videoRoom && _pendingVideo.empty())
                {
                    if (!DecodeVideoPacket(_packet)) return;
                    continue;
                }

                // 영상 큐가 찼는데 소리가 모자라 읽었다. 비디오 패킷은 디코딩하지 않고 쌓아 둔다.
                AVPacket* pending = av_packet_alloc();
                if (!pending)
                {
                    av_packet_unref(_packet);
                    Fail("Out of memory");
                    return;
                }

                av_packet_move_ref(pending, _packet);
                _pendingBytes += static_cast<size_t>(pending->size);
                _pendingVideo.push_back(pending);
                continue;
            }

            if (_packet->stream_index == _audioStream) DecodeAudioPacket(_packet);
            av_packet_unref(_packet);
        }
    }

    bool Movie::DecodeVideoPacket(AVPacket* packet)
    {
        if (_isHap)
        {
            bool ok = DecodeHapPacket(packet);
            av_packet_unref(packet);
            return ok;
        }

        int ret = avcodec_send_packet(_codec, packet);
        av_packet_unref(packet);
        bool opening = _state.load() == HV_STATE_OPENING;
        // 하드웨어로 풀 수 없는 영상이면(디코더가 D3D11 형식을 내놓지 않음, 첫 그림 전의 디코딩 오류) 소프트웨어 디코더로 다시 연다.
        // 깨진 패킷(키프레임으로 시작하지 않는 영상 등)은 소프트웨어에서도 넘기므로 여기서 대체하지 않는다. 끝까지 그림이 없으면 FinishVideo 가 대체한다.
        if (_hardware && opening && (_hardwareRejected.load() || (ret < 0 && ret != AVERROR(EAGAIN) && ret != AVERROR_INVALIDDATA)))
            return FallBackToSoftware();
        if (ret < 0 && ret != AVERROR(EAGAIN) && ret != AVERROR_INVALIDDATA)
        {
            Fail("Decode error: " + AvError(ret));
            return false;
        }

        return ReceiveFrames();
    }

    bool Movie::FinishVideo()
    {
        bool loop = false;
        {
            std::lock_guard<std::mutex> lock(_mutex);
            loop = _loop.load() && _info.frameCount > 0;
        }

        // 반복: 영상 디코더를 비우지 않고 처음으로 되감아 이어서 넣는다(비우고 다시 시작하면 프레임 스레드가 다시 차는 동안 반복 지점이 늦음).
        // 디코더에 남은 앞 반복 프레임이 먼저 나오고, 번호가 줄어든 첫 프레임부터 다음 반복으로 센다(LocalIndex).
        // 탐색 직후(목표가 끝 뒤)·첫 그림 전·새 반복 그림이 오래 나오지 않으면 예전처럼 비운 뒤 되감는다.
        // 시각 있는 프레임을 아직 받지 못했으면(시각이 없는 영상 등) 번호로 반복을 가를 수 없으므로 비우고 되감는다.
        if (loop && !_videoDrained && !_seekLanding && _state.load() != HV_STATE_OPENING && _lastLocal != INT64_MIN &&
            _pendingRewinds < MaxPendingRewinds)
            return RewindForLoop(false);

        if (_codec)
        {
            avcodec_send_packet(_codec, nullptr);
            _videoDrained = true;
            bool wasHardware = _hardware;
            if (!ReceiveFrames()) return false;
            // 남은 그림을 받다가 소프트웨어 디코더로 다시 열었으면 처음부터 다시 읽는다.
            if (wasHardware && !_hardware) return true;
        }

        if (_state.load() == HV_STATE_OPENING)
        {
            // 하드웨어 디코더가 그림을 하나도 내놓지 못했으면 소프트웨어 디코더로 처음부터 다시 연다.
            if (_hardware) return FallBackToSoftware();

            // 그림을 하나도 얻지 못하고 파일이 끝났다.
            Fail("No video frames");
            return false;
        }

        // 목표가 마지막 프레임 뒤였으면 남겨 둔 마지막 프레임을 보여 준다.
        if (_seekLanding && _candidate->format >= 0) PushFrame(_candidate, _candidateIndex);
        if (_seekLanding && _hapCandidate) EnqueueFrame(std::move(_hapCandidate));
        if (_hapCandidate) ReturnToPool(std::move(_hapCandidate));
        _seekLanding = false;
        av_frame_unref(_candidate);
        bool rewind = false;
        {
            // 반복 여부는 SetLoop 과 같은 잠금 안에서 읽는다(끝난 것으로 정한 뒤에 반복이 켜지면 SetLoop 이 _endOfFile 을 되돌려 되감게 함).
            std::lock_guard<std::mutex> lock(_mutex);
            rewind = _loop.load() && _info.frameCount > 0;
            if (!rewind)
            {
                _endOfFile = true;
                // 탐색 뒤 올릴 그림이 하나도 없으면 지금 그림을 그대로 둔 채 끝난 것으로 본다.
                if (_queue.empty()) _freshSeek = false;
            }
        }

        // 반복: 끝까지 디코딩한 프레임은 큐에 둔 채 처음으로 되감아 다음 반복을 이어서 디코딩한다.
        if (rewind) return RewindForLoop(true);
        // 끝났다. 소리 디코더는 마지막 그림이 큐에서 빠질 때 비운다(영상 디코더가 붙잡은 그림이 많아 여기는 끝보다 꽤 앞일 수 있고,
        // 그 사이 반복을 켜면 비운 소리 디코더를 다시 시작하느라 AAC 등은 새 반복의 첫 소리가 잠깐 끊김).
        if (_audioCodec && !_audioDrained) _audioDrainPending = true;
        return true;
    }

    bool Movie::NeedAudio() const
    {
        return _audioStream >= 0 && !_demuxEof && _pendingVideo.size() < MaxPendingVideo && _pendingBytes < MaxPendingBytes &&
               _ringCount.load() < static_cast<size_t>(_audioSampleRate * AudioTargetSeconds);
    }

    bool Movie::OpenAudio()
    {
        const AVCodec* decoder = nullptr;
        int32_t stream = av_find_best_stream(_format, AVMEDIA_TYPE_AUDIO, -1, _videoStream, &decoder, 0);
        if (stream < 0 || !decoder) return false;

        _audioCodec = avcodec_alloc_context3(decoder);
        if (!_audioCodec) return false;

        if (avcodec_parameters_to_context(_audioCodec, _format->streams[stream]->codecpar) < 0 || avcodec_open2(_audioCodec, decoder, nullptr) < 0)
        {
            // 소리를 열지 못해도 영상은 재생한다.
            avcodec_free_context(&_audioCodec);
            return false;
        }

        _audioStream = stream;
        _audioTimeBase = av_q2d(_format->streams[stream]->time_base);
        std::lock_guard<std::mutex> lock(_audioMutex);
        _ring.assign(static_cast<size_t>(_audioSampleRate * AudioRingSeconds) * static_cast<size_t>(_audioChannels), 0.0f);
        return true;
    }

    void Movie::DecodeAudioPacket(AVPacket* packet)
    {
        // 소리 오류는 그 패킷만 건너뛰고 영상은 계속한다.
        int ret = avcodec_send_packet(_audioCodec, packet);
        if (ret < 0 && ret != AVERROR(EAGAIN)) return;
        ReceiveAudioFrames();
    }

    void Movie::DrainAudio()
    {
        DecodeAudioPacket(nullptr);
        _audioDrained = true;
    }

    void Movie::ReceiveAudioFrames()
    {
        while (avcodec_receive_frame(_audioCodec, _audioFrame) >= 0)
        {
            ConvertAudio(_audioFrame);
            av_frame_unref(_audioFrame);
        }
    }

    void Movie::ConvertAudio(const AVFrame* frame)
    {
        if (frame->nb_samples <= 0 || frame->ch_layout.nb_channels <= 0 || frame->sample_rate <= 0) return;

        // 입력 형식(채널 수·형식·샘플레이트)이 바뀌면(처음 포함) 변환기를 다시 만든다.
        int64_t key = static_cast<int64_t>(frame->ch_layout.nb_channels) | (static_cast<int64_t>(frame->format) << 16) |
                      (static_cast<int64_t>(frame->sample_rate) << 32);
        if (!_swr || key != _swrInLayoutHash)
        {
            swr_free(&_swr);
            AVChannelLayout outLayout = {};
            AVChannelLayout inLayout = {};
            av_channel_layout_default(&outLayout, _audioChannels);
            if (frame->ch_layout.order == AV_CHANNEL_ORDER_UNSPEC) av_channel_layout_default(&inLayout, frame->ch_layout.nb_channels);
            else av_channel_layout_copy(&inLayout, &frame->ch_layout);
            int ret = swr_alloc_set_opts2(&_swr, &outLayout, AV_SAMPLE_FMT_FLT, _audioSampleRate, &inLayout,
                                          static_cast<AVSampleFormat>(frame->format), frame->sample_rate, 0, nullptr);
            av_channel_layout_uninit(&inLayout);
            av_channel_layout_uninit(&outLayout);
            if (ret < 0 || swr_init(_swr) < 0)
            {
                swr_free(&_swr);
                return;
            }

            _swrInLayoutHash = key;
        }

        int32_t capacity = swr_get_out_samples(_swr, frame->nb_samples);
        if (capacity <= 0) return;

        _convert.resize(static_cast<size_t>(capacity) * static_cast<size_t>(_audioChannels));
        uint8_t* out = reinterpret_cast<uint8_t*>(_convert.data());
        int32_t converted = swr_convert(_swr, &out, capacity, frame->extended_data, frame->nb_samples);
        if (converted <= 0) return;

        int64_t pts = frame->best_effort_timestamp != AV_NOPTS_VALUE ? frame->best_effort_timestamp : frame->pts;
        double time = pts != AV_NOPTS_VALUE ? pts * _audioTimeBase - _startSeconds : std::nan("");
        if (_info.frameCount > 0 && !std::isnan(time))
        {
            // 소리 시각도 반복마다 이어서 센다(프레임 번호와 같이). 회차는 되감을 때가 아니라 되감은 뒤 소리 시각이 처음으로 되돌아갈 때 올린다
            // (디코더가 늦게 내놓는 앞 반복의 끝 소리를 새 반복에 놓지 않게. 소리가 영상의 일부 구간에만 있어도 되감기를 놓치지 않게).
            double length = _info.frameCount / _info.frameRate;
            if (_audioRewound && (_lastAudioTime < 0 || time <= _lastAudioTime))
            {
                _audioLoopCount++;
                _audioRewound = false;
            }

            _lastAudioTime = time;
            // 영상 길이 뒤의 소리는 반복이 꺼져 있어도 버린다(재생은 영상 끝에서 끝나고, 반복 중이거나 나중에 반복을 켜면 다음 반복의 처음과 겹쳐
            // 새 반복의 첫 소리 대신 남은 꼬리(AAC 끝 패딩 등)가 나와 잠깐 끊김).
            double room = length - time;
            if (room <= 0) return;
            converted = std::min<int32_t>(converted, static_cast<int32_t>(std::ceil(room * _audioSampleRate)));

            time += _audioLoopCount * length;
        }

        WriteAudio(_convert.data(), converted, time);
    }

    void Movie::WriteAudio(const float* samples, int32_t frames, double time)
    {
        double rate = static_cast<double>(_audioSampleRate);
        size_t channels = static_cast<size_t>(_audioChannels);
        // 탐색 목표 앞의 소리는 버린다.
        if (!std::isnan(time) && time < _audioSkipUntil)
        {
            int64_t skip = std::llround((_audioSkipUntil - time) * rate);
            if (skip >= frames) return;
            samples += static_cast<size_t>(skip) * channels;
            frames -= static_cast<int32_t>(skip);
            time += static_cast<double>(skip) / rate;
        }

        std::lock_guard<std::mutex> lock(_audioMutex);
        size_t capacity = _ring.size() / channels;
        size_t count = _ringCount.load();
        size_t silence = 0;
        if (count == 0)
        {
            // 비어 있으면 이 소리의 시각부터 다시 센다.
            if (!std::isnan(time)) _ringTime = time;
        }
        else if (!std::isnan(time))
        {
            double gap = time - (_ringTime + static_cast<double>(count) / rate);
            if (gap > AudioGapSeconds)
            {
                // 빈 구간은 무음으로 채운다(넘치면 아래에서 오래된 소리부터 버림). 무음과 이 소리가 링보다 길면 쌓인 소리를 버리고 이 소리의 시각부터 다시 센다.
                size_t gapFrames = static_cast<size_t>(std::llround(gap * rate));
                if (gapFrames + static_cast<size_t>(frames) > capacity)
                {
                    _ringRead = 0;
                    count = 0;
                    _ringTime = time;
                }
                else
                {
                    silence = gapFrames;
                }
            }
            else if (gap < -AudioGapSeconds)
            {
                // 이미 쌓인 소리와 겹치는 앞부분은 버린다.
                int64_t skip = std::llround(-gap * rate);
                if (skip >= frames) return;
                samples += static_cast<size_t>(skip) * channels;
                frames -= static_cast<int32_t>(skip);
            }
        }

        // 링보다 많으면 뒤쪽만 남긴다.
        size_t incoming = static_cast<size_t>(frames);
        if (incoming > capacity)
        {
            samples += (incoming - capacity) * channels;
            incoming = capacity;
            silence = 0;
        }

        // 넘치면 오래된 소리부터 버린다.
        size_t needed = count + silence + incoming;
        if (needed > capacity)
        {
            size_t drop = std::min(count, needed - capacity);
            _ringRead = (_ringRead + drop) % capacity;
            count -= drop;
            _ringTime += static_cast<double>(drop) / rate;
            silence = std::min(silence, capacity - count - incoming);
        }

        size_t write = (_ringRead + count) % capacity;
        for (size_t i = 0; i < silence; i++)
        {
            std::fill_n(_ring.data() + write * channels, channels, 0.0f);
            write = (write + 1) % capacity;
        }

        size_t first = std::min(incoming, capacity - write);
        std::memcpy(_ring.data() + write * channels, samples, first * channels * sizeof(float));
        if (incoming > first) std::memcpy(_ring.data(), samples + first * channels, (incoming - first) * channels * sizeof(float));
        _ringCount = count + silence + incoming;
    }

    void Movie::ClearAudio()
    {
        std::lock_guard<std::mutex> lock(_audioMutex);
        _ringRead = 0;
        _ringCount = 0;
    }

    void Movie::ClearPendingVideo()
    {
        for (AVPacket* packet : _pendingVideo) av_packet_free(&packet);
        _pendingVideo.clear();
        _pendingBytes = 0;
    }

    int64_t Movie::LoopBase(int64_t frame) const
    {
        int64_t count = _info.frameCount;
        if (count <= 0 || frame < count) return 0;
        return frame / count * count;
    }

    bool Movie::LocalIndex(int64_t local, int64_t& index)
    {
        // 비우지 않고 되감은 뒤 번호가 줄어든 첫 프레임부터 다음 반복으로 센다. 그 앞은 디코더에 남아 있던 앞 반복 프레임이다.
        // 같은 번호(가변 프레임레이트에서 두 프레임이 같은 번호로 반올림됨)는 앞 반복으로 본다. 한 프레임짜리 영상만 같은 번호를 새 반복으로 본다.
        if (_pendingRewinds > 0 && (local < _lastLocal || (local == _lastLocal && _info.frameCount == 1)))
        {
            _pendingRewinds--;
            _loopCount++;
            // 새 반복의 첫 프레임 앞(음수 번호)은 앞 반복 끝 번호와 겹치므로 버린다.
            _skipUntil = std::max(_skipUntil, _loopCount * _info.frameCount);
        }

        _lastLocal = local;
        // 반복 중에는 영상 길이 뒤의 프레임을 버린다(다음 반복의 번호와 겹치지 않게). 재생 시계는 frameCount 앞까지만 요청한다.
        if (_loop.load() && _info.frameCount > 0 && local >= _info.frameCount) return false;
        index = local + _loopCount * _info.frameCount;
        return true;
    }

    bool Movie::RewindForLoop(bool flushVideo)
    {
        // 디코더를 비우고도 되감은 뒤의 그림이 하나도 나오지 않았으면(탐색이 되지 않는 입력 등) 되감기만 되풀이하지 않게 멈춘다.
        if (flushVideo && (_pendingRewinds > 0 || _lastIndex < _loopCount * _info.frameCount))
        {
            Fail("No video frames after rewinding for loop");
            return false;
        }

        int ret = av_seek_frame(_format, _videoStream, _startPts, AVSEEK_FLAG_BACKWARD);
        if (ret < 0)
        {
            Fail("Cannot rewind for loop: " + AvError(ret));
            return false;
        }

        if (flushVideo && _codec) avcodec_flush_buffers(_codec);
        if (flushVideo) _videoDrained = false;
        // 소리 디코더는 비우지 않고 이어서 쓴다(앞 반복 끝의 겹침 상태로 새 반복의 첫 소리를 바로 냄). 반복을 늦게 켜 이미 비웠으면 다시 받을 수 있게만 한다.
        _audioDrainPending = false;
        if (_audioCodec && _audioDrained)
        {
            avcodec_flush_buffers(_audioCodec);
            _audioDrained = false;
        }
        ClearPendingVideo();
        _demuxEof = false;
        _audioRewound = true;
        if (!flushVideo)
        {
            _pendingRewinds++;
            return true;
        }

        // 비운 디코더에서는 다음에 나오는 프레임이 모두 새 반복이다. 새 반복의 첫 프레임 앞(음수 시각)은 버리고, 시각 없는 프레임은 새 반복의 처음부터 센다.
        // 앞 반복의 마지막 번호는 지운다(새 반복 그림이 나오기 전에 다시 끝에 닿으면 비우지 않는 되감기가 그 번호와 비교해 회차를 한 번 더 올리지 않게).
        _loopCount++;
        _lastLocal = INT64_MIN;
        std::lock_guard<std::mutex> lock(_mutex);
        _skipUntil = _loopCount * _info.frameCount;
        _lastIndex = _skipUntil - 1;
        return true;
    }

    void Movie::Seek(int64_t frame)
    {
        if (frame != _backoffTarget)
        {
            _backoffTarget = frame;
            _seekBackoff = 0;
        }

        // 이어서 센 번호를 파일 안 번호로 바꿔 탐색하고, 그 반복 회차부터 다시 센다.
        int64_t base = LoopBase(frame);
        _loopCount = _info.frameCount > 0 ? base / _info.frameCount : 0;
        _pendingRewinds = 0;
        _lastLocal = INT64_MIN;
        double seconds = std::max(0.0, (frame - base) / _info.frameRate - _seekBackoff * SeekBackoffSeconds);
        int64_t timestamp = _startPts + static_cast<int64_t>(seconds / _timeBase);
        av_seek_frame(_format, _videoStream, timestamp, AVSEEK_FLAG_BACKWARD);
        if (_codec) avcodec_flush_buffers(_codec);
        _videoDrained = false;
        av_frame_unref(_candidate);
        if (_hapCandidate) ReturnToPool(std::move(_hapCandidate));
        ClearPendingVideo();
        _demuxEof = false;
        if (_audioCodec)
        {
            avcodec_flush_buffers(_audioCodec);
            _audioDrained = false;
            _audioDrainPending = false;
            swr_free(&_swr);
            ClearAudio();
            _audioSkipUntil = frame / _info.frameRate;
            _audioLoopCount = _loopCount;
            _lastAudioTime = -1;
            _audioRewound = false;
        }
        _seekLanding = true;

        std::lock_guard<std::mutex> lock(_mutex);
        // 탐색 중에 새 요청이 같은 번호로 다시 오지 않았으면 탐색 끝. 다른 번호면 다음 반복에서 다시 탐색한다.
        if (_seekTarget == frame) _seekTarget = -1;
        while (!_queue.empty())
        {
            Recycle(std::move(_queue.front()));
            _queue.pop_front();
        }

        _skipUntil = frame;
        _decodedUntil = frame - 1;
        _droppedFrom = -1;
        _droppedTo = -1;
        _lastIndex = frame - 1;
        _endOfFile = false;
        _freshSeek = true;
    }

    bool Movie::ReceiveFrames()
    {
        while (true)
        {
            int ret = avcodec_receive_frame(_codec, _frame);
            if (ret == AVERROR(EAGAIN) || ret == AVERROR_EOF) return true;
            if (ret < 0)
            {
                if (_hardware && _state.load() == HV_STATE_OPENING) return FallBackToSoftware();

                Fail("Decode error: " + AvError(ret));
                return false;
            }

            int64_t pts = _frame->best_effort_timestamp != AV_NOPTS_VALUE ? _frame->best_effort_timestamp : _frame->pts;
            // 시각이 없는 프레임은 앞 프레임 다음 번호로 센다.
            int64_t index = _lastIndex + 1;
            if (pts != AV_NOPTS_VALUE && !LocalIndex(std::llround((pts - _startPts) * _timeBase * _info.frameRate), index))
            {
                av_frame_unref(_frame);
                continue;
            }

            _lastIndex = index;

            if (_state.load() == HV_STATE_OPENING)
            {
                if (_hardware && _frame->format == AV_PIX_FMT_D3D11)
                {
                    // 표면 형식이 NV12·P010 이 아니면 소프트웨어 디코더로 다시 연다.
                    if (!DescribeHardwarePlanes()) return FallBackToSoftware();
                }
                else if (!DescribePlanes())
                {
                    av_frame_unref(_frame);
                    return false;
                }

                _firstIndex = std::max<int64_t>(index, 0);
                _state = HV_STATE_READY;
            }
            else if (_frame->format != _pixelFormat || _frame->width != _info.width || _frame->height != _info.height ||
                     (_hardware && (!_frame->hw_frames_ctx ||
                                    reinterpret_cast<AVHWFramesContext*>(_frame->hw_frames_ctx->data)->sw_format != _hwSwFormat)))
            {
                av_frame_unref(_frame);
                Fail("Pixel format or size changed during playback");
                return false;
            }

            if (index < _skipUntil)
            {
                // 목표 앞 프레임은 버리되 마지막 하나는 남겨 둔다(목표 번호의 프레임이 없는 영상에서 그 앞 그림을 보여 주려고).
                if (_seekLanding)
                {
                    av_frame_unref(_candidate);
                    av_frame_move_ref(_candidate, _frame);
                    _candidateIndex = index;
                }

                av_frame_unref(_frame);
                continue;
            }

            if (_seekLanding)
            {
                _seekLanding = false;
                bool hasCandidate = _candidate->format >= 0;
                if (index > _skipUntil && hasCandidate)
                {
                    PushFrame(_candidate, _candidateIndex);
                }
                else if (index > _skipUntil && _skipUntil - LoopBase(_skipUntil) > _firstIndex && _seekBackoff < MaxSeekBackoff)
                {
                    // 탐색한 키프레임이 목표보다 뒤였다. 더 앞에서 다시 탐색한다.
                    _seekBackoff++;
                    av_frame_unref(_frame);
                    std::lock_guard<std::mutex> lock(_mutex);
                    if (_seekTarget < 0) _seekTarget = _skipUntil;
                    return true;
                }
                else if (index > _skipUntil)
                {
                    // 앞에서 다시 탐색해도 목표 앞 프레임을 찾지 못했다. 목표부터 이 프레임 앞까지는 이 프레임으로 본다.
                    std::lock_guard<std::mutex> lock(_mutex);
                    _holeFrom = _skipUntil;
                    _holeTo = index;
                }

                av_frame_unref(_candidate);
            }

            PushFrame(_frame, index);
            av_frame_unref(_frame);
        }
    }

    void Movie::PushFrame(const AVFrame* frame, int64_t index)
    {
        std::unique_ptr<DecodedFrame> decoded = TakeFromPool();
        decoded->index = index;
        // 아래에서 위로 저장된 그림(음수 줄 간격)은 그대로 올릴 수 없어 바로 세워 복사한다.
        bool isTopDown = true;
        for (int32_t p = 0; p < _info.planeCount; p++) isTopDown = isTopDown && frame->linesize[p] >= 0;
        if (isTopDown || frame->format == AV_PIX_FMT_D3D11)
        {
            // 디코더가 내놓은 그림을 복사하지 않고 붙잡아 둔다. 렌더 스레드가 텍스처로 올린 뒤 놓는다.
            if (!decoded->source) decoded->source = av_frame_alloc();
            if (!decoded->source || av_frame_ref(decoded->source, frame) < 0)
            {
                av_frame_free(&decoded->source);
                ReturnToPool(std::move(decoded));
                return;
            }

            for (int32_t p = 0; p < _info.planeCount; p++) decoded->pitch[p] = decoded->source->linesize[p];
            EnqueueFrame(std::move(decoded));
            return;
        }

        // 다시 쓰는 칸이면 빈 참조가 남아 있으므로 지워 평면을 올리게 한다.
        av_frame_free(&decoded->source);
        for (int32_t p = 0; p < _info.planeCount; p++)
        {
            const PlaneDesc& plane = _planes[p];
            int32_t rowBytes = plane.width * plane.bytesPerPixel;
            size_t size = static_cast<size_t>(rowBytes) * plane.height;
            if (decoded->planes[p].size() < size) decoded->planes[p].resize(size);
            decoded->pitch[p] = rowBytes;
            decoded->rows[p] = plane.height;
            const uint8_t* src = frame->data[p];
            uint8_t* dst = decoded->planes[p].data();
            for (int32_t y = 0; y < plane.height; y++)
            {
                std::memcpy(dst + static_cast<size_t>(y) * rowBytes, src + static_cast<ptrdiff_t>(y) * frame->linesize[p], rowBytes);
            }
        }

        EnqueueFrame(std::move(decoded));
    }

    void Movie::EnqueueFrame(std::unique_ptr<DecodedFrame> frame)
    {
        std::lock_guard<std::mutex> lock(_mutex);
        // 탐색 요청이 들어왔으면 그 전 위치의 프레임은 버린다.
        if (_seekTarget >= 0)
        {
            Recycle(std::move(frame));
            return;
        }

        _decodedUntil = std::max(_decodedUntil, frame->index);
        // 큐의 마지막 그림과 이 그림이 모두 요청한 번호 이하면 앞의 것은 올라갈 일이 없다(렌더 스레드는 요청 이하에서 가장 늦은 것만 올림).
        // 바로 빼서, 뒤처졌거나 앞으로 건너뛸 때 지난 그림이 큐를 채워 렌더 이벤트마다 큐 크기만큼만 따라잡는 일이 없게 한다.
        // 번호가 거꾸로 온 그림은 빼지 않고, 같은 번호(시각이 촘촘한 영상)는 바꿔 넣기만 하고 빠진 것으로 적지 않는다.
        if (!_queue.empty() && frame->index <= _requested.load() && _queue.back()->index <= frame->index)
        {
            int64_t dropped = _queue.back()->index;
            if (dropped < frame->index)
            {
                _droppedFrom = _droppedFrom < 0 ? dropped : std::min(_droppedFrom, dropped);
                _droppedTo = std::max(_droppedTo, dropped);
            }

            Recycle(std::move(_queue.back()));
            _queue.pop_back();
        }

        _queue.push_back(std::move(frame));
    }

    bool Movie::DescribeHap(const AVPacket* packet)
    {
        if (!hap::Describe(packet->data, static_cast<size_t>(packet->size), _hap))
        {
            Fail("Unsupported HAP texture format");
            return false;
        }

        // 블록 압축 텍스처는 가로·세로가 4의 배수여야 해서 올려 만든다. 셰이더가 실제 크기만큼만 읽는다.
        int32_t width = _format->streams[_videoStream]->codecpar->width;
        int32_t height = _format->streams[_videoStream]->codecpar->height;
        if (width <= 0 || height <= 0)
        {
            Fail("Invalid HAP frame size");
            return false;
        }

        for (int32_t i = 0; i < _hap.textureCount; i++)
        {
            PlaneDesc& plane = _planes[i];
            plane.format = static_cast<DXGI_FORMAT>(_hap.dxgiFormat[i]);
            plane.width = (width + 3) & ~3;
            plane.height = (height + 3) & ~3;
            plane.bytesPerPixel = _hap.blockBytes[i]; // HAP 은 4×4 블록 하나의 바이트 수
        }

        _info.width = width;
        _info.height = height;
        _info.layout = HV_LAYOUT_COMPRESSED;
        _info.planeCount = _hap.textureCount;
        _info.bitDepth = 8;
        _info.chromaShiftX = 0;
        _info.chromaShiftY = 0;
        _info.hasAlpha = _hap.hasAlpha ? 1 : 0;
        _info.colorMatrix = HV_MATRIX_BT709;
        _info.fullRange = 1;
        _info.hardwareDecoding = 0;
        _info.hapFormat = _hap.format;
        return true;
    }

    bool Movie::DecodeHapPacket(const AVPacket* packet)
    {
        // HAP 은 모든 프레임이 키프레임이라 패킷 하나가 그림 하나다. 편집 목록으로 잘린 앞부분 패킷은 보이지 않는다.
        if (packet->flags & AV_PKT_FLAG_DISCARD) return true;
        int64_t pts = packet->pts != AV_NOPTS_VALUE ? packet->pts : packet->dts;
        int64_t index = _lastIndex + 1;
        if (pts != AV_NOPTS_VALUE && !LocalIndex(std::llround((pts - _startPts) * _timeBase * _info.frameRate), index)) return true;
        _lastIndex = index;

        // 형식은 첫 패킷에서 정하고, 그 패킷을 실제로 풀었을 때 준비된 것으로 본다.
        bool opening = _state.load() == HV_STATE_OPENING;
        if (opening && !DescribeHap(packet)) return false;

        std::unique_ptr<DecodedFrame> frame = TakeFromPool();
        frame->index = index;
        uint8_t* dst[hap::MaxTextures] = {};
        size_t expected[hap::MaxTextures] = {};
        for (int32_t i = 0; i < _hap.textureCount; i++)
        {
            const PlaneDesc& plane = _planes[i];
            int32_t pitch = plane.width / 4 * plane.bytesPerPixel;
            int32_t rows = plane.height / 4;
            expected[i] = static_cast<size_t>(pitch) * static_cast<size_t>(rows);
            if (frame->planes[i].size() < expected[i]) frame->planes[i].resize(expected[i]);
            frame->pitch[i] = pitch;
            frame->rows[i] = rows;
            dst[i] = frame->planes[i].data();
        }

        if (!hap::Unpack(packet->data, static_cast<size_t>(packet->size), _hap, dst, expected))
        {
            // 깨진 프레임은 건너뛴다(앞 그림이 남음). 하나도 풀지 못하면 끝에서 "No video frames" 로 실패한다.
            ReturnToPool(std::move(frame));
            return true;
        }

        if (opening)
        {
            _firstIndex = std::max<int64_t>(index, 0);
            _state = HV_STATE_READY;
        }

        if (index < _skipUntil)
        {
            // 목표 앞 프레임은 마지막 하나만 남겨 둔다(목표 번호의 프레임이 없는 영상).
            if (_seekLanding)
            {
                if (_hapCandidate) ReturnToPool(std::move(_hapCandidate));
                _hapCandidate = std::move(frame);
            }
            else
            {
                ReturnToPool(std::move(frame));
            }

            return true;
        }

        if (_seekLanding)
        {
            _seekLanding = false;
            if (index > _skipUntil && _hapCandidate)
            {
                EnqueueFrame(std::move(_hapCandidate));
            }
            else if (index > _skipUntil)
            {
                // 목표 앞 프레임이 없다. 목표부터 이 프레임 앞까지는 이 프레임으로 본다.
                std::lock_guard<std::mutex> lock(_mutex);
                _holeFrom = _skipUntil;
                _holeTo = index;
            }

            if (_hapCandidate) ReturnToPool(std::move(_hapCandidate));
        }

        EnqueueFrame(std::move(frame));
        return true;
    }

    std::unique_ptr<DecodedFrame> Movie::TakeFromPool()
    {
        std::lock_guard<std::mutex> lock(_mutex);
        if (_pool.empty()) return std::make_unique<DecodedFrame>();
        std::unique_ptr<DecodedFrame> frame = std::move(_pool.back());
        _pool.pop_back();
        return frame;
    }

    void Movie::ReturnToPool(std::unique_ptr<DecodedFrame> frame)
    {
        std::lock_guard<std::mutex> lock(_mutex);
        Recycle(std::move(frame));
    }

    void Movie::Recycle(std::unique_ptr<DecodedFrame> frame)
    {
        // 붙잡은 그림은 바로 놓아 디코더가 다시 쓰게 한다(풀에 든 채로 붙잡고 있으면 하드웨어 디코더의 표면이 모자람).
        if (frame->source) av_frame_unref(frame->source);
        _pool.push_back(std::move(frame));
    }

    void Movie::Fail(const std::string& message)
    {
        {
            std::lock_guard<std::mutex> lock(_mutex);
            _error = message;
        }
        _state = HV_STATE_ERROR;
    }

    bool Movie::EnsureTextures(ID3D11Device* device)
    {
        if (_texturesFailed) return false;
        if (_textures[0]) return true;

        if (_info.hardwareDecoding)
        {
            // NV12·P010 텍스처 하나에 평면마다 뷰를 만든다(밝기 R8·R16, 색차 R8G8·R16G16).
            D3D11_TEXTURE2D_DESC desc = {};
            desc.Width = static_cast<UINT>(_info.width);
            desc.Height = static_cast<UINT>(_info.height);
            desc.MipLevels = 1;
            desc.ArraySize = 1;
            desc.Format = _hwFormat;
            desc.SampleDesc.Count = 1;
            desc.Usage = D3D11_USAGE_DEFAULT;
            desc.BindFlags = D3D11_BIND_SHADER_RESOURCE;
            bool ok = SUCCEEDED(device->CreateTexture2D(&desc, nullptr, &_textures[0]));
            for (int32_t p = 0; ok && p < _info.planeCount; p++)
            {
                D3D11_SHADER_RESOURCE_VIEW_DESC view = {};
                view.Format = _planes[p].format;
                view.ViewDimension = D3D11_SRV_DIMENSION_TEXTURE2D;
                view.Texture2D.MipLevels = 1;
                ok = SUCCEEDED(device->CreateShaderResourceView(_textures[0], &view, &_views[p]));
            }

            if (!ok)
            {
                ReleaseTextures();
                _texturesFailed = true;
                Fail("Cannot create hardware decoding textures");
                return false;
            }

            return true;
        }

        for (int32_t p = 0; p < _info.planeCount; p++)
        {
            D3D11_TEXTURE2D_DESC desc = {};
            desc.Width = static_cast<UINT>(_planes[p].width);
            desc.Height = static_cast<UINT>(_planes[p].height);
            desc.MipLevels = 1;
            desc.ArraySize = 1;
            desc.Format = _planes[p].format;
            desc.SampleDesc.Count = 1;
            desc.Usage = D3D11_USAGE_DEFAULT;
            desc.BindFlags = D3D11_BIND_SHADER_RESOURCE;
            if (FAILED(device->CreateTexture2D(&desc, nullptr, &_textures[p])) ||
                FAILED(device->CreateShaderResourceView(_textures[p], nullptr, &_views[p])))
            {
                ReleaseTextures();
                _texturesFailed = true;
                Fail("Cannot create plane textures");
                return false;
            }
        }

        return true;
    }

    void Movie::CloseFile()
    {
        ClearPendingVideo();
        if (_packet) av_packet_free(&_packet);
        if (_frame) av_frame_free(&_frame);
        if (_candidate) av_frame_free(&_candidate);
        if (_audioFrame) av_frame_free(&_audioFrame);
        if (_codec) avcodec_free_context(&_codec);
        av_buffer_unref(&_hwDevice);
        if (_audioCodec) avcodec_free_context(&_audioCodec);
        swr_free(&_swr);
        if (_format) avformat_close_input(&_format);
    }
}
