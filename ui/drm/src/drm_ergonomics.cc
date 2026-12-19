#include "drm_ergonomics.h"

#include <fcntl.h>
#include <linux/watchdog.h>
#include <sys/ioctl.h>
#include <sys/mman.h>
#include <unistd.h>
#include <xf86drm.h>
#include <xf86drmMode.h>

#include <algorithm>
#include <cmath>
#include <cstring>
#include <fstream>

namespace intochat::drm {

DrmMasterSession::DrmMasterSession(int drm_fd) : drm_fd_(drm_fd) {}

DrmMasterSession::~DrmMasterSession() { DropMaster(); }

bool DrmMasterSession::AcquireMaster() {
  if (drm_fd_ < 0) {
    return false;
  }
  // Suppress kernel fbcon blinking cursor on bare metal under PID 1 (#924).
  std::ofstream blink("/sys/class/graphics/fbcon/cursor_blink");
  if (blink.is_open()) {
    blink << "0\n";
  }

  if (drmIsMaster(drm_fd_) != 0 || drmSetMaster(drm_fd_) == 0) {
    is_master_ = true;
    return true;
  }
  return false;
}

void DrmMasterSession::DropMaster() {
  if (drm_fd_ >= 0 && is_master_) {
    (void)drmDropMaster(drm_fd_);
    is_master_ = false;
  }
}

GpuRecoveryAction DrmMasterSession::OnContextLost() {
  ++consecutive_context_losses_;
  if (consecutive_context_losses_ <= kMaxInPlaceContextRecoveries) {
    return GpuRecoveryAction::kRecreateEglContext;
  }
  return GpuRecoveryAction::kRenderDiagnosticBannerAndExit;
}

bool DrmMasterSession::RenderFallbackDiagnosticBanner(
    uint32_t crtc_id,
    uint32_t connector_id,
    const void* drm_mode_info_ptr) {
  if (drm_fd_ < 0 || crtc_id == 0 || connector_id == 0 ||
      drm_mode_info_ptr == nullptr) {
    return false;
  }
  const auto* mode = static_cast<const drmModeModeInfo*>(drm_mode_info_ptr);

  drm_mode_create_dumb creq{};
  creq.width = mode->hdisplay;
  creq.height = mode->vdisplay;
  creq.bpp = 32;
  if (drmIoctl(drm_fd_, DRM_IOCTL_MODE_CREATE_DUMB, &creq) < 0) {
    return false;
  }

  uint32_t fb_id = 0;
  if (drmModeAddFB(drm_fd_, creq.width, creq.height, 24, 32, creq.pitch,
                   creq.handle, &fb_id) != 0) {
    drm_mode_destroy_dumb dreq{};
    dreq.handle = creq.handle;
    (void)drmIoctl(drm_fd_, DRM_IOCTL_MODE_DESTROY_DUMB, &dreq);
    return false;
  }

  drm_mode_map_dumb mreq{};
  mreq.handle = creq.handle;
  if (drmIoctl(drm_fd_, DRM_IOCTL_MODE_MAP_DUMB, &mreq) == 0) {
    void* map = mmap(nullptr, creq.size, PROT_READ | PROT_WRITE, MAP_SHARED,
                     drm_fd_, static_cast<off_t>(mreq.offset));
    if (map != MAP_FAILED) {
      auto* pixels = static_cast<uint8_t*>(map);
      for (uint32_t y = 0; y < creq.height; ++y) {
        auto* row = reinterpret_cast<uint32_t*>(pixels + y * creq.pitch);
        for (uint32_t x = 0; x < creq.width; ++x) {
          const bool border =
              (x < 8 || y < 8 || x + 8 >= creq.width || y + 8 >= creq.height);
          // Sovereign deep midnight (0x0D1117) with amber recovery border (0xF59E0B)
          row[x] = border ? 0x00F59E0BU : 0x000D1117U;
        }
      }
      munmap(map, creq.size);
    }
  }

  uint32_t conn = connector_id;
  auto mode_copy = *mode;
  const bool ok =
      drmModeSetCrtc(drm_fd_, crtc_id, fb_id, 0, 0, &conn, 1, &mode_copy) == 0;
  return ok;
}

double EdidDpiScaler::ComputeRecommendedPixelRatio(
    uint32_t width_px,
    uint32_t height_px,
    uint32_t width_mm,
    uint32_t height_mm,
    double user_scale_override) {
  if (user_scale_override >= 1.0 && user_scale_override <= 3.0 &&
      std::isfinite(user_scale_override)) {
    return std::round(user_scale_override * 4.0) / 4.0;
  }
  if (width_px == 0 || height_px == 0 || width_mm == 0 || height_mm == 0) {
    // QEMU virtio-gpu / EDID-less virtual displays default cleanly to 1.0x (#925).
    return 1.0;
  }

  const double dpi_x = (static_cast<double>(width_px) * 25.4) /
                       static_cast<double>(width_mm);
  const double dpi_y = (static_cast<double>(height_px) * 25.4) /
                       static_cast<double>(height_mm);
  const double dpi = (dpi_x + dpi_y) * 0.5;
  if (!std::isfinite(dpi) || dpi <= 0.0) {
    return 1.0;
  }

  // Reference 108-110 DPI = 1.0x desktop scale:
  // - 24" 1920x1080 (~92 DPI)   -> 1.0x
  // - 27" 3840x2160 (~163 DPI)  -> 1.5x
  // - 16" 2560x1600 (~189 DPI)  -> 1.75x
  // - 14" 2880x1800 (~243 DPI)  -> 2.0x / 2.25x
  double raw_scale = dpi / 110.0;
  raw_scale = std::clamp(raw_scale, 1.0, 3.0);
  const double quantized = std::round(raw_scale * 4.0) / 4.0;
  return std::clamp(quantized, 1.0, 3.0);
}

LidCloseAction LidAndSuspendManager::EvaluateLidTransition(
    bool lid_closed,
    bool external_monitor_connected,
    bool ephemeral_amnesic_lid_wipe) {
  if (!lid_closed) {
    return LidCloseAction::kNone;
  }
  if (ephemeral_amnesic_lid_wipe) {
    return LidCloseAction::kEphemeralZeroizeAndPowerOff;
  }
  if (external_monitor_connected) {
    return LidCloseAction::kMigrateToExternalDockedMonitor;
  }
  return LidCloseAction::kLockBlankAndEnterS2IdleFreeze;
}

bool LidAndSuspendManager::EnterS2IdleFreeze(
    const std::function<void()>& lock_session_before_sleep,
    const std::string& sys_power_state_path,
    const std::string& watchdog_dev_path) {
  // 1. Always lock the active IntoChat Brain session & wipe mlock()ed clipboard BEFORE sleeping (#926).
  if (lock_session_before_sleep) {
    lock_session_before_sleep();
  }
  sync();

  // 2. Pause hardware /dev/watchdog0 around s2idle freeze so sleeping doesn't trigger a watchdog reset!
  const int wdt_fd = open(watchdog_dev_path.c_str(), O_RDWR | O_CLOEXEC);
  if (wdt_fd >= 0) {
    int disable_flag = WDIOS_DISABLECARD;
    (void)ioctl(wdt_fd, WDIOC_SETOPTIONS, &disable_flag);
  }

  bool froze = false;
  {
    // Strictly write "freeze" (s2idle) — NEVER "disk" (S4 hibernation)!
    const int pwr_fd = open(sys_power_state_path.c_str(), O_WRONLY | O_CLOEXEC);
    if (pwr_fd >= 0) {
      constexpr const char kFreeze[] = "freeze\n";
      const ssize_t n = write(pwr_fd, kFreeze, sizeof(kFreeze) - 1);
      froze = (n == static_cast<ssize_t>(sizeof(kFreeze) - 1));
      close(pwr_fd);
    }
  }

  // 3. Re-arm hardware watchdog immediately upon wake.
  if (wdt_fd >= 0) {
    int enable_flag = WDIOS_ENABLECARD;
    (void)ioctl(wdt_fd, WDIOC_SETOPTIONS, &enable_flag);
    int dummy = 0;
    (void)ioctl(wdt_fd, WDIOC_KEEPALIVE, &dummy);
    close(wdt_fd);
  }

  return froze;
}

}  // namespace intochat::drm
