#include "flutter_window.h"

#include <flutter/standard_method_codec.h>

#include <algorithm>
#include <optional>
#include <utility>

#include "flutter/generated_plugin_registrant.h"
#include "resource.h"

namespace {

constexpr char kHostShellChannelName[] = "intochat.os/host_shell";
constexpr UINT kTrayCallbackMessage = WM_APP + 1;
constexpr UINT kTrayIconId = 1001;

constexpr UINT_PTR kTrayCmdOpenChat = 2001;
constexpr UINT_PTR kTrayCmdStartVoice = 2002;
constexpr UINT_PTR kTrayCmdOpenConsole = 2003;
constexpr UINT_PTR kTrayCmdToggleOrb = 2004;
constexpr UINT_PTR kTrayCmdSettings = 2005;
constexpr UINT_PTR kTrayCmdQuit = 2006;

std::wstring Utf16FromUtf8(const std::string& utf8) {
  if (utf8.empty()) {
    return std::wstring();
  }
  int required = MultiByteToWideChar(CP_UTF8, 0, utf8.c_str(),
                                     static_cast<int>(utf8.size()), nullptr, 0);
  if (required <= 0) {
    return std::wstring();
  }
  std::wstring wide(static_cast<size_t>(required), L'\0');
  MultiByteToWideChar(CP_UTF8, 0, utf8.c_str(), static_cast<int>(utf8.size()),
                      wide.data(), required);
  return wide;
}

std::wstring QuoteArg(const std::wstring& arg) {
  std::wstring quoted = L"\"";
  for (wchar_t ch : arg) {
    if (ch == L'"') {
      quoted += L"\\\"";
    } else {
      quoted += ch;
    }
  }
  quoted += L"\"";
  return quoted;
}

std::wstring GetCurrentExecutablePath() {
  std::wstring buffer(MAX_PATH, L'\0');
  while (true) {
    DWORD written = GetModuleFileNameW(nullptr, buffer.data(),
                                       static_cast<DWORD>(buffer.size()));
    if (written == 0) {
      return std::wstring();
    }
    if (written < buffer.size() - 1) {
      buffer.resize(written);
      return buffer;
    }
    buffer.resize(buffer.size() * 2);
  }
}

bool IsProcessAlive(const PROCESS_INFORMATION& pi) {
  if (!pi.hProcess) {
    return false;
  }
  return WaitForSingleObject(pi.hProcess, 0) == WAIT_TIMEOUT;
}

void CloseProcessHandles(PROCESS_INFORMATION& pi) {
  if (pi.hThread) {
    CloseHandle(pi.hThread);
    pi.hThread = nullptr;
  }
  if (pi.hProcess) {
    CloseHandle(pi.hProcess);
    pi.hProcess = nullptr;
  }
  pi.dwProcessId = 0;
  pi.dwThreadId = 0;
}

struct EnumWindowMatch {
  DWORD pid = 0;
  HWND hwnd = nullptr;
};

BOOL CALLBACK EnumTopLevelForPid(HWND hwnd, LPARAM lparam) {
  auto* match = reinterpret_cast<EnumWindowMatch*>(lparam);
  DWORD window_pid = 0;
  GetWindowThreadProcessId(hwnd, &window_pid);
  if (window_pid == match->pid && GetWindow(hwnd, GW_OWNER) == nullptr) {
    match->hwnd = hwnd;
    return FALSE;
  }
  return TRUE;
}

std::optional<std::string> GetStringArg(
    const flutter::EncodableMap& map, const char* key) {
  auto it = map.find(flutter::EncodableValue(key));
  if (it == map.end()) {
    return std::nullopt;
  }
  if (const auto* val = std::get_if<std::string>(&it->second)) {
    return *val;
  }
  return std::nullopt;
}

std::optional<bool> GetBoolArg(
    const flutter::EncodableMap& map, const char* key) {
  auto it = map.find(flutter::EncodableValue(key));
  if (it == map.end()) {
    return std::nullopt;
  }
  if (const auto* val = std::get_if<bool>(&it->second)) {
    return *val;
  }
  return std::nullopt;
}

}  // namespace

FlutterWindow::FlutterWindow(const flutter::DartProject& project,
                             LaunchConfig config)
    : project_(project), config_(std::move(config)) {}

FlutterWindow::~FlutterWindow() {
  RemoveTrayIcon();
  TerminateChildProcesses();
}

bool FlutterWindow::OnCreate() {
  if (!Win32Window::OnCreate()) {
    return false;
  }

  RECT frame = GetClientArea();

  // The size here must match the window dimensions to avoid unnecessary surface
  // creation / destruction in the startup path.
  flutter_controller_ = std::make_unique<flutter::FlutterViewController>(
      frame.right - frame.left, frame.bottom - frame.top, project_);
  // Ensure that basic setup of the controller was successful.
  if (!flutter_controller_->engine() || !flutter_controller_->view()) {
    return false;
  }
  RegisterPlugins(flutter_controller_->engine());
  RegisterHostShellChannel();
  SetChildContent(flutter_controller_->view()->GetNativeWindow());

  if (!config_.is_orb && !config_.is_secondary) {
    InstallTrayIcon();
  }

  if (!config_.start_hidden) {
    flutter_controller_->engine()->SetNextFrameCallback([&]() {
      this->Show();
    });

    // Flutter can complete the first frame before the "show window" callback is
    // registered. The following call ensures a frame is pending to ensure the
    // window is shown. It is a no-op if the first frame hasn't completed yet.
    flutter_controller_->ForceRedraw();
    this->Show();
  } else {
    flutter_controller_->ForceRedraw();
  }

  return true;
}

void FlutterWindow::OnDestroy() {
  RemoveTrayIcon();
  TerminateChildProcesses();
  host_shell_channel_.reset();

  if (flutter_controller_) {
    flutter_controller_ = nullptr;
  }

  Win32Window::OnDestroy();
}

void FlutterWindow::RegisterHostShellChannel() {
  if (!flutter_controller_ || !flutter_controller_->engine()) {
    return;
  }

  host_shell_channel_ =
      std::make_unique<flutter::MethodChannel<flutter::EncodableValue>>(
          flutter_controller_->engine()->messenger(), kHostShellChannelName,
          &flutter::StandardMethodCodec::GetInstance());

  host_shell_channel_->SetMethodCallHandler(
      [this](const flutter::MethodCall<flutter::EncodableValue>& call,
             std::unique_ptr<flutter::MethodResult<flutter::EncodableValue>>
                 result) {
        HandleHostShellCall(call, std::move(result));
      });
}

void FlutterWindow::HandleHostShellCall(
    const flutter::MethodCall<flutter::EncodableValue>& call,
    std::unique_ptr<flutter::MethodResult<flutter::EncodableValue>> result) {
  const std::string& method = call.method_name();

  if (method == "openNativeWindow") {
    const auto* args = std::get_if<flutter::EncodableMap>(call.arguments());
    if (!args) {
      result->Error("INVALID_ARGS", "Expected map arguments.");
      return;
    }
    const auto app_id = GetStringArg(*args, "appId");
    const auto title = GetStringArg(*args, "title").value_or("IntoChat");
    const auto uri = GetStringArg(*args, "uri").value_or("");
    if (!app_id || app_id->empty()) {
      result->Error("INVALID_ARGS", "Missing required appId.");
      return;
    }
    result->Success(flutter::EncodableValue(
        OpenOrFocusNativeWindow(*app_id, title, uri)));
    return;
  }

  if (method == "focusMainWindow") {
    Focus();
    result->Success(flutter::EncodableValue(true));
    return;
  }

  if (method == "setCompanionOrbVisible") {
    const auto* args = std::get_if<flutter::EncodableMap>(call.arguments());
    if (!args) {
      result->Error("INVALID_ARGS", "Expected map arguments.");
      return;
    }
    const auto visible = GetBoolArg(*args, "visible");
    if (!visible.has_value()) {
      result->Error("INVALID_ARGS", "Missing required visible bool.");
      return;
    }
    result->Success(flutter::EncodableValue(SetCompanionOrbVisible(*visible)));
    return;
  }

  if (method == "updatePresenceState") {
    const auto* args = std::get_if<flutter::EncodableMap>(call.arguments());
    if (!args) {
      result->Error("INVALID_ARGS", "Expected map arguments.");
      return;
    }
    const auto state = GetStringArg(*args, "state").value_or("Ready");
    const bool recording = GetBoolArg(*args, "recording").value_or(false);
    std::wstring tip = recording
                           ? L"IntoChat \u2014 Recording active"
                           : (L"IntoChat \u2014 Ino: " + Utf16FromUtf8(state));
    UpdateTrayTooltip(tip);
    result->Success(flutter::EncodableValue(true));
    return;
  }

  if (method == "setWindowTitle") {
    const auto* args = std::get_if<flutter::EncodableMap>(call.arguments());
    if (!args) {
      result->Error("INVALID_ARGS", "Expected map arguments.");
      return;
    }
    const auto title = GetStringArg(*args, "title");
    if (!title) {
      result->Error("INVALID_ARGS", "Missing required title.");
      return;
    }
    SetTitle(Utf16FromUtf8(*title));
    result->Success(flutter::EncodableValue(true));
    return;
  }

  if (method == "startOrbDrag") {
    if (HWND hwnd = GetHandle()) {
      ReleaseCapture();
      SendMessage(hwnd, WM_NCLBUTTONDOWN, HTCAPTION, 0);
    }
    result->Success(flutter::EncodableValue(true));
    return;
  }

  result->NotImplemented();
}

void FlutterWindow::InstallTrayIcon() {
  if (tray_installed_ || !GetHandle()) {
    return;
  }

  ZeroMemory(&tray_icon_data_, sizeof(tray_icon_data_));
  tray_icon_data_.cbSize = sizeof(NOTIFYICONDATAW);
  tray_icon_data_.hWnd = GetHandle();
  tray_icon_data_.uID = kTrayIconId;
  tray_icon_data_.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
  tray_icon_data_.uCallbackMessage = kTrayCallbackMessage;
  tray_icon_data_.hIcon =
      LoadIcon(GetModuleHandle(nullptr), MAKEINTRESOURCE(IDI_APP_ICON));
  wcsncpy_s(tray_icon_data_.szTip, L"IntoChat \u2014 Ino: Ready", _TRUNCATE);

  tray_installed_ = Shell_NotifyIconW(NIM_ADD, &tray_icon_data_) == TRUE;
}

void FlutterWindow::RemoveTrayIcon() {
  if (!tray_installed_) {
    return;
  }
  Shell_NotifyIconW(NIM_DELETE, &tray_icon_data_);
  tray_installed_ = false;
}

void FlutterWindow::UpdateTrayTooltip(const std::wstring& tooltip) {
  if (!tray_installed_) {
    return;
  }
  wcsncpy_s(tray_icon_data_.szTip, tooltip.c_str(), _TRUNCATE);
  tray_icon_data_.uFlags = NIF_TIP;
  Shell_NotifyIconW(NIM_MODIFY, &tray_icon_data_);
}

void FlutterWindow::ShowTrayContextMenu() {
  HWND hwnd = GetHandle();
  if (!hwnd) {
    return;
  }

  HMENU menu = CreatePopupMenu();
  if (!menu) {
    return;
  }

  AppendMenuW(menu, MF_STRING, kTrayCmdOpenChat, L"Open Chat");
  AppendMenuW(menu, MF_STRING, kTrayCmdStartVoice, L"Start Voice / Record");
  AppendMenuW(menu, MF_STRING, kTrayCmdOpenConsole, L"Open Console (Ctrl+K)");
  AppendMenuW(menu, MF_STRING | (orb_visible_ ? MF_CHECKED : MF_UNCHECKED),
              kTrayCmdToggleOrb, L"Show Floating Ino Orb");
  AppendMenuW(menu, MF_STRING, kTrayCmdSettings, L"Settings");
  AppendMenuW(menu, MF_SEPARATOR, 0, nullptr);
  AppendMenuW(menu, MF_STRING, kTrayCmdQuit, L"Quit IntoChat");

  POINT cursor{};
  GetCursorPos(&cursor);
  SetForegroundWindow(hwnd);
  TrackPopupMenu(menu, TPM_RIGHTBUTTON | TPM_BOTTOMALIGN | TPM_LEFTALIGN,
                 cursor.x, cursor.y, 0, hwnd, nullptr);
  PostMessage(hwnd, WM_NULL, 0, 0);
  DestroyMenu(menu);
}

void FlutterWindow::SendHostCommand(const std::string& command) {
  if (!host_shell_channel_) {
    return;
  }
  flutter::EncodableMap payload;
  payload[flutter::EncodableValue("command")] = flutter::EncodableValue(command);
  host_shell_channel_->InvokeMethod(
      "onHostCommand",
      std::make_unique<flutter::EncodableValue>(std::move(payload)));
}

bool FlutterWindow::OpenOrFocusNativeWindow(const std::string& app_id,
                                            const std::string& title,
                                            const std::string& uri) {
  auto existing = spawned_windows_.find(app_id);
  if (existing != spawned_windows_.end()) {
    if (IsProcessAlive(existing->second)) {
      if (FocusProcessWindow(existing->second.dwProcessId)) {
        return true;
      }
    } else {
      CloseProcessHandles(existing->second);
      spawned_windows_.erase(existing);
    }
  }

  const std::wstring exe_path = GetCurrentExecutablePath();
  if (exe_path.empty()) {
    return false;
  }

  std::wstring cmd = QuoteArg(exe_path);
  cmd += L" --into-window-app=" + QuoteArg(Utf16FromUtf8(app_id));
  cmd += L" --into-window-title=" + QuoteArg(Utf16FromUtf8(title));
  if (!uri.empty()) {
    cmd += L" --into-window-uri=" + QuoteArg(Utf16FromUtf8(uri));
  }

  STARTUPINFOW si{};
  si.cb = sizeof(si);
  PROCESS_INFORMATION pi{};
  std::vector<wchar_t> mutable_cmd(cmd.begin(), cmd.end());
  mutable_cmd.push_back(L'\0');

  if (!CreateProcessW(exe_path.c_str(), mutable_cmd.data(), nullptr, nullptr,
                      FALSE, 0, nullptr, nullptr, &si, &pi)) {
    return false;
  }

  spawned_windows_[app_id] = pi;
  return true;
}

bool FlutterWindow::SetCompanionOrbVisible(bool visible) {
  if (visible) {
    if (IsProcessAlive(orb_process_)) {
      FocusProcessWindow(orb_process_.dwProcessId);
      orb_visible_ = true;
      return true;
    }
    CloseProcessHandles(orb_process_);

    const std::wstring exe_path = GetCurrentExecutablePath();
    if (exe_path.empty()) {
      return false;
    }

    std::wstring cmd = QuoteArg(exe_path) + L" --into-window-kind=orb";
    STARTUPINFOW si{};
    si.cb = sizeof(si);
    PROCESS_INFORMATION pi{};
    std::vector<wchar_t> mutable_cmd(cmd.begin(), cmd.end());
    mutable_cmd.push_back(L'\0');

    if (!CreateProcessW(exe_path.c_str(), mutable_cmd.data(), nullptr, nullptr,
                        FALSE, 0, nullptr, nullptr, &si, &pi)) {
      return false;
    }

    orb_process_ = pi;
    orb_visible_ = true;
    return true;
  }

  if (IsProcessAlive(orb_process_)) {
    TerminateProcess(orb_process_.hProcess, 0);
  }
  CloseProcessHandles(orb_process_);
  orb_visible_ = false;
  return true;
}

bool FlutterWindow::FocusProcessWindow(DWORD pid) {
  EnumWindowMatch match{pid, nullptr};
  EnumWindows(EnumTopLevelForPid, reinterpret_cast<LPARAM>(&match));
  if (!match.hwnd) {
    return false;
  }
  if (IsIconic(match.hwnd)) {
    ShowWindow(match.hwnd, SW_RESTORE);
  } else {
    ShowWindow(match.hwnd, SW_SHOW);
  }
  SetForegroundWindow(match.hwnd);
  return true;
}

void FlutterWindow::TerminateChildProcesses() {
  if (IsProcessAlive(orb_process_)) {
    TerminateProcess(orb_process_.hProcess, 0);
  }
  CloseProcessHandles(orb_process_);
  orb_visible_ = false;

  for (auto& kv : spawned_windows_) {
    if (IsProcessAlive(kv.second)) {
      TerminateProcess(kv.second.hProcess, 0);
    }
    CloseProcessHandles(kv.second);
  }
  spawned_windows_.clear();
}

LRESULT
FlutterWindow::MessageHandler(HWND hwnd, UINT const message,
                              WPARAM const wparam,
                              LPARAM const lparam) noexcept {
  // Give Flutter, including plugins, an opportunity to handle window messages.
  if (flutter_controller_) {
    std::optional<LRESULT> result =
        flutter_controller_->HandleTopLevelWindowProc(hwnd, message, wparam,
                                                      lparam);
    if (result) {
      return *result;
    }
  }

  switch (message) {
    case WM_FONTCHANGE:
      if (flutter_controller_ && flutter_controller_->engine()) {
        flutter_controller_->engine()->ReloadSystemFonts();
      }
      break;

    case kTrayCallbackMessage:
      if (lparam == WM_LBUTTONUP || lparam == WM_LBUTTONDBLCLK) {
        Focus();
        SendHostCommand("openChat");
        return 0;
      }
      if (lparam == WM_RBUTTONUP || lparam == WM_CONTEXTMENU) {
        ShowTrayContextMenu();
        return 0;
      }
      break;

    case WM_COMMAND:
      switch (LOWORD(wparam)) {
        case kTrayCmdOpenChat:
          Focus();
          SendHostCommand("openChat");
          return 0;
        case kTrayCmdStartVoice:
          Focus();
          SendHostCommand("startVoiceRecord");
          return 0;
        case kTrayCmdOpenConsole:
          Focus();
          SendHostCommand("openConsole");
          return 0;
        case kTrayCmdToggleOrb:
          SetCompanionOrbVisible(!orb_visible_);
          SendHostCommand("toggleCompanionOrb");
          return 0;
        case kTrayCmdSettings:
          Focus();
          SendHostCommand("openSettings");
          return 0;
        case kTrayCmdQuit:
          TerminateChildProcesses();
          RemoveTrayIcon();
          SetHideOnClose(false);
          SetQuitOnClose(true);
          DestroyWindow(hwnd);
          return 0;
      }
      break;
  }

  return Win32Window::MessageHandler(hwnd, message, wparam, lparam);
}
