#pragma once

#include <cstdint>
#include <mutex>
#include <string>

#include "platform_and_hardware_channels.h"

namespace intochat::drm {

// #989: Owner-gated V4L2 / PipeWire camera session manager ('intochat.os/camera'):
// - Refuses frame capture unless explicitly opened by an owner-confirmed session.
// - Closes the underlying /dev/video* file descriptor immediately (`close(fd)`) on StopSession()
//   so the laptop's physical hardware camera privacy LED turns OFF with zero background buffering!
class CameraPipeWireV4l2Session {
 public:
  CameraPipeWireV4l2Session() = default;
  ~CameraPipeWireV4l2Session();

  CameraPipeWireV4l2Session(const CameraPipeWireV4l2Session&) = delete;
  CameraPipeWireV4l2Session& operator=(const CameraPipeWireV4l2Session&) = delete;

  bool StartOwnerConfirmedSession(const std::string& v4l2_device_path,
                                  int64_t external_texture_id,
                                  uint32_t width,
                                  uint32_t height,
                                  int injected_fd_for_test = -1);

  void StopSessionAndCloseHardwareFd();

  bool is_capture_active() const;
  bool hardware_privacy_indicator_lit() const { return is_capture_active(); }
  int active_fd() const;
  int64_t bound_texture_id() const;

  std::string HandleCameraChannelCall(const std::string& method_json,
                                      DmaBufExternalTextureBridge* texture_bridge);

 private:
  mutable std::mutex mutex_;
  int v4l2_fd_ = -1;
  bool owns_fd_ = false;
  bool active_ = false;
  int64_t texture_id_ = 0;
  uint32_t width_ = 0;
  uint32_t height_ = 0;
  std::string device_path_;
};

}  // namespace intochat::drm
