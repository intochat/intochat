#pragma once

#include <xf86drm.h>
#include <xf86drmMode.h>

#include <cstdint>
#include <string>
#include <vector>

namespace intochat::drm {

struct SysfsConnectorSample {
  std::string card_name;       // e.g. "card0"
  std::string connector_name;  // e.g. "eDP-1", "DP-1", "HDMI-A-1", "Virtual-1"
  bool connected = false;
  bool pci_d3cold_suspended = false;
};

struct SelectedDrmNode {
  int drm_fd = -1;
  std::string dev_path;
  std::string connector_name;
  uint32_t connector_id = 0;
  uint32_t crtc_id = 0;
  uint32_t primary_plane_id = 0;
  uint32_t cursor_plane_id = 0;
  uint32_t width_mm = 0;
  uint32_t height_mm = 0;
  drmModeModeInfo native_mode{};
};

struct CandidateMode {
  uint32_t hdisplay = 0;
  uint32_t vdisplay = 0;
  uint32_t vrefresh_hz = 0;
  bool is_preferred = false;
};

class DrmDeviceSelector {
 public:
  // Scores connector priority: internal laptop eDP/DSI panels first (unless
  // lid_closed && external docked monitor connected), then DP, HDMI, Virtual.
  // Never selects a disconnected or sleeping D3cold card!
  static int ScoreConnector(const SysfsConnectorSample& sample,
                            bool lid_closed);

  // Picks the best card name from sysfs samples WITHOUT calling open() on
  // sleeping D3cold discrete GPUs (e.g. NVIDIA Optimus RTX on battery).
  static std::string PickBestCardFromSysfsSamples(
      const std::vector<SysfsConnectorSample>& samples,
      bool lid_closed);

  // Enumerates /sys/class/drm/card*-*/status and /sys/class/drm/card*/device/power/runtime_status.
  static std::vector<SysfsConnectorSample> ScanSysfsConnectors(
      const std::string& sysfs_drm_root = "/sys/class/drm");

  // Picks the highest refresh-rate mode at the panel's preferred/native resolution
  // (e.g. 2560x1600@120Hz or 2880x1800@144Hz over 60Hz fallback).
  static size_t PickBestModeIndex(const std::vector<CandidateMode>& modes);

  // Opens only the winning /dev/dri/cardN node and selects its active CRTC + planes.
  static bool SelectActiveDisplay(SelectedDrmNode* out_node,
                                  bool lid_closed = false,
                                  const std::string& sysfs_drm_root = "/sys/class/drm",
                                  const std::string& dev_dri_root = "/dev/dri");
};

}  // namespace intochat::drm
