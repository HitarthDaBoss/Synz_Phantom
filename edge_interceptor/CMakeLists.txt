cmake_minimum_required(VERSION 3.20)
project(SynzInterceptor VERSION 1.0.0 LANGUAGES CXX C)

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED True)

option(USE_MOCKS "Use mock versions of hardware and kernel dependencies for testing" OFF)

if(WIN32)
    set(ONNX_URL "https://github.com/microsoft/onnxruntime/releases/download/v1.18.0/onnxruntime-win-x64-1.18.0.zip")
    set(ONNX_LIB "onnxruntime.lib")
else()
    set(ONNX_URL "https://github.com/microsoft/onnxruntime/releases/download/v1.18.0/onnxruntime-linux-x64-1.18.0.tgz")
    set(ONNX_LIB "libonnxruntime.so")
endif()

# Fetch ONNX Runtime
include(FetchContent)
FetchContent_Declare(
  onnxruntime
  URL ${ONNX_URL}
)
FetchContent_MakeAvailable(onnxruntime)

add_executable(synz_interceptor
    src/main.cpp
    src/inference_engine.cpp
    src/packet_reader.cpp
    src/kill_switch.cpp
)

target_include_directories(synz_interceptor PRIVATE include)

if(USE_MOCKS)
    target_compile_definitions(synz_interceptor PRIVATE USE_MOCKS)
    message(STATUS "Building with MOCKS enabled. Skipping libbpf and libgpiod dependencies.")
else()
    find_package(PkgConfig REQUIRED)
    pkg_check_modules(LIBBPF REQUIRED libbpf)
    pkg_check_modules(LIBGPIOD REQUIRED libgpiod)
    
    target_include_directories(synz_interceptor PRIVATE ${LIBBPF_INCLUDE_DIRS} ${LIBGPIOD_INCLUDE_DIRS})
    target_link_libraries(synz_interceptor PRIVATE ${LIBBPF_LIBRARIES} ${LIBGPIOD_LIBRARIES})
    
    # We don't compile the eBPF program directly into the C++ binary via CMake here,
    # usually it's compiled with clang -target bpf via a separate Makefile or script.
endif()

# Link ONNX Runtime
target_include_directories(synz_interceptor PRIVATE ${onnxruntime_SOURCE_DIR}/include)
target_link_libraries(synz_interceptor PRIVATE ${onnxruntime_SOURCE_DIR}/lib/${ONNX_LIB})

if(WIN32)
    add_custom_command(TARGET synz_interceptor POST_BUILD
        COMMAND ${CMAKE_COMMAND} -E copy_if_different
        "${onnxruntime_SOURCE_DIR}/lib/onnxruntime.dll"
        "$<TARGET_FILE_DIR:synz_interceptor>"
    )
else()
    # Allow the binary to find the shared lib at runtime
    set_target_properties(synz_interceptor PROPERTIES INSTALL_RPATH "${onnxruntime_SOURCE_DIR}/lib")
endif()
