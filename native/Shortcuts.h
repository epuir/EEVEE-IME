#pragma once
#include "Identity.h"

// Use one manifest for TSF dispatch, help and the settings UI. Only the stable
// action names are persisted, so rows can move and new actions get defaults.
enum ShortcutScope : unsigned {Host=1,Compose=2,Lock=4,Draft=8,DraftCode=16,Answer=32};
enum class Shortcut : unsigned {
#define EEVEE_KEY(id,scope,target,factory) id,
#include "Shortcuts.inc"
#undef EEVEE_KEY
  Count
};

struct ShortcutMap {
  struct Entry { const wchar_t* name; unsigned scope,target,factory; };
  static constexpr Entry entries[]={
#define EEVEE_KEY(id,scope,target,factory) {L"" #id,scope,target,factory},
#include "Shortcuts.inc"
#undef EEVEE_KEY
  };
  unsigned codes[unsigned(Shortcut::Count)]={};
  ULONGLONG nextRead=0;
  ShortcutMap(){reset();}
  void reset(){
    for(unsigned i=0;i<unsigned(Shortcut::Count);++i)codes[i]=entries[i].factory;
  }
  bool defaultLanguage()const{
    constexpr auto i=unsigned(Shortcut::Language);
    return codes[i]==entries[i].factory;
  }
  void refresh(){
    auto now=GetTickCount64();
    if(now<nextRead)return;
    nextRead=now+200;
    wchar_t profile[4096];DWORD size=sizeof(profile);
    auto rc=RegGetValueW(HKEY_CURRENT_USER,L"Software\\EEVEE-IME",L"ShortcutsV1",RRF_RT_REG_SZ,nullptr,profile,&size);
    reset();
    if(rc!=ERROR_SUCCESS)return;
    profile[_countof(profile)-1]=0;
    for(auto p=profile;*p;){
      auto end=wcschr(p,L';');if(!end)break;
      *end=0;
      if(auto eq=wcschr(p,L'=')){
        *eq=0;
        wchar_t* tail=nullptr;
        auto code=wcstoul(eq+1,&tail,16);
        if(tail==end&&code<0x800&&(code&255)>0){
          for(unsigned i=0;i<unsigned(Shortcut::Count);++i)
            if(!wcscmp(p,entries[i].name)){codes[i]=code;break;}
        }
      }
      p=end+1;
    }
  }
  unsigned translate(WPARAM key,unsigned mods,unsigned scope)const{
    if(scope==Answer&&key>=VK_NUMPAD0&&key<=VK_NUMPAD9)key=key-VK_NUMPAD0+'0';
    unsigned code=unsigned(key)|(mods<<8),fallback=code;
    for(unsigned i=0;i<unsigned(Shortcut::Count);++i){
      auto& entry=entries[i];if(!(entry.scope&scope))continue;
      if(codes[i]==code)return entry.target;
      if(entry.target==code||entry.factory==code)fallback=0;
    }
    return fallback;
  }
  wstring label(Shortcut id)const{
    unsigned code=codes[unsigned(id)],vk=code&255;
    if(code==0x4bc)return L"<";
    if(code==0x4be)return L">";
    wstring s;
    if(code&0x200)s+=L"Ctrl+";
    if(code&0x100)s+=L"Alt+";
    if(code&0x400)s+=L"Shift+";
    switch(vk){
      case VK_RETURN:return s+L"回车";case VK_ESCAPE:return s+L"Esc";
      case VK_SPACE:return s+L"空格";case VK_BACK:return s+L"退格";
      case VK_TAB:return s+L"Tab";case VK_UP:return s+L"↑";case VK_DOWN:return s+L"↓";
      case VK_LEFT:return s+L"←";case VK_RIGHT:return s+L"→";
      case VK_PRIOR:return s+L"PgUp";case VK_NEXT:return s+L"PgDn";
      case VK_OEM_COMMA:return s+L",";case VK_OEM_PERIOD:return s+L".";
      case VK_OEM_MINUS:return s+L"-";case VK_OEM_PLUS:return s+L"=";
    }
    if(vk>=VK_F1&&vk<=VK_F24)return s+L"F"+to_wstring(vk-VK_F1+1);
    if((vk>='0'&&vk<='9')||(vk>='A'&&vk<='Z'))return s+wchar_t(vk);
    wchar_t buf[64]={};
    auto scan=MapVirtualKeyW(vk,MAPVK_VK_TO_VSC_EX);
    if(GetKeyNameTextW(((scan&255)<<16)|(scan>255?1<<24:0),buf,_countof(buf)))return s+buf;
    return s+L"VK"+to_wstring(vk);
  }
  wstring picks(unsigned n)const{
    for(unsigned i=0;i<min(7u,n);++i)
      if(codes[unsigned(Shortcut::Pick1)+i]!='1'+i)return L"自定义键";
    return n>1?L"1–"+to_wstring(n):L"1";
  }
};
