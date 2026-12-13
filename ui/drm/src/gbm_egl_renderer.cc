#include "gbm_egl_renderer.h"

#include <drm_fourcc.h>
#include <xf86drm.h>
#include <xf86drmMode.h>

#include <cstring>

namespace intochat::drm {

namespace {

struct CachedBoFramebuffer {
  int drm_fd = -1;
  uint32_t fb_id = 0;
};

void DestroyCachedBoFramebuffer(gbm_bo* /*bo*/, void* data) {
  auto* cached = static_cast<CachedBoFramebuffer*>(data);
  if (cached != nullptr) {
    if (cached->drm_fd >= 0 && cached->fb_id != 0) {
      (void)drmModeRmFB(cached->drm_fd, cached->fb_id);
    }
    delete cached;
  }
}

}  // namespace

GbmEglRenderer::~GbmEglRenderer() { Shutdown(); }

bool GbmEglRenderer::Initialize(int drm_fd,
                                uint32_t width,
                                uint32_t height,
                                const std::vector<uint64_t>& modifiers) {
  Shutdown();
  if (drm_fd < 0 || width == 0 || height == 0) {
    return false;
  }

  drm_fd_ = drm_fd;
  width_ = width;
  height_ = height;
  modifiers_ = modifiers;

  gbm_device_ = gbm_create_device(drm_fd_);
  if (gbm_device_ == nullptr) {
    return false;
  }

  if (!modifiers_.empty()) {
    gbm_surface_ = gbm_surface_create_with_modifiers(
        gbm_device_, width_, height_, GBM_FORMAT_XRGB8888, modifiers_.data(),
        static_cast<unsigned int>(modifiers_.size()));
  }
  if (gbm_surface_ == nullptr) {
    gbm_surface_ = gbm_surface_create(
        gbm_device_, width_, height_, GBM_FORMAT_XRGB8888,
        GBM_BO_USE_SCANOUT | GBM_BO_USE_RENDERING);
  }
  if (gbm_surface_ == nullptr) {
    Shutdown();
    return false;
  }

  auto get_platform_display =
      reinterpret_cast<PFNEGLGETPLATFORMDISPLAYEXTPROC>(
          eglGetProcAddress("eglGetPlatformDisplayEXT"));
  if (get_platform_display != nullptr) {
    egl_display_ =
        get_platform_display(EGL_PLATFORM_GBM_KHR, gbm_device_, nullptr);
  } else {
    egl_display_ =
        eglGetDisplay(reinterpret_cast<EGLNativeDisplayType>(gbm_device_));
  }

  if (egl_display_ == EGL_NO_DISPLAY) {
    Shutdown();
    return false;
  }

  EGLint major = 0;
  EGLint minor = 0;
  if (eglInitialize(egl_display_, &major, &minor) != EGL_TRUE) {
    Shutdown();
    return false;
  }
  if (eglBindAPI(EGL_OPENGL_ES_API) != EGL_TRUE) {
    Shutdown();
    return false;
  }

  const EGLint config_attribs[] = {
      EGL_SURFACE_TYPE,    EGL_WINDOW_BIT,
      EGL_RED_SIZE,        8,
      EGL_GREEN_SIZE,      8,
      EGL_BLUE_SIZE,       8,
      EGL_ALPHA_SIZE,      0,
      EGL_RENDERABLE_TYPE, EGL_OPENGL_ES2_BIT,
      EGL_NONE,
  };

  EGLConfig configs[64];
  EGLint num_configs = 0;
  if (eglChooseConfig(egl_display_, config_attribs, configs, 64,
                      &num_configs) != EGL_TRUE ||
      num_configs <= 0) {
    Shutdown();
    return false;
  }

  egl_config_ = configs[0];
  for (EGLint i = 0; i < num_configs; ++i) {
    EGLint visual_id = 0;
    if (eglGetConfigAttrib(egl_display_, configs[i], EGL_NATIVE_VISUAL_ID,
                           &visual_id) == EGL_TRUE &&
        static_cast<uint32_t>(visual_id) == GBM_FORMAT_XRGB8888) {
      egl_config_ = configs[i];
      break;
    }
  }

  const EGLint ctx_attribs[] = {
      EGL_CONTEXT_CLIENT_VERSION, 2,
      EGL_NONE,
  };
  egl_render_context_ =
      eglCreateContext(egl_display_, egl_config_, EGL_NO_CONTEXT, ctx_attribs);
  if (egl_render_context_ == EGL_NO_CONTEXT) {
    Shutdown();
    return false;
  }

  // Shared resource upload context required by Flutter's async texture upload thread (#921).
  egl_resource_context_ = eglCreateContext(
      egl_display_, egl_config_, egl_render_context_, ctx_attribs);
  if (egl_resource_context_ == EGL_NO_CONTEXT) {
    Shutdown();
    return false;
  }

  egl_surface_ = eglCreateWindowSurface(
      egl_display_, egl_config_,
      reinterpret_cast<EGLNativeWindowType>(gbm_surface_), nullptr);
  if (egl_surface_ == EGL_NO_SURFACE) {
    Shutdown();
    return false;
  }

  return true;
}

void GbmEglRenderer::Shutdown() {
  if (egl_display_ != EGL_NO_DISPLAY) {
    (void)eglMakeCurrent(egl_display_, EGL_NO_SURFACE, EGL_NO_SURFACE,
                         EGL_NO_CONTEXT);
    if (egl_surface_ != EGL_NO_SURFACE) {
      (void)eglDestroySurface(egl_display_, egl_surface_);
      egl_surface_ = EGL_NO_SURFACE;
    }
    if (egl_resource_context_ != EGL_NO_CONTEXT) {
      (void)eglDestroyContext(egl_display_, egl_resource_context_);
      egl_resource_context_ = EGL_NO_CONTEXT;
    }
    if (egl_render_context_ != EGL_NO_CONTEXT) {
      (void)eglDestroyContext(egl_display_, egl_render_context_);
      egl_render_context_ = EGL_NO_CONTEXT;
    }
    (void)eglTerminate(egl_display_);
    egl_display_ = EGL_NO_DISPLAY;
  }

  if (gbm_surface_ != nullptr) {
    if (pending_scanout_bo_ != nullptr) {
      gbm_surface_release_buffer(gbm_surface_, pending_scanout_bo_);
      pending_scanout_bo_ = nullptr;
    }
    if (current_scanout_bo_ != nullptr) {
      gbm_surface_release_buffer(gbm_surface_, current_scanout_bo_);
      current_scanout_bo_ = nullptr;
    }
    gbm_surface_destroy(gbm_surface_);
    gbm_surface_ = nullptr;
  }

  if (gbm_device_ != nullptr) {
    gbm_device_destroy(gbm_device_);
    gbm_device_ = nullptr;
  }
}

bool GbmEglRenderer::Resize(uint32_t width, uint32_t height) {
  if (width == width_ && height == height_ && egl_surface_ != EGL_NO_SURFACE) {
    return true;
  }
  const int fd = drm_fd_;
  const auto mods = modifiers_;
  return Initialize(fd, width, height, mods);
}

bool GbmEglRenderer::MakeCurrent() {
  return egl_display_ != EGL_NO_DISPLAY && egl_surface_ != EGL_NO_SURFACE &&
         eglMakeCurrent(egl_display_, egl_surface_, egl_surface_,
                        egl_render_context_) == EGL_TRUE;
}

bool GbmEglRenderer::ClearCurrent() {
  return egl_display_ != EGL_NO_DISPLAY &&
         eglMakeCurrent(egl_display_, EGL_NO_SURFACE, EGL_NO_SURFACE,
                        EGL_NO_CONTEXT) == EGL_TRUE;
}

bool GbmEglRenderer::MakeResourceCurrent() {
  return egl_display_ != EGL_NO_DISPLAY &&
         eglMakeCurrent(egl_display_, EGL_NO_SURFACE, EGL_NO_SURFACE,
                        egl_resource_context_) == EGL_TRUE;
}

void* GbmEglRenderer::ResolveProcAddress(const char* proc_name) const {
  if (proc_name == nullptr) {
    return nullptr;
  }
  return reinterpret_cast<void*>(eglGetProcAddress(proc_name));
}

uint32_t GbmEglRenderer::GetOrCreateFramebufferForBo(gbm_bo* bo) {
  if (bo == nullptr || drm_fd_ < 0) {
    return 0;
  }
  if (auto* cached =
          static_cast<CachedBoFramebuffer*>(gbm_bo_get_user_data(bo))) {
    return cached->fb_id;
  }

  const uint32_t width = gbm_bo_get_width(bo);
  const uint32_t height = gbm_bo_get_height(bo);
  const uint32_t format = gbm_bo_get_format(bo);
  const uint64_t modifier = gbm_bo_get_modifier(bo);

  uint32_t handles[4] = {0, 0, 0, 0};
  uint32_t strides[4] = {0, 0, 0, 0};
  uint32_t offsets[4] = {0, 0, 0, 0};
  uint64_t modifiers[4] = {0, 0, 0, 0};

  const int plane_count = gbm_bo_get_plane_count(bo);
  for (int i = 0; i < plane_count && i < 4; ++i) {
    handles[i] = gbm_bo_get_handle_for_plane(bo, i).u32;
    strides[i] = gbm_bo_get_stride_for_plane(bo, i);
    offsets[i] = gbm_bo_get_offset(bo, i);
    modifiers[i] = modifier;
  }

  uint32_t fb_id = 0;
  int rc = -1;
  if (modifier != DRM_FORMAT_MOD_INVALID) {
    rc = drmModeAddFB2WithModifiers(drm_fd_, width, height, format, handles,
                                    strides, offsets, modifiers, &fb_id,
                                    DRM_MODE_FB_MODIFIERS);
  }
  if (rc != 0) {
    handles[0] = gbm_bo_get_handle(bo).u32;
    strides[0] = gbm_bo_get_stride(bo);
    offsets[0] = 0;
    rc = drmModeAddFB2(drm_fd_, width, height, format, handles, strides,
                       offsets, &fb_id, 0);
  }
  if (rc != 0 || fb_id == 0) {
    return 0;
  }

  auto* cached = new CachedBoFramebuffer{drm_fd_, fb_id};
  gbm_bo_set_user_data(bo, cached, &DestroyCachedBoFramebuffer);
  return fb_id;
}

bool GbmEglRenderer::PresentWithPageFlip(KmsAtomicDisplay& display,
                                         bool* out_context_lost) {
  if (out_context_lost != nullptr) {
    *out_context_lost = false;
  }
  if (egl_display_ == EGL_NO_DISPLAY || egl_surface_ == EGL_NO_SURFACE ||
      gbm_surface_ == nullptr) {
    return false;
  }

  if (eglSwapBuffers(egl_display_, egl_surface_) != EGL_TRUE) {
    const EGLint err = eglGetError();
    if (err == EGL_CONTEXT_LOST && out_context_lost != nullptr) {
      *out_context_lost = true;
    }
    return false;
  }

  gbm_bo* next_bo = gbm_surface_lock_front_buffer(gbm_surface_);
  if (next_bo == nullptr) {
    return false;
  }

  const uint32_t fb_id = GetOrCreateFramebufferForBo(next_bo);
  if (fb_id == 0) {
    gbm_surface_release_buffer(gbm_surface_, next_bo);
    return false;
  }

  if (!display.CommitPageFlip(fb_id)) {
    gbm_surface_release_buffer(gbm_surface_, next_bo);
    return false;
  }

  if (pending_scanout_bo_ != nullptr) {
    gbm_surface_release_buffer(gbm_surface_, pending_scanout_bo_);
  }
  pending_scanout_bo_ = next_bo;
  return true;
}

void GbmEglRenderer::OnPageFlipCompleted() {
  if (gbm_surface_ == nullptr || pending_scanout_bo_ == nullptr) {
    return;
  }
  if (current_scanout_bo_ != nullptr) {
    gbm_surface_release_buffer(gbm_surface_, current_scanout_bo_);
  }
  current_scanout_bo_ = pending_scanout_bo_;
  pending_scanout_bo_ = nullptr;
}

}  // namespace intochat::drm
