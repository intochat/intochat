#pragma once

#include <cstdint>
#include <functional>
#include <string>

namespace intochat::drm {

// #924: DRM Master session guard (drmSetMaster / drmDropMaster), fbcon cursor blink
// suppression, KMS dumb-buffer diagnostic recovery card, and EGL_CONTEXT_LOST recovery machine.
enum class GpuRecoveryAction {
  kHealthy = 0,
  kRecreateEglContext = 1,
  kRenderDiagnosticBannerAndExit = 2,
};

class DrmMasterSession {
 public:
  explicit DrmMasterSession(int drm_fd);
  ~DrmMasterSession();

  DrmMasterSession(const DrmMasterSession&) = delete;
  DrmMasterSession& operator=(const DrmMasterSession&) = delete;

  bool AcquireMaster();
  void DropMaster();
  bool is_master() const { return is_master_; }

  // Records an EGL_CONTEXT_LOST or page-flip GPU reset and returns the recovery action
  // (up to kMaxInPlaceContextRecoveries seamless context recreations before rendering
  // the KMS dumb-buffer recovery card for PID 1 supervisor restart).
  GpuRecoveryAction OnContextLost();
  void OnFramePresentedHealthy() { consecutive_context_losses_ = 0; }
  uint32_t consecutive_context_losses() const { return consecutive_context_losses_; }

  // Renders a minimal solid dark-indigo + amber border diagnostic frame via KMS dumb buffer
  // if libflutter_engine.so encounters an unrecoverable GPU driver fault.
  bool RenderFallbackDiagnosticBanner(uint32_t crtc_id,
                                      uint32_t connector_id,
                                      const void* drm_mode_info_ptr);

  static constexpr uint32_t kMaxInPlaceContextRecoveries = 3;

 private:
  int drm_fd_ = -1;
  bool is_master_ = false;
  uint32_t consecutive_context_losses_ = 0;
};

// #925: EDID physical millimeter -> quantized HiDPI pixel_ratio (0.25 steps in [1.0, 3.0]).
class EdidDpiScaler {
 public:
  static double ComputeRecommendedPixelRatio(uint32_t width_px,
                                             uint32_t height_px,
                                             uint32_t width_mm,
                                             uint32_t height_mm,
                                             double user_scale_override = 0.0);
};

// #926: Laptop lid close (SW_LID) + s2idle (/sys/power/state "freeze") power manager
// with watchdog bracket and zero disk hibernation.
enum class LidCloseAction {
  kNone = 0,
  kMigrateToExternalDockedMonitor = 1,
  kLockBlankAndEnterS2IdleFreeze = 2,
  kEphemeralZeroizeAndPowerOff = 3,
};

class LidAndSuspendManager {
 public:
  static LidCloseAction EvaluateLidTransition(bool lid_closed,
                                              bool external_monitor_connected,
                                              bool ephemeral_amnesic_lid_wipe);

  // Executes s2idle freeze strictly after invoking lock_session_cb() and disabling /dev/watchdog0,
  // then re-arms /dev/watchdog0 immediately upon wake. Never writes "disk" (S4 hibernation).
  static bool EnterS2IdleFreeze(
      const std::function<void()>& lock_session_before_sleep,
      const std::string& sys_power_state_path = "/sys/power/state",
      const std::string& watchdog_dev_path = "/dev/watchdog0");
};

}  // namespace intochat::drm
