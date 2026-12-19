#include <cstdio>
#include <cstdlib>
#include <string_view>

#include "flutter_drm_engine.h"

int main(int argc, char** argv) {
  static_assert(FLUTTER_ENGINE_VERSION == 1,
                "Unexpected Flutter embedder ABI version.");

  intochat::drm::SovereignShellConfig config;
  if (const char* uds = std::getenv("INTOCHAT_KERNEL_UDS")) {
    config.kernel_uds_path = uds;
  }
  if (const char* mode = std::getenv("INTOCHAT_BOOT_MODE")) {
    config.is_ephemeral_mode = (std::string_view(mode) == "ephemeral");
  }

  for (int i = 1; i < argc; ++i) {
    const std::string_view arg(argv[i]);
    if (arg == "--version" || arg == "--verify-abi") {
      std::printf(
          "intochat_drm_shell abi=%d renderer_cfg=%zu project_args=%zu\n",
          FLUTTER_ENGINE_VERSION, sizeof(FlutterRendererConfig),
          sizeof(FlutterProjectArgs));
      return EXIT_SUCCESS;
    }
    if (arg == "--ephemeral") {
      config.is_ephemeral_mode = true;
    } else if (arg == "--engine" && i + 1 < argc) {
      config.engine_library_path = argv[++i];
    } else if (arg == "--assets" && i + 1 < argc) {
      config.assets_path = argv[++i];
    } else if (arg == "--icu" && i + 1 < argc) {
      config.icu_data_path = argv[++i];
    } else if (arg == "--aot" && i + 1 < argc) {
      config.app_aot_elf_path = argv[++i];
    } else if (arg == "--uds" && i + 1 < argc) {
      config.kernel_uds_path = argv[++i];
    }
  }

  intochat::drm::FlutterDrmEngine engine;
  return engine.RunEventLoop(config);
}
