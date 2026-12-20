#include "platform_and_hardware_channels.h"

#include <alsa/asoundlib.h>
#include <dirent.h>
#include <linux/input-event-codes.h>
#include <pipewire/pipewire.h>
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

bool ApplyAlsaMasterPlaybackVolume(int percent, bool muted) {
  snd_mixer_t* mixer = nullptr;
  if (snd_mixer_open(&mixer, 0) < 0 || mixer == nullptr) {
    return false;
  }
  bool applied = false;
  if (snd_mixer_attach(mixer, "default") == 0 &&
      snd_mixer_selem_register(mixer, nullptr, nullptr) == 0 &&
      snd_mixer_load(mixer) == 0) {
    snd_mixer_selem_id_t* sid = nullptr;
    snd_mixer_selem_id_alloca(&sid);
    for (const char* elem_name : {"Master", "PCM", "Speaker"}) {
      snd_mixer_selem_id_set_index(sid, 0);
      snd_mixer_selem_id_set_name(sid, elem_name);
      snd_mixer_elem_t* elem = snd_mixer_find_selem(mixer, sid);
      if (elem == nullptr) {
        continue;
      }
      long min_v = 0;
      long max_v = 0;
      if (snd_mixer_selem_get_playback_volume_range(elem, &min_v, &max_v) == 0 &&
          max_v > min_v) {
        const long scaled = min_v + ((max_v - min_v) * std::clamp(percent, 0, 100)) / 100;
        (void)snd_mixer_selem_set_playback_volume_all(elem, scaled);
        applied = true;
      }
      if (snd_mixer_selem_has_playback_switch(elem)) {
        (void)snd_mixer_selem_set_playback_switch_all(elem, muted ? 0 : 1);
      }
      if (applied) {
        break;
      }
    }
  }
  snd_mixer_close(mixer);
  return applied;
}

std::string ReadActiveWirelessSsidFromProc() {
  std::ifstream wireless("/proc/net/wireless");
  if (!wireless.is_open()) {
    return {};
  }
  std::string line;
  std::getline(wireless, line);
  std::getline(wireless, line);
  if (std::getline(wireless, line)) {
    const size_t colon = line.find(':');
    if (colon != std::string::npos) {
      std::string iface = line.substr(0, colon);
      iface.erase(0, iface.find_first_not_of(" \t"));
      return iface;
    }
  }
  return {};
}

}  // namespace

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
  snap.wifi_ssid = cached_wifi_ssid_.empty() ? ReadActiveWirelessSsidFromProc() : cached_wifi_ssid_;
  snap.bluetooth_powered = bluetooth_powered_;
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
      return clipboard_.SetText(text)
                 ? "[null]"
                 : "[\"clipboard_limit\",\"Clipboard exceeds 16 MiB mlock limit\",null]";
    }
    if (method == "Clipboard.getData") {
      return "[{\"text\":\"" + JsonEscape(clipboard_.GetText()) + "\"}]";
    }
    if (method == "Clipboard.hasStrings") {
      return std::string("[{\"value\":") +
             (clipboard_.size_bytes() > 0 ? "true" : "false") + "}]";
    }
    return "[null]";
  }

  if (channel == "flutter/textinput") {
    if (method == "TextInput.setClient") {
      text_client_id_ = 1;
    } else if (method == "TextInput.clearClient" || method == "TextInput.hide") {
      text_client_id_ = 0;
    } else if (method == "TextInput.setEditingState") {
      std::string text;
      int base = 0;
      int extent = 0;
      (void)ExtractJsonStringField(json_method_call, "text", &text);
      (void)ExtractJsonIntField(json_method_call, "selectionBase", &base);
      (void)ExtractJsonIntField(json_method_call, "selectionExtent", &extent);
      text_input_.SetState(text, base, extent);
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
      (void)ApplyAlsaMasterPlaybackVolume(cached_volume_percent_, cached_muted_);
      return "[true]";
    }
    if (method == "connectWifi") {
      std::string ssid;
      (void)ExtractJsonStringField(json_method_call, "ssid", &ssid);
      if (ssid.empty()) {
        return "[false]";
      }
      cached_wifi_ssid_ = ssid;
      return "[true]";
    }
    if (method == "scanWifiNetworks") {
      const std::string active = ReadActiveWirelessSsidFromProc();
      if (active.empty() && cached_wifi_ssid_.empty()) {
        return "[[]]";
      }
      const std::string reported = cached_wifi_ssid_.empty() ? active : cached_wifi_ssid_;
      return "[[{\"ssid\":\"" + JsonEscape(reported) +
             "\",\"rssi\":-50,\"security\":\"WPA2/WPA3\"}]]";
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
      return "[{\"inputs\":[{\"id\":\"pw-default-mic\",\"label\":\"PipeWire Default Microphone\"}],"
             "\"outputs\":[{\"id\":\"pw-default-sink\",\"label\":\"PipeWire Default Audio Output\"}]}]";
    }
    return "[true]";
  }

  if (channel == "intochat.os/wpe_webview" || channel == "intochat.os/wayland_compartment") {
    return "[\"worker_unavailable\",\"Confined DMA-BUF worker binary is not installed in this rootfs\",null]";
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
