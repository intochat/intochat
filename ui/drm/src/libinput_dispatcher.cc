#include "flutter_hid_keymap.h"

#include <fcntl.h>
#include <linux/input-event-codes.h>
#include <unistd.h>
#include <xkbcommon/xkbcommon-keysyms.h>

#include <algorithm>
#include <cstring>

namespace intochat::drm {

uint64_t FlutterHidKeymap::EvdevToFlutterPhysicalKey(uint32_t evdev_keycode) {
  // Flutter PhysicalKeyboardKey encodes USB HID Keyboard Usage Page (0x00070000 | usage).
  constexpr uint64_t kUsbHidPage = 0x00070000ULL;
  if (evdev_keycode >= KEY_A && evdev_keycode <= KEY_Z) {
    // Handle QWERTY row layout via explicit table below.
  }
  switch (evdev_keycode) {
    case KEY_ESC: return kUsbHidPage | 0x0029;
    case KEY_1: return kUsbHidPage | 0x001e;
    case KEY_2: return kUsbHidPage | 0x001f;
    case KEY_3: return kUsbHidPage | 0x0020;
    case KEY_4: return kUsbHidPage | 0x0021;
    case KEY_5: return kUsbHidPage | 0x0022;
    case KEY_6: return kUsbHidPage | 0x0023;
    case KEY_7: return kUsbHidPage | 0x0024;
    case KEY_8: return kUsbHidPage | 0x0025;
    case KEY_9: return kUsbHidPage | 0x0026;
    case KEY_0: return kUsbHidPage | 0x0027;
    case KEY_MINUS: return kUsbHidPage | 0x002d;
    case KEY_EQUAL: return kUsbHidPage | 0x002e;
    case KEY_BACKSPACE: return kUsbHidPage | 0x002a;
    case KEY_TAB: return kUsbHidPage | 0x002b;
    case KEY_Q: return kUsbHidPage | 0x0014;
    case KEY_W: return kUsbHidPage | 0x001a;
    case KEY_E: return kUsbHidPage | 0x0008;
    case KEY_R: return kUsbHidPage | 0x0015;
    case KEY_T: return kUsbHidPage | 0x0017;
    case KEY_Y: return kUsbHidPage | 0x001c;
    case KEY_U: return kUsbHidPage | 0x0018;
    case KEY_I: return kUsbHidPage | 0x000c;
    case KEY_O: return kUsbHidPage | 0x0012;
    case KEY_P: return kUsbHidPage | 0x0013;
    case KEY_LEFTBRACE: return kUsbHidPage | 0x002f;
    case KEY_RIGHTBRACE: return kUsbHidPage | 0x0030;
    case KEY_ENTER: return kUsbHidPage | 0x0028;
    case KEY_LEFTCTRL: return kUsbHidPage | 0x00e0;
    case KEY_A: return kUsbHidPage | 0x0004;
    case KEY_S: return kUsbHidPage | 0x0016;
    case KEY_D: return kUsbHidPage | 0x0007;
    case KEY_F: return kUsbHidPage | 0x0009;
    case KEY_G: return kUsbHidPage | 0x000a;
    case KEY_H: return kUsbHidPage | 0x000b;
    case KEY_J: return kUsbHidPage | 0x000d;
    case KEY_K: return kUsbHidPage | 0x000e;
    case KEY_L: return kUsbHidPage | 0x000f;
    case KEY_SEMICOLON: return kUsbHidPage | 0x0033;
    case KEY_APOSTROPHE: return kUsbHidPage | 0x0034;
    case KEY_GRAVE: return kUsbHidPage | 0x0035;  // PhysicalKeyboardKey.backquote (Alt+` switcher!)
    case KEY_LEFTSHIFT: return kUsbHidPage | 0x00e1;
    case KEY_BACKSLASH: return kUsbHidPage | 0x0031;
    case KEY_Z: return kUsbHidPage | 0x001d;
    case KEY_X: return kUsbHidPage | 0x001b;
    case KEY_C: return kUsbHidPage | 0x0006;
    case KEY_V: return kUsbHidPage | 0x0019;
    case KEY_B: return kUsbHidPage | 0x0005;
    case KEY_N: return kUsbHidPage | 0x0011;
    case KEY_M: return kUsbHidPage | 0x0010;
    case KEY_COMMA: return kUsbHidPage | 0x0036;
    case KEY_DOT: return kUsbHidPage | 0x0037;
    case KEY_SLASH: return kUsbHidPage | 0x0038;
    case KEY_RIGHTSHIFT: return kUsbHidPage | 0x00e5;
    case KEY_LEFTALT: return kUsbHidPage | 0x00e2;   // PhysicalKeyboardKey.altLeft
    case KEY_SPACE: return kUsbHidPage | 0x002c;
    case KEY_CAPSLOCK: return kUsbHidPage | 0x0039;
    case KEY_RIGHTCTRL: return kUsbHidPage | 0x00e4;
    case KEY_RIGHTALT: return kUsbHidPage | 0x00e6;  // PhysicalKeyboardKey.altRight
    case KEY_HOME: return kUsbHidPage | 0x004a;
    case KEY_UP: return kUsbHidPage | 0x0052;
    case KEY_PAGEUP: return kUsbHidPage | 0x004b;
    case KEY_LEFT: return kUsbHidPage | 0x0050;
    case KEY_RIGHT: return kUsbHidPage | 0x004f;
    case KEY_END: return kUsbHidPage | 0x004d;
    case KEY_DOWN: return kUsbHidPage | 0x0051;
    case KEY_PAGEDOWN: return kUsbHidPage | 0x004e;
    case KEY_INSERT: return kUsbHidPage | 0x0049;
    case KEY_DELETE: return kUsbHidPage | 0x004c;
    case KEY_LEFTMETA: return kUsbHidPage | 0x00e3;  // Super/Meta Left
    case KEY_RIGHTMETA: return kUsbHidPage | 0x00e7;
    default:
      return 0x1100000000ULL | evdev_keycode;
  }
}

uint64_t FlutterHidKeymap::XkbSymToFlutterLogicalKey(xkb_keysym_t sym) {
  // Printable ASCII (including '`' = 0x60 backquote, 'k' = 0x6b, ' ' = 0x20)
  // maps directly to its lowercase Unicode scalar value in Flutter's LogicalKeyboardKey.
  if (sym >= 0x20 && sym <= 0x7e) {
    if (sym >= 'A' && sym <= 'Z') {
      return static_cast<uint64_t>(sym - 'A' + 'a');
    }
    return static_cast<uint64_t>(sym);
  }

  switch (sym) {
    case XKB_KEY_Escape: return 0x0010000001bULL;     // LogicalKeyboardKey.escape
    case XKB_KEY_Return:
    case XKB_KEY_KP_Enter: return 0x0010000000dULL;   // LogicalKeyboardKey.enter
    case XKB_KEY_BackSpace: return 0x00100000008ULL;  // LogicalKeyboardKey.backspace
    case XKB_KEY_Tab:
    case XKB_KEY_ISO_Left_Tab: return 0x00100000009ULL;
    case XKB_KEY_Delete: return 0x0010000007fULL;
    case XKB_KEY_Left: return 0x00100000302ULL;
    case XKB_KEY_Right: return 0x00100000303ULL;
    case XKB_KEY_Up: return 0x00100000304ULL;
    case XKB_KEY_Down: return 0x00100000301ULL;
    case XKB_KEY_Home: return 0x00100000306ULL;
    case XKB_KEY_End: return 0x00100000305ULL;
    case XKB_KEY_Alt_L: return 0x00200000104ULL;      // LogicalKeyboardKey.altLeft
    case XKB_KEY_Alt_R: return 0x00200000105ULL;      // LogicalKeyboardKey.altRight
    case XKB_KEY_Control_L: return 0x00200000100ULL;
    case XKB_KEY_Control_R: return 0x00200000101ULL;
    case XKB_KEY_Shift_L: return 0x00200000102ULL;
    case XKB_KEY_Shift_R: return 0x00200000103ULL;
    case XKB_KEY_Super_L: return 0x00200000106ULL;    // LogicalKeyboardKey.metaLeft
    case XKB_KEY_Super_R: return 0x00200000107ULL;
    default: {
      const uint32_t utf32 = xkb_keysym_to_utf32(sym);
      if (utf32 > 0) {
        return static_cast<uint64_t>(utf32);
      }
      return 0x01400000000ULL | static_cast<uint64_t>(sym);
    }
  }
}

LibinputDispatcher::~LibinputDispatcher() { Shutdown(); }

bool LibinputDispatcher::InitializeXkbOnly(const char* layout) {
  if (xkb_state_ != nullptr) {
    xkb_state_unref(xkb_state_);
    xkb_state_ = nullptr;
  }
  if (xkb_keymap_ != nullptr) {
    xkb_keymap_unref(xkb_keymap_);
    xkb_keymap_ = nullptr;
  }
  if (xkb_ctx_ == nullptr) {
    xkb_ctx_ = xkb_context_new(XKB_CONTEXT_NO_FLAGS);
    if (xkb_ctx_ == nullptr) {
      return false;
    }
  }

  xkb_rule_names names{};
  names.layout = layout;
  xkb_keymap_ =
      xkb_keymap_new_from_names(xkb_ctx_, &names, XKB_KEYMAP_COMPILE_NO_FLAGS);
  if (xkb_keymap_ == nullptr) {
    return false;
  }
  xkb_state_ = xkb_state_new(xkb_keymap_);
  return xkb_state_ != nullptr;
}

bool LibinputDispatcher::Initialize(udev* udev_ctx,
                                    uint32_t screen_width,
                                    uint32_t screen_height) {
  Shutdown();
  screen_width_ = std::max(1U, screen_width);
  screen_height_ = std::max(1U, screen_height);
  pointer_x_ = screen_width_ / 2.0;
  pointer_y_ = screen_height_ / 2.0;

  if (!InitializeXkbOnly("us")) {
    return false;
  }
  if (udev_ctx == nullptr) {
    return false;
  }

  static const libinput_interface iface = {
      &LibinputDispatcher::OpenRestricted,
      &LibinputDispatcher::CloseRestricted,
  };
  li_ = libinput_udev_create_context(&iface, this, udev_ctx);
  if (li_ == nullptr) {
    Shutdown();
    return false;
  }
  if (libinput_udev_assign_seat(li_, "seat0") != 0) {
    Shutdown();
    return false;
  }
  return true;
}

void LibinputDispatcher::Shutdown() {
  if (li_ != nullptr) {
    libinput_unref(li_);
    li_ = nullptr;
  }
  if (xkb_state_ != nullptr) {
    xkb_state_unref(xkb_state_);
    xkb_state_ = nullptr;
  }
  if (xkb_keymap_ != nullptr) {
    xkb_keymap_unref(xkb_keymap_);
    xkb_keymap_ = nullptr;
  }
  if (xkb_ctx_ != nullptr) {
    xkb_context_unref(xkb_ctx_);
    xkb_ctx_ = nullptr;
  }
}

int LibinputDispatcher::fd() const {
  return li_ != nullptr ? libinput_get_fd(li_) : -1;
}

void LibinputDispatcher::UpdateScreenBounds(uint32_t width, uint32_t height) {
  screen_width_ = std::max(1U, width);
  screen_height_ = std::max(1U, height);
  pointer_x_ = std::clamp(pointer_x_, 0.0, static_cast<double>(screen_width_ - 1));
  pointer_y_ = std::clamp(pointer_y_, 0.0, static_cast<double>(screen_height_ - 1));
}

void LibinputDispatcher::SetCallbacks(PointerEventSink on_pointer,
                                      KeyEventSink on_key,
                                      LidSwitchSink on_lid,
                                      HotkeySink on_hotkey) {
  on_pointer_ = std::move(on_pointer);
  on_key_ = std::move(on_key);
  on_lid_ = std::move(on_lid);
  on_hotkey_ = std::move(on_hotkey);
}

DecodedKeyChord LibinputDispatcher::TranslateKeyWithXkb(uint32_t evdev_keycode,
                                                        bool is_press) {
  DecodedKeyChord out;
  out.physical_usb_hid = FlutterHidKeymap::EvdevToFlutterPhysicalKey(evdev_keycode);

  if (evdev_keycode == KEY_LEFTMETA || evdev_keycode == KEY_RIGHTMETA) {
    super_down_ = is_press;
  }

  if (is_press) {
    switch (evdev_keycode) {
      case KEY_BRIGHTNESSDOWN:
        out.hotkey = HardwareHotkeyAction::kBrightnessDown;
        break;
      case KEY_BRIGHTNESSUP:
        out.hotkey = HardwareHotkeyAction::kBrightnessUp;
        break;
      case KEY_MUTE:
        out.hotkey = HardwareHotkeyAction::kAudioMute;
        break;
      case KEY_VOLUMEDOWN:
        out.hotkey = HardwareHotkeyAction::kAudioVolumeDown;
        break;
      case KEY_VOLUMEUP:
        out.hotkey = HardwareHotkeyAction::kAudioVolumeUp;
        break;
      case KEY_POWER:
        out.hotkey = HardwareHotkeyAction::kPowerButton;
        break;
      case KEY_L:
        if (super_down_) {
          out.hotkey = HardwareHotkeyAction::kLockScreenSuperL;
        }
        break;
      default:
        break;
    }
  }

  if (xkb_state_ != nullptr) {
    const xkb_keycode_t xkb_code = evdev_keycode + 8;
    const xkb_keysym_t sym = xkb_state_key_get_one_sym(xkb_state_, xkb_code);
    out.xkb_keysym = sym;
    out.logical_key = FlutterHidKeymap::XkbSymToFlutterLogicalKey(sym);

    if (is_press) {
      char utf8_buf[64] = {};
      const int n =
          xkb_state_key_get_utf8(xkb_state_, xkb_code, utf8_buf, sizeof(utf8_buf));
      if (n > 0 && static_cast<unsigned char>(utf8_buf[0]) >= 0x20 &&
          utf8_buf[0] != 0x7f) {
        out.utf8_text.assign(utf8_buf, static_cast<size_t>(n));
      }
    }
    xkb_state_update_key(xkb_state_, xkb_code, is_press ? XKB_KEY_DOWN : XKB_KEY_UP);
  } else {
    out.logical_key = out.physical_usb_hid;
  }
  return out;
}

void LibinputDispatcher::ConfigureDevice(libinput_device* dev) {
  if (dev == nullptr) {
    return;
  }
  if (libinput_device_config_tap_get_finger_count(dev) > 0) {
    (void)libinput_device_config_tap_set_enabled(dev, LIBINPUT_CONFIG_TAP_ENABLED);
  }
  if (libinput_device_config_scroll_has_natural_scroll(dev) != 0) {
    (void)libinput_device_config_scroll_set_natural_scroll_enabled(dev, 1);
  }
  if (libinput_device_config_dwt_is_available(dev) != 0) {
    (void)libinput_device_config_dwt_set_enabled(dev, LIBINPUT_CONFIG_DWT_ENABLED);
  }
}

void LibinputDispatcher::DispatchReadableEvents() {
  if (li_ == nullptr || libinput_dispatch(li_) != 0) {
    return;
  }

  while (libinput_event* ev = libinput_get_event(li_)) {
    const auto type = libinput_event_get_type(ev);
    switch (type) {
      case LIBINPUT_EVENT_DEVICE_ADDED:
        ConfigureDevice(libinput_event_get_device(ev));
        break;

      case LIBINPUT_EVENT_KEYBOARD_KEY: {
        auto* kev = libinput_event_get_keyboard_event(ev);
        const uint32_t code = libinput_event_keyboard_get_key(kev);
        const bool pressed =
            libinput_event_keyboard_get_key_state(kev) == LIBINPUT_KEY_STATE_PRESSED;
        const uint64_t ts_us = libinput_event_keyboard_get_time_usec(kev);
        const auto decoded = TranslateKeyWithXkb(code, pressed);

        if (decoded.hotkey != HardwareHotkeyAction::kNone && on_hotkey_) {
          on_hotkey_(decoded.hotkey);
        }
        if (on_key_) {
          FlutterKeyEvent fke{};
          fke.struct_size = sizeof(FlutterKeyEvent);
          fke.timestamp = static_cast<double>(ts_us);
          fke.type = pressed ? kFlutterKeyEventTypeDown : kFlutterKeyEventTypeUp;
          fke.physical = decoded.physical_usb_hid;
          fke.logical = decoded.logical_key;
          fke.character =
              decoded.utf8_text.empty() ? nullptr : decoded.utf8_text.c_str();
          fke.synthesized = false;
          on_key_(fke, decoded.utf8_text);
        }
        break;
      }

      case LIBINPUT_EVENT_POINTER_MOTION:
      case LIBINPUT_EVENT_POINTER_MOTION_ABSOLUTE: {
        auto* pev = libinput_event_get_pointer_event(ev);
        if (type == LIBINPUT_EVENT_POINTER_MOTION) {
          pointer_x_ += libinput_event_pointer_get_dx(pev);
          pointer_y_ += libinput_event_pointer_get_dy(pev);
        } else {
          pointer_x_ = libinput_event_pointer_get_absolute_x_transformed(pev, screen_width_);
          pointer_y_ = libinput_event_pointer_get_absolute_y_transformed(pev, screen_height_);
        }
        pointer_x_ = std::clamp(pointer_x_, 0.0, static_cast<double>(screen_width_ - 1));
        pointer_y_ = std::clamp(pointer_y_, 0.0, static_cast<double>(screen_height_ - 1));

        if (on_pointer_) {
          if (!pointer_added_) {
            FlutterPointerEvent add{};
            add.struct_size = sizeof(FlutterPointerEvent);
            add.phase = kAdd;
            add.timestamp = libinput_event_pointer_get_time_usec(pev);
            add.x = pointer_x_;
            add.y = pointer_y_;
            add.device_kind = kFlutterPointerDeviceKindMouse;
            on_pointer_(add);
            pointer_added_ = true;
          }
          FlutterPointerEvent move{};
          move.struct_size = sizeof(FlutterPointerEvent);
          move.phase = pressed_buttons_ != 0 ? kMove : kHover;
          move.timestamp = libinput_event_pointer_get_time_usec(pev);
          move.x = pointer_x_;
          move.y = pointer_y_;
          move.device_kind = kFlutterPointerDeviceKindMouse;
          move.buttons = pressed_buttons_;
          on_pointer_(move);
        }
        break;
      }

      case LIBINPUT_EVENT_POINTER_BUTTON: {
        auto* pev = libinput_event_get_pointer_event(ev);
        const uint32_t btn = libinput_event_pointer_get_button(pev);
        const bool down =
            libinput_event_pointer_get_button_state(pev) == LIBINPUT_BUTTON_STATE_PRESSED;
        int64_t mask = kFlutterPointerButtonMousePrimary;
        if (btn == BTN_RIGHT) mask = kFlutterPointerButtonMouseSecondary;
        else if (btn == BTN_MIDDLE) mask = kFlutterPointerButtonMouseMiddle;

        const int64_t prev = pressed_buttons_;
        if (down) pressed_buttons_ |= mask;
        else pressed_buttons_ &= ~mask;

        if (on_pointer_) {
          FlutterPointerEvent pe{};
          pe.struct_size = sizeof(FlutterPointerEvent);
          pe.phase = (prev == 0 && pressed_buttons_ != 0)
                         ? kDown
                         : (pressed_buttons_ == 0 ? kUp : kMove);
          pe.timestamp = libinput_event_pointer_get_time_usec(pev);
          pe.x = pointer_x_;
          pe.y = pointer_y_;
          pe.device_kind = kFlutterPointerDeviceKindMouse;
          pe.buttons = pressed_buttons_;
          on_pointer_(pe);
        }
        break;
      }

      case LIBINPUT_EVENT_POINTER_SCROLL_WHEEL:
      case LIBINPUT_EVENT_POINTER_SCROLL_FINGER:
      case LIBINPUT_EVENT_POINTER_SCROLL_CONTINUOUS: {
        auto* pev = libinput_event_get_pointer_event(ev);
        double sx = 0.0;
        double sy = 0.0;
        if (libinput_event_pointer_has_axis(pev, LIBINPUT_POINTER_AXIS_SCROLL_HORIZONTAL) != 0) {
          sx = libinput_event_pointer_get_scroll_value(
              pev, LIBINPUT_POINTER_AXIS_SCROLL_HORIZONTAL);
        }
        if (libinput_event_pointer_has_axis(pev, LIBINPUT_POINTER_AXIS_SCROLL_VERTICAL) != 0) {
          sy = libinput_event_pointer_get_scroll_value(
              pev, LIBINPUT_POINTER_AXIS_SCROLL_VERTICAL);
        }
        if (type == LIBINPUT_EVENT_POINTER_SCROLL_WHEEL) {
          sx *= 24.0;
          sy *= 24.0;
        }
        if (on_pointer_) {
          FlutterPointerEvent scroll{};
          scroll.struct_size = sizeof(FlutterPointerEvent);
          scroll.phase = pressed_buttons_ != 0 ? kMove : kHover;
          scroll.timestamp = libinput_event_pointer_get_time_usec(pev);
          scroll.x = pointer_x_;
          scroll.y = pointer_y_;
          scroll.signal_kind = kFlutterPointerSignalKindScroll;
          scroll.scroll_delta_x = sx;
          scroll.scroll_delta_y = sy;
          scroll.device_kind = kFlutterPointerDeviceKindMouse;
          scroll.buttons = pressed_buttons_;
          on_pointer_(scroll);
        }
        break;
      }

      case LIBINPUT_EVENT_TOUCH_DOWN:
      case LIBINPUT_EVENT_TOUCH_MOTION:
      case LIBINPUT_EVENT_TOUCH_UP: {
        auto* tev = libinput_event_get_touch_event(ev);
        FlutterPointerEvent pe{};
        pe.struct_size = sizeof(FlutterPointerEvent);
        pe.timestamp = libinput_event_touch_get_time_usec(tev);
        pe.device = libinput_event_touch_get_seat_slot(tev);
        pe.device_kind = kFlutterPointerDeviceKindTouch;
        if (type == LIBINPUT_EVENT_TOUCH_UP) {
          pe.phase = kUp;
          pe.x = pointer_x_;
          pe.y = pointer_y_;
        } else {
          pe.phase = (type == LIBINPUT_EVENT_TOUCH_DOWN) ? kDown : kMove;
          pe.x = libinput_event_touch_get_x_transformed(tev, screen_width_);
          pe.y = libinput_event_touch_get_y_transformed(tev, screen_height_);
          pointer_x_ = pe.x;
          pointer_y_ = pe.y;
        }
        if (on_pointer_) {
          on_pointer_(pe);
        }
        break;
      }

      case LIBINPUT_EVENT_SWITCH_TOGGLE: {
        auto* sev = libinput_event_get_switch_event(ev);
        if (libinput_event_switch_get_switch(sev) == LIBINPUT_SWITCH_LID &&
            on_lid_) {
          const bool closed = libinput_event_switch_get_switch_state(sev) ==
                              LIBINPUT_SWITCH_STATE_ON;
          on_lid_(closed);
        }
        break;
      }

      default:
        break;
    }
    libinput_event_destroy(ev);
  }
}

int LibinputDispatcher::OpenRestricted(const char* path,
                                       int flags,
                                       void* /*user_data*/) {
  const int fd = open(path, flags | O_CLOEXEC);
  return fd < 0 ? -errno : fd;
}

void LibinputDispatcher::CloseRestricted(int fd, void* /*user_data*/) {
  if (fd >= 0) {
    close(fd);
  }
}

}  // namespace intochat::drm
