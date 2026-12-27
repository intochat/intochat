#ifndef RUNNER_WINDOW_GEOMETRY_PERSISTENCE_H_
#define RUNNER_WINDOW_GEOMETRY_PERSISTENCE_H_

#include <flutter_windows.h>
#include <windows.h>

#include <algorithm>
#include <cctype>
#include <cmath>
#include <fstream>
#include <map>
#include <optional>
#include <sstream>
#include <string>

struct WindowGeometry {
  int phys_x = 0;
  int phys_y = 0;
  int logical_w = 0;
  int logical_h = 0;
  bool maximized = false;
};

namespace window_geometry {

inline constexpr const char* kFormatVersion = "v2";

inline std::string SanitizeAppKey(const std::string& app_key) {
  if (app_key.empty()) {
    return "main";
  }
  std::string sanitized;
  sanitized.reserve(app_key.size());
  for (unsigned char ch : app_key) {
    if (std::isspace(ch)) {
      sanitized.push_back('_');
    } else {
      sanitized.push_back(static_cast<char>(ch));
    }
  }
  return sanitized.empty() ? "main" : sanitized;
}

inline std::wstring GetGeometryFilePath(bool create_dir) {
  wchar_t local_app_data[MAX_PATH]{};
  DWORD len =
      GetEnvironmentVariableW(L"LOCALAPPDATA", local_app_data, MAX_PATH);
  if (len == 0 || len >= MAX_PATH) {
    return std::wstring();
  }
  const std::wstring dir = std::wstring(local_app_data, len) + L"\\IntoChat";
  if (create_dir) {
    CreateDirectoryW(dir.c_str(), nullptr);
  }
  return dir + L"\\window-geometry.txt";
}

inline std::map<std::string, WindowGeometry> ReadAllGeometries() {
  std::map<std::string, WindowGeometry> entries;
  const std::wstring path = GetGeometryFilePath(false);
  if (path.empty()) {
    return entries;
  }
  std::ifstream in(path);
  if (!in.is_open()) {
    return entries;
  }
  std::string header;
  if (!std::getline(in, header)) {
    return entries;
  }
  while (!header.empty() &&
         (header.back() == '\r' || header.back() == '\n' ||
          header.back() == ' ')) {
    header.pop_back();
  }
  // Auto-discard legacy v1 files that stored raw physical pixels and caused
  // compounding DPI growth on relaunch.
  if (header != kFormatVersion) {
    return entries;
  }

  std::string line;
  while (std::getline(in, line)) {
    std::istringstream iss(line);
    std::string key;
    WindowGeometry geom;
    int max_flag = 0;
    if (iss >> key >> geom.phys_x >> geom.phys_y >> geom.logical_w >>
        geom.logical_h >> max_flag) {
      geom.maximized = (max_flag != 0);
      if (geom.logical_w >= 320 && geom.logical_h >= 240) {
        entries[key] = geom;
      }
    }
  }
  return entries;
}

inline std::optional<WindowGeometry> LoadWindowGeometry(
    const std::string& app_key) {
  auto entries = ReadAllGeometries();
  auto it = entries.find(SanitizeAppKey(app_key));
  if (it == entries.end()) {
    return std::nullopt;
  }
  return it->second;
}

inline double GetMonitorScale(HMONITOR monitor) {
  UINT dpi = FlutterDesktopGetDpiForMonitor(monitor);
  return std::max(1.0, static_cast<double>(dpi) / 96.0);
}

inline RECT ComputeInitialWindowRect(
    const std::optional<WindowGeometry>& saved,
    int default_w,
    int default_h,
    int min_w,
    int min_h,
    const std::string& placement,
    HWND parent_hwnd,
    bool& out_maximized) {
  out_maximized = false;
  const int safe_min_w = std::max(320, min_w);
  const int safe_min_h = std::max(240, min_h);
  const int safe_def_w = std::max(safe_min_w, default_w);
  const int safe_def_h = std::max(safe_min_h, default_h);

  HMONITOR monitor = nullptr;
  if (saved.has_value()) {
    POINT pt{saved->phys_x + 32, saved->phys_y + 32};
    monitor = MonitorFromPoint(pt, MONITOR_DEFAULTTONEAREST);
  } else if (parent_hwnd != nullptr && IsWindow(parent_hwnd)) {
    monitor = MonitorFromWindow(parent_hwnd, MONITOR_DEFAULTTONEAREST);
  } else {
    POINT cursor{};
    if (!GetCursorPos(&cursor)) {
      cursor = {0, 0};
    }
    monitor = MonitorFromPoint(cursor, MONITOR_DEFAULTTONEAREST);
  }

  MONITORINFO mi{};
  mi.cbSize = sizeof(mi);
  RECT work{0, 0, GetSystemMetrics(SM_CXSCREEN),
            GetSystemMetrics(SM_CYSCREEN)};
  if (monitor != nullptr && GetMonitorInfoW(monitor, &mi)) {
    work = mi.rcWork;
  }

  const double scale =
      monitor != nullptr ? GetMonitorScale(monitor) : 1.0;
  const int work_w = std::max(320, static_cast<int>(work.right - work.left));
  const int work_h = std::max(240, static_cast<int>(work.bottom - work.top));
  const int min_phys_w =
      std::min(work_w, static_cast<int>(std::lround(safe_min_w * scale)));
  const int min_phys_h =
      std::min(work_h, static_cast<int>(std::lround(safe_min_h * scale)));

  int phys_w = 0;
  int phys_h = 0;
  int phys_x = 0;
  int phys_y = 0;

  if (saved.has_value()) {
    phys_w = std::clamp(
        static_cast<int>(std::lround(saved->logical_w * scale)),
        min_phys_w, work_w);
    phys_h = std::clamp(
        static_cast<int>(std::lround(saved->logical_h * scale)),
        min_phys_h, work_h);
    phys_x = std::clamp(saved->phys_x, static_cast<int>(work.left),
                        static_cast<int>(work.right - phys_w));
    phys_y = std::clamp(saved->phys_y, static_cast<int>(work.top),
                        static_cast<int>(work.bottom - phys_h));
    out_maximized = saved->maximized;
  } else {
    const int cap_w = std::max(min_phys_w, (work_w * 85) / 100);
    const int cap_h = std::max(min_phys_h, (work_h * 85) / 100);
    phys_w = std::clamp(
        static_cast<int>(std::lround(safe_def_w * scale)),
        min_phys_w, cap_w);
    phys_h = std::clamp(
        static_cast<int>(std::lround(safe_def_h * scale)),
        min_phys_h, cap_h);

    RECT parent_rect{};
    const bool has_parent = parent_hwnd != nullptr && IsWindow(parent_hwnd) &&
                            GetWindowRect(parent_hwnd, &parent_rect);
    if (placement == "centerParent" && has_parent) {
      const int parent_cx = (parent_rect.left + parent_rect.right) / 2;
      const int parent_cy = (parent_rect.top + parent_rect.bottom) / 2;
      phys_x = parent_cx - phys_w / 2;
      phys_y = parent_cy - phys_h / 2;
    } else if (placement == "cascade" && has_parent) {
      const int offset = static_cast<int>(std::lround(28 * scale));
      phys_x = parent_rect.left + offset;
      phys_y = parent_rect.top + offset;
    } else {
      phys_x = work.left + (work_w - phys_w) / 2;
      phys_y = work.top + (work_h - phys_h) / 2;
    }
    phys_x = std::clamp(phys_x, static_cast<int>(work.left),
                        static_cast<int>(work.right - phys_w));
    phys_y = std::clamp(phys_y, static_cast<int>(work.top),
                        static_cast<int>(work.bottom - phys_h));
  }

  return RECT{phys_x, phys_y, phys_x + phys_w, phys_y + phys_h};
}

inline void SaveWindowGeometry(const std::string& app_key, HWND hwnd) {
  if (!hwnd || IsIconic(hwnd)) {
    return;
  }
  const std::string key = SanitizeAppKey(app_key);
  auto entries = ReadAllGeometries();

  UINT dpi = GetDpiForWindow(hwnd);
  if (dpi == 0) {
    dpi = 96;
  }
  const double scale = std::max(1.0, static_cast<double>(dpi) / 96.0);
  const bool maximized = IsZoomed(hwnd) != FALSE;

  WindowGeometry geom{};
  if (maximized) {
    auto existing = entries.find(key);
    if (existing != entries.end()) {
      geom = existing->second;
      geom.maximized = true;
    } else {
      WINDOWPLACEMENT wp{};
      wp.length = sizeof(wp);
      if (!GetWindowPlacement(hwnd, &wp)) {
        return;
      }
      const RECT& r = wp.rcNormalPosition;
      geom.phys_x = static_cast<int>(r.left);
      geom.phys_y = static_cast<int>(r.top);
      geom.logical_w = std::max(
          320, static_cast<int>(std::lround((r.right - r.left) / scale)));
      geom.logical_h = std::max(
          240, static_cast<int>(std::lround((r.bottom - r.top) / scale)));
      geom.maximized = true;
    }
  } else {
    RECT rect{};
    if (!GetWindowRect(hwnd, &rect)) {
      return;
    }
    const int logical_w =
        static_cast<int>(std::lround((rect.right - rect.left) / scale));
    const int logical_h =
        static_cast<int>(std::lround((rect.bottom - rect.top) / scale));
    if (logical_w < 320 || logical_h < 240) {
      return;
    }
    geom.phys_x = static_cast<int>(rect.left);
    geom.phys_y = static_cast<int>(rect.top);
    geom.logical_w = logical_w;
    geom.logical_h = logical_h;
    geom.maximized = false;
  }

  entries[key] = geom;
  const std::wstring path = GetGeometryFilePath(true);
  if (path.empty()) {
    return;
  }
  std::ofstream out(path, std::ios::trunc);
  if (!out.is_open()) {
    return;
  }
  out << kFormatVersion << '\n';
  for (const auto& kv : entries) {
    out << kv.first << ' ' << kv.second.phys_x << ' ' << kv.second.phys_y
        << ' ' << kv.second.logical_w << ' ' << kv.second.logical_h << ' '
        << (kv.second.maximized ? 1 : 0) << '\n';
  }
}

}  // namespace window_geometry

#endif  // RUNNER_WINDOW_GEOMETRY_PERSISTENCE_H_
