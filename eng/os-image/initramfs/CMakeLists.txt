cmake_minimum_required(VERSION 3.22)
project(intochat_early_init VERSION 1.0.0 LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_EXTENSIONS OFF)

add_compile_options(
  -Wall
  -Wextra
  -Werror
  -fno-rtti
  -fno-exceptions
  -fstack-protector-strong
)

add_library(intochat_early_init_core STATIC
  src/verity_luks_mounter.cc
  src/drm_unlock_splash.cc
)
target_include_directories(intochat_early_init_core PUBLIC include)

add_executable(intochat_early_init
  src/early_init.cc
)
target_link_libraries(intochat_early_init PRIVATE intochat_early_init_core)

enable_testing()
add_executable(intochat_early_init_tests
  tests/early_init_tests.cc
)
target_link_libraries(intochat_early_init_tests PRIVATE intochat_early_init_core)
add_test(NAME intochat_early_init_tests COMMAND intochat_early_init_tests)
