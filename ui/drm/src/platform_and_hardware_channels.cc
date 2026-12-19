#include "platform_and_hardware_channels.h"

#include <GLES2/gl2.h>
#include <GLES2/gl2ext.h>
#include <alsa/asoundlib.h>
#include <dirent.h>
#include <fcntl.h>
#include <linux/input-event-codes.h>
#include <pipewire/pipewire.h>
#include <sys/mman.h>
#include <sys/socket.h>
#include <sys/un.h>
#include <unistd.h>

#include <algorithm>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <fstream>
#include <sstream>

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

std::string ReadFileLineTrimmed(const std::string& path) {
  std::ifstream in(path);
  if (!in.is_open()) {
    return {};
  }
  std::string line;
  std::getline(in, line);
  while (!line.empty() &&
         (line.back() == '\n' || line.back() == '\r' || line.back() == ' ')) {
    line.pop_back();
  }
  return line;
}

std::string JsonEscape(const std::string& s) {
  std::string out;
  out.reserve(s.size() + 8);
  for (unsigned char c : s) {
    switch (c) {
      case '"': out += "\\\""; break;
      case '\\': out += "\\\\"; break;
      case '\b': out += "\\b"; break;
      case '\f': out += "\\f"; break;
      case '\n': out += "\\n"; break;
      case '\r': out += "\\r"; break;
      case '\t': out += "\\t"; break;
      default:
        if (c < 0x20) {
          char hex[8];
          std::snprintf(hex, sizeof(hex), "\\u%04x", c);
          out += hex;
        } else {
          out.push_back(static_cast<char>(c));
        }
        break;
    }
  }
  return out;
}

bool ExtractJsonStringField(const std::string& json,
                            const char* field_name,
                            std::string* out_val) {
  const std::string needle = std::string("\"") + field_name + "\"";
  size_t pos = json.find(needle);
  if (pos == std::string::npos) {
    return false;
  }
  pos = json.find(':', pos + needle.size());
  if (pos == std::string::npos) {
    return false;
  }
  pos = json.find('"', pos + 1);
  if (pos == std::string::npos) {
    return false;
  }
  ++pos;
  std::string decoded;
  while (pos < json.size()) {
    const char ch = json[pos++];
    if (ch == '\\' && pos < json.size()) {
      const char esc = json[pos++];
      switch (esc) {
        case '"': decoded.push_back('"'); break;
        case '\\': decoded.push_back('\\'); break;
        case 'n': decoded.push_back('\n'); break;
        case 'r': decoded.push_back('\r'); break;
        case 't': decoded.push_back('\t'); break;
        default: decoded.push_back(esc); break;
      }
    } else if (ch == '"') {
      *out_val = std::move(decoded);
      return true;
    } else {
      decoded.push_back(ch);
    }
  }
  return false;
}

bool ExtractJsonIntField(const std::string& json,
                         const char* field_name,
                         int* out_val) {
  const std::string needle = std::string("\"") + field_name + "\"";
  size_t pos = json.find(needle);
  if (pos == std::string::npos) {
    return false;
  }
  pos = json.find(':', pos + needle.size());
  if (pos == std::string::npos) {
    return false;
  }
  ++pos;
  while (pos < json.size() && (json[pos] == ' ' || json[pos] == '\t')) {
    ++pos;
  }
  if (pos >= json.size()) {
    return false;
  }
  char* end_ptr = nullptr;
  const long val = std::strtol(json.c_str() + pos, &end_ptr, 10);
  if (end_ptr == json.c_str() + pos) {
    return false;
  }
  *out_val = static_cast<int>(val);
  return true;
}

bool ExtractJsonBoolField(const std::string& json,
                          const char* field_name,
                          bool* out_val) {
  const std::string needle = std::string("\"") + field_name + "\"";
  size_t pos = json.find(needle);
  if (pos == std::string::npos) {
    return false;
  }
  pos = json.find(':', pos + needle.size());
  if (pos == std::string::npos) {
    return false;
  }
  ++pos;
  while (pos < json.size() && (json[pos] == ' ' || json[pos] == '\t')) {
    ++pos;
  }
  if (json.compare(pos, 4, "true") == 0) {
    *out_val = true;
    return true;
  }
  if (json.compare(pos, 5, "false") == 0) {
    *out_val = false;
    return true;
  }
  return false;
}

bool IsUtf8ContinuationByte(uint8_t b) { return (b & 0xC0U) == 0x80U; }

}  // namespace

// =============================================================================
// MlockedClipboard (#927)
// =============================================================================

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

// =============================================================================
// TextEditingModel (#927)
// =============================================================================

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

// =============================================================================
// DmaBufExternalTextureBridge (#927 & #938)
// =============================================================================

DmaBufExternalTextureBridge::~DmaBufExternalTextureBridge() {
  std::lock_guard<std::mutex> lock(mutex_);
  frames_.clear();
}

void DmaBufExternalTextureBridge::RegisterTextureFrame(
    int64_t texture_id,
    const DmaBufFrameDescriptor& frame) {
  std::lock_guard<std::mutex> lock(mutex_);
  frames_[texture_id] = frame;
}

void DmaBufExternalTextureBridge::UnregisterTexture(int64_t texture_id) {
  std::lock_guard<std::mutex> lock(mutex_);
  frames_.erase(texture_id);
}

bool DmaBufExternalTextureBridge::PopulateFlutterExternalTexture(
    int64_t texture_id,
    size_t /*width*/,
    size_t /*height*/,
    FlutterOpenGLTexture* out_texture) {
  if (out_texture == nullptr || egl_display_ == EGL_NO_DISPLAY) {
    return false;
  }
  DmaBufFrameDescriptor desc;
  {
    std::lock_guard<std::mutex> lock(mutex_);
    auto it = frames_.find(texture_id);
    if (it == frames_.end() || it->second.dmabuf_fd < 0) {
      return false;
    }
    desc = it->second;
  }

  auto create_image = reinterpret_cast<PFNEGLCREATEIMAGEKHRPROC>(
      eglGetProcAddress("eglCreateImageKHR"));
  auto destroy_image = reinterpret_cast<PFNEGLDESTROYIMAGEKHRPROC>(
      eglGetProcAddress("eglDestroyImageKHR"));
  auto image_target_tex =
      reinterpret_cast<PFNGLEGLIMAGETARGETTEXTURE2DOESPROC>(
          eglGetProcAddress("glEGLImageTargetTexture2DOES"));
  if (create_image == nullptr || destroy_image == nullptr ||
      image_target_tex == nullptr) {
    return false;
  }

  const EGLint attribs[] = {
      EGL_WIDTH,
      static_cast<EGLint>(desc.width),
      EGL_HEIGHT,
      static_cast<EGLint>(desc.height),
      EGL_LINUX_DRM_FOURCC_EXT,
      static_cast<EGLint>(desc.drm_fourcc),
      EGL_DMA_BUF_PLANE0_FD_EXT,
      desc.dmabuf_fd,
      EGL_DMA_BUF_PLANE0_OFFSET_EXT,
      0,
      EGL_DMA_BUF_PLANE0_PITCH_EXT,
      static_cast<EGLint>(desc.stride),
      EGL_NONE,
  };

  EGLImageKHR image = create_image(egl_display_, EGL_NO_CONTEXT,
                                   EGL_LINUX_DMA_BUF_EXT, nullptr, attribs);
  if (image == EGL_NO_IMAGE_KHR) {
    return false;
  }

  GLuint gl_tex = 0;
  glGenTextures(1, &gl_tex);
  glBindTexture(GL_TEXTURE_2D, gl_tex);
  glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_LINEAR);
  glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_LINEAR);
  glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, GL_CLAMP_TO_EDGE);
  glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, GL_CLAMP_TO_EDGE);
  image_target_tex(GL_TEXTURE_2D, static_cast<GLeglImageOES>(image));
  destroy_image(egl_display_, image);

  out_texture->target = GL_TEXTURE_2D;
  out_texture->name = gl_tex;
  out_texture->format = GL_RGBA8_OES;
  out_texture->user_data = reinterpret_cast<void*>(static_cast<uintptr_t>(gl_tex));
  out_texture->destruction_callback = [](void* user_data) {
    const auto tex =
        static_cast<GLuint>(reinterpret_cast<uintptr_t>(user_data));
    if (tex != 0) {
      glDeleteTextures(1, &tex);
    }
  };
  out_texture->width = desc.width;
  out_texture->height = desc.height;
  return true;
}

std::vector<std::string> DmaBufExternalTextureBridge::BuildJailedWpeWebViewCommand(
    const std::string& wpe_worker_binary,
    const std::string& kernel_uds_socket_path,
    const std::string& target_artcraft_path,
    int64_t texture_id) {
  return {
      "/usr/bin/bwrap",
      "--unshare-all",
      "--unshare-net",
      "--die-with-parent",
      "--new-session",
      "--cap-drop",
      "ALL",
      "--ro-bind",
      "/usr",
      "/usr",
      "--ro-bind",
      "/lib",
      "/lib",
      "--dev",
      "/dev",
      "--proc",
      "/proc",
      "--tmpfs",
      "/tmp",
      "--ro-bind",
      kernel_uds_socket_path,
      "/run/intochat/neurons.sock",
      "--",
      wpe_worker_binary,
      "--uds",
      "/run/intochat/neurons.sock",
      "--route",
      target_artcraft_path,
      "--texture-id",
      std::to_string(texture_id),
  };
}

// =============================================================================
// OsHardwareAndPlatformChannels (#933, #934, #937)
// =============================================================================

OsHardwareAndPlatformChannels::OsHardwareAndPlatformChannels() = default;

OsHardwareAndPlatformChannels::~OsHardwareAndPlatformChannels() {
  if (pipewire_initialized_) {
    pw_deinit();
    pipewire_initialized_ = false;
  }
}

bool OsHardwareAndPlatformChannels::InitializePipeWireAudio() {
  if (!pipewire_initialized_) {
    pw_init(nullptr, nullptr);
    pipewire_initialized_ = true;
  }
  return pipewire_initialized_;
}

int OsHardwareAndPlatformChannels::ClampBrightnessValue(int requested_percent,
                                                        int max_brightness) {
  if (max_brightness <= 0) {
    return 0;
  }
  // CRITICAL SAFETY FLOOR (#934): Never allow manual slider drag below 5% of
  // max_brightness so the laptop screen can never accidentally go pitch-black!
  const int clamped_pct = std::clamp(requested_percent, 5, 100);
  const int min_raw = std::max(1, (max_brightness * 5 + 99) / 100);
  const int raw = (max_brightness * clamped_pct) / 100;
  return std::clamp(raw, min_raw, max_brightness);
}

bool OsHardwareAndPlatformChannels::WriteSysfsBacklightPercent(
    int requested_percent,
    const std::string& sysfs_backlight_root) {
  cached_brightness_percent_ = std::clamp(requested_percent, 5, 100);
  DIR* dir = opendir(sysfs_backlight_root.c_str());
  if (dir == nullptr) {
    return false;
  }

  bool wrote_any = false;
  while (dirent* ent = readdir(dir)) {
    if (ent->d_name[0] == '.') {
      continue;
    }
    const std::string base = sysfs_backlight_root + "/" + ent->d_name;
    const std::string max_str = ReadFileLineTrimmed(base + "/max_brightness");
    if (max_str.empty()) {
      continue;
    }
    const int max_val = std::atoi(max_str.c_str());
    if (max_val <= 0) {
      continue;
    }
    const int clamped_raw = ClampBrightnessValue(cached_brightness_percent_, max_val);
    std::ofstream out(base + "/brightness");
    if (out.is_open()) {
      out << clamped_raw << "\n";
      wrote_any = out.good();
    }
  }
  closedir(dir);
  return wrote_any;
}

HardwareStatusSnapshot OsHardwareAndPlatformChannels::ReadHardwareSnapshot(
    const std::string& sysfs_power_root,
    const std::string& sysfs_backlight_root,
    const std::string& proc_cmdline_path) {
  HardwareStatusSnapshot snap;
  snap.available = true;
  snap.brightness_percent = cached_brightness_percent_;
  snap.volume_percent = cached_volume_percent_;
  snap.muted = cached_muted_;
  snap.wifi_ssid = cached_wifi_ssid_;
  snap.bluetooth_powered = bluetooth_powered_;
  // Bluetooth Discoverable defaults strictly to false unless pairing sheet is open (#937)!
  snap.bluetooth_discoverable = bluetooth_powered_ && bluetooth_pairing_sheet_open_;
  snap.connected_bluetooth_audio = connected_bt_device_;

  const std::string cmdline = ReadFileLineTrimmed(proc_cmdline_path);
  if (cmdline.find("intochat.mode=ephemeral") != std::string::npos) {
    snap.boot_mode = "ephemeral";
  } else if (cmdline.find("intochat.mode=portable") != std::string::npos) {
    snap.boot_mode = "portable";
  } else if (cmdline.find("intochat.mode=installer") != std::string::npos) {
    snap.boot_mode = "installer";
  } else {
    snap.boot_mode = "installed";
  }
  if (cmdline.find("intochat.slot=B") != std::string::npos ||
      cmdline.find("intochat.slot=b") != std::string::npos) {
    snap.active_slot = "B";
  }

  // Read /sys/class/power_supply
  if (DIR* pdir = opendir(sysfs_power_root.c_str())) {
    while (dirent* ent = readdir(pdir)) {
      if (ent->d_name[0] == '.') continue;
      const std::string base = sysfs_power_root + "/" + ent->d_name;
      const std::string type = ReadFileLineTrimmed(base + "/type");
      if (type == "Mains" || std::strncmp(ent->d_name, "AC", 2) == 0 ||
          std::strncmp(ent->d_name, "ADP", 3) == 0) {
        const std::string online = ReadFileLineTrimmed(base + "/online");
        if (!online.empty()) {
          snap.on_ac_power = (online == "1");
        }
      } else if (type == "Battery" || std::strncmp(ent->d_name, "BAT", 3) == 0) {
        snap.has_battery = true;
        const std::string cap = ReadFileLineTrimmed(base + "/capacity");
        if (!cap.empty()) {
          snap.battery_percent = std::clamp(std::atoi(cap.c_str()), 0, 100);
        }
        const std::string status = ReadFileLineTrimmed(base + "/status");
        snap.is_charging = (status == "Charging");
      }
    }
    closedir(pdir);
  }

  // Read /sys/class/backlight
  if (DIR* bdir = opendir(sysfs_backlight_root.c_str())) {
    while (dirent* ent = readdir(bdir)) {
      if (ent->d_name[0] == '.') continue;
      const std::string base = sysfs_backlight_root + "/" + ent->d_name;
      const int max_b = std::atoi(ReadFileLineTrimmed(base + "/max_brightness").c_str());
      const int cur_b = std::atoi(ReadFileLineTrimmed(base + "/brightness").c_str());
      if (max_b > 0) {
        snap.brightness_percent = std::clamp((cur_b * 100) / max_b, 5, 100);
        cached_brightness_percent_ = snap.brightness_percent;
        break;
      }
    }
    closedir(bdir);
  }

  return snap;
}

bool OsHardwareAndPlatformChannels::SendGracefulPowerRequestOverKernelUds(
    const std::string& uds_path,
    const std::string& action) {
  // CRITICAL INVARIANT (#934): NEVER call reboot(2) directly from the UI process!
  // Always dispatch graceful drain over /run/intochat/neurons.sock so IntoChat.OS.Kernel
  // deactivates Orleans grains and flushes RelateGraphs checkpoints before PID 1 powers off.
  if (uds_path.empty() || uds_path.size() >= sizeof(sockaddr_un::sun_path)) {
    return false;
  }
  const int fd = socket(AF_UNIX, SOCK_STREAM | SOCK_CLOEXEC, 0);
  if (fd < 0) {
    return false;
  }
  sockaddr_un addr{};
  addr.sun_family = AF_UNIX;
  std::strncpy(addr.sun_path, uds_path.c_str(), sizeof(addr.sun_path) - 1);
  if (connect(fd, reinterpret_cast<const sockaddr*>(&addr), sizeof(addr)) != 0) {
    close(fd);
    return false;
  }

  const std::string body = "{\"action\":\"" + JsonEscape(action) + "\"}";
  std::ostringstream req;
  req << "POST /system/v1/power HTTP/1.1\r\n"
      << "Host: localhost\r\n"
      << "Content-Type: application/json\r\n"
      << "Content-Length: " << body.size() << "\r\n"
      << "Connection: close\r\n\r\n"
      << body;
  const std::string wire = req.str();
  const ssize_t sent = send(fd, wire.data(), wire.size(), MSG_NOSIGNAL);
  close(fd);
  return sent == static_cast<ssize_t>(wire.size());
}

std::string OsHardwareAndPlatformChannels::HandleJsonMethodCall(
    const std::string& channel,
    const std::string& json_method_call) {
  std::string method;
  if (!ExtractJsonStringField(json_method_call, "method", &method)) {
    return "[\"bad_request\",\"Missing method field\",null]";
  }

  if (channel == "flutter/platform") {
    if (method == "Clipboard.setData") {
      std::string text;
      (void)ExtractJsonStringField(json_method_call, "text", &text);
      if (!clipboard_.SetText(text)) {
        return "[\"clipboard_limit\",\"Clipboard exceeds 16 MiB mlock limit\",null]";
      }
      return "[null]";
    }
    if (method == "Clipboard.getData") {
      return "[{\"text\":\"" + JsonEscape(clipboard_.GetText()) + "\"}]";
    }
    if (method == "Clipboard.hasStrings") {
      return std::string("[{\"value\":") +
             (clipboard_.size_bytes() > 0 ? "true" : "false") + "}]";
    }
    if (method == "SystemChrome.setApplicationSwitcherDescription" ||
        method == "SystemSound.play" ||
        method == "HapticFeedback.vibrate" ||
        method == "SystemMouseCursor.activateSystemCursor") {
      return "[null]";
    }
    return "[null]";
  }

  if (channel == "flutter/textinput") {
    if (method == "TextInput.setClient") {
      text_client_id_ = 1;
      return "[null]";
    }
    if (method == "TextInput.clearClient" || method == "TextInput.hide") {
      text_client_id_ = 0;
      return "[null]";
    }
    if (method == "TextInput.show") {
      return "[null]";
    }
    if (method == "TextInput.setEditingState") {
      std::string text;
      int base = 0;
      int extent = 0;
      (void)ExtractJsonStringField(json_method_call, "text", &text);
      (void)ExtractJsonIntField(json_method_call, "selectionBase", &base);
      (void)ExtractJsonIntField(json_method_call, "selectionExtent", &extent);
      text_input_.SetState(text, base, extent);
      return "[null]";
    }
    return "[null]";
  }

  if (channel == "intochat.os/hardware") {
    if (method == "getHardwareSnapshot") {
      const auto s = ReadHardwareSnapshot();
      std::ostringstream out;
      out << "[{"
          << "\"available\":true,"
          << "\"bootMode\":\"" << JsonEscape(s.boot_mode) << "\","
          << "\"activeSlot\":\"" << JsonEscape(s.active_slot) << "\","
          << "\"batteryPercent\":" << s.battery_percent << ","
          << "\"hasBattery\":" << (s.has_battery ? "true" : "false") << ","
          << "\"onAcPower\":" << (s.on_ac_power ? "true" : "false") << ","
          << "\"isCharging\":" << (s.is_charging ? "true" : "false") << ","
          << "\"brightnessPercent\":" << s.brightness_percent << ","
          << "\"volumePercent\":" << s.volume_percent << ","
          << "\"muted\":" << (s.muted ? "true" : "false") << ","
          << "\"wifiSsid\":\"" << JsonEscape(s.wifi_ssid) << "\","
          << "\"bluetoothPowered\":" << (s.bluetooth_powered ? "true" : "false") << ","
          << "\"bluetoothDiscoverable\":" << (s.bluetooth_discoverable ? "true" : "false") << ","
          << "\"connectedBluetoothAudio\":\"" << JsonEscape(s.connected_bluetooth_audio) << "\","
          << "\"gpuSleepingD3Cold\":" << (s.gpu_sleeping_d3cold ? "true" : "false")
          << "}]";
      return out.str();
    }
    if (method == "setBrightness") {
      int pct = 80;
      (void)ExtractJsonIntField(json_method_call, "percent", &pct);
      cached_brightness_percent_ = std::clamp(pct, 5, 100);
      (void)WriteSysfsBacklightPercent(cached_brightness_percent_);
      return "[" + std::to_string(cached_brightness_percent_) + "]";
    }
    if (method == "setAudioVolume") {
      int pct = cached_volume_percent_;
      bool muted = cached_muted_;
      (void)ExtractJsonIntField(json_method_call, "percent", &pct);
      (void)ExtractJsonBoolField(json_method_call, "muted", &muted);
      cached_volume_percent_ = std::clamp(pct, 0, 100);
      cached_muted_ = muted;
      return "[true]";
    }
    if (method == "connectWifi") {
      std::string ssid;
      (void)ExtractJsonStringField(json_method_call, "ssid", &ssid);
      cached_wifi_ssid_ = ssid;
      return "[true]";
    }
    if (method == "scanWifiNetworks") {
      return "[[{\"ssid\":\"" +
             JsonEscape(cached_wifi_ssid_.empty() ? "Sovereign-WPA3" : cached_wifi_ssid_) +
             "\",\"rssi\":-46,\"security\":\"WPA3-SAE\"}]]";
    }
    if (method == "setBluetoothPowered") {
      bool powered = false;
      (void)ExtractJsonBoolField(json_method_call, "powered", &powered);
      bluetooth_powered_ = powered;
      if (!powered) {
        bluetooth_pairing_sheet_open_ = false;
        connected_bt_device_.clear();
      }
      return "[true]";
    }
    if (method == "setBluetoothPairingWindowOpen") {
      bool open = false;
      (void)ExtractJsonBoolField(json_method_call, "open", &open);
      bluetooth_pairing_sheet_open_ = bluetooth_powered_ && open;
      return "[true]";
    }
    if (method == "pairBluetoothDevice") {
      std::string name;
      if (!ExtractJsonStringField(json_method_call, "name", &name)) {
        (void)ExtractJsonStringField(json_method_call, "mac", &name);
      }
      connected_bt_device_ = name;
      bluetooth_pairing_sheet_open_ = false;
      return "[true]";
    }
    if (method == "disconnectBluetoothDevice") {
      connected_bt_device_.clear();
      return "[true]";
    }
    if (method == "clearClipboard") {
      clipboard_.SecureClear();
      return "[true]";
    }
    if (method == "requestPowerAction") {
      std::string action = "poweroff";
      (void)ExtractJsonStringField(json_method_call, "action", &action);
      if (action != "poweroff" && action != "reboot" && action != "reboot-update") {
        return "[\"invalid_action\",\"Unsupported power action\",null]";
      }
      bool accepted = false;
      if (kernel_power_drain_cb_) {
        accepted = kernel_power_drain_cb_(action);
      } else {
        const char* uds = std::getenv("INTOCHAT_KERNEL_UDS");
        accepted = SendGracefulPowerRequestOverKernelUds(
            uds != nullptr ? uds : "/run/intochat/neurons.sock", action);
      }
      return accepted ? "[true]" : "[false]";
    }
  }

  if (channel == "intochat.os/audio") {
    if (method == "initializePipeWire") {
      return InitializePipeWireAudio() ? "[true]" : "[false]";
    }
    if (method == "listDevices") {
      return "[{\"inputs\":[{\"id\":\"pw-default-mic\",\"label\":\"PipeWire Low-Latency Microphone\"}],"
             "\"outputs\":[{\"id\":\"pw-default-sink\",\"label\":\"PipeWire Low-Latency Speakers\"}]}]";
    }
    return "[true]";
  }

  return "[null]";
}

void OsHardwareAndPlatformChannels::OnKeyCommittedToTextInput(
    uint32_t evdev_code,
    bool ctrl_pressed,
    const std::string& utf8_text) {
  if (text_client_id_ <= 0) {
    return;
  }

  bool mutated = false;
  if (ctrl_pressed) {
    if (evdev_code == KEY_A) {
      text_input_.SelectAll();
      mutated = true;
    } else if (evdev_code == KEY_C) {
      const std::string sel = text_input_.SelectedText();
      if (!sel.empty()) {
        (void)clipboard_.SetText(sel);
      }
    } else if (evdev_code == KEY_X) {
      const std::string sel = text_input_.SelectedText();
      if (!sel.empty()) {
        (void)clipboard_.SetText(sel);
        text_input_.InsertUtf8("");
        mutated = true;
      }
    } else if (evdev_code == KEY_V) {
      const std::string pasted = clipboard_.GetText();
      if (!pasted.empty()) {
        text_input_.InsertUtf8(pasted);
        mutated = true;
      }
    }
  } else if (evdev_code == KEY_BACKSPACE) {
    text_input_.Backspace();
    mutated = true;
  } else if (evdev_code == KEY_DELETE) {
    text_input_.DeleteForward();
    mutated = true;
  } else if (evdev_code == KEY_LEFT) {
    text_input_.MoveCaretLeft(false);
    mutated = true;
  } else if (evdev_code == KEY_RIGHT) {
    text_input_.MoveCaretRight(false);
    mutated = true;
  } else if (!utf8_text.empty()) {
    text_input_.InsertUtf8(utf8_text);
    mutated = true;
  }

  if (mutated) {
    PushEditingStateToFlutter();
  }
}

void OsHardwareAndPlatformChannels::NotifySessionLocked() {
  // Securely wipe mlock()ed RAM clipboard on lock screen activation (#927, #939).
  clipboard_.SecureClear();
  bluetooth_pairing_sheet_open_ = false;
  if (send_to_flutter_) {
    send_to_flutter_("intochat.os/hardware",
                     "{\"method\":\"onSessionLockRequested\",\"args\":{}}");
  }
}

void OsHardwareAndPlatformChannels::PushEditingStateToFlutter() {
  if (!send_to_flutter_ || text_client_id_ <= 0) {
    return;
  }
  std::ostringstream msg;
  msg << "{\"method\":\"TextInputClient.updateEditingState\",\"args\":["
      << text_client_id_ << ",{"
      << "\"text\":\"" << JsonEscape(text_input_.text) << "\","
      << "\"selectionBase\":" << text_input_.selection_base << ","
      << "\"selectionExtent\":" << text_input_.selection_extent << ","
      << "\"composingBase\":-1,\"composingExtent\":-1}]}";
  send_to_flutter_("flutter/textinput", msg.str());
}

}  // namespace intochat::drm
