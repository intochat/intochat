#include <flutter/dart_project.h>
#include <flutter/flutter_view_controller.h>
#include <windows.h>

#include <string>
#include <vector>

#include "flutter_window.h"
#include "utils.h"
#include "window_geometry_persistence.h"

namespace {

std::wstring Utf16FromUtf8Arg(const std::string& utf8) {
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

bool StartsWith(const std::string& value, const char* prefix) {
  const size_t len = std::char_traits<char>::length(prefix);
  return value.size() >= len && value.compare(0, len, prefix) == 0;
}

FlutterWindow::LaunchConfig ParseLaunchConfig(
    const std::vector<std::string>& args) {
  FlutterWindow::LaunchConfig config;
  for (const auto& arg : args) {
    if (arg == "--into-window-kind=orb") {
      config.is_orb = true;
      config.title = "Ino";
    } else if (arg == "--into-window-kind=console") {
      config.is_console = true;
      config.title = "Command Center";
    } else if (arg == "--into-window-kind=tray") {
      config.is_tray = true;
      config.title = "IntoChat Tray";
    } else if (arg == "--into-window-kind=secure") {
      config.is_secure = true;
      config.is_secondary = true;
    } else if (StartsWith(arg, "--into-window-app=")) {
      config.is_secondary = true;
      config.app_id = arg.substr(std::char_traits<char>::length("--into-window-app="));
    } else if (StartsWith(arg, "--into-window-title=")) {
      config.title = arg.substr(std::char_traits<char>::length("--into-window-title="));
    } else if (StartsWith(arg, "--into-window-uri=")) {
      config.uri = arg.substr(std::char_traits<char>::length("--into-window-uri="));
    } else if (StartsWith(arg, "--into-parent-hwnd=")) {
      const std::string raw =
          arg.substr(std::char_traits<char>::length("--into-parent-hwnd="));
      try {
        config.parent_hwnd =
            static_cast<uintptr_t>(std::stoull(raw, nullptr, 0));
      } catch (...) {
        config.parent_hwnd = 0;
      }
    } else if (arg == "--background") {
      config.start_hidden = true;
    } else if (arg == "--quit-on-close") {
      config.quit_on_close = true;
    }
  }
  return config;
}

}  // namespace

int APIENTRY wWinMain(_In_ HINSTANCE instance, _In_opt_ HINSTANCE prev,
                      _In_ wchar_t* command_line, _In_ int show_command) {
  // Attach to console when present (e.g., 'flutter run') or create a
  // new console when running with a debugger.
  if (!::AttachConsole(ATTACH_PARENT_PROCESS) && ::IsDebuggerPresent()) {
    CreateAndAttachConsole();
  }

  // Initialize COM, so that it is available for use in the library and/or
  // plugins.
  ::CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);

  flutter::DartProject project(L"data");

  std::vector<std::string> command_line_arguments = GetCommandLineArguments();
  FlutterWindow::LaunchConfig config = ParseLaunchConfig(command_line_arguments);

  project.set_dart_entrypoint_arguments(std::move(command_line_arguments));

  FlutterWindow window(project, config);
  const std::wstring window_title =
      config.title.empty() ? L"IntoChat" : Utf16FromUtf8Arg(config.title);

  if (config.is_orb) {
    Win32Window::Size orb_size(148, 164);
    if (!window.CreateOrb(window_title, orb_size)) {
      ::CoUninitialize();
      return EXIT_FAILURE;
    }
    window.SetHideOnClose(false);
    window.SetQuitOnClose(true);
  } else if (config.is_console) {
    Win32Window::Size console_size(680, 440);
    if (!window.CreateConsole(window_title, console_size)) {
      ::CoUninitialize();
      return EXIT_FAILURE;
    }
    window.SetHideOnClose(true);
    window.SetQuitOnClose(false);
  } else if (config.is_tray) {
    Win32Window::Size tray_size(348, 430);
    if (!window.CreateConsole(window_title, tray_size)) {
      ::CoUninitialize();
      return EXIT_FAILURE;
    }
    window.SetHideOnClose(true);
    window.SetQuitOnClose(false);
  } else if (config.is_secondary) {
    Win32Window::Point origin(48, 48);
    Win32Window::Size size(1120, 760);
    if (auto saved = window_geometry::LoadWindowGeometry(config.app_id)) {
      origin = Win32Window::Point(saved->x, saved->y);
      size = Win32Window::Size(saved->width, saved->height);
    }
    if (!window.Create(window_title, origin, size)) {
      ::CoUninitialize();
      return EXIT_FAILURE;
    }
    window.SetHideOnClose(false);
    window.SetQuitOnClose(true);
  } else {
    Win32Window::Point origin(10, 10);
    Win32Window::Size size(1280, 720);
    if (auto saved = window_geometry::LoadWindowGeometry("main")) {
      origin = Win32Window::Point(saved->x, saved->y);
      size = Win32Window::Size(saved->width, saved->height);
    }
    if (!window.Create(window_title, origin, size)) {
      ::CoUninitialize();
      return EXIT_FAILURE;
    }
    window.SetHideOnClose(!config.quit_on_close);
    window.SetQuitOnClose(config.quit_on_close);
  }

  ::MSG msg;
  while (::GetMessage(&msg, nullptr, 0, 0)) {
    ::TranslateMessage(&msg);
    ::DispatchMessage(&msg);
  }

  ::CoUninitialize();
  return EXIT_SUCCESS;
}
