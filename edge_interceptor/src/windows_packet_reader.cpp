#ifdef _WIN32
#include "windows_packet_reader.h"
#include <iostream>
#include <vector>
#include <mstcpip.h>

#pragma comment(lib, "ws2_32.lib")

// IP Header structure for parsing raw sockets
struct IPHeader {
    unsigned char  ihl:4, version:4;
    unsigned char  tos;
    unsigned short tot_len;
    unsigned short id;
    unsigned short frag_off;
    unsigned char  ttl;
    unsigned char  protocol;
    unsigned short check;
    unsigned int   saddr;
    unsigned int   daddr;
};

struct TCPHeader {
    unsigned short source;
    unsigned short dest;
    unsigned int   seq;
    unsigned int   ack_seq;
    unsigned short res1:4, doff:4, fin:1, syn:1, rst:1, psh:1, ack:1, urg:1, ece:1, cwr:1;
    unsigned short window;
    unsigned short check;
    unsigned short urg_ptr;
};

WindowsPacketReader::WindowsPacketReader() {
    WSADATA wsaData;
    if (WSAStartup(MAKEWORD(2, 2), &wsaData) != 0) {
        std::cerr << "[WinDivert/Raw] Failed to initialize Winsock.\n";
    }
}

WindowsPacketReader::~WindowsPacketReader() {
    Stop();
    WSACleanup();
}

bool WindowsPacketReader::Start(TelemetryCallback callback) {
    if (running_) return true;

    // Create raw socket
    raw_socket_ = socket(AF_INET, SOCK_RAW, IPPROTO_IP);
    if (raw_socket_ == INVALID_SOCKET) {
        std::cerr << "[WinDivert/Raw] Failed to create raw socket. Are you running as Administrator?\n";
        return false;
    }

    // Get local hostname
    char hostname[256];
    if (gethostname(hostname, sizeof(hostname)) == SOCKET_ERROR) {
        std::cerr << "[WinDivert/Raw] Failed to get hostname.\n";
        closesocket(raw_socket_);
        raw_socket_ = INVALID_SOCKET;
        return false;
    }

    // Get local IP
    struct hostent* local = gethostbyname(hostname);
    if (local == nullptr) {
        std::cerr << "[WinDivert/Raw] Failed to resolve local host.\n";
        closesocket(raw_socket_);
        raw_socket_ = INVALID_SOCKET;
        return false;
    }

    struct sockaddr_in bind_addr;
    bind_addr.sin_family = AF_INET;
    bind_addr.sin_addr.s_addr = ((struct in_addr*)local->h_addr_list[0])->s_addr;
    bind_addr.sin_port = 0;

    // Bind socket to local IP
    if (bind(raw_socket_, (struct sockaddr*)&bind_addr, sizeof(bind_addr)) == SOCKET_ERROR) {
        std::cerr << "[WinDivert/Raw] Failed to bind raw socket.\n";
        closesocket(raw_socket_);
        raw_socket_ = INVALID_SOCKET;
        return false;
    }

    // Set promiscuous mode (SIO_RCVALL)
    DWORD bytes_returned = 0;
    int rcvall_opt = RCVALL_ON;
    if (WSAIoctl(raw_socket_, SIO_RCVALL, &rcvall_opt, sizeof(rcvall_opt), nullptr, 0, &bytes_returned, nullptr, nullptr) == SOCKET_ERROR) {
        std::cerr << "[WinDivert/Raw] Failed to set promiscuous mode (SIO_RCVALL). Error: " << WSAGetLastError() << "\n";
        closesocket(raw_socket_);
        raw_socket_ = INVALID_SOCKET;
        return false;
    }

    std::cout << "[WinDivert/Raw] Windows Promiscuous Packet Capture LIVE on " << inet_ntoa(bind_addr.sin_addr) << "\n";

    running_ = true;
    worker_ = std::thread(&WindowsPacketReader::CaptureLoop, this, callback);
    return true;
}

void WindowsPacketReader::Stop() {
    if (!running_) return;
    running_ = false;

    if (raw_socket_ != INVALID_SOCKET) {
        closesocket(raw_socket_);
        raw_socket_ = INVALID_SOCKET;
    }

    if (worker_.joinable()) {
        worker_.join();
    }
}

void WindowsPacketReader::CaptureLoop(TelemetryCallback callback) {
    std::vector<char> buffer(65536);

    while (running_) {
        int bytes_read = recv(raw_socket_, buffer.data(), buffer.size(), 0);
        if (bytes_read > 0) {
            IPHeader* ip_hdr = reinterpret_cast<IPHeader*>(buffer.data());
            
            // Only process TCP for the AI model
            if (ip_hdr->protocol == IPPROTO_TCP) {
                int ip_header_len = ip_hdr->ihl * 4;
                TCPHeader* tcp_hdr = reinterpret_cast<TCPHeader*>(buffer.data() + ip_header_len);

                TelemetryEvent event;
                for (int i = 0; i < TELEMETRY_DIM; ++i) {
                    event.features[i] = 0.0f; // Zero-fill padding
                }

                // Simulate extracting CICIDS 384-dimensional features
                // In full implementation, this integrates flow tracking via hash maps
                event.features[0] = static_cast<float>(ntohs(tcp_hdr->source)); // Source Port
                event.features[1] = static_cast<float>(ntohs(tcp_hdr->dest));   // Dest Port
                event.features[2] = static_cast<float>(bytes_read);            // Packet Length
                
                // Set fake IP just for logging in main
                event.src_ip = ip_hdr->saddr;

                // Fire callback to Inference Engine
                callback(event);
            }
        }
    }
}
#endif
