// Tiny echo target used only by the Actions injection smoke test. It is
// deliberately separate from the bridge code so an injected bridge can be
// verified end-to-end against a real game-like process.

// clang-format off
#include <winsock2.h>
#include <ws2tcpip.h>
#include <windows.h>
// clang-format on

#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <cwchar>

namespace {

int ParseInt(const wchar_t* text) {
    return static_cast<int>(std::wcstol(text, nullptr, 10));
}

}  // namespace

int wmain(int argc, wchar_t** argv) {
    int tcp_port = 0;
    int udp_port = 0;
    int seconds = 30;
    for (int i = 1; i + 1 < argc; ++i) {
        if (std::wcscmp(argv[i], L"--tcp") == 0) tcp_port = ParseInt(argv[++i]);
        else if (std::wcscmp(argv[i], L"--udp") == 0) udp_port = ParseInt(argv[++i]);
        else if (std::wcscmp(argv[i], L"--seconds") == 0) seconds = ParseInt(argv[++i]);
    }
    if (tcp_port <= 0 || udp_port <= 0 || seconds <= 0) return 2;

    WSADATA data{};
    if (WSAStartup(MAKEWORD(2, 2), &data) != 0) return 3;

    sockaddr_in tcp_address{};
    tcp_address.sin_family = AF_INET;
    tcp_address.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
    tcp_address.sin_port = htons(static_cast<u_short>(tcp_port));
    SOCKET tcp = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
    if (tcp == INVALID_SOCKET ||
        bind(tcp, reinterpret_cast<const sockaddr*>(&tcp_address), sizeof(tcp_address)) == SOCKET_ERROR ||
        listen(tcp, 4) == SOCKET_ERROR) {
        WSACleanup();
        return 4;
    }

    sockaddr_in udp_address{};
    udp_address.sin_family = AF_INET;
    udp_address.sin_addr.s_addr = htonl(INADDR_LOOPBACK);
    udp_address.sin_port = htons(static_cast<u_short>(udp_port));
    SOCKET udp = socket(AF_INET, SOCK_DGRAM, IPPROTO_UDP);
    if (udp == INVALID_SOCKET ||
        bind(udp, reinterpret_cast<const sockaddr*>(&udp_address), sizeof(udp_address)) == SOCKET_ERROR) {
        closesocket(tcp);
        WSACleanup();
        return 5;
    }

    SOCKET client = INVALID_SOCKET;
    char buffer[4096];
    const ULONGLONG deadline = GetTickCount64() + static_cast<ULONGLONG>(seconds) * 1000ULL;
    while (GetTickCount64() < deadline) {
        fd_set read_set;
        FD_ZERO(&read_set);
        FD_SET(tcp, &read_set);
        FD_SET(udp, &read_set);
        if (client != INVALID_SOCKET) FD_SET(client, &read_set);
        timeval timeout{0, 100 * 1000};
        const int selected = select(0, &read_set, nullptr, nullptr, &timeout);
        if (selected <= 0) continue;

        if (client != INVALID_SOCKET && FD_ISSET(client, &read_set)) {
            const int received = recv(client, buffer, sizeof(buffer), 0);
            if (received <= 0) {
                closesocket(client);
                client = INVALID_SOCKET;
            } else {
                send(client, buffer, received, 0);
            }
        }
        if (FD_ISSET(udp, &read_set)) {
            sockaddr_in peer{};
            int peer_length = sizeof(peer);
            const int received = recvfrom(udp, buffer, sizeof(buffer), 0,
                                          reinterpret_cast<sockaddr*>(&peer), &peer_length);
            if (received > 0) {
                sendto(udp, buffer, received, 0, reinterpret_cast<const sockaddr*>(&peer), peer_length);
            }
        }
        if (FD_ISSET(tcp, &read_set) && client == INVALID_SOCKET) {
            client = accept(tcp, nullptr, nullptr);
        } else if (FD_ISSET(tcp, &read_set)) {
            SOCKET extra = accept(tcp, nullptr, nullptr);
            if (extra != INVALID_SOCKET) closesocket(extra);
        }
    }

    if (client != INVALID_SOCKET) closesocket(client);
    closesocket(tcp);
    closesocket(udp);
    WSACleanup();
    return 0;
}
