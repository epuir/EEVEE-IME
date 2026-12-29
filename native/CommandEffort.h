#pragma once

// A compact session-local index selects a capability advertised by the broker.
// The native input component never needs a model name, key or vendor mapping.
struct CommandEffort {
  static constexpr int levels=5,toggle=30,first=31,rowHeight=40;
  static constexpr int catalogMax=21,perPage=3,priorPage=811,nextPage=812,catalogFirst=813;
  static constexpr size_t headerSize=5;
  int choice=0,actual=0;
  bool expanded=false,running=false,thinking=false;
  ULONGLONG started=0,tenths=0;
  wstring progress;
  RECT chip={},options[catalogMax]={},priorBox={},nextBox={};
  vector<wstring> catalog;
  int page=0;
  bool dynamic()const{return !catalog.empty();}
  int firstButton()const{return dynamic()?catalogFirst:first;}
  int firstVisible()const{return dynamic()?page*perPage:0;}
  int visible()const{return dynamic()?min(perPage,count()-firstVisible()):count();}
  bool paged()const{return dynamic()&&count()>perPage;}
  void load(bool modern,bool text){
    thinking=text;catalog.clear();page=0;
    if(modern){
      wchar_t raw[catalogMax*33+1]={};DWORD bytes=sizeof(raw);
      if(RegGetValueW(HKEY_CURRENT_USER,L"Software\\EEVEE-IME",L"ModelEffortLevels",RRF_RT_REG_SZ|RRF_NOEXPAND,
          nullptr,raw,&bytes)==ERROR_SUCCESS&&raw[0]&&bytes>=sizeof(wchar_t)&&bytes%sizeof(wchar_t)==0&&
          bytes<=sizeof(raw)&&raw[bytes/sizeof(wchar_t)-1]==0){
        wstring values(raw,bytes/sizeof(wchar_t)-1);
        size_t start=0;
        while(start<values.size()){
          auto end=values.find(L'\t',start);
          auto name=values.substr(start,end==wstring::npos?end:end-start);
          if(name.empty()||name.size()>32||catalog.size()>=catalogMax||
             any_of(name.begin(),name.end(),[](wchar_t c){return c<32||(c>=127&&c<160)||c==0x2028||c==0x2029;})){
            catalog.clear();break;
          }
          catalog.push_back(move(name));
          if(end==wstring::npos)break;
          start=end+1;
        }
        if(catalog.size()<2)catalog.clear();
      }
    }
    choice=defaultLevel(modern,text,count());
    if(dynamic())page=choice/perPage;
  }
  static int defaultLevel(bool modern=false,bool text=false,int count=0){
    DWORD n=0,size=sizeof(n);
    return RegGetValueW(HKEY_CURRENT_USER,L"Software\\EEVEE-IME",modern?L"ModelEffort":L"CodexEffort",
                        RRF_RT_REG_DWORD,nullptr,&n,&size)==ERROR_SUCCESS&&n<DWORD(count?count:text?4:levels)?int(n):0;
  }
  static const wchar_t* label(int i){
    constexpr const wchar_t* names[]={L"自动",L"Low",L"Medium",L"High",L"Ultra"};
    return names[i>=0&&i<levels?i:0];
  }
  int count()const{return dynamic()?int(catalog.size()):thinking?4:levels;}
  const wchar_t* caption(int i)const{
    constexpr const wchar_t* names[]={L"关闭",L"轻量",L"深度",L"最高"};
    if(dynamic())return catalog[i>=0&&i<count()?i:0].c_str();
    return thinking?names[i>=0&&i<4?i:0]:label(i);
  }
  int hit(POINT p)const{
    if(running)return 0;
    if(PtInRect(&chip,p))return toggle;
    if(expanded){
      if(paged()&&PtInRect(&priorBox,p))return priorPage;
      if(paged()&&PtInRect(&nextBox,p))return nextPage;
      for(int i=firstVisible();i<firstVisible()+visible();++i)if(PtInRect(&options[i],p))return firstButton()+i;
    }
    return 0;
  }
  bool select(int button){
    if(running)return false;
    if(button==toggle){expanded=!expanded;if(dynamic())page=choice/perPage;return true;}
    if(!expanded)return false;
    if(paged()&&(button==priorPage||button==nextPage)){
      int pages=(count()+perPage-1)/perPage;
      page=(page+(button==priorPage?pages-1:1))%pages;
      return true;
    }
    int n=button-firstButton();
    if(n<firstVisible()||n>=firstVisible()+visible())return false;
    choice=n;expanded=false;return true;
  }
  void begin(ULONGLONG now){
    expanded=false;running=true;started=now;tenths=0;actual=choice;
    progress.clear();
  }
  wstring frame(const wstring& body)const{
    if(dynamic())return wstring(L"i~R")+wchar_t(L'A'+choice)+L"\t"+body;
    return (thinking?L"i~T":L"i~E")+to_wstring(choice)+L"\t"+body;
  }
  bool receive(const wstring& frame){
    constexpr wchar_t prefix[]=L"~\teffort\t";
    if(!running||thinking||frame.size()!=size(prefix)||frame.rfind(prefix,0)!=0)return false;
    int next=frame.back()-(dynamic()?L'A':L'0');
    if(next<=0||next>=count())return false;
    actual=next;return true;
  }
  bool receiveTeam(const wstring& frame,bool api=false){
    constexpr wchar_t prefix[]=L"~\tteam\t";
    constexpr auto start=size(prefix)-1;
    if((!running&&!api)||frame.size()<=start||frame.size()>start+32||frame.rfind(prefix,0)!=0)return false;
    for(size_t i=start;i<frame.size();++i){
      auto c=frame[i];
      if(c<32||(c>=127&&c<160)||c==0x2028||c==0x2029)return false;
    }
    progress=frame.substr(start);
    return true;
  }
  bool advance(ULONGLONG now){
    if(!running)return false;
    auto t=(now-started)/100;
    if(t==tenths)return false;
    tenths=t;return true;
  }
  wstring status()const{
    wstring result=thinking?L"思考 · ":actual?choice?L"推理 ":L"自动 → ":L"判断中";
    if(thinking||actual)result+=caption(actual);
    return result+L" · "+to_wstring(tenths/10)+L"."+to_wstring(tenths%10)+L" 秒";
  }
};
