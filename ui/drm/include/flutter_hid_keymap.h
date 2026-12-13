#pragma once

#include <libinput.h>
#include <libudev.h>
#include <xkbcommon/xkbcommon.h>

#include <cstdint>
#include <functional>
#include <string>

#include "embedder.h"

namespace intochat::drm {

enum class HardwareHotkeyAction {
  kNone = 0,
  kBrightnessDown,
  kBrightnessUp,
  kAudioMute,
  kAudioVolumeDown,
  kAudioVolumeUp,
  kPowerButton,
  kLockScreenSuperL,
};

struct DecodedKeyChord {
  uint64_t physical_usb_hid = 0;
  uint64_t logical_key = 0;
  uint32_t xkb_keysym = 0;
  std::string utf8_text;
  HardwareHotkeyAction hotkey = HardwareHotkeyAction::kNone;
};

class FlutterHidKeymap {
 public:
  // Maps Linux evdev keycode (e.g. KEY_ESC=1, KEY_GRAVE=41, KEY_K=37, KEY_LEFTALT=56, KEY_LEFTMETA=125)
  // to Flutter's USB HID usage page physical key (0x00070000 | hid_usage).
  static uint64_t EvdevToFlutterPhysicalKey(uint32_t evdev_keycode);

  // Maps xkb_keysym_t to Flutter's LogicalKeyboardKey constant.
  static uint64_t XkbSymToFlutterLogicalKey(xkb_keysym_t sym);
};

class LibinputDispatcher {
 public:
  using PointerEventSink = std::function<void(const FlutterPointerEvent&)>;
  using KeyEventSink = std::function<void(const FlutterKeyEvent&, const std::string& utf8)>;
  using LidSwitchSink = std::function<void(bool lid_closed)>;
  using HotkeySink = std::function<void(HardwareHotkeyAction action)>;

  LibinputDispatcher() = default;
  ~LibinputDispatcher();

  LibinputDispatcher(const LibinputDispatcher&) = delete;
  LibinputDispatcher& operator=(const LibinputDispatcher&) = delete;

  bool Initialize(udev* udev_ctx, uint32_t screen_width, uint32_t screen_height);
  void Shutdown();

  int fd() const;
  void UpdateScreenBounds(uint32_t width, uint32_t height);
  double cursor_x() const { return pointer_x_; }
  double cursor_y() const { return pointer_y_; }

  void SetCallbacks(PointerEventSink on_pointer,
                    KeyEventSink on_key,
                    LidSwitchSink on_lid,
                    HotkeySink on_hotkey);

  void DispatchReadableEvents();

  // Pure testable xkb key translator used by both live libinput and unit tests.
  DecodedKeyChord TranslateKeyWithXkb(uint32_t evdev_keycode, bool is_press);
  bool InitializeXkbOnly(const char* layout = "us");

 private:
  void ConfigureDevice(libinput_device* dev);
  static int OpenRestricted(const char* path, int flags, void* user_data);
  static void CloseRestricted(int fd, void* user_data);

  libinput* li_ = nullptr;
  xkb_context* xkb_ctx_ = nullptr;
  xkb_keymap* xkb_keymap_ = nullptr;
  xkb_state* xkb_state_ = nullptr;

  uint32_t screen_width_ = 1920;
  uint32_t screen_height_ = 1080;
  double pointer_x_ = 960.0;
  double pointer_y_ = 540.0;
  int64_t pressed_buttons_ = 0;
  bool pointer_added_ = false;
  bool super_down_ = false;

  PointerEventSink on_pointer_;
  KeyEventSink on_key_;
  LidSwitchSink on_lid_;
  HotkeySink on_hotkey_;
};

}  // namespace intochat::drm
