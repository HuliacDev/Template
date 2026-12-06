// HuliacVideo.dll 이 C#(P/Invoke)에 내보내는 함수와 구조체. C# 쪽 선언(Runtime/Video/Backends/FfmpegNative.cs)과 배치를 맞춘다.
#pragma once
#include <cstdint>

#ifdef HV_EXPORTS
#define HV_API extern "C" __declspec(dllexport)
#else
#define HV_API extern "C" __declspec(dllimport)
#endif

// 함수·구조체 배치를 바꾸면 올리고, C# 의 FfmpegNative.ExpectedVersion 도 같이 올린다.
#define HV_VERSION 5

enum HvState : int32_t
{
    HV_STATE_OPENING = 0,
    HV_STATE_READY = 1,
    HV_STATE_ERROR = 2,
};

// HV_Open 의 flags.
enum HvOpenFlags : int32_t
{
    // 하드웨어 디코딩(D3D11VA)을 먼저 시도한다. 그래픽 장치가 D3D11 이 아니거나, 코덱·형식을 GPU 가 풀지 못하거나(알파 WebM·ProRes·HAP 등),
    // 가로·세로가 홀수면 소프트웨어 디코딩으로 연다. 실제로 쓰였는지는 HvInfo.hardwareDecoding.
    HV_OPEN_HARDWARE = 1,
};

enum HvPlaneLayout : int32_t
{
    HV_LAYOUT_PLANAR = 0,     // Y, U, V(, A) 가 각각 한 평면
    HV_LAYOUT_SEMIPLANAR = 1, // Y 와 UV 가 섞인 평면(NV12·P010)
    HV_LAYOUT_COMPRESSED = 2, // GPU 블록 압축 텍스처(HAP). 형식은 HvInfo.hapFormat
};

// HAP 텍스처 구성. 텍스처 크기는 가로·세로를 4의 배수로 올린 것.
enum HvHapFormat : int32_t
{
    HV_HAP_NONE = 0,
    HV_HAP_DXT1 = 1,         // HAP: RGB DXT1(BC1)
    HV_HAP_DXT5 = 2,         // HAP Alpha: RGBA DXT5(BC3)
    HV_HAP_YCOCG = 3,        // HAP Q: YCoCg DXT5(BC3)
    HV_HAP_YCOCG_ALPHA = 4,  // HAP Q Alpha: YCoCg DXT5(BC3) + 알파 BC4
    HV_HAP_BC7 = 5,          // HAP R: RGBA BC7
};

enum HvColorMatrix : int32_t
{
    HV_MATRIX_BT601 = 0,
    HV_MATRIX_BT709 = 1,
    HV_MATRIX_BT2020 = 2,
};

// 영상 정보. 첫 프레임을 디코딩한 뒤(READY) 정해진다.
struct HvInfo
{
    double duration;
    double frameRate;
    int64_t frameCount;
    char codecName[32]; // C# 에서 long 네 개로 받으므로 8바이트 칸 뒤, int 칸 앞에 둔다
    int32_t width;
    int32_t height;
    int32_t hasAudio;   // 소리를 받기로 했으면(audioChannels > 0) 소리를 디코딩할 수 있을 때 1, 아니면 소리 트랙이 있을 때 1
    int32_t layout;
    int32_t planeCount;
    int32_t bitDepth;
    int32_t chromaShiftX;
    int32_t chromaShiftY;
    int32_t hasAlpha;
    int32_t colorMatrix;
    int32_t fullRange;
    int32_t hardwareDecoding; // 하드웨어 디코딩(D3D11VA)으로 열렸으면 1. 이때 layout 은 반평면(NV12·P010)
    int32_t hapFormat;  // HvHapFormat. HAP 이 아니면 0
};

// 재생 상태. 렌더 스레드가 프레임을 올릴 때마다 바뀐다.
struct HvStatus
{
    int64_t presentedFrame; // 평면 텍스처에 올라온 프레임 번호. 없으면 -1
    int64_t settledFrame;   // 이 번호를 요청한 뒤 더 올릴 그림이 없게 됐으면 그 번호(탐색 완료 판정용). 아니면 -1
    int32_t state;          // HvState
    int32_t endOfStream;    // 파일 끝까지 디코딩했고 남은 프레임이 없으면 1
};

HV_API int32_t HV_GetVersion();
// 파일을 열기 시작한다(작업 스레드). 0 보다 큰 번호를 돌려주며, 열기 결과는 HV_GetState 로 본다.
// audioSampleRate·audioChannels 는 소리를 받을 형식(Unity 출력). audioChannels 가 0 이면 소리를 디코딩하지 않는다.
HV_API int32_t HV_Open(const char* utf8Path, int32_t flags, int32_t audioSampleRate, int32_t audioChannels);
HV_API void HV_Close(int32_t id);
HV_API int32_t HV_GetState(int32_t id);
HV_API int32_t HV_GetInfo(int32_t id, HvInfo* info);
HV_API int32_t HV_GetStatus(int32_t id, HvStatus* status);
HV_API int32_t HV_GetError(int32_t id, char* buffer, int32_t bufferSize);
// 다음 렌더 이벤트에서 보여 줄 프레임 번호를 정한다. 디코더 위치와 멀면 작업 스레드가 탐색한다.
HV_API void HV_RequestFrame(int32_t id, int64_t frame);
// 평면 텍스처의 셰이더 리소스 뷰(ID3D11ShaderResourceView*)를 돌려준다. 아직 없으면 0.
HV_API int32_t HV_GetPlaneViews(int32_t id, void** views, int32_t viewCount);
// GL.IssuePluginEvent 에 넘길 함수. eventId 는 HV_Open 이 돌려준 번호(텍스처 갱신), HV_Close 뒤에는 -번호(그 영상의 텍스처 해제).
HV_API void* HV_GetRenderEventFunc();
// 재생 시계(초)를 알린다. 소리는 이 시계에 맞춰 나온다(영상 시계가 기준). rate 가 0 이면 멈춤(무음, 소리를 쓰지 않음),
// 1 이 아니면 무음으로 시계만 따라간다. latency 는 소리를 넘긴 뒤 들릴 때까지의 시간(초).
HV_API void HV_SetClock(int32_t id, double time, double rate, double latency);
// 소리 크기(0~1). 음소거는 0.
HV_API void HV_SetAudioGain(int32_t id, float gain);
// 반복 재생(0 이 아니면 켬). 켜면 파일 끝에서 처음으로 되감아 이어서 디코딩해, 끝 뒤에도 처음 그림·소리가 미리 준비된다.
// 이때 프레임 번호와 소리 시각은 반복마다 이어서 센다(n 번째 반복의 k 번 프레임은 n * frameCount + k, 시각은 n * frameCount / frameRate 를 더함).
HV_API void HV_SetLoop(int32_t id, int32_t loop);
// 오디오 스레드: 소리 frames 개(채널 channels 개, 섞어 넣은 float)를 buffer 에 채운다. 모자란 곳은 무음.
// 실제 소리를 넣은 개수를 돌려준다.
HV_API int32_t HV_ReadAudio(int32_t id, float* buffer, int32_t frames, int32_t channels);
