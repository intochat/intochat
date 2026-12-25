#ifndef RUNNER_WINDOW_GEOMETRY_PERSISTENCE_H_
#define RUNNER_WINDOW_GEOMETRY_PERSISTENCE_H_

#include <windows.h>

#include <algorithm>
#include <cctype>
#include <fstream>
#include <map>
#include <optional>
#include <sstream>
#include <string>

struct WindowGeometry {
  int x = 0;
  int y = 0;
  int width = 0;
  int height = 0;
};

namespace window_geometry {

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
  std::string line;
  while (std::getline(in, line)) {
    std::istringstream iss(line);
    std::string key;
    WindowGeometry geom;
    if (iss >> key >> geom.x >> geom.y >> geom.width >> geom.height) {
      if (geom.width >= 320 && geom.height >= 240) {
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
  WindowGeometry geom = it->second;
  POINT center{geom.x + geom.width / 2, geom.y + geom.height / 2};
  HMONITOR monitor = MonitorFromPoint(center, MONITOR_DEFAULTTONEAREST);
  MONITORINFO mi{};
  mi.cbSize = sizeof(mi);
  if (GetMonitorInfoW(monitor, &mi)) {
    const RECT& work = mi.rcWork;
    const int work_w = static_cast<int>(work.right - work.left);
    const int work_h = static_cast<int>(work.bottom - work.top);
    geom.width = std::clamp(geom.width, 320, std::max(320, work_w));
    geom.height = std::clamp(geom.height, 240, std::max(240, work_h));
    geom.x = std::clamp(geom.x, static_cast<int>(work.left),
                        static_cast<int>(work.right - geom.width));
    geom.y = std::clamp(geom.y, static_cast<int>(work.top),
                        static_cast<int>(work.bottom - geom.height));
  }
  return geom;
}

inline void SaveWindowGeometry(const std::string& app_key, HWND hwnd) {
  if (!hwnd || IsIconic(hwnd)) {
    return;
  }
  RECT rect{};
  if (!GetWindowRect(hwnd, &rect)) {
    return;
  }
  const int width = static_cast<int>(rect.right - rect.left);
  const int height = static_cast<int>(rect.bottom - rect.top);
  if (width < 320 || height < 240) {
    return;
  }
  auto entries = ReadAllGeometries();
  entries[SanitizeAppKey(app_key)] =
      WindowGeometry{static_cast<int>(rect.left), static_cast<int>(rect.top),
                     width, height};
  const std::wstring path = GetGeometryFilePath(true);
  if (path.empty()) {
    return;
  }
  std::ofstream out(path, std::ios::trunc);
  if (!out.is_open()) {
    return;
  }
  for (const auto& kv : entries) {
    out << kv.first << ' ' << kv.second.x << ' ' << kv.second.y << ' '
        << kv.second.width << ' ' << kv.second.height << '\n';
  }
}

}  // namespace window_geometry

#endif  // RUNNER_WINDOW_GEOMETRY_PERSISTENCE_H_
