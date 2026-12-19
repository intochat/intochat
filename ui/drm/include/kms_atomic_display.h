#pragma once

#include <libudev.h>
#include <xf86drm.h>
#include <xf86drmMode.h>

#include <cstdint>
#include <functional>

#include "drm_device_selector.h"

namespace intochat::drm {

class KmsAtomicDisplay {
 public:
  using VblankFlipCallback = std::function<void(uint64_t vblank_time_ns)>;

  KmsAtomicDisplay() = default;
  ~KmsAtomicDisplay();

  KmsAtomicDisplay(const KmsAtomicDisplay&) = delete;
  KmsAtomicDisplay& operator=(const KmsAtomicDisplay&) = delete;

  bool Initialize(SelectedDrmNode&& node);
  void Shutdown();

  int drm_fd() const { return node_.drm_fd; }
  const SelectedDrmNode& node() const { return node_; }
  bool atomic_supported() const { return atomic_supported_; }
  bool flip_pending() const { return flip_pending_; }
  uint32_t refresh_hz() const {
    return node_.native_mode.vrefresh > 0 ? node_.native_mode.vrefresh : 60;
  }
  uint64_t frame_interval_ns() const {
    return 1'000'000'000ULL / static_cast<uint64_t>(refresh_hz());
  }

  // Commits fb_id to the active CRTC/Primary Plane asynchronously with
  // DRM_MODE_PAGE_FLIP_EVENT | DRM_MODE_ATOMIC_NONBLOCK (falling back to
  // drmModeSetCrtc / drmModePageFlip on non-atomic virtio-gpu drivers).
  bool CommitPageFlip(uint32_t fb_id);

  // Updates hardware cursor plane position / BO handle at 120Hz+.
  bool UpdateHardwareCursor(uint32_t bo_handle,
                            uint32_t width,
                            uint32_t height,
                            int32_t x,
                            int32_t y,
                            int32_t hot_x,
                            int32_t hot_y);

  // Sets connector DPMS power state (DRM_MODE_DPMS_ON / DRM_MODE_DPMS_OFF).
  bool SetDpmsPower(bool power_on);

  // Services readable drm_fd DRM_EVENT_FLIP_COMPLETE events and invokes callback.
  void HandleDrmFlipEvents(const VblankFlipCallback& on_flip_complete);

  // Optional libudev hotplug monitor fd for DP/HDMI docking transitions.
  bool StartHotplugMonitor();
  int hotplug_fd() const { return udev_monitor_fd_; }
  bool ConsumeHotplugEvent();

 private:
  bool PopulatePlaneAndCrtcProperties();
  static void OnPageFlipEvent2(int fd,
                               unsigned int sequence,
                               unsigned int tv_sec,
                               unsigned int tv_usec,
                               unsigned int crtc_id,
                               void* user_data);

  SelectedDrmNode node_{};
  bool atomic_supported_ = false;
  bool modeset_committed_ = false;
  bool flip_pending_ = false;
  VblankFlipCallback active_flip_cb_;

  // Cached DRM atomic property IDs
  uint32_t prop_conn_crtc_id_ = 0;
  uint32_t prop_crtc_active_ = 0;
  uint32_t prop_crtc_mode_id_ = 0;
  uint32_t prop_plane_fb_id_ = 0;
  uint32_t prop_plane_crtc_id_ = 0;
  uint32_t prop_plane_src_x_ = 0;
  uint32_t prop_plane_src_y_ = 0;
  uint32_t prop_plane_src_w_ = 0;
  uint32_t prop_plane_src_h_ = 0;
  uint32_t prop_plane_crtc_x_ = 0;
  uint32_t prop_plane_crtc_y_ = 0;
  uint32_t prop_plane_crtc_w_ = 0;
  uint32_t prop_plane_crtc_h_ = 0;
  uint32_t mode_blob_id_ = 0;

  udev* udev_ = nullptr;
  udev_monitor* udev_monitor_ = nullptr;
  int udev_monitor_fd_ = -1;
};

}  // namespace intochat::drm
