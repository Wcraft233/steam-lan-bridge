#include "prompt_support.h"
#include "network_quality.h"
#include <iostream>

#define CHECK(expr) do { if (!(expr)) { std::cerr << "Failed at line " << __LINE__ << ": " #expr "\n"; return 1; } } while (false)

int main() {
    using namespace slb::ui;
    using namespace slb::quality;
    TcpSamples link;
    CHECK(link.Sample(0, 5, 0, 10, 180000) == 0);
    CHECK(link.Sample(500, 6, 0, 10, 180000) == 0);
    CHECK(link.Sample(1000, 7, 0, 11, 150000) == (loss | latency));
    CHECK(link.Sample(3500, 7, 0, 11, 160000) == loss);
    CHECK(link.Sample(4000, 7, 0, 11, 160000) == 0);
    CHECK(link.Sample(4500, 8, 0, 11, 4000) == 0);
    static_assert(sizeof(loss_mask) == 1025 && sizeof(latency_mask) == 1025);
    std::string host;
    uint16_t port = 0;
    CHECK(SplitEndpoint(" 192.168.1.50:30001\r\n", host, port) && host == "192.168.1.50" && port == 30001);
    CHECK(SplitEndpoint("game.example : 65535", host, port) && host == "game.example" && port == 65535);
    for (auto bad : {"host", "host:0", "host:65536", ":124", "host:9:2", "http://host:100", "host:+8", "host:15ab"})
        CHECK(!SplitEndpoint(bad, host, port) && host == "game.example" && port == 65535);
    CHECK(Shortcut::Parse("off").virtual_key == 0);
    CHECK(Shortcut::Parse("Ctrl+F12\r\n").Label() == "Ctrl+F12");
    CHECK(Shortcut::Parse("None").virtual_key == 0 && Shortcut::Parse("None").Label().empty());
    CHECK(Shortcut::Parse("F25").Label() == "F8");
    CHECK(Shortcut::Parse("F1").virtual_key == 0x70);
    CHECK(Shortcut::Parse("F24").virtual_key == 0x87);
    const auto chord = Shortcut::Parse("Ctrl+Alt+Shift+K");
    CHECK(chord.virtual_key == 'K' && chord.control && chord.alt && chord.shift);
    CHECK(chord.Label() == "Ctrl+Alt+Shift+K");
    CHECK(Shortcut::Parse("Shift+NumPad4").virtual_key == 0x64);
    CHECK(Shortcut::Parse("Alt+Home").virtual_key == 0x24);
    CHECK(Shortcut::Parse("Ctrl+").Label() == "F8");
    CHECK(Shortcut::Parse("Ctrl+Ctrl+Q").Label() == "F8");

    HostPrompt prompt;
    using Action = HostPrompt::Action;
    CHECK(prompt.Begin(false) == Action::Open);
    CHECK(prompt.Begin(false) == Action::Ignore);
    CHECK(prompt.Begin(true) == Action::Ignore);
    prompt.Finish(false);
    CHECK(prompt.Begin(false) == Action::Open);
    prompt.Applying();
    CHECK(prompt.Begin(true) == Action::Ignore);
    prompt.Finish(true);
    CHECK(prompt.Begin(false) == Action::Remind);
    CHECK(prompt.Begin(true) == Action::Open);
    prompt.Applying();
    prompt.Finish(false);
    CHECK(prompt.Begin(false) == Action::Open);

    PromptPointer pointer;
    pointer.Reset(500, 300, 1000, 600);
    pointer.Move(550, 320);
    pointer.Move(500, 300);
    pointer.Move(510, 280);
    CHECK(pointer.x == 560 && pointer.y == 300);
    pointer.Raw(-20, -40);
    pointer.Move(500, 300);
    CHECK(pointer.x == 540 && pointer.y == 260);
    pointer.Raw(9000, -9000);
    CHECK(pointer.x == 999 && pointer.y == 0);
    pointer.Reset(10, 10, 300, 200);
    pointer.Move(50, 30);
    CHECK(pointer.x == 50 && pointer.y == 30);
    std::cout << "PASS: endpoint, shortcut, prompt lifecycle, pointer movement\n";
}
