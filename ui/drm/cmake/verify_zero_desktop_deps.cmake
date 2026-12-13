if(NOT DEFINED READELF OR NOT DEFINED BINARY)
  message(FATAL_ERROR "READELF and BINARY must be defined.")
endif()

execute_process(
  COMMAND "${READELF}" -d "${BINARY}"
  RESULT_VARIABLE _readelf_rc
  OUTPUT_VARIABLE _readelf_out
  ERROR_VARIABLE _readelf_err
)

if(NOT _readelf_rc EQUAL 0)
  message(FATAL_ERROR "readelf failed (${_readelf_rc}): ${_readelf_err}")
endif()

string(REGEX MATCHALL "\\(NEEDED\\)[^\n]*" _needed_lines "${_readelf_out}")
set(_forbidden_hits "")

foreach(_line IN LISTS _needed_lines)
  if(_line MATCHES "libgtk|libgdk|libX11|libxcb|libwayland-client")
    list(APPEND _forbidden_hits "${_line}")
  endif()
endforeach()

if(_forbidden_hits)
  string(JOIN "\n  " _joined ${_forbidden_hits})
  message(FATAL_ERROR
    "Sovereign DRM shell '${BINARY}' links forbidden desktop display libraries:\n  ${_joined}")
endif()
