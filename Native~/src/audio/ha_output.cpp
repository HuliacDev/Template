// HuliacAudio.dll: 출력 장치 목록과, 고른 장치로 소리를 내보내는 출력(WASAPI 공유 모드).
// 소리는 Unity 오디오 스레드가 HA_Write 로 링 버퍼에 넣고, 출력마다 하나인 작업 스레드가 장치 버퍼로 옮긴다.
// Unity 오디오 시계(기본 장치)와 고른 장치의 시계는 조금씩 어긋나므로, 버퍼에 쌓인 양을 보고 한 프레임씩 버리거나 되풀이해 맞춘다.
#include "ha_api.h"

#include <windows.h>
#include <avrt.h>
#include <audioclient.h>
#include <mmdeviceapi.h>
#include <propsys.h>

#include <algorithm>
#include <atomic>
#include <cstring>
#include <mutex>
#include <string>
#include <thread>
#include <vector>

namespace
{
    // {a45c254e-df1c-4efd-8020-67d146a850e0}, 14 (functiondiscoverykeys_devpkey.h 의 PKEY_Device_FriendlyName)
    const PROPERTYKEY FriendlyNameKey = {{0xa45c254e, 0xdf1c, 0x4efd, {0x80, 0x20, 0x67, 0xd1, 0x46, 0xa8, 0x50, 0xe0}}, 14};
    // KSDATAFORMAT_SUBTYPE_IEEE_FLOAT
    const GUID FloatSubtype = {0x00000003, 0x0000, 0x0010, {0x80, 0x00, 0x00, 0xaa, 0x00, 0x38, 0x9b, 0x71}};

    constexpr int MaxOutputs = 32;
    constexpr REFERENCE_TIME DeviceBufferDuration = 300000; // 30ms(100ns 단위)
    constexpr DWORD ReconnectWaitMs = 1000;

    struct DeviceInfo
    {
        std::u16string id;
        std::u16string name;
    };

    std::mutex g_deviceMutex;
    std::vector<DeviceInfo> g_devices;
    int g_defaultDeviceIndex = -1;

    // COM 을 MTA 로 켠 작업 스레드에서 fn 을 부른다. 부르는 쪽 스레드(Unity 메인 스레드 등)의 COM 상태와 상관없게 하기 위함.
    template <typename Fn>
    void RunInMta(Fn fn)
    {
        std::thread worker([&fn]() {
            HRESULT hr = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
            fn();
            if (SUCCEEDED(hr)) CoUninitialize();
        });
        worker.join();
    }

    template <typename T>
    void SafeRelease(T*& p)
    {
        if (p)
        {
            p->Release();
            p = nullptr;
        }
    }

    DWORD ChannelMask(int channels)
    {
        switch (channels)
        {
        case 1: return SPEAKER_FRONT_CENTER;
        case 2: return SPEAKER_FRONT_LEFT | SPEAKER_FRONT_RIGHT;
        case 4: return SPEAKER_FRONT_LEFT | SPEAKER_FRONT_RIGHT | SPEAKER_BACK_LEFT | SPEAKER_BACK_RIGHT;
        case 6: return SPEAKER_FRONT_LEFT | SPEAKER_FRONT_RIGHT | SPEAKER_FRONT_CENTER | SPEAKER_LOW_FREQUENCY | SPEAKER_BACK_LEFT | SPEAKER_BACK_RIGHT;
        case 8: return SPEAKER_FRONT_LEFT | SPEAKER_FRONT_RIGHT | SPEAKER_FRONT_CENTER | SPEAKER_LOW_FREQUENCY | SPEAKER_BACK_LEFT | SPEAKER_BACK_RIGHT |
                       SPEAKER_SIDE_LEFT | SPEAKER_SIDE_RIGHT;
        default: return 0;
        }
    }

    int CopyString(const std::u16string& value, char16_t* buffer, int32_t bufferChars)
    {
        int length = static_cast<int>(value.size());
        if (buffer && bufferChars > 0)
        {
            int count = std::min(length, bufferChars - 1);
            std::memcpy(buffer, value.data(), static_cast<size_t>(count) * sizeof(char16_t));
            buffer[count] = 0;
        }
        return length;
    }

    // 출력 하나. 링 버퍼는 쓰는 쪽(오디오 스레드)과 읽는 쪽(작업 스레드)이 하나씩이라 위치만 원자적으로 둔다.
    class Output
    {
    public:
        Output(std::u16string deviceId, int sampleRate, int channels, int blockFrames)
            : _deviceId(std::move(deviceId)), _sampleRate(sampleRate), _channels(channels), _blockFrames(blockFrames),
              _capacityFrames(sampleRate), _ring(static_cast<size_t>(sampleRate) * channels)
        {
            // 멈춤 이벤트를 만들지 못하면 작업 스레드를 멈출 수 없으므로 시작하지 않는다(IsValid 가 false, 여는 쪽이 버림).
            _stopEvent = CreateEventW(nullptr, TRUE, FALSE, nullptr);
            if (_stopEvent) _thread = std::thread(&Output::Run, this);
        }

        ~Output()
        {
            if (_stopEvent) SetEvent(_stopEvent);
            if (_thread.joinable()) _thread.join();
            if (_stopEvent) CloseHandle(_stopEvent);
        }

        bool IsValid() const { return _stopEvent != nullptr; }

        int Channels() const { return _channels; }
        int State() const { return _state.load(std::memory_order_acquire); }

        int BufferedFrames() const
        {
            // 읽는 위치를 먼저 읽는다. 쓰는 위치는 늘 읽는 위치 이상이고 줄지 않으므로 다른 스레드에서 불러도 음수가 나오지 않는다.
            uint64_t r = _readPos.load(std::memory_order_acquire);
            uint64_t w = _writePos.load(std::memory_order_acquire);
            return static_cast<int>(w - r);
        }

        // 오디오 스레드. 자리가 모자라면 넘치는 뒤쪽을 버린다(장치가 없는 동안 쌓이는 경우 등).
        int Write(const float* data, int frames)
        {
            uint64_t w = _writePos.load(std::memory_order_relaxed);
            uint64_t r = _readPos.load(std::memory_order_acquire);
            int space = _capacityFrames - static_cast<int>(w - r);
            int count = std::min(frames, std::max(space, 0));
            for (int i = 0; i < count; i++)
            {
                size_t slot = static_cast<size_t>((w + i) % _capacityFrames) * _channels;
                std::memcpy(&_ring[slot], data + static_cast<size_t>(i) * _channels, sizeof(float) * _channels);
            }
            _writePos.store(w + count, std::memory_order_release);
            return count;
        }

    private:
        void Run()
        {
            HRESULT hr = CoInitializeEx(nullptr, COINIT_MULTITHREADED);
            DWORD taskIndex = 0;
            HANDLE task = AvSetMmThreadCharacteristicsW(L"Pro Audio", &taskIndex);

            while (WaitForSingleObject(_stopEvent, 0) != WAIT_OBJECT_0)
            {
                RenderUntilErrorOrStop();
                _state.store(HA_STATE_CONNECTING, std::memory_order_relaxed);
                // 장치가 없거나 사라졌으면 잠시 뒤 다시 연다(USB 장치를 다시 꽂으면 이어서 나옴).
                WaitForSingleObject(_stopEvent, ReconnectWaitMs);
            }

            if (task) AvRevertMmThreadCharacteristics(task);
            if (SUCCEEDED(hr)) CoUninitialize();
        }

        // 장치를 열어 멈추거나 오류가 날 때까지 내보낸다.
        void RenderUntilErrorOrStop()
        {
            IMMDeviceEnumerator* enumerator = nullptr;
            IMMDevice* device = nullptr;
            IAudioClient* client = nullptr;
            IAudioRenderClient* render = nullptr;
            HANDLE bufferEvent = nullptr;

            do
            {
                if (FAILED(CoCreateInstance(__uuidof(MMDeviceEnumerator), nullptr, CLSCTX_ALL, __uuidof(IMMDeviceEnumerator),
                                            reinterpret_cast<void**>(&enumerator)))) break;

                HRESULT hr = _deviceId.empty()
                    ? enumerator->GetDefaultAudioEndpoint(eRender, eConsole, &device)
                    : enumerator->GetDevice(reinterpret_cast<LPCWSTR>(_deviceId.c_str()), &device);
                if (FAILED(hr)) break;

                DWORD state = 0;
                if (FAILED(device->GetState(&state)) || state != DEVICE_STATE_ACTIVE) break;
                if (FAILED(device->Activate(__uuidof(IAudioClient), CLSCTX_ALL, nullptr, reinterpret_cast<void**>(&client)))) break;

                if (!InitializeClient(device, client)) break;

                bufferEvent = CreateEventW(nullptr, FALSE, FALSE, nullptr);
                if (!bufferEvent || FAILED(client->SetEventHandle(bufferEvent))) break;

                UINT32 bufferFrames = 0;
                if (FAILED(client->GetBufferSize(&bufferFrames))) break;
                if (FAILED(client->GetService(__uuidof(IAudioRenderClient), reinterpret_cast<void**>(&render)))) break;

                // 쌓아 둘 목표량: Unity 가 한 번에 넣는 양 두 번과 장치 버퍼 중 큰 쪽. 들쭉날쭉한 넣기 사이에도 끊기지 않을 만큼만 둔다.
                // 링 버퍼(1초)의 절반을 넘지 않게 해 아무리 큰 블록·장치 버퍼에서도 목표량에 닿을 수 있게 한다.
                _targetFrames = std::min(std::max({_blockFrames * 2, static_cast<int>(bufferFrames), _sampleRate / 50}), _capacityFrames / 2);
                _averageFill = static_cast<double>(_targetFrames);
                _isPrimed = false;

                // 시작 전에 장치 버퍼를 무음으로 채워 첫 소리가 끊기지 않게 한다.
                BYTE* data = nullptr;
                if (FAILED(render->GetBuffer(bufferFrames, &data))) break;
                render->ReleaseBuffer(bufferFrames, AUDCLNT_BUFFERFLAGS_SILENT);

                // 장치를 여는 동안(또는 장치가 빠져 있던 동안) 쌓인 소리는 버린다. 남기면 그만큼 늦게 들리거나 오래된 소리가 난다.
                _readPos.store(_writePos.load(std::memory_order_acquire), std::memory_order_release);
                if (FAILED(client->Start())) break;

                _state.store(HA_STATE_RUNNING, std::memory_order_release);
                HANDLE waits[2] = {_stopEvent, bufferEvent};
                while (true)
                {
                    DWORD result = WaitForMultipleObjects(2, waits, FALSE, 200);
                    if (result == WAIT_OBJECT_0 || result == WAIT_FAILED) break;

                    UINT32 padding = 0;
                    if (FAILED(client->GetCurrentPadding(&padding))) break;
                    UINT32 available = bufferFrames - padding;
                    if (available == 0) continue;

                    if (FAILED(render->GetBuffer(available, &data))) break;
                    Fill(reinterpret_cast<float*>(data), static_cast<int>(available));
                    if (FAILED(render->ReleaseBuffer(available, 0))) break;
                }

                client->Stop();
            } while (false);

            SafeRelease(render);
            SafeRelease(client);
            SafeRelease(device);
            SafeRelease(enumerator);
            if (bufferEvent) CloseHandle(bufferEvent);
        }

        // 장치를 공유 모드로 초기화한다. 먼저 Unity 형식(float, Unity 채널 수)을 Windows 변환에 맡겨 열고,
        // 장치가 거절하면(AUDCLNT_E_UNSUPPORTED_FORMAT 등) 장치 믹스 형식을 그대로 복사해 표본율만 Unity 값으로 바꿔 연다.
        // 두 번째 방식은 채널 수가 장치를 따르므로 _deviceChannels 에 적고 Fill 이 채널을 맞춰 넣는다.
        // 첫 시도가 실패한 IAudioClient 는 다시 Initialize 할 수 없을 수 있으므로, 두 번째 시도는 장치에서 새로 받은 것으로 한다.
        bool InitializeClient(IMMDevice* device, IAudioClient*& client)
        {
            // 장치 형식(표본율·채널 수)이 달라도 Windows 가 바꿔 주도록 변환을 켠다.
            const DWORD flags = AUDCLNT_STREAMFLAGS_EVENTCALLBACK | AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM | AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY;

            WAVEFORMATEXTENSIBLE format = {};
            format.Format.wFormatTag = WAVE_FORMAT_EXTENSIBLE;
            format.Format.nChannels = static_cast<WORD>(_channels);
            format.Format.nSamplesPerSec = static_cast<DWORD>(_sampleRate);
            format.Format.wBitsPerSample = 32;
            format.Format.nBlockAlign = static_cast<WORD>(_channels * sizeof(float));
            format.Format.nAvgBytesPerSec = format.Format.nSamplesPerSec * format.Format.nBlockAlign;
            format.Format.cbSize = sizeof(WAVEFORMATEXTENSIBLE) - sizeof(WAVEFORMATEX);
            format.Samples.wValidBitsPerSample = 32;
            format.dwChannelMask = ChannelMask(_channels);
            format.SubFormat = FloatSubtype;

            if (SUCCEEDED(client->Initialize(AUDCLNT_SHAREMODE_SHARED, flags, DeviceBufferDuration, 0,
                                             reinterpret_cast<WAVEFORMATEX*>(&format), nullptr)))
            {
                _deviceChannels = _channels;
                return true;
            }

            SafeRelease(client);
            if (FAILED(device->Activate(__uuidof(IAudioClient), CLSCTX_ALL, nullptr, reinterpret_cast<void**>(&client)))) return false;

            WAVEFORMATEX* mix = nullptr;
            if (FAILED(client->GetMixFormat(&mix)) || !mix) return false;

            // 공유 모드 믹스 형식은 거의 늘 32비트 float 다. 아니면 넣을 수 없으므로 포기한다.
            bool isFloat = mix->wBitsPerSample == 32 &&
                (mix->wFormatTag == WAVE_FORMAT_IEEE_FLOAT ||
                 (mix->wFormatTag == WAVE_FORMAT_EXTENSIBLE && mix->cbSize >= sizeof(WAVEFORMATEXTENSIBLE) - sizeof(WAVEFORMATEX) &&
                  IsEqualGUID(reinterpret_cast<WAVEFORMATEXTENSIBLE*>(mix)->SubFormat, FloatSubtype)));
            bool isInitialized = false;
            if (isFloat && mix->nChannels >= 1)
            {
                mix->nSamplesPerSec = static_cast<DWORD>(_sampleRate);
                mix->nAvgBytesPerSec = mix->nSamplesPerSec * mix->nBlockAlign;
                isInitialized = SUCCEEDED(client->Initialize(AUDCLNT_SHAREMODE_SHARED, flags, DeviceBufferDuration, 0, mix, nullptr));
                if (isInitialized) _deviceChannels = mix->nChannels;
            }

            CoTaskMemFree(mix);
            return isInitialized;
        }

        // 작업 스레드. 링 버퍼에서 frames 만큼 꺼내 out 을 채운다. 모자라면 무음으로 채우고 다시 목표량이 쌓일 때까지 기다린다.
        void Fill(float* out, int frames)
        {
            uint64_t r = _readPos.load(std::memory_order_relaxed);
            uint64_t w = _writePos.load(std::memory_order_acquire);
            int fill = static_cast<int>(w - r);

            // 장치를 다시 여는 동안 쌓인 소리 등 너무 많이 밀렸으면 목표량만 남기고 건너뛴다.
            if (fill > _targetFrames + _sampleRate / 4)
            {
                r = w - static_cast<uint64_t>(_targetFrames);
                fill = _targetFrames;
                _averageFill = fill;
            }

            if (!_isPrimed)
            {
                if (fill < _targetFrames)
                {
                    std::memset(out, 0, sizeof(float) * static_cast<size_t>(frames) * _deviceChannels);
                    _readPos.store(r, std::memory_order_release);
                    return;
                }
                _isPrimed = true;
                // 끊겼다 다시 쌓인 뒤에는 예전 평균을 버리고 지금 양에서 다시 잰다(쌓인 소리는 Start 직전에 이미 버렸음).
                _averageFill = fill;
            }

            // 시계 차이 보정: 평균으로 본 쌓인 양이 목표에서 Unity 한 번 넣는 양만큼 벗어나면 한 프레임을 버리거나 되풀이한다.
            _averageFill += (fill - _averageFill) * 0.02;
            bool dropOne = _averageFill > _targetFrames + _blockFrames && fill > frames + 1;
            bool repeatOne = _averageFill < _targetFrames - _blockFrames / 2 && fill >= frames;
            if (dropOne)
            {
                r++;
                fill--;
            }

            int written = 0;
            if (repeatOne && frames > 1)
            {
                CopyFrame(r, out);
                written = 1;
            }

            int count = std::min(frames - written, fill);
            for (int i = 0; i < count; i++)
            {
                CopyFrame(r + i, out + static_cast<size_t>(written + i) * _deviceChannels);
            }
            written += count;
            r += count;

            if (written < frames)
            {
                // 다 꺼냈는데 모자람(소리가 멈췄거나 끊김). 나머지는 무음으로 채우고 다시 쌓일 때까지 기다린다.
                std::memset(out + static_cast<size_t>(written) * _deviceChannels, 0, sizeof(float) * static_cast<size_t>(frames - written) * _deviceChannels);
                _isPrimed = false;
            }

            _readPos.store(r, std::memory_order_release);
        }

        // 한 프레임을 장치 채널 배치로 옮긴다. 채널 수가 같으면 그대로, 장치가 더 많으면 앞 채널에 넣고(모노는 왼쪽·오른쪽 둘 다) 나머지는 무음,
        // 장치가 더 적으면 앞 채널만 넣는다.
        void CopyFrame(uint64_t position, float* out) const
        {
            const float* source = &_ring[static_cast<size_t>(position % _capacityFrames) * _channels];
            if (_deviceChannels == _channels)
            {
                std::memcpy(out, source, sizeof(float) * _channels);
                return;
            }

            for (int c = 0; c < _deviceChannels; c++)
            {
                if (c < _channels) out[c] = source[c];
                else out[c] = (_channels == 1 && c == 1) ? source[0] : 0.0f;
            }
        }

        const std::u16string _deviceId;
        const int _sampleRate;
        const int _channels;
        const int _blockFrames;
        const int _capacityFrames;
        std::vector<float> _ring;
        std::atomic<uint64_t> _writePos{0};
        std::atomic<uint64_t> _readPos{0};
        std::atomic<int> _state{HA_STATE_CONNECTING};
        HANDLE _stopEvent = nullptr;
        std::thread _thread;
        // 작업 스레드만 쓰는 값
        double _averageFill = 0.0;
        int _deviceChannels = 0;
        int _targetFrames = 0;
        bool _isPrimed = false;
    };

    // 번호 칸. HA_Write 는 inUse 를 올린 뒤 output 을 읽고, 닫기는 output 을 비운 뒤 inUse 가 0 이 될 때까지 기다려 지운다.
    // 두 쪽이 서로 쓴 값을 놓치지 않도록 inUse·output 은 기본(순차 일관) 순서로 읽고 쓴다.
    struct Slot
    {
        std::atomic<Output*> output{nullptr};
        std::atomic<int32_t> handle{0};
        std::atomic<int> inUse{0};
        // 닫는 쪽이 진행 중인 호출을 기다리는 동안 이 칸을 다시 열지 않게 한다(새 출력의 호출이 기다림을 늦추지 않게).
        std::atomic<bool> isClosing{false};
    };

    Slot g_slots[MaxOutputs];
    std::mutex g_openMutex;
    int32_t g_generation = 0;

    // 번호의 아래 8비트는 칸 번호, 위는 열 때마다 올리는 세대(닫은 뒤 같은 칸을 다시 쓸 때 예전 번호가 새 출력에 닿지 않게).
    Slot* FindSlot(int32_t handle)
    {
        int index = handle & 0xFF;
        if (handle <= 0 || index >= MaxOutputs) return nullptr;
        return &g_slots[index];
    }
}

HA_API int32_t HA_GetVersion()
{
    return HA_VERSION;
}

HA_API int32_t HA_RefreshDevices()
{
    std::vector<DeviceInfo> devices;
    int defaultIndex = -1;
    bool isSuccess = false;

    RunInMta([&]() {
        IMMDeviceEnumerator* enumerator = nullptr;
        IMMDeviceCollection* collection = nullptr;
        if (FAILED(CoCreateInstance(__uuidof(MMDeviceEnumerator), nullptr, CLSCTX_ALL, __uuidof(IMMDeviceEnumerator),
                                    reinterpret_cast<void**>(&enumerator)))) return;

        std::u16string defaultId;
        IMMDevice* defaultDevice = nullptr;
        if (SUCCEEDED(enumerator->GetDefaultAudioEndpoint(eRender, eConsole, &defaultDevice)))
        {
            LPWSTR id = nullptr;
            if (SUCCEEDED(defaultDevice->GetId(&id)))
            {
                defaultId = reinterpret_cast<const char16_t*>(id);
                CoTaskMemFree(id);
            }
            SafeRelease(defaultDevice);
        }

        UINT count = 0;
        if (SUCCEEDED(enumerator->EnumAudioEndpoints(eRender, DEVICE_STATE_ACTIVE, &collection)) && SUCCEEDED(collection->GetCount(&count)))
        {
            for (UINT i = 0; i < count; i++)
            {
                IMMDevice* device = nullptr;
                if (FAILED(collection->Item(i, &device))) continue;

                DeviceInfo info;
                LPWSTR id = nullptr;
                if (SUCCEEDED(device->GetId(&id)))
                {
                    info.id = reinterpret_cast<const char16_t*>(id);
                    CoTaskMemFree(id);
                }

                IPropertyStore* store = nullptr;
                if (SUCCEEDED(device->OpenPropertyStore(STGM_READ, &store)))
                {
                    PROPVARIANT name;
                    PropVariantInit(&name);
                    if (SUCCEEDED(store->GetValue(FriendlyNameKey, &name)) && name.vt == VT_LPWSTR && name.pwszVal)
                    {
                        info.name = reinterpret_cast<const char16_t*>(name.pwszVal);
                    }
                    PropVariantClear(&name);
                    SafeRelease(store);
                }

                if (info.name.empty()) info.name = info.id;
                if (!info.id.empty())
                {
                    if (info.id == defaultId) defaultIndex = static_cast<int>(devices.size());
                    devices.push_back(std::move(info));
                }
                SafeRelease(device);
            }
            isSuccess = true;
        }

        SafeRelease(collection);
        SafeRelease(enumerator);
    });

    std::lock_guard<std::mutex> lock(g_deviceMutex);
    if (!isSuccess)
    {
        g_devices.clear();
        g_defaultDeviceIndex = -1;
        return -1;
    }

    g_devices = std::move(devices);
    g_defaultDeviceIndex = defaultIndex;
    return static_cast<int32_t>(g_devices.size());
}

HA_API int32_t HA_GetDeviceId(int32_t index, char16_t* buffer, int32_t bufferChars)
{
    std::lock_guard<std::mutex> lock(g_deviceMutex);
    if (index < 0 || index >= static_cast<int32_t>(g_devices.size())) return -1;
    return CopyString(g_devices[index].id, buffer, bufferChars);
}

HA_API int32_t HA_GetDeviceName(int32_t index, char16_t* buffer, int32_t bufferChars)
{
    std::lock_guard<std::mutex> lock(g_deviceMutex);
    if (index < 0 || index >= static_cast<int32_t>(g_devices.size())) return -1;
    return CopyString(g_devices[index].name, buffer, bufferChars);
}

HA_API int32_t HA_GetDefaultDeviceIndex()
{
    std::lock_guard<std::mutex> lock(g_deviceMutex);
    return g_defaultDeviceIndex;
}

HA_API int32_t HA_OpenOutput(const char16_t* deviceId, int32_t sampleRate, int32_t channels, int32_t blockFrames)
{
    if (sampleRate < 8000 || sampleRate > 384000 || channels < 1 || channels > 8 || blockFrames < 1 || blockFrames > sampleRate / 4) return 0;

    std::lock_guard<std::mutex> lock(g_openMutex);
    for (int i = 0; i < MaxOutputs; i++)
    {
        Slot& slot = g_slots[i];
        if (slot.output.load(std::memory_order_acquire) || slot.isClosing.load()) continue;

        g_generation = (g_generation + 1) & 0x7FFFFF;
        if (g_generation == 0) g_generation = 1;
        int32_t handle = (g_generation << 8) | i;

        Output* output = new Output(deviceId ? std::u16string(deviceId) : std::u16string(), sampleRate, channels, blockFrames);
        if (!output->IsValid())
        {
            delete output;
            return 0;
        }

        slot.handle.store(handle, std::memory_order_release);
        slot.output.store(output, std::memory_order_release);
        return handle;
    }
    return 0;
}

HA_API void HA_CloseOutput(int32_t handle)
{
    Slot* slot = FindSlot(handle);
    if (!slot) return;

    Output* output = nullptr;
    {
        std::lock_guard<std::mutex> lock(g_openMutex);
        if (slot->handle.load(std::memory_order_acquire) != handle) return;
        slot->handle.store(0, std::memory_order_release);
        output = slot->output.exchange(nullptr);
        if (output) slot->isClosing.store(true);
    }
    if (!output) return;

    while (slot->inUse.load() != 0) std::this_thread::yield();
    delete output;
    slot->isClosing.store(false);
}

HA_API int32_t HA_Write(int32_t handle, const float* data, int32_t frames, int32_t channels)
{
    Slot* slot = FindSlot(handle);
    if (!slot || !data || frames <= 0) return 0;

    slot->inUse.fetch_add(1);
    int32_t written = 0;
    Output* output = slot->output.load();
    if (output && slot->handle.load(std::memory_order_acquire) == handle && output->Channels() == channels)
    {
        written = output->Write(data, frames);
    }
    slot->inUse.fetch_sub(1);
    return written;
}

HA_API int32_t HA_GetOutputState(int32_t handle)
{
    Slot* slot = FindSlot(handle);
    if (!slot) return -1;

    slot->inUse.fetch_add(1);
    int32_t state = -1;
    Output* output = slot->output.load();
    if (output && slot->handle.load(std::memory_order_acquire) == handle) state = output->State();
    slot->inUse.fetch_sub(1);
    return state;
}

HA_API int32_t HA_GetBufferedFrames(int32_t handle)
{
    Slot* slot = FindSlot(handle);
    if (!slot) return -1;

    slot->inUse.fetch_add(1);
    int32_t frames = -1;
    Output* output = slot->output.load();
    if (output && slot->handle.load(std::memory_order_acquire) == handle) frames = output->BufferedFrames();
    slot->inUse.fetch_sub(1);
    return frames;
}
