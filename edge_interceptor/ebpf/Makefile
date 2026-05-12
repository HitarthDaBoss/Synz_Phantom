# ==============================================================================
# Makefile — eBPF XDP Compilation for Synz Phantom / Synz Intercept
# ==============================================================================
#
# PURPOSE:
#   Compiles the eBPF XDP program (synz_xdp.c → synz_xdp.o) using clang
#   with the -target bpf flag. The resulting .o file is a BPF ELF object
#   that gets loaded into the Linux kernel by the C++ user-space orchestrator
#   via libbpf at runtime.
#
# WHY A SEPARATE MAKEFILE?
#   eBPF programs cannot be compiled with CMake's normal C/C++ toolchain.
#   They require:
#     1. clang (not gcc) — only clang supports -target bpf
#     2. -target bpf    — generates BPF bytecode, not x86/ARM machine code
#     3. -O2            — the kernel verifier rejects unoptimized code
#     4. Linux kernel headers — for struct xdp_md, bpf_helpers, etc.
#
# USAGE:
#   make              — builds synz_xdp.o
#   make clean        — removes compiled objects
#   make verify       — loads the program into the kernel to test verifier
#
# PREREQUISITES:
#   sudo apt install clang llvm libbpf-dev linux-headers-$(uname -r)
#
# ==============================================================================

# Compiler — must be clang, gcc cannot compile eBPF
CLANG  := clang

# Flags for eBPF compilation
#   -target bpf   : Generate BPF bytecode
#   -O2           : Optimize (required — verifier rejects -O0)
#   -g            : Include debug info (for bpftool introspection)
#   -Wall         : All warnings
#   -D__TARGET_ARCH_x86 : Architecture-specific definitions (change for ARM)
BPF_CFLAGS := -target bpf -O2 -g -Wall -D__TARGET_ARCH_x86

# Source and output
SRC := xdp_intercept.c
OBJ := synz_xdp.o

# Default target
all: $(OBJ)

$(OBJ): $(SRC) synz_xdp.h
	$(CLANG) $(BPF_CFLAGS) -c $< -o $@
	@echo "✅ eBPF object compiled: $(OBJ)"
	@echo "   Load it with: bpftool prog load $(OBJ) /sys/fs/bpf/synz_xdp"

# Verify: attempt to load the program into the kernel
# This tests that the verifier accepts our code without actually attaching
# it to any network interface.
verify: $(OBJ)
	sudo bpftool prog load $(OBJ) /sys/fs/bpf/synz_xdp type xdp
	@echo "✅ Verifier passed! Program loaded to /sys/fs/bpf/synz_xdp"
	sudo rm /sys/fs/bpf/synz_xdp
	@echo "   (Cleaned up — program unloaded)"

clean:
	rm -f $(OBJ)
	@echo "🧹 Cleaned eBPF objects"

.PHONY: all clean verify
