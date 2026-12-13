#include "early_init.h"

namespace intochat::initramfs {

namespace {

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
  const uint32_t x_end = (x0 + w > fb.width) ? fb.width : (x0 + w);
  const uint32_t y_end = (y0 + h > fb.height) ? fb.height : (y0 + h);
  for (uint32_t y = y0; y < y_end; ++y) {
    uint32_t* row = fb.argb_pixels + static_cast<size_t>(y) * fb.stride_pixels;
    for (uint32_t x = x0; x < x_end; ++x) {
      row[x] = argb;
    }
  }
}

}  // namespace

void DrmUnlockSplash::RenderUnlockPrompt(
    const SplashFrameBuffer& fb,
    EarlyBootMode mode,
    uint8_t entered_pin_length,
    uint8_t failed_attempts) noexcept {
  if (fb.argb_pixels == nullptr || fb.width < 64 || fb.height < 64) {
    return;
  }

  // Deep Sovereign warm-obsidian background (#111214)
  constexpr uint32_t kBgColor = 0xFF111214U;
  constexpr uint32_t kCardColor = 0xFF1B1D21U;
  constexpr uint32_t kAccentTeal = 0xFF14B8A6U;
  constexpr uint32_t kAccentAmber = 0xFFF59E0BU;
  constexpr uint32_t kErrorCoral = 0xFFEF4444U;
  constexpr uint32_t kDotActive = 0xFFF4F4F5U;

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

  // Render masked PIN indicator dots (max 12 visible dots, zero plaintext characters ever drawn!)
  const uint8_t clamped_dots = (entered_pin_length > 12) ? 12 : entered_pin_length;
  const uint32_t start_x = card_x + 28;
  const uint32_t dot_y = card_y + 62;
  for (uint8_t i = 0; i < clamped_dots; ++i) {
    FillRect(fb, start_x + static_cast<uint32_t>(i) * 24U, dot_y, 12, 12, kDotActive);
  }
}

}  // namespace intochat::initramfs
