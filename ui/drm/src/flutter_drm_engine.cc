#include "flutter_drm_engine.h"

#include <dlfcn.h>
#include <sys/epoll.h>
#include <sys/socket.h>
#include <sys/stat.h>
#include <sys/un.h>
#include <unistd.h>

#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <sstream>

namespace intochat::drm {

FlutterDrmEngine::~FlutterDrmEngine() {
  if (engine_ != nullptr && api_.shutdown != nullptr) {
    (void)api_.shutdown(engine_);
    engine_ = nullptr;
  }
  if (aot_data_ != nullptr && api_.collect_aot_data != nullptr) {
    (void)api_.collect_aot_data(aot_data_);
    aot_data_ = nullptr;
  }
  input_.Shutdown();
  if (task_runner_) {
    task_runner_->Shutdown();
  }
  renderer_.Shutdown();
  if (master_session_) {
    master_session_->DropMaster();
    master_session_.reset();
  }
  display_.Shutdown();
  if (engine_dl_handle_ != nullptr) {
    dlclose(engine_dl_handle_);
    engine_dl_handle_ = nullptr;
  }
}

bool FlutterDrmEngine::LoadFlutterEngineApi(const char* engine_so_path,
                                            void** out_handle,
                                            EngineApiTable* out_api) {
  if (engine_so_path == nullptr || out_handle == nullptr || out_api == nullptr) {
    return false;
  }
  void* handle = dlopen(engine_so_path, RTLD_NOW | RTLD_LOCAL);
  if (handle == nullptr) {
    return false;
  }

  auto load_sym = [handle](const char* sym) -> void* {
    return dlsym(handle, sym);
  };

  out_api->run = reinterpret_cast<decltype(&FlutterEngineRun)>(
      load_sym("FlutterEngineRun"));
  out_api->shutdown = reinterpret_cast<decltype(&FlutterEngineShutdown)>(
      load_sym("FlutterEngineShutdown"));
  out_api->initialize = reinterpret_cast<decltype(&FlutterEngineInitialize)>(
      load_sym("FlutterEngineInitialize"));
  out_api->deinitialize =
      reinterpret_cast<decltype(&FlutterEngineDeinitialize)>(
          load_sym("FlutterEngineDeinitialize"));
  out_api->run_initialized =
      reinterpret_cast<decltype(&FlutterEngineRunInitialized)>(
          load_sym("FlutterEngineRunInitialized"));
  out_api->send_window_metrics =
      reinterpret_cast<decltype(&FlutterEngineSendWindowMetricsEvent)>(
          load_sym("FlutterEngineSendWindowMetricsEvent"));
  out_api->send_pointer_event =
      reinterpret_cast<decltype(&FlutterEngineSendPointerEvent)>(
          load_sym("FlutterEngineSendPointerEvent"));
  out_api->send_key_event =
      reinterpret_cast<decltype(&FlutterEngineSendKeyEvent)>(
          load_sym("FlutterEngineSendKeyEvent"));
  out_api->send_platform_message =
      reinterpret_cast<decltype(&FlutterEngineSendPlatformMessage)>(
          load_sym("FlutterEngineSendPlatformMessage"));
  out_api->send_platform_message_response =
      reinterpret_cast<decltype(&FlutterEngineSendPlatformMessageResponse)>(
          load_sym("FlutterEngineSendPlatformMessageResponse"));
  out_api->run_task = reinterpret_cast<decltype(&FlutterEngineRunTask)>(
      load_sym("FlutterEngineRunTask"));
  out_api->on_vsync = reinterpret_cast<decltype(&FlutterEngineOnVsync)>(
      load_sym("FlutterEngineOnVsync"));
  out_api->get_current_time =
      reinterpret_cast<decltype(&FlutterEngineGetCurrentTime)>(
          load_sym("FlutterEngineGetCurrentTime"));
  out_api->create_aot_data =
      reinterpret_cast<decltype(&FlutterEngineCreateAOTData)>(
          load_sym("FlutterEngineCreateAOTData"));
  out_api->collect_aot_data =
      reinterpret_cast<decltype(&FlutterEngineCollectAOTData)>(
          load_sym("FlutterEngineCollectAOTData"));
  out_api->register_external_texture =
      reinterpret_cast<decltype(&FlutterEngineRegisterExternalTexture)>(
          load_sym("FlutterEngineRegisterExternalTexture"));
  out_api->unregister_external_texture =
      reinterpret_cast<decltype(&FlutterEngineUnregisterExternalTexture)>(
          load_sym("FlutterEngineUnregisterExternalTexture"));
  out_api->mark_external_texture_frame = reinterpret_cast<
      decltype(&FlutterEngineMarkExternalTextureFrameAvailable)>(
      load_sym("FlutterEngineMarkExternalTextureFrameAvailable"));

  if (out_api->run == nullptr || out_api->shutdown == nullptr ||
      out_api->get_current_time == nullptr || out_api->run_task == nullptr ||
      out_api->on_vsync == nullptr ||
      out_api->send_window_metrics == nullptr) {
    dlclose(handle);
    return false;
  }

  *out_handle = handle;
  return true;
}

std::string FlutterDrmEngine::ResolveShaderCacheDirectory(
    bool is_ephemeral_mode,
    const std::string& explicit_override) {
  if (!explicit_override.empty()) {
    return explicit_override;
  }
  // CRITICAL AMNESIC INVARIANT (#928): In Ephemeral mode, Skia/Impeller shader
  // cache writes strictly to tmpfs RAM (/run/intochat/shell/shaders) — zero NVMe writes!
  return is_ephemeral_mode ? "/run/intochat/shell/shaders"
                           : "/var/lib/intochat/shell/shaders";
}

std::string FlutterDrmEngine::BuildFirstFrameReadyPayload(
    uint64_t monotonic_ns) {
  std::ostringstream ss;
  ss << "READY=1\nFIRST_FRAME_NS=" << monotonic_ns << "\n";
  return ss.str();
}

bool FlutterDrmEngine::EmitFirstFrameReadiness(
    int ready_fd,
    const std::string& ready_unix_socket_path,
    uint64_t monotonic_ns) {
  const std::string payload = BuildFirstFrameReadyPayload(monotonic_ns);
  bool delivered = false;

  if (ready_fd >= 0) {
    const ssize_t n = write(ready_fd, payload.data(), payload.size());
    delivered = (n == static_cast<ssize_t>(payload.size()));
  }

  if (!ready_unix_socket_path.empty() &&
      ready_unix_socket_path.size() < sizeof(sockaddr_un::sun_path)) {
    const int sock = socket(AF_UNIX, SOCK_DGRAM | SOCK_CLOEXEC, 0);
    if (sock >= 0) {
      sockaddr_un addr{};
      addr.sun_family = AF_UNIX;
      std::strncpy(addr.sun_path, ready_unix_socket_path.c_str(),
                   sizeof(addr.sun_path) - 1);
      const ssize_t sent =
          sendto(sock, payload.data(), payload.size(), MSG_NOSIGNAL,
                 reinterpret_cast<const sockaddr*>(&addr), sizeof(addr));
      if (sent == static_cast<ssize_t>(payload.size())) {
        delivered = true;
      }
      close(sock);
    }
  }
  return delivered;
}

void FlutterDrmEngine::SendWindowMetrics() {
  if (engine_ == nullptr || api_.send_window_metrics == nullptr) {
    return;
  }
  const auto& n = display_.node();
  const double ratio = EdidDpiScaler::ComputeRecommendedPixelRatio(
      n.native_mode.hdisplay, n.native_mode.vdisplay, n.width_mm, n.height_mm,
      user_scale_override_);

  FlutterWindowMetricsEvent metrics{};
  metrics.struct_size = sizeof(FlutterWindowMetricsEvent);
  metrics.width = n.native_mode.hdisplay;
  metrics.height = n.native_mode.vdisplay;
  metrics.pixel_ratio = ratio;
  (void)api_.send_window_metrics(engine_, &metrics);
}

void FlutterDrmEngine::NotifyFirstFrameIfNeeded() {
  if (first_frame_signaled_) {
    return;
  }
  first_frame_signaled_ = true;
  const uint64_t now_ns = api_.get_current_time != nullptr
                              ? api_.get_current_time()
                              : EpollTaskRunner::MonotonicNowNanos();
  (void)EmitFirstFrameReadiness(config_.pid1_ready_fd,
                                config_.pid1_ready_socket_path, now_ns);
}

int FlutterDrmEngine::RunEventLoop(const SovereignShellConfig& config) {
  config_ = config;
  setenv("INTOCHAT_SOVEREIGN_DRM", "1", 1);
  setenv("INTOCHAT_KERNEL_UDS", config_.kernel_uds_path.c_str(), 1);

  if (!LoadFlutterEngineApi(config_.engine_library_path.c_str(),
                            &engine_dl_handle_, &api_)) {
    std::fprintf(stderr,
                 "intochat_drm_shell: failed to load libflutter_engine.so at %s\n",
                 config_.engine_library_path.c_str());
    return EXIT_FAILURE;
  }

  SelectedDrmNode selected;
  if (!DrmDeviceSelector::SelectActiveDisplay(&selected, /*lid_closed=*/false)) {
    std::fprintf(stderr,
                 "intochat_drm_shell: no connected DRM/KMS scanout connector found\n");
    return EXIT_FAILURE;
  }

  master_session_ = std::make_unique<DrmMasterSession>(selected.drm_fd);
  (void)master_session_->AcquireMaster();

  const uint32_t width = selected.native_mode.hdisplay;
  const uint32_t height = selected.native_mode.vdisplay;

  if (!display_.Initialize(std::move(selected))) {
    std::fprintf(stderr, "intochat_drm_shell: KmsAtomicDisplay init failed\n");
    return EXIT_FAILURE;
  }
  (void)display_.StartHotplugMonitor();

  if (!renderer_.Initialize(display_.drm_fd(), width, height)) {
    std::fprintf(stderr, "intochat_drm_shell: GbmEglRenderer init failed\n");
    return EXIT_FAILURE;
  }
  dmabuf_bridge_.BindEglDisplay(renderer_.egl_display());
  (void)channels_.InitializePipeWireAudio();

  task_runner_ = std::make_unique<EpollTaskRunner>([this](FlutterTask task) {
    if (engine_ != nullptr && api_.run_task != nullptr) {
      (void)api_.run_task(engine_, &task);
    }
  });
  if (!task_runner_->Initialize()) {
    return EXIT_FAILURE;
  }

  udev* udev_ctx = udev_new();
  if (udev_ctx != nullptr) {
    (void)input_.Initialize(udev_ctx, width, height);
    udev_unref(udev_ctx);
  }

  channels_.SetPlatformMessageSender(
      [this](const std::string& channel, const std::string& payload) {
        if (engine_ == nullptr || api_.send_platform_message == nullptr) {
          return;
        }
        FlutterPlatformMessage msg{};
        msg.struct_size = sizeof(FlutterPlatformMessage);
        msg.channel = channel.c_str();
        msg.message = reinterpret_cast<const uint8_t*>(payload.data());
        msg.message_size = payload.size();
        (void)api_.send_platform_message(engine_, &msg);
      });

  input_.SetCallbacks(
      [this](const FlutterPointerEvent& pe) {
        if (engine_ != nullptr && api_.send_pointer_event != nullptr) {
          (void)api_.send_pointer_event(engine_, &pe, 1);
        }
        (void)display_.UpdateHardwareCursor(
            0, 0, 0, static_cast<int32_t>(pe.x), static_cast<int32_t>(pe.y), 0,
            0);
      },
      [this](const FlutterKeyEvent& ke, const std::string& utf8) {
        if (engine_ != nullptr && api_.send_key_event != nullptr) {
          (void)api_.send_key_event(engine_, &ke, nullptr, nullptr);
        }
        if (ke.type == kFlutterKeyEventTypeDown) {
          channels_.OnKeyCommittedToTextInput(
              static_cast<uint32_t>(ke.physical & 0xFFFFU), false, utf8);
        }
      },
      [this](bool lid_closed) {
        const auto action = LidAndSuspendManager::EvaluateLidTransition(
            lid_closed, /*external_monitor_connected=*/false,
            /*ephemeral_amnesic_lid_wipe=*/false);
        if (action == LidCloseAction::kLockBlankAndEnterS2IdleFreeze) {
          (void)display_.SetDpmsPower(false);
          (void)LidAndSuspendManager::EnterS2IdleFreeze(
              [this]() { channels_.NotifySessionLocked(); });
          (void)display_.SetDpmsPower(true);
        }
      },
      [this](HardwareHotkeyAction hotkey) {
        switch (hotkey) {
          case HardwareHotkeyAction::kBrightnessDown:
            (void)channels_.WriteSysfsBacklightPercent(
                channels_.ReadHardwareSnapshot().brightness_percent - 10);
            break;
          case HardwareHotkeyAction::kBrightnessUp:
            (void)channels_.WriteSysfsBacklightPercent(
                channels_.ReadHardwareSnapshot().brightness_percent + 10);
            break;
          case HardwareHotkeyAction::kLockScreenSuperL:
            channels_.NotifySessionLocked();
            break;
          case HardwareHotkeyAction::kPowerButton:
            (void)channels_.HandleJsonMethodCall(
                "intochat.os/hardware",
                "{\"method\":\"requestPowerAction\",\"args\":{\"action\":\"poweroff\"}}");
            break;
          default:
            break;
        }
      });

  FlutterRendererConfig renderer_cfg{};
  renderer_cfg.type = kOpenGL;
  renderer_cfg.open_gl.struct_size = sizeof(FlutterOpenGLRendererConfig);
  renderer_cfg.open_gl.make_current = [](void* user_data) -> bool {
    return static_cast<FlutterDrmEngine*>(user_data)->renderer_.MakeCurrent();
  };
  renderer_cfg.open_gl.clear_current = [](void* user_data) -> bool {
    return static_cast<FlutterDrmEngine*>(user_data)->renderer_.ClearCurrent();
  };
  renderer_cfg.open_gl.present = [](void* user_data) -> bool {
    auto* self = static_cast<FlutterDrmEngine*>(user_data);
    bool context_lost = false;
    const bool ok =
        self->renderer_.PresentWithPageFlip(self->display_, &context_lost);
    if (ok) {
      self->master_session_->OnFramePresentedHealthy();
      self->NotifyFirstFrameIfNeeded();
      return true;
    }
    if (context_lost) {
      const auto rec = self->master_session_->OnContextLost();
      if (rec == GpuRecoveryAction::kRecreateEglContext) {
        return self->renderer_.Resize(self->renderer_.width(),
                                      self->renderer_.height());
      }
      (void)self->master_session_->RenderFallbackDiagnosticBanner(
          self->display_.node().crtc_id, self->display_.node().connector_id,
          &self->display_.node().native_mode);
      self->running_ = false;
    }
    return false;
  };
  renderer_cfg.open_gl.fbo_callback = [](void*) -> uint32_t { return 0; };
  renderer_cfg.open_gl.make_resource_current = [](void* user_data) -> bool {
    return static_cast<FlutterDrmEngine*>(user_data)
        ->renderer_.MakeResourceCurrent();
  };
  renderer_cfg.open_gl.gl_proc_resolver = [](void* user_data,
                                             const char* name) -> void* {
    return static_cast<FlutterDrmEngine*>(user_data)
        ->renderer_.ResolveProcAddress(name);
  };
  renderer_cfg.open_gl.gl_external_texture_frame_callback =
      [](void* user_data, int64_t texture_id, size_t w, size_t h,
         FlutterOpenGLTexture* out_tex) -> bool {
    return static_cast<FlutterDrmEngine*>(user_data)
        ->dmabuf_bridge_.PopulateFlutterExternalTexture(texture_id, w, h,
                                                        out_tex);
  };

  if (access(config_.app_aot_elf_path.c_str(), R_OK) == 0 &&
      api_.create_aot_data != nullptr) {
    FlutterEngineAOTDataSource src{};
    src.type = kFlutterEngineAOTDataSourceTypeElfPath;
    src.elf_path = config_.app_aot_elf_path.c_str();
    (void)api_.create_aot_data(&src, &aot_data_);
  }

  const std::string shader_cache = ResolveShaderCacheDirectory(
      config_.is_ephemeral_mode, config_.persistent_shader_cache_dir);
  (void)mkdir(shader_cache.c_str(), 0700);

  FlutterTaskRunnerDescription platform_runner =
      task_runner_->ToEmbedderDescription();
  FlutterCustomTaskRunners custom_runners{};
  custom_runners.struct_size = sizeof(FlutterCustomTaskRunners);
  custom_runners.platform_task_runner = &platform_runner;

  FlutterProjectArgs project_args{};
  project_args.struct_size = sizeof(FlutterProjectArgs);
  project_args.assets_path = config_.assets_path.c_str();
  project_args.icu_data_path = config_.icu_data_path.c_str();
  project_args.persistent_cache_path = shader_cache.c_str();
  project_args.is_persistent_cache_read_only = false;
  project_args.custom_task_runners = &custom_runners;
  project_args.aot_data = aot_data_;
  project_args.platform_message_callback =
      [](const FlutterPlatformMessage* msg, void* user_data) {
        auto* self = static_cast<FlutterDrmEngine*>(user_data);
        if (msg == nullptr || msg->channel == nullptr) {
          return;
        }
        const std::string payload(
            reinterpret_cast<const char*>(msg->message), msg->message_size);
        const std::string reply =
            self->channels_.HandleJsonMethodCall(msg->channel, payload);
        if (msg->response_handle != nullptr &&
            self->api_.send_platform_message_response != nullptr) {
          (void)self->api_.send_platform_message_response(
              self->engine_, msg->response_handle,
              reinterpret_cast<const uint8_t*>(reply.data()), reply.size());
        }
      };
  project_args.vsync_callback = [](void* user_data, intptr_t baton) {
    auto* self = static_cast<FlutterDrmEngine*>(user_data);
    if (!self->display_.flip_pending() && self->api_.on_vsync != nullptr) {
      const uint64_t now = self->api_.get_current_time();
      (void)self->api_.on_vsync(self->engine_, baton, now,
                                now + self->display_.frame_interval_ns());
    } else {
      self->pending_vsync_baton_ = baton;
      self->has_pending_vsync_ = true;
    }
  };

  if (api_.run(FLUTTER_ENGINE_VERSION, &renderer_cfg, &project_args, this,
               &engine_) != kSuccess ||
      engine_ == nullptr) {
    std::fprintf(stderr, "intochat_drm_shell: FlutterEngineRun failed\n");
    return EXIT_FAILURE;
  }

  SendWindowMetrics();

  // Register drm_fd, libinput fd, and udev hotplug fd into the single epoll loop (#922).
  auto add_epoll = [this](int fd) {
    if (fd < 0) return;
    epoll_event ev{};
    ev.events = EPOLLIN;
    ev.data.fd = fd;
    (void)epoll_ctl(task_runner_->epoll_fd(), EPOLL_CTL_ADD, fd, &ev);
  };
  add_epoll(display_.drm_fd());
  add_epoll(input_.fd());
  add_epoll(display_.hotplug_fd());

  running_ = true;
  epoll_event events[16];
  while (running_) {
    const int n = epoll_wait(task_runner_->epoll_fd(), events, 16, -1);
    if (n < 0) {
      if (errno == EINTR) continue;
      break;
    }
    for (int i = 0; i < n; ++i) {
      const int ready_fd = events[i].data.fd;
      if (ready_fd == display_.drm_fd()) {
        display_.HandleDrmFlipEvents([this](uint64_t vblank_ns) {
          renderer_.OnPageFlipCompleted();
          if (has_pending_vsync_ && api_.on_vsync != nullptr) {
            has_pending_vsync_ = false;
            const uint64_t start_ns =
                vblank_ns > 0 ? vblank_ns : api_.get_current_time();
            (void)api_.on_vsync(engine_, pending_vsync_baton_, start_ns,
                                start_ns + display_.frame_interval_ns());
          }
        });
      } else if (ready_fd == input_.fd()) {
        input_.DispatchReadableEvents();
      } else if (ready_fd == display_.hotplug_fd()) {
        if (display_.ConsumeHotplugEvent()) {
          SendWindowMetrics();
        }
      }
    }
    const uint64_t now_ns = api_.get_current_time != nullptr
                                ? api_.get_current_time()
                                : EpollTaskRunner::MonotonicNowNanos();
    (void)task_runner_->DrainExpiredTasks(now_ns);
  }

  return EXIT_SUCCESS;
}

}  // namespace intochat::drm
