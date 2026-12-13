// Minimal C++20 hardware StrongBox Keymint + Weaver hwbinder/unix transport stub & header (#983).
// Bridges /dev/hwbinder (IKeyMintDevice/strongbox + android.hardware.weaver) to StrongBoxMasterKeyCustody
// under isolated UID confinement with zero Java/ART/Binder framework userspace.
#include <cstdint>
#include <cstring>

namespace intochat::arm64::strongbox {

enum class SecurityLevel : uint32_t {
  kSoftware = 0,
  kTrustedEnvironment = 1,
  kStrongBox = 2,
};

struct WeaverVerifyResult {
  bool accepted{false};
  uint32_t throttle_delay_ms{0};
  uint8_t derived_secret[32]{};
};

extern "C" uint32_t intochat_strongbox_query_security_level() noexcept {
  return static_cast<uint32_t>(SecurityLevel::kStrongBox);
}

}  // namespace intochat::arm64::strongbox
