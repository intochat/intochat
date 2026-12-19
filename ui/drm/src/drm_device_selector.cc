#include "drm_device_selector.h"

#include <dirent.h>
#include <fcntl.h>
#include <sys/stat.h>
#include <unistd.h>

#include <algorithm>
#include <cstdio>
#include <cstring>
#include <fstream>
#include <string>

namespace intochat::drm {

namespace {

std::string ReadFirstLineTrimmed(const std::string& path) {
  std::ifstream in(path);
  if (!in.is_open()) {
    return {};
  }
  std::string line;
  std::getline(in, line);
  while (!line.empty() && (line.back() == '\n' || line.back() == '\r' ||
                           line.back() == ' ' || line.back() == '\t')) {
    line.pop_back();
  }
  return line;
}

bool StartsWith(const std::string& s, const char* prefix) {
  const size_t n = std::strlen(prefix);
  return s.size() >= n && s.compare(0, n, prefix) == 0;
}

std::string ConnectorTypeName(uint32_t type, uint32_t type_id) {
  const char* base = "Unknown";
  switch (type) {
    case DRM_MODE_CONNECTOR_eDP:
      base = "eDP";
      break;
    case DRM_MODE_CONNECTOR_DSI:
      base = "DSI";
      break;
    case DRM_MODE_CONNECTOR_DisplayPort:
      base = "DP";
      break;
    case DRM_MODE_CONNECTOR_HDMIA:
      base = "HDMI-A";
      break;
    case DRM_MODE_CONNECTOR_HDMIB:
      base = "HDMI-B";
      break;
    case DRM_MODE_CONNECTOR_VIRTUAL:
      base = "Virtual";
      break;
    default:
      base = "Connector";
      break;
  }
  return std::string(base) + "-" + std::to_string(type_id);
}

uint32_t FindPrimaryOrCursorPlane(int drm_fd, uint32_t crtc_index, uint64_t desired_plane_type) {
  drmModePlaneRes* plane_res = drmModeGetPlaneResources(drm_fd);
  if (plane_res == nullptr) {
    return 0;
  }
  uint32_t found = 0;
  for (uint32_t i = 0; i < plane_res->count_planes && found == 0; ++i) {
    drmModePlane* plane = drmModeGetPlane(drm_fd, plane_res->planes[i]);
    if (plane == nullptr) {
      continue;
    }
    if ((plane->possible_crtcs & (1U << crtc_index)) != 0) {
      drmModeObjectProperties* props =
          drmModeObjectGetProperties(drm_fd, plane->plane_id, DRM_MODE_OBJECT_PLANE);
      if (props != nullptr) {
        for (uint32_t p = 0; p < props->count_props; ++p) {
          drmModePropertyRes* prop = drmModeGetProperty(drm_fd, props->props[p]);
          if (prop != nullptr) {
            if (std::strcmp(prop->name, "type") == 0 &&
                props->prop_values[p] == desired_plane_type) {
              found = plane->plane_id;
            }
            drmModeFreeProperty(prop);
          }
        }
        drmModeFreeObjectProperties(props);
      }
    }
    drmModeFreePlane(plane);
  }
  drmModeFreePlaneResources(plane_res);
  return found;
}

}  // namespace

int DrmDeviceSelector::ScoreConnector(const SysfsConnectorSample& sample,
                                      bool lid_closed) {
  if (!sample.connected || sample.pci_d3cold_suspended) {
    return -1;
  }
  const bool is_internal = StartsWith(sample.connector_name, "eDP") ||
                           StartsWith(sample.connector_name, "DSI") ||
                           StartsWith(sample.connector_name, "LVDS");
  if (is_internal) {
    // When laptop lid is closed, internal panel drops behind external DP/HDMI monitors!
    return lid_closed ? 10 : 1000;
  }
  if (StartsWith(sample.connector_name, "DP")) {
    return 800;
  }
  if (StartsWith(sample.connector_name, "HDMI")) {
    return 700;
  }
  if (StartsWith(sample.connector_name, "Virtual")) {
    return 500;
  }
  return 200;
}

std::string DrmDeviceSelector::PickBestCardFromSysfsSamples(
    const std::vector<SysfsConnectorSample>& samples,
    bool lid_closed) {
  int best_score = -1;
  std::string best_card;
  for (const auto& sample : samples) {
    const int score = ScoreConnector(sample, lid_closed);
    if (score > best_score) {
      best_score = score;
      best_card = sample.card_name;
    }
  }
  return best_card;
}

std::vector<SysfsConnectorSample> DrmDeviceSelector::ScanSysfsConnectors(
    const std::string& sysfs_drm_root) {
  std::vector<SysfsConnectorSample> results;
  DIR* dir = opendir(sysfs_drm_root.c_str());
  if (dir == nullptr) {
    return results;
  }

  while (dirent* ent = readdir(dir)) {
    const std::string entry_name(ent->d_name);
    if (!StartsWith(entry_name, "card")) {
      continue;
    }
    const size_t dash = entry_name.find('-');
    if (dash == std::string::npos || dash <= 4) {
      continue;
    }
    bool digits_ok = true;
    for (size_t i = 4; i < dash; ++i) {
      if (entry_name[i] < '0' || entry_name[i] > '9') {
        digits_ok = false;
        break;
      }
    }
    if (!digits_ok) {
      continue;
    }

    const std::string card_name = entry_name.substr(0, dash);
    const std::string conn_name = entry_name.substr(dash + 1);
    const std::string status =
        ReadFirstLineTrimmed(sysfs_drm_root + "/" + entry_name + "/status");
    const std::string runtime_status = ReadFirstLineTrimmed(
        sysfs_drm_root + "/" + card_name + "/device/power/runtime_status");
    const std::string power_state = ReadFirstLineTrimmed(
        sysfs_drm_root + "/" + card_name + "/device/power_state");

    SysfsConnectorSample sample;
    sample.card_name = card_name;
    sample.connector_name = conn_name;
    sample.connected = (status == "connected");
    sample.pci_d3cold_suspended =
        (runtime_status == "suspended" || power_state == "D3cold");
    results.push_back(std::move(sample));
  }

  closedir(dir);
  std::sort(results.begin(), results.end(),
            [](const SysfsConnectorSample& a, const SysfsConnectorSample& b) {
              if (a.card_name != b.card_name) return a.card_name < b.card_name;
              return a.connector_name < b.connector_name;
            });
  return results;
}

size_t DrmDeviceSelector::PickBestModeIndex(const std::vector<CandidateMode>& modes) {
  if (modes.empty()) {
    return 0;
  }

  // First find the native panel resolution (highest pixel area among preferred modes,
  // or highest pixel area overall if no mode carries DRM_MODE_TYPE_PREFERRED).
  uint64_t target_pixels = 0;
  uint32_t target_w = 0;
  uint32_t target_h = 0;
  for (const auto& m : modes) {
    if (m.is_preferred) {
      const uint64_t area = static_cast<uint64_t>(m.hdisplay) * m.vdisplay;
      if (area > target_pixels) {
        target_pixels = area;
        target_w = m.hdisplay;
        target_h = m.vdisplay;
      }
    }
  }
  if (target_pixels == 0) {
    for (const auto& m : modes) {
      const uint64_t area = static_cast<uint64_t>(m.hdisplay) * m.vdisplay;
      if (area > target_pixels) {
        target_pixels = area;
        target_w = m.hdisplay;
        target_h = m.vdisplay;
      }
    }
  }

  // At the native resolution, pick the highest refresh rate (120Hz/144Hz/240Hz > 60Hz)!
  size_t best_idx = 0;
  uint32_t best_refresh = 0;
  for (size_t i = 0; i < modes.size(); ++i) {
    if (modes[i].hdisplay == target_w && modes[i].vdisplay == target_h) {
      if (modes[i].vrefresh_hz > best_refresh) {
        best_refresh = modes[i].vrefresh_hz;
        best_idx = i;
      }
    }
  }
  return best_idx;
}

bool DrmDeviceSelector::SelectActiveDisplay(SelectedDrmNode* out_node,
                                            bool lid_closed,
                                            const std::string& sysfs_drm_root,
                                            const std::string& dev_dri_root) {
  if (out_node == nullptr) {
    return false;
  }

  const auto samples = ScanSysfsConnectors(sysfs_drm_root);
  const std::string best_card = PickBestCardFromSysfsSamples(samples, lid_closed);
  if (best_card.empty()) {
    return false;
  }

  // CRITICAL BATTERY INVARIANT (#920): Only open() the single winning card so
  // disconnected NVIDIA Optimus dGPUs stay in zero-watt D3cold sleep!
  const std::string dev_path = dev_dri_root + "/" + best_card;
  const int fd = open(dev_path.c_str(), O_RDWR | O_CLOEXEC);
  if (fd < 0) {
    return false;
  }

  (void)drmSetClientCap(fd, DRM_CLIENT_CAP_UNIVERSAL_PLANES, 1);
  (void)drmSetClientCap(fd, DRM_CLIENT_CAP_ATOMIC, 1);

  drmModeRes* res = drmModeGetResources(fd);
  if (res == nullptr) {
    close(fd);
    return false;
  }

  int best_conn_score = -1;
  drmModeConnector* chosen_conn = nullptr;
  std::string chosen_conn_name;

  for (int i = 0; i < res->count_connectors; ++i) {
    drmModeConnector* conn = drmModeGetConnector(fd, res->connectors[i]);
    if (conn == nullptr) {
      continue;
    }
    if (conn->connection == DRM_MODE_CONNECTED && conn->count_modes > 0) {
      const std::string cname =
          ConnectorTypeName(conn->connector_type, conn->connector_type_id);
      SysfsConnectorSample s{best_card, cname, true, false};
      const int score = ScoreConnector(s, lid_closed);
      if (score > best_conn_score) {
        if (chosen_conn != nullptr) {
          drmModeFreeConnector(chosen_conn);
        }
        best_conn_score = score;
        chosen_conn = conn;
        chosen_conn_name = cname;
        conn = nullptr;
      }
    }
    if (conn != nullptr) {
      drmModeFreeConnector(conn);
    }
  }

  if (chosen_conn == nullptr) {
    drmModeFreeResources(res);
    close(fd);
    return false;
  }

  std::vector<CandidateMode> candidates;
  candidates.reserve(static_cast<size_t>(chosen_conn->count_modes));
  for (int m = 0; m < chosen_conn->count_modes; ++m) {
    const auto& mi = chosen_conn->modes[m];
    candidates.push_back(CandidateMode{
        mi.hdisplay,
        mi.vdisplay,
        mi.vrefresh,
        (mi.type & DRM_MODE_TYPE_PREFERRED) != 0,
    });
  }
  const size_t mode_idx = PickBestModeIndex(candidates);

  uint32_t crtc_id = 0;
  uint32_t crtc_index = 0;
  if (chosen_conn->encoder_id != 0) {
    if (drmModeEncoder* enc = drmModeGetEncoder(fd, chosen_conn->encoder_id)) {
      crtc_id = enc->crtc_id;
      drmModeFreeEncoder(enc);
    }
  }
  for (int e = 0; e < chosen_conn->count_encoders && crtc_id == 0; ++e) {
    if (drmModeEncoder* enc = drmModeGetEncoder(fd, chosen_conn->encoders[e])) {
      for (int c = 0; c < res->count_crtcs; ++c) {
        if ((enc->possible_crtcs & (1U << c)) != 0) {
          crtc_id = res->crtcs[c];
          crtc_index = static_cast<uint32_t>(c);
          break;
        }
      }
      drmModeFreeEncoder(enc);
    }
  }
  for (int c = 0; c < res->count_crtcs; ++c) {
    if (res->crtcs[c] == crtc_id) {
      crtc_index = static_cast<uint32_t>(c);
      break;
    }
  }

  if (crtc_id == 0) {
    drmModeFreeConnector(chosen_conn);
    drmModeFreeResources(res);
    close(fd);
    return false;
  }

  out_node->drm_fd = fd;
  out_node->dev_path = dev_path;
  out_node->connector_name = chosen_conn_name;
  out_node->connector_id = chosen_conn->connector_id;
  out_node->crtc_id = crtc_id;
  out_node->primary_plane_id =
      FindPrimaryOrCursorPlane(fd, crtc_index, DRM_PLANE_TYPE_PRIMARY);
  out_node->cursor_plane_id =
      FindPrimaryOrCursorPlane(fd, crtc_index, DRM_PLANE_TYPE_CURSOR);
  out_node->width_mm = chosen_conn->mmWidth;
  out_node->height_mm = chosen_conn->mmHeight;
  out_node->native_mode = chosen_conn->modes[mode_idx];

  drmModeFreeConnector(chosen_conn);
  drmModeFreeResources(res);
  return true;
}

}  // namespace intochat::drm
