#include "Engine.hpp"

#include <algorithm>
#include <chrono>
#include <iostream>
#include <stdexcept>
#include <unordered_set>

namespace {

void require(bool passed, const std::string& message) {
    if (!passed) throw std::runtime_error(message);
}

void check(const eevee::Engine& engine, const std::string& spelling, const std::string& first) {
    auto words = engine.lookup(spelling);
    require(!words.empty(), spelling + " had no candidates");
    require(words[0] == first, spelling + " got " + words[0] + ", expected " + first);
    require(words.size() <= 60, spelling + " exceeded the requested page budget");
    std::unordered_set<std::string> unique;
    for (const auto& word : words) {
        require(!word.empty() && word.find_first_of("\r\n\t") == word.npos,
                spelling + " had an invalid output");
        require(unique.insert(word).second, spelling + " repeated " + word);
    }
    auto one = engine.lookup(spelling, 1);
    require(one.size() == 1 && one[0] == first, spelling + " changed its first result");
}

} // namespace

int main(int argc, char** argv) try {
    require(argc == 2, "Usage: pinyin-tests DICTIONARY_DIRECTORY");
    eevee::Engine engine;
    require(engine.lookup("wo").empty(), "unloaded dictionary produced output");
    auto start = std::chrono::steady_clock::now();
    require(engine.load(argv[1]), "unable to load dictionary");
    auto loaded = std::chrono::steady_clock::now();
    require(!engine.load(std::string(argv[1]) + "/dictionary.tsv"), "file accepted as directory");
    for (const std::string keys : {"", " ", "'", "w''o", "wo!", "ni\nhao", "001", "你好"})
        require(engine.lookup(keys).empty(), "invalid input accepted");
    require(engine.lookup(std::string(129, 's')).empty(), "oversized input accepted");
    require(engine.lookup("nihao", 0).empty(), "zero limit ignored");

    check(engine, "wo", "我");
    check(engine, "zhong", "中");
    check(engine, "nihao", "你好");
    check(engine, "nh", "你好");
    check(engine, "n'h", "你好");
    check(engine, "NI'HAO", "你好");
    check(engine, "nih", "你好");
    check(engine, "niha", "你好");
    check(engine, "nhao", "你好");
    check(engine, "zhguo", "中国");
    check(engine, "zhongguo", "中国");
    check(engine, "xi'an", "西安");
    check(engine, "xiexieni", "谢谢你");
    check(engine, "nihaosj", "你好世界");
    check(engine, "woxiangquly", "我想去旅游");
    check(engine, "nihaoshijiewoxiangquly", "你好世界我想去旅游");
    check(engine, "mingtianshangban", "明天上班");
    check(engine, "zhongwenshurufa", "中文输入法");
    check(engine, "srf", "输入法");
    check(engine, "pinyinsrf", "拼音输入法");
    check(engine, "chongqing", "重庆");
    check(engine, "yinyue", "音乐");
    check(engine, "yinhang", "银行");
    check(engine, "nver", "女儿");
    check(engine, "lüxing", "旅行");
    check(engine, "ns2", "NS2");
    const auto page = engine.lookup("shi", 5);
    const auto all = engine.lookup("shi");
    require(page.size() == 5 && all.size() > 10 &&
            std::equal(page.begin(), page.end(), all.begin()), "paging changed candidate order");
    auto elapsed = [](auto since) {
        return std::chrono::duration_cast<std::chrono::milliseconds>(
            std::chrono::steady_clock::now() - since).count();
    };
    auto tests = elapsed(loaded);
    std::cout << "EEVEE pinyin tests passed. Load " << elapsed(start) - tests
              << " ms, checks " << tests << " ms.\n";
    return 0;
} catch (const std::exception& error) {
    std::cerr << error.what() << '\n';
    return 1;
}
