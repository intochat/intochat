#include "flutter_window.h"

#include <commdlg.h>
#include <mmsystem.h>
#include <flutter/standard_method_codec.h>

#include <algorithm>
#include <cctype>
#include <cmath>
#include <fstream>
#include <optional>
#include <utility>

#include "flutter/generated_plugin_registrant.h"
#include "resource.h"
#include "utils.h"
#include "window_geometry_persistence.h"

namespace {

constexpr char kHostShellChannelName[] = "intochat.os/host_shell";
constexpr UINT kTrayCallbackMessage = WM_APP + 1;
constexpr UINT kConsoleSummonMessage = WM_APP + 2;
constexpr UINT kTrayIconId = 1001;
constexpr wchar_t kRunRegSubKey[] =
    L"Software\\Microsoft\\Windows\\CurrentVersion\\Run";
constexpr wchar_t kRunRegValueName[] = L"IntoChatOS";

constexpr UINT_PTR kTrayCmdOpenChat = 2001;
constexpr UINT_PTR kTrayCmdStartVoice = 2002;
constexpr UINT_PTR kTrayCmdOpenConsole = 2003;
constexpr UINT_PTR kTrayCmdToggleOrb = 2004;
constexpr UINT_PTR kTrayCmdSettings = 2005;
constexpr UINT_PTR kTrayCmdQuit = 2006;
constexpr UINT_PTR kTrayCmdSwitchMascot = 2007;
constexpr UINT_PTR kTrayCmdUpdateReady = 2008;

constexpr int kHotkeyConsoleId = 3001;
constexpr UINT_PTR kOrbAnimTimerId = 4001;
constexpr UINT_PTR kOrbPendingTimerId = 4002;
constexpr UINT_PTR kOrbSettleTimerId = 4003;
constexpr ULONG_PTR kCopyDataCompanionState = 0x49434F52;  // 'ICOR'
constexpr ULONG_PTR kCopyDataHostCommand = 0x49434843;     // 'ICHC'
constexpr ULONG_PTR kCopyDataOrbTransition = 0x49434F54;   // 'ICOT'

double EvaluateQuinticEaseOut(double t) {
  if (t <= 0.0) return 0.0;
  if (t >= 1.0) return 1.0;
  const double inv = 1.0 - t;
  return 1.0 - (inv * inv * inv * inv * inv);
}

std::optional<double> GetDoubleArg(
    const flutter::EncodableMap& map, const char* key) {
  auto it = map.find(flutter::EncodableValue(key));
  if (it == map.end()) {
    return std::nullopt;
  }
  if (const auto* val = std::get_if<double>(&it->second)) {
    return *val;
  }
  if (const auto* val = std::get_if<int32_t>(&it->second)) {
    return static_cast<double>(*val);
  }
  if (const auto* val = std::get_if<int64_t>(&it->second)) {
    return static_cast<double>(*val);
  }
  return std::nullopt;
}

#ifndef WDA_NONE
#define WDA_NONE 0x00000000
#endif
#ifndef WDA_EXCLUDEFROMCAPTURE
#define WDA_EXCLUDEFROMCAPTURE 0x00000011
#endif

UINT ParseVirtualKey(const std::string& key) {
  std::string lower = key;
  std::transform(lower.begin(), lower.end(), lower.begin(),
                 [](unsigned char c) { return static_cast<char>(std::tolower(c)); });
  if (lower == "/" || lower == "slash") return VK_OEM_2;
  if (lower == "space") return VK_SPACE;
  if (lower == "escape" || lower == "esc") return VK_ESCAPE;
  if (lower == "tab") return VK_TAB;
  if (lower == "enter" || lower == "return") return VK_RETURN;
  if (lower.size() == 1) {
    char ch = lower[0];
    if (ch >= 'a' && ch <= 'z') {
      return static_cast<UINT>('A' + (ch - 'a'));
    }
    if (ch >= '0' && ch <= '9') {
      return static_cast<UINT>(ch);
    }
  }
  return VK_SPACE;
}

bool ParseHotkeyCombo(const std::string& combo, UINT& modifiers, UINT& vk) {
  modifiers = MOD_NOREPEAT;
  vk = VK_SPACE;
  if (combo.empty()) {
    return false;
  }
  size_t start = 0;
  std::string last_token;
  int key_token_count = 0;
  while (start <= combo.size()) {
    size_t plus = combo.find('+', start);
    std::string token = (plus == std::string::npos)
                            ? combo.substr(start)
                            : combo.substr(start, plus - start);
    std::string lower = token;
    std::transform(lower.begin(), lower.end(), lower.begin(),
                   [](unsigned char c) { return static_cast<char>(std::tolower(c)); });
    if (lower == "alt" || lower == "option") {
      modifiers |= MOD_ALT;
    } else if (lower == "ctrl" || lower == "control") {
      modifiers |= MOD_CONTROL;
    } else if (lower == "shift") {
      modifiers |= MOD_SHIFT;
    } else if (lower == "win" || lower == "meta" || lower == "cmd" ||
               lower == "super") {
      modifiers |= MOD_WIN;
    } else if (!lower.empty()) {
      last_token = lower;
      key_token_count++;
    }
    if (plus == std::string::npos) {
      break;
    }
    start = plus + 1;
  }
  if (last_token.empty() || key_token_count != 1 || modifiers == MOD_NOREPEAT) {
    return false;
  }
  vk = ParseVirtualKey(last_token);
  return true;
}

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

std::optional<int> GetIntArg(
    const flutter::EncodableMap& map, const char* key) {
  auto it = map.find(flutter::EncodableValue(key));
  if (it == map.end()) {
    return std::nullopt;
  }
  if (const auto* val = std::get_if<int32_t>(&it->second)) {
    return static_cast<int>(*val);
  }
  if (const auto* val = std::get_if<int64_t>(&it->second)) {
    return static_cast<int>(*val);
  }
  if (const auto* val = std::get_if<double>(&it->second)) {
    return static_cast<int>(std::lround(*val));
  }
  return std::nullopt;
}

}  // namespace

FlutterWindow::FlutterWindow(const flutter::DartProject& project,
                             LaunchConfig config)
    : project_(project), config_(std::move(config)) {}

FlutterWindow::~FlutterWindow() {
  UnregisterConsoleHotkey();
  RemoveTrayIcon();
  TerminateChildProcesses();
}

bool FlutterWindow::OnCreate() {
  if (!Win32Window::OnCreate()) {
    return false;
  }

  if (config_.parent_hwnd == 0) {
    SetPropW(GetHandle(), L"IntoChatMainRoot", reinterpret_cast<HANDLE>(1));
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

  if (config_.is_secure) {
    SetWindowDisplayAffinity(GetHandle(), WDA_EXCLUDEFROMCAPTURE);
  }
  ApplyPerAppWindowIcon();

  if (!config_.is_orb && !config_.is_console && !config_.is_secondary) {
    taskbar_created_msg_ = RegisterWindowMessageW(L"TaskbarCreated");
    InstallTrayIcon();
    RegisterDefaultConsoleHotkey();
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

  PersistWindowGeometry();

  return true;
}

void FlutterWindow::OnDestroy() {
  ReleaseOrbTimerPeriod();
  RemovePropW(GetHandle(), L"IntoChatMainRoot");
  RemovePropW(GetHandle(), L"IntoChatWindowDirty");
  PersistWindowGeometry();
  UnregisterConsoleHotkey();
  RemoveTrayIcon();
  TerminateChildProcesses();
  if (custom_big_icon_) {
    DestroyIcon(custom_big_icon_);
    custom_big_icon_ = nullptr;
  }
  if (custom_small_icon_) {
    DestroyIcon(custom_small_icon_);
    custom_small_icon_ = nullptr;
  }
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
    const bool secure = GetBoolArg(*args, "secure").value_or(false) ||
                        (app_id && *app_id == "vault-prompt");
    const int width = GetIntArg(*args, "width").value_or(0);
    const int height = GetIntArg(*args, "height").value_or(0);
    const int min_width = GetIntArg(*args, "minWidth").value_or(0);
    const int min_height = GetIntArg(*args, "minHeight").value_or(0);
    const auto placement = GetStringArg(*args, "placement").value_or("");
    if (!app_id || app_id->empty()) {
      result->Error("INVALID_ARGS", "Missing required appId.");
      return;
    }
    result->Success(flutter::EncodableValue(OpenOrFocusNativeWindow(
        *app_id, title, uri, secure, width, height, min_width, min_height,
        placement)));
    return;
  }

  if (method == "setWindowSecure") {
    const auto* args = std::get_if<flutter::EncodableMap>(call.arguments());
    const bool enabled = args ? GetBoolArg(*args, "enabled").value_or(true) : true;
    const BOOL ok = SetWindowDisplayAffinity(
        GetHandle(), enabled ? WDA_EXCLUDEFROMCAPTURE : WDA_NONE);
    result->Success(flutter::EncodableValue(ok == TRUE));
    return;
  }

  if (method == "getHotkeyLabel") {
    result->Success(flutter::EncodableValue(active_hotkey_label_));
    return;
  }

  if (method == "pickFiles") {
    const auto* args = std::get_if<flutter::EncodableMap>(call.arguments());
    const auto filter_name = args ? GetStringArg(*args, "filterName") : std::nullopt;
    const auto filter_spec = args ? GetStringArg(*args, "filterSpec") : std::nullopt;
    const bool allow_multiple = args ? GetBoolArg(*args, "allowMultiple").value_or(true) : true;

    std::wstring filter_buf;
    if (filter_name && !filter_name->empty() && filter_spec && !filter_spec->empty()) {
      filter_buf += Utf16FromUtf8(*filter_name);
      filter_buf.push_back(L'\0');
      filter_buf += Utf16FromUtf8(*filter_spec);
      filter_buf.push_back(L'\0');
    }
    filter_buf += L"All Files";
    filter_buf.push_back(L'\0');
    filter_buf += L"*.*";
    filter_buf.push_back(L'\0');
    filter_buf.push_back(L'\0');

    std::vector<wchar_t> file_buf(32768, L'\0');
    OPENFILENAMEW ofn{};
    ofn.lStructSize = sizeof(ofn);
    ofn.hwndOwner = GetHandle();
    ofn.lpstrFilter = filter_buf.c_str();
    ofn.nFilterIndex = 1;
    ofn.lpstrFile = file_buf.data();
    ofn.nMaxFile = static_cast<DWORD>(file_buf.size());
    ofn.Flags = OFN_EXPLORER | OFN_FILEMUSTEXIST | OFN_PATHMUSTEXIST | OFN_NOCHANGEDIR |
                (allow_multiple ? OFN_ALLOWMULTISELECT : 0);
    flutter::EncodableList paths;
    if (GetOpenFileNameW(&ofn)) {
      const wchar_t* p = file_buf.data();
      std::wstring first(p);
      p += first.size() + 1;
      if (*p == L'\0') {
        paths.push_back(flutter::EncodableValue(Utf8FromUtf16(first.c_str())));
      } else {
        while (*p != L'\0') {
          std::wstring name(p);
          std::wstring full = first + L"\\" + name;
          paths.push_back(flutter::EncodableValue(Utf8FromUtf16(full.c_str())));
          p += name.size() + 1;
        }
      }
    }
    result->Success(flutter::EncodableValue(paths));
    return;
  }

  if (method == "pickSaveFile") {
    const auto* args = std::get_if<flutter::EncodableMap>(call.arguments());
    const auto suggested_name = args ? GetStringArg(*args, "suggestedName").value_or("") : "";
    const auto default_ext = args ? GetStringArg(*args, "defaultExt").value_or("") : "";
    const auto filter_name = args ? GetStringArg(*args, "filterName").value_or("") : "";
    const auto filter_spec = args ? GetStringArg(*args, "filterSpec").value_or("") : "";

    std::wstring filter_buf;
    if (!filter_name.empty() && !filter_spec.empty()) {
      filter_buf += Utf16FromUtf8(filter_name);
      filter_buf.push_back(L'\0');
      filter_buf += Utf16FromUtf8(filter_spec);
      filter_buf.push_back(L'\0');
    }
    filter_buf += L"All Files";
    filter_buf.push_back(L'\0');
    filter_buf += L"*.*";
    filter_buf.push_back(L'\0');
    filter_buf.push_back(L'\0');

    std::vector<wchar_t> file_buf(4096, L'\0');
    if (!suggested_name.empty()) {
      const std::wstring wide_name = Utf16FromUtf8(suggested_name);
      const size_t copy_len = std::min(wide_name.size(), file_buf.size() - 1);
      std::copy_n(wide_name.begin(), copy_len, file_buf.begin());
    }

    const std::wstring wide_ext = Utf16FromUtf8(default_ext);
    OPENFILENAMEW ofn{};
    ofn.lStructSize = sizeof(ofn);
    ofn.hwndOwner = GetHandle();
    ofn.lpstrFilter = filter_buf.c_str();
    ofn.nFilterIndex = 1;
    ofn.lpstrFile = file_buf.data();
    ofn.nMaxFile = static_cast<DWORD>(file_buf.size());
    ofn.lpstrDefExt = wide_ext.empty() ? nullptr : wide_ext.c_str();
    ofn.Flags = OFN_EXPLORER | OFN_OVERWRITEPROMPT | OFN_PATHMUSTEXIST | OFN_NOCHANGEDIR;

    if (GetSaveFileNameW(&ofn)) {
      result->Success(flutter::EncodableValue(Utf8FromUtf16(file_buf.data())));
    } else {
      result->Success(flutter::EncodableValue(""));
    }
    return;
  }

  if (method == "startMicCapture") {
    result->Success(flutter::EncodableValue(mic_capture_.Start()));
    return;
  }

  if (method == "stopMicCapture") {
    result->Success(flutter::EncodableValue(mic_capture_.StopAsWavBase64()));
    return;
  }

  if (method == "openExternalUrl") {
    const auto* args = std::get_if<flutter::EncodableMap>(call.arguments());
    const auto url = args ? GetStringArg(*args, "url") : std::nullopt;
    if (!url || url->size() <= 8 ||
        _strnicmp(url->c_str(), "https://", 8) != 0 || (*url)[8] == '/') {
      result->Success(flutter::EncodableValue(false));
      return;
    }
    const auto wide_url = Utf16FromUtf8(*url);
    auto rc = reinterpret_cast<intptr_t>(
        ShellExecuteW(nullptr, L"open", wide_url.c_str(), nullptr, nullptr, SW_SHOWNORMAL));
    result->Success(flutter::EncodableValue(rc > 32));
    return;
  }

  if (method == "focusNativeWindow") {
    const auto* args = std::get_if<flutter::EncodableMap>(call.arguments());
    if (!args) {
      result->Error("INVALID_ARGS", "Expected map arguments.");
      return;
    }
    const auto app_id = GetStringArg(*args, "appId");
    if (!app_id || app_id->empty()) {
      result->Error("INVALID_ARGS", "Missing required appId.");
      return;
    }
    result->Success(flutter::EncodableValue(FocusNativeWindow(*app_id)));
    return;
  }

  if (method == "closeNativeWindow") {
    const auto* args = std::get_if<flutter::EncodableMap>(call.arguments());
    if (!args) {
      result->Error("INVALID_ARGS", "Expected map arguments.");
      return;
    }
    const auto app_id = GetStringArg(*args, "appId");
    if (!app_id || app_id->empty()) {
      result->Error("INVALID_ARGS", "Missing required appId.");
      return;
    }
    result->Success(flutter::EncodableValue(CloseNativeWindow(*app_id)));
    return;
  }

  if (method == "focusMainWindow") {
    if (config_.is_orb || config_.is_console || config_.is_secondary) {
      result->Success(flutter::EncodableValue(
          ForwardCommandToMainWindow("focusMainWindow")));
    } else {
      Focus();
      result->Success(flutter::EncodableValue(true));
    }
    return;
  }

  if (method == "openChat" || method == "startVoiceRecord" ||
      method == "openSettings") {
    if (config_.is_orb || config_.is_console || config_.is_secondary) {
      result->Success(
          flutter::EncodableValue(ForwardCommandToMainWindow(method)));
    } else {
      if (method == "openChat" || method == "openSettings") {
        Focus();
      }
      SendHostCommand(method);
      result->Success(flutter::EncodableValue(true));
    }
    return;
  }

  if (method == "sendHostCommand") {
    const auto* args = std::get_if<flutter::EncodableMap>(call.arguments());
    const auto cmd = args ? GetStringArg(*args, "command") : std::nullopt;
    if (!cmd || cmd->empty()) {
      result->Error("INVALID_ARGS", "Missing required command.");
      return;
    }
    if (config_.is_orb || config_.is_console || config_.is_secondary) {
      result->Success(
          flutter::EncodableValue(ForwardCommandToMainWindow(*cmd)));
    } else {
      if (*cmd == "openChat" || *cmd == "openSettings") {
        Focus();
      }
      SendHostCommand(*cmd);
      result->Success(flutter::EncodableValue(true));
    }
    return;
  }

  if (method == "prewarmCompanionOrb") {
    const auto* args = std::get_if<flutter::EncodableMap>(call.arguments());
    const auto mascot = args ? GetStringArg(*args, "mascot").value_or(active_mascot_) : active_mascot_;
    result->Success(flutter::EncodableValue(PrewarmCompanionOrb(mascot)));
    return;
  }

  if (method == "transitionCompanionOrb") {
    const auto* args = std::get_if<flutter::EncodableMap>(call.arguments());
    if (!args) {
      result->Error("INVALID_ARGS", "Expected map arguments.");
      return;
    }
    const bool docked_external = GetBoolArg(*args, "dockedExternal").value_or(true);
    const auto mascot = GetStringArg(*args, "mascot").value_or(active_mascot_);
    const bool reduced_motion = GetBoolArg(*args, "reducedMotion").value_or(false);
    const auto status_label = GetStringArg(*args, "statusLabel").value_or("");
    const auto anchor_x = GetDoubleArg(*args, "anchorLogicalX");
    const auto anchor_y = GetDoubleArg(*args, "anchorLogicalY");

    active_mascot_ = mascot;
    orb_visible_ = docked_external;

    HWND main_hwnd = GetHandle();
    const double scale = main_hwnd ? (static_cast<double>(GetDpiForWindow(main_hwnd)) / 96.0) : 1.0;
    const int orb_phys_w = static_cast<int>(std::lround(148.0 * scale));
    const int orb_phys_h = static_cast<int>(std::lround(164.0 * scale));
    const int gap = static_cast<int>(std::lround(16.0 * scale));
    const int edge_margin = static_cast<int>(std::lround(12.0 * scale));

    RECT win_rect{};
    if (main_hwnd) {
      GetWindowRect(main_hwnd, &win_rect);
    }
    RECT work_area{0, 0, GetSystemMetrics(SM_CXSCREEN), GetSystemMetrics(SM_CYSCREEN)};
    if (main_hwnd) {
      HMONITOR monitor = MonitorFromWindow(main_hwnd, MONITOR_DEFAULTTONEAREST);
      MONITORINFO mi{};
      mi.cbSize = sizeof(mi);
      if (GetMonitorInfoW(monitor, &mi)) {
        work_area = mi.rcWork;
      }
    }

    POINT anchor_pt{(win_rect.left + win_rect.right) / 2,
                    win_rect.top + static_cast<int>(std::lround(160.0 * scale))};
    if (main_hwnd && anchor_x.has_value() && anchor_y.has_value()) {
      POINT client_pt{static_cast<LONG>(std::lround(*anchor_x * scale)),
                      static_cast<LONG>(std::lround(*anchor_y * scale))};
      if (ClientToScreen(main_hwnd, &client_pt)) {
        anchor_pt = client_pt;
      }
    }

    const int mascot_center_y = static_cast<int>(std::lround(67.0 * scale));
    const int start_x = anchor_pt.x - orb_phys_w / 2;
    const int start_y = anchor_pt.y - mascot_center_y;

    // Option A: right outside the IntoChat window's right edge, clamped to work area.
    int dock_x = win_rect.right + gap;
    int dock_y = std::clamp(
        start_y,
        static_cast<int>(work_area.top + edge_margin),
        std::max(static_cast<int>(work_area.top + edge_margin),
                 static_cast<int>(work_area.bottom - orb_phys_h - edge_margin)));
    if (dock_x + orb_phys_w > work_area.right - edge_margin) {
      const int left_x = win_rect.left - orb_phys_w - gap;
      if (left_x >= work_area.left + edge_margin) {
        dock_x = left_x;
      } else {
        dock_x = std::max(static_cast<int>(work_area.left + edge_margin),
                          static_cast<int>(work_area.right - orb_phys_w - static_cast<int>(std::lround(24.0 * scale))));
        dock_y = std::max(static_cast<int>(work_area.top + edge_margin),
                          static_cast<int>(work_area.bottom - orb_phys_h - static_cast<int>(std::lround(24.0 * scale))));
      }
    }

    OrbTransitionPacket packet{};
    packet.mode = docked_external ? 1 : 2;
    packet.start_x = start_x;
    packet.start_y = start_y;
    packet.end_x = docked_external ? dock_x : start_x;
    packet.end_y = docked_external ? dock_y : start_y;
    packet.duration_ms = reduced_motion ? 0 : (docked_external ? 480 : 420);
    strncpy_s(packet.mascot, mascot.c_str(), _TRUNCATE);
    strncpy_s(packet.status_label, status_label.c_str(), _TRUNCATE);

    if (docked_external) {
      PrewarmCompanionOrb(mascot);
    }
    const bool sent = SendOrbTransition(packet);
    if (!sent && docked_external && main_hwnd) {
      pending_orb_transition_ = packet;
      pending_orb_retries_ = 0;
      SetTimer(main_hwnd, kOrbPendingTimerId, 30, nullptr);
    } else if (!sent && !docked_external) {
      SendHostCommand("companionOrbDocked");
    }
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

  if (method == "setWindowDirty") {
    const auto* args = std::get_if<flutter::EncodableMap>(call.arguments());
    const bool dirty = args ? GetBoolArg(*args, "dirty").value_or(false) : false;
    is_dirty_ = dirty;
    if (HWND hwnd = GetHandle()) {
      SetPropW(hwnd, L"IntoChatWindowDirty",
               reinterpret_cast<HANDLE>(static_cast<uintptr_t>(dirty ? 1 : 0)));
    }
    result->Success(flutter::EncodableValue(true));
    return;
  }

  if (method == "startOrbDrag") {
    if (HWND hwnd = GetHandle()) {
      ReleaseCapture();
      PostMessage(hwnd, WM_NCLBUTTONDOWN, HTCAPTION, 0);
    }
    result->Success(flutter::EncodableValue(true));
    return;
  }

  if (method == "setOrbWindowSize") {
    const auto* args = std::get_if<flutter::EncodableMap>(call.arguments());
    HWND hwnd = GetHandle();
    if (args && hwnd && config_.is_orb) {
      const int logical_w = GetIntArg(*args, "width").value_or(148);
      const int logical_h = GetIntArg(*args, "height").value_or(164);
      const double scale = static_cast<double>(GetDpiForWindow(hwnd)) / 96.0;
      const int phys_w = static_cast<int>(std::lround(logical_w * scale));
      const int phys_h = static_cast<int>(std::lround(logical_h * scale));
      RECT rect{};
      if (GetWindowRect(hwnd, &rect)) {
        const int cur_cx = (rect.left + rect.right) / 2;
        int new_x = cur_cx - phys_w / 2;
        int new_y = rect.bottom - phys_h;
        HMONITOR monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        MONITORINFO mi{};
        mi.cbSize = sizeof(mi);
        if (GetMonitorInfoW(monitor, &mi)) {
          new_x = std::clamp(new_x, static_cast<int>(mi.rcWork.left + 8),
                             static_cast<int>(mi.rcWork.right - phys_w - 8));
          new_y = std::clamp(new_y, static_cast<int>(mi.rcWork.top + 8),
                             static_cast<int>(mi.rcWork.bottom - phys_h - 8));
        }
        SetWindowPos(hwnd, HWND_TOPMOST, new_x, new_y, phys_w, phys_h,
                     SWP_SHOWWINDOW);
        SetForegroundWindow(hwnd);
      }
    }
    result->Success(flutter::EncodableValue(true));
    return;
  }

  if (method == "snapOrbToEdge") {
    // Free-floating placement: do not magnetically yank the mascot to the
    // left/right screen edge when the user drops it.
    result->Success(flutter::EncodableValue(true));
    return;
  }

  if (method == "setGlobalHotkey") {
    const auto* args = std::get_if<flutter::EncodableMap>(call.arguments());
    if (!args) {
      result->Error("INVALID_ARGS", "Expected map arguments.");
      return;
    }
    const auto combo = GetStringArg(*args, "hotkey")
                           .value_or(GetStringArg(*args, "combo").value_or(""));
    UINT mods = 0;
    UINT vk = 0;
    if (!ParseHotkeyCombo(combo, mods, vk)) {
      result->Error("INVALID_ARGS", "Invalid hotkey combination.");
      return;
    }
    const bool ok = RegisterConsoleHotkey(mods, vk, combo);
    result->Success(flutter::EncodableValue(ok));
    return;
  }

  if (method == "pushCompanionState") {
    const auto* args = std::get_if<flutter::EncodableMap>(call.arguments());
    if (!args) {
      result->Error("INVALID_ARGS", "Expected map arguments.");
      return;
    }
    const auto persona = GetStringArg(*args, "persona").value_or(active_mascot_);
    const auto state = GetStringArg(*args, "state").value_or("idle");
    const auto tool = GetStringArg(*args, "activeToolLabel").value_or("");
    const std::string payload = persona + "|" + state + "|" + tool;
    result->Success(flutter::EncodableValue(ForwardToOrbWindow(payload)));
    return;
  }

  if (method == "setMascot") {
    const auto* args = std::get_if<flutter::EncodableMap>(call.arguments());
    if (!args) {
      result->Error("INVALID_ARGS", "Expected map arguments.");
      return;
    }
    const auto mascot = GetStringArg(*args, "mascot").value_or("Ino");
    active_mascot_ = mascot;
    UpdateTrayTooltip(L"IntoChat \u2014 " + Utf16FromUtf8(active_mascot_) +
                      L": Ready");
    ForwardToOrbWindow(active_mascot_ + "|idle|");
    result->Success(flutter::EncodableValue(true));
    return;
  }

  if (method == "setUpdateReady") {
    const auto* args = std::get_if<flutter::EncodableMap>(call.arguments());
    if (args) {
      update_ready_ = GetBoolArg(*args, "ready").value_or(false);
    }
    result->Success(flutter::EncodableValue(true));
    return;
  }

  if (method == "hideConsoleWindow") {
    HideConsoleWindow();
    result->Success(flutter::EncodableValue(true));
    return;
  }

  if (method == "setStartAtLogin") {
    const auto* args = std::get_if<flutter::EncodableMap>(call.arguments());
    if (!args) {
      result->Error("INVALID_ARGS", "Expected map arguments.");
      return;
    }
    const auto enabled = GetBoolArg(*args, "enabled");
    if (!enabled.has_value()) {
      result->Error("INVALID_ARGS", "Missing required enabled bool.");
      return;
    }
    result->Success(flutter::EncodableValue(SetStartAtLogin(*enabled)));
    return;
  }

  if (method == "getStartAtLogin") {
    result->Success(flutter::EncodableValue(GetStartAtLogin()));
    return;
  }

  result->NotImplemented();
}

HICON FlutterWindow::LoadTrayIconForDpi(UINT dpi) {
  int cx = dpi > 0 ? GetSystemMetricsForDpi(SM_CXSMICON, dpi)
                   : GetSystemMetrics(SM_CXSMICON);
  int cy = dpi > 0 ? GetSystemMetricsForDpi(SM_CYSMICON, dpi)
                   : GetSystemMetrics(SM_CYSMICON);
  HICON icon = static_cast<HICON>(LoadImageW(
      GetModuleHandle(nullptr), MAKEINTRESOURCEW(IDI_APP_ICON), IMAGE_ICON, cx,
      cy, LR_DEFAULTCOLOR));
  if (!icon) {
    icon = LoadIcon(GetModuleHandle(nullptr), MAKEINTRESOURCE(IDI_APP_ICON));
  }
  return icon;
}

void FlutterWindow::ReloadTrayIconForDpi(UINT dpi) {
  if (!tray_installed_ || !GetHandle()) {
    return;
  }
  HICON next_icon = LoadTrayIconForDpi(dpi);
  if (!next_icon) {
    return;
  }
  HICON old_icon = tray_hicon_;
  tray_hicon_ = next_icon;
  tray_icon_data_.hIcon = tray_hicon_;
  tray_icon_data_.uFlags = NIF_ICON;
  Shell_NotifyIconW(NIM_MODIFY, &tray_icon_data_);
  if (old_icon) {
    DestroyIcon(old_icon);
  }
}

void FlutterWindow::InstallTrayIcon() {
  if (tray_installed_ || !GetHandle()) {
    return;
  }

  if (tray_hicon_) {
    DestroyIcon(tray_hicon_);
    tray_hicon_ = nullptr;
  }

  UINT dpi = GetDpiForWindow(GetHandle());
  tray_hicon_ = LoadTrayIconForDpi(dpi);

  ZeroMemory(&tray_icon_data_, sizeof(tray_icon_data_));
  tray_icon_data_.cbSize = sizeof(NOTIFYICONDATAW);
  tray_icon_data_.hWnd = GetHandle();
  tray_icon_data_.uID = kTrayIconId;
  tray_icon_data_.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP;
  tray_icon_data_.uCallbackMessage = kTrayCallbackMessage;
  tray_icon_data_.hIcon = tray_hicon_;
  wcsncpy_s(tray_icon_data_.szTip, L"IntoChat \u2014 Ino: Ready", _TRUNCATE);

  tray_installed_ = Shell_NotifyIconW(NIM_ADD, &tray_icon_data_) == TRUE;
  if (tray_installed_) {
    tray_icon_data_.uVersion = NOTIFYICON_VERSION_4;
    Shell_NotifyIconW(NIM_SETVERSION, &tray_icon_data_);
  }
}

void FlutterWindow::RemoveTrayIcon() {
  if (tray_installed_) {
    Shell_NotifyIconW(NIM_DELETE, &tray_icon_data_);
    tray_installed_ = false;
  }
  if (tray_hicon_) {
    DestroyIcon(tray_hicon_);
    tray_hicon_ = nullptr;
  }
}

void FlutterWindow::UpdateTrayTooltip(const std::wstring& tooltip) {
  if (!tray_installed_) {
    return;
  }
  wcsncpy_s(tray_icon_data_.szTip, tooltip.c_str(), _TRUNCATE);
  tray_icon_data_.uFlags = NIF_TIP | NIF_SHOWTIP;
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

  const std::wstring console_label =
      L"Command Center (" + Utf16FromUtf8(active_hotkey_label_) + L")";
  AppendMenuW(menu, MF_STRING, kTrayCmdOpenChat, L"Open Chat");
  AppendMenuW(menu, MF_STRING, kTrayCmdStartVoice, L"Start Voice / Record");
  AppendMenuW(menu, MF_STRING, kTrayCmdOpenConsole, console_label.c_str());
  AppendMenuW(menu, MF_STRING | (orb_visible_ ? MF_CHECKED : MF_UNCHECKED),
              kTrayCmdToggleOrb, L"Show Floating Companion");
  AppendMenuW(menu, MF_STRING, kTrayCmdSwitchMascot, L"Switch Mascot");
  if (update_ready_) {
    AppendMenuW(menu, MF_STRING, kTrayCmdUpdateReady,
                L"Update Ready \u00B7 Restart");
  }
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

bool FlutterWindow::RegisterConsoleHotkey(UINT modifiers, UINT vk,
                                          const std::string& label) {
  HWND hwnd = GetHandle();
  if (!hwnd) {
    return false;
  }
  UnregisterConsoleHotkey();
  if (RegisterHotKey(hwnd, kHotkeyConsoleId, modifiers, vk) == TRUE) {
    hotkey_registered_ = true;
    active_hotkey_label_ = label;
    return true;
  }
  return false;
}

void FlutterWindow::RegisterDefaultConsoleHotkey() {
  UnregisterConsoleHotkey();
  if (RegisterConsoleHotkey(MOD_CONTROL | MOD_NOREPEAT, VK_OEM_2, "Ctrl+/")) {
    return;
  }
  if (RegisterConsoleHotkey(MOD_CONTROL | MOD_SHIFT | MOD_NOREPEAT, VK_SPACE,
                            "Ctrl+Shift+Space")) {
    return;
  }
  RegisterConsoleHotkey(MOD_ALT | MOD_SHIFT | MOD_NOREPEAT, VK_SPACE,
                        "Alt+Shift+Space");
}

void FlutterWindow::UnregisterConsoleHotkey() {
  if (!hotkey_registered_) {
    return;
  }
  if (HWND hwnd = GetHandle()) {
    UnregisterHotKey(hwnd, kHotkeyConsoleId);
  }
  hotkey_registered_ = false;
}

void FlutterWindow::ApplyPerAppWindowIcon() {
  HWND hwnd = GetHandle();
  if (!hwnd) {
    return;
  }
  std::string slug = "chat";
  if (config_.is_console) {
    slug = "console";
  } else if (config_.is_orb) {
    slug = "companion";
  } else if (config_.is_secondary && !config_.app_id.empty()) {
    slug = config_.app_id;
    std::transform(slug.begin(), slug.end(), slug.begin(),
                   [](unsigned char c) { return static_cast<char>(std::tolower(c)); });
    if (slug.rfind("app.", 0) == 0) slug = slug.substr(4);
    if (slug.rfind("artcraft.", 0) == 0) slug = slug.substr(9);
  }
  const std::wstring exe_path = GetCurrentExecutablePath();
  const size_t sep = exe_path.find_last_of(L"\\/");
  if (sep == std::wstring::npos) {
    return;
  }
  const std::wstring ico_path =
      exe_path.substr(0, sep + 1) + L"data\\flutter_assets\\assets\\icons\\win\\" +
      Utf16FromUtf8(slug) + L".ico";
  HICON big_icon = reinterpret_cast<HICON>(LoadImageW(
      nullptr, ico_path.c_str(), IMAGE_ICON, GetSystemMetrics(SM_CXICON),
      GetSystemMetrics(SM_CYICON), LR_LOADFROMFILE));
  HICON small_icon = reinterpret_cast<HICON>(LoadImageW(
      nullptr, ico_path.c_str(), IMAGE_ICON, GetSystemMetrics(SM_CXSMICON),
      GetSystemMetrics(SM_CYSMICON), LR_LOADFROMFILE));
  if (big_icon) {
    if (custom_big_icon_) DestroyIcon(custom_big_icon_);
    custom_big_icon_ = big_icon;
    SendMessageW(hwnd, WM_SETICON, ICON_BIG, reinterpret_cast<LPARAM>(big_icon));
  }
  if (small_icon) {
    if (custom_small_icon_) DestroyIcon(custom_small_icon_);
    custom_small_icon_ = small_icon;
    SendMessageW(hwnd, WM_SETICON, ICON_SMALL, reinterpret_cast<LPARAM>(small_icon));
  }
}

void FlutterWindow::SnapOrbToScreenEdge() {
  HWND hwnd = GetHandle();
  if (!hwnd) {
    return;
  }
  RECT rect{};
  if (!GetWindowRect(hwnd, &rect)) {
    return;
  }
  HMONITOR monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
  MONITORINFO mi{};
  mi.cbSize = sizeof(mi);
  if (!GetMonitorInfoW(monitor, &mi)) {
    return;
  }
  const RECT& work = mi.rcWork;
  const int width = rect.right - rect.left;
  const int height = rect.bottom - rect.top;
  constexpr int kMargin = 16;

  const int dist_left = std::abs(rect.left - work.left);
  const int dist_right = std::abs(work.right - rect.right);
  const int snapped_x =
      (dist_left <= dist_right) ? (work.left + kMargin) : (work.right - width - kMargin);
  const int clamped_y =
      std::clamp(static_cast<int>(rect.top),
                 static_cast<int>(work.top + kMargin),
                 static_cast<int>(work.bottom - height - kMargin));

  SetWindowPos(hwnd, HWND_TOPMOST, snapped_x, clamped_y, 0, 0,
               SWP_NOSIZE | SWP_NOACTIVATE);
  SaveOrbPosition(snapped_x, clamped_y);
}

void FlutterWindow::SaveOrbPosition(int x, int y) {
  wchar_t local_app_data[MAX_PATH]{};
  DWORD len = GetEnvironmentVariableW(L"LOCALAPPDATA", local_app_data, MAX_PATH);
  if (len == 0 || len >= MAX_PATH) {
    return;
  }
  const std::wstring dir = std::wstring(local_app_data, len) + L"\\IntoChatOS";
  CreateDirectoryW(dir.c_str(), nullptr);
  const std::wstring path = dir + L"\\orb_pos.json";
  std::ofstream out(path, std::ios::trunc);
  if (out.is_open()) {
    out << "{\"x\":" << x << ",\"y\":" << y << "}";
  }
}

bool FlutterWindow::SummonConsoleWindow() {
  if (IsProcessAlive(console_process_)) {
    EnumWindowMatch match{console_process_.dwProcessId, nullptr};
    EnumWindows(EnumTopLevelForPid, reinterpret_cast<LPARAM>(&match));
    if (match.hwnd) {
      AllowSetForegroundWindow(console_process_.dwProcessId);
      PostMessageW(match.hwnd, kConsoleSummonMessage, 0, 0);
      return true;
    }
  }
  CloseProcessHandles(console_process_);

  const std::wstring exe_path = GetCurrentExecutablePath();
  if (exe_path.empty()) {
    return false;
  }

  std::wstring cmd =
      QuoteArg(exe_path) + L" --into-window-kind=console" + BuildForwardedLaunchArgs();
  STARTUPINFOW si{};
  si.cb = sizeof(si);
  PROCESS_INFORMATION pi{};
  std::vector<wchar_t> mutable_cmd(cmd.begin(), cmd.end());
  mutable_cmd.push_back(L'\0');

  if (!CreateProcessW(exe_path.c_str(), mutable_cmd.data(), nullptr, nullptr,
                      FALSE, 0, nullptr, nullptr, &si, &pi)) {
    return false;
  }

  console_process_ = pi;
  return true;
}

void FlutterWindow::HideConsoleWindow() {
  if (config_.is_console) {
    Hide();
    return;
  }
  if (IsProcessAlive(console_process_)) {
    EnumWindowMatch match{console_process_.dwProcessId, nullptr};
    EnumWindows(EnumTopLevelForPid, reinterpret_cast<LPARAM>(&match));
    if (match.hwnd) {
      ShowWindow(match.hwnd, SW_HIDE);
    }
  }
}

bool FlutterWindow::SetStartAtLogin(bool enabled) {
  HKEY key = nullptr;
  LSTATUS status = RegCreateKeyExW(HKEY_CURRENT_USER, kRunRegSubKey, 0, nullptr,
                                   REG_OPTION_NON_VOLATILE, KEY_SET_VALUE,
                                   nullptr, &key, nullptr);
  if (status != ERROR_SUCCESS || !key) {
    return false;
  }

  bool ok = false;
  if (enabled) {
    const std::wstring exe_path = GetCurrentExecutablePath();
    if (!exe_path.empty()) {
      const std::wstring value = QuoteArg(exe_path) + L" --background";
      const DWORD bytes =
          static_cast<DWORD>((value.size() + 1) * sizeof(wchar_t));
      ok = RegSetValueExW(key, kRunRegValueName, 0, REG_SZ,
                          reinterpret_cast<const BYTE*>(value.c_str()),
                          bytes) == ERROR_SUCCESS;
    }
  } else {
    LSTATUS del = RegDeleteValueW(key, kRunRegValueName);
    ok = (del == ERROR_SUCCESS || del == ERROR_FILE_NOT_FOUND);
  }

  RegCloseKey(key);
  return ok;
}

bool FlutterWindow::GetStartAtLogin() const {
  DWORD size = 0;
  LSTATUS status = RegGetValueW(HKEY_CURRENT_USER, kRunRegSubKey,
                                kRunRegValueName, RRF_RT_REG_SZ, nullptr,
                                nullptr, &size);
  return status == ERROR_SUCCESS && size > sizeof(wchar_t);
}

bool FlutterWindow::ForwardToOrbWindow(const std::string& payload) {
  if (!IsProcessAlive(orb_process_)) {
    return false;
  }
  EnumWindowMatch match{orb_process_.dwProcessId, nullptr};
  EnumWindows(EnumTopLevelForPid, reinterpret_cast<LPARAM>(&match));
  if (!match.hwnd) {
    return false;
  }
  COPYDATASTRUCT cds{};
  cds.dwData = kCopyDataCompanionState;
  cds.cbData = static_cast<DWORD>(payload.size());
  cds.lpData = const_cast<char*>(payload.data());
  SendMessageW(match.hwnd, WM_COPYDATA, reinterpret_cast<WPARAM>(GetHandle()),
               reinterpret_cast<LPARAM>(&cds));
  return true;
}

std::wstring FlutterWindow::BuildParentHwndArg() {
  HWND root = GetHandle();
  if (config_.parent_hwnd != 0) {
    HWND candidate = reinterpret_cast<HWND>(config_.parent_hwnd);
    if (IsWindow(candidate)) {
      root = candidate;
    }
  }
  if (!root) {
    return L"";
  }
  return L" --into-parent-hwnd=" +
         std::to_wstring(reinterpret_cast<uintptr_t>(root));
}

std::wstring FlutterWindow::BuildForwardedLaunchArgs() {
  std::wstring args = BuildParentHwndArg();
  int argc = 0;
  wchar_t** argv = ::CommandLineToArgvW(::GetCommandLineW(), &argc);
  if (argv != nullptr) {
    for (int i = 1; i < argc; ++i) {
      std::wstring arg(argv[i]);
      if (arg.rfind(L"--presence-token=", 0) == 0) {
        args += L" " + QuoteArg(arg);
      } else if (arg == L"--presence-token" && i + 1 < argc) {
        args += L" --presence-token=" + QuoteArg(std::wstring(argv[++i]));
      }
    }
    ::LocalFree(argv);
  }
  return args;
}

bool FlutterWindow::ForwardCommandToMainWindow(const std::string& command) {
  HWND target = nullptr;
  if (config_.parent_hwnd != 0) {
    HWND candidate = reinterpret_cast<HWND>(config_.parent_hwnd);
    if (IsWindow(candidate) && candidate != GetHandle()) {
      target = candidate;
    }
  }
  if (!target) {
    struct FindMainRootContext {
      HWND self;
      HWND found;
    } ctx{GetHandle(), nullptr};
    EnumWindows(
        [](HWND hwnd, LPARAM lparam) -> BOOL {
          auto* c = reinterpret_cast<FindMainRootContext*>(lparam);
          if (hwnd != c->self &&
              GetPropW(hwnd, L"IntoChatMainRoot") != nullptr) {
            c->found = hwnd;
            return FALSE;
          }
          return TRUE;
        },
        reinterpret_cast<LPARAM>(&ctx));
    target = ctx.found;
  }
  if (!target || target == GetHandle()) {
    return false;
  }
  DWORD target_pid = 0;
  GetWindowThreadProcessId(target, &target_pid);
  if (target_pid != 0) {
    AllowSetForegroundWindow(target_pid);
  }
  COPYDATASTRUCT cds{};
  cds.dwData = kCopyDataHostCommand;
  cds.cbData = static_cast<DWORD>(command.size());
  cds.lpData = const_cast<char*>(command.data());
  SendMessageW(target, WM_COPYDATA, reinterpret_cast<WPARAM>(GetHandle()),
               reinterpret_cast<LPARAM>(&cds));
  return true;
}

bool FlutterWindow::OpenOrFocusNativeWindow(const std::string& app_id,
                                            const std::string& title,
                                            const std::string& uri,
                                            bool is_secure,
                                            int width,
                                            int height,
                                            int min_width,
                                            int min_height,
                                            const std::string& placement) {
  std::string window_key = app_id;
  if (!uri.empty()) {
    std::string norm_uri = uri;
    std::transform(norm_uri.begin(), norm_uri.end(), norm_uri.begin(),
                   [](unsigned char c) {
                     return c == '\\' ? '/' : static_cast<char>(std::tolower(c));
                   });
    window_key += ":" + norm_uri;
  }

  auto existing = spawned_windows_.find(window_key);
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
  if (is_secure) {
    cmd += L" --into-window-kind=secure";
  }
  if (width > 0) {
    cmd += L" --into-window-w=" + std::to_wstring(width);
  }
  if (height > 0) {
    cmd += L" --into-window-h=" + std::to_wstring(height);
  }
  if (min_width > 0) {
    cmd += L" --into-window-min-w=" + std::to_wstring(min_width);
  }
  if (min_height > 0) {
    cmd += L" --into-window-min-h=" + std::to_wstring(min_height);
  }
  if (!placement.empty()) {
    cmd += L" --into-window-place=" + QuoteArg(Utf16FromUtf8(placement));
  }
  if (!uri.empty()) {
    cmd += L" --into-window-uri=" + QuoteArg(Utf16FromUtf8(uri));
  }
  cmd += BuildForwardedLaunchArgs();

  STARTUPINFOW si{};
  si.cb = sizeof(si);
  PROCESS_INFORMATION pi{};
  std::vector<wchar_t> mutable_cmd(cmd.begin(), cmd.end());
  mutable_cmd.push_back(L'\0');

  if (!CreateProcessW(exe_path.c_str(), mutable_cmd.data(), nullptr, nullptr,
                      FALSE, 0, nullptr, nullptr, &si, &pi)) {
    return false;
  }

  spawned_windows_[window_key] = pi;
  return true;
}

bool FlutterWindow::FocusNativeWindow(const std::string& app_id) {
  auto existing = spawned_windows_.find(app_id);
  if (existing == spawned_windows_.end()) {
    return false;
  }
  if (!IsProcessAlive(existing->second)) {
    CloseProcessHandles(existing->second);
    spawned_windows_.erase(existing);
    return false;
  }
  return FocusProcessWindow(existing->second.dwProcessId);
}

bool FlutterWindow::CloseNativeWindow(const std::string& app_id) {
  auto existing = spawned_windows_.find(app_id);
  if (existing == spawned_windows_.end()) {
    return false;
  }
  if (IsProcessAlive(existing->second)) {
    EnumWindowMatch match{existing->second.dwProcessId, nullptr};
    EnumWindows(EnumTopLevelForPid, reinterpret_cast<LPARAM>(&match));
    if (match.hwnd) {
      PostMessageW(match.hwnd, WM_CLOSE, 0, 0);
    } else {
      TerminateProcess(existing->second.hProcess, 0);
    }
  }
  CloseProcessHandles(existing->second);
  spawned_windows_.erase(existing);
  return true;
}

void FlutterWindow::PersistWindowGeometry() {
  if (config_.is_orb || config_.is_console || config_.is_tray) {
    return;
  }
  const std::string app_key =
      (config_.is_secondary && !config_.app_id.empty()) ? config_.app_id
                                                        : "main";
  window_geometry::SaveWindowGeometry(app_key, GetHandle());
}

bool FlutterWindow::PrewarmCompanionOrb(const std::string& mascot) {
  if (!mascot.empty()) {
    active_mascot_ = mascot;
  }
  if (IsProcessAlive(orb_process_)) {
    return true;
  }
  CloseProcessHandles(orb_process_);

  const std::wstring exe_path = GetCurrentExecutablePath();
  if (exe_path.empty()) {
    return false;
  }

  std::wstring cmd = QuoteArg(exe_path) +
                     L" --into-window-kind=orb --background" +
                     BuildForwardedLaunchArgs();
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
  return true;
}

bool FlutterWindow::SendOrbTransition(const OrbTransitionPacket& packet) {
  if (!IsProcessAlive(orb_process_)) {
    return false;
  }
  EnumWindowMatch match{orb_process_.dwProcessId, nullptr};
  EnumWindows(EnumTopLevelForPid, reinterpret_cast<LPARAM>(&match));
  if (!match.hwnd) {
    return false;
  }
  COPYDATASTRUCT cds{};
  cds.dwData = kCopyDataOrbTransition;
  cds.cbData = static_cast<DWORD>(sizeof(OrbTransitionPacket));
  cds.lpData = const_cast<OrbTransitionPacket*>(&packet);
  SendMessageW(match.hwnd, WM_COPYDATA, reinterpret_cast<WPARAM>(GetHandle()),
               reinterpret_cast<LPARAM>(&cds));
  return true;
}

void FlutterWindow::PushOrbStateToDart(const std::string& persona,
                                       const std::string& state,
                                       const std::string& tool_label) {
  if (!host_shell_channel_) {
    return;
  }
  flutter::EncodableMap payload;
  payload[flutter::EncodableValue("persona")] = flutter::EncodableValue(persona);
  payload[flutter::EncodableValue("state")] = flutter::EncodableValue(state);
  payload[flutter::EncodableValue("activeToolLabel")] =
      flutter::EncodableValue(tool_label);
  host_shell_channel_->InvokeMethod(
      "onCompanionState",
      std::make_unique<flutter::EncodableValue>(std::move(payload)));
}

void FlutterWindow::ReleaseOrbTimerPeriod() {
  if (orb_timer_period_active_) {
    timeEndPeriod(1);
    orb_timer_period_active_ = false;
  }
}

void FlutterWindow::StartOrbAnimation(const OrbTransitionPacket& packet) {
  HWND hwnd = GetHandle();
  if (!hwnd || !config_.is_orb) {
    return;
  }
  KillTimer(hwnd, kOrbAnimTimerId);
  KillTimer(hwnd, kOrbSettleTimerId);
  orb_anim_active_ = false;
  ReleaseOrbTimerPeriod();

  const std::string mascot =
      packet.mascot[0] != '\0' ? std::string(packet.mascot) : active_mascot_;
  const std::string label(packet.status_label);

  if (packet.mode == 3) {
    ShowWindow(hwnd, SW_HIDE);
    return;
  }

  if (packet.mode == 0) {
    PushOrbStateToDart(mascot, "idle", label);
    ShowWindow(hwnd, SW_SHOWNOACTIVATE);
    return;
  }

  if (packet.mode == 2 && !IsWindowVisible(hwnd)) {
    // Never un-hide a hidden orb for FlyBack!
    ForwardCommandToMainWindow("companionOrbDocked");
    return;
  }

  orb_anim_packet_ = packet;
  if (packet.mode == 2) {
    RECT cur{};
    if (GetWindowRect(hwnd, &cur)) {
      orb_anim_packet_.start_x = cur.left;
      orb_anim_packet_.start_y = cur.top;
    }
    PushOrbStateToDart(mascot, "land", "");
  } else {
    PushOrbStateToDart(mascot, "takeoff", label);
    SetWindowPos(hwnd, HWND_TOPMOST, orb_anim_packet_.start_x,
                 orb_anim_packet_.start_y, 0, 0,
                 SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
  }

  if (orb_anim_packet_.duration_ms <= 0) {
    if (orb_anim_packet_.mode == 1) {
      SetWindowPos(hwnd, HWND_TOPMOST, orb_anim_packet_.end_x,
                   orb_anim_packet_.end_y, 0, 0,
                   SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
      SaveOrbPosition(orb_anim_packet_.end_x, orb_anim_packet_.end_y);
      PushOrbStateToDart(mascot, "idle", label);
    } else {
      ShowWindow(hwnd, SW_HIDE);
      ForwardCommandToMainWindow("companionOrbDocked");
    }
    return;
  }

  const double scale = static_cast<double>(GetDpiForWindow(hwnd)) / 96.0;
  orb_anim_arc_px_ = 16.0 * (scale > 0.0 ? scale : 1.0);
  QueryPerformanceFrequency(&orb_anim_qpc_freq_);
  QueryPerformanceCounter(&orb_anim_qpc_start_);
  if (timeBeginPeriod(1) == TIMERR_NOERROR) {
    orb_timer_period_active_ = true;
  }

  orb_anim_active_ = true;
  orb_settle_mascot_ = mascot;
  orb_settle_label_ = label;
  SetTimer(hwnd, kOrbAnimTimerId, 10, nullptr);
}

void FlutterWindow::StepOrbAnimation() {
  HWND hwnd = GetHandle();
  if (!hwnd || !orb_anim_active_) {
    return;
  }
  LARGE_INTEGER now{};
  QueryPerformanceCounter(&now);
  const double elapsed_ms = orb_anim_qpc_freq_.QuadPart > 0
      ? (static_cast<double>(now.QuadPart - orb_anim_qpc_start_.QuadPart) * 1000.0) /
            static_cast<double>(orb_anim_qpc_freq_.QuadPart)
      : static_cast<double>(orb_anim_packet_.duration_ms);
  const double duration = static_cast<double>(std::max(1, orb_anim_packet_.duration_ms));
  const double t = std::clamp(elapsed_ms / duration, 0.0, 1.0);
  const double eased = EvaluateQuinticEaseOut(t);
  const double arc_y = -std::sin(3.14159265358979323846 * t) * orb_anim_arc_px_;

  const int cur_x = static_cast<int>(std::lround(
      orb_anim_packet_.start_x +
      (orb_anim_packet_.end_x - orb_anim_packet_.start_x) * eased));
  const int cur_y = static_cast<int>(std::lround(
      orb_anim_packet_.start_y +
      (orb_anim_packet_.end_y - orb_anim_packet_.start_y) * eased + arc_y));

  SetWindowPos(hwnd, HWND_TOPMOST, cur_x, cur_y, 0, 0,
               SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);

  if (t >= 1.0) {
    KillTimer(hwnd, kOrbAnimTimerId);
    orb_anim_active_ = false;
    ReleaseOrbTimerPeriod();
    if (orb_anim_packet_.mode == 1) {
      SaveOrbPosition(orb_anim_packet_.end_x, orb_anim_packet_.end_y);
      PushOrbStateToDart(orb_settle_mascot_, "happy", orb_settle_label_);
      SetTimer(hwnd, kOrbSettleTimerId, 650, nullptr);
    } else {
      ShowWindow(hwnd, SW_HIDE);
      ForwardCommandToMainWindow("companionOrbDocked");
    }
  }
}

bool FlutterWindow::SetCompanionOrbVisible(bool visible) {
  if (visible) {
    orb_visible_ = true;
    OrbTransitionPacket packet{};
    packet.mode = 0;
    strncpy_s(packet.mascot, active_mascot_.c_str(), _TRUNCATE);
    if (IsProcessAlive(orb_process_)) {
      if (SendOrbTransition(packet)) {
        return true;
      }
      FocusProcessWindow(orb_process_.dwProcessId);
      return true;
    }
    if (!PrewarmCompanionOrb(active_mascot_)) {
      return false;
    }
    if (HWND main_hwnd = GetHandle()) {
      pending_orb_transition_ = packet;
      pending_orb_retries_ = 0;
      SetTimer(main_hwnd, kOrbPendingTimerId, 30, nullptr);
    }
    return true;
  }

  orb_visible_ = false;
  pending_orb_transition_.reset();
  if (HWND main_hwnd = GetHandle()) {
    KillTimer(main_hwnd, kOrbPendingTimerId);
  }
  OrbTransitionPacket hide_pkt{};
  hide_pkt.mode = 3;
  if (!SendOrbTransition(hide_pkt) && IsProcessAlive(orb_process_)) {
    EnumWindowMatch match{orb_process_.dwProcessId, nullptr};
    EnumWindows(EnumTopLevelForPid, reinterpret_cast<LPARAM>(&match));
    if (match.hwnd) {
      ShowWindow(match.hwnd, SW_HIDE);
    }
  }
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

  if (IsProcessAlive(console_process_)) {
    TerminateProcess(console_process_.hProcess, 0);
  }
  CloseProcessHandles(console_process_);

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
    case WM_HOTKEY:
      if (wparam == kHotkeyConsoleId) {
        SummonConsoleWindow();
        return 0;
      }
      break;

    case kConsoleSummonMessage:
      if (config_.is_console) {
        if (IsWindowVisible(hwnd)) {
          Hide();
        } else {
          CenterOnCursorMonitor();
          Focus();
          SendHostCommand("onConsoleShown");
          SendHostCommand("openConsole");
        }
        return 0;
      }
      break;

    case WM_CLOSE:
      PersistWindowGeometry();
      break;

    case WM_EXITSIZEMOVE:
      if (config_.is_orb) {
        RECT rect{};
        if (GetWindowRect(hwnd, &rect)) {
          SaveOrbPosition(rect.left, rect.top);
        }
        return 0;
      }
      if (!config_.is_console) {
        PersistWindowGeometry();
        return 0;
      }
      break;

    case WM_ACTIVATE:
      if (config_.is_console && LOWORD(wparam) == WA_INACTIVE) {
        Hide();
        return 0;
      }
      break;

    case WM_TIMER:
      if (wparam == kOrbAnimTimerId && config_.is_orb) {
        StepOrbAnimation();
        return 0;
      }
      if (wparam == kOrbSettleTimerId && config_.is_orb) {
        KillTimer(hwnd, kOrbSettleTimerId);
        PushOrbStateToDart(orb_settle_mascot_, "idle", "");
        return 0;
      }
      if (wparam == kOrbPendingTimerId && pending_orb_transition_.has_value()) {
        if (SendOrbTransition(*pending_orb_transition_) ||
            ++pending_orb_retries_ >= 50) {
          KillTimer(hwnd, kOrbPendingTimerId);
          pending_orb_transition_.reset();
        }
        return 0;
      }
      break;

    case WM_COPYDATA:
      if (lparam != 0 && host_shell_channel_) {
        const auto* cds = reinterpret_cast<const COPYDATASTRUCT*>(lparam);
        if (config_.is_orb && cds->dwData == kCopyDataOrbTransition &&
            cds->lpData != nullptr &&
            cds->cbData == sizeof(OrbTransitionPacket)) {
          OrbTransitionPacket packet{};
          std::memcpy(&packet, cds->lpData, sizeof(OrbTransitionPacket));
          StartOrbAnimation(packet);
          return TRUE;
        }
        if (config_.is_orb && cds->dwData == kCopyDataCompanionState &&
            cds->lpData != nullptr && cds->cbData > 0) {
          std::string raw(static_cast<const char*>(cds->lpData), cds->cbData);
          const size_t p1 = raw.find('|');
          const size_t p2 =
              (p1 == std::string::npos) ? std::string::npos : raw.find('|', p1 + 1);
          flutter::EncodableMap payload;
          payload[flutter::EncodableValue("persona")] =
              flutter::EncodableValue(p1 == std::string::npos ? raw : raw.substr(0, p1));
          payload[flutter::EncodableValue("state")] = flutter::EncodableValue(
              p1 == std::string::npos
                  ? std::string("idle")
                  : (p2 == std::string::npos ? raw.substr(p1 + 1)
                                             : raw.substr(p1 + 1, p2 - p1 - 1)));
          payload[flutter::EncodableValue("activeToolLabel")] =
              flutter::EncodableValue(
                  p2 == std::string::npos ? std::string("") : raw.substr(p2 + 1));
          host_shell_channel_->InvokeMethod(
              "onCompanionState",
              std::make_unique<flutter::EncodableValue>(std::move(payload)));
          return TRUE;
        }
        if (!config_.is_orb && !config_.is_console && !config_.is_secondary &&
            cds->dwData == kCopyDataHostCommand && cds->lpData != nullptr &&
            cds->cbData > 0) {
          std::string cmd(static_cast<const char*>(cds->lpData), cds->cbData);
          if (cmd == "focusMainWindow") {
            Focus();
          } else {
            if (cmd == "openChat" || cmd == "openSettings") {
              Focus();
            }
            SendHostCommand(cmd);
          }
          return TRUE;
        }
      }
      break;

    case WM_FONTCHANGE:
      if (flutter_controller_ && flutter_controller_->engine()) {
        flutter_controller_->engine()->ReloadSystemFonts();
      }
      break;

    case WM_DPICHANGED:
      ReloadTrayIconForDpi(HIWORD(wparam));
      break;

    case kTrayCallbackMessage: {
      UINT tray_event = LOWORD(lparam);
      if (tray_event == NIN_SELECT || tray_event == NIN_KEYSELECT ||
          tray_event == WM_LBUTTONUP || tray_event == WM_LBUTTONDBLCLK ||
          lparam == WM_LBUTTONUP || lparam == WM_LBUTTONDBLCLK) {
        Focus();
        SendHostCommand("openChat");
        return 0;
      }
      if (tray_event == WM_CONTEXTMENU || tray_event == WM_RBUTTONUP ||
          lparam == WM_RBUTTONUP || lparam == WM_CONTEXTMENU) {
        ShowTrayContextMenu();
        return 0;
      }
      break;
    }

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
          SummonConsoleWindow();
          return 0;
        case kTrayCmdToggleOrb:
          SetCompanionOrbVisible(!orb_visible_);
          SendHostCommand("toggleCompanionOrb");
          return 0;
        case kTrayCmdSwitchMascot:
          SendHostCommand("switchMascot:next");
          return 0;
        case kTrayCmdUpdateReady:
          Focus();
          SendHostCommand("restartForUpdate");
          return 0;
        case kTrayCmdSettings:
          OpenOrFocusNativeWindow("settings", "IntoChat Settings", "");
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

  if (taskbar_created_msg_ != 0 && message == taskbar_created_msg_) {
    tray_installed_ = false;
    InstallTrayIcon();
    return 0;
  }

  return Win32Window::MessageHandler(hwnd, message, wparam, lparam);
}
