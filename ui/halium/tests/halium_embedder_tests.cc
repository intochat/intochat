#include <unistd.h>

#include <cstdio>
#include <cstdlib>

#include "halium_shell.h"

#define HALIUM_CHECK(expr)                                                   \
  do {                                                                       \
    if (!(expr)) {                                                           \
      std::fprintf(stderr, "HALIUM_CHECK failed at %s:%d: %s\n", __FILE__,   \
                   __LINE__, #expr);                                         \
      std::abort();                                                          \
    }                                                                        \
  } while (0)

int main() {
  using namespace intochat::halium;

  // 1. 120Hz LTPO OLED VSync & >= 5% brightness floor
  HwcOledDisplay oled(1080, 2400, 120);
  HALIUM_CHECK(oled.active_refresh_hz() == 120);
  HALIUM_CHECK(oled.NextVsyncIntervalNanos() == 8'333'333ULL);
  oled.OnIdleFrameDeadlineElapsed();
  HALIUM_CHECK(oled.active_refresh_hz() == 60);
  oled.OnCapacitiveTouchEvent({0, 320.0, 640.0, true});
  HALIUM_CHECK(oled.active_refresh_hz() == 120);
  HALIUM_CHECK(oled.SetOledBrightnessClamped(0) == 5);
  HALIUM_CHECK(oled.SetOledBrightnessClamped(90) == 90);

  // 2. 5G NR cellular data, Airplane mode, Haptics & /vendor UID isolation
  CellularModemChannel modem;
  HALIUM_CHECK(modem.snapshot().radio_tech == "5G NR");
  HALIUM_CHECK(modem.snapshot().data_connected);
  (void)modem.HandleHardwareMethodJson("{\"method\":\"setAirplaneMode\",\"enabled\":true}");
  HALIUM_CHECK(modem.snapshot().airplane_mode);
  HALIUM_CHECK(!modem.snapshot().data_connected);
  HALIUM_CHECK(modem.snapshot().signal_bars == 0);
  (void)modem.HandleHardwareMethodJson("{\"method\":\"setAirplaneMode\",\"enabled\":false}");
  HALIUM_CHECK(!modem.snapshot().airplane_mode);
  HALIUM_CHECK(modem.snapshot().data_connected);
  (void)modem.HandleHardwareMethodJson("{\"method\":\"triggerHaptic\",\"intensity\":\"medium\"}");
  HALIUM_CHECK(modem.last_haptic_intensity() == "medium");

  // /vendor AID_SYSTEM (1000) and AID_RADIO (1001) are strictly blocked from neurons.sock!
  HALIUM_CHECK(CellularModemChannel::IsVendorUidBlockedFromNeuronsSocket(1000, 1002));
  HALIUM_CHECK(CellularModemChannel::IsVendorUidBlockedFromNeuronsSocket(1001, 1002));
  HALIUM_CHECK(!CellularModemChannel::IsVendorUidBlockedFromNeuronsSocket(1002, 1002));

  // 3. Camera2 immediate fd close & privacy dot (#989)
  int fds[2] = {-1, -1};
  HALIUM_CHECK(pipe(fds) == 0);
  close(fds[1]);
  Camera2HybrisSession cam2;
  HALIUM_CHECK(!cam2.is_active());
  HALIUM_CHECK(cam2.OpenOwnerCameraSession("rear-main-0", 99, 1920, 1080, fds[0]));
  HALIUM_CHECK(cam2.is_active());
  HALIUM_CHECK(cam2.privacy_dot_required());
  cam2.CloseCameraSessionImmediately();
  HALIUM_CHECK(!cam2.is_active());
  HALIUM_CHECK(cam2.active_device_fd() == -1);

  std::printf("ALL ui/halium C++20 120Hz OLED, 5G & Camera2 tests PASSED.\n");
  return EXIT_SUCCESS;
}
