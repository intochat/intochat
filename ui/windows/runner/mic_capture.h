#ifndef RUNNER_MIC_CAPTURE_H_
#define RUNNER_MIC_CAPTURE_H_

#include <windows.h>
#include <mmsystem.h>

#include <cstdint>
#include <cstring>
#include <mutex>
#include <string>
#include <vector>

#pragma comment(lib, "winmm.lib")

class MicCapture {
 public:
  MicCapture() = default;
  ~MicCapture() { StopRaw(); }

  bool Start() {
    StopRaw();
    std::lock_guard<std::mutex> lock(mu_);
    pcm_bytes_.clear();

    WAVEFORMATEX fmt{};
    fmt.wFormatTag = WAVE_FORMAT_PCM;
    fmt.nChannels = 1;
    fmt.nSamplesPerSec = 16000;
    fmt.wBitsPerSample = 16;
    fmt.nBlockAlign = fmt.nChannels * (fmt.wBitsPerSample / 8);
    fmt.nAvgBytesPerSec = fmt.nSamplesPerSec * fmt.nBlockAlign;

    if (waveInOpen(&wave_in_, WAVE_MAPPER, &fmt,
                   reinterpret_cast<DWORD_PTR>(&MicCapture::WaveInProc),
                   reinterpret_cast<DWORD_PTR>(this),
                   CALLBACK_FUNCTION) != MMSYSERR_NOERROR) {
      wave_in_ = nullptr;
      return false;
    }

    recording_ = true;
    for (int i = 0; i < kBufferCount; ++i) {
      buffers_[i].assign(kBufferBytes, 0);
      headers_[i] = WAVEHDR{};
      headers_[i].lpData = reinterpret_cast<LPSTR>(buffers_[i].data());
      headers_[i].dwBufferLength = static_cast<DWORD>(buffers_[i].size());
      waveInPrepareHeader(wave_in_, &headers_[i], sizeof(WAVEHDR));
      waveInAddBuffer(wave_in_, &headers_[i], sizeof(WAVEHDR));
    }

    if (waveInStart(wave_in_) != MMSYSERR_NOERROR) {
      recording_ = false;
      waveInClose(wave_in_);
      wave_in_ = nullptr;
      return false;
    }
    return true;
  }

  std::string StopAsWavBase64() {
    auto pcm = StopRaw();
    if (pcm.empty()) {
      return std::string();
    }
    auto wav = WrapPcm16AsWav(pcm, 16000, 1, 16);
    return Base64Encode(wav);
  }

 private:
  static constexpr int kBufferCount = 3;
  static constexpr size_t kBufferBytes = 6400;  // 200ms @ 16kHz 16-bit mono
  static constexpr size_t kMaxCaptureBytes = 16000 * 2 * 60;  // 60s cap

  static void CALLBACK WaveInProc(HWAVEIN hwi,
                                  UINT msg,
                                  DWORD_PTR instance,
                                  DWORD_PTR param1,
                                  DWORD_PTR /*param2*/) {
    if (msg != WIM_DATA || instance == 0) {
      return;
    }
    auto* self = reinterpret_cast<MicCapture*>(instance);
    auto* hdr = reinterpret_cast<WAVEHDR*>(param1);
    std::lock_guard<std::mutex> lock(self->mu_);
    if (!self->recording_ || hdr == nullptr) {
      return;
    }
    if (hdr->dwBytesRecorded > 0 &&
        self->pcm_bytes_.size() + hdr->dwBytesRecorded <= kMaxCaptureBytes) {
      const auto* ptr = reinterpret_cast<const uint8_t*>(hdr->lpData);
      self->pcm_bytes_.insert(self->pcm_bytes_.end(), ptr,
                              ptr + hdr->dwBytesRecorded);
    }
    if (self->recording_) {
      waveInAddBuffer(hwi, hdr, sizeof(WAVEHDR));
    }
  }

  std::vector<uint8_t> StopRaw() {
    HWAVEIN handle = nullptr;
    {
      std::lock_guard<std::mutex> lock(mu_);
      recording_ = false;
      handle = wave_in_;
      wave_in_ = nullptr;
    }
    if (handle != nullptr) {
      waveInStop(handle);
      waveInReset(handle);
      for (int i = 0; i < kBufferCount; ++i) {
        if (headers_[i].dwFlags & WHDR_PREPARED) {
          waveInUnprepareHeader(handle, &headers_[i], sizeof(WAVEHDR));
        }
      }
      waveInClose(handle);
    }
    std::lock_guard<std::mutex> lock(mu_);
    std::vector<uint8_t> out;
    out.swap(pcm_bytes_);
    return out;
  }

  static std::vector<uint8_t> WrapPcm16AsWav(const std::vector<uint8_t>& pcm,
                                             uint32_t sample_rate,
                                             uint16_t channels,
                                             uint16_t bits_per_sample) {
    const uint32_t data_size = static_cast<uint32_t>(pcm.size());
    const uint32_t riff_size = 36 + data_size;
    const uint32_t byte_rate = sample_rate * channels * (bits_per_sample / 8);
    const uint16_t block_align = channels * (bits_per_sample / 8);

    std::vector<uint8_t> wav(44 + pcm.size());
    auto write32 = [&](size_t off, uint32_t v) { std::memcpy(&wav[off], &v, 4); };
    auto write16 = [&](size_t off, uint16_t v) { std::memcpy(&wav[off], &v, 2); };

    std::memcpy(&wav[0], "RIFF", 4);
    write32(4, riff_size);
    std::memcpy(&wav[8], "WAVE", 4);
    std::memcpy(&wav[12], "fmt ", 4);
    write32(16, 16);
    write16(20, 1);
    write16(22, channels);
    write32(24, sample_rate);
    write32(28, byte_rate);
    write16(32, block_align);
    write16(34, bits_per_sample);
    std::memcpy(&wav[36], "data", 4);
    write32(40, data_size);
    std::memcpy(&wav[44], pcm.data(), pcm.size());
    return wav;
  }

  static std::string Base64Encode(const std::vector<uint8_t>& data) {
    static constexpr char kTable[] =
        "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
    std::string out;
    out.reserve(((data.size() + 2) / 3) * 4);
    size_t i = 0;
    while (i + 2 < data.size()) {
      uint32_t n = (static_cast<uint32_t>(data[i]) << 16) |
                   (static_cast<uint32_t>(data[i + 1]) << 8) |
                   static_cast<uint32_t>(data[i + 2]);
      out.push_back(kTable[(n >> 18) & 63]);
      out.push_back(kTable[(n >> 12) & 63]);
      out.push_back(kTable[(n >> 6) & 63]);
      out.push_back(kTable[n & 63]);
      i += 3;
    }
    if (i < data.size()) {
      uint32_t n = static_cast<uint32_t>(data[i]) << 16;
      if (i + 1 < data.size()) {
        n |= static_cast<uint32_t>(data[i + 1]) << 8;
      }
      out.push_back(kTable[(n >> 18) & 63]);
      out.push_back(kTable[(n >> 12) & 63]);
      out.push_back(i + 1 < data.size() ? kTable[(n >> 6) & 63] : '=');
      out.push_back('=');
    }
    return out;
  }

  std::mutex mu_;
  HWAVEIN wave_in_ = nullptr;
  bool recording_ = false;
  WAVEHDR headers_[kBufferCount]{};
  std::vector<uint8_t> buffers_[kBufferCount];
  std::vector<uint8_t> pcm_bytes_;
};

#endif  // RUNNER_MIC_CAPTURE_H_
