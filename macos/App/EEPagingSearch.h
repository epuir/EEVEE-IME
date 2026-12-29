#pragma once
#include "Engine.hpp"
#include <algorithm>
#include <string>
#include <vector>

namespace eevee::paging {
struct Batch {
    std::vector<std::string> words;
    bool truncated = false;
};

// These limits apply only to explicitly requested, local follow-up searches.
// Long compositions have a larger dynamic-programming table per candidate.
inline size_t ceiling(size_t letters) {
    return letters<=12 ? 480 : letters<=32 ? 240 : 120;
}

inline Batch lookup(const Engine &dictionary,const std::string &raw,bool aligned,size_t width) {
    Batch result;
    if (raw.empty() || raw.size()>128 || !width || raw.find_first_not_of("abcdefghijklmnopqrstuvwxyz'")!=raw.npos ||
        raw.front()=='\'' || raw.back()=='\'' || raw.find("''")!=raw.npos ||
        (aligned && (raw.size()>64 || raw.find('\'')!=raw.npos))) return result;
    width = std::min(width,ceiling(raw.size()));
    result.words = dictionary.lookup(raw,width);
    result.truncated = result.words.size()>=width;
    // An ambiguous raw string may be decoded as full syllables. Search the
    // explicitly separated initials too. Alignment and locks are checked
    // before showing any result, regardless of which lookup produced it.
    if (aligned && raw.size()>1) {
        std::string split;
        for (char c : raw) {
            if (!split.empty()) split.push_back('\'');
            split.push_back(c);
        }
        const auto more = dictionary.lookup(split,width);
        result.truncated |= more.size()>=width;
        result.words.insert(result.words.end(),more.begin(),more.end());
    }
    return result;
}
} // namespace eevee::paging
