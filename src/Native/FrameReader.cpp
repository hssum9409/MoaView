// MoaView's one-shot local frame reader. Input via stdin after the parent attaches
// a memory-limited Job Object. No path is passed to an FFmpeg protocol handler.
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <fcntl.h>
#include <io.h>
#include <algorithm>
#include <array>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <string_view>
#include <vector>

extern "C" {
#include <libavformat/avformat.h>
#include <libavcodec/avcodec.h>
#include <libswscale/swscale.h>
}

namespace {
constexpr int thumbWidth = 64, thumbHeight = 36, bufferSize = 65536;
constexpr int64_t maxPixels = 8192LL * 4320, maxTime = 864000000000LL;
constexpr AVRational micros{1, 1000000};
using Sample = std::array<uint8_t, thumbWidth * thumbHeight * 4>;
struct Request { int64_t anchor; int32_t delta, compare; };
struct Result { int64_t time; int32_t width, height, sarNum, sarDen; };
static_assert(sizeof(Request) == 16 && sizeof(Result) == 24);

int readFile(void* context, uint8_t* dst, int count) {
    DWORD bytes = 0;
    if (!ReadFile(context, dst, count, &bytes, nullptr)) return AVERROR(EIO);
    return bytes ? static_cast<int>(bytes) : AVERROR_EOF;
}

int64_t seekFile(void* context, int64_t offset, int whence) {
    LARGE_INTEGER result{}, distance{};
    distance.QuadPart = offset;
    whence &= ~AVSEEK_FORCE;
    if (whence == AVSEEK_SIZE)
        return GetFileSizeEx(context, &result) ? result.QuadPart : AVERROR(EIO);
    if (whence < SEEK_SET || whence > SEEK_END) return AVERROR(EINVAL);
    return SetFilePointerEx(context, distance, &result, whence) ? result.QuadPart : AVERROR(EIO);
}

struct Reader {
    HANDLE file = INVALID_HANDLE_VALUE;
    AVIOContext* input = nullptr;
    AVFormatContext* format = nullptr;
    AVCodecContext* codec = nullptr;
    AVStream* video = nullptr;
    AVPacket* packet = av_packet_alloc();
    AVFrame* frame = av_frame_alloc();
    AVFrame* prior = av_frame_alloc();
    AVFrame* matched = av_frame_alloc();
    SwsContext* scale = nullptr;
    int64_t origin = 0, nextTime = -1, nominal = 0;
    bool draining = false, unindexed = false;

    ~Reader() {
        sws_freeContext(scale);
        av_frame_free(&matched);
        av_frame_free(&prior);
        av_frame_free(&frame);
        av_packet_free(&packet);
        avcodec_free_context(&codec);
        avformat_close_input(&format);
        if (input) av_freep(&input->buffer);
        avio_context_free(&input);
        if (file != INVALID_HANDLE_VALUE) CloseHandle(file);
    }

    bool open(const wchar_t* path) {
        file = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE,
            nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
        if (file == INVALID_HANDLE_VALUE || GetFileType(file) != FILE_TYPE_DISK ||
            !packet || !frame || !prior || !matched) return false;
        auto* buffer = static_cast<uint8_t*>(av_malloc(bufferSize));
        if (!buffer) return false;
        input = avio_alloc_context(buffer, bufferSize, 0, file, readFile, nullptr, seekFile);
        if (!input) { av_free(buffer); return false; }
        format = avformat_alloc_context();
        if (!format) return false;
        format->pb = input;
        format->flags |= AVFMT_FLAG_CUSTOM_IO;
        format->io_open = [](AVFormatContext*, AVIOContext**, const char*, int, AVDictionary**) -> int {
            return AVERROR(EACCES); // Reject any nested input or external data reference.
        };
        format->max_streams = 256;
        if (avformat_open_input(&format, nullptr, nullptr, nullptr) < 0 ||
            avformat_find_stream_info(format, nullptr) < 0) return false;
        const AVCodec* decoder = nullptr;
        int index = av_find_best_stream(format, AVMEDIA_TYPE_VIDEO, -1, -1, &decoder, 0);
        if (index < 0 || !decoder) return false;
        video = format->streams[index];
        if ((video->disposition & AV_DISPOSITION_ATTACHED_PIC) ||
            video->time_base.num <= 0 || video->time_base.den <= 0) return false;
        origin = video->start_time != AV_NOPTS_VALUE ? video->start_time : 0;
        const auto fps = av_guess_frame_rate(format, video, nullptr);
        if (fps.num > 0 && fps.den > 0) nominal = av_rescale_q(1, av_inv_q(fps), micros);
        unindexed = (format->iformat->flags & AVFMT_TS_DISCONT) ||
            std::string_view(format->iformat->name) == "mpeg";
        codec = avcodec_alloc_context3(decoder);
        if (!codec || avcodec_parameters_to_context(codec, video->codecpar) < 0) return false;
        codec->pkt_timebase = video->time_base;
        codec->thread_count = 3;
        codec->max_pixels = maxPixels;
        return avcodec_open2(codec, decoder, nullptr) >= 0;
    }

    bool seek(int64_t us) {
        auto offset = av_rescale_q(us, micros, video->time_base);
        if (offset < 0 || origin > INT64_MAX - offset) return false;
        // A transport stream may carry the initial codec headers before the
        // first presentation timestamp. Rewind to the header, not its PTS.
        bool rewind = us == 0 && unindexed && av_seek_frame(format, -1, 0, AVSEEK_FLAG_BYTE) >= 0;
        if (!rewind && av_seek_frame(format, video->index, origin + offset, AVSEEK_FLAG_BACKWARD) < 0) return false;
        avcodec_flush_buffers(codec);
        nextTime = -1;
        draining = false;
        return true;
    }

    // receive_frame returns presentation order including reordered B pictures.
    bool next(int64_t& time) {
        for (;;) {
            int result = avcodec_receive_frame(codec, frame);
            if (result == 0) {
                int64_t pts = frame->best_effort_timestamp;
                if (pts == AV_NOPTS_VALUE) {
                    // MPEG program streams can omit presentation timestamps on
                    // the last delayed picture. Keep it in display order.
                    if (nextTime < 0) continue;
                    time = nextTime;
                } else {
                    if (pts < origin) continue;
                    if (origin < 0 && pts > INT64_MAX + origin) return false;
                    time = av_rescale_q(pts - origin, video->time_base, micros);
                }
                int64_t duration = frame->duration > 0
                    ? av_rescale_q(frame->duration, video->time_base, micros) : nominal;
                nextTime = time >= 0 && duration > 0 && duration <= maxTime && time <= maxTime - duration
                    ? time + duration : -1;
                return time >= 0 && time <= maxTime && frame->width > 0 && frame->height > 0 &&
                    frame->width <= 8192 && frame->height <= 8192 &&
                    static_cast<int64_t>(frame->width) * frame->height <= maxPixels;
            }
            if (draining || result != AVERROR(EAGAIN)) return false;
            for (;;) {
                if (av_read_frame(format, packet) < 0) {
                    draining = true;
                    if (avcodec_send_packet(codec, nullptr) < 0) return false;
                    break;
                }
                bool selected = packet->stream_index == video->index;
                int sent = selected ? avcodec_send_packet(codec, packet) : 0;
                av_packet_unref(packet);
                if (unindexed && sent == AVERROR_INVALIDDATA) continue;
                if (sent < 0) return false;
                if (selected) break;
            }
        }
    }

    bool convert(uint8_t* pixels, int w, int h) {
        scale = sws_getCachedContext(scale, frame->width, frame->height,
            static_cast<AVPixelFormat>(frame->format), w, h, AV_PIX_FMT_BGRA,
            SWS_BILINEAR, nullptr, nullptr, nullptr);
        if (!scale) return false;
        const int* coefficients = sws_getCoefficients(
            frame->colorspace == AVCOL_SPC_UNSPECIFIED ? SWS_CS_DEFAULT : frame->colorspace);
        sws_setColorspaceDetails(scale, coefficients, frame->color_range == AVCOL_RANGE_JPEG,
            coefficients, 1, 0, 1 << 16, 1 << 16);
        uint8_t* dst[] = {pixels, nullptr, nullptr, nullptr};
        int stride[] = {w * 4, 0, 0, 0};
        return sws_scale(scale, frame->data, frame->linesize, 0, frame->height, dst, stride) == h;
    }

    bool output(int64_t time) {
        auto sar = av_guess_sample_aspect_ratio(format, video, frame);
        if (sar.num <= 0 || sar.den <= 0) sar = {1, 1};
        Result result{time, frame->width, frame->height, sar.num, sar.den};
        size_t count = static_cast<size_t>(frame->width) * frame->height * 4;
        std::vector<uint8_t> bytes(count + AV_INPUT_BUFFER_PADDING_SIZE);
        return convert(bytes.data(), frame->width, frame->height) &&
            fwrite(&result, sizeof result, 1, stdout) == 1 && fwrite(bytes.data(), 1, count, stdout) == count;
    }

    bool step(const Request& request, const Sample& reference) {
        // A paused VLC clock is coarse. Match the visible picture near it once.
        // Further steps use the exact decoded timestamp and need no snapshot.
        const int64_t margin = request.compare ? 750000 : 0;
        // TS/PS seeks land on packets, not necessarily on a decodable keyframe.
        int64_t lookBack = margin + (unindexed ? 1500000LL : 150000LL) + 50000LL * std::max(0, -request.delta);
        for (int attempt = 0; attempt < 5; ++attempt) {
            auto begin = std::max<int64_t>(0, request.anchor - lookBack);
            if ((attempt || begin) && !seek(begin)) {
                if (!begin || !seek(0)) return false;
                begin = 0;
            }
            int best = -1, saved = -1;
            int64_t lowest = INT64_MAX, time = 0;
            std::vector<int64_t> times;
            while (times.size() < 100000 && next(time)) {
                auto distance = std::abs(time - request.anchor);
                int64_t cost = distance;
                if (request.compare) {
                    if (distance <= margin) {
                        Sample sample;
                        if (!convert(sample.data(), thumbWidth, thumbHeight)) return false;
                        int64_t error = 0;
                        for (size_t i = 0; i < sample.size(); ++i)
                            if (i % 4 != 3) error += std::abs(sample[i] - reference[i]);
                        cost += error * 1024;
                    } else cost += (1LL << 40);
                }
                const int current = static_cast<int>(times.size());
                if (cost < lowest) { lowest = cost; best = current; }
                // The usual single-step path needs at most two retained
                // pictures. Do not decode a long GOP twice for every key.
                const int target = std::max(0, best + request.delta);
                if (target == current || (request.delta == -1 && best == current)) {
                    if (av_frame_replace(matched, target == current ? frame : prior) < 0) return false;
                    saved = target;
                }
                if (request.delta == -1 && av_frame_replace(prior, frame) < 0) return false;
                times.push_back(time);
                if (time >= request.anchor + margin && static_cast<int>(times.size()) > best + request.delta) break;
            }
            if (best < 0 || (begin && (best + request.delta < 0 || times.front() > request.anchor - margin))) {
                if (!begin) return false;
                lookBack = attempt >= 3 ? request.anchor : lookBack * 4;
                continue;
            }
            int index = std::clamp(best + request.delta, 0, static_cast<int>(times.size()) - 1);
            int64_t target = times[index];
            if (saved == index) {
                std::swap(frame, matched);
                return output(target);
            }
            if (target == time && frame->data[0]) return output(target);
            // A large burst of reverse steps or EOF can require a second pass.
            if (!seek(begin)) return false;
            while (next(time) && time <= target)
                if (time == target) return output(time);
            return false;
        }
        return false;
    }
};
}

int wmain(int argc, wchar_t** argv) {
    if (argc != 2 || _setmode(_fileno(stdin), _O_BINARY) < 0 || _setmode(_fileno(stdout), _O_BINARY) < 0) return 1;
    av_log_set_level(AV_LOG_QUIET);
    Request request{};
    Sample reference{};
    if (fread(&request, sizeof request, 1, stdin) != 1 || request.anchor < 0 || request.anchor > maxTime ||
        request.delta < -4096 || request.delta > 4096 || (request.compare != 0 && request.compare != 1) ||
        (request.compare && fread(reference.data(), 1, reference.size(), stdin) != reference.size())) return 2;
    try {
        Reader reader;
        return reader.open(argv[1]) && reader.step(request, reference) ? 0 : 3;
    } catch (...) { return 4; }
}
