#!/bin/bash
set -e

echo "Building Synz Phantom Edge Interceptor..."

# Allow passing USE_MOCKS=ON via environment or argument
USE_MOCKS=${USE_MOCKS:-OFF}

mkdir -p build
cd build

cmake .. -DUSE_MOCKS=${USE_MOCKS}
cmake --build . --config Release -j$(nproc)

echo "Build complete. Executable is at build/synz_interceptor"
