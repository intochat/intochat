#include "halium_shell.h"

#include <fcntl.h>
#include <unistd.h>

namespace intochat::halium {

Camera2HybrisSession::~Camera2HybrisSession() {
  CloseCameraSessionImmediately();
}

bool Camera2HybrisSession::OpenOwnerCameraSession(const std::string& camera_id,
                                                  int64_t flutter_texture_id,
                                                  uint32_t width,
                                                  uint32_t height,
                                                  int injected_fd_for_test) {
  if (camera_id.empty() || flutter_texture_id <= 0 || width == 0 || height == 0) {
    return false;
  }

  CloseCameraSessionImmediately();

  std::lock_guard<std::mutex> lock(mutex_);
  if (injected_fd_for_test >= 0) {
    device_fd_ = injected_fd_for_test;
  } else {
    device_fd_ = ::open(camera_id.c_str(), O_RDONLY | O_NONBLOCK | O_CLOEXEC);
    if (device_fd_ < 0) {
      return false;
    }
  }

  camera_id_ = camera_id;
  texture_id_ = flutter_texture_id;
  active_ = true;
  return true;
}

void Camera2HybrisSession::CloseCameraSessionImmediately() {
  std::lock_guard<std::mutex> lock(mutex_);
  if (device_fd_ >= 0) {
    ::close(device_fd_);
  }
  device_fd_ = -1;
  active_ = false;
  texture_id_ = 0;
  camera_id_.clear();
}

bool Camera2HybrisSession::is_active() const {
  std::lock_guard<std::mutex> lock(mutex_);
  return active_ && device_fd_ >= 0;
}

int Camera2HybrisSession::active_device_fd() const {
  std::lock_guard<std::mutex> lock(mutex_);
  return device_fd_;
}

}  // namespace intochat::halium
