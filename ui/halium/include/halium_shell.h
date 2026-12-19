#pragma once

#include <cstdint>
#include <mutex>
#include <string>
#include <vector>

namespace intochat::halium {

// #985: 120Hz LTPO OLED hwcomposer2/hwcomposer3 + libhybris ANativeWindow display coordinator.
enum class LtpoRefreshTierHz : uint32_t {
  kAlwaysOnIdle10Hz = 10,
  kStaticReading60Hz = 60,
  kInteractiveTouch120Hz = 120,
};

struct TouchContactPoint {
  int32_t slot_id = 0;
  double x_px = 0.0;
  double y_px = 0.0;
  bool touching = false;
};

class HwcOledDisplay {
 public:
  HwcOledDisplay(uint32_t width_px = 1080,
                 uint32_t height_px = 2400,
                 uint32_t max_refresh_hz = 120);

  uint32_t width_px() const { return width_px_; }
  uint32_t height_px() const { return height_px_; }
  uint32_t active_refresh_hz() const { return active_refresh_hz_; }
  int brightness_percent() const { return brightness_percent_; }

  void OnCapacitiveTouchEvent(const TouchContactPoint& point);
  void OnIdleFrameDeadlineElapsed();
  int SetOledBrightnessClamped(int requested_percent);
  uint64_t NextVsyncIntervalNanos() const;

 private:
  uint32_t width_px_;
  uint32_t height_px_;
  uint32_t max_refresh_hz_;
  uint32_t active_refresh_hz_;
  int brightness_percent_ = 75;
};

// #985: 5G NR Cellular Modem / QRTR / ModemManager + Haptics bridge on 'intochat.os/hardware'
// enforcing isolated /vendor UID confinement (zero /var/lib/intochat access).
struct CellularStatusSnapshot {
  std::string sim_state = "READY";
  std::string operator_name = "Sovereign 5G";
  std::string radio_tech = "5G NR";
  int signal_bars = 4;  // 0..4
  bool data_connected = true;
  bool airplane_mode = false;
};

class CellularModemChannel {
 public:
  CellularModemChannel() = default;

  CellularStatusSnapshot snapshot() const;
  void SetCellularDataEnabled(bool enabled);
  void SetAirplaneModeEnabled(bool enabled);
  bool TriggerHapticPulse(const std::string& intensity);
  std::string last_haptic_intensity() const;

  std::string SerializeStatusJson() const;
  std::string HandleHardwareMethodJson(const std::string& method_json);

  // Verifies vendor binder UID isolation: /vendor HAL UIDs (1000 system, 1001 radio)
  // are strictly rejected from connecting to /run/intochat/neurons.sock (owner kernel UID).
  static bool IsVendorUidBlockedFromNeuronsSocket(uint32_t peer_uid, uint32_t expected_shell_uid);

 private:
  mutable std::mutex mutex_;
  CellularStatusSnapshot state_;
  std::string last_haptic_;
};

// #989: Halium Camera2 ISP external texture bridge with immediate device handle release
// and hardware green privacy indicator enforcement.
class Camera2HybrisSession {
 public:
  Camera2HybrisSession() = default;
  ~Camera2HybrisSession();

  bool OpenOwnerCameraSession(const std::string& camera_id,
                              int64_t flutter_texture_id,
                              uint32_t width,
                              uint32_t height,
                              int injected_fd_for_test = -1);
  void CloseCameraSessionImmediately();

  bool is_active() const;
  bool privacy_dot_required() const { return is_active(); }
  int active_device_fd() const;

 private:
  mutable std::mutex mutex_;
  int device_fd_ = -1;
  bool active_ = false;
  int64_t texture_id_ = 0;
  std::string camera_id_;
};

}  // namespace intochat::halium
