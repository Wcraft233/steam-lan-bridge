#pragma once

#include "network_masks.h"
#include <cstdint>

namespace slb::quality {
inline constexpr unsigned loss = 1, latency = 2;

// Per physical link. BytesRetrans is a cumulative counter, not a loss percentage.
struct TcpSamples {
    uint64_t sent = 0, received = 0, loss_until = 0, slow_until = 0;
    uint32_t retrans = 0;
    bool first = true, last_slow = false;

    unsigned Sample(uint64_t now, uint64_t tx, uint64_t rx, uint32_t retries, uint32_t rtt_us) {
        if (!first) {
            if (retries > retrans) loss_until = now + 3000;
            const bool slow = (tx != sent || rx != received) && rtt_us >= 150000 && rtt_us != UINT32_MAX;
            if (slow && last_slow) slow_until = now + 2500;
            last_slow = slow;
        }
        first = false;
        sent = tx;
        received = rx;
        retrans = retries;
        return (now < loss_until ? loss : 0u) | (now < slow_until ? latency : 0u);
    }
};

template<typename Draw>
void DrawWarnings(unsigned flags, Draw draw) {
    int start = 0;
    for (unsigned flag = loss; flag <= latency; flag <<= 1) {
        if (!(flags & flag)) continue;
        auto mask = flag == loss ? loss_mask : latency_mask;
        for (int y = 0; y < 32; ++y) {
            auto row = mask + 32 * y;
            for (int x = 0, end = 0; x < 32; x = end) {
                end = x + 1;
                while (end < 32 && row[end] == row[x]) ++end;
                if (row[x] == '.') continue;
                const int code = row[x] - '1';
                uint32_t rgb = code < 4 ? 0x151925 : flag == loss ? 0xff624d : 0xffca39;
                draw(start + x, y, end - x, rgb, (code % 4 + 1) * 255 / 4);
            }
        }
        start += 38;
    }
}
inline int Width(unsigned flags) { return flags == (loss | latency) ? 70 : 32; }
} // namespace slb::quality
