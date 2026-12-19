#include "early_init.h"

#include <cstring>

namespace intochat::initramfs {

namespace {

bool IsHexChar(char c) noexcept {
  return (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
}

char ToLowerAscii(char c) noexcept {
  return (c >= 'A' && c <= 'Z') ? static_cast<char>(c + ('a' - 'A')) : c;
}

}  // namespace

EarlyCmdlineConfig VerityLuksStateMachine::ParseBakedKernelCmdline(std::string_view cmdline) noexcept {
  EarlyCmdlineConfig cfg{};
  bool has_mode = false;
  bool has_slot = false;
  bool has_hash = false;

  size_t pos = 0;
  while (pos < cmdline.size()) {
    while (pos < cmdline.size() && (cmdline[pos] == ' ' || cmdline[pos] == '\t' || cmdline[pos] == '\n' || cmdline[pos] == '\r')) {
      ++pos;
    }
    if (pos >= cmdline.size()) {
      break;
    }

    const size_t start = pos;
    while (pos < cmdline.size() && cmdline[pos] != ' ' && cmdline[pos] != '\t' && cmdline[pos] != '\n' && cmdline[pos] != '\r') {
      ++pos;
    }
    const std::string_view tok = cmdline.substr(start, pos - start);

    // Explicitly ignore any rd.break / init=/bin/sh shell-escape tokens (zero shell exists in initramfs anyway).
    if (tok.starts_with("intochat.mode=")) {
      const std::string_view val = tok.substr(sizeof("intochat.mode=") - 1);
      EarlyBootMode parsed = EarlyBootMode::kInvalid;
      if (val == "ephemeral") {
        parsed = EarlyBootMode::kEphemeral;
      } else if (val == "portable") {
        parsed = EarlyBootMode::kPortable;
      } else if (val == "installed") {
        parsed = EarlyBootMode::kInstalled;
      } else if (val == "installer") {
        parsed = EarlyBootMode::kInstaller;
      } else {
        cfg.valid = false;
        return cfg;
      }

      if (has_mode && cfg.mode != parsed) {
        cfg.valid = false;
        return cfg;
      }
      cfg.mode = parsed;
      has_mode = true;
    } else if (tok.starts_with("intochat.slot=")) {
      const std::string_view val = tok.substr(sizeof("intochat.slot=") - 1);
      if (val == "a" || val == "A") {
        cfg.slot = ActiveSlot::kSlotA;
        has_slot = true;
      } else if (val == "b" || val == "B") {
        cfg.slot = ActiveSlot::kSlotB;
        has_slot = true;
      } else {
        cfg.valid = false;
        return cfg;
      }
    } else if (tok.starts_with("intochat.verity_roothash=")) {
      const std::string_view val = tok.substr(sizeof("intochat.verity_roothash=") - 1);
      if (val.size() != 64) {
        cfg.valid = false;
        return cfg;
      }
      for (size_t i = 0; i < 64; ++i) {
        if (!IsHexChar(val[i])) {
          cfg.valid = false;
          return cfg;
        }
        cfg.verity_roothash[i] = ToLowerAscii(val[i]);
      }
      cfg.verity_roothash[64] = '\0';
      has_hash = true;
    }
  }

  cfg.valid = has_mode && has_slot && has_hash;
  return cfg;
}

const char* VerityLuksStateMachine::ResolveSlotPartitionLabel(ActiveSlot slot) noexcept {
  switch (slot) {
    case ActiveSlot::kSlotA:
      return "/dev/disk/by-partlabel/INTOCHAT-OS-A";
    case ActiveSlot::kSlotB:
      return "/dev/disk/by-partlabel/INTOCHAT-OS-B";
    default:
      return nullptr;
  }
}

UnlockPolicyResult VerityLuksStateMachine::EvaluateUnlockAttempt(bool pin_or_fido2_valid) noexcept {
  UnlockPolicyResult res{};
  if (failed_attempts_ >= kMaxPinAttempts) {
    res.unlocked = false;
    res.power_off_immediately = true;
    res.attempts_used = failed_attempts_;
    return res;
  }

  if (pin_or_fido2_valid) {
    res.unlocked = true;
    res.power_off_immediately = false;
    res.attempts_used = failed_attempts_;
    return res;
  }

  ++failed_attempts_;
  res.unlocked = false;
  res.attempts_used = failed_attempts_;
  if (failed_attempts_ >= kMaxPinAttempts) {
    res.power_off_immediately = true;
    res.backoff_milliseconds = 0;
  } else {
    // 500ms, 1000ms, 2000ms, 4000ms exponential anti-HID-bruteforce backoff
    res.backoff_milliseconds = 250U << failed_attempts_;
  }
  return res;
}

void VerityLuksStateMachine::SecureZeroMemory(void* buffer, size_t length) noexcept {
  if (buffer == nullptr || length == 0) {
    return;
  }
  volatile uint8_t* p = static_cast<volatile uint8_t*>(buffer);
  for (size_t i = 0; i < length; ++i) {
    p[i] = 0;
  }
}

}  // namespace intochat::initramfs
