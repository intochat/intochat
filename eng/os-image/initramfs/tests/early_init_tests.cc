#include "early_init.h"

#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <vector>

#define INIT_CHECK(expr)                                                           \
  do {                                                                             \
    if (!(expr)) {                                                                 \
      std::fprintf(stderr, "INIT_CHECK failed at %s:%d: %s\n", __FILE__, __LINE__, \
                   #expr);                                                         \
      std::abort();                                                                \
    }                                                                              \
  } while (0)

int main() {
  using intochat::initramfs::ActiveSlot;
  using intochat::initramfs::DrmUnlockSplash;
  using intochat::initramfs::EarlyBootMode;
  using intochat::initramfs::PinVaultSplashStatus;
  using intochat::initramfs::SplashFrameBuffer;
  using intochat::initramfs::VerityLuksStateMachine;

  // 1. Valid baked UKI command line parsing
  const auto valid_cfg = VerityLuksStateMachine::ParseBakedKernelCmdline(
      "quiet loglevel=0 intochat.mode=installed intochat.slot=B "
      "intochat.verity_roothash=ABCDEF0123456789abcdef0123456789abcdef0123456789abcdef0123456789");
  INIT_CHECK(valid_cfg.valid);
  INIT_CHECK(valid_cfg.mode == EarlyBootMode::kInstalled);
  INIT_CHECK(valid_cfg.slot == ActiveSlot::kSlotB);
  INIT_CHECK(std::strcmp(
                 valid_cfg.verity_roothash,
                 "abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789") == 0);
  INIT_CHECK(std::strcmp(
                 VerityLuksStateMachine::ResolveSlotPartitionLabel(valid_cfg.slot),
                 "/dev/disk/by-partlabel/INTOCHAT-OS-B") == 0);

  // 2. Conflicting duplicate modes or malformed verity hash fail closed
  const auto bad_dup = VerityLuksStateMachine::ParseBakedKernelCmdline(
      "intochat.mode=installed intochat.mode=ephemeral intochat.slot=a "
      "intochat.verity_roothash=abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789");
  INIT_CHECK(!bad_dup.valid);

  const auto bad_hash = VerityLuksStateMachine::ParseBakedKernelCmdline(
      "intochat.mode=ephemeral intochat.slot=a intochat.verity_roothash=1234");
  INIT_CHECK(!bad_hash.valid);

  // 3. Anti-HID rubber-ducky exponential backoff & 5-strike poweroff
  VerityLuksStateMachine sm;
  for (uint8_t i = 1; i <= 4; ++i) {
    const auto r = sm.EvaluateUnlockAttempt(false);
    INIT_CHECK(!r.unlocked);
    INIT_CHECK(!r.power_off_immediately);
    INIT_CHECK(r.attempts_used == i);
    INIT_CHECK(r.backoff_milliseconds == (250U << i));
  }
  const auto fifth = sm.EvaluateUnlockAttempt(false);
  INIT_CHECK(!fifth.unlocked);
  INIT_CHECK(fifth.power_off_immediately);

  // 4. SecureZeroMemory scrubs sensitive buffers
  uint8_t secret[32];
  std::memset(secret, 0xAA, sizeof(secret));
  VerityLuksStateMachine::SecureZeroMemory(secret, sizeof(secret));
  for (uint8_t b : secret) {
    INIT_CHECK(b == 0);
  }

  // 5. KMS dumb-buffer unlock splash renders masked PIN dots & zero-secret PinVault status chip with zero crash
  std::vector<uint32_t> pixels(480 * 240, 0);
  SplashFrameBuffer fb{pixels.data(), 480, 240, 480};
  DrmUnlockSplash::RenderUnlockPrompt(fb, EarlyBootMode::kInstalled, 6, 0);
  INIT_CHECK(pixels[0] == 0xFF111214U);

  std::vector<uint32_t> unlocked_pixels(480 * 240, 0);
  SplashFrameBuffer unlocked_fb{unlocked_pixels.data(), 480, 240, 480};
  PinVaultSplashStatus unlocked_status{};
  unlocked_status.total_entries = 2;
  unlocked_status.unlocked_in_ram = 2;
  unlocked_status.receiver_present = true;
  unlocked_status.any_unlocked = true;
  DrmUnlockSplash::RenderUnlockPromptWithVaultStatus(
      unlocked_fb, EarlyBootMode::kInstalled, 6, 0, unlocked_status);
  INIT_CHECK(unlocked_pixels[0] == 0xFF111214U);
  INIT_CHECK(unlocked_pixels != pixels);

  std::puts("intochat_early_init_tests: ALL PASSED");
  return 0;
}
