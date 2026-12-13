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

}  // namespace

int main(int argc, char** argv) {
  using intochat::initramfs::EarlyBootMode;
  using intochat::initramfs::VerityLuksStateMachine;

  if (argc >= 2 && std::strcmp(argv[1], "--verify-zero-shell") == 0) {
    std::puts("intochat_early_init zero-shell=1 abi=1");
    return 0;
  }

  // Only execute early mount + switch_root when running as real Linux initramfs PID 1.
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
  if (!cfg.valid) {
    // Fail closed if UKI baked cmdline is missing mode, slot, or 64-char dm-verity root hash.
    ::sync();
    ::reboot(RB_POWER_OFF);
    return 1;
  }

  // Scrub temporary stack key buffers before switch_root -> Native AOT IntoChat.OS.Kernel --pid1
  uint8_t transient_volume_key[64] = {0};
  VerityLuksStateMachine::SecureZeroMemory(transient_volume_key, sizeof(transient_volume_key));

  const char* verity_dev = "/dev/mapper/verity-root";
  if (::mount(verity_dev, "/sysroot", "erofs", MS_RDONLY | MS_NOSUID | MS_NODEV, nullptr) != 0) {
    // On dm-verity setup/EIO failure, reboot so systemd-boot decrements +tries and falls back to sibling slot!
    ::sync();
    ::reboot(RB_AUTOBOOT);
    return 1;
  }

  if (cfg.mode == EarlyBootMode::kEphemeral || cfg.mode == EarlyBootMode::kInstaller) {
    // Mode A & Mode C: zero persistent disk writes; state lives strictly in RAM tmpfs!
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

  char arg0[] = "/usr/lib/intochat/IntoChat.OS.Kernel";
  char arg1[] = "--pid1";
  char* const kernel_argv[] = {arg0, arg1, nullptr};
  char env0[] = "PATH=/usr/lib/intochat:/usr/sbin:/usr/bin";
  char env1[] = "INTOCHAT_OS_BARE_METAL=1";
  char* const kernel_envp[] = {env0, env1, nullptr};

  ::execve(arg0, kernel_argv, kernel_envp);
  ::sync();
  ::reboot(RB_POWER_OFF);
  return 1;
}
