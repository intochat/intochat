cmake_minimum_required(VERSION 3.22)
project(intochat_drm_shell LANGUAGES CXX C)

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_EXTENSIONS OFF)

add_compile_options(-Wall -Wextra -Werror -Wno-unused-parameter)

find_package(PkgConfig REQUIRED)
pkg_check_modules(DRM REQUIRED IMPORTED_TARGET
  libdrm
  gbm
  egl
  glesv2
  libinput
  libudev
  xkbcommon
)

find_program(READELF_EXECUTABLE NAMES readelf llvm-readelf REQUIRED)

add_executable(intochat_drm_shell
  src/main.cc
)

target_include_directories(intochat_drm_shell PRIVATE
  "${CMAKE_CURRENT_SOURCE_DIR}/src"
  "${CMAKE_CURRENT_SOURCE_DIR}/third_party/flutter_embedder"
)

target_link_libraries(intochat_drm_shell PRIVATE
  PkgConfig::DRM
  ${CMAKE_DL_LIBS}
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
