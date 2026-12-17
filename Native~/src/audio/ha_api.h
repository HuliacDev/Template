// HuliacAudio.dll 이 C#(P/Invoke)에 내보내는 함수. C# 쪽 선언(Runtime/UI/Sound/AudioOutputNative.cs)과 맞춘다.
// Unity 는 출력 장치를 고를 수 없으므로, Unity 가 만든 소리(AudioSource 의 OnAudioFilterRead)를 받아 고른 장치(WASAPI 공유 모드)로 내보낸다.
#pragma once
#include <cstdint>

#ifdef HA_EXPORTS
#define HA_API extern "C" __declspec(dllexport)
#else
#define HA_API extern "C" __declspec(dllimport)
#endif

// 함수 배치를 바꾸면 올리고, C# 의 AudioOutputNative.ExpectedVersion 도 같이 올린다.
#define HA_VERSION 1

enum HaOutputState : int32_t
{
    HA_STATE_CONNECTING = 0, // 장치를 여는 중이거나, 장치가 없어(뽑힘 등) 다시 열기를 기다리는 중
    HA_STATE_RUNNING = 1,    // 장치로 내보내는 중
};

HA_API int32_t HA_GetVersion();

// 켜져 있는 출력 장치 목록을 새로 읽어 개수를 돌려준다(실패하면 -1). 아래 HA_GetDevice* 는 이 목록을 읽는다.
HA_API int32_t HA_RefreshDevices();
// 목록 index 번째 장치의 ID·이름을 UTF-16 으로 buffer 에 쓰고 글자 수를 돌려준다(널 문자 제외). 없으면 -1.
// 글자 수가 bufferChars 이상이면 잘린 것이므로 더 큰 칸으로 다시 부른다.
HA_API int32_t HA_GetDeviceId(int32_t index, char16_t* buffer, int32_t bufferChars);
HA_API int32_t HA_GetDeviceName(int32_t index, char16_t* buffer, int32_t bufferChars);
// 목록에서 Windows 기본 출력 장치의 번호. 없으면 -1.
HA_API int32_t HA_GetDefaultDeviceIndex();

// 출력을 연다. deviceId 가 null 이거나 비면 Windows 기본 장치. 장치는 작업 스레드가 열고, 없거나 사라지면 다시 열기를 되풀이한다.
// sampleRate·channels 는 HA_Write 로 넣을 소리의 형식(Windows 가 장치 형식으로 바꾼다), blockFrames 는 한 번에 넣는 프레임 수(Unity DSP 버퍼 길이, 1 ~ sampleRate/4).
// 번호(1 이상)를 돌려주고, 인자가 잘못됐거나 열 칸이 없으면 0.
HA_API int32_t HA_OpenOutput(const char16_t* deviceId, int32_t sampleRate, int32_t channels, int32_t blockFrames);
// 출력을 닫는다. 진행 중인 HA_Write 가 끝날 때까지 기다린 뒤 돌아온다.
HA_API void HA_CloseOutput(int32_t handle);
// 오디오 스레드에서 부른다. 교차 배치 float 소리를 넣고 받은 프레임 수를 돌려준다. channels 가 연 형식과 다르면 0.
HA_API int32_t HA_Write(int32_t handle, const float* data, int32_t frames, int32_t channels);
// HaOutputState. 없는 번호면 -1.
HA_API int32_t HA_GetOutputState(int32_t handle);
// 아직 장치로 보내지 않은 프레임 수. 없는 번호면 -1.
HA_API int32_t HA_GetBufferedFrames(int32_t handle);
