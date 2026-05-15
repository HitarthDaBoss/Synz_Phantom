#include <iostream>
#include <fstream>
#include <vector>
extern "C" {
#include "aes.h"
}

// Hardcoded AES-256 Key for B2C implementation
const uint8_t AES_KEY[32] = {
    0x2b, 0x7e, 0x15, 0x16, 0x28, 0xae, 0xd2, 0xa6,
    0xab, 0xf7, 0x15, 0x88, 0x09, 0xcf, 0x4f, 0x3c,
    0x2b, 0x7e, 0x15, 0x16, 0x28, 0xae, 0xd2, 0xa6,
    0xab, 0xf7, 0x15, 0x88, 0x09, 0xcf, 0x4f, 0x3c
};

// Fixed IV for CTR mode
const uint8_t AES_IV[16] = {
    0xf0, 0xf1, 0xf2, 0xf3, 0xf4, 0xf5, 0xf6, 0xf7,
    0xf8, 0xf9, 0xfa, 0xfb, 0xfc, 0xfd, 0xfe, 0xff
};

int main(int argc, char** argv) {
    if (argc != 3) {
        std::cerr << "Usage: encrypt_tool <input.onnx> <output.onnx.enc>\n";
        return 1;
    }

    std::ifstream in_file(argv[1], std::ios::binary);
    if (!in_file) {
        std::cerr << "Failed to open input file.\n";
        return 1;
    }

    std::vector<uint8_t> buffer((std::istreambuf_iterator<char>(in_file)),
                                 std::istreambuf_iterator<char>());
    in_file.close();

    // Setup tiny-AES-c context
    struct AES_ctx ctx;
    AES_init_ctx_iv(&ctx, AES_KEY, AES_IV);

    // Encrypt in-place using CTR mode (no padding required)
    AES_CTR_xcrypt_buffer(&ctx, buffer.data(), buffer.size());

    std::ofstream out_file(argv[2], std::ios::binary);
    if (!out_file) {
        std::cerr << "Failed to open output file.\n";
        return 1;
    }

    out_file.write(reinterpret_cast<const char*>(buffer.data()), buffer.size());
    out_file.close();

    std::cout << "Encrypted " << buffer.size() << " bytes to " << argv[2] << "\n";
    return 0;
}
