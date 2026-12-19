#include "early_init.h"

namespace intochat::initramfs {

namespace {

constexpr uint32_t kBgColor = 0xFF111214U;
constexpr uint32_t kCardColor = 0xFF1B1D21U;
constexpr uint32_t kChipBgColor = 0xFF23262BU;
constexpr uint32_t kChipBorderColor = 0xFF343841U;
constexpr uint32_t kAccentTeal = 0xFF14B8A6U;
constexpr uint32_t kAccentAmber = 0xFFF59E0BU;
constexpr uint32_t kErrorCoral = 0xFFEF4444U;
constexpr uint32_t kDotActive = 0xFFF4F4F5U;
constexpr uint32_t kTextMuted = 0xFFA1A1AAU;

void FillRect(
    const SplashFrameBuffer& fb,
    uint32_t x0,
    uint32_t y0,
    uint32_t w,
    uint32_t h,
    uint32_t argb) noexcept {
  if (fb.argb_pixels == nullptr || fb.width == 0 || fb.height == 0) {
    return;
  }
  if (x0 >= fb.width || y0 >= fb.height) {
    return;
  }
  const uint32_t x_end = (w > fb.width - x0) ? fb.width : (x0 + w);
  const uint32_t y_end = (h > fb.height - y0) ? fb.height : (y0 + h);
  for (uint32_t y = y0; y < y_end; ++y) {
    uint32_t* row = fb.argb_pixels + static_cast<size_t>(y) * fb.stride_pixels;
    for (uint32_t x = x0; x < x_end; ++x) {
      row[x] = argb;
    }
  }
}

// Minimal 3x5 glyph bitmask (LSB-first per row, 5 rows) for zero-secret status words ("LOCKED", "RAM", "RX")
uint16_t GlyphBits3x5(char ch) noexcept {
  switch (ch) {
    case 'A': return 0b101'101'111'101'010U;
    case 'C': return 0b111'001'001'001'111U;
    case 'D': return 0b011'101'101'101'011U;
    case 'E': return 0b111'001'011'001'111U;
    case 'K': return 0b101'101'011'101'101U;
    case 'L': return 0b111'001'001'001'001U;
    case 'M': return 0b101'101'111'111'101U;
    case 'O': return 0b111'101'101'101'111U;
    case 'R': return 0b101'101'011'101'011U;
    case 'X': return 0b101'101'010'101'101U;
    default:  return 0U;
  }
}

void DrawWord3x5(
    const SplashFrameBuffer& fb,
    uint32_t x,
    uint32_t y,
    const char* word,
    uint32_t scale,
    uint32_t argb) noexcept {
  if (word == nullptr) {
    return;
  }
  uint32_t cx = x;
  for (size_t i = 0; word[i] != '\0'; ++i) {
    const uint16_t bits = GlyphBits3x5(word[i]);
    for (uint32_t row = 0; row < 5; ++row) {
      for (uint32_t col = 0; col < 3; ++col) {
        if (((bits >> (row * 3U + col)) & 1U) != 0U) {
          FillRect(fb, cx + col * scale, y + row * scale, scale, scale, argb);
        }
      }
    }
    cx += 4U * scale;
  }
}

void DrawLockIcon(
    const SplashFrameBuffer& fb,
    uint32_t x,
    uint32_t y,
    bool unlocked,
    uint32_t argb) noexcept {
  // Padlock body (8x6)
  FillRect(fb, x + 1, y + 5, 8, 6, argb);
  // Shackle (closed when Locked, lifted/open on right when Unlocked in RAM)
  FillRect(fb, x + 2, y + 1, 6, 2, argb);
  FillRect(fb, x + 2, y + 3, 2, 2, argb);
  if (!unlocked) {
    FillRect(fb, x + 6, y + 3, 2, 2, argb);
  }
}

}  // namespace

void DrmUnlockSplash::RenderPinVaultStatusBadge(
    const SplashFrameBuffer& fb,
    uint32_t x,
    uint32_t y,
    const PinVaultSplashStatus& status) noexcept {
  if (fb.argb_pixels == nullptr || fb.width < 64 || fb.height < 64) {
    return;
  }

  const bool unlocked = status.any_unlocked || (status.unlocked_in_ram > 0U);
  const uint32_t accent = unlocked ? kAccentTeal : kTextMuted;
  const uint32_t chip_w = status.receiver_present ? 116U : 88U;
  constexpr uint32_t chip_h = 22U;

  FillRect(fb, x, y, chip_w, chip_h, kChipBorderColor);
  if (chip_w > 2U && chip_h > 2U) {
    FillRect(fb, x + 1U, y + 1U, chip_w - 2U, chip_h - 2U, kChipBgColor);
  }

  // Always pair an explicit padlock icon with status word (never color-only dots).
  DrawLockIcon(fb, x + 6U, y + 5U, unlocked, accent);
  DrawWord3x5(fb, x + 20U, y + 6U, unlocked ? "RAM" : "LOCKED", 2U, accent);

  if (status.receiver_present) {
    FillRect(fb, x + chip_w - 28U, y + 4U, 1U, chip_h - 8U, kChipBorderColor);
    DrawWord3x5(fb, x + chip_w - 23U, y + 6U, "RX", 2U, kAccentTeal);
  }
}

void DrmUnlockSplash::RenderUnlockPrompt(
    const SplashFrameBuffer& fb,
    EarlyBootMode mode,
    uint8_t entered_pin_length,
    uint8_t failed_attempts) noexcept {
  RenderUnlockPromptWithVaultStatus(fb, mode, entered_pin_length, failed_attempts, PinVaultSplashStatus{});
}

void DrmUnlockSplash::RenderUnlockPromptWithVaultStatus(
    const SplashFrameBuffer& fb,
    EarlyBootMode mode,
    uint8_t entered_pin_length,
    uint8_t failed_attempts,
    const PinVaultSplashStatus& vault_status) noexcept {
  if (fb.argb_pixels == nullptr || fb.width < 64 || fb.height < 64) {
    return;
  }

  FillRect(fb, 0, 0, fb.width, fb.height, kBgColor);

  const uint32_t card_w = (fb.width > 420) ? 380 : (fb.width - 32);
  const uint32_t card_h = 120;
  const uint32_t card_x = (fb.width - card_w) / 2;
  const uint32_t card_y = (fb.height - card_h) / 2;
  FillRect(fb, card_x, card_y, card_w, card_h, kCardColor);

  const uint32_t top_bar_color = (failed_attempts > 0)
                                     ? kErrorCoral
                                     : (mode == EarlyBootMode::kPortable ? kAccentAmber : kAccentTeal);
  FillRect(fb, card_x, card_y, card_w, 4, top_bar_color);

  // Zero-secret PinVault status badge in the upper-right of the splash card
  const uint32_t badge_w = vault_status.receiver_present ? 116U : 88U;
  if (card_w > badge_w + 28U) {
    RenderPinVaultStatusBadge(fb, card_x + card_w - badge_w - 14U, card_y + 14U, vault_status);
  }

  // Render masked PIN indicator dots (max 12 visible dots, zero plaintext characters ever drawn!)
  const uint8_t clamped_dots = (entered_pin_length > 12) ? 12 : entered_pin_length;
  const uint32_t start_x = card_x + 28;
  const uint32_t dot_y = card_y + 62;
  for (uint8_t i = 0; i < clamped_dots; ++i) {
    FillRect(fb, start_x + static_cast<uint32_t>(i) * 24U, dot_y, 12, 12, kDotActive);
  }
}

}  // namespace intochat::initramfs
