#include "platform_and_hardware_channels.h"

#include <sys/mman.h>
#include <unistd.h>

#include <algorithm>
#include <cstring>

namespace intochat::drm {

namespace {

void SecureZeroBytes(void* ptr, size_t len) {
  if (ptr == nullptr || len == 0) {
    return;
  }
  volatile uint8_t* p = static_cast<volatile uint8_t*>(ptr);
  for (size_t i = 0; i < len; ++i) {
    p[i] = 0;
  }
}

bool IsUtf8ContinuationByte(uint8_t b) { return (b & 0xC0U) == 0x80U; }

}  // namespace

MlockedClipboard::~MlockedClipboard() { SecureClear(); }

bool MlockedClipboard::SetText(const std::string& utf8_text) {
  if (utf8_text.size() > kMaxClipboardBytes) {
    return false;
  }
  std::lock_guard<std::mutex> lock(mutex_);
  if (utf8_text.empty()) {
    if (buffer_ != nullptr) {
      SecureZeroBytes(buffer_, capacity_);
    }
    length_ = 0;
    return true;
  }

  if (utf8_text.size() > capacity_) {
    if (buffer_ != nullptr) {
      SecureZeroBytes(buffer_, capacity_);
      if (is_mlocked_) {
        (void)munlock(buffer_, capacity_);
        is_mlocked_ = false;
      }
      munmap(buffer_, capacity_);
      buffer_ = nullptr;
      capacity_ = 0;
    }

    const size_t page_size = static_cast<size_t>(sysconf(_SC_PAGESIZE));
    const size_t alloc_bytes =
        ((utf8_text.size() + page_size - 1) / page_size) * page_size;
    void* mem = mmap(nullptr, alloc_bytes, PROT_READ | PROT_WRITE,
                     MAP_PRIVATE | MAP_ANONYMOUS, -1, 0);
    if (mem == MAP_FAILED) {
      return false;
    }
    buffer_ = static_cast<uint8_t*>(mem);
    capacity_ = alloc_bytes;
    is_mlocked_ = (mlock(buffer_, capacity_) == 0);
  } else if (buffer_ != nullptr) {
    SecureZeroBytes(buffer_, capacity_);
  }

  std::memcpy(buffer_, utf8_text.data(), utf8_text.size());
  length_ = utf8_text.size();
  return true;
}

std::string MlockedClipboard::GetText() const {
  std::lock_guard<std::mutex> lock(mutex_);
  if (buffer_ == nullptr || length_ == 0) {
    return {};
  }
  return std::string(reinterpret_cast<const char*>(buffer_), length_);
}

void MlockedClipboard::SecureClear() {
  std::lock_guard<std::mutex> lock(mutex_);
  if (buffer_ != nullptr) {
    SecureZeroBytes(buffer_, capacity_);
    if (is_mlocked_) {
      (void)munlock(buffer_, capacity_);
      is_mlocked_ = false;
    }
    munmap(buffer_, capacity_);
    buffer_ = nullptr;
  }
  capacity_ = 0;
  length_ = 0;
}

size_t MlockedClipboard::size_bytes() const {
  std::lock_guard<std::mutex> lock(mutex_);
  return length_;
}

size_t TextEditingModel::PrevUtf8CodepointBoundary(const std::string& s,
                                                   size_t byte_offset) {
  if (byte_offset == 0 || s.empty()) {
    return 0;
  }
  size_t pos = std::min(byte_offset, s.size());
  do {
    --pos;
  } while (pos > 0 && IsUtf8ContinuationByte(static_cast<uint8_t>(s[pos])));
  return pos;
}

size_t TextEditingModel::NextUtf8CodepointBoundary(const std::string& s,
                                                   size_t byte_offset) {
  if (byte_offset >= s.size()) {
    return s.size();
  }
  size_t pos = byte_offset + 1;
  while (pos < s.size() && IsUtf8ContinuationByte(static_cast<uint8_t>(s[pos]))) {
    ++pos;
  }
  return pos;
}

size_t TextEditingModel::CodepointOffsetToByteOffset(const std::string& s,
                                                     int32_t cp_index) {
  if (cp_index <= 0) {
    return 0;
  }
  size_t byte_pos = 0;
  int32_t count = 0;
  while (byte_pos < s.size() && count < cp_index) {
    byte_pos = NextUtf8CodepointBoundary(s, byte_pos);
    ++count;
  }
  return byte_pos;
}

int32_t TextEditingModel::ByteOffsetToCodepointOffset(const std::string& s,
                                                      size_t byte_offset) {
  const size_t clamped = std::min(byte_offset, s.size());
  size_t pos = 0;
  int32_t count = 0;
  while (pos < clamped) {
    pos = NextUtf8CodepointBoundary(s, pos);
    ++count;
  }
  return count;
}

void TextEditingModel::SetState(const std::string& new_text,
                                int32_t base,
                                int32_t extent) {
  text = new_text;
  const int32_t max_cp = ByteOffsetToCodepointOffset(text, text.size());
  selection_base = std::clamp(base, 0, max_cp);
  selection_extent = std::clamp(extent, 0, max_cp);
}

void TextEditingModel::InsertUtf8(const std::string& utf8) {
  const int32_t lo_cp = std::min(selection_base, selection_extent);
  const int32_t hi_cp = std::max(selection_base, selection_extent);
  const size_t lo_b = CodepointOffsetToByteOffset(text, lo_cp);
  const size_t hi_b = CodepointOffsetToByteOffset(text, hi_cp);

  text.replace(lo_b, hi_b - lo_b, utf8);
  const int32_t inserted_cp = ByteOffsetToCodepointOffset(utf8, utf8.size());
  selection_base = lo_cp + inserted_cp;
  selection_extent = selection_base;
}

void TextEditingModel::Backspace() {
  if (selection_base != selection_extent) {
    InsertUtf8("");
    return;
  }
  if (selection_base <= 0) {
    return;
  }
  const size_t cur_b = CodepointOffsetToByteOffset(text, selection_base);
  const size_t prev_b = PrevUtf8CodepointBoundary(text, cur_b);
  text.erase(prev_b, cur_b - prev_b);
  --selection_base;
  selection_extent = selection_base;
}

void TextEditingModel::DeleteForward() {
  if (selection_base != selection_extent) {
    InsertUtf8("");
    return;
  }
  const size_t cur_b = CodepointOffsetToByteOffset(text, selection_base);
  if (cur_b >= text.size()) {
    return;
  }
  const size_t next_b = NextUtf8CodepointBoundary(text, cur_b);
  text.erase(cur_b, next_b - cur_b);
}

void TextEditingModel::SelectAll() {
  selection_base = 0;
  selection_extent = ByteOffsetToCodepointOffset(text, text.size());
}

std::string TextEditingModel::SelectedText() const {
  const int32_t lo_cp = std::min(selection_base, selection_extent);
  const int32_t hi_cp = std::max(selection_base, selection_extent);
  const size_t lo_b = CodepointOffsetToByteOffset(text, lo_cp);
  const size_t hi_b = CodepointOffsetToByteOffset(text, hi_cp);
  return text.substr(lo_b, hi_b - lo_b);
}

void TextEditingModel::MoveCaretLeft(bool extend_selection) {
  if (!extend_selection && selection_base != selection_extent) {
    selection_base = std::min(selection_base, selection_extent);
    selection_extent = selection_base;
    return;
  }
  if (selection_extent > 0) {
    --selection_extent;
    if (!extend_selection) {
      selection_base = selection_extent;
    }
  }
}

void TextEditingModel::MoveCaretRight(bool extend_selection) {
  const int32_t max_cp = ByteOffsetToCodepointOffset(text, text.size());
  if (!extend_selection && selection_base != selection_extent) {
    selection_base = std::max(selection_base, selection_extent);
    selection_extent = selection_base;
    return;
  }
  if (selection_extent < max_cp) {
    ++selection_extent;
    if (!extend_selection) {
      selection_base = selection_extent;
    }
  }
}

}  // namespace intochat::drm
