#pragma once
#include <ctffunc.h>
#include <olectl.h>

// The taskbar's input-mode slot is independent of the registered brand icon.
// TSF owns each HICON returned by GetIcon. Never share it with a popup.
class ModeButton final:public ITfLangBarItemButton,public ITfSource {
  LONG refs=1;
  bool latin=false,shown=true;
  void* owner;
  void (*toggle)(void*);
  ComPtr<ITfLangBarItemSink> sink;
  DWORD serial=0;
  static HRESULT copy(BSTR* out,const wchar_t* text){
    if(!out)return E_POINTER;
    *out=SysAllocString(text);return *out?S_OK:E_OUTOFMEMORY;
  }
  void update(DWORD how){
    auto live=sink;
    if(live)live->OnUpdate(how);
  }
public:
  ModeButton(void* t,void(*click)(void*),bool english):latin(english),owner(t),toggle(click){
    InterlockedIncrement(&objects);
  }
  ~ModeButton(){InterlockedDecrement(&objects);}
  void detach(){owner=nullptr;}
  void releaseSink(){sink.Reset();}
  void sync(bool english){
    latin=english;
    update(TF_LBI_BTNALL|TF_LBI_STATUS);
  }
  HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id,void** out) override{
    if(!out)return E_POINTER;*out=nullptr;
    if(id==IID_IUnknown||id==__uuidof(ITfLangBarItem)||id==__uuidof(ITfLangBarItemButton))
      *out=static_cast<ITfLangBarItemButton*>(this);
    else if(id==__uuidof(ITfSource))*out=static_cast<ITfSource*>(this);
    else return E_NOINTERFACE;
    AddRef();return S_OK;
  }
  ULONG STDMETHODCALLTYPE AddRef() override{return InterlockedIncrement(&refs);}
  ULONG STDMETHODCALLTYPE Release() override{auto n=InterlockedDecrement(&refs);if(!n)delete this;return n;}
  HRESULT STDMETHODCALLTYPE GetInfo(TF_LANGBARITEMINFO* info) override{
    if(!info)return E_POINTER;
    *info={};
    info->clsidService=CLSID_Eevee;info->guidItem=GUID_LBI_INPUTMODE;
    info->dwStyle=TF_LBI_STYLE_BTN_BUTTON|TF_LBI_STYLE_TEXTCOLORICON;
    wcscpy_s(info->szDescription,L"EEVEE 中英文切换");
    return S_OK;
  }
  HRESULT STDMETHODCALLTYPE GetStatus(DWORD* status) override{
    if(!status)return E_POINTER;
    *status=!owner?TF_LBI_STATUS_DISABLED:shown?0:TF_LBI_STATUS_HIDDEN;
    return S_OK;
  }
  HRESULT STDMETHODCALLTYPE Show(BOOL show) override{
    if(shown!=(show!=FALSE)){shown=show!=FALSE;update(TF_LBI_STATUS);}
    return S_OK;
  }
  HRESULT STDMETHODCALLTYPE GetTooltipString(BSTR* text) override{
    ShortcutMap keys;keys.refresh();
    if(GetKeyState(VK_CAPITAL)&1)
      return copy(text,latin?L"EEVEE 大写锁定 · 关闭后恢复英文直输":L"EEVEE 大写锁定 · 关闭后恢复中文输入");
    auto tip=(latin?L"EEVEE 英文直输 · 单击切换为中文 (Shift 或 ":L"EEVEE 中文输入 · 单击切换为英文 (Shift 或 ")+keys.label(Shortcut::Language)+L")";
    return copy(text,tip.c_str());
  }
  HRESULT STDMETHODCALLTYPE GetText(BSTR* text) override{return copy(text,latin?L"英":L"中");}
  HRESULT STDMETHODCALLTYPE GetIcon(HICON* icon) override{
    if(!icon)return E_POINTER;
    auto dpi=GetDpiForWindow(GetForegroundWindow());
    int side=dpi?MulDiv(16,dpi,96):max(16,GetSystemMetrics(SM_CXSMICON));
    *icon=static_cast<HICON>(LoadImageW(instance,MAKEINTRESOURCEW(latin?105:104),IMAGE_ICON,side,side,LR_DEFAULTCOLOR));
    return *icon?S_OK:E_FAIL;
  }
  HRESULT STDMETHODCALLTYPE OnClick(TfLBIClick click,POINT,const RECT*) override{
    if(click!=TF_LBI_CLK_LEFT||!owner||!shown)return S_FALSE;
    ComPtr<ModeButton> self(this);
    try{toggle(owner);return S_OK;}catch(...){return E_FAIL;}
  }
  HRESULT STDMETHODCALLTYPE InitMenu(ITfMenu*) override{return E_NOTIMPL;}
  HRESULT STDMETHODCALLTYPE OnMenuSelect(UINT) override{return E_NOTIMPL;}
  HRESULT STDMETHODCALLTYPE AdviseSink(REFIID iid,IUnknown* target,DWORD* cookie) override{
    if(!cookie||!target)return E_INVALIDARG;
    *cookie=TF_INVALID_COOKIE;
    if(iid!=__uuidof(ITfLangBarItemSink))return CONNECT_E_CANNOTCONNECT;
    if(sink)return CONNECT_E_ADVISELIMIT;
    if(FAILED(target->QueryInterface(IID_PPV_ARGS(&sink))))return CONNECT_E_CANNOTCONNECT;
    if(++serial==TF_INVALID_COOKIE)serial=1;
    *cookie=serial;return S_OK;
  }
  HRESULT STDMETHODCALLTYPE UnadviseSink(DWORD cookie) override{
    if(!sink||cookie!=serial)return CONNECT_E_NOCONNECTION;
    sink.Reset();return S_OK;
  }
};
