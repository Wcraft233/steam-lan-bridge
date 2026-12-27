#pragma once

#include <set>
#include <string>

namespace slb {

// Event names are data, never function addresses or code supplied by a profile.
struct RoleTriggers {
    using Events = std::set<std::string, std::less<>>;
    Events host;
    Events join;
    Events reset;
};

}  // namespace slb
