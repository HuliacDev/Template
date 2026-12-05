#include "hap.h"

#include <cstring>

#include <dxgiformat.h>
#include <snappy.h>

#include "hv_api.h"

namespace hv::hap
{
    namespace
    {
        // 섹션 종류(아래 4비트: 텍스처 형식, 위 4비트: 압축 방식)
        constexpr uint8_t FormatDxt1 = 0x0B;
        constexpr uint8_t FormatDxt5 = 0x0E;
        constexpr uint8_t FormatYcocgDxt5 = 0x0F;
        constexpr uint8_t FormatBc7 = 0x0C;
        constexpr uint8_t FormatAlphaBc4 = 0x01;
        constexpr uint8_t MultipleTextures = 0x0D;
        constexpr uint8_t CompressorNone = 0xA0;
        constexpr uint8_t CompressorSnappy = 0xB0;
        constexpr uint8_t CompressorComplex = 0xC0;
        // 청크 묶음(Complex) 안의 섹션
        constexpr uint8_t DecodeInstructions = 0x01;
        constexpr uint8_t CompressorTable = 0x02;
        constexpr uint8_t SizeTable = 0x03;
        constexpr uint8_t OffsetTable = 0x04;
        // 청크마다의 압축 방식(압축 방식 표의 값)
        constexpr uint8_t ChunkNone = 0x0A;
        constexpr uint8_t ChunkSnappy = 0x0B;

        struct Section
        {
            const uint8_t* data = nullptr;
            size_t size = 0;
            uint8_t type = 0;
        };

        uint32_t ReadLe32(const uint8_t* p)
        {
            uint32_t value;
            std::memcpy(&value, p, sizeof(value));
            return value;
        }

        // 섹션 하나를 읽고 p 를 그 뒤로 옮긴다. 헤더는 크기 3바이트 + 종류 1바이트, 크기가 0이면 뒤에 4바이트 크기가 더 있다.
        bool ReadSection(const uint8_t*& p, const uint8_t* end, Section& section)
        {
            if (end - p < 4) return false;
            size_t size = static_cast<size_t>(p[0]) | (static_cast<size_t>(p[1]) << 8) | (static_cast<size_t>(p[2]) << 16);
            section.type = p[3];
            p += 4;
            if (size == 0)
            {
                if (end - p < 4) return false;
                size = ReadLe32(p);
                p += 4;
            }

            if (size > static_cast<size_t>(end - p)) return false;
            section.data = p;
            section.size = size;
            p += size;
            return true;
        }

        bool IsKnownCompressor(uint8_t type)
        {
            uint8_t compressor = type & 0xF0;
            return compressor == CompressorNone || compressor == CompressorSnappy || compressor == CompressorComplex;
        }

        bool DescribeTexture(uint8_t type, Layout& layout, int32_t index)
        {
            if (!IsKnownCompressor(type)) return false;
            layout.sectionFormat[index] = type & 0x0F;
            switch (type & 0x0F)
            {
            case FormatDxt1:
                layout.blockBytes[index] = 8;
                layout.dxgiFormat[index] = DXGI_FORMAT_BC1_UNORM;
                return true;
            case FormatDxt5:
            case FormatYcocgDxt5:
                layout.blockBytes[index] = 16;
                layout.dxgiFormat[index] = DXGI_FORMAT_BC3_UNORM;
                return true;
            case FormatBc7:
                layout.blockBytes[index] = 16;
                layout.dxgiFormat[index] = DXGI_FORMAT_BC7_UNORM;
                return true;
            case FormatAlphaBc4:
                layout.blockBytes[index] = 8;
                layout.dxgiFormat[index] = DXGI_FORMAT_BC4_UNORM;
                return true;
            default:
                return false;
            }
        }

        // Snappy 로 압축된 src 를 dst 에 푼다. 푼 크기가 capacity 를 넘으면 false.
        bool Uncompress(const uint8_t* src, size_t size, uint8_t* dst, size_t capacity, size_t& written)
        {
            size_t length = 0;
            const char* input = reinterpret_cast<const char*>(src);
            if (!snappy::GetUncompressedLength(input, size, &length) || length > capacity) return false;
            if (!snappy::RawUncompress(input, size, reinterpret_cast<char*>(dst))) return false;
            written = length;
            return true;
        }

        // 청크 묶음(Complex): 디코드 안내 섹션의 표대로 청크를 하나씩 풀어 이어 붙인다.
        bool UnpackChunks(const Section& texture, uint8_t* dst, size_t expected)
        {
            const uint8_t* p = texture.data;
            const uint8_t* end = texture.data + texture.size;
            Section instructions;
            if (!ReadSection(p, end, instructions) || instructions.type != DecodeInstructions) return false;

            // 안내 섹션 뒤부터가 청크 데이터다.
            const uint8_t* chunks = p;
            size_t chunkBytes = static_cast<size_t>(end - p);
            Section compressors;
            Section sizes;
            Section offsets;
            const uint8_t* q = instructions.data;
            const uint8_t* instructionsEnd = instructions.data + instructions.size;
            while (q < instructionsEnd)
            {
                Section table;
                if (!ReadSection(q, instructionsEnd, table)) return false;
                if (table.type == CompressorTable) compressors = table;
                else if (table.type == SizeTable) sizes = table;
                else if (table.type == OffsetTable) offsets = table;
            }

            size_t count = compressors.size;
            if (count == 0 || sizes.size != count * 4 || (offsets.data && offsets.size != count * 4)) return false;

            size_t written = 0;
            size_t running = 0;
            for (size_t i = 0; i < count; i++)
            {
                size_t size = ReadLe32(sizes.data + i * 4);
                // 오프셋 표가 없으면 청크가 앞에서부터 이어져 있다.
                size_t offset = offsets.data ? ReadLe32(offsets.data + i * 4) : running;
                running += size;
                if (offset > chunkBytes || size > chunkBytes - offset) return false;

                const uint8_t* chunk = chunks + offset;
                uint8_t compressor = compressors.data[i];
                if (compressor == ChunkNone)
                {
                    if (size > expected - written) return false;
                    std::memcpy(dst + written, chunk, size);
                    written += size;
                }
                else if (compressor == ChunkSnappy)
                {
                    size_t length = 0;
                    if (!Uncompress(chunk, size, dst + written, expected - written, length)) return false;
                    written += length;
                }
                else
                {
                    return false;
                }
            }

            return written == expected;
        }

        bool UnpackTexture(const Section& texture, uint8_t* dst, size_t expected)
        {
            switch (texture.type & 0xF0)
            {
            case CompressorNone:
                if (texture.size < expected) return false;
                std::memcpy(dst, texture.data, expected);
                return true;
            case CompressorSnappy:
            {
                size_t length = 0;
                return Uncompress(texture.data, texture.size, dst, expected, length) && length == expected;
            }
            case CompressorComplex:
                return UnpackChunks(texture, dst, expected);
            default:
                return false;
            }
        }
    }

    bool IsHapTag(uint32_t codecTag)
    {
        // 'Hap1' 'Hap5' 'HapY' 'HapM' 'Hap7'(리틀 엔디언 fourcc)
        return (codecTag & 0x00FFFFFFu) == ('H' | ('a' << 8) | ('p' << 16));
    }

    bool Describe(const uint8_t* data, size_t size, Layout& layout)
    {
        layout = Layout();
        const uint8_t* p = data;
        Section top;
        if (!data || !ReadSection(p, data + size, top)) return false;

        if ((top.type & 0x0F) == MultipleTextures)
        {
            // HAP Q Alpha: YCoCg DXT5 텍스처와 알파 BC4 텍스처.
            const uint8_t* q = top.data;
            const uint8_t* end = top.data + top.size;
            Section color;
            Section alpha;
            if (!ReadSection(q, end, color) || !ReadSection(q, end, alpha)) return false;
            if ((color.type & 0x0F) != FormatYcocgDxt5 || (alpha.type & 0x0F) != FormatAlphaBc4) return false;
            layout.format = HV_HAP_YCOCG_ALPHA;
            layout.textureCount = 2;
            layout.hasAlpha = true;
            return DescribeTexture(color.type, layout, 0) && DescribeTexture(alpha.type, layout, 1);
        }

        layout.textureCount = 1;
        switch (top.type & 0x0F)
        {
        case FormatDxt1:
            layout.format = HV_HAP_DXT1;
            break;
        case FormatDxt5:
            layout.format = HV_HAP_DXT5;
            layout.hasAlpha = true;
            break;
        case FormatYcocgDxt5:
            layout.format = HV_HAP_YCOCG;
            break;
        case FormatBc7:
            layout.format = HV_HAP_BC7;
            layout.hasAlpha = true;
            break;
        default:
            // 알파만 담은 HAP(BC4 하나) 등은 지원하지 않는다.
            return false;
        }

        return DescribeTexture(top.type, layout, 0);
    }

    bool Unpack(const uint8_t* data, size_t size, const Layout& layout, uint8_t* const* dst, const size_t* expected)
    {
        if (layout.textureCount < 1 || layout.textureCount > MaxTextures) return false;
        const uint8_t* p = data;
        Section top;
        if (!data || !ReadSection(p, data + size, top)) return false;

        // 첫 프레임(Describe)과 형식이 다른 프레임은 크기가 같아도 색이 깨지므로 풀지 않는다.
        if (layout.textureCount == 1)
        {
            if ((top.type & 0x0F) != layout.sectionFormat[0]) return false;
            return UnpackTexture(top, dst[0], expected[0]);
        }

        if ((top.type & 0x0F) != MultipleTextures) return false;
        const uint8_t* q = top.data;
        const uint8_t* end = top.data + top.size;
        for (int32_t i = 0; i < layout.textureCount; i++)
        {
            Section texture;
            if (!ReadSection(q, end, texture) || (texture.type & 0x0F) != layout.sectionFormat[i]) return false;
            if (!UnpackTexture(texture, dst[i], expected[i])) return false;
        }

        return true;
    }
}
