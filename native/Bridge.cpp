#include "Core.h"
#include "Shortcuts.h"
#include <memory>

// The only part registered with Windows. Keep TSF's sink identity stable while
// changing the implementation behind it, on this apartment's own thread.
namespace {
wstring folder(){
  auto path=modulePath(instance);
  auto slash=path.find_last_of(L"\\/");
  return slash==wstring::npos?L"":path.substr(0,slash+1);
}
wstring published(const wstring& dir){
  if(dir.empty())return {};
  // The installer publishes both builds in a single atomic rename. The file
  // contains only two fixed-length hexadecimal IDs, never a path or a URL.
  auto path=dir+L"EeveeLive.v1";
  HANDLE f=CreateFileW(path.c_str(),GENERIC_READ,FILE_SHARE_READ|FILE_SHARE_DELETE,nullptr,
                       OPEN_EXISTING,FILE_ATTRIBUTE_NORMAL|FILE_FLAG_OPEN_REPARSE_POINT,nullptr);
  if(f==INVALID_HANDLE_VALUE)return {};
  char ids[65];DWORD n=0;
  BOOL ok=ReadFile(f,ids,sizeof(ids),&n,nullptr);
  CloseHandle(f);
  if(!ok||n!=64)return {};
  for(DWORD i=0;i<n;i++)if(!(ids[i]>='A'&&ids[i]<='F')&&!(ids[i]>='0'&&ids[i]<='9'))return {};
  auto start=ids+(sizeof(void*)==8?0:32);
  return wstring(start,start+32);
}

struct Engine {
  HMODULE module=nullptr;
  CoreUnused unused=nullptr;
  ComPtr<EeveeCoreV1> core;
  wstring generation;
  ~Engine(){
    if(core){core->Shutdown();core.Reset();}
    // A host can retain a TSF edit session beyond a synchronous request.
    if(module&&(!unused||unused()==S_OK))FreeLibrary(module);
  }
  bool open(const wstring& dir,const wstring& id,TfClientId client,DWORD flags,const EeveeModeV1& mode){
    auto path=dir+(sizeof(void*)==8?L"EeveeCore-x64-":L"EeveeCore-x86-")+id+L".dll";
    DWORD attrs=GetFileAttributesW(path.c_str());
    if(attrs==INVALID_FILE_ATTRIBUTES||(attrs&(FILE_ATTRIBUTE_DIRECTORY|FILE_ATTRIBUTE_REPARSE_POINT)))return false;
    module=LoadLibraryExW(path.c_str(),nullptr,LOAD_LIBRARY_SEARCH_SYSTEM32);
    if(!module||_wcsicmp(modulePath(module).c_str(),path.c_str()))return false;
    auto make=reinterpret_cast<MakeCoreV1>(GetProcAddress(module,"EeveeCreateCoreV1"));
    unused=reinterpret_cast<CoreUnused>(GetProcAddress(module,"EeveeCanUnloadV1"));
    if(!make||!unused)return false;
    generation=id;
    return make(client,flags,&mode,&core)==S_OK&&core;
  }
};

class Bridge final:public ITfTextInputProcessorEx,public ITfKeyEventSink,public ITfThreadMgrEventSink{
  LONG refs=1;
  ComPtr<ITfThreadMgr> manager;
  TfClientId client=TF_CLIENTID_NULL;
  DWORD flags=0,cookie=TF_INVALID_COOKIE;
  bool listening=false,updating=false;
  bool languageRegistered=false;
  static constexpr TF_PRESERVEDKEY languageKey={VK_SPACE,TF_MOD_CONTROL};
  // Ask TSF for the default combination while this service is active. A
  // conflicting registration is left alone. Normal key dispatch still works.
  void languageShortcut(){
    if(!listening||!manager||(flags&(TF_TMAE_SECUREMODE|TF_TMAE_UIELEMENTENABLEDONLY)))return;
    ShortcutMap bindings;bindings.refresh();
    const bool wanted=bindings.defaultLanguage();
    if(languageRegistered==wanted)return;
    ComPtr<ITfKeystrokeMgr> keys;
    if(FAILED(manager.As(&keys)))return;
    // Only cache successful registration. A conflict can clear on refocus.
    if(wanted){
      constexpr wchar_t desc[]=L"EEVEE 切换中英文";
      languageRegistered=keys->PreserveKey(client,EeveeLanguageKey,&languageKey,desc,_countof(desc)-1)==S_OK;
    }else if(languageRegistered){
      if(SUCCEEDED(keys->UnpreserveKey(EeveeLanguageKey,&languageKey)))languageRegistered=false;
    }
  }
  WPARAM tested=0;
  wstring dir;
  shared_ptr<Engine> current;
  // Check on the opening delimiter too. After it is consumed the command
  // owns a live TSF context, so every subsequent letter is already too late.
  static bool entryKey(WPARAM key,LPARAM flags){
    return !(flags&(1LL<<30))&&((key>='A'&&key<='Z')||key==VK_SHIFT||key==VK_LSHIFT||key==VK_RSHIFT||
      key==VK_CAPITAL||(key==VK_SPACE&&(GetKeyState(VK_CONTROL)&0x8000))||
      (key==VK_OEM_COMMA&&(GetKeyState(VK_SHIFT)&0x8000)));
  }
  void refresh() noexcept {
    if(updating||!manager||(current&&current.use_count()>1))return;
    EeveeModeV1 mode={};
    if(current&&!current->core->Idle(&mode))return;
    updating=true;
    try{
      auto generation=published(dir);
      if(!generation.empty()&&(!current||generation!=current->generation)){
        auto next=make_shared<Engine>();
        if(next->open(dir,generation,client,flags,mode)&&manager)current.swap(next);
      }
    }catch(...){/* A missing or invalid release cannot displace a working one. */}
    updating=false;
  }
  HRESULT focus(BOOL active){
    if(active)languageShortcut();
    auto live=current;
    return live?live->core->OnSetFocus(active):S_OK;
  }
  template<class Fn> HRESULT deliver(BOOL* eat,Fn fn){
    if(!eat)return E_POINTER;
    *eat=FALSE;auto live=current;
    if(!live)return S_OK;
    try{return fn(live->core.Get());}catch(...){*eat=FALSE;return E_FAIL;}
  }
public:
  Bridge():dir(folder()){InterlockedIncrement(&objects);}
  ~Bridge(){current.reset();InterlockedDecrement(&objects);}
  HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id,void** out) override{
    if(!out)return E_POINTER;*out=nullptr;
    if(id==IID_IUnknown||id==__uuidof(ITfTextInputProcessor)||id==__uuidof(ITfTextInputProcessorEx))*out=static_cast<ITfTextInputProcessorEx*>(this);
    else if(id==__uuidof(ITfKeyEventSink))*out=static_cast<ITfKeyEventSink*>(this);
    else if(id==__uuidof(ITfThreadMgrEventSink))*out=static_cast<ITfThreadMgrEventSink*>(this);
    else return E_NOINTERFACE;
    AddRef();return S_OK;
  }
  ULONG STDMETHODCALLTYPE AddRef() override{return InterlockedIncrement(&refs);}
  ULONG STDMETHODCALLTYPE Release() override{LONG n=InterlockedDecrement(&refs);if(!n)delete this;return n;}
  HRESULT STDMETHODCALLTYPE Activate(ITfThreadMgr* m,TfClientId id) override{return ActivateEx(m,id,0);}
  HRESULT STDMETHODCALLTYPE ActivateEx(ITfThreadMgr* m,TfClientId id,DWORD f) override{
    if(!m||manager)return E_INVALIDARG;
    manager=m;client=id;flags=f;refresh();
    if(!current){manager.Reset();return E_FAIL;}
    ComPtr<ITfKeystrokeMgr> keys;
    auto hr=manager.As(&keys);
    if(SUCCEEDED(hr))hr=keys->AdviseKeyEventSink(id,this,TRUE);
    if(FAILED(hr)){current.reset();manager.Reset();return hr;}
    listening=true;
    languageShortcut();
    ComPtr<ITfSource> source;
    if(SUCCEEDED(manager.As(&source)))source->AdviseSink(__uuidof(ITfThreadMgrEventSink),static_cast<ITfThreadMgrEventSink*>(this),&cookie);
    return S_OK;
  }
  HRESULT STDMETHODCALLTYPE Deactivate() override{
    auto previous=move(current);
    ComPtr<ITfThreadMgr> old;old.Swap(manager);
    if(old){
      ComPtr<ITfSource> source;
      if(cookie!=TF_INVALID_COOKIE&&SUCCEEDED(old.As(&source)))source->UnadviseSink(cookie);
      ComPtr<ITfKeystrokeMgr> keys;
      if(listening&&SUCCEEDED(old.As(&keys))){
        if(languageRegistered)keys->UnpreserveKey(EeveeLanguageKey,&languageKey);
        keys->UnadviseKeyEventSink(client);
      }
    }
    languageRegistered=false;
    cookie=TF_INVALID_COOKIE;client=TF_CLIENTID_NULL;listening=false;
    return S_OK;
  }
  HRESULT STDMETHODCALLTYPE OnTestKeyDown(ITfContext* c,WPARAM k,LPARAM l,BOOL* eat) override{
    tested=k;
    if((k==VK_CONTROL||k==VK_LCONTROL||k==VK_RCONTROL)&&!(l&(1LL<<30)))languageShortcut();
    if(entryKey(k,l))refresh();
    return deliver(eat,[&](auto p){return p->OnTestKeyDown(c,k,l,eat);});
  }
  HRESULT STDMETHODCALLTYPE OnKeyDown(ITfContext* c,WPARAM k,LPARAM l,BOOL* eat) override{
    if(tested!=k&&entryKey(k,l))refresh();
    tested=0;
    return deliver(eat,[&](auto p){return p->OnKeyDown(c,k,l,eat);});
  }
  HRESULT STDMETHODCALLTYPE OnTestKeyUp(ITfContext* c,WPARAM k,LPARAM l,BOOL* eat) override{
    return deliver(eat,[&](auto p){return p->OnTestKeyUp(c,k,l,eat);});
  }
  HRESULT STDMETHODCALLTYPE OnKeyUp(ITfContext* c,WPARAM k,LPARAM l,BOOL* eat) override{
    return deliver(eat,[&](auto p){return p->OnKeyUp(c,k,l,eat);});
  }
  HRESULT STDMETHODCALLTYPE OnPreservedKey(ITfContext* c,REFGUID g,BOOL* eat) override{
    if(g==EeveeLanguageKey)refresh();
    return deliver(eat,[&](auto p){return p->OnPreservedKey(c,g,eat);});
  }
  HRESULT STDMETHODCALLTYPE OnSetFocus(BOOL active) override{return focus(active);}
  HRESULT STDMETHODCALLTYPE OnSetFocus(ITfDocumentMgr*,ITfDocumentMgr*) override{return focus(FALSE);}
  HRESULT STDMETHODCALLTYPE OnInitDocumentMgr(ITfDocumentMgr*) override{return S_OK;}
  HRESULT STDMETHODCALLTYPE OnUninitDocumentMgr(ITfDocumentMgr*) override{return S_OK;}
  HRESULT STDMETHODCALLTYPE OnPushContext(ITfContext*) override{return focus(FALSE);}
  HRESULT STDMETHODCALLTYPE OnPopContext(ITfContext*) override{return focus(FALSE);}
};
}
HRESULT createTip(REFIID id,void** out){
  if(!out)return E_POINTER;*out=nullptr;
  try{
    auto t=new Bridge;
    auto hr=t->QueryInterface(id,out);t->Release();return hr;
  }catch(...){return E_OUTOFMEMORY;}
}
