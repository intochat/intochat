#include "platform_and_hardware_channels.h"

#include <GLES2/gl2.h>
#include <GLES2/gl2ext.h>

namespace intochat::drm {

DmaBufExternalTextureBridge::~DmaBufExternalTextureBridge() {
  std::lock_guard<std::mutex> lock(mutex_);
  frames_.clear();
}

void DmaBufExternalTextureBridge::RegisterTextureFrame(
    int64_t texture_id,
    const DmaBufFrameDescriptor& frame) {
  std::lock_guard<std::mutex> lock(mutex_);
  frames_[texture_id] = frame;
}

void DmaBufExternalTextureBridge::UnregisterTexture(int64_t texture_id) {
  std::lock_guard<std::mutex> lock(mutex_);
  frames_.erase(texture_id);
}

bool DmaBufExternalTextureBridge::PopulateFlutterExternalTexture(
    int64_t texture_id,
    size_t /*width*/,
    size_t /*height*/,
    FlutterOpenGLTexture* out_texture) {
  if (out_texture == nullptr || egl_display_ == EGL_NO_DISPLAY) {
    return false;
  }
  DmaBufFrameDescriptor desc;
  {
    std::lock_guard<std::mutex> lock(mutex_);
    auto it = frames_.find(texture_id);
    if (it == frames_.end() || it->second.dmabuf_fd < 0) {
      return false;
    }
    desc = it->second;
  }

  auto create_image = reinterpret_cast<PFNEGLCREATEIMAGEKHRPROC>(
      eglGetProcAddress("eglCreateImageKHR"));
  auto destroy_image = reinterpret_cast<PFNEGLDESTROYIMAGEKHRPROC>(
      eglGetProcAddress("eglDestroyImageKHR"));
  auto image_target_tex =
      reinterpret_cast<PFNGLEGLIMAGETARGETTEXTURE2DOESPROC>(
          eglGetProcAddress("glEGLImageTargetTexture2DOES"));
  if (create_image == nullptr || destroy_image == nullptr ||
      image_target_tex == nullptr) {
    return false;
  }

  const EGLint attribs[] = {
      EGL_WIDTH,
      static_cast<EGLint>(desc.width),
      EGL_HEIGHT,
      static_cast<EGLint>(desc.height),
      EGL_LINUX_DRM_FOURCC_EXT,
      static_cast<EGLint>(desc.drm_fourcc),
      EGL_DMA_BUF_PLANE0_FD_EXT,
      desc.dmabuf_fd,
      EGL_DMA_BUF_PLANE0_OFFSET_EXT,
      0,
      EGL_DMA_BUF_PLANE0_PITCH_EXT,
      static_cast<EGLint>(desc.stride),
      EGL_NONE,
  };

  EGLImageKHR image = create_image(egl_display_, EGL_NO_CONTEXT,
                                   EGL_LINUX_DMA_BUF_EXT, nullptr, attribs);
  if (image == EGL_NO_IMAGE_KHR) {
    return false;
  }

  GLuint gl_tex = 0;
  glGenTextures(1, &gl_tex);
  glBindTexture(GL_TEXTURE_2D, gl_tex);
  glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_LINEAR);
  glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_LINEAR);
  glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, GL_CLAMP_TO_EDGE);
  glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, GL_CLAMP_TO_EDGE);
  image_target_tex(GL_TEXTURE_2D, static_cast<GLeglImageOES>(image));
  destroy_image(egl_display_, image);

  out_texture->target = GL_TEXTURE_2D;
  out_texture->name = gl_tex;
  out_texture->format = GL_RGBA8_OES;
  out_texture->user_data = reinterpret_cast<void*>(static_cast<uintptr_t>(gl_tex));
  out_texture->destruction_callback = [](void* user_data) {
    const auto tex =
        static_cast<GLuint>(reinterpret_cast<uintptr_t>(user_data));
    if (tex != 0) {
      glDeleteTextures(1, &tex);
    }
  };
  out_texture->width = desc.width;
  out_texture->height = desc.height;
  return true;
}

std::vector<std::string> DmaBufExternalTextureBridge::BuildJailedWpeWebViewCommand(
    const std::string& wpe_worker_binary,
    const std::string& kernel_uds_socket_path,
    const std::string& target_artcraft_path,
    int64_t texture_id) {
  return {
      "/usr/bin/bwrap",
      "--unshare-all",
      "--unshare-net",
      "--die-with-parent",
      "--new-session",
      "--cap-drop",
      "ALL",
      "--ro-bind",
      "/usr",
      "/usr",
      "--ro-bind",
      "/lib",
      "/lib",
      "--dev",
      "/dev",
      "--proc",
      "/proc",
      "--tmpfs",
      "/tmp",
      "--ro-bind",
      kernel_uds_socket_path,
      "/run/intochat/neurons.sock",
      "--",
      wpe_worker_binary,
      "--uds",
      "/run/intochat/neurons.sock",
      "--route",
      target_artcraft_path,
      "--texture-id",
      std::to_string(texture_id),
  };
}

}  // namespace intochat::drm
