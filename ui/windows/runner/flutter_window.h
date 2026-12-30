#ifndef RUNNER_FLUTTER_WINDOW_H_
#define RUNNER_FLUTTER_WINDOW_H_

#include <flutter/dart_project.h>
#include <flutter/encodable_value.h>
#include <flutter/flutter_view_controller.h>
#include <flutter/method_channel.h>
#include <shellapi.h>

#include <memory>
#include <optional>
#include <string>
#include <unordered_map>

#include "mic_capture.h"
#include "win32_window.h"

// A window that hosts a Flutter view, the intochat.os/host_shell MethodChannel,
// and (for the primary window) the native Win32 System Tray icon and menu.
class FlutterWindow : public Win32Window {
 public:
  struct LaunchConfig {
    bool is_orb = false;
    bool is_console = false;
    bool is_tray = false;
    bool is_secondary = false;
    bool is_secure = false;
    bool start_hidden = false;
    bool quit_on_close = false;
    uintptr_t parent_hwnd = 0;
    int width = 0;
    int height = 0;
    int min_width = 0;
    int min_height = 0;
    std::string placement;
    std::string app_id;
    std::string title = "IntoChat";
    std::string uri;
  };

  struct OrbTransitionPacket {
    int mode = 0;  // 0=ShowDirect, 1=StepOut, 2=FlyBack, 3=HideDirect
    int start_x = 0;
    int start_y = 0;
    int end_x = 0;
    int end_y = 0;
    int duration_ms = 320;
    char mascot[64] = {};
    char status_label[128] = {};
  };

  // Creates a new FlutterWindow hosting a Flutter view running |project|.
  explicit FlutterWindow(const flutter::DartProject& project,
                         LaunchConfig config = LaunchConfig{});
  virtual ~FlutterWindow();

 protected:
  // Win32Window:
  bool OnCreate() override;
  void OnDestroy() override;
  LRESULT MessageHandler(HWND window, UINT const message, WPARAM const wparam,
                         LPARAM const lparam) noexcept override;

 private:
  void RegisterHostShellChannel();
  void HandleHostShellCall(
      const flutter::MethodCall<flutter::EncodableValue>& call,
      std::unique_ptr<flutter::MethodResult<flutter::EncodableValue>> result);

  void InstallTrayIcon();
  void RemoveTrayIcon();
  HICON LoadTrayIconForDpi(UINT dpi);
  void ReloadTrayIconForDpi(UINT dpi);
  void UpdateTrayTooltip(const std::wstring& tooltip);
  void ShowTrayContextMenu();
  void SendHostCommand(const std::string& command);

  bool RegisterConsoleHotkey(UINT modifiers, UINT vk, const std::string& label);
  void RegisterDefaultConsoleHotkey();
  void UnregisterConsoleHotkey();
  void SnapOrbToScreenEdge();
  void SaveOrbPosition(int x, int y);
  bool ForwardToOrbWindow(const std::string& payload);
  bool ForwardCommandToMainWindow(const std::string& command);
  std::wstring BuildParentHwndArg();
  std::wstring BuildForwardedLaunchArgs();

  bool SummonConsoleWindow();
  void HideConsoleWindow();
  bool SetStartAtLogin(bool enabled);
  bool GetStartAtLogin() const;

  bool OpenOrFocusNativeWindow(const std::string& app_id,
                               const std::string& title,
                               const std::string& uri,
                               bool is_secure = false,
                               int width = 0,
                               int height = 0,
                               int min_width = 0,
                               int min_height = 0,
                               const std::string& placement = "");
  void ApplyPerAppWindowIcon();
  bool FocusNativeWindow(const std::string& app_id);
  bool CloseNativeWindow(const std::string& app_id);
  void PersistWindowGeometry();
  bool PrewarmCompanionOrb(const std::string& mascot);
  bool SetCompanionOrbVisible(bool visible);
  bool SendOrbTransition(const OrbTransitionPacket& packet);
  void StartOrbAnimation(const OrbTransitionPacket& packet);
  void StepOrbAnimation();
  void ReleaseOrbTimerPeriod();
  void PushOrbStateToDart(const std::string& persona,
                          const std::string& state,
                          const std::string& tool_label);
  bool FocusProcessWindow(DWORD pid);
  void TerminateChildProcesses();

  // The project to run.
  flutter::DartProject project_;
  LaunchConfig config_;

  // The Flutter instance hosted by this window.
  std::unique_ptr<flutter::FlutterViewController> flutter_controller_;

  // Native host shell MethodChannel (`intochat.os/host_shell`).
  std::unique_ptr<flutter::MethodChannel<flutter::EncodableValue>>
      host_shell_channel_;

  // Win32 System Tray state (primary window only).
  bool tray_installed_ = false;
  NOTIFYICONDATAW tray_icon_data_{};
  HICON tray_hicon_ = nullptr;
  UINT taskbar_created_msg_ = 0;
  bool orb_visible_ = false;
  bool hotkey_registered_ = false;
  bool update_ready_ = false;
  bool is_dirty_ = false;
  std::string active_hotkey_label_ = "Ctrl+/";
  std::string active_mascot_ = "Ino";
  HICON custom_big_icon_ = nullptr;
  HICON custom_small_icon_ = nullptr;

  // Tracked child processes (secondary native windows, floating orb, console).
  std::unordered_map<std::string, PROCESS_INFORMATION> spawned_windows_;
  PROCESS_INFORMATION orb_process_{};
  PROCESS_INFORMATION console_process_{};
  MicCapture mic_capture_;

  // Queued transition when orb process is still warming up (main window).
  std::optional<OrbTransitionPacket> pending_orb_transition_;
  int pending_orb_retries_ = 0;

  // Active 100 Hz parabolic hop glide state (orb window).
  bool orb_anim_active_ = false;
  OrbTransitionPacket orb_anim_packet_{};
  LARGE_INTEGER orb_anim_qpc_freq_{};
  LARGE_INTEGER orb_anim_qpc_start_{};
  bool orb_timer_period_active_ = false;
  double orb_anim_arc_px_ = 0.0;
  std::string orb_settle_mascot_ = "ino";
  std::string orb_settle_label_;
};

#endif  // RUNNER_FLUTTER_WINDOW_H_
