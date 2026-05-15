# ==============================================================================
# CMakeLists.txt — Build System for Synz Phantom Edge Interceptor
# ==============================================================================
#
# SYNZ SECURITY — Edge Interceptor Build Configuration
#
# This CMake file builds the C++ user-space orchestrator binary
# (synz_interceptor) that ties together:
#   1. The eBPF XDP ring buffer consumer (libbpf)
#   2. The ONNX Runtime AI inference engine
#   3. The GPIO-based kill switch (libgpiod)
#
# BUILD MODES:
#   Development (Windows/Mac — no kernel dependencies):
#     cmake -B build -DUSE_MOCKS=ON
#     cmake --build build --config Release
#
#   Production (Linux — with eBPF, GPIO, and full hardware support):
#     cmake -B build -DUSE_MOCKS=OFF
#     cmake --build build --config Release
#
# DEPENDENCIES:
#   Always:  ONNX Runtime (fetched automatically via FetchContent)
#   Mocks:   None (all hardware is simulated)
#   Real:    libbpf, libgpiod (must be installed on the system)
#            sudo apt install libbpf-dev libgpiod-dev
#
# ==============================================================================

cmake_minimum_required(VERSION 3.20)
project(SynzInterceptor VERSION 1.0.0 LANGUAGES CXX C)

# Use C++20 for structured bindings, concepts, and constexpr improvements
set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED True)

# ---------------------------------------------------------------------------
# Build Mode: USE_MOCKS
# ---------------------------------------------------------------------------
# When ON: Compiles with MockPacketReader and MockKillSwitch (no Linux deps)
# When OFF: Compiles with real libbpf and libgpiod (requires Linux)
# Default: OFF (production-ready by default)
# ---------------------------------------------------------------------------
option(USE_MOCKS "Use mock versions of hardware and kernel dependencies for testing" OFF)

# ===========================================================================
# Dependency: ONNX Runtime (fetched automatically)
# ===========================================================================
# We download the pre-built ONNX Runtime binary for the current platform.
# This avoids requiring users to compile ONNX Runtime from source (which
# takes 30+ minutes and requires extensive build dependencies).
# ===========================================================================
if(WIN32)
    set(ONNX_URL "https://github.com/microsoft/onnxruntime/releases/download/v1.18.0/onnxruntime-win-x64-1.18.0.zip")
    set(ONNX_LIB "onnxruntime.lib")
else()
    set(ONNX_URL "https://github.com/microsoft/onnxruntime/releases/download/v1.18.0/onnxruntime-linux-x64-1.18.0.tgz")
    set(ONNX_LIB "libonnxruntime.so")
endif()

include(FetchContent)
FetchContent_Declare(
  onnxruntime
  URL ${ONNX_URL}
)
FetchContent_MakeAvailable(onnxruntime)

# ===========================================================================
# Dependency: nlohmann/json (header-only, fetched automatically)
# ===========================================================================
# Used for creating JSON payloads when the interceptor reports telemetry
# events to the Synz Core REST API.
# ===========================================================================
FetchContent_Declare(
  nlohmann_json
  URL https://github.com/nlohmann/json/releases/download/v3.11.3/json.tar.xz
)
FetchContent_MakeAvailable(nlohmann_json)

# ===========================================================================
# Dependency: cpp-httplib (header-only, fetched automatically)
# ===========================================================================
# Used for sending asynchronous HTTP POST requests to the Synz Core API
# to report telemetry events and kill switch activations.
# ===========================================================================
FetchContent_Declare(
  httplib
  GIT_REPOSITORY https://github.com/yhirose/cpp-httplib.git
  GIT_TAG        v0.16.0
)
FetchContent_MakeAvailable(httplib)

# ===========================================================================
# Build the executable
# ===========================================================================
add_executable(synz_interceptor
    src/main.cpp
    src/inference_engine.cpp
    src/packet_reader.cpp
    src/windows_packet_reader.cpp
    src/kill_switch.cpp
    src/software_kill_switch.cpp
    src/aes.c
)

add_executable(encrypt_tool src/encrypt_tool.cpp src/aes.c)

# Include directories
target_include_directories(synz_interceptor PRIVATE
    include                                    # common.h
    ${onnxruntime_SOURCE_DIR}/include          # ONNX Runtime headers
)

# Link ONNX Runtime
target_link_libraries(synz_interceptor PRIVATE
    ${onnxruntime_SOURCE_DIR}/lib/${ONNX_LIB}
    nlohmann_json::nlohmann_json
    httplib::httplib
)

# ===========================================================================
# Mock Mode vs Production Mode
# ===========================================================================
if(USE_MOCKS)
    # Mock mode: define USE_MOCKS preprocessor macro
    target_compile_definitions(synz_interceptor PRIVATE USE_MOCKS)
    message(STATUS "╔══════════════════════════════════════════╗")
    message(STATUS "║  Building with MOCKS enabled.            ║")
    message(STATUS "║  No eBPF, libbpf, or libgpiod required. ║")
    message(STATUS "╚══════════════════════════════════════════╝")
else()
    # Production mode: link libbpf and libgpiod
    message(STATUS "╔══════════════════════════════════════════╗")
    message(STATUS "║  Building for PRODUCTION.                ║")
    message(STATUS "║  Requires: libbpf, libgpiod              ║")
    message(STATUS "╚══════════════════════════════════════════╝")

    find_package(PkgConfig REQUIRED)

    # libbpf — for loading eBPF programs and consuming ring buffers
    pkg_check_modules(LIBBPF REQUIRED libbpf)
    
    # libgpiod — for controlling the GPIO pin connected to the relay
    pkg_check_modules(LIBGPIOD REQUIRED libgpiod)
    
    target_include_directories(synz_interceptor PRIVATE
        ${LIBBPF_INCLUDE_DIRS}
        ${LIBGPIOD_INCLUDE_DIRS}
    )
    target_link_libraries(synz_interceptor PRIVATE
        ${LIBBPF_LIBRARIES}
        ${LIBGPIOD_LIBRARIES}
    )
endif()

# ===========================================================================
# Post-Build: Copy ONNX Runtime DLL on Windows
# ===========================================================================
# On Windows, the onnxruntime.dll must be next to the .exe at runtime.
# On Linux, we set RPATH so the loader finds the .so automatically.
# ===========================================================================
if(WIN32)
    add_custom_command(TARGET synz_interceptor POST_BUILD
        COMMAND ${CMAKE_COMMAND} -E copy_if_different
        "${onnxruntime_SOURCE_DIR}/lib/onnxruntime.dll"
        "$<TARGET_FILE_DIR:synz_interceptor>"
        COMMENT "Copying onnxruntime.dll to output directory"
    )
else()
    set_target_properties(synz_interceptor PROPERTIES
        INSTALL_RPATH "${onnxruntime_SOURCE_DIR}/lib"
    )
endif()
