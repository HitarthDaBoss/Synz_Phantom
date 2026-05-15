#include <iostream>
#include <fstream>
#include <vector>
extern "C" {
#include "aes.h"
}

int main() {
    std::ifstream in_file("../../synz_phantom.onnx.enc", std::ios::binary);
    std::vector<uint8_t> buffer((std::istreambuf_iterator<char>(in_file)),
                                 std::istreambuf_iterator<char>());
    in_file.close();

    const uint8_t AES_KEY[32] = {
        0x2b, 0x7e, 0x15, 0x16, 0x28, 0xae, 0xd2, 0xa6,
        0xab, 0xf7, 0x15, 0x88, 0x09, 0xcf, 0x4f, 0x3c,
        0x2b, 0x7e, 0x15, 0x16, 0x28, 0xae, 0xd2, 0xa6,
        0xab, 0xf7, 0x15, 0x88, 0x09, 0xcf, 0x4f, 0x3c
    };
    const uint8_t AES_IV[16] = {
        0xf0, 0xf1, 0xf2, 0xf3, 0xf4, 0xf5, 0xf6, 0xf7,
        0xf8, 0xf9, 0xfa, 0xfb, 0xfc, 0xfd, 0xfe, 0xff
    };

    struct AES_ctx ctx;
    AES_init_ctx_iv(&ctx, AES_KEY, AES_IV);
    AES_CTR_xcrypt_buffer(&ctx, buffer.data(), buffer.size());

    std::ofstream out_file("../../synz_phantom_decrypted.onnx", std::ios::binary);
    out_file.write(reinterpret_cast<const char*>(buffer.data()), buffer.size());
    out_file.close();

    return 0;
}
