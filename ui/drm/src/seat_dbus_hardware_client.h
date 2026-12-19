#pragma once

#include <string>

namespace intochat::drm {

struct HardwareDaemonEndpoints {
  std::string seatd_socket;
  std::string dbus_system_socket;
};

class SeatDbusHardwareClient {
 public:
  explicit SeatDbusHardwareClient(HardwareDaemonEndpoints endpoints = {
      "/run/seatd.sock",
      "/run/dbus/system_bus_socket"});

  bool IsSeatdAvailable() const noexcept;
  bool IsSystemDbusAvailable() const noexcept;
  std::string BuildIwdStationCallJson(const std::string& method, const std::string& argument) const;
  std::string BuildBluezAdapterCallJson(const std::string& interface_name,
                                        const std::string& method,
                                        const std::string& target_path) const;

 private:
  static bool CanConnectUnixSocket(const std::string& socket_path) noexcept;

  HardwareDaemonEndpoints endpoints_;
};

}
