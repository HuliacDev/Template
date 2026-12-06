// Unity 네이티브 플러그인 진입점과 C#에 내보내는 함수.
// 영상마다 Movie 하나를 만들고 번호로 찾는다. 텍스처 갱신과 해제는 렌더 스레드(GL.IssuePluginEvent)에서 한다.
#include <algorithm>
#include <atomic>
#include <climits>
#include <cstring>
#include <exception>
#include <memory>
#include <mutex>
#include <unordered_map>
#include <vector>

#include <d3d11.h>

#include "IUnityGraphics.h"
#include "IUnityGraphicsD3D11.h"
#include "IUnityInterface.h"

#include "hv_api.h"
#include "movie.h"

namespace
{
    IUnityInterfaces* g_unity = nullptr;
    IUnityGraphics* g_graphics = nullptr;
    // 메인 스레드(장치 이벤트)가 쓰고 렌더 스레드가 읽는다.
    std::atomic<ID3D11Device*> g_device{nullptr};

    std::mutex g_lock;
    std::unordered_map<int32_t, std::shared_ptr<hv::Movie>> g_movies;
    // 닫았지만 텍스처를 아직 렌더 스레드에서 놓지 않은 영상(번호별).
    // C#이 닫은 뒤 보내는 렌더 이벤트(-번호)에서 놓는다. 그 이벤트는 닫기 전에 보낸 그리기 명령보다 뒤에 실행되므로,
    // 다른 영상의 이벤트에서 놓으면 아직 실행되지 않은 그리기 명령이 놓인 텍스처를 쓸 수 있다.
    std::unordered_map<int32_t, std::shared_ptr<hv::Movie>> g_closed;
    int32_t g_nextId = 1;

    std::shared_ptr<hv::Movie> Find(int32_t id)
    {
        std::lock_guard<std::mutex> lock(g_lock);
        auto it = g_movies.find(id);
        return it != g_movies.end() ? it->second : nullptr;
    }

    // 렌더 스레드: 닫은 영상 하나의 텍스처를 놓고 지운다.
    void ReleaseClosed(int32_t id)
    {
        std::shared_ptr<hv::Movie> movie;
        {
            std::lock_guard<std::mutex> lock(g_lock);
            auto it = g_closed.find(id);
            if (it == g_closed.end()) return;
            movie = std::move(it->second);
            g_closed.erase(it);
        }

        movie->ReleaseTextures();
    }

    // 렌더 스레드: 닫은 영상의 텍스처를 모두 놓는다(장치 종료).
    void ReleaseAllClosed()
    {
        std::unordered_map<int32_t, std::shared_ptr<hv::Movie>> closed;
        {
            std::lock_guard<std::mutex> lock(g_lock);
            closed.swap(g_closed);
        }

        for (auto& pair : closed) pair.second->ReleaseTextures();
    }

    void UNITY_INTERFACE_API OnGraphicsDeviceEvent(UnityGfxDeviceEventType eventType)
    {
        try
        {
            if (eventType == kUnityGfxDeviceEventInitialize)
            {
                g_device = nullptr;
                if (g_graphics->GetRenderer() == kUnityGfxRendererD3D11)
                {
                    IUnityGraphicsD3D11* d3d11 = g_unity->Get<IUnityGraphicsD3D11>();
                    if (d3d11) g_device = d3d11->GetDevice();
                }
            }
            else if (eventType == kUnityGfxDeviceEventShutdown)
            {
                ReleaseAllClosed();
                std::vector<std::shared_ptr<hv::Movie>> movies;
                {
                    std::lock_guard<std::mutex> lock(g_lock);
                    for (auto& pair : g_movies) movies.push_back(pair.second);
                }

                for (std::shared_ptr<hv::Movie>& movie : movies) movie->ReleaseTextures();
                hv::ReleaseSharedHardware();
                g_device = nullptr;
            }
        }
        catch (...)
        {
        }
    }

    void UNITY_INTERFACE_API OnRenderEvent(int eventId)
    {
        try
        {
            // 음수 번호: 그 영상을 닫은 뒤 보낸 이벤트. 그 영상의 텍스처만 놓는다.
            if (eventId < 0)
            {
                if (eventId != INT_MIN) ReleaseClosed(-eventId);
                return;
            }

            ID3D11Device* device = g_device.load();
            if (eventId == 0 || !device) return;

            std::shared_ptr<hv::Movie> movie = Find(eventId);
            if (movie) movie->RenderUpdate(device);
        }
        catch (...)
        {
            // 렌더 스레드에서 예외가 새면 앱이 끝나므로 삼킨다. 오류는 Movie 가 상태로 남긴다.
        }
    }
}

extern "C" void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API UnityPluginLoad(IUnityInterfaces* unityInterfaces)
{
    if (!unityInterfaces) return;

    g_unity = unityInterfaces;
    g_graphics = unityInterfaces->Get<IUnityGraphics>();
    if (!g_graphics) return;

    g_graphics->RegisterDeviceEventCallback(OnGraphicsDeviceEvent);
    OnGraphicsDeviceEvent(kUnityGfxDeviceEventInitialize);
}

extern "C" void UNITY_INTERFACE_EXPORT UNITY_INTERFACE_API UnityPluginUnload()
{
    try
    {
        if (g_graphics) g_graphics->UnregisterDeviceEventCallback(OnGraphicsDeviceEvent);

        std::unordered_map<int32_t, std::shared_ptr<hv::Movie>> movies;
        std::unordered_map<int32_t, std::shared_ptr<hv::Movie>> closed;
        {
            std::lock_guard<std::mutex> lock(g_lock);
            movies.swap(g_movies);
            closed.swap(g_closed);
        }

        for (auto& pair : movies) pair.second->Stop();
        hv::ReleaseSharedHardware();
        hv::hap::Shutdown();
    }
    catch (...)
    {
    }

    g_graphics = nullptr;
    g_unity = nullptr;
    g_device = nullptr;
}

HV_API int32_t HV_GetVersion()
{
    return HV_VERSION;
}

HV_API int32_t HV_Open(const char* utf8Path, int32_t flags, int32_t audioSampleRate, int32_t audioChannels)
{
    if (!utf8Path) return 0;

    try
    {
        std::shared_ptr<hv::Movie> movie = std::make_shared<hv::Movie>(utf8Path, flags, audioSampleRate, audioChannels, g_device.load());
        int32_t id;
        {
            std::lock_guard<std::mutex> lock(g_lock);
            id = g_nextId;
            g_nextId = g_nextId == INT32_MAX ? 1 : g_nextId + 1;
            g_movies[id] = movie;
        }

        try
        {
            movie->Start();
        }
        catch (...)
        {
            std::lock_guard<std::mutex> lock(g_lock);
            g_movies.erase(id);
            return 0;
        }

        return id;
    }
    catch (...)
    {
        return 0;
    }
}

HV_API void HV_Close(int32_t id)
{
    try
    {
        // 번호 표에서 닫은 표로 한 번에 옮긴다(그 사이 장치 종료가 와도 텍스처를 놓게).
        // 텍스처는 C#이 닫은 뒤 보내는 렌더 이벤트(-id)에서 놓고, 작업 스레드는 바로 멈춘다.
        std::shared_ptr<hv::Movie> movie;
        {
            std::lock_guard<std::mutex> lock(g_lock);
            auto it = g_movies.find(id);
            if (it == g_movies.end()) return;
            movie = it->second;
            g_closed[id] = movie;
            g_movies.erase(it);
        }

        movie->Stop();
        movie->ReleaseDecoder();
    }
    catch (...)
    {
    }
}

HV_API int32_t HV_GetState(int32_t id)
{
    try
    {
        std::shared_ptr<hv::Movie> movie = Find(id);
        return movie ? movie->State() : HV_STATE_ERROR;
    }
    catch (...)
    {
        return HV_STATE_ERROR;
    }
}

HV_API int32_t HV_GetInfo(int32_t id, HvInfo* info)
{
    if (!info) return 0;

    try
    {
        std::shared_ptr<hv::Movie> movie = Find(id);
        return movie && movie->GetInfo(*info) ? 1 : 0;
    }
    catch (...)
    {
        return 0;
    }
}

HV_API int32_t HV_GetStatus(int32_t id, HvStatus* status)
{
    if (!status) return 0;

    try
    {
        std::shared_ptr<hv::Movie> movie = Find(id);
        if (!movie) return 0;
        movie->GetStatus(*status);
        return 1;
    }
    catch (...)
    {
        return 0;
    }
}

HV_API int32_t HV_GetError(int32_t id, char* buffer, int32_t bufferSize)
{
    if (!buffer || bufferSize <= 0) return 0;

    try
    {
        std::shared_ptr<hv::Movie> movie = Find(id);
        std::string error = movie ? movie->Error() : std::string("Unknown movie id");
        int32_t length = static_cast<int32_t>(std::min<size_t>(error.size(), static_cast<size_t>(bufferSize - 1)));
        std::memcpy(buffer, error.data(), static_cast<size_t>(length));
        buffer[length] = '\0';
        return length;
    }
    catch (...)
    {
        buffer[0] = '\0';
        return 0;
    }
}

HV_API void HV_RequestFrame(int32_t id, int64_t frame)
{
    try
    {
        std::shared_ptr<hv::Movie> movie = Find(id);
        if (movie) movie->RequestFrame(frame);
    }
    catch (...)
    {
    }
}

HV_API int32_t HV_GetPlaneViews(int32_t id, void** views, int32_t viewCount)
{
    try
    {
        std::shared_ptr<hv::Movie> movie = Find(id);
        return movie ? movie->GetPlaneViews(views, viewCount) : 0;
    }
    catch (...)
    {
        return 0;
    }
}

HV_API void* HV_GetRenderEventFunc()
{
    return reinterpret_cast<void*>(&OnRenderEvent);
}

HV_API void HV_SetClock(int32_t id, double time, double rate, double latency)
{
    try
    {
        std::shared_ptr<hv::Movie> movie = Find(id);
        if (movie) movie->SetClock(time, rate, latency);
    }
    catch (...)
    {
    }
}

HV_API void HV_SetAudioGain(int32_t id, float gain)
{
    try
    {
        std::shared_ptr<hv::Movie> movie = Find(id);
        if (movie) movie->SetAudioGain(gain);
    }
    catch (...)
    {
    }
}

HV_API void HV_SetLoop(int32_t id, int32_t loop)
{
    try
    {
        std::shared_ptr<hv::Movie> movie = Find(id);
        if (movie) movie->SetLoop(loop != 0);
    }
    catch (...)
    {
    }
}

HV_API int32_t HV_ReadAudio(int32_t id, float* buffer, int32_t frames, int32_t channels)
{
    try
    {
        // 닫은 영상이면 무음.
        std::shared_ptr<hv::Movie> movie = Find(id);
        if (movie) return movie->ReadAudio(buffer, frames, channels);
        if (buffer && frames > 0 && channels > 0) std::memset(buffer, 0, sizeof(float) * static_cast<size_t>(frames) * static_cast<size_t>(channels));
        return 0;
    }
    catch (...)
    {
        return 0;
    }
}
