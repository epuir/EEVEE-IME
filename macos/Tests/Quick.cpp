#include "EEQuickEngine.h"
#include "EEPagingSearch.h"
#include "Engine.hpp"
#include <chrono>
#include <iostream>
#include <stdexcept>
#include <unordered_set>

static void check(bool ok, const std::string& message) {
    if (!ok) throw std::runtime_error(message);
}

int main(int argc, char **argv) try {
    check(argc==2,"Usage: Quick DICTIONARY_DIRECTORY");
    using eevee::quick::edits;
    using eevee::quick::contextWord;
    check(contextWord("gj","这只股票的")=="股价" && contextWord("gj","出国旅游你最想去哪个")=="国家" &&
          contextWord("gj","国际证券")=="股价" && contextWord("gj","股票和国旗")=="国家" &&
          contextWord("zhyb","今晚一起开黑")=="最后一把" &&
          contextWord("kyxskjjm","主要是UI上")=="可以显示快捷键吗" &&
          contextWord("gj","").empty() && contextWord("gj","这个").empty() &&
          contextWord("g'j","股").empty(),"offline contextual choices");
    check(edits("abdc","abcd",1)==1 && edits("abdc","abcd",0)>0 &&
          edits("abccdde","abcde",2)==2 && edits("abf","abg",1)==1 &&
          edits("abcd","bcd",1)==1 && edits("abcdef","acdf",1)>1,"bounded spelling edits");
    eevee::Engine base;
    eevee::quick::Engine quick;
    check(base.load(argv[1]),"portable dictionary unavailable");
    auto first=base.lookup("shi");
    auto wide=eevee::paging::lookup(base,"shi",false,120);
    check(first.size()==60 && wide.words.size()>first.size() &&
          std::find_if(wide.words.begin(),wide.words.end(),[&](const std::string &word){
              return std::find(first.begin(),first.end(),word)==first.end();
          })!=wide.words.end(),"paging did not search past the first dictionary limit");
    auto both=eevee::paging::lookup(base,"nh",true,120);
    auto split=base.lookup("n'h",120);
    check(!split.empty() && both.words.size()>=split.size() &&
          std::equal(split.rbegin(),split.rend(),both.words.rbegin()),"missing separated initials");
    for (const std::string key:{"'n","n'","n''h","na1","a'b","?"})
        check(eevee::paging::lookup(base,key,true,120).words.empty(),"invalid aligned search");
    check(eevee::paging::lookup(base,"xi'an",false,120).words==base.lookup("xi'an",120) &&
          eevee::paging::lookup(base,std::string(129,'a'),false,120).words.empty(),"paging changed explicit boundaries");
    auto start=std::chrono::steady_clock::now();
    check(quick.load(argv[1]),"quick dictionary unavailable");
    check(quick.abbreviation("xingbaomao","星宝猫")=="xbm" &&
        quick.abbreviation("xingbm","星宝猫")=="xbm" &&
        quick.abbreviation("yingbaomao","星宝猫").empty(),"compound initials");
    check(quick.linked("yibu","再往前")=="一步" && quick.linked("yibu","看了")=="一部" &&
        quick.linked("baobao","今天买了")=="包包" && quick.linked("baobao","给你一个")=="抱抱" &&
        quick.linked("zai","下次")=="再" && quick.linked("yibu","看了",true).empty() &&
        quick.linked("yi'bu","看了").empty(),"shared previous-word ranking");
    auto next=quick.predict("我们明天");
    check(!next.empty() && next.front()=="早上" && next.size()<=8 &&
        quick.predict("明天早上").at(0)=="几点" && quick.predict("").empty(),"continual suggestions");
    auto loaded=std::chrono::steady_clock::now();
    check(!quick.load(std::string(argv[1])+"/dictionary.tsv"),"file accepted as dictionary directory");
    size_t total=0;
    auto require=[&](const std::string& key,const std::string& expected,size_t top=1) {
        auto normal=base.lookup(key,8);
        auto page=quick.rank(key,false,false,normal);
        std::string details=key+" expected "+expected+" got";
        for (auto& word:page) details+=" "+word;
        auto found=std::find(page.begin(),page.end(),expected);
        check(found!=page.end() && size_t(found-page.begin())<top,details);
        check(std::unordered_set<std::string>(page.begin(),page.end()).size()==page.size(),"duplicate "+key);
        for (auto& word:normal)
            check(std::find(page.begin(),page.end(),word)!=page.end(),"lost alternative "+key);
        ++total;
    };
    for (std::string pair:{"llq 浏览器","zfb 支付宝","dkwx 打开微信","nhsj 你好世界","dn 电脑",
            "xswl 笑死我了","bingmeishi 冰美式","pofangle 破防了","shekong 社恐","baobao 宝宝",
            "bwkyx 帮我看一下","bwkanyixia 帮我看一下","bwxgyx 帮我修改一下","bwyouhuayixia 帮我优化一下",
            "chongxinaz 重新安装","lianxiangllq 联想浏览器","zywqiehuan 中英文切换","xiexien 谢谢你",
            "ybsrf 伊布输入法","wmmtj 我们明天见","woxhni 我喜欢你","nihaosj 你好世界",
            "nihoa 你好","kiahui 开会","shuruffa 输入法","shuurfa 输入法","xiexei 谢谢","mingitanjian 明天见",
            "nihaoo 你好哦","xi'an 西安","gj 感觉","wx 微信","jtwsyqcfm 今天晚上一起吃饭吗？",
            "clbgwhxhsqm 除了饼干我还喜欢沙琪玛","cldgthxhqkl 除了蛋糕他还喜欢巧克力",
            "clpbwhxhyy 除了跑步我还喜欢游泳","clhcwmyxhhnc 除了红茶我们也喜欢喝奶茶",
            "xzydsngmx 现在用的是哪个模型","gjljnlhsydr 感觉理解能力还是有点弱","whsxhkzc 我还是喜欢烤着吃",
            "nkybcwjm 你可以保存文件吗","zqswsm 之前是为什么","tigaozql 提高准确率",
            "zgmxnljsxwm 这个模型能理解上下文吗","kyxskjjm 可以显示快捷键吗"}) {
        auto split=pair.find(' ');
        require(pair.substr(0,split),pair.substr(split+1));
    }
    for (std::string pair:{"mingtina 明天","qignwen 请问","mihao 你好","nihap 你好",
            "bwkanyixa 帮我看一下","mingitnajian 明天见","shuurffa 输入法","shuruga 输入法","dianhuq 电话","weixni 微信"}) {
        auto split=pair.find(' ');
        require(pair.substr(0,split),pair.substr(split+1),3);
    }
    for (std::string key:{"clbgwhxhbg","clbgwhxhsqmz","whhqkl","wnbnxzkjjm","tigaizql","clbg'whxhsqm"})
        check(quick.sentence(key).empty(),"invalid grammar "+key);
    check(quick.sentence("tigaozql",true).empty() &&
          quick.sentence("nkybcwjm",true)=="你可以保存文件吗","strict initial grammar");
    const eevee::quick::Engine::Page baseline={"原词","备选"};
    check(quick.rank("nihoa",true,false,baseline)==baseline && quick.rank("nihoa",false,true,baseline)==baseline &&
          quick.rank("ni'hoa",false,false,baseline)==baseline && quick.rank("nihoa2",false,false,baseline)==baseline &&
          quick.rank("nkybcwjm",false,true,baseline)==baseline && quick.rank(std::string(41,'g'),false,false,baseline)==baseline,
          "do not override pins, boundaries, nonletters, limits or strict initials");
    check(quick.rank("llq",true,false,baseline).front()=="浏览器","strict initial phrase");
    auto before=std::chrono::steady_clock::now();
    size_t lookups=0;
    for (int pass=0;pass<100;++pass)
        for (auto key:{"llq","nihoa","shuruffa","chongxinaz","nkybcwjm","clbgwhxhsqm","kyxskjjm","tigaizql"}) {
            check(!quick.rank(key,false,false,baseline).empty(),"empty local page");
            ++lookups;
        }
    auto elapsed=std::chrono::duration<double,std::milli>(std::chrono::steady_clock::now()-before).count();
    std::cout<<"Local quick selection: "<<total<<" cases, load "<<std::chrono::duration<double,std::milli>(loaded-start).count()
             <<" ms, mean "<<elapsed/lookups<<" ms/lookup without cache\n";
    return 0;
} catch (const std::exception& error) {
    std::cerr<<error.what()<<'\n';
    return 1;
}
