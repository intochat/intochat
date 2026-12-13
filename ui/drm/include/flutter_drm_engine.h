#pragma once

#include <cstdint>
#include <string>
#include <vector>

#include "drm_device_selector.h"
#include "drm_ergonomics.h"
#include "embedder.h"
#include "epoll_task_runner.h"
#include "flutter_hid_keymap.h"
#include "gbm_egl_renderer.h"
#include "kms_atomic_display.h"
#include "platform_and_hardware_channels.h"

namespace intochat::drm {

struct SovereignShellConfig {
  std::string engine_library_path = "/usr/lib/intochat/shell/libflutter_engine.so";
  std::string app_aot_elf_path = "/usr/lib/intochat/shell/data/app.so";
  std::string assets_path = "/usr/lib/intochat/shell/data/flutter_assets";
  std::string icu_data_path = "/usr/lib/intochat/shell/data/icudtl.dat";
  std::string kernel_uds_path = "/run/intochat/neurons.sock";
  std::string pid1_ready_socket_path = "/run/intochat/shell-ready.sock";
  int pid1_ready_fd = -1;
  bool is_ephemeral_mode = false;
  std::string persistent_shader_cache_dir;
};

struct EngineApiTable {
  decltype(&FlutterEngineRun) run = nullptr;
  decltype(&FlutterEngineShutdown) shutdown = nullptr;
  decltype(&FlutterEngineInitialize) initialize = nullptr;
  decltype(&FlutterEngineDeinitialize) deinitialize = nullptr;
  decltype(&FlutterEngineRunInitialized) run_initialized = nullptr;
  decltype(&FlutterEngineSendWindowMetricsEvent) send_window_metrics = nullptr;
  decltype(&FlutterEngineSendPointerEvent) send_pointer_event = nullptr;
  decltype(&FlutterEngineSendKeyEvent) send_key_event = nullptr;
  decltype(&FlutterEngineSendPlatformMessage) send_platform_message = nullptr;
  decltype(&FlutterEngineSendPlatformMessageResponse) send_platform_message_response = nullptr;
  decltype(&FlutterEngineRunTask) run_task = nullptr;
  decltype(&FlutterEngineOnVsync) on_vsync = nullptr;
  decltype(&FlutterEngineGetCurrentTime) get_current_time = nullptr;
  decltype(&FlutterEngineCreateAOTData) create_aot_data = nullptr;
  decltype(&FlutterEngineCollectAOTData) collect_aot_data = nullptr;
  decltype(&FlutterEngineRegisterExternalTexture) register_external_texture = nullptr;
  decltype(&FlutterEngineUnregisterExternalTexture) unregister_external_texture = nullptr;
  decltype(&FlutterEngineMarkExternalTextureFrameAvailable) mark_external_texture_frame = nullptr;
};

class FlutterDrmEngine {
 public:
  FlutterDrmEngine() = default;
  ~FlutterDrmEngine();

  FlutterDrmEngine(const FlutterDrmEngine&) = delete;
  FlutterDrmEngine& operator=(const FlutterDrmEngine&) = delete;

  static bool LoadFlutterEngineApi(const char* engine_so_path,
                                   void** out_handle,
                                   EngineApiTable* out_api);

  // Resolves shader persistent cache directory (#928):
  // - Ephemeral Live USB mode -> /run/intochat/shell/shaders (tmpfs RAM, 0 disk writes!)
  // - Installed / Portable mode -> /var/lib/intochat/shell/shaders
  static std::string ResolveShaderCacheDirectory(bool is_ephemeral_mode,
                                                 const std::string& explicit_override = "");

  // Formats and writes PID 1 first-frame watchdog readiness message:
  // "READY=1\nFIRST_FRAME_NS=<ts>\n" (#922).
  static std::string BuildFirstFrameReadyPayload(uint64_t monotonic_ns);
  static bool EmitFirstFrameReadiness(int ready_fd,
                                      const std::string& ready_unix_socket_path,
                                      uint64_t monotonic_ns);

  int RunEventLoop(const SovereignShellConfig& config);

 private:
  void SendWindowMetrics();
  void NotifyFirstFrameIfNeeded();

  SovereignShellConfig config_;
  void* engine_dl_handle_ = nullptr;
  EngineApiTable api_{};
  FlutterEngine engine_ = nullptr;
  FlutterEngineAOTData aot_data_ = nullptr;

  KmsAtomicDisplay display_;
  GbmEglRenderer renderer_;
  std::unique_ptr<DrmMasterSession> master_session_;
  std::unique_ptr<EpollTaskRunner> task_runner_;
  LibinputDispatcher input_;
  OsHardwareAndPlatformChannels channels_;
  DmaBufExternalTextureBridge dmabuf_bridge_;

  intptr_t pending_vsync_baton_ = 0;
  bool has_pending_vsync_ = false;
  bool first_frame_signaled_ = false;
  bool running_ = false;
  double user_scale_override_ = 0.0;
};

}  // namespace intochat::drm
