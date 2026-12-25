#pragma once
#include "FieldEdit.h"
// Each row carries an optional display label plus the exact value. Copy
// always uses the displayed value. Managed commands insert a paired ticket.
struct CommandChoices {
  struct Row {
    wstring label,value,intro;
    RECT hit={};
    // Wrap on demand only for the selected immutable Console value.
    int wrapWidth=0,lineHeight=0;
    vector<int> ends;
  };
  vector<Row> rows;
  int current=0;
  bool scripts=false;
  vector<wstring> launches;
  bool managed()const{return !launches.empty();}
  // Covers a single preview with no rows as well as a selected alternative.
  // Refuse stale selections rather than returning the raw script on error.
  const wstring* insertion(const wstring& answer)const{
    if(!managed())return &answer;
    if(current<0||current>=int(launches.size())||launches.size()!=max(size_t(1),rows.size())||
       (!rows.empty()&&rows[current].value!=answer))return nullptr;
    return &launches[current];
  }
  bool read(const wstring& wire,wstring& turn,wstring& context,bool console=false){
    bool js=console&&wire.rfind(L"~J\t",0)==0;
    bool detailed=js||wire.rfind(L"~#\t",0)==0;
    if(wire.size()>(js?ConsoleWire::packetLimit:2048)||(!detailed&&wire.rfind(L"~@\t",0)!=0))return false;
    size_t stride=detailed?3:2;
    vector<wstring> parts;
    for(size_t pos=3;parts.size()<3+5*stride;){
      auto end=wire.find(L'\t',pos);
      auto part=wire.substr(pos,end-pos);
      if(js ? !FieldEdit::plain(part) : any_of(part.begin(),part.end(),[](wchar_t c){return c<32;}))return false;
      parts.push_back(move(part));
      if(end==wstring::npos)break;
      pos=end+1;
    }
    // One verified navigation row is already usable while others arrive.
    bool firstLink=parts.size()==2+stride&&!parts[0].empty()&&parts[1].rfind(L"网址 · ",0)==0&&
      (parts[3].rfind(L"https://",0)==0||parts[3].rfind(L"http://",0)==0);
    if((parts.size()<2+(js?1:2)*stride&&!firstLink)||parts.size()>2+5*stride||(parts.size()-2)%stride||parts[1].size()>64||
      (!parts[0].empty()&&(parts[0].size()!=32||!all_of(parts[0].begin(),parts[0].end(),[](wchar_t c){return iswxdigit(c)!=0;}))))return false;
    vector<Row> parsed;
    for(size_t i=2;i<parts.size();i+=stride){
      if(parts[i].size()>30||parts[i+1].empty()||parts[i+1].size()>(js?ConsoleWire::commandLimit:1500))return false;
      if(js&&(parts[i+1].find_first_not_of(L" 　")==wstring::npos||
         any_of(parsed.begin(),parsed.end(),[&](const Row& prev){return prev.value==parts[i+1];})))return false;
      if(detailed&&parts[i+2].size()>48)return false;
      parsed.push_back({parts[i],parts[i+1],detailed?parts[i+2]:L""});
    }
    rows=move(parsed);launches.clear();scripts=js;current=0;turn=parts[0];context=parts[1];return true;
  }
  // A refill may grow this turn, never replace a visible value or renumber it.
  bool extend(const wstring& wire,const wstring& turn,const wstring& answer){
    if(scripts||managed())return false;
    CommandChoices more;wstring id,scope;
    if(turn.empty()||!more.read(wire,id,scope)||turn!=id||more.rows.size()<=rows.size())return false;
    if(current<0||current>=int(more.rows.size())||more.rows[current].value!=answer)return false;
    for(size_t i=0;i<rows.size();i++){
      if(rows[i].value!=more.rows[i].value||rows[i].label!=more.rows[i].label)return false;
    }
    for(size_t i=rows.size();i<more.rows.size();i++)
      for(size_t j=0;j<i;j++)if(more.rows[i].value==more.rows[j].value)return false;
    rows=move(more.rows);return true;
  }
  bool choose(int i,wstring& answer){
    if(i<0||i>=int(rows.size()))return false;
    current=i;answer=rows[i].value;return true;
  }
  int rowAt(POINT pt)const{
    for(int i=0;i<int(rows.size());i++)if(PtInRect(&rows[i].hit,pt))return i;
    return -1;
  }
  bool described()const{
    return any_of(rows.begin(),rows.end(),[](const Row& r){return !r.intro.empty();});
  }
  bool preview()const{
    if(scripts||managed())return true;
    for(const auto& row:rows)if(row.value.size()>(row.label.empty()?23u:16u)||(!row.label.empty()&&!described()))return true;
    return false;
  }
};
