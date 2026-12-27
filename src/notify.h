#pragma once

#include <string>

namespace slb {

// Shows a short, non-activating topmost notification from the injected module.
// This is intentionally independent of the GUI so it also confirms that the
// module itself started successfully in the game process.
void ShowModuleLoadedToast(const std::string& version);
void UpdateNetworkWindow(unsigned flags);
void ShowPortToast(const std::string& text);

}  // namespace slb
