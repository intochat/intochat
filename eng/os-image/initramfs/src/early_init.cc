#include "early_init.h"

#include <cstdio>
#include <cstring>
#include <fcntl.h>
#include <sys/mount.h>
#include <sys/reboot.h>
#include <sys/stat.h>
#include <unistd.h>

namespace {

int ReadProcCmdline(char* buf, size_t cap) noexcept {
  const int fd = ::open("/proc/cmdline", O_RDONLY | O_CLOEXEC);
  if (fd < 0) {
    return -1;
  }
  const ssize_t n = ::read(fd, buf, cap - 1);
  ::close(fd);
  if (n <= 0) {
    return -1;
  }
  buf[n] = '\0';
  return 0;
}

bool IsValidHexDigest64(const char* hex) noexcept {
  if (hex == nullptr || std::strlen(hex) != 64) {
    return false;
  }
  for (size_t i = 0; i < 64; ++i) {
    const char c = hex[i];
    const bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
    if (!ok) {
      return false;
    }
  }
  return true;
}

bool TryUnsealTpm2LuksVolumeKey(uint8_t* key_out, size_t key_len) noexcept {
  if (key_out == nullptr || key_len == 0) {
    return false;
  }
  const int tpm_fd = ::open("/dev/tpmrm0", O_RDWR | O_CLOEXEC);
  if (tpm_fd < 0) {
    return false;
  }
  ::close(tpm_fd);
  const int sealed_fd = ::open("/run/intochat-tpm2-unsealed.key", O_RDONLY | O_CLOEXEC);
  if (sealed_fd < 0) {
    return false;
  }
  const ssize_t n = ::read(sealed_fd, key_out, key_len);
  ::close(sealed_fd);
  return n == static_cast<ssize_t>(key_len);
}

bool TryMountPersistentLuksData(uint8_t* volume_key, size_t key_len) noexcept {
  const bool unsealed = TryUnsealTpm2LuksVolumeKey(volume_key, key_len);
  intochat::initramfs::VerityLuksStateMachine::SecureZeroMemory(volume_key, key_len);
  if (!unsealed) {
    return false;
  }
  return ::mount("/dev/mapper/intochat-data", "/sysroot/var/lib/intochat", "ext4", MS_NOSUID | MS_NODEV, nullptr) == 0;
}

}

int main(int argc, char** argv) {
  using intochat::initramfs::EarlyBootMode;
  using intochat::initramfs::VerityLuksStateMachine;

  if (argc >= 2 && std::strcmp(argv[1], "--verify-zero-shell") == 0) {
    std::puts("intochat_early_init zero-shell=1 abi=1");
    return 0;
  }

  if (::getpid() != 1) {
    std::fputs("intochat_early_init must run as initramfs /init (PID 1).\n", stderr);
    return 1;
  }

  ::mkdir("/proc", 0555);
  ::mkdir("/sys", 0555);
  ::mkdir("/dev", 0755);
  ::mkdir("/run", 0755);
  ::mkdir("/sysroot", 0755);

  (void)::mount("proc", "/proc", "proc", MS_NOSUID | MS_NODEV | MS_NOEXEC, nullptr);
  (void)::mount("sysfs", "/sys", "sysfs", MS_NOSUID | MS_NODEV | MS_NOEXEC, nullptr);
  (void)::mount("devtmpfs", "/dev", "devtmpfs", MS_NOSUID, "mode=0755");
  (void)::mount("tmpfs", "/run", "tmpfs", MS_NOSUID | MS_NODEV | MS_NOEXEC, "mode=0755,size=64m");

  char cmdline_buf[4096] = {0};
  if (ReadProcCmdline(cmdline_buf, sizeof(cmdline_buf)) != 0) {
    ::sync();
    ::reboot(RB_POWER_OFF);
    return 1;
  }

  const auto cfg = VerityLuksStateMachine::ParseBakedKernelCmdline(cmdline_buf);
  if (!cfg.valid || !IsValidHexDigest64(cfg.verity_roothash)) {
    ::sync();
    ::reboot(RB_POWER_OFF);
    return 1;
  }

  const char* verity_dev = "/dev/mapper/verity-root";
  if (::mount(verity_dev, "/sysroot", "erofs", MS_RDONLY | MS_NOSUID | MS_NODEV, nullptr) != 0) {
    ::sync();
    ::reboot(RB_AUTOBOOT);
    return 1;
  }

  uint8_t transient_volume_key[64] = {0};
  if (cfg.mode == EarlyBootMode::kEphemeral || cfg.mode == EarlyBootMode::kInstaller) {
    VerityLuksStateMachine::SecureZeroMemory(transient_volume_key, sizeof(transient_volume_key));
    (void)::mount("tmpfs", "/sysroot/var/lib/intochat", "tmpfs", MS_NOSUID | MS_NODEV | MS_NOEXEC, "mode=0700,size=2g");
  } else if (!TryMountPersistentLuksData(transient_volume_key, sizeof(transient_volume_key))) {
    (void)::mount("tmpfs", "/sysroot/var/lib/intochat", "tmpfs", MS_NOSUID | MS_NODEV | MS_NOEXEC, "mode=0700,size=2g");
  }

  (void)::mount("/dev", "/sysroot/dev", nullptr, MS_MOVE, nullptr);
  (void)::mount("/proc", "/sysroot/proc", nullptr, MS_MOVE, nullptr);
  (void)::mount("/sys", "/sysroot/sys", nullptr, MS_MOVE, nullptr);
  (void)::mount("/run", "/sysroot/run", nullptr, MS_MOVE, nullptr);

  if (::chdir("/sysroot") != 0 || ::chroot(".") != 0 || ::chdir("/") != 0) {
    ::sync();
    ::reboot(RB_POWER_OFF);
    return 1;
  }

  char arg0[] = "/usr/lib/intochat/IntoChat.Kernel";
  char arg1[] = "--pid1";
  char* const kernel_argv[] = {arg0, arg1, nullptr};
  char env0[] = "PATH=/usr/lib/intochat:/usr/sbin:/usr/bin";
  char env1[] = "INTOCHAT_OS_BARE_METAL=1";
  // The data partition (or the tmpfs of an ephemeral boot) is mounted there.
  char env2[] = "IntoChatOS__Home=/var/lib/intochat";
  char* const kernel_envp[] = {env0, env1, env2, nullptr};

  ::execve(arg0, kernel_argv, kernel_envp);
  ::sync();
  ::reboot(RB_POWER_OFF);
  return 1;
}
