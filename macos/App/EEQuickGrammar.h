#pragma once
#include <algorithm>
#include <array>
#include <cstdint>
#include <istream>
#include <sstream>
#include <string>
#include <string_view>
#include <unordered_map>
#include <vector>

// Typed words and whole-clause rules from src/Grammar.cs. No surrounding
// document, application history or model calls are needed for this ranking.
namespace eevee::quick {
using Readings = std::unordered_map<std::string,std::vector<std::string>>;

inline bool letters(std::string_view key) {
    return !key.empty() && key.find_first_not_of("abcdefghijklmnopqrstuvwxyz")==key.npos;
}

class Grammar {
    struct Form {
        std::string word, role;
        uint64_t tag;
        bool initials;
    };
    struct Slot { uint64_t tags; bool optional; };
    struct Rule {
        int weight;
        bool parallel;
        std::vector<Slot> slots;
    };
    struct Arc { const Form *form; size_t end; };
    std::unordered_map<std::string,std::vector<Form>> forms;
    std::unordered_map<std::string,uint64_t> tags;
    std::vector<Rule> rules;
    size_t longest=0;

    void word(const std::string& text, const std::string& role, const Readings& table) {
        // readings.tsv contains three-byte CJK code points. Retain alternate
        // initials for polyphonic characters without a combinatorial blowup.
        if (text.empty() || text.size()>60 || text.size()%3) return;
        std::vector<std::string> codes{""};
        std::string full;
        for (size_t i=0;i<text.size();i+=3) {
            auto found=table.find(text.substr(i,3));
            if (found==table.end()) return;
            full+=found->second.front();
            std::vector<std::string> next;
            for (auto& prefix:codes) for (auto& sound:found->second) {
                auto key=prefix+sound.front();
                if (next.size()<16 && std::find(next.begin(),next.end(),key)==next.end()) next.push_back(key);
            }
            codes=std::move(next);
        }
        for (auto& key:codes) forms[key].push_back({text,role,tags.at(role),true});
        if (text.size()>=6) forms[full].push_back({text,role,tags.at(role),false});
        longest=std::max(longest,full.size());
    }

    void rule(int weight, const std::string& spec, bool parallel=false) {
        Rule r{weight,parallel,{}};
        std::istringstream row(spec);
        for (std::string token;row>>token;) {
            Slot slot{0,token.back()=='?'};
            if (slot.optional) token.pop_back();
            std::istringstream choices(token);
            for (std::string role;std::getline(choices,role,'|');) {
                auto tag=tags.find(role);
                if (tag!=tags.end()) slot.tags|=tag->second;
            }
            r.slots.push_back(slot);
        }
        rules.push_back(std::move(r));
    }
    void buildRules() {
        const std::string lead="语篇? 时间? 人称? 原因? 情态|正反问? 否定? ";
        const std::string noun="平台|界面|资料|指标|甜点|水果|饭菜|饮料|娱乐";
        for (auto predicate:{"可见动作 指示? 界面|指代","操作 指示? 平台|界面|指代","读写动作 指示? 资料|指代",
            "改良 指示? 指标","改良 技能 能力","观看 娱乐","饮用 饮料","进食 甜点|水果|饭菜","饮食动词 甜点|水果|饭菜|饮料"})
            rule(5,lead+predicate+" 语气?");
        rule(7,lead+"认知 指示? 语言对象|资料 语气?");
        rule(8,"语篇? 指示? 平台 原因? 情态|正反问? 否定? 认知 语言对象|资料 语气?");
        rule(9,"时间? 人称? 轻动 结构 系 疑问 "+noun+" 语气?");
        rule(6,"时间? 人称? 系 原因 语气?");
        rule(7,"时间? 人称? 判断 系? "+noun+" 语气?");
        rule(7,"时间? 人称? 情态? 同行 安排|活动 语气?");
        rule(9,"语篇? 人称? 比较? 喜好? 烹调 持续 食用 语气?");
        for (std::string subject:{"技能 能力","指标","平台","界面","资料"}) {
            auto tail=subject+" 比较? 程度? 评语 语气?";
            rule(7,"语篇? 人称? 判断? 指示? "+tail);
            rule(9,"语篇? 人称? 判断? 指示? 平台 结构 "+tail);
        }
        for (std::string kind:{"甜点","水果","饭菜","饮料","活动","娱乐","平台"}) {
            std::string verb=kind=="饮料"?"饮用? ":kind=="娱乐"?"观看? ":kind=="活动"?"":kind=="平台"?"轻动? ":"进食? ";
            rule(7,"时间? 人称 比较? 喜好 "+verb+kind+" 语气?");
            rule(14,"并列 "+kind+" 范围? 人称? 递进 喜好? "+verb+kind+" 语气?",true);
        }
    }
public:
    bool load(std::istream& input, const Readings& table) {
        for (std::string line;std::getline(input,line);) {
            if (line.empty() || line.front()=='#') continue;
            std::istringstream row(line);
            std::string role;
            if (!(row>>role)) continue;
            if (!tags.count(role)) {
                if (tags.size()>=64) return false;
                tags.emplace(role,uint64_t{1}<<tags.size());
            }
            for (std::string text;row>>text;) word(text,role,table);
        }
        if (forms.empty() || input.bad()) return false;
        buildRules();
        return true;
    }

    std::string parse(const std::string& key, bool strict) const {
        if (key.size()<5 || key.size()>40 || !letters(key)) return {};
        std::array<std::vector<Arc>,40> edges;
        for (size_t i=0;i<key.size();++i) {
            for (size_t n=std::min(longest,key.size()-i);n;--n) {
                auto found=forms.find(key.substr(i,n));
                if (found==forms.end()) continue;
                for (auto& form:found->second) if (!strict || form.initials) edges[i].push_back({&form,i+n});
            }
            if (i==0 && edges[i].empty()) return {};
        }
        std::array<const Form *,40> path{};
        int best=-1, budget=6000;
        std::string result;
        // A partial or budget-exhausted path cannot displace a candidate.
        auto visit=[&](auto&& self,const Rule& r,size_t slot,size_t pos,size_t count,bool initials)->void {
            if (--budget<0) return;
            if (slot<r.slots.size()) {
                auto field=r.slots[slot];
                if (pos<key.size()) for (auto& edge:edges[pos]) {
                    if (budget<=0) return;
                    if (!(edge.form->tag & field.tags)) continue;
                    path[count]=edge.form;
                    self(self,r,slot+1,edge.end,count+1,initials || edge.form->initials);
                }
                if (field.optional) self(self,r,slot+1,pos,count,initials);
                return;
            }
            if (pos!=key.size() || !initials || count<2) return;
            auto tail=path[count-1];
            auto last=tail->role=="语气"?path[count-2]:tail;
            if (r.parallel && path[1]->word==last->word) return;
            bool yesNo=tail->word=="吗" || tail->word=="么";
            int score=r.weight;
            for (size_t i=0;i<count;++i) {
                auto& role=path[i]->role;
                if (yesNo && (role=="原因" || role=="疑问" || role=="正反问")) return;
                if (i && role=="否定" && path[i-1]->role=="情态" && path[i]->word=="不"+path[i-1]->word) return;
                if (role=="人称") score+=2;
                if (role=="正反问") score+=3;
                if (role=="语气" && yesNo) ++score;
                if (role=="范围") --score;
                if (path[i]->word.size()>3 && (role=="操作" || role=="改良" || role=="可见动作" || role=="读写动作")) score+=2;
            }
            if (score<=best) return;
            best=score;
            result.clear();
            for (size_t i=0;i<count;++i) result+=path[i]->word;
        };
        for (auto& r:rules) {
            if (budget<=0) break;
            visit(visit,r,0,0,0,false);
        }
        return result;
    }
};
}
