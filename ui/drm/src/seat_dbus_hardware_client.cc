#include "seat_dbus_hardware_client.h"

#include <sys/socket.h>
#include <sys/un.h>
#include <unistd.h>

#include <cstring>

namespace intochat::drm {

SeatDbusHardwareClient::SeatDbusHardwareClient(HardwareDaemonEndpoints endpoints)
    : endpoints_(std::move(endpoints)) {}

bool SeatDbusHardwareClient::IsSeatdAvailable() const noexcept {
  return CanConnectUnixSocket(endpoints_.seatd_socket);
}

bool SeatDbusHardwareClient::IsSystemDbusAvailable() const noexcept {
  return CanConnectUnixSocket(endpoints_.dbus_system_socket);
}

std::string SeatDbusHardwareClient::BuildIwdStationCallJson(
    const std::string& method,
    const std::string& argument) const {
  return "{\"bus\":\"system\",\"service\":\"net.connman.iwd\",\"interface\":\"net.connman.iwd.Station\",\"method\":\"" +
         method + "\",\"argument\":\"" + argument + "\"}";
}

std::string SeatDbusHardwareClient::BuildBluezAdapterCallJson(
    const std::string& interface_name,
    const std::string& method,
    const std::string& target_path) const {
  return "{\"bus\":\"system\",\"service\":\"org.bluez\",\"interface\":\"" + interface_name +
         "\",\"method\":\"" + method + "\",\"path\":\"" + target_path + "\"}";
}

bool SeatDbusHardwareClient::CanConnectUnixSocket(const std::string& socket_path) noexcept {
  if (socket_path.empty() || socket_path.size() >= sizeof(sockaddr_un::sun_path)) {
    return false;
  }
  const int fd = ::socket(AF_UNIX, SOCK_STREAM | SOCK_CLOEXEC, 0);
  if (fd < 0) {
    return false;
  }
  sockaddr_un addr{};
  addr.sun_family = AF_UNIX;
  std::strncpy(addr.sun_path, socket_path.c_str(), sizeof(addr.sun_path) - 1);
  const int rc = ::connect(fd, reinterpret_cast<const sockaddr*>(&addr), sizeof(addr));
  ::close(fd);
  return rc == 0;
}

}
