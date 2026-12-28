#pragma once
#include "FieldEdit.h"
#include <unordered_set>
// Each row carries an optional display label plus the exact value. Copy
// always uses the displayed value. Managed commands insert a paired ticket.
struct CommandChoices {
  struct Row {
    wstring label,value,intro;
    RECT hit={};
    // Wrap on demand only for the selected script.
    int wrapWidth=0,lineHeight=0;
    vector<int> ends;
    wstring ticket;
  };
  vector<Row> rows;
  // Store one global selection. The popup only numbers the visible slots.
  // Reserve two transport units for the optional streaming prefix.
  static constexpr int perPage=5,packetUnits=8190,maxRows=packetUnits/3;
  int current=0,wheelRemainder=0;
  int first()const{return current/perPage*perPage;}
  int slot()const{return current%perPage;}
  int visible()const{return min(perPage,int(rows.size())-first());}
  int pages()const{return (int(rows.size())+perPage-1)/perPage;}
  bool paged()const{return int(rows.size())>perPage;}
  int pageTarget(int delta)const{
    int start=first()+delta*perPage;
    return start>=0&&start<int(rows.size())?start:-1;
  }
  int relative(int delta)const{
    int n=int(rows.size());
    return n?(current+n+delta)%n:-1;
  }
  int wheelTarget(int units){
    if(!paged())return -1;
    wheelRemainder+=units;
    int delta=wheelRemainder/WHEEL_DELTA;
    wheelRemainder%=WHEEL_DELTA;
    int page=current/perPage,target=clamp(page-delta,0,pages()-1);
    return target==page?-1:target*perPage;
  }
  int atSlot(int i)const{return i>=0&&i<visible()?first()+i:-1;}
  bool scripts=false,effects=false;
  vector<wstring> launches;
  bool managed()const{return !launches.empty();}
  // Covers a single preview with no rows as well as a selected alternative.
  // Refuse stale selections rather than returning the raw script on error.
  const wstring* insertion(const wstring& answer)const{
    if(!rows.empty()&&(current<0||current>=int(rows.size())||rows[current].value!=answer))return nullptr;
    if(effects){
      if(scripts||rows.size()<2||rows.size()>TerminalWire::maxEffects||launches.size()!=rows.size())return nullptr;
      for(size_t i=0;i<rows.size();++i)
        if(rows[i].ticket.empty()||rows[i].ticket!=launches[i])return nullptr;
    }
    if(!managed())return &answer;
    if(current<0||current>=int(launches.size())||launches.size()!=max(size_t(1),rows.size()))return nullptr;
    return &launches[current];
  }
  // The broker verifies destinations. Reject invalid wire values again
  // before treating a row as an address rather than arbitrary text.
  static bool addressValue(const wstring& value){
    size_t host=value.rfind(L"https://",0)==0?8:value.rfind(L"http://",0)==0?7:0;
    return host&&value.size()>host&&value.find_first_of(L"/?#:@",host)!=host&&
      value.find(L'@',host)>=value.find_first_of(L"/?#",host)&&
      value.find_first_of(L" \\")==wstring::npos&&FieldEdit::plain(value);
  }
  bool read(const wstring& wire,wstring& turn,wstring& context,bool console=false){
    bool js=console&&wire.rfind(L"~J\t",0)==0;
    bool detailed=js||wire.rfind(L"~#\t",0)==0;
    if(wire.size()>(js?ConsoleWire::pagedPacketLimit:packetUnits)||(!detailed&&wire.rfind(L"~@\t",0)!=0))return false;
    // Minimum JS row: three separators plus one code unit of script.
    size_t stride=detailed?3:2,limit=2+(js?ConsoleWire::pagedPacketLimit/4:maxRows)*stride;
    vector<wstring> parts;
    for(size_t pos=3;parts.size()<=limit;){
      auto end=wire.find(L'\t',pos);
      auto part=wire.substr(pos,end-pos);
      if(js ? !FieldEdit::plain(part) : any_of(part.begin(),part.end(),[](wchar_t c){return c<32;}))return false;
      parts.push_back(move(part));
      if(end==wstring::npos)break;
      pos=end+1;
    }
    // A single verified destination needs no conversation history. Keep
    // the normal two-row minimum for ordinary text alternatives.
    bool links=!js&&parts.size()>=2&&parts[1].rfind(L"网址 · ",0)==0;
    bool firstLink=links&&parts.size()==2+stride;
    if((parts.size()<2+(js?1:2)*stride&&!firstLink)||parts.size()>limit||(parts.size()-2)%stride||parts[1].size()>64||
      (!parts[0].empty()&&(parts[0].size()!=32||!all_of(parts[0].begin(),parts[0].end(),[](wchar_t c){return iswxdigit(c)!=0;}))))return false;
    vector<Row> parsed;
    std::unordered_set<wstring> scriptsSeen;
    for(size_t i=2;i<parts.size();i+=stride){
      if(parts[i].size()>30||parts[i+1].empty()||parts[i+1].size()>(js?ConsoleWire::commandLimit:1500))return false;
      if(links&&!addressValue(parts[i+1]))return false;
      if(js&&(parts[i+1].find_first_not_of(L" 　")==wstring::npos||!scriptsSeen.insert(parts[i+1]).second))return false;
      if(detailed&&parts[i+2].size()>48)return false;
      parsed.push_back({move(parts[i]),move(parts[i+1]),detailed?move(parts[i+2]):wstring{}});
    }
    rows=move(parsed);launches.clear();scripts=js;effects=false;current=wheelRemainder=0;turn=parts[0];context=parts[1];return true;
  }
  bool readEffects(const wstring& wire,wstring& turn,wstring& context,const vector<wstring>& tickets){
    TerminalWire::EffectFields fields;
    if(!TerminalWire::effectFields(wire,tickets,&fields))return false;
    vector<Row> parsed(tickets.size());
    for(size_t i=0;i<parsed.size();++i){
      parsed[i].label=fields.label[i];parsed[i].value=fields.command[i];parsed[i].ticket=tickets[i];
    }
    rows=move(parsed);launches=tickets;scripts=false;effects=true;current=wheelRemainder=0;
    turn=fields.turn;context=fields.context;return true;
  }
  // A refill may grow this turn, never replace a visible value or renumber it.
  bool extend(const wstring& wire,const wstring& turn,const wstring& answer){
    if(scripts||effects||managed())return false;
    CommandChoices more;wstring id,scope;
    if(turn.empty()||!more.read(wire,id,scope)||turn!=id||more.rows.size()<=rows.size())return false;
    if(current<0||current>=int(more.rows.size())||more.rows[current].value!=answer)return false;
    for(size_t i=0;i<rows.size();i++){
      if(rows[i].value!=more.rows[i].value||rows[i].label!=more.rows[i].label)return false;
    }
    std::unordered_set<wstring> seen;
    for(const auto& row:more.rows)if(!seen.insert(row.value).second)return false;
    rows=move(more.rows);return true;
  }
  bool choose(int i,wstring& answer){
    if(i<0||i>=int(rows.size()))return false;
    current=i;answer=rows[i].value;return true;
  }
  int rowAt(POINT pt)const{
    for(int i=0;i<visible();i++)if(PtInRect(&rows[first()+i].hit,pt))return i;
    return -1;
  }
  bool described()const{
    return any_of(rows.begin(),rows.end(),[](const Row& r){return !r.intro.empty();});
  }
  bool preview()const{
    if(scripts||managed())return true;
    bool noted=described();
    for(const auto& row:rows)if(row.value.size()>(row.label.empty()?23u:16u)||(!row.label.empty()&&!noted))return true;
    return false;
  }
};
