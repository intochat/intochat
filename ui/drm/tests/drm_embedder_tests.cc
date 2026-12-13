#include <linux/input-event-codes.h>
#include <sys/stat.h>
#include <unistd.h>

#undef NDEBUG
#include <cassert>
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <fstream>
#include <string>
#include <vector>

#include "camera_pipewire_v4l2.h"
#include "drm_device_selector.h"
#include "drm_ergonomics.h"
#include "epoll_task_runner.h"
#include "flutter_drm_engine.h"
#include "flutter_hid_keymap.h"
#include "platform_and_hardware_channels.h"

#define DRM_CHECK(expr)                                                     \
  do {                                                                      \
    if (!(expr)) {                                                          \
      std::fprintf(stderr, "DRM_CHECK failed at %s:%d: %s\n", __FILE__,     \
                   __LINE__, #expr);                                        \
      std::abort();                                                         \
    }                                                                       \
  } while (0)

namespace {

using namespace intochat::drm;

void WriteTextFile(const std::string& path, const std::string& text) {
  std::ofstream out(path);
  DRM_CHECK(out.is_open());
  out << text;
}

void TestDrmDeviceSelectorAndD3ColdPreservation() {
  // 1. Hybrid Optimus laptop: card0 (Intel/AMD iGPU eDP-1 connected) + card1 (NVIDIA RTX DP-1 sleeping D3cold)
  std::vector<SysfsConnectorSample> hybrid = {
      {"card0", "eDP-1", true, false},
      {"card0", "HDMI-A-1", false, false},
      {"card1", "DP-1", true, true},  // suspended D3cold -> must NEVER win!
  };
  DRM_CHECK(DrmDeviceSelector::PickBestCardFromSysfsSamples(hybrid, /*lid_closed=*/false) == "card0");

  // 2. Docked laptop with lid closed + external DP-2 monitor active on card0: external monitor wins
  std::vector<SysfsConnectorSample> docked = {
      {"card0", "eDP-1", true, false},
      {"card1", "DP-2", true, false},  // MUX wired to active RTX DP-2 while awake
  };
  DRM_CHECK(DrmDeviceSelector::PickBestCardFromSysfsSamples(docked, /*lid_closed=*/true) == "card1");

  // 3. QEMU virtio-gpu (Virtual-1)
  std::vector<SysfsConnectorSample> qemu = {
      {"card0", "Virtual-1", true, false},
  };
  DRM_CHECK(DrmDeviceSelector::PickBestCardFromSysfsSamples(qemu, false) == "card0");

  // 4. Synthetic sysfs directory scan
  char tmp_tpl[] = "/tmp/intochat_drm_sysfs_XXXXXX";
  char* root_c = mkdtemp(tmp_tpl);
  DRM_CHECK(root_c != nullptr);
  std::string root(root_c);
  mkdir((root + "/card0").c_str(), 0700);
  mkdir((root + "/card0/device").c_str(), 0700);
  mkdir((root + "/card0/device/power").c_str(), 0700);
  WriteTextFile(root + "/card0/device/power/runtime_status", "active\n");
  mkdir((root + "/card0-eDP-1").c_str(), 0700);
  WriteTextFile(root + "/card0-eDP-1/status", "connected\n");

  mkdir((root + "/card1").c_str(), 0700);
  mkdir((root + "/card1/device").c_str(), 0700);
  mkdir((root + "/card1/device/power").c_str(), 0700);
  WriteTextFile(root + "/card1/device/power/runtime_status", "suspended\n");
  mkdir((root + "/card1-DP-1").c_str(), 0700);
  WriteTextFile(root + "/card1-DP-1/status", "disconnected\n");

  const auto scanned = DrmDeviceSelector::ScanSysfsConnectors(root);
  DRM_CHECK(scanned.size() == 2);
  DRM_CHECK(DrmDeviceSelector::PickBestCardFromSysfsSamples(scanned, false) == "card0");

  // 5. Highest refresh-rate mode selection at native resolution (2560x1600@120Hz > 60Hz)
  std::vector<CandidateMode> modes = {
      {1920, 1080, 144, false},
      {2560, 1600, 60, true},
      {2560, 1600, 120, false},
  };
  DRM_CHECK(DrmDeviceSelector::PickBestModeIndex(modes) == 2);
}

void TestEpollTaskRunnerOrderingAndDeadlines() {
  std::vector<uint64_t> executed_orders;
  EpollTaskRunner runner([&](FlutterTask t) { executed_orders.push_back(t.task); });
  DRM_CHECK(runner.Initialize());
  DRM_CHECK(runner.RunsOnCurrentThread());

  const uint64_t now = EpollTaskRunner::MonotonicNowNanos();
  runner.PostFlutterTask(FlutterTask{nullptr, 30}, now + 50'000'000ULL);
  runner.PostFlutterTask(FlutterTask{nullptr, 10}, now);
  runner.PostFlutterTask(FlutterTask{nullptr, 20}, now);

  DRM_CHECK(runner.DrainExpiredTasks(now) == 2);
  DRM_CHECK(executed_orders.size() == 2);
  DRM_CHECK(executed_orders[0] == 10);
  DRM_CHECK(executed_orders[1] == 20);

  DRM_CHECK(runner.DrainExpiredTasks(now + 60'000'000ULL) == 1);
  DRM_CHECK(executed_orders.size() == 3);
  DRM_CHECK(executed_orders[2] == 30);

  // First-frame readiness payload & pipe write (#922)
  int pipe_fds[2] = {-1, -1};
  DRM_CHECK(pipe(pipe_fds) == 0);
  DRM_CHECK(FlutterDrmEngine::EmitFirstFrameReadiness(pipe_fds[1], "", 123456789ULL));
  close(pipe_fds[1]);
  char buf[128] = {};
  const ssize_t n = read(pipe_fds[0], buf, sizeof(buf) - 1);
  close(pipe_fds[0]);
  DRM_CHECK(n > 0);
  DRM_CHECK(std::string(buf).find("READY=1\nFIRST_FRAME_NS=123456789\n") == 0);
}

void TestHidKeymapAndXkbShortcuts() {
  // Verify exact keys used in LiveDesktopShell: AltLeft, Backquote (`), Escape, K, Super+L
  DRM_CHECK(FlutterHidKeymap::EvdevToFlutterPhysicalKey(KEY_LEFTALT) == 0x000700e2ULL);
  DRM_CHECK(FlutterHidKeymap::EvdevToFlutterPhysicalKey(KEY_GRAVE) == 0x00070035ULL);
  DRM_CHECK(FlutterHidKeymap::EvdevToFlutterPhysicalKey(KEY_ESC) == 0x00070029ULL);
  DRM_CHECK(FlutterHidKeymap::EvdevToFlutterPhysicalKey(KEY_K) == 0x0007000eULL);

  LibinputDispatcher disp;
  DRM_CHECK(disp.InitializeXkbOnly("us"));
  const auto grave = disp.TranslateKeyWithXkb(KEY_GRAVE, true);
  DRM_CHECK(grave.logical_key == static_cast<uint64_t>('`'));
  DRM_CHECK(grave.utf8_text == "`");
  (void)disp.TranslateKeyWithXkb(KEY_GRAVE, false);

  // Super+L triggers HardwareHotkeyAction::kLockScreenSuperL
  (void)disp.TranslateKeyWithXkb(KEY_LEFTMETA, true);
  const auto lock_chord = disp.TranslateKeyWithXkb(KEY_L, true);
  DRM_CHECK(lock_chord.hotkey == HardwareHotkeyAction::kLockScreenSuperL);
}

void TestEdidDpiScalerRecoveryAndLidSuspend() {
  // 14" 2880x1800 OLED (~302mm x 189mm -> ~242 DPI -> 2.25x)
  const double oled14 = EdidDpiScaler::ComputeRecommendedPixelRatio(2880, 1800, 302, 189);
  DRM_CHECK(oled14 >= 2.0 && oled14 <= 2.25);

  // 16" 2560x1600 (~344mm x 215mm -> ~189 DPI -> 1.75x)
  DRM_CHECK(std::abs(EdidDpiScaler::ComputeRecommendedPixelRatio(2560, 1600, 344, 215) - 1.75) < 0.01);

  // 27" 3840x2160 (~597mm x 336mm -> ~163 DPI -> 1.5x)
  DRM_CHECK(std::abs(EdidDpiScaler::ComputeRecommendedPixelRatio(3840, 2160, 597, 336) - 1.5) < 0.01);

  // 24" 1920x1080 (~527mm x 296mm -> ~92 DPI -> 1.0x)
  DRM_CHECK(std::abs(EdidDpiScaler::ComputeRecommendedPixelRatio(1920, 1080, 527, 296) - 1.0) < 0.01);

  // QEMU virtio-gpu (0mm x 0mm) -> safe 1.0x (never NaN / <= 0!)
  DRM_CHECK(EdidDpiScaler::ComputeRecommendedPixelRatio(1920, 1080, 0, 0) == 1.0);

  // EGL_CONTEXT_LOST recovery state machine (#924)
  DrmMasterSession session(-1);
  DRM_CHECK(session.OnContextLost() == GpuRecoveryAction::kRecreateEglContext);
  DRM_CHECK(session.OnContextLost() == GpuRecoveryAction::kRecreateEglContext);
  DRM_CHECK(session.OnContextLost() == GpuRecoveryAction::kRecreateEglContext);
  DRM_CHECK(session.OnContextLost() == GpuRecoveryAction::kRenderDiagnosticBannerAndExit);
  session.OnFramePresentedHealthy();
  DRM_CHECK(session.consecutive_context_losses() == 0);

  // Lid & s2idle state machine (#926)
  DRM_CHECK(LidAndSuspendManager::EvaluateLidTransition(true, true, false) ==
         LidCloseAction::kMigrateToExternalDockedMonitor);
  DRM_CHECK(LidAndSuspendManager::EvaluateLidTransition(true, false, false) ==
         LidCloseAction::kLockBlankAndEnterS2IdleFreeze);
  DRM_CHECK(LidAndSuspendManager::EvaluateLidTransition(true, false, true) ==
         LidCloseAction::kEphemeralZeroizeAndPowerOff);

  char pwr_file[] = "/tmp/intochat_pwr_state_XXXXXX";
  const int pfd = mkstemp(pwr_file);
  DRM_CHECK(pfd >= 0);
  close(pfd);
  bool locked_before_sleep = false;
  DRM_CHECK(LidAndSuspendManager::EnterS2IdleFreeze(
      [&]() { locked_before_sleep = true; }, pwr_file, "/dev/null_nonexistent_wdt"));
  DRM_CHECK(locked_before_sleep);
  std::ifstream pwr_in(pwr_file);
  std::string written_state;
  std::getline(pwr_in, written_state);
  unlink(pwr_file);
  DRM_CHECK(written_state == "freeze");

  // Shader cache path confinement in Ephemeral vs Installed mode (#928)
  DRM_CHECK(FlutterDrmEngine::ResolveShaderCacheDirectory(true) ==
         "/run/intochat/shell/shaders");
  DRM_CHECK(FlutterDrmEngine::ResolveShaderCacheDirectory(false) ==
         "/var/lib/intochat/shell/shaders");
}

void TestClipboardTextInputJailedWpeAndHardwareChannel() {
  OsHardwareAndPlatformChannels ch;

  // 1. mlock()ed RAM clipboard round-trip & wipe on lock (#927)
  const std::string set_resp = ch.HandleJsonMethodCall(
      "flutter/platform",
      "{\"method\":\"Clipboard.setData\",\"args\":{\"text\":\"Sovereign Secret 🚀\"}}");
  DRM_CHECK(set_resp == "[null]");
  const std::string get_resp = ch.HandleJsonMethodCall(
      "flutter/platform", "{\"method\":\"Clipboard.getData\",\"args\":\"text/plain\"}");
  DRM_CHECK(get_resp.find("Sovereign Secret 🚀") != std::string::npos);

  // 2. UTF-8 multi-byte text editing (emoji + backspace + selection paste) (#927)
  (void)ch.HandleJsonMethodCall("flutter/textinput",
                                "{\"method\":\"TextInput.setClient\",\"args\":[1,{}]}");
  ch.text_input().SetState("Hello 🌍!", 7, 7);  // caret right after 4-byte 🌍 (cp index 7)
  ch.text_input().Backspace();
  DRM_CHECK(ch.text_input().text == "Hello !");
  ch.OnKeyCommittedToTextInput(KEY_V, /*ctrl_pressed=*/true, "");
  DRM_CHECK(ch.text_input().text.find("Sovereign Secret 🚀") != std::string::npos);

  // Session lock wipes mlock()ed clipboard immediately!
  ch.NotifySessionLocked();
  DRM_CHECK(ch.clipboard().GetText().empty());

  // 3. Backlight >= 5% minimum safety clamp (#934)
  DRM_CHECK(OsHardwareAndPlatformChannels::ClampBrightnessValue(0, 1000) == 50);
  DRM_CHECK(OsHardwareAndPlatformChannels::ClampBrightnessValue(-20, 255) == 13);
  DRM_CHECK(OsHardwareAndPlatformChannels::ClampBrightnessValue(100, 1000) == 1000);
  DRM_CHECK(ch.HandleJsonMethodCall(
             "intochat.os/hardware",
             "{\"method\":\"setBrightness\",\"args\":{\"percent\":0}}") == "[5]");

  // 4. Bluetooth Discoverable=false default privacy invariant (#937)
  (void)ch.HandleJsonMethodCall(
      "intochat.os/hardware",
      "{\"method\":\"setBluetoothPowered\",\"args\":{\"powered\":true}}");
  const std::string snap1 = ch.HandleJsonMethodCall(
      "intochat.os/hardware", "{\"method\":\"getHardwareSnapshot\"}");
  DRM_CHECK(snap1.find("\"bluetoothPowered\":true") != std::string::npos);
  DRM_CHECK(snap1.find("\"bluetoothDiscoverable\":false") != std::string::npos);

  // 5. Graceful Kernel power drain callback (#934)
  std::string drained_action;
  ch.SetKernelPowerDrainCallback([&](const std::string& act) {
    drained_action = act;
    return true;
  });
  DRM_CHECK(ch.HandleJsonMethodCall(
             "intochat.os/hardware",
             "{\"method\":\"requestPowerAction\",\"args\":{\"action\":\"poweroff\"}}") ==
         "[true]");
  DRM_CHECK(drained_action == "poweroff");

  // 6. Jailed WPE WebKit bwrap --unshare-net command verification (#938)
  const auto bwrap_cmd = DmaBufExternalTextureBridge::BuildJailedWpeWebViewCommand(
      "/usr/lib/intochat/wpe-worker", "/run/intochat/neurons.sock",
      "/artcraft/pixel-forge/index.html", 42);
  bool has_unshare_net = false;
  bool has_cap_drop_all = false;
  for (size_t i = 0; i < bwrap_cmd.size(); ++i) {
    if (bwrap_cmd[i] == "--unshare-net") has_unshare_net = true;
    if (bwrap_cmd[i] == "--cap-drop" && i + 1 < bwrap_cmd.size() &&
        bwrap_cmd[i + 1] == "ALL") {
      has_cap_drop_all = true;
    }
  }
  DRM_CHECK(has_unshare_net);
  DRM_CHECK(has_cap_drop_all);

  // 7. Owner-confirmed V4L2/PipeWire camera fd immediate close on stop (#989)
  int cam_fds[2] = {-1, -1};
  DRM_CHECK(pipe(cam_fds) == 0);
  close(cam_fds[1]);
  CameraPipeWireV4l2Session cam;
  DRM_CHECK(!cam.is_capture_active());
  DRM_CHECK(cam.StartOwnerConfirmedSession("/dev/video0", 77, 1280, 720, cam_fds[0]));
  DRM_CHECK(cam.is_capture_active());
  DRM_CHECK(cam.hardware_privacy_indicator_lit());
  const std::string stop_reply = cam.HandleCameraChannelCall("{\"method\":\"stopCamera\"}", nullptr);
  DRM_CHECK(stop_reply.find("\"fdClosed\":true") != std::string::npos);
  DRM_CHECK(!cam.is_capture_active());
  DRM_CHECK(cam.active_fd() == -1);
}

}  // namespace

int main() {
  TestDrmDeviceSelectorAndD3ColdPreservation();
  TestEpollTaskRunnerOrderingAndDeadlines();
  TestHidKeymapAndXkbShortcuts();
  TestEdidDpiScalerRecoveryAndLidSuspend();
  TestClipboardTextInputJailedWpeAndHardwareChannel();
  std::printf("ALL ui/drm C++20 bare-metal unit & security tests PASSED.\n");
  return EXIT_SUCCESS;
}
