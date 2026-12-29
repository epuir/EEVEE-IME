#pragma once
#include "EESheetsFormula.h"
#include <array>
#include <cstdint>
#include <vector>

// Small, fixed-content OOXML workbook. Only already previewed scalar values
// enter it. No workbook reader, embedded objects, links, scripts or formula
// evaluation. These helpers are ordinary C++ so they can also run off-device.
namespace eesheets::xlsx {
using Cells=std::vector<std::vector<std::string>>;
inline constexpr std::array<unsigned,9> rgb={
    0xffffff,0x22212b,0xeb394b,0xff922b,0xffd641,0x53b653,0x3083eb,0x9451cd,0x955d40
};
inline constexpr std::array<const char *,9> glyph={
    "⬜","⬛","🟥","🟧","🟨","🟩","🟦","🟪","🟫"
};
inline int pixel(const std::string &value) {
    for (size_t i=0;i<glyph.size();++i) if (value==glyph[i]) return int(i);
    return -1;
}
inline std::string argb(unsigned color) {
    std::string s="FF000000";
    for (int j=7;j>=2;--j) { s[j]="0123456789ABCDEF"[color&15]; color>>=4; }
    return s;
}

inline bool validText(const std::string &s,size_t maximum) {
    // Check XML 1.0 and count the same UTF-16 units as the Cocoa preview.
    if (s.size()>maximum*3) return false;
    size_t units=0;
    for (size_t i=0;i<s.size();) {
        unsigned first=static_cast<unsigned char>(s[i++]);
        int extra=first<128 ? 0 : first>=0xc2 && first<0xe0 ? 1 :
                  first>=0xe0 && first<0xf0 ? 2 : first>=0xf0 && first<=0xf4 ? 3 : -1;
        if (extra<0 || i+extra>s.size()) return false;
        unsigned code=extra ? first & (0x7f>>(extra+1)) : first;
        for (int k=0;k<extra;++k) {
            unsigned c=static_cast<unsigned char>(s[i++]);
            if ((c&0xc0)!=0x80) return false;
            code=(code<<6)|(c&0x3f);
        }
        if ((extra==2 && code<0x800) || (extra==3 && code<0x10000) || code>0x10ffff ||
            code<0x20 || (code>=0x7f && code<=0x9f) || (code>=0xd800 && code<=0xdfff) ||
            code==0xfffe || code==0xffff || (code>=0x2028 && code<=0x202e) || code==0xfeff ||
            (code>=0x200b && code<=0x200f) || (code>=0x2066 && code<=0x2069)) return false;
        units+=code>=0x10000 ? 2 : 1;
        if (units>maximum) return false;
    }
    return true;
}
inline bool escapeMarker(const std::string &s,size_t i) {
    if (i+7>s.size() || s[i]!='_' || upper(s[i+1])!='X' || s[i+6]!='_') return false;
    for (size_t j=i+2;j<i+6;++j) if (!digit(s[j]) && (upper(s[j])<'A' || upper(s[j])>'F')) return false;
    return true;
}
inline std::string escape(const std::string &s) {
    std::string out;
    for (size_t i=0;i<s.size();++i) {
        switch (s[i]) {
            case '&': out+="&amp;"; break;
            case '<': out+="&lt;"; break;
            case '>': out+="&gt;"; break;
            case '_': out+=escapeMarker(s,i) ? "_x005F_" : "_"; break;
            default: out+=s[i];
        }
    }
    return out;
}
inline bool number(const std::string &s) {
    // Long IDs and codes with leading zeroes must round-trip as text. The
    // sheet application only receives ordinary decimal numbers to calculate.
    if (s.empty() || s.size()>17) return false;
    size_t i=(s[0]=='-' || s[0]=='+') ? 1 : 0;
    if (i>=s.size() || !digit(s[i])) return false;
    if (s[i]=='0' && i+1<s.size() && digit(s[i+1])) return false;
    size_t digits=0;
    while (i<s.size() && digit(s[i])) { ++digits; ++i; }
    if (i<s.size() && s[i]=='.') {
        ++i;
        if (i==s.size()) return false;
        while (i<s.size() && digit(s[i])) { ++digits; ++i; }
    }
    return i==s.size() && digits<=15;
}

inline std::string styles(bool art) {
    std::string fonts=R"(<font><sz val="11"/><name val="Calibri"/></font>)";
    std::string fills=R"(<fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill>)";
    std::string cells=R"(<xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>)";
    const size_t n=art ? rgb.size() : 0;
    for (size_t i=0;i<n;++i) {
        auto color=argb(rgb[i]);
        fonts+="<font><sz val=\"10\"/><color rgb=\""+color+"\"/><name val=\"Calibri\"/></font>";
        fills+="<fill><patternFill patternType=\"solid\"><fgColor rgb=\""+color+"\"/><bgColor indexed=\"64\"/></patternFill></fill>";
        cells+="<xf numFmtId=\"0\" fontId=\""+std::to_string(i+1)+"\" fillId=\""+std::to_string(i+2)+
            "\" borderId=\"0\" xfId=\"0\" applyFill=\"1\" applyFont=\"1\" applyAlignment=\"1\">"
            "<alignment horizontal=\"center\" vertical=\"center\"/></xf>";
    }
    return "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">"
        "<fonts count=\""+std::to_string(n+1)+"\">"+fonts+"</fonts>"
        "<fills count=\""+std::to_string(n+2)+"\">"+fills+"</fills>"
        "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>"
        "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>"
        "<cellXfs count=\""+std::to_string(n+1)+"\">"+cells+"</cellXfs>"
        "<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles></styleSheet>";
}

inline std::string worksheet(const Cells &rows,Range origin,bool art,bool formulas) {
    if (rows.empty() || rows.size()>500 || rows.front().empty() || rows.front().size()>64) return {};
    const int h=int(rows.size()),w=int(rows.front().size());
    if (origin.height<1 || origin.width<1 || origin.height>500 || origin.width>64 ||
        !origin.fits(h,w)) return {};
    const std::string a=column(origin.col)+std::to_string(origin.row);
    const std::string b=column(origin.col+w-1)+std::to_string(origin.row+h-1);
    std::string xml="<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">"
        "<dimension ref=\""+a+":"+b+"\"/><sheetViews><sheetView workbookViewId=\"0\" topLeftCell=\""+a+"\""+
        (art ? " showGridLines=\"0\"" : "")+"><selection activeCell=\""+a+"\" sqref=\""+a+"\"/>"
        "</sheetView></sheetViews><sheetFormatPr defaultRowHeight=\"15\"/>"
        "<cols><col min=\""+std::to_string(origin.col)+"\" max=\""+std::to_string(origin.col+w-1)+
        "\" width=\""+(art ? "2.85546875" : "18")+"\" customWidth=\"1\"/></cols><sheetData>";
    size_t total=0;
    for (int r=0;r<h;++r) {
        if (int(rows[r].size())!=w) return {};
        const std::string line=std::to_string(origin.row+r);
        xml+="<row r=\""+line+"\""+(art ? " ht=\"15\" customHeight=\"1\"" : "")+">";
        for (int c=0;c<w;++c) {
            const auto &value=rows[r][c];
            bool isFormula=!value.empty() && value.front()=='=';
            if (!validText(value,isFormula ? 8192 : 32767)) return {};
            total+=value.size();
            if (total>3000000) return {};
            std::string ref=column(origin.col+c)+line;
            xml+="<c r=\""+ref+"\"";
            if (art) {
                int index=pixel(value);
                if (index<0) return {};
                xml+=" s=\""+std::to_string(index+1)+"\" t=\"inlineStr\"><is><t>■</t></is></c>";
                continue;
            }
            if (isFormula) {
                // Only normalized formulas already accepted at preview are
                // eligible. Revalidate immediately before serializing.
                if (Formula(value).translated(0,0)!=value) return {};
                for (size_t i=0;i<value.size();++i) if (escapeMarker(value,i)) return {};
                if (formulas) {
                    xml+="><f>"+escape(value.substr(1))+"</f></c>";
                    continue;
                }
            }
            if (number(value)) {
                xml+=" t=\"n\"><v>"+(value[0]=='+' ? value.substr(1) : value)+"</v></c>";
            } else {
                // Drop the defensive clipboard apostrophe added for text IDs.
                auto literal=(value.size()>2 && value[0]=='\'' && value[1]=='0' && digit(value[2])) ? value.substr(1) : value;
                xml+=" t=\"inlineStr\"><is><t xml:space=\"preserve\">"+escape(literal)+"</t></is></c>";
            }
        }
        xml+="</row>";
        if (xml.size()>12*1024*1024) return {};
    }
    return xml+"</sheetData></worksheet>";
}

// Stored ZIP entries avoid helper processes and temporary XML files. File
// names, content types and relationships are constants, never model output.
inline uint32_t checksum(const std::string &data) {
    static const auto table=[]{
        std::array<uint32_t,256> values{};
        for (uint32_t n=0;n<256;++n) {
            uint32_t c=n;
            for (int i=0;i<8;++i) c=(c&1) ? (c>>1)^0xedb88320u : c>>1;
            values[n]=c;
        }
        return values;
    }();
    uint32_t crc=0xffffffffu;
    for (unsigned char c:data) crc=(crc>>8)^table[(crc^c)&255];
    return crc^0xffffffffu;
}
inline void word(std::string &s,uint32_t n) {
    s.push_back(char(n&255)); s.push_back(char((n>>8)&255));
}
inline void dword(std::string &s,uint32_t n) { word(s,n); word(s,n>>16); }

inline std::string workbook(const Cells &rows,Range origin,bool art,bool formulas=false) {
    std::string sheet=worksheet(rows,origin,art,formulas);
    if (sheet.empty()) return {};
    std::string data,directory;
    uint32_t entries=0;
    auto add=[&](const std::string &name,const std::string &xml) {
        const uint32_t offset=uint32_t(data.size()), length=uint32_t(xml.size());
        std::string common;
        word(common,20); word(common,0); word(common,0); // version, flags, stored
        word(common,0); word(common,33); // 1980-01-01, no identifying metadata
        dword(common,checksum(xml)); dword(common,length); dword(common,length);
        word(common,uint32_t(name.size())); word(common,0);
        dword(data,0x04034b50u);
        data+=common; data+=name; data+=xml;
        dword(directory,0x02014b50u); word(directory,20);
        directory+=common;
        word(directory,0); word(directory,0); word(directory,0);
        dword(directory,0); dword(directory,offset);
        directory+=name;
        ++entries;
    };
    add("[Content_Types].xml",
        R"(<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">)"
        R"(<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>)"
        R"(<Default Extension="xml" ContentType="application/xml"/>)"
        R"(<Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>)"
        R"(<Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>)"
        R"(<Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>)"
        R"(</Types>)");
    add("_rels/.rels",
        R"(<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">)"
        R"(<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>)"
        R"(</Relationships>)");
    add("xl/workbook.xml",
        R"(<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">)"
        R"(<bookViews><workbookView activeTab="0"/></bookViews><sheets><sheet name="EEVEE" sheetId="1" r:id="rId1"/></sheets>)"
        R"(<calcPr calcId="0" fullCalcOnLoad="1"/></workbook>)");
    add("xl/_rels/workbook.xml.rels",
        R"(<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">)"
        R"(<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>)"
        R"(<Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>)"
        R"(</Relationships>)");
    add("xl/styles.xml",styles(art));
    add("xl/worksheets/sheet1.xml",sheet);
    const uint32_t offset=uint32_t(data.size());
    data+=directory;
    dword(data,0x06054b50u); word(data,0); word(data,0);
    word(data,entries); word(data,entries);
    dword(data,uint32_t(directory.size())); dword(data,offset); word(data,0);
    return data;
}

inline bool testWorkbook() {
    const Cells values={{"标识","金额","公式"},{"'0012","-12.5","=IF(E4<0,E4*2,0)"}};
    const Range to{3,4,1,1};
    auto text=workbook(values,to,false), live=workbook(values,to,false,true);
    if (text.substr(0,4)!="PK\x03\x04" || text.find("<f>")!=std::string::npos || text.find(">0012</t>")==std::string::npos ||
        text.find("<v>-12.5</v>")==std::string::npos || live.find("<f>IF(E4&lt;0,E4*2,0)</f>")==std::string::npos ||
        live.find("ref=\"D3:F4\"")==std::string::npos || live.find("TargetMode=")!=std::string::npos ||
        live.find("vbaProject")!=std::string::npos || checksum("123456789")!=0xcbf43926u) return false;
    auto image=workbook({{"⬜","🟥"},{"⬛","🟧"}},Range{},true);
    if (image.find("FFEB394B")==std::string::npos || image.find("showGridLines=\"0\"")==std::string::npos ||
        image.find("r=\"B2\" s=\"4\"")==std::string::npos || image.find("<f>")!=std::string::npos) return false;
    for (const auto &bad:{"=WEBSERVICE(A1)","=HYPERLINK(A1)","=DDE(A1)","=RUN(A1)","=SHEET!B2","=A1|test",
                          "=\"_x0041_\"","=A1\n","a\tb","\xEF\xBF\xBE","\xF0\x80\x80\x80"})
        if (!workbook({{bad}},Range{},false,true).empty()) return false;
    return workbook({{"a","b"},{"a"}},Range{},false).empty() &&
        workbook({{"a","b"}},Range{1,lastColumn,1,1},false).empty() &&
        workbook({{"a"}},Range{},true).empty() &&
        !number("0012") && !number("1234567890123456") && !number("1+2") &&
        escape("<alpha>&_x0001_")=="&lt;alpha&gt;&amp;_x005F_x0001_";
}
}
