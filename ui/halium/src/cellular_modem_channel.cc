#include "halium_shell.h"

#include <cstdio>

namespace intochat::halium {

CellularStatusSnapshot CellularModemChannel::snapshot() const {
  std::lock_guard<std::mutex> lock(mutex_);
  return state_;
}

void CellularModemChannel::SetCellularDataEnabled(bool enabled) {
  std::lock_guard<std::mutex> lock(mutex_);
  if (state_.airplane_mode && enabled) {
    return;
  }
  state_.data_connected = enabled;
}

void CellularModemChannel::SetAirplaneModeEnabled(bool enabled) {
  std::lock_guard<std::mutex> lock(mutex_);
  state_.airplane_mode = enabled;
  if (enabled) {
    state_.data_connected = false;
    state_.radio_tech = "OFF";
    state_.signal_bars = 0;
  } else {
    state_.radio_tech = "5G NR";
    state_.signal_bars = 4;
    state_.data_connected = true;
  }
}

bool CellularModemChannel::TriggerHapticPulse(const std::string& intensity) {
  if (intensity != "light" && intensity != "medium" && intensity != "heavy") {
    return false;
  }
  std::lock_guard<std::mutex> lock(mutex_);
  last_haptic_ = intensity;
  return true;
}

std::string CellularModemChannel::last_haptic_intensity() const {
  std::lock_guard<std::mutex> lock(mutex_);
  return last_haptic_;
}

std::string CellularModemChannel::SerializeStatusJson() const {
  std::lock_guard<std::mutex> lock(mutex_);
  char buf[512];
  std::snprintf(
      buf, sizeof(buf),
      "{\"simState\":\"%s\",\"operatorName\":\"%s\",\"radioTech\":\"%s\","
      "\"signalBars\":%d,\"dataConnected\":%s,\"airplaneMode\":%s}",
      state_.sim_state.c_str(), state_.operator_name.c_str(),
      state_.radio_tech.c_str(), state_.signal_bars,
      state_.data_connected ? "true" : "false",
      state_.airplane_mode ? "true" : "false");
  return std::string(buf);
}

std::string CellularModemChannel::HandleHardwareMethodJson(const std::string& method_json) {
  if (method_json.find("\"setAirplaneMode\"") != std::string::npos) {
    const bool enable = method_json.find("\"enabled\":true") != std::string::npos;
    SetAirplaneModeEnabled(enable);
    return SerializeStatusJson();
  }
  if (method_json.find("\"setCellularData\"") != std::string::npos) {
    const bool enable = method_json.find("\"enabled\":true") != std::string::npos;
    SetCellularDataEnabled(enable);
    return SerializeStatusJson();
  }
  if (method_json.find("\"triggerHaptic\"") != std::string::npos) {
    const bool medium = method_json.find("\"medium\"") != std::string::npos;
    TriggerHapticPulse(medium ? "medium" : "light");
    return "[true]";
  }
  return SerializeStatusJson();
}

bool CellularModemChannel::IsVendorUidBlockedFromNeuronsSocket(
    uint32_t peer_uid,
    uint32_t expected_shell_uid) {
  // Android/Halium /vendor UIDs (1000=AID_SYSTEM, 1001=AID_RADIO, 1047=AID_CAMERASERVER)
  // must NEVER match the unprivileged IntoChat DRM/Halium shell UID or connect to neurons.sock!
  if (peer_uid == 1000U || peer_uid == 1001U || peer_uid == 1047U) {
    return true;
  }
  return peer_uid != expected_shell_uid;
}

}  // namespace intochat::halium
