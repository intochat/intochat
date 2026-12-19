cmake_minimum_required(VERSION 3.22)
project(intochat_halium_shell LANGUAGES CXX C)

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_EXTENSIONS OFF)

add_compile_options(-Wall -Wextra -Werror -Wno-unused-parameter -fno-rtti)
# Mandatory 16 KiB ELF segment alignment for Pixel 9/10+ & CONFIG_ARM64_16K_PAGES=y (#982, #985)
add_link_options(-Wl,-z,max-page-size=16384 -Wl,-z,relro -Wl,-z,now -Wl,-z,noexecstack)

add_library(intochat_halium_core STATIC
  src/hwc_oled_display.cc
  src/cellular_modem_channel.cc
  src/camera2_hybris.cc
)

target_include_directories(intochat_halium_core PUBLIC
  "${CMAKE_CURRENT_SOURCE_DIR}/include"
  "${CMAKE_CURRENT_SOURCE_DIR}/../drm/third_party/flutter_embedder"
)

add_executable(intochat_halium_shell
  src/main.cc
)
target_link_libraries(intochat_halium_shell PRIVATE intochat_halium_core)

enable_testing()
add_executable(intochat_halium_tests
  tests/halium_embedder_tests.cc
)
target_link_libraries(intochat_halium_tests PRIVATE intochat_halium_core)
add_test(NAME intochat_halium_tests COMMAND intochat_halium_tests)
