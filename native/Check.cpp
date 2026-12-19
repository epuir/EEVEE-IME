// Test harness: a real TSF context backed by an isolated in-memory text store.
// Key calls target only the test document, never another application.
#include "Identity.h"
#include <cstdio>
#include <stdexcept>
#define METHOD(name) HRESULT STDMETHODCALLTYPE name
#define VERIFY(x) do{HRESULT hr_=(x);if(FAILED(hr_)){printf("FAILED %s : 0x%08lx\n",#x,hr_);return 2;}}while(0)

// Unregistered services cannot subscribe to the OS keyboard manager. The
// isolated harness supplies that one subscription, retaining the real TSF document.
class TestManager final: public ITfThreadMgr, public ITfKeystrokeMgr{
  LONG refs=1;
public:
  ComPtr<ITfKeyEventSink> keys;
  METHOD(QueryInterface)(REFIID id,void** p) override{
    *p=nullptr;
    if(id==IID_IUnknown||id==__uuidof(ITfThreadMgr))*p=static_cast<ITfThreadMgr*>(this);
    else if(id==__uuidof(ITfKeystrokeMgr))*p=static_cast<ITfKeystrokeMgr*>(this);
    else return E_NOINTERFACE;
    AddRef();return S_OK;
  }
  ULONG STDMETHODCALLTYPE AddRef() override{return ++refs;}
  ULONG STDMETHODCALLTYPE Release() override{auto n=--refs;if(!n)delete this;return n;}
  HRESULT STDMETHODCALLTYPE Activate( TfClientId *ptid) override{return E_NOTIMPL;}
  HRESULT STDMETHODCALLTYPE Deactivate( void) override{return E_NOTIMPL;}
  HRESULT STDMETHODCALLTYPE CreateDocumentMgr( ITfDocumentMgr **ppdim) override{return E_NOTIMPL;}
  HRESULT STDMETHODCALLTYPE EnumDocumentMgrs( IEnumTfDocumentMgrs **ppEnum) override{return E_NOTIMPL;}
  HRESULT STDMETHODCALLTYPE GetFocus( ITfDocumentMgr **ppdimFocus) override{return E_NOTIMPL;}
  HRESULT STDMETHODCALLTYPE SetFocus( ITfDocumentMgr *pdimFocus) override{return E_NOTIMPL;}
  HRESULT STDMETHODCALLTYPE AssociateFocus( HWND hwnd, ITfDocumentMgr *pdimNew, ITfDocumentMgr **ppdimPrev) override{return E_NOTIMPL;}
  HRESULT STDMETHODCALLTYPE IsThreadFocus( BOOL *pfThreadFocus) override{return E_NOTIMPL;}
  HRESULT STDMETHODCALLTYPE GetFunctionProvider( REFCLSID clsid, ITfFunctionProvider **ppFuncProv) override{return E_NOTIMPL;}
  HRESULT STDMETHODCALLTYPE EnumFunctionProviders( IEnumTfFunctionProviders **ppEnum) override{return E_NOTIMPL;}
  HRESULT STDMETHODCALLTYPE GetGlobalCompartment( ITfCompartmentMgr **ppCompMgr) override{return E_NOTIMPL;}
  HRESULT STDMETHODCALLTYPE AdviseKeyEventSink( TfClientId tid, ITfKeyEventSink *pSink, BOOL fForeground) override{keys=pSink;return S_OK;}
  HRESULT STDMETHODCALLTYPE UnadviseKeyEventSink( TfClientId tid) override{keys.Reset();return S_OK;}
  HRESULT STDMETHODCALLTYPE GetForeground( CLSID *pclsid) override{return E_NOTIMPL;}
  HRESULT STDMETHODCALLTYPE TestKeyDown( WPARAM wParam, LPARAM lParam, BOOL *pfEaten) override{return E_NOTIMPL;}
  HRESULT STDMETHODCALLTYPE TestKeyUp( WPARAM wParam, LPARAM lParam, BOOL *pfEaten) override{return E_NOTIMPL;}
  HRESULT STDMETHODCALLTYPE KeyDown( WPARAM wParam, LPARAM lParam, BOOL *pfEaten) override{return E_NOTIMPL;}
  HRESULT STDMETHODCALLTYPE KeyUp( WPARAM wParam, LPARAM lParam, BOOL *pfEaten) override{return E_NOTIMPL;}
  HRESULT STDMETHODCALLTYPE GetPreservedKey( ITfContext *pic, const TF_PRESERVEDKEY *pprekey, GUID *pguid) override{return E_NOTIMPL;}
  HRESULT STDMETHODCALLTYPE IsPreservedKey( REFGUID rguid, const TF_PRESERVEDKEY *pprekey, BOOL *pfRegistered) override{return E_NOTIMPL;}
  HRESULT STDMETHODCALLTYPE PreserveKey( TfClientId tid, REFGUID rguid, const TF_PRESERVEDKEY *prekey, const WCHAR *pchDesc, ULONG cchDesc) override{return E_NOTIMPL;}
  HRESULT STDMETHODCALLTYPE UnpreserveKey( REFGUID rguid, const TF_PRESERVEDKEY *pprekey) override{return E_NOTIMPL;}
  HRESULT STDMETHODCALLTYPE SetPreservedKeyDescription( REFGUID rguid, const WCHAR *pchDesc, ULONG cchDesc) override{return E_NOTIMPL;}
  HRESULT STDMETHODCALLTYPE GetPreservedKeyDescription( REFGUID rguid, BSTR *pbstrDesc) override{return E_NOTIMPL;}
  HRESULT STDMETHODCALLTYPE SimulatePreservedKey( ITfContext *pic, REFGUID rguid, BOOL *pfEaten) override{return E_NOTIMPL;}
};
struct Store final:ITextStoreACP{
  LONG refs=1;
  wstring text;
  ComPtr<ITextStoreACPSink> sink;
  LONG a=0,b=0;
  bool ro=false;
  HWND hwnd=nullptr;
  void replace(const wstring& value,LONG start,LONG end){
    TS_TEXTCHANGE update={0,LONG(text.size()),LONG(value.size())};
    text=value;a=start;b=end;
    if(sink){sink->OnTextChange(0,&update);sink->OnSelectionChange();}
  }
  METHOD(QueryInterface)(REFIID id,void** p) override{
    *p=nullptr;if(id!=IID_IUnknown&&id!=__uuidof(ITextStoreACP))return E_NOINTERFACE;
    *p=static_cast<ITextStoreACP*>(this);AddRef();return S_OK;
  }
  ULONG STDMETHODCALLTYPE AddRef() override{return ++refs;}
  ULONG STDMETHODCALLTYPE Release() override{auto n=--refs;if(!n)delete this;return n;}
  METHOD(AdviseSink)(REFIID id,IUnknown* obj,DWORD) override{return obj->QueryInterface(IID_PPV_ARGS(sink.ReleaseAndGetAddressOf()));}
  METHOD(UnadviseSink)(IUnknown*) override{sink.Reset();return S_OK;}
  METHOD(RequestLock)(DWORD flags,HRESULT* hr) override{if(!sink)return E_FAIL;*hr=sink->OnLockGranted(flags);return S_OK;}
  METHOD(GetStatus)(TS_STATUS* s) override{s->dwDynamicFlags=ro?TS_SD_READONLY:0;s->dwStaticFlags=0;return S_OK;}
  METHOD(QueryInsert)(LONG start,LONG,ULONG n,LONG* x,LONG* y) override{*x=start;*y=start+n;return S_OK;}
  METHOD(GetSelection)(ULONG,ULONG n,TS_SELECTION_ACP* s,ULONG* got) override{
    if(!n)return E_INVALIDARG;*got=1;*s={a,b,{TS_AE_END,FALSE}};return S_OK;
  }
  METHOD(SetSelection)(ULONG n,const TS_SELECTION_ACP* s) override{if(!n)return E_INVALIDARG;a=s->acpStart;b=s->acpEnd;return S_OK;}
  METHOD(GetText)(LONG x,LONG y,WCHAR* buf,ULONG maxc,ULONG* got,TS_RUNINFO* runs,ULONG count,ULONG* gotr,LONG* next) override{
    LONG end=y<0?(LONG)text.size():y;
    if(x<0||x>end||end>LONG(text.size()))return TS_E_INVALIDPOS;
    ULONG len=min((ULONG)(end-x),maxc?maxc:UINT_MAX);
    if(buf&&maxc)wmemcpy(buf,text.c_str()+x,len);
    if(got)*got=maxc?len:0;if(gotr)*gotr=count&&len?1:0;
    if(runs&&count&&len)*runs={len,TS_RT_PLAIN};*next=x+len;return S_OK;
  }
  METHOD(SetText)(DWORD,LONG x,LONG y,const WCHAR* buf,ULONG n,TS_TEXTCHANGE* ch) override{
    if(x<0||x>y||y>LONG(text.size()))return TS_E_INVALIDPOS;
    text.replace(x,y-x,buf,n);if(ch)*ch={x,y,x+(LONG)n};a=b=x+n;return S_OK;
  }
  METHOD(InsertTextAtSelection)(DWORD flags,const WCHAR* buf,ULONG n,LONG* x,LONG* y,TS_TEXTCHANGE* ch) override{
    if(x)*x=a;if(y)*y=(flags&TS_IAS_QUERYONLY)?b:a+n;
    return flags&TS_IAS_QUERYONLY?S_OK:SetText(0,a,b,buf,n,ch);
  }
  METHOD(GetFormattedText)(LONG,LONG,IDataObject**) override{return E_NOTIMPL;}
  METHOD(GetEmbedded)(LONG,REFGUID,REFIID,IUnknown**) override{return E_NOTIMPL;}
  METHOD(QueryInsertEmbedded)(const GUID*,const FORMATETC*,BOOL* p) override{*p=FALSE;return S_OK;}
  METHOD(InsertEmbedded)(DWORD,LONG,LONG,IDataObject*,TS_TEXTCHANGE*) override{return E_NOTIMPL;}
  METHOD(InsertEmbeddedAtSelection)(DWORD,IDataObject*,LONG*,LONG*,TS_TEXTCHANGE*) override{return E_NOTIMPL;}
  METHOD(RequestSupportedAttrs)(DWORD,ULONG,const TS_ATTRID*) override{return S_OK;}
  METHOD(RequestAttrsAtPosition)(LONG,ULONG,const TS_ATTRID*,DWORD) override{return S_OK;}
  METHOD(RequestAttrsTransitioningAtPosition)(LONG,ULONG,const TS_ATTRID*,DWORD) override{return S_OK;}
  METHOD(FindNextAttrTransition)(LONG,LONG y,ULONG,const TS_ATTRID*,DWORD,LONG* p,BOOL* f,LONG* o) override{*p=y;*f=FALSE;*o=0;return S_OK;}
  METHOD(RetrieveRequestedAttrs)(ULONG,TS_ATTRVAL*,ULONG* got) override{*got=0;return S_OK;}
  METHOD(GetEndACP)(LONG* p) override{*p=LONG(text.size());return S_OK;}
  METHOD(GetActiveView)(TsViewCookie* p) override{*p=1;return S_OK;}
  METHOD(GetACPFromPoint)(TsViewCookie,const POINT*,DWORD,LONG*) override{return E_NOTIMPL;}
  METHOD(GetTextExt)(TsViewCookie,LONG,LONG,RECT* r,BOOL* clip) override{*r={20,24,21,42};*clip=FALSE;return S_OK;}
  METHOD(GetScreenExt)(TsViewCookie,RECT* r) override{*r={0,0,500,300};return S_OK;}
  METHOD(GetWnd)(TsViewCookie,HWND* p) override{*p=hwnd;return S_OK;}
};
void pump(DWORD ms){
  ULONGLONG end=GetTickCount64()+ms;MSG msg;
  do{while(PeekMessage(&msg,nullptr,0,0,PM_REMOVE)){TranslateMessage(&msg);DispatchMessage(&msg);}Sleep(5);}while(GetTickCount64()<end);
}
int installed(bool live){
  HWND host=nullptr;
  LASTINPUTINFO initial={sizeof(initial)};
  if(live){
    if(!GetLastInputInfo(&initial))return 11;
    for(int i=0;i<24&&DWORD(GetTickCount()-initial.dwTime)<1400;++i){
      Sleep(100);GetLastInputInfo(&initial);
    }
    if(DWORD(GetTickCount()-initial.dwTime)<1400){printf("Desktop busy, skipping focus test\n");return 11;}
  }
  auto uninterrupted=[&]{
    LASTINPUTINFO now={sizeof(now)};
    return GetLastInputInfo(&now)&&now.dwTime==initial.dwTime&&GetForegroundWindow()==host&&GetFocus()==host;
  };
  ComPtr<ITfThreadMgrEx> manager;
  TfClientId id=0;
  if(live){
    // TSF may suppress keyboard services when initialized on a background thread.
    host=CreateWindowExW(WS_EX_TOOLWINDOW,L"STATIC",L"EEVEE 输入测试",WS_POPUP|WS_CAPTION|WS_VISIBLE,40,80,240,70,nullptr,nullptr,GetModuleHandle(nullptr),nullptr);
    if(!host)return 9;
    SetForegroundWindow(host);SetFocus(host);pump(70);
    VERIFY(CoCreateInstance(CLSID_TF_ThreadMgr,nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(&manager)));
    VERIFY(manager->ActivateEx(&id,0));
    DWORD flags=0;VERIFY(manager->GetActiveFlags(&flags));
    if(flags&TF_TMF_NOACTIVATETIP){printf("Test window lacks focus, try again while the desktop is idle\n");return 10;}
  }
  ComPtr<ITfInputProcessorProfileMgr> profiles;
  VERIFY(CoCreateInstance(CLSID_TF_InputProcessorProfiles,nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(&profiles)));
  TF_INPUTPROCESSORPROFILE profile={};
  VERIFY(profiles->GetProfile(TF_PROFILETYPE_INPUTPROCESSOR,zhCN,CLSID_Eevee,PROFILE_Eevee,nullptr,&profile));
  printf("Windows TSF profile flags 0x%lx, keyboard=%d\n",profile.dwFlags,profile.catid==GUID_TFCAT_TIP_KEYBOARD);
  ComPtr<ITfTextInputProcessorEx> service;
  VERIFY(CoCreateInstance(CLSID_Eevee,nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(&service)));
  printf("OK registered in-process component\n");
  if(!(profile.dwFlags&TF_IPP_FLAG_ENABLED)||profile.catid!=GUID_TFCAT_TIP_KEYBOARD)return 4;
  if(!live)return 0;
  // Only this test process selects EEVEE. No input is sent to the desktop.
  ComPtr<ITfDocumentMgr> doc;VERIFY(manager->CreateDocumentMgr(&doc));
  ComPtr<Store> store;store.Attach(new Store);store->hwnd=host;
  ComPtr<ITfContext> ctx;TfEditCookie cookie;
  VERIFY(doc->CreateContext(id,0,store.Get(),&ctx,&cookie));VERIFY(doc->Push(ctx.Get()));
  ComPtr<ITfDocumentMgr> prev;
  VERIFY(manager->AssociateFocus(host,doc.Get(),&prev));
  SetFocus(host);
  VERIFY(manager->SetFocus(doc.Get()));pump(55);
  auto status=profiles->ActivateProfile(TF_PROFILETYPE_INPUTPROCESSOR,zhCN,CLSID_Eevee,PROFILE_Eevee,nullptr,
                                  TF_IPPMF_FORPROCESS|TF_IPPMF_DONTCARECURRENTINPUTLANGUAGE);
  if(status!=S_OK){printf("Profile activation failed: %08lx\n",status);return 5;}
  pump(240);
  SetFocus(host);VERIFY(manager->SetFocus(doc.Get()));pump(60);
  TF_INPUTPROCESSORPROFILE now={};
  VERIFY(profiles->GetActiveProfile(GUID_TFCAT_TIP_KEYBOARD,&now));
  ComPtr<ITfKeystrokeMgr> keys;VERIFY(manager.As(&keys));
  CLSID active={};VERIFY(keys->GetForeground(&active));
  if(now.clsid!=CLSID_Eevee||active!=CLSID_Eevee)return 5;
  printf("OK EEVEE is the foreground TSF keyboard\n");
  auto send=[&](int k)->int{
    if(!uninterrupted()){printf("Desktop input or focus changed, aborting test\n");return 11;}
    BOOL eat=FALSE;LPARAM bits=1|(MapVirtualKeyW(k,MAPVK_VK_TO_VSC)<<16);
    VERIFY(keys->TestKeyDown(k,bits,&eat));if(!eat){printf("Key %d declined\n",k);return 6;}
    VERIFY(keys->KeyDown(k,bits,&eat));if(!eat)return 7;
    bits|=0xc0000000;
    VERIFY(keys->TestKeyUp(k,bits,&eat));if(eat)VERIFY(keys->KeyUp(k,bits,&eat));
    pump(22);return 0;
  };
  for(int k:{int('N'),int('H'),VK_SPACE})if(int error=send(k))return error;
  bool ok=store->text==L"你好";
  printf("%s nh followed by space, text length %zu\n",ok?"OK":"FAIL",store->text.size());
  if(ok){
    for(auto k:wstring(L"WBZDZMB"))if(int error=send(k))return error;
    auto start=GetTickCount64();
    pump(80);
    if(int error=send(VK_SPACE))return error;
    while(store->text==L"你好"&&GetTickCount64()-start<1550)pump(25);
    ok=store->text==L"你好我不知道怎么办";
    printf("%s longer phrase with installed broker, %llu ms, size %zu, focused=%d\n",
           ok?"OK":"FAIL",GetTickCount64()-start,store->text.size(),GetForegroundWindow()==host&&GetFocus()==host);
    if(!uninterrupted()){printf("Test interrupted by desktop activity\n");return 11;}
  }
  DestroyWindow(host);
  manager->SetFocus(nullptr);doc->Pop(TF_POPF_ALL);ctx.Reset();doc.Reset();manager->Deactivate();
  printf("%s Windows TSF keyboard manager -> EEVEE -> document\n",ok?"OK":"FAIL");
  return ok?0:8;
}
int run(int argc,wchar_t** argv){
  if(argc<2)return 1;
  if(!wcscmp(argv[1],L"--installed")||!wcscmp(argv[1],L"--live"))return installed(!wcscmp(argv[1],L"--live"));
  auto mod=LoadLibraryW(argv[1]);if(!mod)return 2;
  auto get=(HRESULT(__stdcall*)(REFCLSID,REFIID,void**))GetProcAddress(mod,"DllGetClassObject");
  auto ready=(HRESULT(__stdcall*)())GetProcAddress(mod,"DllCanUnloadNow");
  if(!get||!ready)return 3;
  ComPtr<IClassFactory> f;VERIFY(get(CLSID_Eevee,IID_PPV_ARGS(&f)));
  ComPtr<ITfTextInputProcessorEx> tip;VERIFY(f->CreateInstance(nullptr,IID_PPV_ARGS(&tip)));
  ComPtr<ITfKeyEventSink> keys;VERIFY(tip.As(&keys));
  ComPtr<ITfThreadMgr> mgr;VERIFY(CoCreateInstance(CLSID_TF_ThreadMgr,nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(&mgr)));
  TfClientId id;VERIFY(mgr->Activate(&id));
  ComPtr<ITfDocumentMgr> doc;VERIFY(mgr->CreateDocumentMgr(&doc));
  ComPtr<Store> store;store.Attach(new Store);
  ComPtr<ITfContext> ctx;TfEditCookie cookie;
  VERIFY(doc->CreateContext(id,0,store.Get(),&ctx,&cookie));VERIFY(doc->Push(ctx.Get()));
  VERIFY(mgr->SetFocus(doc.Get()));
  ComPtr<ITfClientId> ids;VERIFY(mgr.As(&ids));TfClientId serviceId=0;
  VERIFY(ids->GetClientId(CLSID_Eevee,&serviceId));
  printf("TSF application %lu service %lu\n",id,serviceId);
  ComPtr<TestManager> test;test.Attach(new TestManager);
  VERIFY(tip->ActivateEx(test.Get(),id,0));
  if(test->keys.Get()!=keys.Get())return 9;
  int errors=0;
  auto check=[&](bool success,const char* n){printf("%s %s\n",success?"OK":"FAIL",n);fflush(stdout);if(!success)errors++;};
  auto key=[&](int k){
    BOOL test=FALSE,used=FALSE;
    keys->OnTestKeyDown(ctx.Get(),k,0,&test);
    if(test)keys->OnKeyDown(ctx.Get(),k,0,&used);
    BOOL u=FALSE;keys->OnKeyUp(ctx.Get(),k,0,&u);
    return test&&used;
  };
  auto type=[&](wstring s){for(auto c:s)if(!key(towupper(c)))return false;return true;};
  check(!key(VK_F2)&&!key('4'),"unrelated keys pass through");
  check(type(L"nh")&&key(VK_SPACE)&&store->text==L"你好","TSF insert at selection");
  keys->OnSetFocus(FALSE);keys->OnSetFocus(TRUE);
  store->a=0;store->b=(LONG)store->text.size();store->sink->OnSelectionChange();
  check(type(L"wx")&&key('2')&&store->text==L"我想","replace selected text with second choice");
  check(type(L"abc")&&key(VK_BACK)&&key(VK_RETURN)&&store->text==L"我想ab","raw and backspace");
  check(type(L"nh")&&key(VK_ESCAPE)&&store->text==L"我想ab","cancel");
  type(L"jh");keys->OnSetFocus(FALSE);check(!key(VK_SPACE)&&store->text==L"我想ab","focus change clears pending text");
  if(argc>2&&!wcscmp(argv[2],L"local")){
    keys->OnSetFocus(TRUE);
    const wstring prefix=L"我们正在测试这款输入法，想知道效果怎么样。";
    store->replace(prefix,LONG(prefix.size()),LONG(prefix.size()));
    auto start=GetTickCount64();
    type(L"wgxzzghptsrfmsmqb");
    // Do not press Ctrl+G. Wait for the debounced local candidate.
    pump(2300);key(VK_SPACE);pump(100);
    check(store->text==prefix+L"我感觉现在这个和普通输入法没什么区别","automatic local completion and direct commit in a real TSF store");
    printf("elapsed %llu ms\n",GetTickCount64()-start);
    store->replace(L"",0,0);keys->OnSetFocus(FALSE);keys->OnSetFocus(TRUE);
    type(L"jtwsyqcfm");pump(530);key(VK_ESCAPE);
    type(L"nh");key(VK_SPACE);pump(820);
    check(store->text==L"你好","cancelled generation cannot overwrite a new choice");
  }else if(argc>2){
    store->replace(L"",0,0);
    type(L"wbzdzmb");pump(850);key(VK_SPACE);pump(240);
    if(store->text!=L"我不知道怎么办"){printf("Field length %zu\n",store->text.size());}
    check(store->text==L"我不知道怎么办","real broker ONNX candidate committed");
    keys->OnSetFocus(FALSE);keys->OnSetFocus(TRUE);
    store->replace(L"这只股票的出国旅游",5,9);
    type(L"gj");pump(130);key(VK_SPACE);pump(100);
    check(store->text==L"这只股票的股价","TSF prefix excludes selected words and suffix");
    keys->OnSetFocus(FALSE);keys->OnSetFocus(TRUE);
    store->replace(L"出国旅游你最想去哪个",10,10);
    type(L"gj");key(VK_SPACE);pump(230);
    check(store->text==L"出国旅游你最想去哪个国家","contextual result on immediate space");
    keys->OnSetFocus(FALSE);keys->OnSetFocus(TRUE);
    store->replace(L"",0,0);
    type(L"w");key(VK_TAB);type(L"oxiangqulvyou");pump(850);key(VK_SPACE);pump(150);
    if(store->text!=L"我想去旅游"){printf("Full pinyin length %zu\n",store->text.size());}
    check(store->text==L"我想去旅游","real full pinyin");
    store->replace(L"",0,0);
    type(L"g");key(VK_TAB);type(L"j");pump(165);key(VK_SPACE);pump(90);
    check(store->text==L"国家","recent EEVEE commit in same empty field");
    keys->OnSetFocus(FALSE);keys->OnSetFocus(TRUE);
    store->replace(L"",0,0);
    type(L"gj");pump(130);key(VK_SPACE);pump(85);
    check(store->text==L"感觉","no carryover after focus loss");
  }
  tip->Deactivate();keys.Reset();tip.Reset();f.Reset();
  check(ready()==S_OK,"COM releases all references");
  mgr->SetFocus(nullptr);doc->Pop(TF_POPF_ALL);ctx.Reset();doc.Reset();mgr->Deactivate();
  return errors?1:0;
}
int wmain(int argc,wchar_t** argv){
  CoInitializeEx(nullptr,COINIT_APARTMENTTHREADED);
  int result=run(argc,argv);CoUninitialize();return result;
}
