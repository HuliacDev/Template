#include "hap.h"

#include <algorithm>
#include <atomic>
#include <condition_variable>
#include <cstring>
#include <deque>
#include <memory>
#include <mutex>
#include <thread>
#include <vector>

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

        // 청크 하나: 어디서 읽어 어디에 푸는지. 푼 크기를 먼저 읽어 두면 청크마다 쓸 자리가 정해져 서로 다른 스레드에서 풀 수 있다.
        struct Chunk
        {
            const uint8_t* src = nullptr;
            uint8_t* dst = nullptr;
            size_t size = 0;
            size_t length = 0;
            bool isSnappy = false;
        };

        bool UnpackChunk(const Chunk& chunk)
        {
            if (!chunk.isSnappy)
            {
                std::memcpy(chunk.dst, chunk.src, chunk.size);
                return true;
            }

            return snappy::RawUncompress(reinterpret_cast<const char*>(chunk.src), chunk.size, reinterpret_cast<char*>(chunk.dst));
        }

        // 한 프레임의 청크들을 나눠 푸는 일 한 묶음. 부른 스레드와 작업 스레드가 next 로 청크 번호를 하나씩 가져간다.
        struct Batch
        {
            const Chunk* chunks = nullptr;
            size_t count = 0;
            std::atomic<size_t> next{0};
            std::atomic<size_t> done{0};
            std::atomic<bool> failed{false};
        };

        // 청크를 푸는 공용 작업 스레드. 영상마다 스레드를 따로 두지 않고 모든 HAP 영상이 함께 쓴다.
        // 정적 소멸자에서 스레드를 기다리지 않도록 힙에 만들어 두고, 플러그인을 내릴 때 Shutdown 으로만 끝낸다.
        class ChunkPool
        {
        public:
            static ChunkPool& Instance()
            {
                static ChunkPool* pool = new ChunkPool();
                return *pool;
            }

            // 청크를 모두 풀 때까지 기다린다. 하나라도 실패하면 false.
            bool Run(const Chunk* chunks, size_t count)
            {
                std::shared_ptr<Batch> batch = std::make_shared<Batch>();
                batch->chunks = chunks;
                batch->count = count;
                bool shared = false;
                {
                    std::lock_guard<std::mutex> lock(_mutex);
                    if (!_stopped)
                    {
                        Start();
                        shared = !_threads.empty();
                        if (shared) _batches.push_back(batch);
                    }
                }

                if (shared) _work.notify_all();
                Drain(*batch);
                if (shared)
                {
                    // 작업 스레드가 가져간 청크가 끝날 때까지 기다린다(chunks 는 부른 쪽의 메모리).
                    std::unique_lock<std::mutex> lock(_mutex);
                    _finished.wait(lock, [&batch] { return batch->done.load() == batch->count; });
                    auto it = std::find(_batches.begin(), _batches.end(), batch);
                    if (it != _batches.end()) _batches.erase(it);
                }

                return !batch->failed.load();
            }

            void Shutdown()
            {
                std::vector<std::thread> threads;
                {
                    std::lock_guard<std::mutex> lock(_mutex);
                    _stopped = true;
                    threads.swap(_threads);
                }

                _work.notify_all();
                for (std::thread& thread : threads)
                {
                    if (thread.joinable()) thread.join();
                }
            }

        private:
            // _mutex 를 잡고 부른다. 부른 스레드도 함께 풀므로 작업 스레드는 논리 코어 수 - 1 개(최대 MaxWorkers).
            void Start()
            {
                if (_started) return;

                _started = true;
                unsigned int cores = std::thread::hardware_concurrency();
                size_t workers = cores > 1 ? std::min<size_t>(cores - 1, MaxWorkers) : 0;
                try
                {
                    for (size_t i = 0; i < workers; i++) _threads.emplace_back(&ChunkPool::Work, this);
                }
                catch (...)
                {
                    // 스레드를 더 만들지 못하면 만든 만큼만 쓴다.
                }
            }

            void Work()
            {
                while (true)
                {
                    std::shared_ptr<Batch> batch;
                    {
                        std::unique_lock<std::mutex> lock(_mutex);
                        _work.wait(lock, [this] { return _stopped || !_batches.empty(); });
                        if (_stopped) return;
                        batch = _batches.front();
                        // 가져갈 청크가 없는 묶음은 줄에서 뺀다(풀고 있는 청크가 끝나는 것은 부른 쪽이 기다림).
                        if (batch->next.load() >= batch->count)
                        {
                            _batches.pop_front();
                            continue;
                        }
                    }

                    Drain(*batch);
                }
            }

            void Drain(Batch& batch)
            {
                while (true)
                {
                    size_t index = batch.next.fetch_add(1);
                    if (index >= batch.count) return;

                    if (!UnpackChunk(batch.chunks[index])) batch.failed = true;
                    if (batch.done.fetch_add(1) + 1 == batch.count)
                    {
                        // 기다리는 쪽이 조건을 확인한 뒤 잠들기 전에 알림이 지나가지 않게 잠금 안에서 알린다.
                        std::lock_guard<std::mutex> lock(_mutex);
                        _finished.notify_all();
                    }
                }
            }

            static constexpr size_t MaxWorkers = 7;

            std::mutex _mutex;
            std::condition_variable _work;
            std::condition_variable _finished;
            std::deque<std::shared_ptr<Batch>> _batches;
            std::vector<std::thread> _threads;
            bool _started = false;
            bool _stopped = false;
        };

        // 이보다 작은 텍스처는 나눠 풀어도 스레드를 깨우는 시간이 더 들어 부른 스레드에서 차례로 푼다.
        constexpr size_t ParallelMinBytes = 256u * 1024u;

        // 청크 묶음(Complex): 디코드 안내 섹션의 표대로 청크마다 쓸 자리를 정한 뒤 여러 스레드로 나눠 푼다.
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

            // 영상의 디코드 스레드(영상마다 하나)별로 다시 써서 프레임마다 할당하지 않는다.
            thread_local std::vector<Chunk> plan;
            plan.clear();
            size_t written = 0;
            size_t running = 0;
            for (size_t i = 0; i < count; i++)
            {
                size_t size = ReadLe32(sizes.data + i * 4);
                // 오프셋 표가 없으면 청크가 앞에서부터 이어져 있다.
                size_t offset = offsets.data ? ReadLe32(offsets.data + i * 4) : running;
                running += size;
                if (offset > chunkBytes || size > chunkBytes - offset) return false;

                Chunk chunk;
                chunk.src = chunks + offset;
                chunk.dst = dst + written;
                chunk.size = size;
                uint8_t compressor = compressors.data[i];
                if (compressor == ChunkNone)
                {
                    chunk.length = size;
                }
                else if (compressor == ChunkSnappy)
                {
                    chunk.isSnappy = true;
                    if (!snappy::GetUncompressedLength(reinterpret_cast<const char*>(chunk.src), size, &chunk.length)) return false;
                }
                else
                {
                    return false;
                }

                // 푼 크기가 남은 자리를 넘으면 풀지 않는다(청크가 서로의 자리나 버퍼 밖에 쓰지 않게 푸는 것보다 먼저 확인).
                if (chunk.length > expected - written) return false;
                written += chunk.length;
                plan.push_back(chunk);
            }

            if (written != expected) return false;

            if (count > 1 && expected >= ParallelMinBytes) return ChunkPool::Instance().Run(plan.data(), count);

            for (const Chunk& chunk : plan)
            {
                if (!UnpackChunk(chunk)) return false;
            }

            return true;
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

    void Shutdown()
    {
        ChunkPool::Instance().Shutdown();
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
