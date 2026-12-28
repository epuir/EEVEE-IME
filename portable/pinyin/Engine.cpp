#include "Engine.hpp"

#include <algorithm>
#include <charconv>
#include <filesystem>
#include <fstream>
#include <string_view>
#include <unordered_map>
#include <utility>

namespace eevee {
namespace {

struct Candidate {
    int score;
    std::string text;
};
using Candidates = std::vector<Candidate>;

bool better(const Candidate& a, const Candidate& b) {
    return a.score > b.score || (a.score == b.score && a.text < b.text);
}

// Keep only the best segmentation for a given output, including across
// shortcuts, full words and sequences of single characters.
void offer(Candidates& results, Candidate item, std::size_t limit) {
    if (results.size() == limit && !better(item, results.back())) return;
    auto old = std::find_if(results.begin(), results.end(),
                            [&](const Candidate& c) { return c.text == item.text; });
    if (old != results.end()) {
        if (old->score >= item.score) return;
        results.erase(old);
    }
    auto pos = std::lower_bound(results.begin(), results.end(), item, better);
    results.insert(pos, std::move(item));
    if (results.size() > limit) results.pop_back();
}

std::string normalize(std::string_view input) {
    if (input.size() > 128) return {};
    std::string result;
    for (std::size_t i = 0; i < input.size(); ++i) {
        char ch = input[i];
        if (ch >= 'A' && ch <= 'Z') ch = static_cast<char>(ch + 'a' - 'A');
        if (static_cast<unsigned char>(ch) == 0xc3 && i + 1 < input.size() &&
            (static_cast<unsigned char>(input[i + 1]) == 0xbc ||
             static_cast<unsigned char>(input[i + 1]) == 0x9c)) {
            ++i;
            ch = 'v'; // ü / Ü
        }
        if (ch == '\'') {
            if (result.empty() || result.back() == '\'') return {};
        } else if (!(ch >= 'a' && ch <= 'z') && !(ch >= '0' && ch <= '9')) {
            return {};
        }
        result.push_back(ch);
    }
    return result;
}

template <class T>
bool parseNumber(std::string_view field, T& number) {
    const auto end = field.data() + field.size();
    auto result = std::from_chars(field.data(), end, number);
    return result.ec == std::errc{} && result.ptr == end;
}

struct Edge {
    std::string syllable;
    std::size_t next;
};
struct Node {
    std::vector<Edge> children;
    Candidates words;
};

} // namespace

struct Engine::Dictionary {
    std::vector<Node> nodes{1};
    std::unordered_map<std::string, Candidates> shortcuts;

    // One edge per syllable avoids expanding all possible mixtures of full
    // syllables and initials in the dictionary. Rows are sorted by spelling.
    bool add(std::string_view code, Candidate word) {
        if (code.empty() || code.size() > 128 || word.text.empty()) return false;
        if (code.front() == '@') {
            shortcuts[std::string(code.substr(1))].push_back(std::move(word));
            return true;
        }
        std::size_t node = 0;
        while (true) {
            auto space = code.find(' ');
            auto syllable = code.substr(0, space);
            if (syllable.empty() || syllable.find_first_not_of("abcdefghijklmnopqrstuvwxyz") !=
                                        std::string_view::npos) return false;
            auto& children = nodes[node].children;
            if (children.empty() || children.back().syllable != syllable) {
                if (!children.empty() && children.back().syllable > syllable) return false;
                node = nodes.size();
                children.push_back({std::string(syllable), node});
                nodes.emplace_back();
            } else {
                node = children.back().next;
            }
            if (space == std::string_view::npos) break;
            code.remove_prefix(space + 1);
        }
        nodes[node].words.push_back(std::move(word));
        return true;
    }

    bool read(std::istream& input) {
        std::string line;
        constexpr std::string_view header = "EEVEE-PINYIN-1\t";
        std::size_t count;
        if (!std::getline(input, line) || line.compare(0, header.size(), header) != 0 ||
            !parseNumber(std::string_view(line).substr(header.size()), count) || count == 0)
            return false;
        for (std::size_t i = 0; i < count; ++i) {
            if (!std::getline(input, line)) return false;
            std::string_view row(line);
            auto tab = row.find('\t');
            if (tab == row.npos) return false;
            auto code = row.substr(0, tab);
            row.remove_prefix(tab + 1);
            tab = row.find('\t');
            int score;
            if (tab == row.npos || !parseNumber(row.substr(0, tab), score) ||
                score < -10000 || score > 10000 ||
                !add(code, {score, std::string(row.substr(tab + 1))})) return false;
        }
        for (auto& node : nodes) std::sort(node.words.begin(), node.words.end(), better);
        return nodes.size() > 1;
    }

    // Match one word starting at this position, then reuse the best already
    // decoded suffixes. An apostrophe forces a boundary even inside a word.
    void match(std::string_view input, std::size_t pos, std::size_t node, int penalty,
               const std::vector<Candidates>& suffixes, Candidates& results, std::size_t limit) const {
        if (pos < input.size() && input[pos] == '\'') ++pos;
        const auto& tails = suffixes[pos];
        if (!tails.empty()) {
            for (const auto& word : nodes[node].words) {
                int base = word.score - penalty;
                if (results.size() == limit && base + tails.front().score < results.back().score)
                    break;
                for (const auto& tail : tails) {
                    int score = base + tail.score;
                    if (results.size() == limit && score < results.back().score) break;
                    offer(results, {score, word.text + tail.text}, limit);
                }
            }
        }
        if (pos == input.size()) return;
        auto rest = input.substr(pos);
        const auto& edges = nodes[node].children;
        auto first = std::lower_bound(edges.begin(), edges.end(), rest.front(),
            [](const Edge& edge, char key) { return edge.syllable.front() < key; });
        for (auto edge = first; edge != edges.end() && edge->syllable.front() == rest.front(); ++edge) {
            std::string_view syllable(edge->syllable);
            if (rest.substr(0, syllable.size()) == syllable)
                match(input, pos + syllable.size(), edge->next, penalty, suffixes, results, limit);
            // Prefer complete syllables, then an unfinished last syllable,
            // then initials. Also allow zh/ch/sh as two-letter initials.
            if (syllable.size() > 1)
                match(input, pos + 1, edge->next, penalty + 440, suffixes, results, limit);
            if (rest.size() > 1 && rest.size() < syllable.size() &&
                syllable.substr(0, rest.size()) == rest)
                match(input, input.size(), edge->next, penalty + 360, suffixes, results, limit);
            if (rest.size() > 2 && syllable.size() > 2 && syllable[1] == 'h' &&
                syllable.substr(0, 2) == rest.substr(0, 2))
                match(input, pos + 2, edge->next, penalty + 390, suffixes, results, limit);
        }
    }
};

bool Engine::load(const std::string& directory) {
    std::ifstream input(std::filesystem::u8path(directory) / "dictionary.tsv");
    auto dict = std::make_shared<Dictionary>();
    if (!input || !dict->read(input)) return false;
    dictionary_ = std::move(dict);
    return true;
}

std::vector<std::string> Engine::lookup(const std::string& spelling, std::size_t limit) const {
    if (!dictionary_ || !limit) return {};
    auto keys = normalize(spelling);
    if (keys.empty()) return {};
    std::vector<Candidates> suffixes(keys.size() + 1);
    suffixes.back().push_back({0, {}});
    for (std::size_t pos = keys.size(); pos-- > 0;) {
        if (keys[pos] != '\'')
            dictionary_->match(keys, pos, 0, 0, suffixes, suffixes[pos], limit);
    }
    auto& matches = suffixes.front();
    auto shortcut = dictionary_->shortcuts.find(keys);
    if (shortcut != dictionary_->shortcuts.end())
        for (const auto& item : shortcut->second) offer(matches, item, limit);
    std::vector<std::string> result;
    for (auto& item : matches) result.push_back(std::move(item.text));
    return result;
}

} // namespace eevee
