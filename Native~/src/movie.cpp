#include "movie.h"

#include <algorithm>
#include <cmath>
#include <cstdio>
#include <cstring>

extern "C"
{
#include <libavcodec/avcodec.h>
#include <libavformat/avformat.h>
#include <libavutil/dict.h>
#include <libavutil/pixdesc.h>
}

namespace hv
{
    namespace
    {
        // 디코더 위치보다 이만큼(초) 넘게 앞으로 건너뛰면 이어서 디코딩하지 않고 탐색한다.
        constexpr double ForwardSeekSeconds = 1.0;
        // 탐색한 키프레임이 목표보다 뒤에 떨어지면 이만큼(초)씩 앞에서 다시 탐색한다(최대 횟수).
        constexpr double SeekBackoffSeconds = 1.0;
        constexpr int32_t MaxSeekBackoff = 3;

        std::string AvError(int code)
        {
            char buffer[AV_ERROR_MAX_STRING_SIZE] = {};
            av_strerror(code, buffer, sizeof(buffer));
            return buffer;
        }

        // VP8·VP9 알파 WebM 은 FFmpeg 기본 디코더가 알파를 버리므로 libvpx 로, AV1 소프트웨어 디코딩은 dav1d 로 연다.
        const AVCodec* FindDecoder(const AVStream* stream)
        {
            const AVCodecParameters* par = stream->codecpar;
            const AVDictionaryEntry* alpha = av_dict_get(stream->metadata, "alpha_mode", nullptr, 0);
            bool hasAlpha = alpha && std::strcmp(alpha->value, "1") == 0;
            if (par->codec_id == AV_CODEC_ID_VP8 && hasAlpha) return avcodec_find_decoder_by_name("libvpx");
            if (par->codec_id == AV_CODEC_ID_VP9 && hasAlpha) return avcodec_find_decoder_by_name("libvpx-vp9");
            if (par->codec_id == AV_CODEC_ID_AV1) return avcodec_find_decoder_by_name("libdav1d");
            return avcodec_find_decoder(par->codec_id);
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

    Movie::Movie(std::string path, int32_t flags) : _path(std::move(path)), _flags(flags)
    {
    }

    Movie::~Movie()
    {
        Stop();
        ReleaseTextures();
        CloseFile();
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
                int64_t forwardLimit = _decodedUntil + static_cast<int64_t>(ForwardSeekSeconds * _info.frameRate);
                // 요청이 큐·앞으로 디코딩할 범위보다 앞이면 탐색한다. 다만 올라온 그림과 큐 사이(프레임이 빈 영상)는 올라온 그림을 그대로 쓴다.
                bool inGap = presented >= 0 && presented <= frame;
                bool behind = frame < lowest && !inGap;
                bool farAhead = frame > forwardLimit && frame < _info.frameCount;
                if (behind || farAhead)
                {
                    _seekTarget = frame;
                    wake = true;
                }
            }
        }

        if (wake) _wake.notify_all();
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
                _pool.push_back(std::move(_queue.front()));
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
        for (int32_t i = 0; i < _info.planeCount; i++)
        {
            context->UpdateSubresource(_textures[i], 0, nullptr, show->planes[i].data(), static_cast<UINT>(show->pitch[i]), 0);
        }
        context->Release();

        ReturnToPool(std::move(show));
        UpdateSettled(requested);
        _wake.notify_all();
    }

    int64_t Movie::MapRequest(int64_t frame) const
    {
        // 첫 프레임 앞과 탐색으로 찾지 못한 빈 구간은 그 뒤의 첫 프레임으로 본다(같은 번호로 탐색을 되풀이하지 않게).
        frame = std::max(frame, _firstIndex);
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
        bool settled = _seekTarget < 0 && !_freshSeek && presented >= 0 &&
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
        const AVCodec* decoder = FindDecoder(stream);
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

        ret = avcodec_parameters_to_context(_codec, stream->codecpar);
        if (ret < 0)
        {
            Fail("Cannot read codec parameters: " + AvError(ret));
            return false;
        }

        _codec->thread_count = 0;
        _codec->thread_type = FF_THREAD_FRAME | FF_THREAD_SLICE;
        ret = avcodec_open2(_codec, decoder, nullptr);
        if (ret < 0)
        {
            Fail(std::string("Cannot open decoder ") + decoder->name + ": " + AvError(ret));
            return false;
        }

        AVRational rate = av_guess_frame_rate(_format, stream, nullptr);
        double frameRate = rate.num > 0 && rate.den > 0 ? av_q2d(rate) : 30.0;
        double duration = 0;
        if (stream->duration != AV_NOPTS_VALUE) duration = stream->duration * av_q2d(stream->time_base);
        else if (_format->duration != AV_NOPTS_VALUE) duration = _format->duration / static_cast<double>(AV_TIME_BASE);

        _timeBase = av_q2d(stream->time_base);
        _startPts = stream->start_time != AV_NOPTS_VALUE ? stream->start_time : 0;
        _info.duration = duration;
        _info.frameRate = frameRate;
        _info.frameCount = stream->nb_frames > 0 ? stream->nb_frames : static_cast<int64_t>(std::llround(duration * frameRate));
        _info.width = stream->codecpar->width;
        _info.height = stream->codecpar->height;
        _info.hasAudio = av_find_best_stream(_format, AVMEDIA_TYPE_AUDIO, -1, -1, nullptr, 0) >= 0 ? 1 : 0;
        std::snprintf(_info.codecName, sizeof(_info.codecName), "%s", decoder->name);

        _frame = av_frame_alloc();
        _candidate = av_frame_alloc();
        _packet = av_packet_alloc();
        if (!_frame || !_candidate || !_packet)
        {
            Fail("Out of memory");
            return false;
        }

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
            {
                std::unique_lock<std::mutex> lock(_mutex);
                _wake.wait(lock, [this] { return !_running || _seekTarget >= 0 || (_queue.size() < QueueCapacity && !_endOfFile); });
                if (!_running) return;
                seek = _seekTarget;
            }

            if (seek >= 0)
            {
                Seek(seek);
                continue;
            }

            int ret = av_read_frame(_format, _packet);
            if (ret == AVERROR_EOF || ret == AVERROR(EIO))
            {
                avcodec_send_packet(_codec, nullptr);
                if (!ReceiveFrames()) return;
                if (_state.load() == HV_STATE_OPENING)
                {
                    // 그림을 하나도 얻지 못하고 파일이 끝났다.
                    Fail("No video frames");
                    return;
                }

                // 목표가 마지막 프레임 뒤였으면 남겨 둔 마지막 프레임을 보여 준다.
                if (_seekLanding && _candidate->format >= 0) PushFrame(_candidate, _candidateIndex);
                _seekLanding = false;
                av_frame_unref(_candidate);
                std::lock_guard<std::mutex> lock(_mutex);
                _endOfFile = true;
                // 탐색 뒤 올릴 그림이 하나도 없으면 지금 그림을 그대로 둔 채 끝난 것으로 본다.
                if (_queue.empty()) _freshSeek = false;
                continue;
            }

            if (ret < 0)
            {
                Fail("Read error: " + AvError(ret));
                return;
            }

            if (_packet->stream_index == _videoStream)
            {
                ret = avcodec_send_packet(_codec, _packet);
                if (ret < 0 && ret != AVERROR(EAGAIN) && ret != AVERROR_INVALIDDATA)
                {
                    av_packet_unref(_packet);
                    Fail("Decode error: " + AvError(ret));
                    return;
                }
            }

            av_packet_unref(_packet);
            if (!ReceiveFrames()) return;
        }
    }

    void Movie::Seek(int64_t frame)
    {
        if (frame != _backoffTarget)
        {
            _backoffTarget = frame;
            _seekBackoff = 0;
        }

        double seconds = std::max(0.0, frame / _info.frameRate - _seekBackoff * SeekBackoffSeconds);
        int64_t timestamp = _startPts + static_cast<int64_t>(seconds / _timeBase);
        av_seek_frame(_format, _videoStream, timestamp, AVSEEK_FLAG_BACKWARD);
        avcodec_flush_buffers(_codec);
        av_frame_unref(_candidate);
        _seekLanding = true;

        std::lock_guard<std::mutex> lock(_mutex);
        // 탐색 중에 새 요청이 같은 번호로 다시 오지 않았으면 탐색 끝. 다른 번호면 다음 반복에서 다시 탐색한다.
        if (_seekTarget == frame) _seekTarget = -1;
        while (!_queue.empty())
        {
            _pool.push_back(std::move(_queue.front()));
            _queue.pop_front();
        }

        _skipUntil = frame;
        _decodedUntil = frame - 1;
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
                Fail("Decode error: " + AvError(ret));
                return false;
            }

            int64_t pts = _frame->best_effort_timestamp != AV_NOPTS_VALUE ? _frame->best_effort_timestamp : _frame->pts;
            // 시각이 없는 프레임은 앞 프레임 다음 번호로 센다.
            int64_t index = pts != AV_NOPTS_VALUE ? std::llround((pts - _startPts) * _timeBase * _info.frameRate) : _lastIndex + 1;
            _lastIndex = index;

            if (_state.load() == HV_STATE_OPENING)
            {
                if (!DescribePlanes())
                {
                    av_frame_unref(_frame);
                    return false;
                }

                _firstIndex = std::max<int64_t>(index, 0);
                _state = HV_STATE_READY;
            }
            else if (_frame->format != _pixelFormat || _frame->width != _info.width || _frame->height != _info.height)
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
                else if (index > _skipUntil && _skipUntil > _firstIndex && _seekBackoff < MaxSeekBackoff)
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

        std::lock_guard<std::mutex> lock(_mutex);
        if (_seekTarget >= 0)
        {
            _pool.push_back(std::move(decoded));
            return;
        }

        _decodedUntil = std::max(_decodedUntil, index);
        _queue.push_back(std::move(decoded));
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
        if (_packet) av_packet_free(&_packet);
        if (_frame) av_frame_free(&_frame);
        if (_candidate) av_frame_free(&_candidate);
        if (_codec) avcodec_free_context(&_codec);
        if (_format) avformat_close_input(&_format);
    }
}
