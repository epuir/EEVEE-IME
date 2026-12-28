#pragma once

#include <cstddef>
#include <memory>
#include <string>
#include <vector>

namespace eevee {

// UTF-8 paths and strings. A successful load replaces the dictionary.
// Lookup is read-only and can be shared after loading.
class Engine {
public:
    bool load(const std::string& directory);
    std::vector<std::string> lookup(const std::string& spelling, std::size_t limit = 60) const;

private:
    struct Dictionary;
    std::shared_ptr<const Dictionary> dictionary_;
};

} // namespace eevee
