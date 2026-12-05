// HuliacVideo.dll 이 C#(P/Invoke)에 내보내는 함수와 구조체. C# 쪽 선언(Runtime/Video/Backends/FfmpegNative.cs)과 배치를 맞춘다.
#pragma once
#include <cstdint>

#ifdef HV_EXPORTS
#define HV_API extern "C" __declspec(dllexport)
#else
#define HV_API extern "C" __declspec(dllimport)
#endif

// 함수·구조체 배치를 바꾸면 올리고, C# 의 FfmpegNative.ExpectedVersion 도 같이 올린다.
#define HV_VERSION 1

enum HvState : int32_t
{
    HV_STATE_OPENING = 0,
    HV_STATE_READY = 1,
    HV_STATE_ERROR = 2,
};

enum HvPlaneLayout : int32_t
{
    HV_LAYOUT_PLANAR = 0,     // Y, U, V(, A) 가 각각 한 평면
    HV_LAYOUT_SEMIPLANAR = 1, // Y 와 UV 가 섞인 평면(NV12·P010)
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
    int32_t hasAudio;
    int32_t layout;
    int32_t planeCount;
    int32_t bitDepth;
    int32_t chromaShiftX;
    int32_t chromaShiftY;
    int32_t hasAlpha;
    int32_t colorMatrix;
    int32_t fullRange;
    int32_t hardwareDecoding;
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
HV_API int32_t HV_Open(const char* utf8Path, int32_t flags);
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
