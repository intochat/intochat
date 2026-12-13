#include "halium_shell.h"

#include <algorithm>

namespace intochat::halium {

HwcOledDisplay::HwcOledDisplay(uint32_t width_px,
                               uint32_t height_px,
                               uint32_t max_refresh_hz)
    : width_px_(width_px),
      height_px_(height_px),
      max_refresh_hz_(max_refresh_hz >= 120 ? 120 : 60),
      active_refresh_hz_(max_refresh_hz_) {}

void HwcOledDisplay::OnCapacitiveTouchEvent(const TouchContactPoint& point) {
  (void)point;
  // Boost LTPO OLED panel immediately to 120Hz on touch contact for <8.33ms latency
  active_refresh_hz_ = max_refresh_hz_;
}

void HwcOledDisplay::OnIdleFrameDeadlineElapsed() {
  // Step down LTPO OLED refresh rate to 60Hz static reading cadence to save battery
  active_refresh_hz_ = static_cast<uint32_t>(LtpoRefreshTierHz::kStaticReading60Hz);
}

int HwcOledDisplay::SetOledBrightnessClamped(int requested_percent) {
  // Never allow 0% black-screen lockout on capacitive OLED phones (clamp >= 5%)
  brightness_percent_ = std::clamp(requested_percent, 5, 100);
  return brightness_percent_;
}

uint64_t HwcOledDisplay::NextVsyncIntervalNanos() const {
  const uint32_t hz = active_refresh_hz_ == 0 ? 60 : active_refresh_hz_;
  return 1'000'000'000ULL / hz;
}

}  // namespace intochat::halium
