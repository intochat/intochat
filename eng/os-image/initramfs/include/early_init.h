#pragma once

#include <cstddef>
#include <cstdint>
#include <string_view>

namespace intochat::initramfs {

enum class EarlyBootMode : uint8_t {
  kInvalid = 0,
  kEphemeral = 1,
  kPortable = 2,
  kInstalled = 3,
  kInstaller = 4,
};

enum class ActiveSlot : uint8_t {
  kInvalid = 0,
  kSlotA = 1,
  kSlotB = 2,
};

struct EarlyCmdlineConfig {
  EarlyBootMode mode = EarlyBootMode::kInvalid;
  ActiveSlot slot = ActiveSlot::kInvalid;
  char verity_roothash[65] = {0};
  bool valid = false;
};

struct UnlockPolicyResult {
  bool unlocked = false;
  bool power_off_immediately = false;
  uint32_t backoff_milliseconds = 0;
  uint8_t attempts_used = 0;
};

class VerityLuksStateMachine {
 public:
  static constexpr uint8_t kMaxPinAttempts = 5;

  static EarlyCmdlineConfig ParseBakedKernelCmdline(std::string_view cmdline) noexcept;

  static const char* ResolveSlotPartitionLabel(ActiveSlot slot) noexcept;

  // Exponential backoff + max 5 failed PIN attempts per boot before RB_POWER_OFF (anti-rubber-ducky HID brute force)
  UnlockPolicyResult EvaluateUnlockAttempt(bool pin_or_fido2_valid) noexcept;

  // Scrubs stack/heap passphrase and volume-key bytes using volatile writes that the compiler cannot dead-store-eliminate
  static void SecureZeroMemory(void* buffer, size_t length) noexcept;

 private:
  uint8_t failed_attempts_ = 0;
};

struct SplashFrameBuffer {
  uint32_t* argb_pixels = nullptr;
  uint32_t width = 0;
  uint32_t height = 0;
  uint32_t stride_pixels = 0;
};

struct PinVaultSplashStatus {
  uint32_t total_entries = 0;
  uint32_t unlocked_in_ram = 0;
  bool receiver_present = false;
  bool any_unlocked = false;
};

class DrmUnlockSplash {
 public:
  // Renders minimal zero-TTY KMS dumb-buffer unlock prompt (masked PIN dots + FIDO2 touch indicator)
  static void RenderUnlockPrompt(
      const SplashFrameBuffer& fb,
      EarlyBootMode mode,
      uint8_t entered_pin_length,
      uint8_t failed_attempts) noexcept;

  // Renders unlock prompt alongside zero-secret PinVault StatusChip (Locked / Unlocked in RAM + receiver_present)
  static void RenderUnlockPromptWithVaultStatus(
      const SplashFrameBuffer& fb,
      EarlyBootMode mode,
      uint8_t entered_pin_length,
      uint8_t failed_attempts,
      const PinVaultSplashStatus& vault_status) noexcept;

  // Renders zero-secret PinVault StatusChip pill (lock/RAM icon + label, never color-only dots or secret text)
  static void RenderPinVaultStatusBadge(
      const SplashFrameBuffer& fb,
      uint32_t x,
      uint32_t y,
      const PinVaultSplashStatus& status) noexcept;
};

}  // namespace intochat::initramfs
