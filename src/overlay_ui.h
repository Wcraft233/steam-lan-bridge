#pragma once

#include <atomic>
#include <cstdint>
#include <string>

namespace slb::overlay {

enum class PromptKind {
    Join,
    Host,
};

struct PromptRequest {
    PromptKind kind = PromptKind::Join;
    std::string join_host;
    uint16_t join_port = 0;
    uint16_t host_port = 30001;
    std::string info;
};

struct PromptResult {
    bool accepted = false;
    bool host_role = false;
    std::string host;
    uint16_t port = 0;
};

enum class PromptStatus {
    Unavailable,
    Cancelled,
    Accepted,
};

// Installs the graphics hooks used to draw native in-game UI. Returns false
// when the current graphics backend is not supported.
bool Initialize();
bool Enabled();
// Installs backend hooks that must wait for the game to load their graphics
// library (OpenGL / Vulkan). Safe to call periodically from a background loop.
void PollBackends();

// Shows the host/join settings inside the game. When no overlay frame becomes
// available (for example an unsupported renderer), returns Unavailable so the
// caller can fall back to an external dialog.
PromptStatus ShowPrompt(const PromptRequest& request, PromptResult& result,
                        const std::atomic<bool>& stop);

// Shows a short in-game notification that closes on any key or mouse click.
void ShowLoadedToast(const std::string& version);
bool SetNetworkWarnings(unsigned flags);
bool ShowPortToast(const std::string& text);

}  // namespace slb::overlay
