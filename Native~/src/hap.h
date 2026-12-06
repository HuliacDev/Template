// HAP 프레임(공개 스펙 https://github.com/Vidvox/hap)을 GPU 블록 압축 텍스처 데이터로 푼다.
// 섹션 헤더를 읽고 Snappy 를 풀기만 하며, 블록(DXT1·DXT5·BC7·BC4)은 그대로 텍스처에 올린다.
#pragma once
#include <cstddef>
#include <cstdint>

namespace hv::hap
{
    constexpr int32_t MaxTextures = 2;

    // 프레임의 텍스처 구성. Describe 가 첫 프레임에서 정한다.
    struct Layout
    {
        int32_t format = 0;       // HvHapFormat
        int32_t textureCount = 0; // HAP Q Alpha 는 2(YCoCg DXT5 + 알파 BC4), 나머지는 1
        int32_t blockBytes[MaxTextures] = {}; // 4×4 블록 하나의 바이트 수
        int32_t dxgiFormat[MaxTextures] = {}; // DXGI_FORMAT
        int32_t sectionFormat[MaxTextures] = {}; // 섹션 종류의 아래 4비트(프레임마다 같은지 확인)
        bool hasAlpha = false;
    };

    // 코덱 태그(mov 의 'Hap1' 등)가 HAP 계열인지.
    bool IsHapTag(uint32_t codecTag);

    // 프레임 데이터의 섹션 종류로 텍스처 구성을 정한다. 지원하지 않는 형식이면 false.
    bool Describe(const uint8_t* data, size_t size, Layout& layout);

    // 프레임을 풀어 텍스처마다 dst[i] 에 expected[i] 바이트를 채운다. 크기가 맞지 않거나 데이터가 깨졌으면 false.
    // 청크로 나뉜 프레임(청크 묶음)은 청크를 공용 작업 스레드 여러 개로 나눠 푼다. 여러 영상의 디코드 스레드에서 동시에 불러도 된다.
    bool Unpack(const uint8_t* data, size_t size, const Layout& layout, uint8_t* const* dst, const size_t* expected);

    // 청크를 푸는 공용 작업 스레드를 끝낸다(플러그인을 내릴 때). 그 뒤에 Unpack 을 부르면 부른 스레드에서 차례로 푼다.
    void Shutdown();
}
