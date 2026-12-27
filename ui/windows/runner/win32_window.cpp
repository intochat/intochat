#include "win32_window.h"

#include <dwmapi.h>
#include <flutter_windows.h>

#include <algorithm>
#include <cstdio>
#include <fstream>
#include <optional>

#include "resource.h"

namespace {

/// Window attribute that enables dark mode window decorations.
///
/// Redefined in case the developer's machine has a Windows SDK older than
/// version 10.0.22000.0.
/// See: https://docs.microsoft.com/windows/win32/api/dwmapi/ne-dwmapi-dwmwindowattribute
#ifndef DWMWA_USE_IMMERSIVE_DARK_MODE
#define DWMWA_USE_IMMERSIVE_DARK_MODE 20
#endif

#ifndef DWMWA_WINDOW_CORNER_PREFERENCE
#define DWMWA_WINDOW_CORNER_PREFERENCE 33
#endif

#ifndef DWMWCP_ROUND
#define DWMWCP_ROUND 2
#endif

#ifndef DWMWA_SYSTEMBACKDROP_TYPE
#define DWMWA_SYSTEMBACKDROP_TYPE 38
#endif

#ifndef DWMSBT_TRANSIENTWINDOW
#define DWMSBT_TRANSIENTWINDOW 3
#endif

constexpr const wchar_t kWindowClassName[] = L"FLUTTER_RUNNER_WIN32_WINDOW";

/// Registry key for app theme preference.
///
/// A value of 0 indicates apps should use dark mode. A non-zero or missing
/// value indicates apps should use light mode.
constexpr const wchar_t kGetPreferredBrightnessRegKey[] =
  L"Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize";
constexpr const wchar_t kGetPreferredBrightnessRegValue[] = L"AppsUseLightTheme";

// The number of Win32Window objects that currently exist.
static int g_active_window_count = 0;

using EnableNonClientDpiScaling = BOOL __stdcall(HWND hwnd);

// Scale helper to convert logical scaler values to physical using passed in
// scale factor
int Scale(int source, double scale_factor) {
  return static_cast<int>(source * scale_factor);
}

std::optional<POINT> LoadPersistedOrbPosition() {
  wchar_t local_app_data[MAX_PATH]{};
  DWORD len = GetEnvironmentVariableW(L"LOCALAPPDATA", local_app_data, MAX_PATH);
  if (len == 0 || len >= MAX_PATH) {
    return std::nullopt;
  }
  std::wstring path = std::wstring(local_app_data, len) + L"\\IntoChatOS\\orb_pos.json";
  std::ifstream in(path);
  if (!in.is_open()) {
    return std::nullopt;
  }
  std::string content((std::istreambuf_iterator<char>(in)),
                      std::istreambuf_iterator<char>());
  int x = 0;
  int y = 0;
  if (sscanf_s(content.c_str(), " { \"x\" : %d , \"y\" : %d } ", &x, &y) == 2 ||
      sscanf_s(content.c_str(), "{\"x\":%d,\"y\":%d}", &x, &y) == 2) {
    return POINT{x, y};
  }
  return std::nullopt;
}

RECT GetCursorMonitorWorkArea(UINT* out_dpi) {
  POINT cursor{};
  if (!GetCursorPos(&cursor)) {
    cursor = {0, 0};
  }
  HMONITOR monitor = MonitorFromPoint(cursor, MONITOR_DEFAULTTONEAREST);
  if (out_dpi != nullptr) {
    *out_dpi = FlutterDesktopGetDpiForMonitor(monitor);
  }
  MONITORINFO mi{};
  mi.cbSize = sizeof(mi);
  if (GetMonitorInfoW(monitor, &mi)) {
    return mi.rcWork;
  }
  RECT fallback{0, 0, GetSystemMetrics(SM_CXSCREEN),
                GetSystemMetrics(SM_CYSCREEN)};
  return fallback;
}

// Dynamically loads the |EnableNonClientDpiScaling| from the User32 module.
// This API is only needed for PerMonitor V1 awareness mode.
void EnableFullDpiSupportIfAvailable(HWND hwnd) {
  HMODULE user32_module = LoadLibraryA("User32.dll");
  if (!user32_module) {
    return;
  }
  auto enable_non_client_dpi_scaling =
      reinterpret_cast<EnableNonClientDpiScaling*>(
          GetProcAddress(user32_module, "EnableNonClientDpiScaling"));
  if (enable_non_client_dpi_scaling != nullptr) {
    enable_non_client_dpi_scaling(hwnd);
  }
  FreeLibrary(user32_module);
}

}  // namespace

// Manages the Win32Window's window class registration.
class WindowClassRegistrar {
 public:
  ~WindowClassRegistrar() = default;

  // Returns the singleton registrar instance.
  static WindowClassRegistrar* GetInstance() {
    if (!instance_) {
      instance_ = new WindowClassRegistrar();
    }
    return instance_;
  }

  // Returns the name of the window class, registering the class if it hasn't
  // previously been registered.
  const wchar_t* GetWindowClass();

  // Unregisters the window class. Should only be called if there are no
  // instances of the window.
  void UnregisterWindowClass();

 private:
  WindowClassRegistrar() = default;

  static WindowClassRegistrar* instance_;

  bool class_registered_ = false;
};

WindowClassRegistrar* WindowClassRegistrar::instance_ = nullptr;

const wchar_t* WindowClassRegistrar::GetWindowClass() {
  if (!class_registered_) {
    WNDCLASS window_class{};
    window_class.hCursor = LoadCursor(nullptr, IDC_ARROW);
    window_class.lpszClassName = kWindowClassName;
    window_class.style = CS_HREDRAW | CS_VREDRAW;
    window_class.cbClsExtra = 0;
    window_class.cbWndExtra = 0;
    window_class.hInstance = GetModuleHandle(nullptr);
    window_class.hIcon =
        LoadIcon(window_class.hInstance, MAKEINTRESOURCE(IDI_APP_ICON));
    window_class.hbrBackground = 0;
    window_class.lpszMenuName = nullptr;
    window_class.lpfnWndProc = Win32Window::WndProc;
    RegisterClass(&window_class);
    class_registered_ = true;
  }
  return kWindowClassName;
}

void WindowClassRegistrar::UnregisterWindowClass() {
  UnregisterClass(kWindowClassName, nullptr);
  class_registered_ = false;
}

Win32Window::Win32Window() {
  ++g_active_window_count;
}

Win32Window::~Win32Window() {
  --g_active_window_count;
  Destroy();
}

bool Win32Window::Create(const std::wstring& title,
                         const Point& origin,
                         const Size& size) {
  Destroy();

  const wchar_t* window_class =
      WindowClassRegistrar::GetInstance()->GetWindowClass();

  const POINT target_point = {static_cast<LONG>(origin.x),
                              static_cast<LONG>(origin.y)};
  HMONITOR monitor = MonitorFromPoint(target_point, MONITOR_DEFAULTTONEAREST);
  UINT dpi = FlutterDesktopGetDpiForMonitor(monitor);
  double scale_factor = dpi / 96.0;

  HWND window = CreateWindow(
      window_class, title.c_str(), WS_OVERLAPPEDWINDOW,
      Scale(origin.x, scale_factor), Scale(origin.y, scale_factor),
      Scale(size.width, scale_factor), Scale(size.height, scale_factor),
      nullptr, nullptr, GetModuleHandle(nullptr), this);

  if (!window) {
    return false;
  }

  is_orb_ = false;
  is_console_ = false;
  logical_size_ = size;
  UpdateTheme(window);

  return OnCreate();
}

bool Win32Window::CreatePhysical(const std::wstring& title,
                                 const RECT& physical_rect,
                                 const Size& logical_size,
                                 const Size& min_logical_size) {
  Destroy();

  const wchar_t* window_class =
      WindowClassRegistrar::GetInstance()->GetWindowClass();

  const int width =
      std::max(1, static_cast<int>(physical_rect.right - physical_rect.left));
  const int height =
      std::max(1, static_cast<int>(physical_rect.bottom - physical_rect.top));

  HWND window = CreateWindow(
      window_class, title.c_str(), WS_OVERLAPPEDWINDOW,
      physical_rect.left, physical_rect.top, width, height,
      nullptr, nullptr, GetModuleHandle(nullptr), this);

  if (!window) {
    return false;
  }

  is_orb_ = false;
  is_console_ = false;
  logical_size_ = logical_size;
  min_logical_size_ = min_logical_size;
  UpdateTheme(window);

  return OnCreate();
}

void Win32Window::SetMinLogicalSize(const Size& min_size) {
  min_logical_size_ = min_size;
}

bool Win32Window::CreateOrb(const std::wstring& title, const Size& size) {
  Destroy();

  const wchar_t* window_class =
      WindowClassRegistrar::GetInstance()->GetWindowClass();

  RECT work_area{};
  if (!SystemParametersInfo(SPI_GETWORKAREA, 0, &work_area, 0)) {
    work_area = {0, 0, GetSystemMetrics(SM_CXSCREEN),
                 GetSystemMetrics(SM_CYSCREEN)};
  }

  POINT target_point = {work_area.right - 1, work_area.bottom - 1};
  const std::optional<POINT> saved_pos = LoadPersistedOrbPosition();
  if (saved_pos.has_value()) {
    target_point = *saved_pos;
  }

  HMONITOR monitor = MonitorFromPoint(target_point, MONITOR_DEFAULTTONEAREST);
  MONITORINFO mi{};
  mi.cbSize = sizeof(mi);
  if (GetMonitorInfoW(monitor, &mi)) {
    work_area = mi.rcWork;
  }
  UINT dpi = FlutterDesktopGetDpiForMonitor(monitor);
  double scale_factor = dpi / 96.0;

  const int scaled_width = Scale(size.width, scale_factor);
  const int scaled_height = Scale(size.height, scale_factor);
  const int margin = Scale(24, scale_factor);
  int origin_x = work_area.right - scaled_width - margin;
  int origin_y = work_area.bottom - scaled_height - margin;
  if (saved_pos.has_value()) {
    const int edge_margin = Scale(16, scale_factor);
    const int max_x = std::max(static_cast<int>(work_area.left + edge_margin),
                               static_cast<int>(work_area.right - scaled_width - edge_margin));
    const int max_y = std::max(static_cast<int>(work_area.top + edge_margin),
                               static_cast<int>(work_area.bottom - scaled_height - edge_margin));
    origin_x = std::clamp(static_cast<int>(saved_pos->x),
                          static_cast<int>(work_area.left + edge_margin), max_x);
    origin_y = std::clamp(static_cast<int>(saved_pos->y),
                          static_cast<int>(work_area.top + edge_margin), max_y);
  }

  HWND window = CreateWindowEx(
      WS_EX_TOPMOST | WS_EX_TOOLWINDOW, window_class, title.c_str(), WS_POPUP,
      origin_x, origin_y, scaled_width, scaled_height, nullptr, nullptr,
      GetModuleHandle(nullptr), this);

  if (!window) {
    return false;
  }

  is_orb_ = true;
  is_console_ = false;
  logical_size_ = size;
  MARGINS margins = {-1, -1, -1, -1};
  DwmExtendFrameIntoClientArea(window, &margins);

  return OnCreate();
}

bool Win32Window::CreateConsole(const std::wstring& title, const Size& size) {
  Destroy();

  const wchar_t* window_class =
      WindowClassRegistrar::GetInstance()->GetWindowClass();

  UINT dpi = 96;
  const RECT work_area = GetCursorMonitorWorkArea(&dpi);
  const double scale_factor = dpi / 96.0;

  const int scaled_width = Scale(size.width, scale_factor);
  const int scaled_height = Scale(size.height, scale_factor);
  const int work_w = work_area.right - work_area.left;
  const int work_h = work_area.bottom - work_area.top;
  const int origin_x = work_area.left + (work_w - scaled_width) / 2;
  const int raw_y = work_area.top + static_cast<int>(work_h * 0.18);
  const int max_y = std::max(static_cast<int>(work_area.top + 8),
                             static_cast<int>(work_area.bottom - scaled_height - 8));
  const int origin_y =
      std::clamp(raw_y, static_cast<int>(work_area.top + 8), max_y);

  HWND window = CreateWindowEx(
      WS_EX_TOPMOST | WS_EX_TOOLWINDOW, window_class, title.c_str(), WS_POPUP,
      origin_x, origin_y, scaled_width, scaled_height, nullptr, nullptr,
      GetModuleHandle(nullptr), this);

  if (!window) {
    return false;
  }

  is_orb_ = false;
  is_console_ = true;
  logical_size_ = size;
  UpdateTheme(window);

  const DWORD corner_pref = DWMWCP_ROUND;
  DwmSetWindowAttribute(window, DWMWA_WINDOW_CORNER_PREFERENCE, &corner_pref,
                        sizeof(corner_pref));

  MARGINS margins = {-1, -1, -1, -1};
  DwmExtendFrameIntoClientArea(window, &margins);

  const DWORD backdrop = DWMSBT_TRANSIENTWINDOW;
  DwmSetWindowAttribute(window, DWMWA_SYSTEMBACKDROP_TYPE, &backdrop,
                        sizeof(backdrop));

  return OnCreate();
}

void Win32Window::CenterOnCursorMonitor() {
  if (!window_handle_) {
    return;
  }
  UINT dpi = 96;
  const RECT work_area = GetCursorMonitorWorkArea(&dpi);
  const double scale_factor = dpi / 96.0;
  const int scaled_width = Scale(logical_size_.width, scale_factor);
  const int scaled_height = Scale(logical_size_.height, scale_factor);
  const int work_w = work_area.right - work_area.left;
  const int work_h = work_area.bottom - work_area.top;
  const int origin_x = work_area.left + (work_w - scaled_width) / 2;
  const int raw_y = work_area.top + static_cast<int>(work_h * 0.18);
  const int max_y = std::max(static_cast<int>(work_area.top + 8),
                             static_cast<int>(work_area.bottom - scaled_height - 8));
  const int origin_y =
      std::clamp(raw_y, static_cast<int>(work_area.top + 8), max_y);

  SetWindowPos(window_handle_, HWND_TOPMOST, origin_x, origin_y, scaled_width,
               scaled_height, SWP_SHOWWINDOW);
}

bool Win32Window::Show() {
  if (is_orb_) {
    ShowWindow(window_handle_, SW_SHOWNOACTIVATE);
    UpdateWindow(window_handle_);
    return true;
  }
  ShowWindow(window_handle_, SW_SHOWDEFAULT);
  ShowWindow(window_handle_, SW_SHOWNORMAL);
  UpdateWindow(window_handle_);
  SetForegroundWindow(window_handle_);
  return true;
}

void Win32Window::Hide() {
  if (window_handle_) {
    ShowWindow(window_handle_, SW_HIDE);
  }
}

void Win32Window::Focus() {
  if (!window_handle_) {
    return;
  }
  if (IsIconic(window_handle_)) {
    ShowWindow(window_handle_, SW_RESTORE);
  } else {
    ShowWindow(window_handle_, SW_SHOW);
  }
  UpdateWindow(window_handle_);
  SetForegroundWindow(window_handle_);
}

void Win32Window::SetTitle(const std::wstring& title) {
  if (window_handle_) {
    SetWindowTextW(window_handle_, title.c_str());
  }
}

// static
LRESULT CALLBACK Win32Window::WndProc(HWND const window,
                                      UINT const message,
                                      WPARAM const wparam,
                                      LPARAM const lparam) noexcept {
  if (message == WM_NCCREATE) {
    auto window_struct = reinterpret_cast<CREATESTRUCT*>(lparam);
    SetWindowLongPtr(window, GWLP_USERDATA,
                     reinterpret_cast<LONG_PTR>(window_struct->lpCreateParams));

    auto that = static_cast<Win32Window*>(window_struct->lpCreateParams);
    EnableFullDpiSupportIfAvailable(window);
    that->window_handle_ = window;
  } else if (Win32Window* that = GetThisFromHandle(window)) {
    return that->MessageHandler(window, message, wparam, lparam);
  }

  return DefWindowProc(window, message, wparam, lparam);
}

LRESULT
Win32Window::MessageHandler(HWND hwnd,
                            UINT const message,
                            WPARAM const wparam,
                            LPARAM const lparam) noexcept {
  switch (message) {
    case WM_CLOSE:
      if (hide_on_close_) {
        Hide();
        return 0;
      }
      break;

    case WM_DESTROY:
      window_handle_ = nullptr;
      Destroy();
      if (quit_on_close_) {
        PostQuitMessage(0);
      }
      return 0;

    case WM_GETMINMAXINFO: {
      if (!is_orb_ && !is_console_ && min_logical_size_.width > 0 &&
          min_logical_size_.height > 0) {
        auto* mmi = reinterpret_cast<MINMAXINFO*>(lparam);
        UINT dpi = GetDpiForWindow(hwnd);
        if (dpi == 0) {
          dpi = 96;
        }
        const double scale = static_cast<double>(dpi) / 96.0;
        mmi->ptMinTrackSize.x = Scale(min_logical_size_.width, scale);
        mmi->ptMinTrackSize.y = Scale(min_logical_size_.height, scale);
        return 0;
      }
      break;
    }

    case WM_DPICHANGED: {
      auto newRectSize = reinterpret_cast<RECT*>(lparam);
      LONG newWidth = newRectSize->right - newRectSize->left;
      LONG newHeight = newRectSize->bottom - newRectSize->top;

      SetWindowPos(hwnd, nullptr, newRectSize->left, newRectSize->top, newWidth,
                   newHeight, SWP_NOZORDER | SWP_NOACTIVATE);

      return 0;
    }
    case WM_SIZE: {
      RECT rect = GetClientArea();
      if (child_content_ != nullptr) {
        // Size and position the child window.
        MoveWindow(child_content_, rect.left, rect.top, rect.right - rect.left,
                   rect.bottom - rect.top, TRUE);
      }
      return 0;
    }

    case WM_ACTIVATE:
      if (child_content_ != nullptr) {
        SetFocus(child_content_);
      }
      return 0;

    case WM_DWMCOLORIZATIONCOLORCHANGED:
      UpdateTheme(hwnd);
      return 0;
  }

  return DefWindowProc(window_handle_, message, wparam, lparam);
}

void Win32Window::Destroy() {
  OnDestroy();

  if (window_handle_) {
    DestroyWindow(window_handle_);
    window_handle_ = nullptr;
  }
  if (g_active_window_count == 0) {
    WindowClassRegistrar::GetInstance()->UnregisterWindowClass();
  }
}

Win32Window* Win32Window::GetThisFromHandle(HWND const window) noexcept {
  return reinterpret_cast<Win32Window*>(
      GetWindowLongPtr(window, GWLP_USERDATA));
}

void Win32Window::SetChildContent(HWND content) {
  child_content_ = content;
  SetParent(content, window_handle_);
  RECT frame = GetClientArea();

  MoveWindow(content, frame.left, frame.top, frame.right - frame.left,
             frame.bottom - frame.top, true);

  SetFocus(child_content_);
}

RECT Win32Window::GetClientArea() {
  RECT frame;
  GetClientRect(window_handle_, &frame);
  return frame;
}

HWND Win32Window::GetHandle() {
  return window_handle_;
}

void Win32Window::SetQuitOnClose(bool quit_on_close) {
  quit_on_close_ = quit_on_close;
}

void Win32Window::SetHideOnClose(bool hide_on_close) {
  hide_on_close_ = hide_on_close;
}

bool Win32Window::OnCreate() {
  // No-op; provided for subclasses.
  return true;
}

void Win32Window::OnDestroy() {
  // No-op; provided for subclasses.
}

void Win32Window::UpdateTheme(HWND const window) {
  DWORD light_mode;
  DWORD light_mode_size = sizeof(light_mode);
  LSTATUS result = RegGetValue(HKEY_CURRENT_USER, kGetPreferredBrightnessRegKey,
                               kGetPreferredBrightnessRegValue,
                               RRF_RT_REG_DWORD, nullptr, &light_mode,
                               &light_mode_size);

  if (result == ERROR_SUCCESS) {
    BOOL enable_dark_mode = light_mode == 0;
    DwmSetWindowAttribute(window, DWMWA_USE_IMMERSIVE_DARK_MODE,
                          &enable_dark_mode, sizeof(enable_dark_mode));
  }
}
