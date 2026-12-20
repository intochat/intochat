cmake_minimum_required(VERSION 3.22)
project(intochat_drm_shell LANGUAGES CXX C)

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_EXTENSIONS OFF)

add_compile_options(-Wall -Wextra -Werror -Wno-unused-parameter -fno-rtti)

find_package(PkgConfig REQUIRED)
pkg_check_modules(DRM REQUIRED IMPORTED_TARGET
  libdrm
  gbm
  egl
  glesv2
  libinput
  libudev
  xkbcommon
  libpipewire-0.3
  alsa
)

find_program(READELF_EXECUTABLE NAMES readelf llvm-readelf REQUIRED)

add_library(intochat_drm_core STATIC
  src/drm_device_selector.cc
  src/kms_atomic_display.cc
  src/gbm_egl_renderer.cc
  src/epoll_task_runner.cc
  src/libinput_dispatcher.cc
  src/drm_ergonomics.cc
  src/clipboard_and_text_input.cc
  src/dmabuf_texture_bridge.cc
  src/platform_and_hardware_channels.cc
  src/camera_pipewire_v4l2.cc
  src/flutter_drm_engine.cc
)

# Enforce 16 KiB ELF segment alignment for ARM64 / Pixel 16K page compatibility (#982)
add_link_options(-Wl,-z,max-page-size=16384 -Wl,-z,relro -Wl,-z,now -Wl,-z,noexecstack)

target_include_directories(intochat_drm_core PUBLIC
  "${CMAKE_CURRENT_SOURCE_DIR}/include"
  "${CMAKE_CURRENT_SOURCE_DIR}/third_party/flutter_embedder"
)

target_link_libraries(intochat_drm_core PUBLIC
  PkgConfig::DRM
  ${CMAKE_DL_LIBS}
)

add_executable(intochat_drm_shell
  src/main.cc
)

target_link_libraries(intochat_drm_shell PRIVATE
  intochat_drm_core
)

# Verify zero GTK, GDK, X11, or Wayland linkage on every build of intochat_drm_shell.
add_custom_command(TARGET intochat_drm_shell POST_BUILD
  COMMAND "${CMAKE_COMMAND}"
    -DREADELF=${READELF_EXECUTABLE}
    -DBINARY=$<TARGET_FILE:intochat_drm_shell>
    -P "${CMAKE_CURRENT_SOURCE_DIR}/cmake/verify_zero_desktop_deps.cmake"
  COMMENT "Verifying zero GTK/GDK/X11/Wayland DT_NEEDED entries in intochat_drm_shell"
  VERBATIM
)

enable_testing()
add_executable(intochat_drm_tests
  tests/drm_embedder_tests.cc
)
target_link_libraries(intochat_drm_tests PRIVATE
  intochat_drm_core
)
add_test(NAME intochat_drm_tests COMMAND intochat_drm_tests)
