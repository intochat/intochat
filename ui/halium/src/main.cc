#include <cstdio>
#include <cstdlib>
#include <cstring>

#include "halium_shell.h"

int main(int argc, char** argv) {
  for (int i = 1; i < argc; ++i) {
    if (std::strcmp(argv[i], "--self-test") == 0) {
      intochat::halium::HwcOledDisplay display(1080, 2400, 120);
      intochat::halium::CellularModemChannel modem;
      std::printf("intochat_halium_shell ready (%ux%u@%uHz, %s)\n",
                  display.width_px(), display.height_px(),
                  display.active_refresh_hz(),
                  modem.SerializeStatusJson().c_str());
      return EXIT_SUCCESS;
    }
  }
  intochat::halium::HwcOledDisplay display(1080, 2400, 120);
  std::printf("intochat_halium_shell initialized (%ux%u@%uHz)\n",
              display.width_px(), display.height_px(),
              display.active_refresh_hz());
  return EXIT_SUCCESS;
}
