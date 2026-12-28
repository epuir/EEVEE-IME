#pragma once

// Per-card state. Only an explicitly submitted Codex instruction has an
// effort envelope. Input completion and preview transfers use the old wire.
struct CommandEffort {
  static constexpr int levels=5,toggle=30,first=31,rowHeight=40;
  static constexpr size_t headerSize=5;
  int choice=0,actual=0;
  bool expanded=false,running=false;
  ULONGLONG started=0,tenths=0;
  wstring progress;
  RECT chip={},options[levels]={};

  static int defaultLevel(){
    DWORD n=0,size=sizeof(n);
    return RegGetValueW(HKEY_CURRENT_USER,L"Software\\EEVEE-IME",L"CodexEffort",
                        RRF_RT_REG_DWORD,nullptr,&n,&size)==ERROR_SUCCESS&&n<levels?int(n):0;
  }
  static const wchar_t* label(int i){
    constexpr const wchar_t* names[]={L"自动",L"Low",L"Medium",L"High",L"Ultra"};
    return names[i>=0&&i<levels?i:0];
  }
  int hit(POINT p)const{
    if(running)return 0;
    if(PtInRect(&chip,p))return toggle;
    if(expanded)for(int i=0;i<levels;++i)if(PtInRect(&options[i],p))return first+i;
    return 0;
  }
  bool select(int button){
    if(running)return false;
    if(button==toggle){expanded=!expanded;return true;}
    if(!expanded||button<first||button>=first+levels)return false;
    choice=button-first;expanded=false;return true;
  }
  void begin(ULONGLONG now){
    expanded=false;running=true;started=now;tenths=0;actual=choice;
    progress.clear();
  }
  wstring frame(const wstring& body)const{
    return L"i~E"+to_wstring(choice)+L"\t"+body;
  }
  bool receive(const wstring& frame){
    constexpr wchar_t prefix[]=L"~\teffort\t";
    if(!running||frame.size()!=size(prefix)||frame.rfind(prefix,0)!=0||
       frame.back()<L'1'||frame.back()>=L'0'+levels)return false;
    actual=frame.back()-L'0';return true;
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
    wstring result=actual?choice?L"推理 ":L"自动 → ":L"判断中";
    if(actual)result+=label(actual);
    return result+L" · "+to_wstring(tenths/10)+L"."+to_wstring(tenths%10)+L" 秒";
  }
};
