#pragma once

#include <EGL/egl.h>
#include <EGL/eglext.h>
#include <gbm.h>

#include <cstdint>
#include <vector>

#include "kms_atomic_display.h"

namespace intochat::drm {

class GbmEglRenderer {
 public:
  GbmEglRenderer() = default;
  ~GbmEglRenderer();

  GbmEglRenderer(const GbmEglRenderer&) = delete;
  GbmEglRenderer& operator=(const GbmEglRenderer&) = delete;

  bool Initialize(int drm_fd,
                  uint32_t width,
                  uint32_t height,
                  const std::vector<uint64_t>& modifiers = {});
  void Shutdown();

  bool Resize(uint32_t width, uint32_t height);
  bool MakeCurrent();
  bool ClearCurrent();
  bool MakeResourceCurrent();
  void* ResolveProcAddress(const char* proc_name) const;

  // Swaps EGL buffers, locks the triple-buffered GBM front buffer, resolves its
  // cached KMS FB2 ID (zero per-frame allocations via gbm_bo_set_user_data),
  // submits an atomic page flip, and releases the previous scanout BO on flip completion.
  bool PresentWithPageFlip(KmsAtomicDisplay& display, bool* out_context_lost = nullptr);
  void OnPageFlipCompleted();

  EGLDisplay egl_display() const { return egl_display_; }
  EGLContext render_context() const { return egl_render_context_; }
  gbm_device* gbm_dev() const { return gbm_device_; }
  uint32_t width() const { return width_; }
  uint32_t height() const { return height_; }

 private:
  uint32_t GetOrCreateFramebufferForBo(gbm_bo* bo);

  int drm_fd_ = -1;
  uint32_t width_ = 0;
  uint32_t height_ = 0;
  std::vector<uint64_t> modifiers_;

  gbm_device* gbm_device_ = nullptr;
  gbm_surface* gbm_surface_ = nullptr;
  gbm_bo* current_scanout_bo_ = nullptr;
  gbm_bo* pending_scanout_bo_ = nullptr;

  EGLDisplay egl_display_ = EGL_NO_DISPLAY;
  EGLConfig egl_config_ = nullptr;
  EGLContext egl_render_context_ = EGL_NO_CONTEXT;
  EGLContext egl_resource_context_ = EGL_NO_CONTEXT;
  EGLSurface egl_surface_ = EGL_NO_SURFACE;
};

}  // namespace intochat::drm
