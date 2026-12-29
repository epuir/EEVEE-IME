#pragma once
#include <algorithm>
#include <initializer_list>
#include <map>
#include <set>
#include <string>
#include <utility>

namespace eesheets {
constexpr int lastRow=1048576, lastColumn=16384;
struct Range {
    int row=1, col=1, height=1, width=1;
    int size() const { return height*width; }
    bool fits(int h,int w) const {
        return h>0 && h<=500 && w>0 && w<=64 && h*w<=8000 &&
            row>0 && row<=lastRow-h+1 && col>0 && col<=lastColumn-w+1 &&
            (size()==1 || (height>=h && width>=w));
    }
};

inline std::string column(int number) {
    std::string result;
    while (number>0) {
        --number;
        result.insert(result.begin(),char('A'+number%26));
        number/=26;
    }
    return result;
}
inline bool letter(char c) { return (c>='A' && c<='Z') || (c>='a' && c<='z'); }
inline bool digit(char c) { return c>='0' && c<='9'; }
inline char upper(char c) { return c>='a' && c<='z' ? c-32 : c; }

// Parse the complete expression without evaluating it. Only cell references
// may be shifted. String literals, including doubled quotes, are opaque.
class Formula {
    const std::string text;
    std::string out;
    size_t at=0;
    int dr=0, dc=0;

    char next() const { return at<text.size() ? text[at] : 0; }
    void spaces() { while (next()==' ') ++at; }
    bool eat(char c) {
        if (next()!=c) return false;
        ++at; out+=c; return true;
    }
    bool cell(int &r,int &c) {
        const bool fixedColumn=eat('$');
        r=0; c=0;
        while (letter(next())) {
            c=c*26+upper(text[at++])-'A'+1;
            if (c>lastColumn) return false;
        }
        if (!c) return false;
        if (!fixedColumn) c+=dc;
        if (c<1 || c>lastColumn) return false;
        out+=column(c);
        const bool fixedRow=eat('$');
        if (next()=='0') return false;
        while (digit(next())) {
            r=r*10+text[at++]-'0';
            if (r>lastRow) return false;
        }
        if (!r) return false;
        if (!fixedRow) r+=dr;
        if (r<1 || r>lastRow) return false;
        out+=std::to_string(r);
        return true;
    }
    bool quoted() {
        const size_t begin=at++;
        while (at<text.size()) {
            if (text[at++]!='"') continue;
            if (next()=='"') { ++at; continue; }
            out+=text.substr(begin,at-begin);
            return true;
        }
        return false;
    }
    bool number() {
        const size_t begin=at;
        while (digit(next())) ++at;
        bool hasDigit=at>begin;
        if (next()=='.') {
            ++at;
            hasDigit|=digit(next());
            while (digit(next())) ++at;
        }
        if (!hasDigit) return false;
        if (next()=='e' || next()=='E') {
            ++at;
            if (next()=='+' || next()=='-') ++at;
            if (!digit(next())) return false;
            int exponent=0;
            while (digit(next())) {
                exponent=exponent*10+text[at++]-'0';
                if (exponent>308) return false;
            }
        }
        if (at-begin>310) return false;
        out+=text.substr(begin,at-begin);
        return true;
    }
    static bool aggregate(const std::string &name) {
        static const std::set<std::string> names={"SUM","PRODUCT","SUMPRODUCT","AVERAGE","MIN","MAX",
            "COUNT","COUNTA","MEDIAN","STDEV","STDEVP","VAR","VARP","AND","OR","CONCAT"};
        return names.count(name)!=0;
    }
    static bool rangeArgument(const std::string &name,int index) {
        if (aggregate(name)) return true;
        if (name=="COUNTBLANK" || name=="COUNTIF") return index==0;
        if (name=="COUNTIFS") return index%2==0;
        if (name=="SUMIF" || name=="AVERAGEIF") return index==0 || index==2;
        if (name=="SUMIFS" || name=="AVERAGEIFS" || name=="MAXIFS" || name=="MINIFS") return !index || index%2==1;
        if (name=="MATCH" || name=="VLOOKUP" || name=="HLOOKUP") return index==1;
        return name=="TEXTJOIN" && index>=2;
    }
    bool function(const std::string &name,int depth) {
        static const std::map<std::string,std::pair<int,int>> allowed=[]{
            std::map<std::string,std::pair<int,int>> result;
            auto group=[&](int lo,int hi,std::initializer_list<const char *> names) {
                for (auto name:names) result[name]={lo,hi};
            };
            group(0,0,{"NOW","TODAY","RAND","TRUE","FALSE","PI"});
            group(1,1,{"ABS","INT","SQRT","EXP","LN","LOG10","SIGN","NOT","ISBLANK","ISNUMBER","ISTEXT",
                "ISERROR","DATEVALUE","YEAR","MONTH","DAY","HOUR","MINUTE","SECOND","VALUE","LEN","TRIM",
                "CLEAN","UPPER","LOWER","PROPER","COUNTBLANK","UNICHAR","UNICODE"});
            group(2,2,{"ROUND","ROUNDUP","ROUNDDOWN","MOD","CEILING","FLOOR","POWER","IFERROR","IFNA",
                "EXACT","RANDBETWEEN","DAYS","EDATE","EOMONTH","COUNTIF","TEXT","REPT"});
            group(3,3,{"DATE","TIME","MID"});
            group(4,4,{"REPLACE"});
            group(1,2,{"TRUNC","LOG","WEEKDAY","WEEKNUM","LEFT","RIGHT"});
            group(2,3,{"IF","FIND","SEARCH","SUMIF","AVERAGEIF","MATCH"});
            group(3,4,{"SUBSTITUTE","VLOOKUP","HLOOKUP"});
            group(3,5,{"PMT","PV","FV","NPER"});
            group(4,6,{"IPMT","PPMT"});
            group(3,6,{"RATE"});
            group(1,255,{"CONCATENATE"});
            group(2,254,{"COUNTIFS"});
            group(3,254,{"TEXTJOIN"});
            group(3,255,{"SUMIFS","AVERAGEIFS","MAXIFS","MINIFS"});
            return result;
        }();
        auto found=allowed.find(name);
        if (found==allowed.end() && !aggregate(name)) return false;
        auto count=found==allowed.end() ? std::make_pair(1,255) : found->second;
        out+=name;
        if (!eat('(')) return false;
        spaces();
        if (count.second==0) return eat(')');
        int args=0;
        do {
            if (args>=count.second || !expression(depth+1,rangeArgument(name,args))) return false;
            ++args;
        } while (eat(','));
        if (name=="COUNTIFS" && args%2) return false;
        if (count.first==3 && count.second==255 && !(args%2)) return false;
        return args>=count.first && eat(')');
    }
    bool expression(int depth,bool range) {
        if (depth>48) return false;
        for (;;) {
            spaces();
            while (eat('+') || eat('-')) { spaces(); range=false; }
            if (eat('(')) {
                if (!expression(depth+1,false) || !eat(')')) return false;
            } else if (next()=='"') {
                if (!quoted()) return false;
            } else if (digit(next()) || next()=='.') {
                if (!number()) return false;
            } else if (letter(next()) || next()=='$') {
                size_t start=at;
                std::string name;
                while (letter(next()) || digit(next())) name+=upper(text[at++]);
                if (next()=='(') {
                    if (!function(name,depth)) return false;
                } else if (name=="TRUE" || name=="FALSE") out+=name;
                else {
                    at=start;
                    int r,c;
                    if (!cell(r,c)) return false;
                    spaces();
                    if (eat(':')) {
                        spaces();
                        if (!range || !cell(r,c)) return false;
                        spaces();
                        return next()==',' || next()==')';
                    }
                }
            } else return false;
            spaces();
            if (eat('%')) spaces();
            if (!next() || next()==',' || next()==')') return true;
            if (eat('<')) { if (!eat('=')) eat('>'); }
            else if (eat('>')) eat('=');
            else if (!(eat('+') || eat('-') || eat('*') || eat('/') || eat('^') || eat('&') || eat('='))) return false;
            range=false;
        }
    }
public:
    explicit Formula(std::string source):text(std::move(source)) {}
    std::string translated(int down,int right) {
        dr=down; dc=right;
        for (unsigned char ch:text) if (ch<32 || ch==127) return {};
        return eat('=') && expression(0,false) && at==text.size() ? out : std::string();
    }
    bool address(Range &range) {
        range=Range{};
        if (!cell(range.row,range.col)) return false;
        if (eat(':')) {
            int endRow,endColumn;
            if (!cell(endRow,endColumn)) return false;
            range.height=endRow-range.row+1;
            range.width=endColumn-range.col+1;
        }
        return at==text.size() && range.fits(range.height,range.width);
    }
};

inline bool testFormulas() {
    Range r;
    if (!Formula("D2:D13").address(r) || r.col!=4 || r.row!=2 || r.height!=12 || r.width!=1 ||
        !Formula("$XFD$1048576").address(r) || r.fits(2,1) || !Formula("A1:P500").address(r)) return false;
    for (auto s:{"A0","A1048577","XFE1","A1:B0","B2:A1","A1 Q2","A1:BM2","A1:Q500","A1:A501","A1:B2,C3","Sheet1!A1"})
        if (Formula(s).address(r)) return false;
    if (Formula("=IF(B2>0, ROUND(B2*$C$1,2),\"A1\")").translated(3,1)!="=IF(C5>0,ROUND(C5*$C$1,2),\"A1\")" ||
        Formula("=sum(A1:$B$9)+$A3+B$1").translated(1,2)!="=SUM(C2:$B$9)+$A4+D$1" ||
        Formula("=SUMIF(A1:A2,\"a\"\"b\",B1:B2)").translated(0,0).empty() ||
        !Formula("=A1").translated(-1,0).empty() || !Formula("=XFD1").translated(0,1).empty()) return false;
    for (auto s:{"=","=A:A","=A1:B2","=SUM(A1:B2+1)","=A1 B2","=A1:A2!A3","=Table[Field]","=[Book]S!A1",
                 "=HYPERLINK(\"x\")","=WEBSERVICE(\"x\")","=INDIRECT(A1)","=OFFSET(A1,0,0)","=EXEC(A1)","=CALL(A1)",
                 "=FOO|A1!A2","=SUM(A1);X","=SUM(A1,)","=IF(1)","=1.2e","=1e399","=SUM(A0)","=SUM()",
                 "=ROUND(1)","=B2#","=@B2","=B2\nA1","=\"unterminated","=12345+","=A1:","=SUM(1,A1:B2)*"})
        if (!Formula(s).translated(0,0).empty()) return false;
    return Formula("="+std::string(52,'(')+"A1"+std::string(52,')')).translated(0,0).empty();
}
}
