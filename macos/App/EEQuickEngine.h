#pragma once
#include "EEQuickGrammar.h"
#include <charconv>
#include <filesystem>
#include <fstream>
#include <unordered_set>

namespace eevee::quick {
// Keep field-dependent results out of the shared page cache. The most recent
// topic wins, even if an older sentence contains a different clue.
inline bool hasContextRule(std::string_view key) {
    return key=="gj" || key=="zhyb" || key=="kyxskjjm";
}
inline std::string contextWord(std::string_view key,std::string_view prefix) {
    if (prefix.empty() || !hasContextRule(key)) return {};
    size_t last=0;
    std::string result;
    auto topic=[&](const char *word,std::initializer_list<const char *> hints) {
        for (const auto *hint:hints) {
            auto position=prefix.rfind(hint);
            if (position!=prefix.npos && position>=last) { last=position; result=word; }
        }
    };
    if (key=="gj") {
        topic("股价",{"股","行情","大盘","证券"});
        topic("国家",{"国际","出国","世界","旅游","国旗"});
    } else if (key=="zhyb") topic("最后一把",{"打游戏","排位","开黑","队友"});
    else if (key=="kyxskjjm") topic("可以显示快捷键吗",{"UI","ui","界面","菜单","工具栏","按键"});
    return result;
}
// Only explore edits at the first mismatch. The caller permits at most two
// operations, so even unrelated long spellings need no distance matrix.
inline int edits(std::string_view a, std::string_view b, int remaining) {
    if (remaining<0 || remaining>2 || a.size()>b.size()+remaining || b.size()>a.size()+remaining) return 3;
    size_t same=0;
    while (same<a.size() && same<b.size() && a[same]==b[same]) ++same;
    a.remove_prefix(same);
    b.remove_prefix(same);
    if (a.empty() || b.empty()) return int(a.size()+b.size());
    if (!remaining) return 3;
    int best=edits(a.substr(1),b.substr(1),remaining-1);
    if (best && a.size()>1 && b.size()>1 && a[0]==b[1] && a[1]==b[0])
        best=std::min(best,edits(a.substr(2),b.substr(2),remaining-1));
    if (best) best=std::min(best,edits(a.substr(1),b,remaining-1));
    if (best) best=std::min(best,edits(a,b.substr(1),remaining-1));
    return std::min(3,best+1);
}

struct Word {
    std::string text, full;
    std::array<uint8_t,12> ends{};
    size_t count=0;
    int score=0;
    bool common=false;

    bool append(const std::string& sound) {
        if (!letters(sound) || full.size()+sound.size()>48 || count>=ends.size()) return false;
        full+=sound;
        ends[count++]=uint8_t(full.size());
        return true;
    }
    bool swapped(std::string_view raw) const {
        if (full.size()!=raw.size()) return false;
        size_t i=0;
        while (i<raw.size() && raw[i]==full[i]) ++i;
        return i+1<raw.size() && raw[i+1]==full[i] && raw[i]==full[i+1] &&
            raw.substr(i+2)==std::string_view(full).substr(i+2);
    }

    enum Match { None, Exact, Missing };
    Match match(std::string_view raw, bool strict, bool partial) const {
        if (raw.size()<count || raw.size()>full.size() || (strict && raw.size()!=count)) return None;
        if (raw.size()==full.size()) return raw==full ? Exact : None;
        // Each bit is a reachable key offset. Try all syllable boundaries
        // without expanding the dictionary into all possible abbreviations.
        uint64_t ok=1, missed=0;
        for (size_t n=0;n<count;++n) {
            size_t begin=n ? ends[n-1] : 0;
            auto sound=std::string_view(full).substr(begin,ends[n]-begin);
            uint64_t next=0, one=0;
            for (size_t i=n;i<raw.size() && ((ok|missed)>>i);++i) {
                uint64_t bit=uint64_t{1}<<i;
                if (!((ok|missed)&bit) || raw[i]!=sound[0]) continue;
                auto rest=raw.substr(i);
                uint64_t choices=bit<<1;
                if (sound.size()>=2 && sound[1]=='h' && rest.substr(0,2)==sound.substr(0,2)) choices|=bit<<2;
                if (rest.substr(0,sound.size())==sound) choices|=bit<<sound.size();
                if (ok&bit) next|=choices;
                if (missed&bit) one|=choices;
                if (!partial || !(ok&bit) || sound.size()<3 || rest.size()+1<sound.size()) continue;
                size_t k=1;
                while (k+1<sound.size() && rest[k]==sound[k]) ++k;
                if (rest.substr(k,sound.size()-k-1)==sound.substr(k+1)) one|=bit<<(sound.size()-1);
            }
            ok=next;
            missed=one;
            if (!(ok|missed)) return None;
        }
        uint64_t done=uint64_t{1}<<raw.size();
        return ok&done ? Exact : missed&done ? Missing : None;
    }
};

class Engine {
    Grammar grammar;
    Readings readings;
    std::unordered_set<std::string> syllables, shortcuts;
    std::array<std::vector<Word>,26> groups;
    // Only immutable dictionary entries live here. User choices and the
    // previous field's text must never be cached with the ordinary page.
    std::unordered_map<std::string,Word> chatWords;
    std::unordered_map<std::string,std::vector<std::string>> preferred, continuations;
    size_t longest=0;

    bool readChat(const std::filesystem::path& root) {
        std::ifstream file(root/"SharedChat.tsv");
        if (!file) return true; // Older portable dictionaries still work.
        std::string line;
        while (std::getline(file,line)) {
            std::istringstream row(line);
            std::string kind, word;
            if (!(row>>kind>>word)) return false;
            if (kind=="N") {
                auto& values=continuations[word];
                longest=std::max(longest,word.size());
                for (std::string text;row>>text;) if (values.size()<8) values.push_back(text);
                if (values.empty()) return false;
            } else if (kind=="R" || kind=="W") {
                Word entry;
                entry.text=word;
                for (std::string sound;row>>sound;) if (!entry.append(sound)) return false;
                if (!entry.count || entry.count*3!=word.size()) return false;
                if (kind=="W") preferred[entry.full].push_back(word);
                chatWords.emplace(word,std::move(entry));
            } else return false;
        }
        return !file.bad();
    }

    bool read(const std::filesystem::path& root) {
        std::ifstream keys(root/"readings.tsv"), syntax(root/"grammar.txt"), common(root/"everyday.txt"),
            dictionary(root/"dictionary.tsv");
        if (!keys || !syntax || !common || !dictionary) return false;
        Readings& table=readings;
        std::string line;
        while (std::getline(keys,line)) {
            if (line.empty() || line[0]=='#') continue;
            std::istringstream row(line);
            std::string han;
            if (!(row>>han) || han.size()!=3) return false;
            auto& codes=table[han];
            for (std::string sound;row>>sound;) {
                if (!letters(sound) || sound.size()>7) return false;
                syllables.insert(sound);
                codes.push_back(sound);
            }
            if (codes.empty()) return false;
        }
        if (syllables.empty() || keys.bad() || !grammar.load(syntax,table)) return false;
        std::unordered_set<std::string> known;
        auto add=[&](const std::string& text) {
            if (text.size()<6 || text.size()>36 || text.size()%3 || known.count(text)) return;
            Word entry;
            entry.text=text;
            entry.common=true;
            for (size_t i=0;i<text.size();i+=3) {
                auto character=text.substr(i,3);
                auto f=table.find(character);
                if (f==table.end()) return;
                auto& sounds=f->second;
                auto has=[&](const char *part){ return text.find(part)!=text.npos; };
                const char *special=character=="行" && !has("银行") ? "xing" :
                    character=="觉" && has("睡觉") ? "jiao" : character=="乐" && has("音乐") ? "yue" :
                    character=="重" && !has("重新") && !has("重启") && !has("重庆") ? "zhong" :
                    character=="长" && has("时间") ? "chang" : nullptr;
                if (!entry.append(special && std::find(sounds.begin(),sounds.end(),special)!=sounds.end()
                                    ? std::string(special) : sounds.front())) return;
            }
            known.insert(text);
            groups[entry.full.front()-'a'].push_back(std::move(entry));
        };
        while (std::getline(common,line)) {
            if (line.empty() || line[0]=='#') continue;
            std::istringstream row(line);
            for (std::string text;row>>text;) add(text);
        }
        if (known.empty() || common.bad()) return false;
        auto combine=[&](const char *prefixes,const char *suffixes) {
            std::istringstream left(prefixes);
            for (std::string a;left>>a;) {
                std::istringstream right(suffixes);
                for (std::string b;right>>b;) add(a+b);
            }
        };
        combine("帮我 麻烦你 请帮我 给我 麻烦帮我",
            "看一下 查一下 试一下 优化一下 修复一下 修改一下 解决一下 处理一下 调整一下 更新一下 安装一下 测试一下 生成一下 运行一下 解释一下 翻译一下 分析一下 总结一下 检查一下 确认一下");
        combine("打开 关闭 重启 更新 安装 下载 重新打开 帮我打开 帮我关闭",
            "微信 浏览器 联想浏览器 支付宝 输入法 伊布输入法 任务中心 电脑 软件");
        combine("今天 明天 晚上 下午 周末 今天晚上 明天晚上","见 有空吗 一起吃饭 一起吃饭吗 去哪里 几点下班 要上班吗");
        combine("我想 我想要 我要 我们一起 我们去 一起","吃饭 喝水 喝咖啡 出去玩 回家 休息 睡觉 看电影 打游戏");

        // Reuse the portable dictionary. The log-probability cutoff matches
        // the Windows frequent-word threshold (300 in a corpus of 1e8).
        constexpr std::string_view header="EEVEE-PINYIN-1\t";
        if (!std::getline(dictionary,line) || line.compare(0,header.size(),header)!=0) return false;
        size_t rows=0;
        auto count=std::from_chars(line.data()+header.size(),line.data()+line.size(),rows);
        if (count.ec!=std::errc{} || count.ptr!=line.data()+line.size() || !rows || rows>1000000) return false;
        for (size_t i=0;i<rows;++i) {
            if (!std::getline(dictionary,line)) return false;
            auto tab=line.find('\t'), second=line.find('\t',tab+1);
            if (tab==line.npos || !tab || second==line.npos) return false;
            if (line[0]=='@') {
                shortcuts.insert(line.substr(1,tab-1));
                add(line.substr(second+1));
                continue;
            }
            if (line.size()-second-1<6 || line.size()-second-1>36) continue;
            Word entry;
            auto n=std::from_chars(line.data()+tab+1,line.data()+second,entry.score);
            if (n.ec!=std::errc{} || n.ptr!=line.data()+second) return false;
            if (entry.score < -1272) continue;
            entry.text=line.substr(second+1);
            if (known.count(entry.text)) continue;
            std::istringstream sounds(line.substr(0,tab));
            for (std::string sound;sounds>>sound;) if (!entry.append(sound)) return false;
            if (entry.count<2 || entry.count*3!=entry.text.size()) continue;
            groups[entry.full.front()-'a'].push_back(std::move(entry));
        }
        for (auto& list:groups)
            std::stable_sort(list.begin(),list.end(),[](const Word& a,const Word& b){
                return a.common!=b.common ? a.common : a.score>b.score;
            });
        return true;
    }

    bool fullyTyped(const std::string& key) const {
        std::array<bool,41> possible{};
        possible[0]=true;
        for (size_t i=0;i<key.size();++i) if (possible[i]) {
            for (size_t n=1;n<=7 && i+n<=key.size();++n)
                if ((n>1 || key[i]=='a' || key[i]=='o' || key[i]=='e') && syllables.count(key.substr(i,n))) possible[i+n]=true;
        }
        return possible[key.size()];
    }

public:
    using Page=std::vector<std::string>;
    bool load(const std::string& directory) {
        Engine next;
        auto root=std::filesystem::u8path(directory);
        if (!next.read(root) || !next.readChat(root)) return false;
        *this=std::move(next);
        return true;
    }
    std::string sentence(const std::string& key, bool strict=false) const { return grammar.parse(key,strict); }

    // Derive an abbreviation only if each syllable can be aligned with
    // what was actually typed. Never guess a polyphone or learn a typo.
    std::string abbreviation(const std::string& key,const std::string& word) const {
        if (word.size()<6 || word.size()>18 || word.size()%3 || key.size()>42 || !letters(key)) return {};
        std::unordered_map<size_t,std::string> paths{{0,{}}};
        for (size_t i=0;i<word.size();i+=3) {
            auto it=readings.find(word.substr(i,3));
            if (it==readings.end()) return {};
            std::unordered_map<size_t,std::string> next;
            for (const auto& path:paths) for (const auto& sound:it->second) {
                size_t start=path.first;
                if (start==key.size() || key[start]!=sound.front()) continue;
                auto add=[&](size_t n) { next.emplace(start+n,path.second+sound.front()); };
                add(1);
                if (!key.compare(start,sound.size(),sound)) add(sound.size());
                if (sound.size()>1 && sound[1]=='h' && start+1<key.size() && key[start+1]=='h') add(2);
            }
            paths=std::move(next);
        }
        auto match=paths.find(key.size());
        return match!=paths.end() && !syllables.count(match->second) && !shortcuts.count(match->second)
            ? match->second : std::string{};
    }

    Page predict(std::string_view prefix) const {
        for (size_t n=std::min(prefix.size(),longest);n>0;--n) {
            auto it=continuations.find(std::string(prefix.substr(prefix.size()-n)));
            if (it!=continuations.end()) return it->second;
        }
        return {};
    }
    std::string linked(const std::string& key,std::string_view prefix,bool strict=false) const {
        if (key.empty() || key.size()>40 || !letters(key) || shortcuts.count(key)) return {};
        for (const auto &word:predict(prefix)) {
            auto it=chatWords.find(word);
            if (it!=chatWords.end() && it->second.match(key,strict,false)==Word::Exact &&
                (key==it->second.full || (!syllables.count(key) && !preferred.count(key)))) return word;
        }
        return {};
    }

    Page rank(const std::string& key, bool strict, bool locked, Page page) const {
        if (locked || key.size()<2 || key.size()>40 || !letters(key) || shortcuts.count(key)) return page;
        auto parsed=sentence(key,strict);
        auto offer=[&](const std::string& text,size_t place) {
            if (text.empty()) return;
            auto old=std::find(page.begin(),page.end(),text);
            if (old!=page.end()) {
                if (size_t(old-page.begin())<=place) return;
                page.erase(old);
            }
            page.insert(page.begin()+std::min(page.size(),place),text);
        };
        // A whole familiar phrase is stronger than an unrelated syntactic
        // construction with the same initials (e.g. wmmtj).
        bool familiar=false;
        if (strict || !syllables.count(key)) {
            bool fuzzy=!strict && key.size()>=5 && key.find_first_of("aeiouv")!=key.npos;
            const Word *exact=nullptr, *other=nullptr, *near=nullptr, *mixed=nullptr;
            auto& group=groups[key[0]-'a'];
            int cost=3;
            for (auto& entry:group) {
                if (!entry.common && key.size()<4) break;
                bool partial=fuzzy && entry.common && !mixed && key.size()>=6 && key.size()>=entry.count+2 &&
                    entry.full.size()>key.size()+1;
                auto match=entry.match(key,strict,partial);
                if (match==Word::Exact) {
                    if (!exact) exact=&entry;
                    else { other=&entry; break; }
                } else if (fuzzy && !exact) {
                    if (match==Word::Missing) mixed=&entry;
                    int limit=entry.common && key.size()>=8 && entry.full.size()>=7 ? 2 : 1;
                    limit=std::min(limit,cost-1);
                    if (limit<=0) continue;
                    int d=edits(key,entry.full,limit);
                    if (d<=limit) { near=&entry; cost=d; }
                }
            }
            if (!exact && fuzzy && (!near || cost>1 || !near->common)) {
                for (auto& list:groups) {
                    if (&list==&group) continue;
                    for (auto& e:list) {
                        if (!e.common) break;
                        if (edits(key,e.full,1)==1) { near=&e; cost=1; break; }
                    }
                    if (near && cost==1 && near->common) break;
                }
            }
            if (exact) {
                familiar=exact->common;
                offer(exact->text,exact->common ? 0 : 1);
                if (other) offer(other->text,2);
            } else {
                if (near) {
                    bool lead=cost==1 && near->common && near->full[0]==key[0] && (near->swapped(key) || !fullyTyped(key));
                    offer(near->text,lead?0:1);
                }
                if (mixed) offer(mixed->text,2);
            }
        }
        offer(parsed,familiar?1:0);
        if (!strict) {
            auto found=preferred.find(key);
            if (found!=preferred.end())
                for (auto i=found->second.rbegin();i!=found->second.rend();++i) offer(*i,0);
        }
        return page;
    }
};
}
