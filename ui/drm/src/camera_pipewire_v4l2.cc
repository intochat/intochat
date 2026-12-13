#include "camera_pipewire_v4l2.h"

#include <fcntl.h>
#include <unistd.h>

#include <cstdio>

namespace intochat::drm {

CameraPipeWireV4l2Session::~CameraPipeWireV4l2Session() {
  StopSessionAndCloseHardwareFd();
}

bool CameraPipeWireV4l2Session::StartOwnerConfirmedSession(
    const std::string& v4l2_device_path,
    int64_t external_texture_id,
    uint32_t width,
    uint32_t height,
    int injected_fd_for_test) {
  if (v4l2_device_path.empty() || external_texture_id <= 0 || width == 0 || height == 0) {
    return false;
  }

  StopSessionAndCloseHardwareFd();

  std::lock_guard<std::mutex> lock(mutex_);
  if (injected_fd_for_test >= 0) {
    v4l2_fd_ = injected_fd_for_test;
    owns_fd_ = true;
  } else {
    v4l2_fd_ = ::open(v4l2_device_path.c_str(), O_RDONLY | O_NONBLOCK | O_CLOEXEC);
    if (v4l2_fd_ < 0) {
      return false;
    }
    owns_fd_ = true;
  }

  device_path_ = v4l2_device_path;
  texture_id_ = external_texture_id;
  width_ = width;
  height_ = height;
  active_ = true;
  return true;
}

void CameraPipeWireV4l2Session::StopSessionAndCloseHardwareFd() {
  std::lock_guard<std::mutex> lock(mutex_);
  if (owns_fd_ && v4l2_fd_ >= 0) {
    ::close(v4l2_fd_);
  }
  v4l2_fd_ = -1;
  owns_fd_ = false;
  active_ = false;
  texture_id_ = 0;
  width_ = 0;
  height_ = 0;
  device_path_.clear();
}

bool CameraPipeWireV4l2Session::is_capture_active() const {
  std::lock_guard<std::mutex> lock(mutex_);
  return active_ && v4l2_fd_ >= 0;
}

int CameraPipeWireV4l2Session::active_fd() const {
  std::lock_guard<std::mutex> lock(mutex_);
  return v4l2_fd_;
}

int64_t CameraPipeWireV4l2Session::bound_texture_id() const {
  std::lock_guard<std::mutex> lock(mutex_);
  return texture_id_;
}

std::string CameraPipeWireV4l2Session::HandleCameraChannelCall(
    const std::string& method_json,
    DmaBufExternalTextureBridge* texture_bridge) {
  if (method_json.find("\"stopCamera\"") != std::string::npos) {
    const int64_t prev_tex = bound_texture_id();
    StopSessionAndCloseHardwareFd();
    if (texture_bridge != nullptr && prev_tex > 0) {
      texture_bridge->UnregisterTexture(prev_tex);
    }
    return "{\"active\":false,\"privacyLedOn\":false,\"fdClosed\":true}";
  }

  if (method_json.find("\"getCameraPrivacyStatus\"") != std::string::npos) {
    const bool lit = is_capture_active();
    return lit ? "{\"active\":true,\"privacyLedOn\":true}"
               : "{\"active\":false,\"privacyLedOn\":false}";
  }

  return "{\"active\":false,\"error\":\"owner_confirmation_required\"}";
}

}  // namespace intochat::drm
