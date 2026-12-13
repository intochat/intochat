#include <dlfcn.h>
#include <gbm.h>
#include <libinput.h>
#include <libudev.h>
#include <xf86drm.h>
#include <xf86drmMode.h>
#include <xkbcommon/xkbcommon.h>

#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <string_view>

#include "embedder.h"

namespace intochat::drm {

struct EngineApiTable {
  decltype(&FlutterEngineRun) run = nullptr;
  decltype(&FlutterEngineShutdown) shutdown = nullptr;
  decltype(&FlutterEngineGetCurrentTime) get_current_time = nullptr;
};

bool LoadFlutterEngineApi(const char* engine_so_path,
                          void** out_handle,
                          EngineApiTable* out_api) {
  if (engine_so_path == nullptr || out_handle == nullptr || out_api == nullptr) {
    return false;
  }
  void* handle = dlopen(engine_so_path, RTLD_NOW | RTLD_LOCAL);
  if (handle == nullptr) {
    return false;
  }

  out_api->run = reinterpret_cast<decltype(&FlutterEngineRun)>(
      dlsym(handle, "FlutterEngineRun"));
  out_api->shutdown = reinterpret_cast<decltype(&FlutterEngineShutdown)>(
      dlsym(handle, "FlutterEngineShutdown"));
  out_api->get_current_time =
      reinterpret_cast<decltype(&FlutterEngineGetCurrentTime)>(
          dlsym(handle, "FlutterEngineGetCurrentTime"));

  if (out_api->run == nullptr || out_api->shutdown == nullptr ||
      out_api->get_current_time == nullptr) {
    dlclose(handle);
    return false;
  }

  *out_handle = handle;
  return true;
}

}  // namespace intochat::drm

int main(int argc, char** argv) {
  static_assert(FLUTTER_ENGINE_VERSION == 1,
                "Unexpected Flutter embedder ABI version.");

  for (int i = 1; i < argc; ++i) {
    const std::string_view arg(argv[i]);
    if (arg == "--version" || arg == "--verify-abi") {
      std::printf(
          "intochat_drm_shell abi=%d renderer_cfg=%zu project_args=%zu\n",
          FLUTTER_ENGINE_VERSION, sizeof(FlutterRendererConfig),
          sizeof(FlutterProjectArgs));
      return EXIT_SUCCESS;
    }
  }

  // Probe udev availability to ensure clean linkage against bare-metal stack.
  udev* udev_ctx = udev_new();
  if (udev_ctx != nullptr) {
    udev_unref(udev_ctx);
  }

  xkb_context* xkb_ctx = xkb_context_new(XKB_CONTEXT_NO_FLAGS);
  if (xkb_ctx != nullptr) {
    xkb_context_unref(xkb_ctx);
  }

  std::fprintf(
      stderr,
      "intochat_drm_shell scaffold initialized (FLUTTER_ENGINE_VERSION=%d).\n",
      FLUTTER_ENGINE_VERSION);
  return EXIT_SUCCESS;
}
