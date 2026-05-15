import os
import sys
from cryptography.hazmat.primitives.ciphers import Cipher, algorithms, modes
from cryptography.hazmat.backends import default_backend

# Exact same 32-byte key as the C++ code
AES_KEY = bytes([
    0x2b, 0x7e, 0x15, 0x16, 0x28, 0xae, 0xd2, 0xa6,
    0xab, 0xf7, 0x15, 0x88, 0x09, 0xcf, 0x4f, 0x3c,
    0x2b, 0x7e, 0x15, 0x16, 0x28, 0xae, 0xd2, 0xa6,
    0xab, 0xf7, 0x15, 0x88, 0x09, 0xcf, 0x4f, 0x3c
])

# Exact same 16-byte IV for CTR
AES_IV = bytes([
    0xf0, 0xf1, 0xf2, 0xf3, 0xf4, 0xf5, 0xf6, 0xf7,
    0xf8, 0xf9, 0xfa, 0xfb, 0xfc, 0xfd, 0xfe, 0xff
])

def encrypt_file(in_path, out_path):
    print(f"Encrypting {in_path} to {out_path}...")
    with open(in_path, 'rb') as f:
        data = f.read()

    cipher = Cipher(algorithms.AES(AES_KEY), modes.CTR(AES_IV), backend=default_backend())
    encryptor = cipher.encryptor()
    encrypted_data = encryptor.update(data) + encryptor.finalize()

    with open(out_path, 'wb') as f:
        f.write(encrypted_data)

    print(f"Success! {len(data)} bytes encrypted.")

if __name__ == '__main__':
    in_file = sys.argv[1] if len(sys.argv) > 1 else "../synz_phantom.onnx"
    out_file = sys.argv[2] if len(sys.argv) > 2 else "../synz_phantom.onnx.enc"
    encrypt_file(in_file, out_file)
