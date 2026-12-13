#include "kms_atomic_display.h"

#include <unistd.h>

#include <cstring>

namespace intochat::drm {

namespace {

uint32_t LookupObjectPropertyId(int drm_fd,
                                uint32_t object_id,
                                uint32_t object_type,
                                const char* prop_name) {
  drmModeObjectProperties* props =
      drmModeObjectGetProperties(drm_fd, object_id, object_type);
  if (props == nullptr) {
    return 0;
  }
  uint32_t found = 0;
  for (uint32_t i = 0; i < props->count_props && found == 0; ++i) {
    drmModePropertyRes* prop = drmModeGetProperty(drm_fd, props->props[i]);
    if (prop != nullptr) {
      if (std::strcmp(prop->name, prop_name) == 0) {
        found = prop->prop_id;
      }
      drmModeFreeProperty(prop);
    }
  }
  drmModeFreeObjectProperties(props);
  return found;
}

}  // namespace

KmsAtomicDisplay::~KmsAtomicDisplay() { Shutdown(); }

bool KmsAtomicDisplay::Initialize(SelectedDrmNode&& node) {
  Shutdown();
  if (node.drm_fd < 0 || node.connector_id == 0 || node.crtc_id == 0) {
    return false;
  }
  node_ = std::move(node);
  node.drm_fd = -1;

  (void)drmSetClientCap(node_.drm_fd, DRM_CLIENT_CAP_UNIVERSAL_PLANES, 1);
  atomic_supported_ =
      (drmSetClientCap(node_.drm_fd, DRM_CLIENT_CAP_ATOMIC, 1) == 0) &&
      node_.primary_plane_id != 0 && PopulatePlaneAndCrtcProperties();
  modeset_committed_ = false;
  flip_pending_ = false;
  return true;
}

void KmsAtomicDisplay::Shutdown() {
  if (udev_monitor_ != nullptr) {
    udev_monitor_unref(udev_monitor_);
    udev_monitor_ = nullptr;
    udev_monitor_fd_ = -1;
  }
  if (udev_ != nullptr) {
    udev_unref(udev_);
    udev_ = nullptr;
  }
  if (node_.drm_fd >= 0) {
    if (mode_blob_id_ != 0) {
      (void)drmModeDestroyPropertyBlob(node_.drm_fd, mode_blob_id_);
      mode_blob_id_ = 0;
    }
    close(node_.drm_fd);
    node_.drm_fd = -1;
  }
  atomic_supported_ = false;
  modeset_committed_ = false;
  flip_pending_ = false;
}

bool KmsAtomicDisplay::PopulatePlaneAndCrtcProperties() {
  prop_conn_crtc_id_ = LookupObjectPropertyId(
      node_.drm_fd, node_.connector_id, DRM_MODE_OBJECT_CONNECTOR, "CRTC_ID");
  prop_crtc_active_ = LookupObjectPropertyId(
      node_.drm_fd, node_.crtc_id, DRM_MODE_OBJECT_CRTC, "ACTIVE");
  prop_crtc_mode_id_ = LookupObjectPropertyId(
      node_.drm_fd, node_.crtc_id, DRM_MODE_OBJECT_CRTC, "MODE_ID");

  prop_plane_fb_id_ = LookupObjectPropertyId(
      node_.drm_fd, node_.primary_plane_id, DRM_MODE_OBJECT_PLANE, "FB_ID");
  prop_plane_crtc_id_ = LookupObjectPropertyId(
      node_.drm_fd, node_.primary_plane_id, DRM_MODE_OBJECT_PLANE, "CRTC_ID");
  prop_plane_src_x_ = LookupObjectPropertyId(
      node_.drm_fd, node_.primary_plane_id, DRM_MODE_OBJECT_PLANE, "SRC_X");
  prop_plane_src_y_ = LookupObjectPropertyId(
      node_.drm_fd, node_.primary_plane_id, DRM_MODE_OBJECT_PLANE, "SRC_Y");
  prop_plane_src_w_ = LookupObjectPropertyId(
      node_.drm_fd, node_.primary_plane_id, DRM_MODE_OBJECT_PLANE, "SRC_W");
  prop_plane_src_h_ = LookupObjectPropertyId(
      node_.drm_fd, node_.primary_plane_id, DRM_MODE_OBJECT_PLANE, "SRC_H");
  prop_plane_crtc_x_ = LookupObjectPropertyId(
      node_.drm_fd, node_.primary_plane_id, DRM_MODE_OBJECT_PLANE, "CRTC_X");
  prop_plane_crtc_y_ = LookupObjectPropertyId(
      node_.drm_fd, node_.primary_plane_id, DRM_MODE_OBJECT_PLANE, "CRTC_Y");
  prop_plane_crtc_w_ = LookupObjectPropertyId(
      node_.drm_fd, node_.primary_plane_id, DRM_MODE_OBJECT_PLANE, "CRTC_W");
  prop_plane_crtc_h_ = LookupObjectPropertyId(
      node_.drm_fd, node_.primary_plane_id, DRM_MODE_OBJECT_PLANE, "CRTC_H");

  return prop_conn_crtc_id_ != 0 && prop_crtc_active_ != 0 &&
         prop_crtc_mode_id_ != 0 && prop_plane_fb_id_ != 0 &&
         prop_plane_crtc_id_ != 0;
}

bool KmsAtomicDisplay::CommitPageFlip(uint32_t fb_id) {
  if (node_.drm_fd < 0 || fb_id == 0) {
    return false;
  }

  if (atomic_supported_) {
    drmModeAtomicReq* req = drmModeAtomicAlloc();
    if (req == nullptr) {
      return false;
    }

    uint32_t flags = DRM_MODE_PAGE_FLIP_EVENT;
    if (!modeset_committed_) {
      if (mode_blob_id_ != 0) {
        (void)drmModeDestroyPropertyBlob(node_.drm_fd, mode_blob_id_);
        mode_blob_id_ = 0;
      }
      if (drmModeCreatePropertyBlob(node_.drm_fd, &node_.native_mode,
                                    sizeof(node_.native_mode),
                                    &mode_blob_id_) != 0) {
        drmModeAtomicFree(req);
        return false;
      }
      drmModeAtomicAddProperty(req, node_.connector_id, prop_conn_crtc_id_,
                               node_.crtc_id);
      drmModeAtomicAddProperty(req, node_.crtc_id, prop_crtc_mode_id_,
                               mode_blob_id_);
      drmModeAtomicAddProperty(req, node_.crtc_id, prop_crtc_active_, 1);
      flags |= DRM_MODE_ATOMIC_ALLOW_MODESET;
    } else {
      flags |= DRM_MODE_ATOMIC_NONBLOCK;
    }

    const uint64_t w = node_.native_mode.hdisplay;
    const uint64_t h = node_.native_mode.vdisplay;
    drmModeAtomicAddProperty(req, node_.primary_plane_id, prop_plane_fb_id_, fb_id);
    drmModeAtomicAddProperty(req, node_.primary_plane_id, prop_plane_crtc_id_,
                             node_.crtc_id);
    drmModeAtomicAddProperty(req, node_.primary_plane_id, prop_plane_src_x_, 0);
    drmModeAtomicAddProperty(req, node_.primary_plane_id, prop_plane_src_y_, 0);
    drmModeAtomicAddProperty(req, node_.primary_plane_id, prop_plane_src_w_, w << 16);
    drmModeAtomicAddProperty(req, node_.primary_plane_id, prop_plane_src_h_, h << 16);
    drmModeAtomicAddProperty(req, node_.primary_plane_id, prop_plane_crtc_x_, 0);
    drmModeAtomicAddProperty(req, node_.primary_plane_id, prop_plane_crtc_y_, 0);
    drmModeAtomicAddProperty(req, node_.primary_plane_id, prop_plane_crtc_w_, w);
    drmModeAtomicAddProperty(req, node_.primary_plane_id, prop_plane_crtc_h_, h);

    const int rc = drmModeAtomicCommit(node_.drm_fd, req, flags, this);
    drmModeAtomicFree(req);
    if (rc == 0) {
      modeset_committed_ = true;
      flip_pending_ = true;
      return true;
    }
    // Fall back gracefully to legacy KMS if a virtual driver refuses atomic flags.
    atomic_supported_ = false;
  }

  if (!modeset_committed_) {
    uint32_t conn = node_.connector_id;
    if (drmModeSetCrtc(node_.drm_fd, node_.crtc_id, fb_id, 0, 0, &conn, 1,
                       &node_.native_mode) != 0) {
      return false;
    }
    modeset_committed_ = true;
  }
  if (drmModePageFlip(node_.drm_fd, node_.crtc_id, fb_id,
                      DRM_MODE_PAGE_FLIP_EVENT, this) != 0) {
    return false;
  }
  flip_pending_ = true;
  return true;
}

bool KmsAtomicDisplay::UpdateHardwareCursor(uint32_t bo_handle,
                                            uint32_t width,
                                            uint32_t height,
                                            int32_t x,
                                            int32_t y,
                                            int32_t hot_x,
                                            int32_t hot_y) {
  if (node_.drm_fd < 0) {
    return false;
  }
  if (bo_handle != 0) {
    (void)drmModeSetCursor2(node_.drm_fd, node_.crtc_id, bo_handle, width,
                            height, hot_x, hot_y);
  }
  return drmModeMoveCursor(node_.drm_fd, node_.crtc_id, x, y) == 0;
}

bool KmsAtomicDisplay::SetDpmsPower(bool power_on) {
  if (node_.drm_fd < 0) {
    return false;
  }
  const uint32_t dpms_prop = LookupObjectPropertyId(
      node_.drm_fd, node_.connector_id, DRM_MODE_OBJECT_CONNECTOR, "DPMS");
  if (dpms_prop == 0) {
    return false;
  }
  return drmModeConnectorSetProperty(
             node_.drm_fd, node_.connector_id, dpms_prop,
             power_on ? DRM_MODE_DPMS_ON : DRM_MODE_DPMS_OFF) == 0;
}

void KmsAtomicDisplay::OnPageFlipEvent2(int /*fd*/,
                                        unsigned int /*sequence*/,
                                        unsigned int tv_sec,
                                        unsigned int tv_usec,
                                        unsigned int /*crtc_id*/,
                                        void* user_data) {
  auto* self = static_cast<KmsAtomicDisplay*>(user_data);
  if (self == nullptr) {
    return;
  }
  self->flip_pending_ = false;
  const uint64_t ts_ns = static_cast<uint64_t>(tv_sec) * 1'000'000'000ULL +
                         static_cast<uint64_t>(tv_usec) * 1'000ULL;
  if (self->active_flip_cb_) {
    self->active_flip_cb_(ts_ns);
  }
}

void KmsAtomicDisplay::HandleDrmFlipEvents(
    const VblankFlipCallback& on_flip_complete) {
  if (node_.drm_fd < 0) {
    return;
  }
  active_flip_cb_ = on_flip_complete;
  drmEventContext ev{};
  ev.version = 3;
  ev.page_flip_handler2 = &KmsAtomicDisplay::OnPageFlipEvent2;
  (void)drmHandleEvent(node_.drm_fd, &ev);
}

bool KmsAtomicDisplay::StartHotplugMonitor() {
  if (udev_monitor_ != nullptr) {
    return true;
  }
  udev_ = udev_new();
  if (udev_ == nullptr) {
    return false;
  }
  udev_monitor_ = udev_monitor_new_from_netlink(udev_, "udev");
  if (udev_monitor_ == nullptr) {
    return false;
  }
  (void)udev_monitor_filter_add_match_subsystem_devtype(udev_monitor_, "drm",
                                                        "drm_minor");
  if (udev_monitor_enable_receiving(udev_monitor_) < 0) {
    return false;
  }
  udev_monitor_fd_ = udev_monitor_get_fd(udev_monitor_);
  return udev_monitor_fd_ >= 0;
}

bool KmsAtomicDisplay::ConsumeHotplugEvent() {
  if (udev_monitor_ == nullptr) {
    return false;
  }
  udev_device* dev = udev_monitor_receive_device(udev_monitor_);
  if (dev == nullptr) {
    return false;
  }
  const char* hotplug = udev_device_get_property_value(dev, "HOTPLUG");
  const bool changed = (hotplug != nullptr && std::strcmp(hotplug, "1") == 0);
  udev_device_unref(dev);
  return changed;
}

}  // namespace intochat::drm
