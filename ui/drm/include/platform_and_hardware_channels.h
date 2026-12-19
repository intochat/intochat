#pragma once

#include <EGL/egl.h>
#include <EGL/eglext.h>

#include <cstddef>
#include <cstdint>
#include <functional>
#include <mutex>
#include <string>
#include <unordered_map>
#include <vector>

#include "embedder.h"

namespace intochat::drm {

// #927: mlock()ed in-memory clipboard (max 16 MiB, explicit_bzero on lock/shutdown,
// zero X11/Wayland clipboard snooping).
class MlockedClipboard {
 public:
  static constexpr size_t kMaxClipboardBytes = 16ULL * 1024ULL * 1024ULL;

  MlockedClipboard() = default;
  ~MlockedClipboard();

  MlockedClipboard(const MlockedClipboard&) = delete;
  MlockedClipboard& operator=(const MlockedClipboard&) = delete;

  bool SetText(const std::string& utf8_text);
  std::string GetText() const;
  void SecureClear();
  size_t size_bytes() const;
  bool is_mlocked() const { return is_mlocked_; }

 private:
  mutable std::mutex mutex_;
  uint8_t* buffer_ = nullptr;
  size_t capacity_ = 0;
  size_t length_ = 0;
  bool is_mlocked_ = false;
};

// #927: Pure UTF-8 aware text input editing model backing 'flutter/textinput'.
struct TextEditingModel {
  std::string text;
  int32_t selection_base = 0;
  int32_t selection_extent = 0;

  void SetState(const std::string& new_text, int32_t base, int32_t extent);
  void InsertUtf8(const std::string& utf8);
  void Backspace();
  void DeleteForward();
  void SelectAll();
  std::string SelectedText() const;
  void MoveCaretLeft(bool extend_selection);
  void MoveCaretRight(bool extend_selection);

  static size_t PrevUtf8CodepointBoundary(const std::string& s, size_t byte_offset);
  static size_t NextUtf8CodepointBoundary(const std::string& s, size_t byte_offset);
  static size_t CodepointOffsetToByteOffset(const std::string& s, int32_t cp_index);
  static int32_t ByteOffsetToCodepointOffset(const std::string& s, size_t byte_offset);
};

// #927 & #938: Zero-copy DMA-BUF external texture bridge + bwrap --unshare-net
// jailed WPE WebKit worker command builder.
struct DmaBufFrameDescriptor {
  int dmabuf_fd = -1;
  uint32_t width = 0;
  uint32_t height = 0;
  uint32_t drm_fourcc = 0;
  uint32_t stride = 0;
  uint64_t modifier = 0;
};

class DmaBufExternalTextureBridge {
 public:
  DmaBufExternalTextureBridge() = default;
  ~DmaBufExternalTextureBridge();

  void BindEglDisplay(EGLDisplay display) { egl_display_ = display; }
  void RegisterTextureFrame(int64_t texture_id, const DmaBufFrameDescriptor& frame);
  void UnregisterTexture(int64_t texture_id);
  bool PopulateFlutterExternalTexture(int64_t texture_id,
                                      size_t width,
                                      size_t height,
                                      FlutterOpenGLTexture* out_texture);

  // Builds the bwrap --unshare-net --cap-drop ALL command line confining the
  // offscreen WPE WebKit worker strictly to the Kernel UDS proxy socket.
  static std::vector<std::string> BuildJailedWpeWebViewCommand(
      const std::string& wpe_worker_binary,
      const std::string& kernel_uds_socket_path,
      const std::string& target_artcraft_path,
      int64_t texture_id);

 private:
  mutable std::mutex mutex_;
  EGLDisplay egl_display_ = EGL_NO_DISPLAY;
  std::unordered_map<int64_t, DmaBufFrameDescriptor> frames_;
};

// #933, #934, #937: Hardware Snapshot & MethodChannel router for:
// - 'flutter/platform' (Clipboard, MouseCursor, HapticFeedback)
// - 'flutter/textinput' (IME editing state)
// - 'intochat.os/hardware' (backlight >= 5% clamp, power_supply, iwd WPA3 Wi-Fi,
//   PipeWire volume/mute, Bluetooth BlueZ Discoverable=false default, Kernel UDS power drain)
// - 'intochat.os/audio' (PipeWire / ALSA low-latency PCM16 16kHz/24kHz mic capture & sink routing)
struct HardwareStatusSnapshot {
  bool available = true;
  std::string boot_mode = "installed";  // ephemeral | portable | installed | installer
  std::string active_slot = "A";
  int battery_percent = 100;
  bool has_battery = false;
  bool on_ac_power = true;
  bool is_charging = false;
  int brightness_percent = 80;
  int volume_percent = 70;
  bool muted = false;
  std::string wifi_ssid;
  int wifi_rssi_dbm = -50;
  bool bluetooth_powered = false;
  bool bluetooth_discoverable = false;  // Strictly false unless pairing sheet open (#937)
  std::string connected_bluetooth_audio;
  bool gpu_sleeping_d3cold = false;
  double gpu_power_watts = 0.0;
};

class OsHardwareAndPlatformChannels {
 public:
  using PlatformMessageSender =
      std::function<void(const std::string& channel, const std::string& json_payload)>;
  using KernelPowerDrainCallback =
      std::function<bool(const std::string& power_action)>;

  OsHardwareAndPlatformChannels();
  ~OsHardwareAndPlatformChannels();

  void SetPlatformMessageSender(PlatformMessageSender sender) {
    send_to_flutter_ = std::move(sender);
  }
  void SetKernelPowerDrainCallback(KernelPowerDrainCallback cb) {
    kernel_power_drain_cb_ = std::move(cb);
  }

  MlockedClipboard& clipboard() { return clipboard_; }
  TextEditingModel& text_input() { return text_input_; }
  bool has_active_text_client() const { return text_client_id_ > 0; }

  // Clamps manual brightness to [5, 100]% of max_brightness so the laptop panel
  // can NEVER be accidentally blacked out to 0%!
  static int ClampBrightnessValue(int requested_percent, int max_brightness);
  bool WriteSysfsBacklightPercent(int requested_percent,
                                  const std::string& sysfs_backlight_root = "/sys/class/backlight");

  HardwareStatusSnapshot ReadHardwareSnapshot(
      const std::string& sysfs_power_root = "/sys/class/power_supply",
      const std::string& sysfs_backlight_root = "/sys/class/backlight",
      const std::string& proc_cmdline_path = "/proc/cmdline");

  // Handles JSON MethodCall messages on 'flutter/platform', 'flutter/textinput',
  // 'intochat.os/hardware', and 'intochat.os/audio', returning the raw JSON
  // MethodChannel response envelope ("[result]" or "[\"code\",\"msg\",null]").
  std::string HandleJsonMethodCall(const std::string& channel,
                                   const std::string& json_method_call);

  // Forwards composed UTF-8 or editing keys into active flutter/textinput client.
  void OnKeyCommittedToTextInput(uint32_t evdev_code,
                                 bool ctrl_pressed,
                                 const std::string& utf8_text);

  void NotifySessionLocked();

  // PipeWire / ALSA runtime probe (#933)
  bool InitializePipeWireAudio();
  bool pipewire_ready() const { return pipewire_initialized_; }

 private:
  void PushEditingStateToFlutter();
  static bool SendGracefulPowerRequestOverKernelUds(const std::string& uds_path,
                                                    const std::string& action);

  MlockedClipboard clipboard_;
  TextEditingModel text_input_;
  int text_client_id_ = 0;

  int cached_volume_percent_ = 70;
  bool cached_muted_ = false;
  int cached_brightness_percent_ = 80;
  std::string cached_wifi_ssid_;
  bool bluetooth_powered_ = false;
  bool bluetooth_pairing_sheet_open_ = false;
  std::string connected_bt_device_;
  bool pipewire_initialized_ = false;

  PlatformMessageSender send_to_flutter_;
  KernelPowerDrainCallback kernel_power_drain_cb_;
};

}  // namespace intochat::drm
