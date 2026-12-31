// Test harness: a real TSF context backed by an isolated in-memory text store.
// Key calls target only the test document, never another application.
#define EEVEE_TASK_WIRE_TEST
#include "Identity.h"
#include <ctffunc.h>
#include "Shortcuts.h"
#include "Theme.h"
#include "Writing.h"
#include "Reply.h"
#include "FieldEdit.h"
#include "PinyinAhead.h"
#include "TypingTrail.h"
#include <cstdio>
#include <initializer_list>
#include <stdexcept>
#include <thread>
#define METHOD(name) HRESULT STDMETHODCALLTYPE name
#define VERIFY(x) do{HRESULT hr_=(x);if(FAILED(hr_)){printf("FAILED %s : 0x%08lx\n",#x,hr_);return 2;}}while(0)

// Unregistered services cannot subscribe to the OS keyboard manager. The
// isolated harness supplies that one subscription, retaining the real TSF document.
class TestManager final: public ITfThreadMgr, public ITfKeystrokeMgr{
  LONG refs=1;
public:
  ComPtr<ITfKeyEventSink> keys;
  bool languageKey=false;
  bool failNextLanguageKey=false;
  unsigned languageAttempts=0;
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
  HRESULT STDMETHODCALLTYPE PreserveKey( TfClientId tid, REFGUID rguid, const TF_PRESERVEDKEY *prekey, const WCHAR *pchDesc, ULONG cchDesc) override{
    if(!prekey||rguid!=EeveeLanguageKey||prekey->uVKey!=VK_SPACE||prekey->uModifiers!=TF_MOD_CONTROL)return E_NOTIMPL;
    ++languageAttempts;
    if(failNextLanguageKey){failNextLanguageKey=false;return E_FAIL;}
    languageKey=true;return S_OK;
  }
  HRESULT STDMETHODCALLTYPE UnpreserveKey( REFGUID rguid, const TF_PRESERVEDKEY *pprekey) override{
    if(rguid!=EeveeLanguageKey)return E_NOTIMPL;
    languageKey=false;return S_OK;
  }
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
  // A mouse-only return must not enter the submission preflight. Reject
  // that read in the fixture so even a regression cannot start generation.
  bool guardDraft=false;
  bool literalOnly=false;
  unsigned draftReads=0;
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
  METHOD(RequestLock)(DWORD flags,HRESULT* hr) override{
    if(!sink)return E_FAIL;
    // Ctrl+Enter needs a write lock. A command submission would first
    // request a separate read-only session, which this test must refuse.
    if(literalOnly&&(flags&TS_LF_READWRITE)==TS_LF_READ){++draftReads;*hr=E_ACCESSDENIED;return S_OK;}
    *hr=sink->OnLockGranted(flags);return S_OK;
  }
  METHOD(GetStatus)(TS_STATUS* s) override{s->dwDynamicFlags=ro?TS_SD_READONLY:0;s->dwStaticFlags=0;return S_OK;}
  METHOD(QueryInsert)(LONG start,LONG,ULONG n,LONG* x,LONG* y) override{*x=start;*y=start+n;return S_OK;}
  METHOD(GetSelection)(ULONG,ULONG n,TS_SELECTION_ACP* s,ULONG* got) override{
    if(guardDraft){++draftReads;*got=0;return E_ACCESSDENIED;}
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
// Exercise the same TSF range operations as the IME. Only the private Store
// above receives edits. A read and a later confirmation use separate locks.
struct EditCheckSession final:ITfEditSession{
  LONG refs=1;
  ComPtr<ITfContext> ctx;
  FieldEdit edit;
  wstring from,to;
  bool confirm=false,inspectLine=false,lineEmpty=false,inspectAddress=false;
  METHOD(QueryInterface)(REFIID id,void** p) override{
    if(!p)return E_POINTER;
    *p=nullptr;
    if(id!=IID_IUnknown&&id!=__uuidof(ITfEditSession))return E_NOINTERFACE;
    *p=static_cast<ITfEditSession*>(this);AddRef();return S_OK;
  }
  ULONG STDMETHODCALLTYPE AddRef() override{return ++refs;}
  ULONG STDMETHODCALLTYPE Release() override{auto n=--refs;if(!n)delete this;return n;}
  METHOD(DoEditSession)(TfEditCookie cookie) override{
    TF_SELECTION sel={};ULONG n=0;
    if(ctx->GetSelection(cookie,TF_DEFAULT_SELECTION,1,&sel,&n)!=S_OK||n!=1||!sel.range)return E_FAIL;
    ComPtr<ITfRange> range;range.Attach(sel.range);
    if(inspectAddress)return WritingDraft::wholeAddress(range.Get(),cookie)?S_OK:S_FALSE;
    if(confirm)return edit.apply(ctx.Get(),cookie,range.Get(),from,to);
    if(inspectLine){
      BOOL empty=FALSE;
      lineEmpty=range->IsEmpty(cookie,&empty)==S_OK&&empty&&FieldEdit::coversLine(range.Get(),cookie);
    }
    return edit.read(ctx.Get(),cookie,range.Get(),inspectLine)?S_OK:S_FALSE;
  }
  bool request(TfClientId id,bool write=false){
    confirm=write;
    HRESULT result=E_FAIL;
    return ctx->RequestEditSession(id,this,TF_ES_SYNC|(write?TF_ES_READWRITE:TF_ES_READ),&result)==S_OK&&result==S_OK;
  }
  bool propose(const wstring& wire,bool managedPreview=false){return edit.proposal(wire,from,to,managedPreview);}
};

template<class Check>
void fieldEditChecks(ITfContext* ctx,TfClientId id,Store* store,Check check){
  ComPtr<EditCheckSession> session;session.Attach(new EditCheckSession);
  session->ctx=ctx;
  session->inspectAddress=true;
  const wstring url=L"https://example.org/";
  const LONG end=LONG(url.size());
  store->replace(L"",0,0);
  check(session->request(id),"an empty address bar accepts a destination");
  store->replace(url,0,end);
  check(session->request(id)&&store->a==0&&store->b==end&&store->text==url,
        "a fully selected URL can be replaced without changing the selection during validation");
  store->replace(url,end,end);
  check(!session->request(id)&&store->text==url,"a URL cannot be appended to the previous address");
  store->replace(url,0,end-1);
  check(!session->request(id),"a partial URL selection cannot be overwritten");
  store->replace(url,1,end);
  check(!session->request(id),"an unselected URL prefix prevents insertion");
  session->inspectAddress=false;
  store->replace(L"前文冗余后文",2,4);
  check(session->request(id)&&session->edit.selection&&session->edit.text==L"冗余",
        "edit reads only the highlighted range");
  bool invalid=true;
  for(auto wire:{L"!E\tD\t",L"!E\tD\t余",L"!E\tD\t冗余\t意外",L"!E\tR\t冗余",L"!E\tR\t冗余\t",
                 L"!E\tR\t冗余\t新\n行",L"!E\tR\t冗余\t甲\t乙",L"+\t冗余",L"!E\tX\t冗余"})
    if(session->propose(wire))invalid=false;
  check(invalid&&!session->propose(L"!E\tR\t冗余\t"+wstring(8001,L'x')),"edit rejects malformed, partial, multiline and oversized proposals");
  check(session->propose(L"!E\tD\t冗余")&&session->from==L"冗余"&&session->to.empty()&&
        store->text==L"前文冗余后文"&&store->a==2&&store->b==4,"a deletion proposal alone does not alter text or selection");
  store->replace(L"前文冗余冗余",4,6);
  check(!session->request(id,true)&&store->text==L"前文冗余冗余","a different occurrence of the same selection is protected");
  store->replace(L"前文更新后文",2,4);
  check(!session->request(id,true)&&store->text==L"前文更新后文","stale selection blocks deletion");
  store->replace(L"前文冗余后文",2,4);
  check(session->request(id)&&session->propose(L"!E\tD\t冗余")&&session->request(id,true)&&
        store->text==L"前文后文"&&store->a==2&&store->b==2,"explicit deletion preserves both sides and collapses the caret");
  store->replace(L"前文冗余后文",4,4);
  check(session->request(id)&&!session->edit.selection&&session->edit.text==L"前文冗余"&&
        !session->propose(L"!E\tD\t前文")&&!session->propose(L"!E\tD\t后文")&&session->propose(L"!E\tR\t冗余\t正文")&&
        session->to==L"正文"&&store->text==L"前文冗余后文","only a matching suffix at the caret can be proposed");
  store->replace(L"前文冗余后文",3,3);
  check(!session->request(id,true)&&store->text==L"前文冗余后文","moving the caret invalidates a pending edit");
  store->replace(L"前文冗余后文",4,4);
  check(session->request(id)&&session->propose(L"!E\tR\t冗余\t新正文")&&session->request(id,true)&&
        store->text==L"前文新正文后文"&&store->a==5&&store->b==5,"replace only the verified suffix before the caret");
  check(!session->request(id,true)&&store->text==L"前文新正文后文","an accepted edit cannot replay on the new text");
  store->replace(L"上一行\r\n当前行",8,8);
  check(session->request(id)&&session->edit.text==L"当前行","only the current line before the caret is available");
  store->replace(L"上一行\r\n当前行",0,8);
  check(!session->request(id),"no implicit narrowing of a multiline selection");
  store->replace(L"e\u0301",2,2);
  check(session->request(id)&&!session->propose(L"!E\tD\t\u0301")&&!session->propose(L"!E\tR\te\u0301\t\u200b"),
        "an edit cannot split a combining mark or hide control characters");
  store->replace(L"e\u0301问",0,1);
  check(session->request(id)&&session->edit.text==L"e"&&session->propose(L"!E\tD\te")&&
        !session->request(id,true)&&store->text==L"e\u0301问","adjacent combining mark blocks an edit at the final local check");
  store->replace(L"删掉",0,2);
  check(session->request(id)&&session->propose(L"!E\tD\t删掉")&&session->request(id,true)&&store->text.empty(),
        "confirmed deletion can clear an entire selected field");
  store->replace(wstring(513,L'a'),0,513);
  check(!session->request(id),"an oversized selection is not silently narrowed");
  store->replace(L"",0,0);

  // Render into a memory DC, without opening a popup or injecting a click.
  WritingDraft draft;draft.active=draft.codex=draft.editPending=draft.editSelection=true;
  draft.answer=L"待确认";draft.editOriginal=L"冗余";draft.turn=wstring(32,L'a');
  draft.picks.rows={{L"stale",L"option",L"intro",{20,50,180,80}}};
  BuddySpeech voice;ShortcutMap shortcuts;RECT art={};
  auto screen=GetDC(nullptr);SkinBuffer canvas(screen,480,362);ReleaseDC(nullptr,screen);
  if(!canvas.dc){check(false,"create edit preview surface");return;}
  wstring labels;
  auto text=[&](const wstring& value,auto...){labels+=value+L"\n";};
  auto font=[](int size,int weight){return CreateFontW(-size,0,0,0,weight,0,0,0,DEFAULT_CHARSET,0,0,CLEARTYPE_QUALITY,0,L"Microsoft YaHei UI");};
  auto paint=[&](const wstring& notice=L""){
    labels.clear();
    int h=draft.height(nullptr,480,96,true);
    draft.draw(canvas,{0,0,480,h},text,font,[](int v){return v;},480,h,false,notice,voice,art,shortcuts);
  };
  auto hit=[&](RECT r){return draft.hit(MAKELPARAM((r.left+r.right)/2,(r.top+r.bottom)/2));};
  paint();
  check(labels.find(L"确认删除")!=wstring::npos&&labels.find(L"取消")!=wstring::npos&&
        labels.find(L"回车")==wstring::npos&&hit(draft.action)==1&&hit(draft.back)==2&&hit(draft.closeBox)==4&&
        IsRectEmpty(&draft.copyBox)&&IsRectEmpty(&draft.follow)&&IsRectEmpty(&draft.chatBox)&&
        IsRectEmpty(&draft.settingsBox)&&!draft.canReject()&&!draft.hit(MAKELPARAM(50,60)),
        "edit preview exposes only explicit confirmation and cancellation");
  draft.editSelection=false;draft.editReplacement=wstring(7999,L'x')+L"尾";
  paint(L"原文已变化，请重新发起");
  draft.scroll(1000000);
  check(labels.find(L"确认替换")!=wstring::npos&&labels.find(L"原文已变化")!=wstring::npos&&draft.maxOffset>0&&
        draft.offset==draft.maxOffset&&draft.editReplacement.back()==L'尾',"long unbroken replacement scrolls without losing the warning or final character");
  draft.editLaunch=L"short launcher";paint();
  check(labels.find(L"仅替换为启动命令")!=wstring::npos&&labels.find(L"确认替换")!=wstring::npos&&
        hit(draft.copyBox)==5&&hit(draft.action)==1&&draft.maxOffset>0&&draft.editReplacement.back()==L'尾',
        "managed edit preserves the entire preview and explicit copy and confirmation");
  draft.editLaunch.clear();
  draft.floating=true;paint();
  check(labels.find(L"回原窗口")!=wstring::npos&&labels.find(L"确认替换")==wstring::npos&&hit(draft.back)==2,
        "floating preview offers restoration or cancellation, never a direct edit");
  draft.floating=false;draft.editFailed=true;paint(L"原文已变化，请重新生成");
  check(labels.find(L"原文已变化")!=wstring::npos&&labels.find(L"确认替换")==wstring::npos&&
        IsRectEmpty(&draft.action)&&hit(draft.back)==2,"failed verification removes the confirmation target");

  const auto command=L"echo "+wstring(31992,L'x')+L"🌟尾";
  const auto proposal=L"!E\tR\told\t"+command;
  store->replace(L"old",0,3);
  check(session->request(id)&&!session->propose(proposal),"ordinary edit cannot use the terminal budget");
  session->edit.terminalCommand=true;
  check(!session->propose(proposal+L"x")&&session->propose(proposal)&&store->text==L"old"&&
        session->request(id,true)&&store->text==command,"only the confirmed 32000-unit terminal edit reaches the private store");
  store->replace(L"",0,0);
  draft={};draft.active=draft.codex=draft.terminalPreview=draft.floating=true;
  draft.answer=command;
  paint();draft.scroll(1000000);paint();
  check(draft.maxOffset>0&&draft.offset==draft.maxOffset&&!draft.previewEnds.empty()&&
        draft.previewEnds.back()==32000&&draft.answer==command&&labels.find(L"回原窗口")!=wstring::npos,
        "floating terminal preview reaches the last character without adding line breaks or writing to the editor");
  const auto taskBody=L"echo "+wstring(199992,L'x')+L"🌟尾";
  const auto longTicket=L"& '"+helperPath()+L"' --task "+wstring(32,L'a')+L" run";
  const auto longProposal=L"!E\tR\told\t"+taskBody;
  draft.answer=taskBody;draft.picks.launches={longTicket};
  paint();draft.scroll(draft.maxOffset);paint();
  check(taskBody.size()==200000&&draft.maxOffset>0&&draft.offset==draft.maxOffset&&!draft.previewEnds.empty()&&
        draft.previewEnds.back()==200000&&draft.previewText==taskBody&&draft.answer==taskBody&&
        draft.picks.insertion(draft.answer)==&draft.picks.launches[0]&&hit(draft.copyBox)==5,
        "200000-unit managed command scrolls to the last UTF-16 unit and retains the short insertion");
  store->replace(L"old",0,3);
  check(session->request(id)&&!session->propose(longProposal,true),
        "a preview flag alone cannot authorize a larger non-terminal edit");
  session->edit.terminalCommand=true;
  check(!session->propose(longProposal)&&!session->propose(longProposal+L"x",true)&&
        session->propose(longProposal,true)&&session->to==taskBody&&
        !session->request(id,true)&&store->text==L"old",
        "a managed preview is never valid as a 200000-unit direct edit");
  draft={};draft.active=draft.codex=draft.editPending=draft.editSelection=true;
  draft.editOriginal=session->from;draft.editReplacement=session->to;draft.editLaunch=longTicket;
  paint();draft.scroll(draft.maxOffset);paint();
  check(!draft.previewEnds.empty()&&draft.previewEnds.back()==200000&&draft.offset==draft.maxOffset&&
        draft.maxOffset>0&&hit(draft.action)==1&&hit(draft.copyBox)==5&&draft.editReplacement==taskBody,
        "a managed edit scrolls through the complete command before confirmation");
  session->to=draft.editLaunch;
  check(TerminalWire::launcher(session->to)&&session->request(id,true)&&store->text==longTicket,
        "only the launch ticket reaches the private store after confirmation");
  store->replace(L"",0,0);
}

template<class Check>
static void stickerProviderChecks(Check check);
template<class Check>
static void toolCardNegotiationChecks(Check check){
  const auto pid=GetCurrentProcessId();
  auto tools=CreateEventW(nullptr,TRUE,FALSE,(L"Local\\EEVEE.ToolCards."+to_wstring(pid)).c_str());
  check(tools&&choiceEnvelope(L"i~k\t",pid,true,true)==L'L',
        "tool cards require paged choices in addition to long text and the tool marker");
  auto paged=CreateEventW(nullptr,TRUE,FALSE,(L"Local\\EEVEE.PagedChoices."+to_wstring(pid)).c_str());
  check(tools&&paged&&choiceEnvelope(L"i~k\t",pid,true,true)==L'K'&&choiceEnvelope(L"i~m\t",pid,true,true)==L'K'&&
        choiceEnvelope(L"i~k\t",pid,true,false)==L'P'&&!choiceEnvelope(L"i~m\t",pid,false,true)&&
        choiceEnvelope(L"i~n\t",pid,true,true)==L'P'&&choiceEnvelope(L"i3\t",pid,true,true)==L'P'&&
        choiceEnvelope(L"i~z\t",pid,false,true)==L'P'&&!choiceEnvelope(L"i~U\t",pid,false,true)&&
        !choiceEnvelope(L"i~V\t",pid,false,true)&&!choiceEnvelope(L"if\t",pid,false,true)&&
        !choiceEnvelope(L"iB\t",pid,false,true),
        "K only replaces P for eligible unified writing and editing requests");
  if(tools)CloseHandle(tools);
  check(paged&&choiceEnvelope(L"i~m\t",pid,true,true)==L'P',"old brokers keep ordinary paged text");
  if(paged)CloseHandle(paged);
}
template<class Check>
static void stickerChecks(Check check){
  using Intent=StickerCard::Intent;
  WritingDraft draft;draft.active=draft.stickerHost=true;
  bool valid=true;
  for(auto prompt:{L"表情 无语",L"表情包：无语",L"搜表情 无语",L"找个无语的表情包",L"帮我找个无语的表情！",L"请推荐一个猫猫表情包。",
                   L"给一个开心的表情包哦",L"帮我找个猫猫的表情包呗",L"来张小猫搓手的动图吧",L"给我一个无语的表情",
                   L"表情 哈哈",L"表情包：应景",L"搜表情 聊天"})
    valid=valid&&draft.stickerIntent(prompt)==Intent::Find;
  for(auto prompt:{L"我的表情收藏",L"收藏的表情包",L"表情收藏",L"我的收藏表情包",L"表情包收藏"})
    valid=valid&&draft.stickerIntent(prompt)==Intent::Saved;
  for(auto prompt:{L"表情包怎么做",L"帮我制作表情包",L"怎么搜索表情",L"给我生成无语表情",L"表情\t无语",
                   L"给我讲讲什么是表情包",L"给我做个无语的表情包",L"推荐如何制作表情包",L"推荐一个表情包教程",
                   L"帮我设计应景的表情包",L"帮我写一个应景的表情包文案",L"给我解释这个表情包",
                   L"给我一个带文案的表情包",L"找个文件名是开心的表情包",L"给我写一个有趣的表情包"})
    valid=valid&&draft.stickerIntent(prompt)==Intent::None;
  check(valid,"sticker commands are explicit and independent of model configuration");
  valid=true;
  for(auto prompt:{L"给一个应景的表情包哦",L"来张适合这段对话的表情包吧",L"根据聊天内容帮我选张表情包",
                   L"用表情包回复他",L"配个表情包",L"给我来个应景的表情",L"用什么表情包回他",
                   L"有没有适合这段对话的表情包",L"能不能给我来张应景的表情包呀",L"再来个应景的表情包",
                   L"麻烦帮我选点表情包",L"能否再帮我选一张合适的表情包",L"可以来点表情包吗？",
                   L"来一张表情包",L"给个表情包呀！",L"帮我找表情包",L"表情包",L"配个表情包吧",L"斗图"})
    valid=valid&&draft.stickerIntent(prompt)==Intent::Context;
  check(valid,"sticker recommendations recognize conversational requests and missing subjects");
  stickerProviderChecks(check);
  toolCardNegotiationChecks(check);
  draft.body=L"表情 无语";
  auto skip=[&](){return draft.stickerIntent(draft.body)==Intent::None;};
  draft.field=L'c';valid=!skip();
  draft.field=L'u';valid=valid&&skip();
  draft.field=L'd';draft.depth=2;valid=valid&&skip();
  draft.depth=1;draft.previous.answer=L"上一次";valid=valid&&skip();
  draft.previous={};draft.chatOnly=true;valid=valid&&skip();
  draft.chatOnly=false;draft.stickerHost=false;
  check(valid&&skip()&&!draft.acceptsToolCard(),"sticker route excludes other fields, terminal hosts, chat-only prompts and followups");
  draft.stickerHost=true;
  draft.body=L"什么能表达我现在的心情";draft.attach=draft.editContext=true;
  valid=skip()&&draft.acceptsToolCard();
  draft.pictures.items.emplace_back();valid=valid&&!draft.acceptsToolCard();draft.pictures={};
  draft.previous.answer=L"上次回复";valid=valid&&!draft.acceptsToolCard();draft.previous={};
  check(valid,"tool cards allow general writing with edit or window context but exclude pictures and followups");
  const wstring token(32,L'c'),second(32,L'a');
  const auto prefix=L"~B\t"+token+L"\ts\t2\t无语\t慕名 · 点击图片复制\t";
  const auto empty=L"~B\t"+second+L"\tf\t1\t\t还没有收藏\t\t";
  auto wire=prefix+L"012301\t"+wstring(StickerWire::pixels*StickerWire::count*2,L'\0');
  // The first tile has a red top half and a blue bottom half. The other
  // five contain NULs which must survive the binary message boundary.
  size_t start=prefix.size()+7;
  for(size_t i=0;i<StickerWire::pixels;++i){
    wire[start+i*2]=i<StickerWire::pixels/2?0:255;
    wire[start+i*2+1]=i<StickerWire::pixels/2?0xffff:0xff00;
  }
  auto& card=draft.stickers;
  if(!card.read(wire)){check(false,"read six sticker previews");return;}
  check(card.action(StickerCard::copy+5)==L"copy5"&&card.action(StickerCard::star)==L"star0"&&
        card.action(StickerCard::copy+6).empty()&&!card.read(wire+L"x")&&!card.read(wire.substr(0,wire.size()-1))&&
        !card.read(prefix+L"4\t")&&!card.read(L"~B\tbad\tf\t1\t\t\t\t")&&card.token==token&&!card.saved,
        "sticker commands address the displayed slots, and malformed pages cannot replace them");
  auto name=L"\\\\.\\pipe\\Eevee.Check.Stickers."+to_wstring(GetCurrentProcessId());
  HANDLE server=CreateNamedPipeW(name.c_str(),PIPE_ACCESS_OUTBOUND|FILE_FLAG_FIRST_PIPE_INSTANCE,
    PIPE_TYPE_MESSAGE|PIPE_READMODE_MESSAGE|PIPE_REJECT_REMOTE_CLIENTS,1,DWORD(StickerWire::limitBytes+4096),4096,0,nullptr);
  if(server==INVALID_HANDLE_VALUE){check(false,"create sticker reply fixture");return;}
  HANDLE reader=CreateFileW(name.c_str(),GENERIC_READ,0,nullptr,OPEN_EXISTING,0,nullptr);
  auto pass=[&](const wstring& packet,ReplyKind kind,bool accept,bool streaming=false){
    wstring result=L"unchanged";DWORD sent=0,bytes=DWORD(packet.size()*sizeof(wchar_t));
    if(reader==INVALID_HANDLE_VALUE||!WriteFile(server,packet.data(),bytes,&sent,nullptr)||sent!=bytes)return false;
    int status=readReply(reader,streaming,result,kind);
    return accept?status==1&&result==packet:status<0&&result==L"unchanged";
  };
  const auto kind=replyKind(L"iB\t1\t2\tfind\t表情 无语");
  check(kind==ReplyKind::Stickers&&pass(wire,kind,true)&&pass(wire,kind,true,true)&&pass(empty,kind,true)&&pass(L"!\t请重试",kind,true)&&
        pass(empty,ReplyKind::Ordinary,false)&&pass(L"+\ttext",kind,false),
        "sticker pipe reads all six BGRA tiles in one message and isolates the binary reply from insertion");
  LongReplyReader chunks;
  auto tool=[&](const wstring& packet,int expected,ReplyKind route=ReplyKind::ToolCards,bool streaming=true,bool bound=true){
    DWORD bytes=DWORD(packet.size()*sizeof(wchar_t)),sent=0;
    if(reader==INVALID_HANDLE_VALUE||!WriteFile(server,packet.data(),bytes,&sent,nullptr)||sent!=bytes)return false;
    wstring result=L"untouched";ReplyIssue issue=ReplyIssue::None;
    int status=readReply(reader,streaming,result,route,nullptr,bound?&chunks:nullptr,false,false,&issue);
    // A rejected size or header may remain unread. Dispose of any bytes
    // before using the same isolated pipe for the next negative case.
    DWORD remaining=0;
    if(!PeekNamedPipe(reader,nullptr,0,nullptr,&remaining,nullptr))return false;
    if(remaining){
      vector<BYTE> discard(remaining);DWORD got=0;
      if(expected>=0||!ReadFile(reader,discard.data(),remaining,&got,nullptr)||got!=remaining)return false;
    }
    return status==expected&&result==(status>0?packet:L"untouched")&&issue==(status<0?ReplyIssue::Invalid:ReplyIssue::None);
  };
  const auto negotiated=ReplyKind::ToolCards;
  check(tool(L"~\teffort\t4",2)&&tool(wire,toolCardReady)&&tool(empty,toolCardReady)&&
        tool(L"+\t文字",1)&&tool(L"+\t"+wstring(8190,L'a'),1)&&tool(L"!\t请重试",1),
        "negotiated tool cards have a distinct final status and preserve ordinary text and progress");
  check(tool(empty,-1,ReplyKind::Ordinary)&&tool(wire,-1,ReplyKind::Ordinary)&&tool(empty,-1,ReplyKind::Terminal)&&
        tool(empty,-1,negotiated,false)&&tool(empty,-1,negotiated,true,false)&&tool(L"~\t"+empty,-1)&&tool(L"~B",-1)&&
        tool(wire.substr(0,wire.size()-1),-1)&&tool(wire+L"x",-1)&&tool(prefix+L"5\t",-1)&&
        tool(prefix+wstring(StickerWire::limitBytes/2,L'x'),-1)&&tool(L"+\t"+wstring(8191,L'a'),-1)&&
        tool(L"!E\tR\told\t"+wstring(8192,L'a'),-1),
        "unnegotiated, partial, malformed and oversized messages cannot become tool cards or extend text limits");
  const auto first=L"~L\t0\t8200\t+\t"+wstring(7998,L'a');
  const auto last=L"~L\t8000\t8200\t"+wstring(200,L'b');
  valid=tool(first,0)&&chunks.active()&&tool(empty,-1);
  chunks.reset();
  DWORD sent=0;wstring assembled;
  check(valid&&tool(first,0)&&WriteFile(server,last.data(),DWORD(last.size()*sizeof(wchar_t)),&sent,nullptr)&&
        readReply(reader,true,assembled,negotiated,nullptr,&chunks)==1&&!chunks.active()&&
        assembled==L"+\t"+wstring(7998,L'a')+wstring(200,L'b'),
        "long text still assembles atomically and cannot be interrupted by a tool card");
  if(reader!=INVALID_HANDLE_VALUE)CloseHandle(reader);
  CloseHandle(server);
  for(int dpi:{96,144}){
    int width=dpi==96?480:375;
    auto px=[&](int v){return MulDiv(v,dpi,96);};
    SkinBuffer canvas(nullptr,px(width),px(420));
    if(!canvas.dc){check(false,"create sticker surface");return;}
    BuddySpeech voice;ShortcutMap keys;RECT art={};wstring labels;
    auto text=[&](const wstring& s,auto...){labels+=s+L"\n";};
    auto font=[&](int size,int weight){return CreateFontW(-px(size),0,0,0,weight,0,0,0,DEFAULT_CHARSET,0,0,CLEARTYPE_QUALITY,0,L"Microsoft YaHei UI");};
    auto paint=[&](){
      labels.clear();int h=draft.height(nullptr,px(width),dpi,voice.enabled);
      draft.draw(canvas,{0,0,px(width),px(h)},text,font,px,width,h,false,L"",voice,art,keys);
    };
    auto hit=[&](RECT r){return draft.hit(MAKELPARAM((r.left+r.right)/2,(r.top+r.bottom)/2));};
    card.read(wire);paint();
    int x=(card.tile[0].left+card.tile[0].right)/2;
    check(GetPixel(canvas.dc,x,card.tile[0].top+px(16))==RGB(255,0,0)&&
          GetPixel(canvas.dc,x,card.tile[0].top+px(78))==RGB(0,0,255)&&
          hit(card.tile[5])==StickerCard::copy+5&&hit(card.favorite[5])==StickerCard::star+5&&
          hit(card.more)==StickerCard::next&&hit(card.list)==StickerCard::toggle&&
          hit(card.edit)==2&&hit(card.close)==4&&labels.find(L"★ 已收藏")!=wstring::npos&&labels.find(L"GIF")!=wstring::npos,
          "sticker tiles draw top-down with distinct copy, star, next, saved and close buttons");
    valid=card.read(L"~B\t"+second+L"\tf\t2\t无语\t本机收藏\t1\t"+wstring(StickerWire::pixels*2,0));paint();
    check(valid&&card.token==second&&card.action(hit(card.list))==L"back"&&card.action(hit(card.prev))==L"prev"&&
          card.action(hit(card.more))==L"next"&&card.action(StickerCard::star+1).empty(),
          "sticker favourites rotate the token, retain a search link and page independently");
    valid=card.read(empty);paint();
    check(valid&&card.saved&&card.images.empty()&&IsRectEmpty(&card.list)&&IsRectEmpty(&card.more)&&
          IsRectEmpty(&card.prev)&&hit(card.close)==4&&labels.find(L"还没有收藏")!=wstring::npos,
          "empty local sticker collection has no stale search or paging actions");
  }
}

// Send each slice through a fresh local message boundary. Only the last
// message of a valid sequence may change the caller's output buffer.
template<class Check>
static void longReplyChecks(Check check){
  auto name=L"\\\\.\\pipe\\Eevee.Check.Long."+to_wstring(GetCurrentProcessId());
  HANDLE server=CreateNamedPipeW(name.c_str(),PIPE_ACCESS_DUPLEX|FILE_FLAG_FIRST_PIPE_INSTANCE,
    PIPE_TYPE_MESSAGE|PIPE_READMODE_MESSAGE|PIPE_REJECT_REMOTE_CLIENTS,1,65536,4096,0,nullptr);
  if(server==INVALID_HANDLE_VALUE){check(false,"create long reply fixture");return;}
  HANDLE reader=CreateFileW(name.c_str(),GENERIC_READ|GENERIC_WRITE,0,nullptr,OPEN_EXISTING,0,nullptr);
  DWORD mode=PIPE_READMODE_MESSAGE;
  if(reader==INVALID_HANDLE_VALUE||!SetNamedPipeHandleState(reader,&mode,nullptr,nullptr)){
    if(reader!=INVALID_HANDLE_VALUE)CloseHandle(reader);
    CloseHandle(server);check(false,"open long reply fixture");return;
  }
  LongReplyReader chunks;
  wstring out;
  auto send=[&](const wstring& packet){
    DWORD sent=0,bytes=DWORD(packet.size()*sizeof(wchar_t));
    return WriteFile(server,packet.data(),bytes,&sent,nullptr)&&sent==bytes;
  };
  auto read=[&](){return readReply(reader,true,out,ReplyKind::Ordinary,nullptr,&chunks);};
  auto part=[](size_t offset,size_t total,const wstring& data){
    return L"~L\t"+to_wstring(offset)+L"\t"+to_wstring(total)+L"\t"+data;
  };
  auto roundTrip=[&](const wstring& wire,bool nested){
    chunks.reset(nested);out=L"unchanged";
    for(size_t at=0;at<wire.size();){
      size_t n=min(size_t(8000),wire.size()-at);
      if(IS_HIGH_SURROGATE(wire[at+n-1]))--n;
      if(!n||!send(part(at,wire.size(),wire.substr(at,n))))return false;
      at+=n;
      if(at==wire.size())return read()==1&&out==wire&&!chunks.active();
      if(read()!=0||!chunks.active()||read()!=0||out!=L"unchanged")return false;
    }
    return false;
  };
  const auto body=wstring(7997,L'水')+L"🌊\n"+wstring(191999,L'流')+L"尾";
  const auto linked=L"+@\t"+wstring(32,L'f')+L"\t"+wstring(64,L'字')+L"\t";
  check(body.size()==200000&&roundTrip(L"+\t"+body,true)&&roundTrip(linked+body,false)&&
        roundTrip(L"+\t"+wstring(8191,L'x'),true),
        "200000 body units reassemble atomically across a surrogate boundary with or without a turn");
  const auto head=L"+\t"+wstring(7998,L'a');
  const auto first=part(0,8200,head),last=part(8000,8200,wstring(200,L'b'));
  chunks.reset(true);out.clear();
  check(send(L"~\teffort\t3")&&send(first)&&send(last)&&read()==2&&out==L"~\teffort\t3"&&
        read()==0&&out==L"~\teffort\t3"&&read()==1&&out==head+wstring(200,L'b'),
        "queued status and fragments retain message boundaries");
  out.clear();
  check(send(first)&&readReply(reader,true,out)==-1&&send(first)&&
        readReply(reader,true,out,ReplyKind::Terminal,nullptr,&chunks)==-1&&
        send(first)&&readReply(reader,false,out,ReplyKind::Ordinary,nullptr,&chunks)==-1&&
        out.empty()&&send(L"+\tshort")&&read()==1&&out==L"+\tshort",
        "chunks are opt-in only for streaming ordinary replies; short answers still work");
  auto rejected=[&](const wstring& packet,bool nested=true){
    chunks.reset(nested);out.clear();
    return send(packet)&&read()==-1&&out.empty();
  };
  check(rejected(part(0,200003,head))&&rejected(part(0,8192,head))&&rejected(last)&&
        rejected(L"~L\t00\t8200\t"+head)&&rejected(L"~L\t0\t99999999999\t"+head)&&
        rejected(part(0,8200,head+L"x"))&&rejected(part(0,8200,head.substr(0,7998)))&&
        rejected(part(0,8200,head.substr(0,7999)+wchar_t(0xD83C)))&&
        rejected(part(0,8200,head.substr(0,7999)+wchar_t(0xDF0A))),
        "invalid sizes, missing start and invalid UTF-16 fail without exposing text");
  auto badHeader=[&](const wstring& prefix,bool nested=false){
    return rejected(part(0,8200,prefix+wstring(8000-prefix.size(),L'a')),nested);
  };
  check(badHeader(linked,true)&&badHeader(L"+@\t"+wstring(32,L'z')+L"\tlabel\t")&&
        badHeader(L"+@\t"+wstring(32,L'a')+L"\t\t")&&badHeader(L"+\ttext\t")&&
        badHeader(L"~T\t")&&badHeader(L"~J\t")&&badHeader(L"!E\tR\t")&&badHeader(L"~#\t"),
        "no nested turn, malformed metadata, command, edit or choice frames in chunks");
  auto mixed=[&](const wstring& next){
    chunks.reset(true);out.clear();
    return send(first)&&read()==0&&send(next)&&read()==-1&&out.empty();
  };
  check(mixed(L"+\tother")&&mixed(L"~\taddress")&&mixed(first)&&mixed(part(8001,8200,L"x"))&&
        mixed(part(8000,8201,wstring(201,L'x')))&&mixed(last+L"x")&&mixed(last.substr(0,last.size()-1)+L"\r"),
        "reject interleaving, duplicate slices, gaps, changed totals and invalid suffixes");
  chunks.reset(true);out.clear();
  check(send(part(0,8200,head.substr(0,7999)))&&read()==0&&
        send(part(7999,8200,wstring(201,L'x')))&&read()==-1&&out.empty(),
        "a short non-final slice must be followed by a surrogate pair");
  chunks.reset(true);
  check(send(first)&&read()==0&&rejected(last),"reset cannot attach a stale suffix to another request");
  chunks.reset(true);out.clear();
  bool pending=send(first)&&read()==0;
  CloseHandle(server);
  check(pending&&read()==-1&&out.empty(),"disconnect never returns a partial answer");
  CloseHandle(reader);
}

// The local test pipe never connects to a real broker. Allocate one full
// message plus status; a synchronous writer cannot depend on its own reader.
static bool consolePipeTest(const wstring& payload,bool streaming,bool advertised,bool accept,bool paged=false){
  auto name=L"\\\\.\\pipe\\Eevee.Check.JS."+to_wstring(GetCurrentProcessId())+L"."+to_wstring(GetTickCount64());
  HANDLE server=CreateNamedPipeW(name.c_str(),PIPE_ACCESS_DUPLEX|FILE_FLAG_FIRST_PIPE_INSTANCE,
    PIPE_TYPE_MESSAGE|PIPE_READMODE_MESSAGE|PIPE_REJECT_REMOTE_CLIENTS,1,UINT((payload.size()+128)*sizeof(wchar_t)),4096,0,nullptr);
  if(server==INVALID_HANDLE_VALUE)return false;
  HANDLE reader=CreateFileW(name.c_str(),GENERIC_READ|GENERIC_WRITE,0,nullptr,OPEN_EXISTING,0,nullptr);
  DWORD mode=PIPE_READMODE_MESSAGE,sent=0,size=DWORD(payload.size()*sizeof(wchar_t));
  wstring out;
  bool ok=reader!=INVALID_HANDLE_VALUE&&(!streaming||SetNamedPipeHandleState(reader,&mode,nullptr,nullptr))&&
    WriteFile(server,payload.data(),size,&sent,nullptr)&&sent==size;
  if(ok){
    int status=readReply(reader,streaming,out,advertised?ReplyKind::Console:ReplyKind::Ordinary,nullptr,nullptr,paged);
    ok=accept?status==1&&out==payload:status==-1&&out.empty();
  }
  if(reader!=INVALID_HANDLE_VALUE)CloseHandle(reader);
  CloseHandle(server);
  return ok;
}
// Like the broker, keep the pipe buffer small even when the final message
// is larger. The writer may block until the client drains the whole message.
static bool consoleLargePipeTest(const wstring& payload){
  auto name=L"\\\\.\\pipe\\Eevee.Check.LargeJS."+to_wstring(GetCurrentProcessId());
  HANDLE server=CreateNamedPipeW(name.c_str(),PIPE_ACCESS_DUPLEX|FILE_FLAG_FIRST_PIPE_INSTANCE,
    PIPE_TYPE_MESSAGE|PIPE_READMODE_MESSAGE|PIPE_REJECT_REMOTE_CLIENTS,1,
    DWORD(TerminalWire::extendedTaskPacketLimit*sizeof(wchar_t)),4096,0,nullptr);
  if(server==INVALID_HANDLE_VALUE)return false;
  HANDLE reader=CreateFileW(name.c_str(),GENERIC_READ|GENERIC_WRITE,0,nullptr,OPEN_EXISTING,0,nullptr);
  DWORD mode=PIPE_READMODE_MESSAGE;
  bool ok=reader!=INVALID_HANDLE_VALUE&&SetNamedPipeHandleState(reader,&mode,nullptr,nullptr);
  if(ok){
    bool written=false;
    std::thread worker([&](){
      DWORD sent=0,bytes=DWORD(payload.size()*sizeof(wchar_t));
      written=WriteFile(server,payload.data(),bytes,&sent,nullptr)&&sent==bytes;
    });
    wstring out;
    int status=0;
    auto deadline=GetTickCount64()+5000;
    while(!status&&GetTickCount64()<deadline){
      status=readReply(reader,true,out,ReplyKind::Console,nullptr,nullptr,true);
      if(!status)Sleep(1);
    }
    CloseHandle(reader);reader=INVALID_HANDLE_VALUE;
    worker.join();
    ok=written&&status==1&&out==payload;
  }
  if(reader!=INVALID_HANDLE_VALUE)CloseHandle(reader);
  CloseHandle(server);return ok;
}
template<class Check>
void consoleChecks(ITfContext* ctx,TfClientId id,Store* store,Check check){
  check(ConsoleWire::caller(L"C:\\app\\CocosCreator.EXE")&&ConsoleWire::caller(L"Cocos Creator.exe")&&
    !ConsoleWire::caller(L"notCocosCreator.exe")&&!ConsoleWire::caller(L"CocosCreator.exe.bak"),
    "Console capability is limited to exact Creator processes");
  check(ConsoleWire::enabled(L"i~z\t")&&ConsoleWire::enabled(L"iz\t")&&ConsoleWire::enabled(L"i~y\t")&&
    ConsoleWire::enabled(L"iy\t")&&!ConsoleWire::enabled(L"i~k\t")&&!ConsoleWire::enabled(L"i~m\t"),
    "long JS replies require a matching capability in both read modes");
  const wstring prefix=L"~J\t"+wstring(32,L'f')+L"\tCocos Console · JS";
  const wstring shortRow=L"\t选中节点\tEditor.Selection.getSelected('node')\t只读选择";
  wstring value=wstring(31997,L'X')+L"🌟尾",large=prefix;
  for(int i=1;i<=5;i++)
    large+=L"\t样式 "+to_wstring(i)+L"\t"+to_wstring(i)+value.substr(1)+L"\t预览配色";
  wstring more=large;
  for(int i=6;i<=11;i++){
    auto num=to_wstring(i);
    more+=L"\t样式 "+num+L"\t"+num+value.substr(num.size())+L"\t预览配色 "+num;
  }
  check(more.size()>ConsoleWire::packetLimit&&consolePipeTest(more,true,true,true,true)&&
        consolePipeTest(more,true,true,false)&&consolePipeTest(more,true,false,false,true)&&
        consolePipeTest(L"!E\tR\told\t"+more,true,true,false,true)&&
        consolePipeTest(L"~J\t"+wstring(ConsoleWire::pagedPacketLimit,L'x'),true,true,false,true),
        "only negotiated Console choices can transport eleven full scripts; no edit or size escalation");
  {
    wstring batch=more;
    for(int i=12;i<=32;i++)batch+=L"\tJS\t"+to_wstring(i)+value.substr(2)+L"\t说明";
    check(batch.size()>TerminalWire::extendedTaskPacketLimit&&consoleLargePipeTest(batch),
        "large JS reply arrives intact over a smaller message-pipe buffer");
  }
  for(bool streaming:{false,true}){
    check(consolePipeTest(large,streaming,true,true)&&consolePipeTest(large,streaming,false,false),
      streaming?"full five-script streaming frame is opt-in":"full five-script byte frame is opt-in");
    check(consolePipeTest(wstring(8200,L'!'),streaming,true,false)&&
      consolePipeTest(L"~J\t"+wstring(ConsoleWire::packetLimit,L'x'),streaming,true,false),
      "no extra room for ordinary replies or oversized JS frames");
  }
  WritingDraft draft;draft.active=draft.codex=true;
  auto read=[&](const wstring& packet){return draft.picks.read(packet,draft.turn,draft.dialogue,true);};
  {
    wstring compact=prefix;
    for(int i=0;i<=CommandChoices::maxRows;i++)compact+=L"\tJS\t"+to_wstring(i)+L"\t序号";
    check(read(compact)&&draft.picks.choose(CommandChoices::maxRows,draft.answer)&&draft.answer==to_wstring(CommandChoices::maxRows),
      "small JS choices use the JS frame budget independent of ordinary text rows");
  }
  check(!draft.picks.read(prefix+shortRow,draft.turn,draft.dialogue)&&read(prefix+shortRow)&&
        draft.picks.rows.size()==1&&draft.picks.preview()&&draft.picks.choose(0,draft.answer)&&
        draft.answer==L"Editor.Selection.getSelected('node')","one complete script is a choice without wrapper text");
  check(!read(prefix+shortRow+shortRow)&&!read(more+shortRow+shortRow)&&!read(prefix+L"\tJS\t"+value+L"!\t超长")&&
        !read(prefix+L"\tJS\tone\nmore\t换行")&&!read(prefix+L"\tJS\tone\u2028two\t换行")&&
        !read(prefix+L"\tJS\tcode\t"+wstring(49,L'i'))&&!read(prefix+L"\tJS\tmissing")&&
        !read(prefix+L"\tJS\t\t空")&&!read(prefix+L"\tJS\tcode\t无效\t额外内容"),
        "invalid, ambiguous and cropped JS options rejected as a unit");
  bool parsed=read(large)&&draft.picks.rows.size()==5&&draft.picks.choose(4,draft.answer);
  check(parsed&&draft.answer==L"5"+value.substr(1)&&!draft.picks.choose(5,draft.answer)&&
        draft.answer.size()==32000,"select exact 32000-unit JS without label, intro or newline");
  if(!parsed)return;
  auto& picks=draft.picks;
  bool paged=read(more)&&picks.scripts&&picks.pages()==3&&picks.choose(picks.pageTarget(1),draft.answer)&&
    picks.atSlot(0)==5&&draft.answer==L"6"+value.substr(1)&&picks.rows[5].intro==L"预览配色 6"&&
    picks.choose(picks.atSlot(4),draft.answer)&&draft.answer==L"10"+value.substr(2)&&
    picks.choose(picks.wheelTarget(-120),draft.answer)&&picks.current==10&&picks.visible()==1&&
    picks.atSlot(1)<0&&draft.answer==L"11"+value.substr(2)&&picks.rows.back().intro==L"预览配色 11"&&
    picks.insertion(draft.answer)==&draft.answer;
  check(paged,"JS uses the global selection for page keys, numeric slots, wheel, intro and insertion");
  if(!paged)return;
  int h=draft.height(nullptr,480,96,true);
  BuddySpeech voice;ShortcutMap shortcuts;RECT art={};
  auto screen=GetDC(nullptr);SkinBuffer canvas(screen,480,h);ReleaseDC(nullptr,screen);
  if(!canvas.dc){check(false,"create JS preview surface");return;}
  auto text=[](const wstring&,auto...){};
  auto font=[](int size,int weight){return CreateFontW(-size,0,0,0,weight,0,0,0,DEFAULT_CHARSET,0,0,CLEARTYPE_QUALITY,0,L"Microsoft YaHei UI");};
  auto paint=[&](){draft.draw(canvas,{0,0,480,h},text,font,[](int v){return v;},480,h,false,L"",voice,art,shortcuts);};
  paint();draft.scroll(1000000);paint();
  auto& row=draft.picks.rows.back();
  check(draft.maxOffset>0&&draft.offset==draft.maxOffset&&!row.ends.empty()&&row.ends.back()==32000&&
        !IsRectEmpty(&row.hit)&&draft.hit(MAKELPARAM(row.hit.left+4,row.hit.top+4))==10&&draft.answer==row.value&&
        draft.picks.rows[0].ends.empty()&&!IsRectEmpty(&draft.prevChoiceBox)&&IsRectEmpty(&draft.nextChoiceBox),
        "last JS page scroll reaches the final character and only wraps the selected script");
  ComPtr<EditCheckSession> session;session.Attach(new EditCheckSession);session->ctx=ctx;
  store->replace(L"old",0,3);
  const auto edit=L"!E\tR\told\t"+draft.answer;
  check(session->request(id)&&!session->propose(edit),"ordinary edit retains 8000-unit replacement ceiling");
  session->edit.consoleScript=true;
  check(session->propose(edit)&&store->text==L"old"&&session->request(id,true)&&store->text==draft.answer,
        "only confirmed Console selection writes the entire chosen script to the private TSF store");
  session->inspectLine=true;
  auto ready=[&](const wstring& text,LONG caret){
    store->replace(text,caret,caret);
    if(!session->request(id))return false;
    session->edit.consoleScript=session->edit.requireLine=true;
    return session->propose(edit);
  };
  auto blank=[&](const wstring& text,LONG caret){
    store->replace(text,caret,caret);session->request(id);return session->lineEmpty;
  };
  check(blank(L"",0)&&blank(L"log\r\n",5)&&blank(L"\nnext",0)&&blank(L"log\n\nnext",4),
        "a blank Console input is insertable, including after prior log lines");
  check(!blank(L"old",0)&&!blank(L"old",3)&&!blank(L"old",1)&&!blank(L"a\r\nb",2),
        "direct Console insertion cannot concatenate at either edge, split code or split CRLF");
  check(!ready(L"old + tail",3)&&!ready(L"prefixold",9),"Console rejects incomplete lines and suffix-only changes");
  auto oversized=wstring(513,L'x');
  store->replace(oversized,513,513);
  check(session->request(id)&&!session->edit.completeLine&&!session->lineEmpty,
        "a truncated snapshot of a long prompt is never a complete command");
  check(ready(L"old",3)&&store->text==L"old","a previous single-line command waits for confirmation");
  store->replace(L"old + tail",3,3);
  check(!session->request(id,true)&&store->text==L"old + tail",
        "text added after the caret invalidates Console confirmation");
  check(ready(L"log\nold\nnext",7)&&session->request(id,true)&&store->text==L"log\n"+draft.answer+L"\nnext",
        "confirmed Console replacement covers exactly the prior line and preserves neighbouring lines");
  store->replace(L"",0,0);
}

void pump(DWORD ms){
  ULONGLONG end=GetTickCount64()+ms;MSG msg;
  do{while(PeekMessage(&msg,nullptr,0,0,PM_REMOVE)){TranslateMessage(&msg);DispatchMessage(&msg);}Sleep(5);}while(GetTickCount64()<end);
}
HWND candidateWindow(HWND except=nullptr){
  HWND found=except;
  EnumThreadWindows(GetCurrentThreadId(),[](HWND window,LPARAM value)->BOOL{
    wchar_t name[64]={};
    GetClassNameW(window,name,64);
    if(window!=*reinterpret_cast<HWND*>(value)&&IsWindowVisible(window)&&!wcsncmp(name,L"EEVEE.Input.",12)){
      *reinterpret_cast<HWND*>(value)=window;return FALSE;
    }
    return TRUE;
  },reinterpret_cast<LPARAM>(&found));
  return found==except?nullptr:found;
}
// This uses a process-local TSF profile and the isolated test document.
// It never injects keys into another application or submits the draft.
int installed(bool live,bool checkMode=false){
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
  if(checkMode){
    ComPtr<ITfLangBarItemMgr> items;VERIFY(manager.As(&items));
    ComPtr<ITfLangBarItem> slot;VERIFY(items->GetItem(GUID_LBI_INPUTMODE,&slot));if(!slot)return 12;
    TF_LANGBARITEMINFO info={};VERIFY(slot->GetInfo(&info));
    if(info.clsidService!=CLSID_Eevee||info.guidItem!=GUID_LBI_INPUTMODE)return 13;
    ComPtr<ITfLangBarItemButton> button;VERIFY(slot.As(&button));
    auto current=[&](LPCWSTR expected){
      DWORD status=0;
      HICON icon=nullptr;BSTR text=nullptr;
      auto st=button->GetStatus(&status),tx=button->GetText(&text),ic=button->GetIcon(&icon);
      bool ok=SUCCEEDED(st)&&!status&&SUCCEEDED(tx)&&text&&wcscmp(expected,text)==0&&SUCCEEDED(ic)&&icon;
      printf("Windows input mode status=%lx, expected=%x, actual=%x, icon=%d, hr=%lx/%lx/%lx\n",
        status,*expected,text?*text:0,icon!=nullptr,st,tx,ic);
      if(icon)DestroyIcon(icon);SysFreeString(text);
      return ok;
    };
    RECT anchor={};
    if(!current(L"中"))return 14;
    if(!uninterrupted()){
      LASTINPUTINFO last={sizeof(last)};GetLastInputInfo(&last);
      printf("Active keyboard slot confirmed. Skipping keyboard checks: idle=%d, foreground=%d, focus=%d\n",
        last.dwTime==initial.dwTime,GetForegroundWindow()==host,GetFocus()==host);
      return 11;
    }
    VERIFY(button->OnClick(TF_LBI_CLK_LEFT,{},&anchor));
    pump(45);
    BOOL eaten=TRUE;
    VERIFY(keys->TestKeyDown('A',1,&eaten));
    if(!uninterrupted())return 11;
    if(!current(L"英")||eaten)return 15;
    printf("OK installed indicator and click to English\n");
    BYTE original[256]={};
    if(!GetKeyboardState(original))return 16;
    ShortcutMap bindings;bindings.refresh();
    auto sendBinding=[&](Shortcut action){
      unsigned code=bindings.codes[unsigned(action)];
      BYTE state[256]={};
      if(code&0x100)state[VK_MENU]=state[VK_LMENU]=0x80;
      if(code&0x200)state[VK_CONTROL]=state[VK_LCONTROL]=0x80;
      if(code&0x400)state[VK_SHIFT]=state[VK_LSHIFT]=0x80;
      if(!SetKeyboardState(state))return 16;
      int result=send(code&255);
      return SetKeyboardState(original)?result:16;
    };
    if(int error=sendBinding(Shortcut::Command))return error;
    if(!candidateWindow()||!store->text.empty())return 17;
    if(int error=sendBinding(Shortcut::Cancel))return error;
    if(candidateWindow()||!current(L"英")||!store->text.empty())return 18;
    if(int error=sendBinding(Shortcut::Language))return error;
    if(!current(L"中"))return 19;
    printf("OK installed English draft opens, cancels, configured language key %03X restores Chinese\n",
           bindings.codes[unsigned(Shortcut::Language)]);
    // Test pass-through modifiers on the actual TSF manager in this private
    // document. Do not send input to the desktop or toggle physical LEDs.
    for(int side:{VK_LSHIFT,VK_RSHIFT}){
      if(!uninterrupted())return 11;
      BYTE shifted[256]={},neutral[256]={};
      shifted[VK_SHIFT]=shifted[side]=0x80;
      LPARAM bits=side==VK_LSHIFT?0x2a0001:0x360001;
      if(!SetKeyboardState(shifted))return 16;
      BOOL down=FALSE,up=FALSE;
      auto a=keys->TestKeyDown(VK_SHIFT,bits,&down);
      SetKeyboardState(neutral);
      auto b=keys->TestKeyUp(VK_SHIFT,bits|0xc0000000u,&up);
      SetKeyboardState(original);
      if(FAILED(a)||FAILED(b)||down||up||!current(L"中"))return 20;
    }
    BYTE caps[256]={};caps[VK_CAPITAL]=1;
    if(!SetKeyboardState(caps))return 16;
    auto checked=keys->TestKeyDown('A',1,&eaten);
    SetKeyboardState(original);
    if(FAILED(checked)||eaten||!store->text.empty())return 21;
    printf("OK installed both Shift keys and Caps Lock pass through without toggling language\n");
    button.Reset();slot.Reset();items.Reset();
    DestroyWindow(host);manager->SetFocus(nullptr);doc->Pop(TF_POPF_ALL);ctx.Reset();doc.Reset();manager->Deactivate();
    return 0;
  }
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
// Only Check.exe sees this HKCU replacement. Write through explicit handles
// below a freshly created volatile root, never through the predefined key.
class TestShortcutHive {
  HKEY parent=nullptr,root=nullptr;
  wchar_t name[40]={};
  bool redirected=false;
public:
  TestShortcutHive()=default;
  TestShortcutHive(const TestShortcutHive&)=delete;
  TestShortcutHive& operator=(const TestShortcutHive&)=delete;
  ~TestShortcutHive(){restore();}
  static constexpr wchar_t profile[]=L"Language=24C;Command=77;Cancel=78;";
  bool start(bool custom=true){
    GUID guid={};
    if(FAILED(CoCreateGuid(&guid))||!StringFromGUID2(guid,name,_countof(name)))return false;
    if(RegOpenKeyExW(HKEY_CURRENT_USER,L"Software",0,KEY_CREATE_SUB_KEY,&parent)!=ERROR_SUCCESS)return false;
    DWORD disposition=0;
    HKEY fresh=nullptr;
    if(RegCreateKeyExW(parent,name,0,nullptr,REG_OPTION_VOLATILE,KEY_ALL_ACCESS,nullptr,
                       &fresh,&disposition)!=ERROR_SUCCESS)return false;
    if(disposition!=REG_CREATED_NEW_KEY){RegCloseKey(fresh);return false;}
    root=fresh;
    HKEY software=nullptr,settings=nullptr;
    if(RegCreateKeyExW(root,L"Software",0,nullptr,REG_OPTION_VOLATILE,KEY_CREATE_SUB_KEY,
                       nullptr,&software,nullptr)!=ERROR_SUCCESS)return false;
    auto rc=RegCreateKeyExW(software,L"EEVEE-IME",0,nullptr,REG_OPTION_VOLATILE,
                            KEY_SET_VALUE,nullptr,&settings,nullptr);
    RegCloseKey(software);
    if(rc!=ERROR_SUCCESS)return false;
    if(custom)rc=RegSetValueExW(settings,L"ShortcutsV1",0,REG_SZ,reinterpret_cast<const BYTE*>(profile),sizeof(profile));
    RegCloseKey(settings);
    if(rc!=ERROR_SUCCESS)return false;
    redirected=RegOverridePredefKey(HKEY_CURRENT_USER,root)==ERROR_SUCCESS;
    return redirected;
  }
  bool setting(const wchar_t* key,DWORD type,const void* data,DWORD size){
    if(!redirected||!root)return false;
    constexpr auto path=L"Software\\EEVEE-IME";
    return (data?RegSetKeyValueW(root,path,key,type,data,size):RegDeleteKeyValueW(root,path,key))==ERROR_SUCCESS;
  }
  bool restore(){
    if(redirected&&RegOverridePredefKey(HKEY_CURRENT_USER,nullptr)!=ERROR_SUCCESS)return false;
    redirected=false;
    bool cleaned=true;
    if(root){
      cleaned=RegDeleteTreeW(root,nullptr)==ERROR_SUCCESS;
      RegCloseKey(root);root=nullptr;
      cleaned=RegDeleteKeyW(parent,name)==ERROR_SUCCESS&&cleaned;
    }
    if(parent){RegCloseKey(parent);parent=nullptr;}
    return cleaned;
  }
};
template<class Check>
static void stickerProviderChecks(Check check){
  TestShortcutHive hive;
  if(!hive.start(false)){check(false,"create isolated sticker profile");return;}
  auto flag=[&](const wchar_t* key,DWORD value){return hive.setting(key,REG_DWORD,&value,sizeof(value));};
  auto setString=[&](const wchar_t* key,const wstring& value){
    return hive.setting(key,REG_SZ,value.c_str(),DWORD((value.size()+1)*sizeof(wchar_t)));
  };
  const wstring session(32,L'a'),context=L"给一个应景的表情包哦",request=L"iB\t123\t456\tsuggest\t"+context;
  check(replyKind(request)==ReplyKind::Stickers&&StickerWire::suggest(request)&&
        !StickerWire::suggest(L"iB\t123\t456\tfind\t"+context)&&!StickerWire::suggest(L"iB\t123\t456\tsaved\t"+session),
        "only the sticker suggest action needs the model session");
  SkinBuffer canvas(nullptr,375,420);
  if(!canvas.dc){check(false,"create sticker draft surface");return;}
  auto px=[](int v){return v;};
  BuddySpeech voice;ShortcutMap keys;RECT art={};wstring labels;
  auto text=[&](const wstring& s,auto...){labels+=s+L"\n";};
  auto font=[](int size,int weight){return CreateFontW(-size,0,0,0,weight,0,0,0,DEFAULT_CHARSET,0,0,CLEARTYPE_QUALITY,0,L"Microsoft YaHei UI");};
  for(auto label:{L"Codex",L"OpenAI"}){
    bool desktop=wstring(label)==L"Codex";
    bool setup=flag(L"UseCodex",desktop)&&flag(L"ModelProtocol",2)&&flag(L"ModelConfigured",1)&&
      flag(L"ModelReasoning",desktop?1:2)&&flag(L"ModelWritingShot",1)&&setString(L"ModelVisionLabel",L"视觉服务")&&
      setString(L"ModelSession",session)&&setString(L"ModelLabel",label);
    WritingDraft draft;draft.active=draft.stickerHost=true;draft.bindProvider();
    auto paint=[&](const wstring& prompt){
      labels.clear();draft.body=prompt;
      int h=draft.height(nullptr,375,96,voice.enabled);
      draft.draw(canvas,{0,0,375,h},text,font,px,375,h,false,L"",voice,art,keys);
    };
    paint(context);
    check(setup&&!draft.suggestSticker(true)&&labels.find(L"不截图")!=wstring::npos,
          "a screenshot enabled after the sticker draft opened is not automatically advertised or attached");
    draft.applyInputSettings(true,0);paint(context);
    auto packet=request;
    check(draft.suggestSticker(true)&&labels.find(L"看整窗截图")!=wstring::npos&&
          labels.find(L"辅助识图 · 视觉服务")!=wstring::npos&&draft.wrapApi(packet)&&
          packet==L"i~M\t"+session+L"\t"+request,desktop?
          "Codex sticker suggestion has only the unified session envelope":"API sticker suggestion has only the unified session envelope");
    draft.effort.thinking=draft.textPicker;
    packet=draft.effort.frame(L"i~K\ti~m\ti3\t普通指令");
    check(draft.wrapApi(packet)&&packet==L"i~M\t"+session+(desktop?L"\ti~E0\t":L"\ti~T0\t")+L"i~K\ti~m\ti3\t普通指令",
          "ordinary tool-card envelope remains inside both effort and session binding");
    draft.body=L"配个表情包吧";
    check(!draft.suggestSticker(true),"a stale sticker disclosure is not valid for another prompt");
    paint(L"表情 应景");packet=L"iB\t123\t456\tfind\t表情 应景";
    bool safe=!draft.suggestSticker(true)&&!draft.wrapApi(packet)&&labels.find(L"不截图")!=wstring::npos;
    paint(L"我的表情收藏");
    check(safe&&!draft.suggestSticker(true)&&labels.find(L"仅查看本机收藏")!=wstring::npos,
          "direct sticker searches and favourites never use the model or capture");
    paint(context);draft.depth=2;safe=!draft.suggestSticker(true);draft.depth=1;
    draft.previous.answer=L"上一轮";safe=safe&&!draft.suggestSticker(true);draft.previous={};
    draft.pictures.items.emplace_back();safe=safe&&!draft.suggestSticker(true);draft.pictures={};
    check(safe&&!draft.suggestSticker(false)&&!draft.attach,"sticker context cannot bypass nesting, followup, picture or field restrictions");
    draft.applyInputSettings(true,0);paint(context);packet=request;
    check(flag(L"ModelWritingShot",0)&&!draft.suggestSticker(true)&&!draft.wrapApi(packet)&&
          flag(L"ModelWritingShot",1)&&!draft.suggestSticker(true),"disabling screenshots revokes sticker capture without silently re-enabling it");
    draft.applyInputSettings(true,0);paint(context);packet=request;
    check(setString(L"ModelSession",wstring(32,L'b'))&&!draft.suggestSticker(true)&&!draft.wrapApi(packet),
          "a changed model session cannot receive a sticker screenshot");
  }
}
// A standalone check: no input service, application windows or installed
// settings. Exercise the same DPAPI and registry path as a fresh command card.
int ownerBuddyChecks(){
  TestShortcutHive hive;
  if(!hive.start()){printf("FAIL isolated owner settings\n");return 2;}
  int errors=0;
  auto check=[&](bool ok,const char* what){
    printf("%s %s\n",ok?"OK":"FAIL",what);if(!ok)errors++;
  };
  constexpr auto key=L"OwnerBuddyV1";
  auto publish=[&](wstring value,bool odd=false){
    DATA_BLOB input={DWORD(value.size()*sizeof(wchar_t)-unsigned(odd)),reinterpret_cast<BYTE*>(value.data())},out={};
    if(!CryptProtectData(&input,nullptr,nullptr,nullptr,nullptr,CRYPTPROTECT_UI_FORBIDDEN,&out))return false;
    bool ok=hive.setting(key,REG_BINARY,out.pbData,out.cbData);
    LocalFree(out.pbData);return ok;
  };
  BuddySpeech voice;
  auto open=[&](unsigned turn=0){
    voice.begin();voice.variant=turn;voice.say(BuddySpeech::Open,1000);
    return wstring(voice.line);
  };
  auto original=open();
  check(original==L"耳朵竖好了，今天想做点什么？"&&!voice.owner.tone,"missing owner retains original speech");
  check(publish(L"主人|1|2|1")&&open().find(L"主人，要一起想想怎么回")==0,"encrypted owner greeting");
  check(publish(L"小白|2|1|2"),"replace owner for next card");
  voice.say(BuddySpeech::Follow,2000);
  check(wcsstr(voice.line,L"主人，")==voice.line,"an open card owns its snapshot");
  check(open()==L"小白，你来啦！击个爪！","new card picks up new name, tone and level");
  voice.say(BuddySpeech::Follow,2000);
  check(!wcsstr(voice.line,L"小白"),"familiar greetings do not name every follow-up");
  voice.begin();voice.say(BuddySpeech::Typing,1000);
  check(!voice.owner.tone&&!wcsstr(voice.shortLine,L"小白"),"ordinary composition does not load the profile");
  DWORD off=0;
  check(hive.setting(L"BuddySpeech",REG_DWORD,&off,sizeof(off))&&open().empty()&&!voice.enabled&&!voice.owner.tone,
        "muted speech skips owner entirely");
  check(hive.setting(L"BuddySpeech",REG_DWORD,nullptr,0)&&publish(L"林|3|0|4")&&open()==L"林，你好，我在听。",
        "first greeting ignores favorite");
  check(hive.setting(key,REG_BINARY,nullptr,0)&&open()==original&&!voice.owner.tone,"deletion clears cached name");
  BYTE junk[]={1,2,3};
  check(hive.setting(key,REG_BINARY,junk,sizeof(junk))&&open()==original&&
        publish(L"A|1|1|0",true)&&open()==original,"corrupt blob and odd UTF-16 length fall back");
  bool invalid=true;
  for(auto s:{L"|1|0|0",L"ABCDEFG|1|0|0",L"主人!|1|0|0",L"甲\n乙|1|0|0",L"A|0|0|0",
              L"A|4|0|0",L"A|1|3|0",L"A|1|1|5",L"A|1|1|10",L"A/1/1/0"})
    if(BuddySpeech::Owner::parse(s,wcslen(s)).tone)invalid=false;
  check(invalid&&!BuddySpeech::Owner::parse(L"A|1|1|0",8).tone,"only exact bounded profiles accepted");
  bool fit=true;
  for(unsigned tone=1;tone<=3;tone++)for(unsigned level=0;level<=2;level++)for(unsigned favorite=0;favorite<=4;favorite++){
    auto text=L"小林Ab09|"+to_wstring(tone)+L"|"+to_wstring(level)+L"|"+to_wstring(favorite);
    voice.owner=BuddySpeech::Owner::parse(text.data(),text.size());
    if(!voice.owner.tone)fit=false;
    for(unsigned turn=0;turn<3;turn++){
      voice.bubble(BuddySpeech::Open,L"",turn);
      if(wcsstr(voice.line,L"小林Ab09，")!=voice.line||wcslen(voice.line)>20)fit=false;
      for(int event=BuddySpeech::Typing;event<=BuddySpeech::Ask;event++){
        voice.variant=turn;
        voice.say(BuddySpeech::Event(event),ULONGLONG(event)*3000);
        if(!*voice.line||wcslen(voice.line)>20||wcslen(voice.shortLine)>6)fit=false;
      }
    }
  }
  check(fit,"all tones, levels and favorites fit both speech surfaces");
  check(hive.restore(),"temporary owner settings removed");
  return errors?1:0;
}
// Optional off-screen preview for --skins <core> <new.bmp> [card 0..9] [palette 0..17]. The source is a
// synthetic card, never a capture of the desktop or an actual browser.
static bool saveCard(const wchar_t* path,HDC dc,int height){
  BITMAP bits={};GdiFlush();
  if(!GetObjectW(GetCurrentObject(dc,OBJ_BITMAP),sizeof(bits),&bits)||!bits.bmBits||
     bits.bmBitsPixel!=32||height<=0||height>bits.bmHeight)return false;
  BITMAPINFOHEADER info={};
  info.biSize=sizeof(info);info.biWidth=bits.bmWidth;info.biHeight=-height;
  info.biPlanes=1;info.biBitCount=32;info.biSizeImage=height*bits.bmWidthBytes;
  BITMAPFILEHEADER header={};
  header.bfType=0x4D42;header.bfOffBits=sizeof(header)+sizeof(info);
  header.bfSize=header.bfOffBits+info.biSizeImage;
  auto file=CreateFileW(path,GENERIC_WRITE,0,nullptr,CREATE_NEW,FILE_ATTRIBUTE_NORMAL,nullptr);
  if(file==INVALID_HANDLE_VALUE)return false;
  auto write=[&](const void* data,DWORD bytes){
    DWORD sent=0;return WriteFile(file,data,bytes,&sent,nullptr)&&sent==bytes;
  };
  bool ok=write(&header,sizeof(header))&&write(&info,sizeof(info))&&write(bits.bmBits,info.biSizeImage);
  CloseHandle(file);return ok;
}
template<class Check>
void pageCardChecks(const PopupSkin& skin,Check check,const wchar_t* preview,int previewCount,TestShortcutHive& hive){
  const int dpi=skin.id()?144:96,width=skin.id()?375:480;
  auto px=[&](int v){return MulDiv(v,dpi,96);};
  SkinBuffer canvas(nullptr,px(width),px(520),skin);
  if(!canvas.dc){check(false,"create address card surface");return;}
  WritingDraft draft;draft.active=draft.codex=draft.navigation=true;
  const wstring id=L"0123456789abcdef0123456789abcdef";
  draft.body=L"找个能自定义专注时间的番茄钟";
  draft.turn=id;draft.dialogue=L"网址 · 官网记忆";draft.answer=L"https://example.org/";
  BuddySpeech voice;voice.say(BuddySpeech::Options,1000);
  ShortcutMap keys;RECT art={};wstring labels,notice;
  auto font=[&](int size,int weight,LPCWSTR face=L"Microsoft YaHei UI"){
    return CreateFontW(-px(size),0,0,0,weight,0,0,0,DEFAULT_CHARSET,0,0,CLEARTYPE_QUALITY,0,face);
  };
  auto text=[&](const wstring& s,int left,int top,int right,int h,int size,COLORREF color,int weight=400,
                bool center=false,LPCWSTR face=L"Microsoft YaHei UI"){
    labels+=s+L"\n";
    if(!preview||right<=left)return;
    auto f=font(size,weight,face);auto old=SelectObject(canvas.dc,f);SetTextColor(canvas.dc,color);
    RECT box={px(left),px(top),px(right),px(top+h)};
    DrawTextW(canvas.dc,s.c_str(),-1,&box,DT_SINGLELINE|DT_VCENTER|DT_END_ELLIPSIS|DT_NOPREFIX|(center?DT_CENTER:0));
    SelectObject(canvas.dc,old);DeleteObject(f);
  };
  auto paint=[&](int maxHeight=520,bool waiting=false){
    labels.clear();
    int h=min(maxHeight,draft.height(nullptr,px(width),dpi,voice.enabled));
    draft.draw(canvas,{0,0,px(width),px(h)},text,font,px,width,h,waiting,notice,voice,art,keys);
    return px(h);
  };
  auto hit=[&](RECT r){return draft.hit(MAKELPARAM((r.left+r.right)/2,(r.top+r.bottom)/2));};
  auto both=[&](){
    return hit(draft.joinBox)==WritingDraft::joinButton&&hit(draft.generateBox)==WritingDraft::generateButton&&
      draft.joinBox.right<draft.generateBox.left&&draft.joinBox.top==draft.generateBox.top;
  };
  auto generationOnly=[&](){
    return IsRectEmpty(&draft.joinBox)&&labels.find(L"拼接原网页")==wstring::npos&&
      hit(draft.generateBox)==WritingDraft::generateButton&&draft.generateBox.left==px(12)&&
      draft.generateBox.right==px(width-12)&&!draft.beginPage(WritingDraft::joinButton,true);
  };
  auto toggle=[&](int index){
    int button=hit(draft.siteBoxes[index]);
    return button==20+index&&draft.toggleSite(button-WritingDraft::siteButton);
  };
  auto blocked=[&](){return !draft.beginPage(WritingDraft::joinButton,true)&&!draft.beginPage(WritingDraft::generateButton,true);};
  auto hidden=[&](){return IsRectEmpty(&draft.joinBox)&&IsRectEmpty(&draft.generateBox)&&
    IsRectEmpty(&draft.siteBoxes[0])&&IsRectEmpty(&draft.clearSitesBox)&&blocked()&&!draft.toggleSite(0);};
  auto scalarHeight=paint();
  auto ink=skin.accent(0x9D471F),fill=skin.selected(0xFCE4BA);
  check(labels.find(L"勾选 2 个网址可拼接")!=wstring::npos&&labels.find(L"换一批")!=wstring::npos&&
    labels.find(L"AI 生成网页")!=wstring::npos&&generationOnly()&&draft.selectionFrame().empty()&&
    hit(draft.siteBoxes[0])==20&&IsRectEmpty(&draft.siteBoxes[1])&&IsRectEmpty(&draft.clearSitesBox)&&
    draft.rejectBox.bottom<draft.generateBox.top&&draft.generateBox.bottom<draft.action.top&&hit(draft.rejectBox)==8&&
    hit(draft.action)==1&&hit(draft.back)==2&&hit(draft.copyBox)==5&&hit(draft.follow)==6&&
    GetPixel(canvas.dc,draft.generateBox.left+px(8),draft.generateBox.top+px(15))==RGB(fill>>16,fill>>8,fill),
    "a cached URL starts unchecked with full-width generation and normal actions");
  check(draft.beginPage(hit(draft.generateBox),true)&&draft.pageRequest==L"iw\t"+id&&draft.samePageRequest()&&blocked(),
    "no checked URL keeps the original generation request");
  draft.pageRequest.clear();
  check(!draft.toggleSite(1)&&toggle(0)&&draft.selectionFrame()==id+L"0"&&draft.selection[0].value==draft.answer&&
    draft.addressReceipt(draft.answer)==L"ic\t"+id+L"\t0","one cached URL can be checked without changing its receipt");
  check(paint()==scalarHeight&&generationOnly()&&hit(draft.clearSitesBox)==25&&labels.find(L"已选 1")!=wstring::npos&&
    draft.beginPage(hit(draft.generateBox),true)&&draft.pageRequest==L"iw\t"+id+L"\t"+id+L"0"&&draft.samePageRequest()&&
    !draft.toggleSite(0),"one checkbox prefills generation and cannot be changed during acknowledgement");
  draft.pageRequest.clear();
  check(toggle(0)&&draft.selection.empty(),"uncheck the cached URL");
  const wstring head=L"iZ\t"+id+L"\t",pair=id+L"0"+id+L"1";
  check(draft.pageFrame(L"iZ\t"+id)&&draft.pageFrame(L"iw\t"+id)&&!draft.pageFrame(L"iZ\t"+id+L"x")&&
    !draft.pageFrame(L"iZ\t"+id.substr(0,31)+L"!")&&!draft.pageFrame(L"iz\t"+id)&&
    draft.pageFrame(head+pair)&&!draft.pageFrame(head)&&!draft.pageFrame(head+id+L"0")&&
    !draft.pageFrame(head+pair+id+L"1")&&!draft.pageFrame(head+pair+id+L"5")&&
    !draft.pageFrame(head+pair+id)&&!draft.pageFrame(head+pair+L"\thttps://example.org")&&
    !draft.pageFrame(head+pair+wstring(32,L'A')+L"2")&&
    !draft.pageFrame(head+pair+id+L"2"+id+L"3"+id+L"4"+wstring(32,L'a')+L"1")&&
    replyKind(L"iZ\t"+id)==ReplyKind::Ordinary&&replyKind(L"iz\t"+id)==ReplyKind::Console,
    "support legacy and bounded selection frames without accepting URLs, duplicates or Cocos frames");
  draft.navigation=false;
  check(draft.canMakePage()&&draft.addressReceipt(draft.answer).empty(),"explicit byte-mode URL status never enables a receipt");
  draft.dialogue=L"正文 · 仅本框";paint();
  check(hidden()&&hit(draft.chatBox)==7&&labels.find(L"都不是我想要的")!=wstring::npos,"ordinary links retain transfer to chat and rejection");
  for(auto state:{L"已查项目",L"未查项目",L"仅查来源",L"项目查询失败",L"已查无匹配"}){
    draft.dialogue=wstring(state)+L" · 正文 · 仅本框";paint();
    check(labels.find(wstring(state)+L"\n正文 · 仅本框\n")!=wstring::npos&&
      hit(draft.action)==1&&hit(draft.copyBox)==5&&hidden(),"single-result query status and context occupy separate lines");
  }
  draft.dialogue=L"正文 · 已查项目";
  check(draft.projectStatus().empty(),"task titles cannot supply the query status");
  draft.navigation=true;
  for(auto label:{L"网址 · 已联网 · 仅本框 · 不保存",L"网页链接 · 已联网"}){
    draft.dialogue=label;paint();
    check(hidden()&&hit(draft.action)==1,"private or inferred links cannot start a local page");
  }
  draft.dialogue=L"网址 · 官网直达";
  for(auto bad:{L"file:///a",L"javascript:void(0)",L"https://",L"https:///x",L"http://a b",L"https://a\nb"}){
    draft.answer=bad;check(blocked(),"no page for non-URL answers");
  }
  draft.answer=L"https://example.org/";
  draft.turn[0]=L'G';check(blocked(),"bad turn refused");draft.turn=id;
  draft.depth=2;check(blocked(),"no page from a nested command");draft.depth=1;
  draft.asking=true;check(blocked(),"no page for a clarification");draft.asking=false;
  draft.codex=false;check(blocked(),"an unconfigured API cannot start a page");
  draft.apiConfigured=true;draft.modelLabel=L"OpenAI";draft.modelSession.emplace();paint();
  check(generationOnly()&&draft.pageWire(WritingDraft::generateButton)==L"iw\t"+id,
        "configured API receives the same page tool for a verified address turn");
  draft.codex=true;draft.apiConfigured=false;draft.modelLabel=L"Codex";
  const auto first=L"~#\t"+id+L"\t网址 · 官网直达\t专注计时\thttps://example.org/\t设置专注时间和休息间隔。";
  const auto more=first+L"\t番茄钟\thttps://example.org/timer\t自定义每轮时长，记录今天完成的专注轮次。";
  const auto three=more+L"\t专注记录\thttps://example.org/stats\t查看每周专注时长。";
  if(!draft.picks.read(first,draft.turn,draft.dialogue)||!draft.picks.choose(0,draft.answer)){
    check(false,"parse first streamed URL");return;
  }
  paint();
  check(!draft.canPin()&&IsRectEmpty(&draft.pinBox)&&generationOnly()&&
    hit(draft.picks.rows[0].hit)==10&&hit(draft.siteBoxes[0])==20&&!draft.beginPage(10,true)&&
    !draft.beginPage(WritingDraft::joinButton,false)&&!draft.beginPage(WritingDraft::generateButton,false)&&
    draft.pageRequest.empty(),"first URL is usable and keyboard input never starts either operation");
  if(!draft.picks.extend(three,id,draft.answer)||!draft.picks.choose(1,draft.answer)){
    check(false,"extend address stream");return;
  }
  for(int n=0;n<=2;n++){
    if(n)check(toggle(n-1),"toggle through the checkbox hit target");
    int height=paint();
    check(hit(draft.pinBox)==WritingDraft::pinButton&&draft.follow.right<draft.pinBox.left&&
      (n<2?generationOnly():both())&&draft.selection.size()==size_t(n)&&
      draft.picks.current==1&&draft.answer==L"https://example.org/timer"&&hit(draft.picks.rows[1].hit)==11&&
      draft.siteBoxes[1].right<=draft.picks.rows[1].hit.left&&hit(draft.rejectBox)==8&&
      (n==0?IsRectEmpty(&draft.clearSitesBox):hit(draft.clearSitesBox)==25&&draft.rejectBox.right<draft.clearSitesBox.left),
      "changing the checked set never changes the numbered answer or overlaps another action");
    if(preview&&n==previewCount){
      ThemeIcon ball;BuddyLayers buddy;
      ball.draw(canvas.dc,102,px(13),px(11),px(20));
      buddy.draw(canvas.dc,{},art.left,art.top,art.right-art.left,skin);
      check(saveCard(preview,canvas.dc,height),"save synthetic URL card preview");
    }
  }
  check(draft.selectionFrame()==pair&&labels.find(L"拼接原网页")!=wstring::npos&&
    GetPixel(canvas.dc,draft.joinBox.left+px(8),draft.joinBox.top+px(15))==RGB(ink>>16,ink>>8,ink)&&
    !draft.beginPage(WritingDraft::joinButton,false),"two checks reveal a mouse-only themed join button");
  paint(226);
  check(both()&&draft.rejectBox.bottom<draft.joinBox.top&&draft.picks.rows.back().hit.bottom<draft.rejectBox.top&&
    draft.generateBox.bottom<draft.action.top&&hit(draft.rejectBox)==8&&hit(draft.copyBox)==5&&hit(draft.clearSitesBox)==25,
    "compact layout clears the candidate rows, batch, clear, copy and insertion buttons");
  draft.floating=true;paint();
  check(both()&&hit(draft.action)==1&&draft.beginPage(hit(draft.joinBox),true)&&
    draft.pageRequest==head+pair&&draft.samePageRequest()&&blocked(),"a floating join click sends only ordered turn and row references");
  const auto five=three+L"\t四\thttps://example.org/4\t说明\t五\thttps://example.org/5\t说明";
  paint();
  check(hidden()&&draft.picks.extend(five,id,draft.answer)&&draft.samePageRequest()&&
    draft.picks.current==1&&draft.answer==L"https://example.org/timer","page acknowledgement does not block streaming or reset selection");
  draft.pageRequest.clear();draft.floating=false;
  check(!draft.pageAccepted(1,L"!\t本轮已过期",notice)&&notice==L"本轮已过期","show a broker refusal");
  paint();
  check(both()&&draft.answer==L"https://example.org/timer"&&
    draft.addressReceipt(draft.answer)==L"ic\t"+id+L"\t1"&&!draft.pageAccepted(-1,L"ok",notice)&&
    !draft.pageAccepted(1,L"+\tok",notice)&&draft.pageAccepted(1,L"ok",notice),"failure keeps the exact selection, only an exact acknowledgement succeeds");
  check(draft.picks.choose(4,draft.answer)&&toggle(4)&&toggle(2)&&toggle(3)&&draft.selection.size()==5,
    "up to five sites can be checked in any order");
  paint(260);
  check(both()&&hit(draft.picks.rows.back().hit)==14&&hit(draft.siteBoxes[4])==24&&hit(draft.rejectBox)==8&&
    draft.picks.rows.back().hit.bottom<draft.rejectBox.top&&!draft.beginPage(14,true)&&
    draft.selectionFrame()==pair+id+L"4"+id+L"2"+id+L"3","short screen keeps all five checkboxes, numbers and batch action separate");
  const wstring next(32,L'b');
  auto batch=L"~@\t"+next+L"\t网址 · 已联网\t保留\thttps://example.org/timer\t新网址\thttps://example.org/new";
  if(!draft.picks.read(batch,draft.turn,draft.dialogue)||!draft.picks.choose(1,draft.answer)){
    check(false,"load another batch");return;
  }
  paint();
  check(labels.find(L"已选 5")!=wstring::npos&&draft.siteChecked(draft.picks.rows[0].value)&&
    !toggle(1)&&toggle(0)&&!draft.siteChecked(draft.picks.rows[0].value)&&toggle(1)&&draft.selection.size()==5,
    "a later batch reflects checked URLs, counts offscreen rows and rejects a sixth URL");
  const auto refs=id+L"0"+id+L"4"+id+L"2"+id+L"3"+next+L"1";
  check(draft.beginPage(hit(draft.generateBox),true)&&draft.pageRequest==L"iw\t"+next+L"\t"+refs&&
    draft.samePageRequest(),"preserve the original index and order across batches");
  draft.selection.clear();
  check(!draft.samePageRequest(),"clearing a previous selection invalidates its pending request");
  draft.pageRequest.clear();paint();
  check(generationOnly()&&draft.selectionFrame().empty()&&IsRectEmpty(&draft.clearSitesBox)&&
    draft.answer==L"https://example.org/new","clear returns to generation only without changing the active URL");
  check(!draft.acceptsPictures()&&IsRectEmpty(&draft.addPicture),"address card has no image button");
  {
    auto& rows=draft.picks;
    wstring six=five+L"\t六\thttps://example.org/6\t第六条简介",eleven=six;
    for(int n=7;n<=11;n++)eleven+=L"\t第"+to_wstring(n)+L"项\thttps://example.org/"+to_wstring(n)+L"\t说明";
    if(!rows.read(six,draft.turn,draft.dialogue)||!rows.choose(4,draft.answer)){
      check(false,"read more than five verified choices");return;
    }
    paint();
    check(rows.paged()&&rows.pages()==2&&rows.visible()==5&&rows.pageTarget(-1)<0&&
      IsRectEmpty(&draft.prevChoiceBox)&&hit(draft.nextChoiceBox)==WritingDraft::nextChoices&&
      draft.nextChoiceBox.bottom<=rows.rows[0].hit.top&&rows.relative(1)==5&&toggle(4),
      "more choices add navigation without changing the first five slots");
    check(rows.choose(rows.pageTarget(1),draft.answer)&&rows.atSlot(0)==5&&rows.atSlot(1)<0&&
      rows.rows[rows.current].intro==L"第六条简介"&&rows.relative(1)==0&&rows.relative(-1)==4,
      "a partially filled page uses its own numbers and global up/down");
    paint();
    check(hit(rows.rows[5].hit)==10&&IsRectEmpty(&draft.siteBoxes[1])&&hit(draft.prevChoiceBox)==WritingDraft::prevChoices&&
      IsRectEmpty(&draft.nextChoiceBox)&&toggle(0)&&draft.answer==L"https://example.org/6"&&
      draft.addressReceipt(draft.answer)==L"ic\t"+id+L"\t5"&&
      draft.pageWire(WritingDraft::joinButton)==head+L"@"+id+L"0004"+id+L"0005",
      "second page checkbox, selection and URL receipt retain global handles");
    check(rows.extend(eleven,id,draft.answer)&&rows.current==5&&rows.pages()==3&&rows.visible()==5&&
      rows.choose(rows.atSlot(4),draft.answer)&&draft.answer==L"https://example.org/10",
      "background results preserve the current page and populate slots");
    paint(260);
    check(hit(rows.rows[9].hit)==14&&hit(draft.siteBoxes[4])==24&&rows.rows[9].hit.bottom<=draft.rejectBox.top&&
      hit(draft.nextChoiceBox)==WritingDraft::nextChoices&&hit(draft.prevChoiceBox)==WritingDraft::prevChoices,
      "compact second page keeps all row, checkbox and paging targets separate");
    check(rows.wheelTarget(-60)<0&&rows.wheelTarget(-60)==10&&rows.choose(rows.pageTarget(1),draft.answer),
      "precision wheel accumulates before advancing");
    draft.floating=true;paint();
    check(rows.wheelTarget(-120)<0&&rows.wheelTarget(120)==5&&hit(rows.rows[10].hit)==10&&
      hit(draft.action)==1&&hit(draft.prevChoiceBox)==WritingDraft::prevChoices&&
      toggle(0)&&draft.addressReceipt(draft.answer)==L"ic\t"+id+L"\t10"&&
      draft.pageWire(WritingDraft::generateButton)==L"iw\t"+id+L"\t@"+id+L"0004"+id+L"0005"+id+L"0010",
      "floating page keeps the absolute double-digit selection without inserting");
    auto start=head+L"@"+id+L"0000"+id;
    check(!draft.pageFrame(start+L"0004")&&!draft.pageFrame(start+L"00?7")&&!draft.pageFrame(start+L"2730")&&
      !draft.pageFrame(start+L"0010"+id+L"0010")&&draft.pageFrame(start+L"2729"),
      "reject forged, duplicated and noncanonical extended selection handles");
    draft={};notice.clear();draft.active=draft.codex=draft.attach=true;
    wstring assets=L"~#\t"+id+L"\t已查项目 · 预制体搜索"
      L"\t活动主界面\tFestivalJourneyMainPanel\t活动主界面，负责背景、花灯和奖励区域布局。"
      L"\t花灯奖励单元\tItemFestivalJourneyReward\t显示花灯奖励。"
      L"\t奖励选择弹窗\tFestivalJourneyRewardPop\t选择奖励的弹出窗口。"
      L"\t奖励选择卡片\tItemFestivalJourneyCard\t展示单项奖励。"
      L"\t花灯特效\tFestival_Lantern\t播放花灯点亮特效。";
    for(int n=6;n<=12;n++){
      auto suffix=to_wstring(n);
      assets+=L"\t候选 "+suffix+L"\tFestivalPage"+suffix+L"\t按名称查找第 "+suffix+L" 个活动页面。";
    }
    if(!rows.read(assets,draft.turn,draft.dialogue)||!rows.choose(7,draft.answer)){
      check(false,"load paged asset candidates");return;
    }
    paint();
    check(labels.find(L"2 / 3")!=wstring::npos&&labels.find(L"3  简介")!=wstring::npos&&labels.find(L"已查项目\n")!=wstring::npos&&
      labels.find(L"FestivalPage8")!=wstring::npos&&labels.find(L"Festival_Lantern")==wstring::npos&&
      hit(rows.rows[7].hit)==12&&hit(draft.copyBox)==5&&hit(draft.action)==1&&hit(draft.rejectBox)==8,
      "asset labels, description, selection and actions on the middle page");
    auto pinTargets=[&](){
      return hit(draft.follow)==6&&hit(draft.chatBox)==7&&hit(draft.pinBox)==WritingDraft::pinButton&&
        hit(draft.settingsBox)==WritingDraft::settingsButton&&hit(draft.closeBox)==4&&
        draft.follow.right<draft.chatBox.left&&draft.chatBox.right<draft.pinBox.left&&
        draft.pinBox.right<draft.settingsBox.left;
    };
    auto pin=draft.pinBox;
    check(pinTargets()&&!draft.pinned&&!draft.passesTyping()&&(width<480||labels.find(L"固定\n")!=wstring::npos),
      "pin fits beside follow-up, chat, model and settings");
    auto guideFlag=[&](const wchar_t* key,DWORD value){return hive.setting(key,REG_DWORD,&value,sizeof(value));};
    check(guideFlag(L"GuidePinSeen",0)&&guideFlag(L"GuideTipsOff",1),"disable tips in isolated profile");
    draft.pinGuide.prepare();
    const int baseline=paint();
    auto slot=rows.rows[7].hit;
    draft.pinGuide.presented();
    check(!draft.pinGuide.active&&!ModelBinding::setting(L"GuidePinSeen"),"disabled guide leaves tip unread");
    check(guideFlag(L"GuideTipsOff",0),"enable tips in isolated profile");
    draft.pinGuide={};draft.pinGuide.prepare();
    notice=L"已复制";paint();draft.pinGuide.presented();
    check(!draft.pinGuide.drawn&&labels.find(L"已查项目\n已复制\n")!=wstring::npos&&!ModelBinding::setting(L"GuidePinSeen"),
      "pin tip never replaces a notice");
    notice.clear();draft.floating=true;paint();
    check(!draft.pinGuide.drawn,"parked card defers pin tip");
    draft.floating=false;draft.failure=L"请重试";paint();
    check(!draft.pinGuide.drawn,"pin tip never replaces an error");
    draft.failure.clear();
    check(paint()==baseline&&pinTargets()&&EqualRect(&pin,&draft.pinBox)&&EqualRect(&slot,&rows.rows[7].hit)&&
      draft.pinGuide.drawn&&labels.find(L"就能连续选答案")!=wstring::npos&&!ModelBinding::setting(L"GuidePinSeen"),
      "pin tip uses the existing description row and preserves targets");
    draft.pinGuide.presented();paint();
    check(ModelBinding::setting(L"GuidePinSeen")&&draft.pinGuide.drawn,"keep tip readable on repaint");
    draft.pinGuide={};draft.pinGuide.prepare();paint();
    check(!draft.pinGuide.active&&!draft.pinGuide.drawn,"do not repeat the tip on the next result");
    check(guideFlag(L"GuidePinSeen",0),"reset tip in isolated profile");
    draft.pinGuide={};draft.pinGuide.prepare();paint();
    check(draft.pinGuide.drawn,"reset allows another pin tip");
    voice.enabled=false;paint();
    check(pinTargets()&&(width<480||labels.find(L"固定连选")!=wstring::npos),"quiet mode uses a wide pin caption only");
    voice.enabled=true;
    draft.pinned=true;paint();
    check(!draft.pinGuide.drawn,"pinned cards stop teaching the pin");
    const auto enter=keys.label(Shortcut::DraftEnter)+L"  上屏";
    check(pinTargets()&&EqualRect(&pin,&draft.pinBox)&&!draft.passesTyping()&&labels.find(enter)!=wstring::npos,
      "pin keeps the keyboard shortcuts until a successful insertion");
    draft.pinnedInput=true;rows.choose(0,draft.answer);
    int height=paint();
    check(pinTargets()&&draft.passesTyping()&&draft.clickToFill()&&hit(rows.rows[0].hit)==10&&hit(draft.action)==1&&
      labels.find(L"共 12 项")!=wstring::npos&&labels.find(L"滚轮")!=wstring::npos&&labels.find(enter)==wstring::npos&&
      labels.find(L"已查项目\n")!=wstring::npos&&labels.find(L"打字")!=wstring::npos&&(width<480||labels.find(L"已固定\n")!=wstring::npos),
      "pinned typing keeps mouse choices and stops advertising keyboard actions");
    if(preview&&previewCount==9){
      ThemeIcon ball;BuddyLayers buddy;
      ball.draw(canvas.dc,102,px(13),px(11),px(20));
      buddy.draw(canvas.dc,{},art.left,art.top,art.right-art.left,skin);
      check(saveCard(preview,canvas.dc,height),"save synthetic pinned choices card");
    }
    draft.floating=draft.parked=true;paint();
    check(pinTargets()&&!draft.clickToFill()&&labels.find(L"已查项目\n")!=wstring::npos&&labels.find(L"回原窗口")!=wstring::npos,
      "parked choices retain the pin without granting insert permission");
    paint(520,true);
    check(IsRectEmpty(&draft.pinBox)&&hit(pin)!=WritingDraft::pinButton&&labels.find(L"已查项目")==wstring::npos,
      "busy cards clear stale pin targets and query status");
  }
  draft={};notice.clear();draft.active=draft.codex=true;
  draft.append(L"帮我比较这两张图片的配色");
  auto original=paint();
  check(hit(draft.addPicture)==DraftPictures::addButton&&draft.addPicture.right<draft.action.left,
        "image picker independent of generate");
  ComPtr<IWICImagingFactory> factory;
  if(FAILED(CoCreateInstance(CLSID_WICImagingFactory,nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(&factory)))){
    check(false,"image factory");return;
  }
  // A tiny uncompressed BGR file, without touching a user's clipboard.
  BYTE bitmap[58]={'B','M',58};bitmap[10]=54;bitmap[14]=40;
  bitmap[18]=bitmap[22]=bitmap[26]=1;bitmap[28]=24;bitmap[54]=0xa4;bitmap[55]=0xb3;bitmap[56]=0x35;
  DraftPicture decoded;
  check(decoded.decode(factory.Get(),bitmap,sizeof(bitmap))&&decoded.data[0]==1&&decoded.data[1]==1&&
    (decoded.data[2]&0xffffff)==0x35b3a4,"decode a BMP into the submitted RGB snapshot");
  check(!DraftPicture::dimensions(16000,16000)&&!DraftPicture::dimensions(0,100)&&
    !DraftPicture().decode(factory.Get(),bitmap,7),"reject oversized and incomplete pictures");
  for(int k=0;k<2;k++){
    vector<DWORD> pixels(80*54,k?0xfff7dfad:0xffb0dfee);
    for(int y=7;y<47;y++)for(int x=8;x<72;x++)
      if((x-40)*(x-40)+(y-29)*(y-29)<169)pixels[80*y+x]=k?0xffab5234:0xff146678;
    ComPtr<IWICBitmap> bmp;
    auto picture=make_shared<DraftPicture>();
    if(FAILED(factory->CreateBitmapFromMemory(80,54,GUID_WICPixelFormat32bppBGRA,320,
      UINT(pixels.size()*4),reinterpret_cast<BYTE*>(pixels.data()),&bmp))||!picture->snapshot(factory.Get(),bmp.Get())){
      check(false,"snapshot image");return;
    }
    draft.pictures.items.push_back(move(picture));
  }
  auto suffix=draft.pictures.suffix();
  check(suffix.size()==71&&suffix.substr(0,7)==L"\t@pics:"&&suffix.substr(7,32)!=suffix.substr(39)&&
    draft.commandBody().find(suffix)==wstring::npos,"image references are distinct and kept out of text");
  auto pictureHeight=paint();
  check(pictureHeight>original&&hit(draft.removePicture[0])==DraftPictures::removeButton&&
    hit(draft.removePicture[1])==DraftPictures::removeButton+1&&draft.removePicture[1].bottom<draft.draftView.top&&
    !draft.applyInputSettings(true,0)&&!draft.attach&&labels.find(L"不截窗口")!=wstring::npos,"reopening settings with manual pictures cannot add a window capture");
  if(preview&&previewCount==3)check(saveCard(preview,canvas.dc,pictureHeight),"save synthetic picture card");
  draft.codex=false;draft.apiConfigured=true;draft.modelLabel=L"DeepSeek";draft.modelSession.emplace();paint();
  check(!draft.applyInputSettings(true,0)&&!draft.attach&&draft.pictures.suffix()==suffix&&
    hit(draft.removePicture[0])==DraftPictures::removeButton&&labels.find(L"Flash 识图 · 所选模型回答")!=wstring::npos&&
    labels.find(L"不截窗口")!=wstring::npos,"manual DeepSeek pictures identify the selected model and suppress automatic capture");
  for(auto name:{L"兼容 API",L"AIOA"}){
    draft.modelLabel=name;paint();
    check(!draft.applyInputSettings(true,0)&&!draft.attach&&draft.pictures.suffix()==suffix&&
          hit(draft.addPicture)==DraftPictures::addButton&&hit(draft.removePicture[1])==DraftPictures::removeButton+1&&
          labels.find(L"需支持识图")!=wstring::npos&&labels.find(L"Flash")==wstring::npos,
          "selected APIs keep manual picture controls and suppress capture without a second vision provider");
  }
  draft.codex=true;draft.apiConfigured=false;draft.modelLabel=L"Codex";
  draft.omitWindow=true;
  draft.previous.pictures=draft.pictures;
  draft.pictures.items.clear();
  check(draft.pictures.suffix().empty()&&draft.previous.pictures.suffix()==suffix&&
    !draft.applyInputSettings(true,0)&&!draft.attach,"removing a picture does not silently turn window capture back on");
  draft.depth=2;paint();
  check(!draft.acceptsPictures()&&IsRectEmpty(&draft.addPicture),"subcommand cannot inherit manual images");
  auto images=move(draft.previous.pictures);
  draft={};draft.active=draft.codex=draft.attach=true;
  draft.append(L"报错了，帮我修一下");
  int withoutTerminal=paint();
  check(!draft.terminalControls()&&draft.terminalSuffix().empty(),"non-terminal field has no terminal mode");
  draft.terminalContext=true;
  int terminalHeight=paint();
  check(hit(draft.settingsBox)==WritingDraft::settingsButton&&draft.effort.chip.right<draft.settingsBox.left&&
    draft.settingsBox.right<draft.closeBox.left&&draft.settingsBox.bottom<draft.draftView.top&&
    labels.find(L"\xE713")!=wstring::npos&&(width<480||labels.find(L"设置")!=wstring::npos),
    "settings, model, close and editor are separate");
  check(terminalHeight==withoutTerminal&&draft.terminalSuffix().empty()&&
    labels.find(L"本次读取")==wstring::npos&&labels.find(L"本次不读")==wstring::npos&&
    labels.find(L"自动判断")==wstring::npos&&labels.find(L"可能附整窗截图")!=wstring::npos&&
    draft.hit(MAKELPARAM(px(202),px(20)))!=3&&hit(draft.action)==1,
    "no terminal selector row or screenshot hit area in automatic mode");
  auto terminalShot=[&](int index,int h){
    if(!preview||previewCount!=index)return;
    ThemeIcon ball;BuddyLayers buddy;
    ball.draw(canvas.dc,102,px(13),px(11),px(20));
    if(!IsRectEmpty(&art))buddy.draw(canvas.dc,{},art.left,art.top,art.right-art.left,skin);
    check(saveCard(preview,canvas.dc,h),"save synthetic terminal read state");
  };
  terminalShot(4,terminalHeight);
  check(draft.applyInputSettings(false,2)&&!draft.attach&&!draft.previewMode()&&
    draft.terminalSuffix()==L"\t@term:0"&&paint()==terminalHeight&&draft.body==L"报错了，帮我修一下",
    "returning from settings updates both permissions and preserves the draft");
  draft.chatOnly=true;draft.effort.expanded=true;draft.pictures=move(images);draft.applyInputSettings(false,0);paint();
  check(labels.find(L"仅附所选图片")!=wstring::npos&&draft.effort.options[0].bottom<draft.removePicture[0].top&&
    draft.removePicture[0].bottom<draft.draftView.top,"pictures and effort selector fit without a terminal row");
  draft.applyInputSettings(true,1);paint();
  check(draft.terminalSuffix().empty()&&draft.pictures.suffix()==suffix&&labels.find(L"最多 100 行")!=wstring::npos&&
    labels.find(L"预览文本")!=wstring::npos&&hit(draft.action)==1&&!draft.showTerminalPanel()&&!draft.attach,
    "preview mode waits for an explicit local read without exposing a send action");
  draft.effort.expanded=false;draft.chatOnly=false;
  draft.terminalReading=true;
  int readingHeight=paint();
  check(!draft.terminalReady()&&IsRectEmpty(&draft.action)&&IsRectEmpty(&draft.terminalToggleBox)&&
    IsRectEmpty(&draft.terminalRetryBox)&&draft.terminalSuffix().empty()&&
    labels.find(L"正在读取终端文本")!=wstring::npos&&labels.find(L"不截窗口")!=wstring::npos,
    "read in progress suppresses submission and screenshot");
  terminalShot(6,readingHeight);
  const wstring header=L"+\t"+id+L"\t1\t";
  const wstring excerpt=L"PS C:\\Demo> Get-Content .\\notes.txt\r\nGet-Content : 找不到路径 C:\\Demo\\notes.txt\n"
    L"所在位置 行:1 字符:1\n+ Get-Content .\\notes.txt\n+ ~~~~~~~~~~~~~~~~~~~~~~~\n"
    L"    + CategoryInfo\t: ObjectNotFound\n    + FullyQualifiedErrorId : PathNotFound\nPS C:\\Demo>";
  draft.terminalReply(header+excerpt);
  check(paint()==readingHeight&&draft.terminalReady()&&draft.terminalText==excerpt&&
    draft.terminalSuffix()==L"\t@term:1:"+id&&draft.commandBody().find(excerpt)==wstring::npos&&
    labels.find(L"已读取 8 行 · 已脱敏")!=wstring::npos&&labels.find(L"预览")!=wstring::npos&&
    hit(draft.action)==1&&hit(draft.terminalToggleBox)==WritingDraft::terminalToggle&&
    hit(draft.terminalRetryBox)==WritingDraft::terminalRetry&&
    draft.terminalToggleBox.right<draft.terminalRetryBox.left&&IsRectEmpty(&draft.terminalView),
    "ready snapshot keeps the full multiline text local and only sends a reference");
  draft.terminalExpanded=true;
  int panelHeight=paint();
  check(panelHeight==readingHeight+px(WritingDraft::terminalPanel)&&labels.find(L"收起")!=wstring::npos&&
    draft.terminalToggleBox.bottom<draft.terminalView.top&&draft.terminalView.bottom<draft.removePicture[0].top&&
    draft.removePicture[0].bottom<draft.draftView.top&&hit(draft.removePicture[0])==DraftPictures::removeButton&&
    !hit(draft.terminalView)&&draft.terminalMaxOffset>0&&!draft.terminalEnds.empty()&&
    draft.terminalEnds.back()==int(excerpt.size())&&draft.draftVisible(),"expanded preview leaves pictures and editor independent");
  terminalShot(7,panelHeight);
  auto oldOffset=draft.offset;auto oldCaret=draft.caret();
  draft.scrollTerminal(1000000);paint();
  check(draft.terminalOffset==draft.terminalMaxOffset&&draft.offset==oldOffset&&draft.caret()==oldCaret&&
    draft.terminalText==excerpt&&draft.pictures.suffix()==suffix,"scrolling the terminal never changes the prompt");
  draft.scrollTerminal(-1000000);
  auto oldToggle=draft.terminalToggleBox;
  draft.childPending=true;paint();
  check(!draft.terminalOffset&&IsRectEmpty(&draft.terminalView)&&IsRectEmpty(&draft.terminalToggleBox)&&
    hit(oldToggle)!=WritingDraft::terminalToggle,"child confirmation isolates the terminal preview");
  draft.childPending=false;draft.terminalExpanded=false;paint(520,true);
  check(labels.find(L"本次读取")==wstring::npos&&IsRectEmpty(&draft.action)&&
    IsRectEmpty(&draft.terminalToggleBox)&&IsRectEmpty(&draft.terminalRetryBox)&&hit(draft.back)==2,
    "generation hides all read controls");
  draft.terminalReply(L"!\t未能获取终端文本，请重试");
  int failedHeight=paint();
  check(!draft.terminalReady()&&draft.terminalToken.empty()&&draft.terminalText.empty()&&!draft.terminalMasked&&
    draft.terminalEnds.empty()&&hit(draft.action)==1&&IsRectEmpty(&draft.terminalToggleBox)&&
    IsRectEmpty(&draft.terminalRetryBox)&&labels.find(L"重新预览")!=wstring::npos&&labels.find(L"未能获取终端文本")!=wstring::npos,
    "read failure clears the previous result and provides one retry action plus reason");
  terminalShot(8,failedHeight);
  draft.terminalReply(L"+\t"+id+L"\t0\t"+wstring(7999,L'a')+L'尾');
  draft.terminalExpanded=true;paint();
  check(draft.terminalReady()&&!draft.terminalMasked&&labels.find(L"已脱敏")==wstring::npos&&
    !draft.terminalEnds.empty()&&draft.terminalEnds.back()==8000&&draft.terminalMaxOffset>0,
    "maximum unbroken excerpt reaches its last character");
  bool badTerminal=false;
  for(const auto& response:vector<wstring>{L"",L"!\t",L"!\tx\ny",header,header+wstring(8001,L'x'),
      L"+\t"+id+L"\t2\tx",L"+\tA"+id.substr(1)+L"\t0\tx",L"+\t"+id.substr(1)+L"\t0\tx",
      header+wstring(1,0),header+wstring(1,0xd800),header+L"\x1b[1m"}){
    draft.terminalReply(response);
    if(draft.terminalReady()||draft.terminalError.empty()||!draft.terminalToken.empty()||
       !draft.terminalText.empty()||draft.terminalExpanded||!draft.terminalEnds.empty())badTerminal=true;
  }
  draft.resetTerminal();
  check(!badTerminal&&draft.terminalMode==1&&draft.terminalError.empty()&&draft.terminalSuffix().empty(),
    "invalid excerpts never retain data or an unreviewed read marker");
  draft.terminalReply(header+excerpt);draft.pictures.items.clear();
  check(draft.applyInputSettings(true,2)&&!draft.terminalReady()&&draft.terminalText.empty()&&
    draft.terminalToken.empty()&&paint()==terminalHeight&&draft.terminalSuffix()==L"\t@term:0"&&
    labels.find(L"将附整窗截图")!=wstring::npos,"terminal opt out invalidates preview and keeps screenshot independent");
  draft.depth=2;paint();
  check(!draft.terminalControls()&&draft.terminalSuffix().empty(),"nested draft has no terminal mode");
  draft.depth=1;draft.field=L'u';draft.applyInputSettings(true,1);paint();
  check(!draft.attach&&!draft.terminalControls()&&draft.terminalSuffix().empty(),"address has no terminal mode or screenshot");
  draft.field=L'd';draft.chatOnly=false;draft.effort.expanded=false;draft.dialogue=L"终端文本 · 已脱敏";
  draft.answer=L"Get-ChildItem";draft.turn=id;paint();
  check(!draft.terminalControls()&&draft.terminalSuffix().empty()&&
    labels.find(draft.dialogue)!=wstring::npos&&labels.find(L"已附整窗截图")==wstring::npos,
    "text result reports the source in the footer");
  draft={};draft.active=draft.codex=true;
  draft.append(L"整理周报");paint();
  auto oldModel=draft.effort.chip;
  draft.childPending=true;
  int confirmHeight=paint();
  check(labels.find(L"创建第 2 层")!=wstring::npos&&labels.find(L"光标位置")!=wstring::npos&&
    hit(draft.childCreateBox)==WritingDraft::createChild&&hit(draft.childCancelBox)==WritingDraft::cancelChild&&
    hit(draft.childCloseBox)==WritingDraft::cancelChild&&hit(draft.childLessBox)==WritingDraft::literalLess&&
    !draft.acceptsPictures()&&!draft.draftVisible()&&hit(oldModel)!=CommandEffort::toggle&&IsRectEmpty(&draft.settingsBox)&&
    draft.childLessBox.right<draft.childCancelBox.left&&draft.childCancelBox.right<draft.childCreateBox.left&&
    draft.childCreateBox.bottom<confirmHeight,"child confirmation isolates buttons and hides the editor");
  if(preview&&previewCount==5)check(saveCard(preview,canvas.dc,confirmHeight),"save child confirmation card");
  draft.depth=4;draft.selectAll();paint();
  check(labels.find(L"创建第 5 层")!=wstring::npos&&labels.find(L"替换第 4 层选中的文字")!=wstring::npos&&
    draft.hasSelection()&&draft.body==L"整理周报","child confirmation reports the destination of a selected range");
}
// Read the versioned core as a resource file only. All skin writes target
// the private volatile hive and all painting is off-screen.
HINSTANCE instance=nullptr;
int skinChecks(const wchar_t* core,const wchar_t* preview,int previewCount,DWORD previewPalette){
  TestShortcutHive hive;
  if(!hive.start())return 2;
  instance=LoadLibraryExW(core,nullptr,LOAD_LIBRARY_AS_DATAFILE);
  if(!instance){printf("FAIL skin resources\n");return 2;}
  PopupSkin skin;
  int errors=0;
  auto check=[&](bool ok,const char* name){
    if(!ok){printf("FAIL skin %lu %s %s\n",skin.id(),skin.dark()?"dark":"light",name);++errors;}
  };
  auto choose=[&](DWORD id){
    return hive.setting(L"SkinId",REG_DWORD,&id,sizeof(id))&&skin.refresh();
  };
  auto setDark=[&](DWORD value){
    return hive.setting(L"SkinDark",REG_DWORD,&value,sizeof(value))&&skin.refresh();
  };
  check(PopupSkin::count==9&&!skin.refresh()&&!skin.id()&&!skin.dark(),"missing setting uses original theme");
  {
    wstring packet=L"~@\t\t资源",id,scope,value;
    for(int i=0;i<6;++i)packet+=L"\t选项\t"+wstring(1250,L'a'+i);
    packet+=L"\t最后\t"+wstring(CommandChoices::packetUnits-packet.size()-4,L'z');
    CommandChoices large;
    check(large.read(packet,id,scope)&&large.visible()==5&&large.rows.size()==7&&
      !large.read(packet+L"x",id,scope)&&large.choose(6,value)&&value==packet.substr(packet.rfind(L'\t')+1),
      "full paged frame accepted, oversized replay does not touch prior candidates");
  }
  BuddyLayers buddy;ThemeIcon paw;
  vector<vector<DWORD>> rendered;
  SkinBuffer tile(nullptr,96,96);
  if(!tile.dc)return 2;
  BITMAP bitmap={};
  if(!GetObjectW(GetCurrentObject(tile.dc,OBJ_BITMAP),sizeof(bitmap),&bitmap)||!bitmap.bmBits)return 2;
  auto portrait=[&](const BuddyMotion& pose){
    tile.panel({0,0,96,96},0,0xFFFFFF);
    buddy.draw(tile.dc,pose,0,0,96,skin);
    GdiFlush();
    auto pixels=static_cast<const DWORD*>(bitmap.bmBits);
    return vector<DWORD>(pixels,pixels+96*96);
  };
  BuddyMotion burst;burst.tail=9;burst.lid=3;burst.ear=3;burst.nod=6;
  auto rgb=[](DWORD c){return RGB(c>>16,c>>8,c);};
  auto luminance=[](COLORREF color){
    auto linear=[](double c){c/=255.;return c<=.04045?c/12.92:pow((c+.055)/1.055,2.4);};
    return .2126*linear(GetRValue(color))+.7152*linear(GetGValue(color))+.0722*linear(GetBValue(color));
  };
  for(DWORD palette=0;palette<2*PopupSkin::count;palette++){
    const DWORD id=palette%PopupSkin::count;
    if(palette==PopupSkin::count)check(choose(0)&&setDark(1)&&skin.dark()&&!skin.id(),"mode-only update");
    if(id)check(choose(id)&&skin.id()==id&&!skin.refresh(),"re-read cached setting");
    check(skin.dark()==(palette>=PopupSkin::count),"skin change preserves the current mode");
    auto still=portrait({});
    check((portrait(burst)==still)==(id!=0),"only original buddy follows motion");
    if(skin.dark()){
      check(id<rendered.size()&&still==rendered[id],"same mascot at night");
      check(skin.onAccent()==rgb(skin.paper()),"dark badge text on bright accents");
      for(auto surface:{skin.paper(),skin.wash(),skin.soft(0),skin.selected(0),skin.highlight(0)})
        for(auto color:{skin.ink(),skin.label(0)})
          check(luminance(color)+.05>=4.5*(luminance(rgb(surface))+.05),"contrast for night text and accents");
    }else{
      check(any_of(still.begin(),still.end(),[](DWORD pixel){return (pixel&0xffffff)!=0xffffff;})&&
            find(rendered.begin(),rendered.end(),still)==rendered.end(),"distinct mascot at same DPI");
      rendered.push_back(move(still));
    }
    check(FindResourceW(instance,MAKEINTRESOURCEW(skin.paw()),RT_GROUP_ICON)!=nullptr,"paw resource");
    tile.panel({0,0,96,96},0,0xffffff);
    paw.draw(tile.dc,skin.paw(),0,0,48);
    if(id||skin.dark())check(GetPixel(tile.dc,24,30)==skin.label(0),"same-size paw refreshed");
    WritingDraft draft;draft.active=draft.codex=true;draft.answer=L"one";
    draft.picks.rows={{L"one"},{L"two"}};
    BuddySpeech voice;ShortcutMap shortcuts;RECT art={};
    SkinBuffer canvas(nullptr,480,320,skin);
    if(!canvas.dc)return 2;
    COLORREF badge=CLR_INVALID;
    auto text=[&](const wstring& value,int,int,int,int,int,COLORREF color,auto...){
      if(value==L"1")badge=color;
    };
    auto font=[](int size,int weight){return CreateFontW(-size,0,0,0,weight,0,0,0,DEFAULT_CHARSET,0,0,CLEARTYPE_QUALITY,0,L"Microsoft YaHei UI");};
    draft.draw(canvas,{0,0,480,320},text,font,[](int x){return x;},480,320,false,L"",voice,art,shortcuts);
    check(badge==skin.onAccent()&&GetPixel(canvas.dc,30,60)==rgb(skin.accent(0xA64B20))&&
          GetPixel(canvas.dc,80,60)==rgb(skin.selected(0xFFDF9F))&&
          draft.hit(MAKELPARAM(80,60))==10&&draft.answer==L"one","command badge, selection and hit target");
    pageCardChecks(skin,check,palette==previewPalette?preview:nullptr,previewCount,hive);
  }
  check(choose(MAXDWORD)&&!skin.id()&&skin.dark(),"out-of-range skin preserves dark mode");
  check(setDark(0)&&!skin.dark()&&!skin.id()&&portrait({})==rendered[0],"return to original");
  check(choose(1)&&choose(MAXDWORD)&&!skin.id(),"out-of-range fallback");
  DWORD invalid=2;
  check(setDark(1)&&setDark(invalid)&&!skin.dark(),"out-of-range mode fallback");
  check(setDark(1)&&hive.setting(L"SkinDark",REG_BINARY,&invalid,sizeof(invalid))&&
        skin.refresh()&&!skin.dark(),"mistyped mode fallback");
  check(choose(1)&&hive.setting(L"SkinId",REG_BINARY,&invalid,sizeof(invalid))&&
        skin.refresh()&&!skin.id(),"mistyped registry fallback");
  check(hive.restore(),"cleanup");
  FreeLibrary(instance);instance=nullptr;
  printf("%s %lu skin palettes and portraits (light and dark)\n",errors?"FAIL":"OK",PopupSkin::count);
  return errors?1:0;
}
template<class Check>
void backgroundWritingChecks(Check check){
  // Check the actual nonblocking reader without a broker or desktop input.
  auto name=L"\\\\.\\pipe\\Eevee.Check.Pending."+to_wstring(GetCurrentProcessId());
  HANDLE server=CreateNamedPipeW(name.c_str(),PIPE_ACCESS_DUPLEX|FILE_FLAG_FIRST_PIPE_INSTANCE,
    PIPE_TYPE_MESSAGE|PIPE_READMODE_MESSAGE|PIPE_REJECT_REMOTE_CLIENTS,1,32768,4096,0,nullptr);
  if(server==INVALID_HANDLE_VALUE){check(false,"create background test pipe");return;}
  HANDLE reader=CreateFileW(name.c_str(),GENERIC_READ|GENERIC_WRITE,0,nullptr,OPEN_EXISTING,0,nullptr);
  if(reader==INVALID_HANDLE_VALUE){CloseHandle(server);check(false,"open background test pipe");return;}
  DWORD mode=PIPE_READMODE_MESSAGE|PIPE_NOWAIT;
  ReplyIssue issue=ReplyIssue::Invalid;
  wstring response;
  LongReplyReader parts;bool slice=false;
  auto read=[&](){
    return readReply(reader,true,response,ReplyKind::Ordinary,nullptr,&parts,false,false,&issue,GetCurrentProcess(),&slice);
  };
  auto send=[&](const wstring& value){
    DWORD written=0,size=DWORD(value.size()*sizeof(wchar_t));
    return WriteFile(server,value.data(),size,&written,nullptr)&&written==size;
  };
  check(SetNamedPipeHandleState(reader,&mode,nullptr,nullptr)&&read()==0&&issue==ReplyIssue::None&&!slice&&
        read()==0&&issue==ReplyIssue::None,"an idle nonblocking pipe is not a disconnect");
  const wstring warning=L"模型服务暂时不可用，请稍后重试";
  check(send(L"~\tteam\t正在生成")&&send(L"!\t"+warning)&&read()==2&&issue==ReplyIssue::None&&
        read()==1&&WritingDraft::replyFailure(1,response,issue)==warning,"a service failure after progress keeps its reason");
  response.clear();
  const auto large=L"+\t"+wstring(8198,L'a');
  check(send(L"~L\t0\t8200\t"+large.substr(0,8000))&&send(L"~L\t8000\t8200\t"+large.substr(8000))&&
        read()==0&&slice&&issue==ReplyIssue::None&&response.empty()&&read()==1&&!slice&&response==large,
        "queued slices can drain on a late timer without a partial result");
  CloseHandle(server);
  response.clear();
  check(read()==-1&&issue==ReplyIssue::Disconnected&&!slice&&response.empty()&&
        pipeIssue(ERROR_IO_PENDING,GetCurrentProcess())==ReplyIssue::None&&
        pipeIssue(ERROR_BROKEN_PIPE,GetCurrentProcess())==ReplyIssue::Disconnected,
        "a closed pipe with live peer is not misreported as an exited process");
  CloseHandle(reader);
  check(WritingDraft::replyFailure(1,L"+\t  \n",ReplyIssue::None)==replyProblem(ReplyIssue::Empty)&&
        WritingDraft::replyFailure(1,L"",ReplyIssue::None)==replyProblem(ReplyIssue::Empty)&&
        WritingDraft::replyFailure(-1,L"",ReplyIssue::Timeout)==replyProblem(ReplyIssue::Timeout)&&
        WritingDraft::replyFailure(-1,L"",ReplyIssue::Exited)==replyProblem(ReplyIssue::Exited)&&
        WritingDraft::replyFailure(1,L"+\t有效正文",ReplyIssue::None).empty(),
        "empty model output, timeout, process exit and valid text are different outcomes");
  for(auto unsafe:{L"令牌 sk-example",L"Authorization: Bearer secret",L"https://example.test/private",
                   L"Exception: raw",L"输入\t泄漏",L"输入\u202E泄漏",L"[[内部指令]]"}){
    auto message=WritingDraft::safeFailure(unsafe);
    check(!message.empty()&&message.find(unsafe)==wstring::npos,"unsafe or non-displayable errors are never echoed");
  }
  auto bounded=WritingDraft::safeFailure(wstring(118,L'长')+L"🌟请重试");
  check(bounded.size()<=120&&WireText::plain(bounded),"a bounded diagnostic never splits a surrogate pair");
  SkinBuffer canvas(nullptr,480,540);
  if(!canvas.dc){check(false,"create failure card surface");return;}
  BuddySpeech voice;voice.enabled=true;voice.say(BuddySpeech::Edit,2000);
  ShortcutMap keys;RECT art={};wstring labels;
  auto text=[&](const wstring& s,auto...){labels+=s;};
  auto font=[](int size,int weight){return CreateFontW(-size,0,0,0,weight,0,0,0,DEFAULT_CHARSET,0,0,CLEARTYPE_QUALITY,0,L"Microsoft YaHei UI");};
  for(auto provider:{L"Codex",L"DeepSeek",L"OpenAI",L"兼容 API",L"AIOA",L"新模型 1.0"}){
    WritingDraft draft;draft.active=draft.floating=true;draft.modelLabel=provider;
    draft.codex=draft.modelLabel==L"Codex";draft.apiConfigured=!draft.codex;draft.modelSession.emplace(32,L'a');
    draft.body=L"原指令";draft.spelling=L"py";draft.attach=true;
    auto paint=[&](bool waiting,const wstring& temporary=L""){
      labels.clear();
      int h=draft.height(nullptr,375,96,true);
      draft.draw(canvas,{0,0,375,h},text,font,[](int n){return n;},375,h,waiting,temporary,voice,art,keys);
    };
    paint(false);
    check(labels.find(L"草稿已保留")!=wstring::npos&&draft.restoreSpelling(),"an unsubmitted draft still resumes normally");
    paint(true);
    check(labels.find(L"草稿已保留")==wstring::npos&&labels.find(L"请求失败")==wstring::npos,
          "a pending request is not described as an idle draft");
    draft.failure=warning+L"。"+wstring(33,L'长')+L"末尾";
    auto original=draft.draftText();
    for(bool floating:{true,false,true}){
      draft.floating=floating;paint(false,floating?L"":L"已复制");
      check(!draft.restoreSpelling()&&labels.find(draft.failure)!=wstring::npos&&labels.find(L"请求失败")!=wstring::npos&&
            labels.find(L"草稿已保留")==wstring::npos&&labels.find(L"再改两笔")==wstring::npos&&
            draft.draftText()==original&&draft.answer.empty()&&!draft.clickToFill(),
            "failure survives return, notice changes and another focus loss without resending spelling");
    }
    draft.spelling.clear();draft.setCaret(0);
    check(draft.failed()&&draft.append(L"补充")&&!draft.failed(),"only editing, not moving the caret, clears the failure");
    draft.failure=warning;draft.erase();
    check(!draft.failed(),"deleting prompt text clears the failure");
  }
}

template<class Check>
void effectChoiceChecks(Check check,const wstring& packet,const wstring& script,const vector<wstring>& tickets){
  WritingDraft draft;
  draft.active=draft.codex=draft.terminalPreview=true;
  auto& choices=draft.picks;
  if(!choices.readEffects(packet,draft.turn,draft.dialogue,tickets)||!choices.choose(0,draft.answer)){
    check(false,"read paired terminal effects");return;
  }
  check(draft.clickToFill()&&draft.answer==script&&choices.rows.size()==2&&choices.rows[0].label==L"樱花"&&
        choices.insertion(draft.answer)==&choices.launches[0]&&draft.turn==wstring(32,L'c')&&
        draft.dialogue==L"终端特效"&&!choices.read(packet,draft.turn,draft.dialogue,true)&&
        !choices.extend(packet,draft.turn,draft.answer),"full effect preview is never its own insertion payload");
  SkinBuffer canvas(nullptr,480,540);
  if(!canvas.dc){check(false,"create terminal effect card surface");return;}
  BuddySpeech voice;ShortcutMap keys;RECT art={};wstring labels;
  auto text=[&](const wstring& s,auto...){labels+=s+L"\n";};
  auto font=[](int size,int weight){return CreateFontW(-size,0,0,0,weight,0,0,0,DEFAULT_CHARSET,0,0,CLEARTYPE_QUALITY,0,L"Microsoft YaHei UI");};
  auto paint=[&](){
    labels.clear();
    int h=draft.height(nullptr,480,96,false);
    draft.draw(canvas,{0,0,480,h},text,font,[](int n){return n;},480,h,false,L"",voice,art,keys);
  };
  auto hit=[&](RECT r){return draft.hit(MAKELPARAM((r.left+r.right)/2,(r.top+r.bottom)/2));};
  paint();
  auto& ends=choices.rows[0].ends;
  check(draft.canPin()&&hit(draft.pinBox)==WritingDraft::pinButton,"effect alternatives support pinning");
  check(!ends.empty()&&ends.size()<=64&&ends.back()<int(script.size())&&choices.rows[1].ends.empty()&&
        draft.maxOffset>0&&labels.size()<1024&&labels.find(L"单击填入启动命令，不自动执行")!=wstring::npos&&
        labels.find(L"樱花")!=wstring::npos&&labels.find(L"雨滴")!=wstring::npos&&hit(draft.copyBox)==5,
        "draw only the first visible block of the selected effect and keep copy separate");
  auto measured=ends.size();
  draft.scroll(draft.maxOffset);paint();
  check(ends.size()>measured&&ends.size()<=measured+64&&draft.answer==script,
        "scrolling grows the measured script without altering the preview");
  const int button=hit(choices.rows[1].hit);
  check(button==11&&choices.choose(choices.atSlot(button-10),draft.answer)&&draft.clickToFill()&&
        draft.answer==L"echo rain"&&!choices.insertion(script)&&choices.insertion(draft.answer)==&choices.launches[1]&&
        choices.launches[1]==tickets[1],"a click on the second effect targets only its own exact ticket");
  draft.floating=true;paint();
  check(hit(choices.rows[0].hit)==10&&choices.choose(0,draft.answer)&&draft.supportsChoiceFill()&&!draft.clickToFill()&&
        labels.find(L"当前仅预览")!=wstring::npos&&labels.find(L"单击填入")==wstring::npos,
        "a floating terminal card can preview a different effect without filling");
  draft.floating=false;
  for(bool* flag:{&draft.parked,&draft.navigation,&draft.editPending,&draft.childPending,&draft.chatOnly,&choices.scripts}){
    *flag=true;check(!draft.supportsChoiceFill()&&!draft.clickToFill(),"special card state blocks effect clicks");*flag=false;
  }
  draft.depth=2;check(!draft.clickToFill(),"a nested draft cannot insert an effect");draft.depth=1;
  draft.terminalPreview=false;check(!draft.clickToFill(),"effects need a terminal");draft.terminalPreview=true;
  swap(choices.launches[0],choices.launches[1]);
  check(!draft.clickToFill()&&!choices.insertion(draft.answer),"swapped tickets invalidate the card");
  choices.launches.clear();
  check(!draft.clickToFill()&&!choices.insertion(draft.answer)&&!choices.readEffects(packet,draft.turn,draft.dialogue,{}),
        "lost launchers never turn a preview into literal script insertion");
  draft.codex=false;draft.apiConfigured=true;draft.modelLabel=L"DeepSeek";draft.modelSession.emplace();
  check(choices.readEffects(L"~V\t\t\t甲\techo A\t乙\techo B",draft.turn,draft.dialogue,tickets)&&
        draft.turn.empty()&&choices.choose(1,draft.answer)&&draft.clickToFill()&&
        choices.insertion(draft.answer)==&choices.launches[1],"a configured API can offer effects without history");
  check(choices.read(L"~@\t\t终端\t甲\techo A\t乙\techo B",draft.turn,draft.dialogue)&&!choices.effects&&
        choices.choose(0,draft.answer)&&!draft.clickToFill(),"a normal terminal response resets effect click permission");
}

template<class Check>
void choiceClickChecks(Check check){
  WritingDraft draft;draft.active=draft.apiConfigured=true;draft.modelLabel=L"DeepSeek";draft.modelSession.emplace();
  auto& choices=draft.picks;
  wstring packet=L"~#\t\t候选";
  for(int i=1;i<=7;i++){
    auto n=to_wstring(i);
    packet+=L"\t标题"+n+L"\t填入"+n+L"\t说明"+n;
  }
  if(!choices.read(packet,draft.turn,draft.dialogue)||!choices.choose(0,draft.answer)){
    check(false,"load multi-page API result without a turn id");return;
  }
  SkinBuffer canvas(nullptr,480,540);
  if(!canvas.dc){check(false,"create choice card surface");return;}
  BuddySpeech voice;ShortcutMap keys;RECT art={};wstring labels;
  auto text=[&](const wstring& s,auto...){labels+=s+L"\n";};
  auto font=[](int size,int weight){return CreateFontW(-size,0,0,0,weight,0,0,0,DEFAULT_CHARSET,0,0,CLEARTYPE_QUALITY,0,L"Microsoft YaHei UI");};
  auto paint=[&](){
    labels.clear();
    int h=draft.height(nullptr,480,96,false);
    draft.draw(canvas,{0,0,480,h},text,font,[](int n){return n;},480,h,false,L"",voice,art,keys);
  };
  auto hit=[&](RECT r){return draft.hit(MAKELPARAM((r.left+r.right)/2,(r.top+r.bottom)/2));};
  paint();
  check(draft.turn.empty()&&draft.clickToFill()&&labels.find(L"单击填入")!=wstring::npos&&
        IsRectEmpty(&draft.follow)&&hit(draft.pinBox)==WritingDraft::pinButton&&hit(choices.rows[3].hit)==13&&
        hit(draft.nextChoiceBox)==WritingDraft::nextChoices&&!WritingDraft::choiceButton(hit(draft.nextChoiceBox)),
        "ordinary API choices advertise click-to-fill and preserve distinct pager and row hits without history");
  draft.pinned=draft.pinnedInput=true;
  for(auto flag:{&draft.asking,&draft.chatOnly,&draft.editPending,&draft.childPending}){
    *flag=true;
    check(!draft.canPin()&&!draft.passesTyping()&&hit(draft.pinBox)!=WritingDraft::pinButton,
          "questions, chat and confirmation prompts ignore a previous pin");
    *flag=false;
  }
  draft.depth=2;paint();
  check(!draft.canPin()&&!draft.passesTyping()&&IsRectEmpty(&draft.pinBox),"nested choices never expose a pin");
  draft.depth=1;draft.pinned=draft.pinnedInput=false;
  if(!choices.choose(choices.pageTarget(1),draft.answer)){check(false,"preview next page");return;}
  paint();
  auto button=hit(choices.rows[6].hit);
  check(button==11&&WritingDraft::choiceButton(button)&&choices.choose(choices.atSlot(button-10),draft.answer)&&
        choices.current==6&&draft.answer==L"填入7"&&choices.insertion(draft.answer)==&draft.answer&&
        !choices.insertion(L"标题7")&&!choices.insertion(L"说明7")&&!choices.insertion(L"填入6")&&
        !choices.choose(choices.atSlot(2),draft.answer)&&draft.answer==L"填入7",
        "a partial last page inserts only the clicked global value and rejects labels, descriptions and stale values");
  const auto compact=L"~@\t"+wstring(32,L'a')+L"\t普通文本\t甲\t第一项\t乙\t第二项";
  check(choices.read(compact,draft.turn,draft.dialogue)&&choices.choose(1,draft.answer)&&draft.clickToFill()&&
        draft.canReject(),"API text with a turn allows rejection and direct click-to-fill");
  paint();
  check(hit(draft.follow)==6&&hit(draft.chatBox)==7&&hit(draft.pinBox)==WritingDraft::pinButton,
        "API answer has separate follow-up, chat and pin buttons");
  draft.codex=true;draft.modelLabel=L"Codex";
  check(choices.read(compact,draft.turn,draft.dialogue)&&choices.choose(1,draft.answer)&&draft.clickToFill()&&
        draft.answer==L"第二项"&&draft.canReject(),"Codex choices use the same click action and keep follow-up controls");
  draft.floating=true;paint();
  check(!draft.clickToFill()&&labels.find(L"单击填入")==wstring::npos&&hit(choices.rows[1].hit)==11,
        "a floating click can browse answers without inserting them");
  for(bool codex:{false,true}){
    draft.codex=codex;draft.modelLabel=codex?L"Codex":L"DeepSeek";
    bool extended=choices.read(compact,draft.turn,draft.dialogue)&&choices.choose(1,draft.answer)&&
      choices.extend(compact+L"\t丙\t第三项",draft.turn,draft.answer);
    paint();
    check(extended&&choices.current==1&&draft.answer==L"第二项"&&hit(choices.rows[2].hit)==12&&
          !draft.clickToFill(),codex?"floating Codex refill stays preview-only":"floating API refill stays preview-only");
  }
  draft.floating=false;
  for(bool* flag:{&draft.parked,&draft.navigation,&draft.editPending,&draft.childPending,&draft.chatOnly,
                  &draft.terminalPreview,&choices.scripts}){
    *flag=true;
    check(!draft.clickToFill(),"special-purpose card keeps the explicit confirmation step");
    *flag=false;
  }
  choices.launches={L"ticket1",L"ticket2"};
  bool task=!draft.clickToFill();
  choices.launches.clear();draft.field=L'u';bool url=!draft.clickToFill();
  draft.field=L'd';draft.dialogue=L"网址 · 官网直达";
  check(task&&url&&!draft.clickToFill(),"a task, text in a URL field or address label alone cannot enable a click");
  draft.codex=false;draft.modelLabel=L"DeepSeek";draft.field=L'u';
  const wstring bare=L"~@\t\t网址 · 已查证\t甲\thttps://example.org/a";
  const wstring described=L"~#\t\t网址 · 已查证\t甲\thttps://example.org/a\t简介甲";
  check(choices.read(bare,draft.turn,draft.dialogue)&&draft.turn.empty()&&choices.choose(0,draft.answer)&&
        draft.clickToFill()&&!draft.canMakePage()&&draft.addressReceipt(draft.answer).empty()&&
        choices.read(described,draft.turn,draft.dialogue)&&choices.rows.size()==1&&choices.rows[0].intro==L"简介甲",
        "a single verified API address needs no turn id or page actions in either wire format");
  check(!choices.read(L"~@\t\t文本\t甲\t普通结果",draft.turn,draft.dialogue)&&
        !choices.read(L"~#\t\t网页链接\t甲\thttps://example.org/\t简介",draft.turn,draft.dialogue)&&
        !choices.read(bare+L"\t乙\tfile:///tmp",draft.turn,draft.dialogue),
        "the one-link exception excludes ordinary text, non-navigation links and mixed invalid lists");
  for(const auto* invalid:{L"javascript:alert(1)",L"https://",L"http:///empty",L"file:///x",L"https://bad host",L"https://u@host/"}){
    check(!choices.read(wstring(L"~@\t\t网址 · 已查证\t甲\t")+invalid,draft.turn,draft.dialogue),
          "invalid destinations cannot become address choices");
  }
  if(!choices.read(described+L"\t乙\thttp://example.net/b\t简介乙",draft.turn,draft.dialogue)||
     !choices.choose(0,draft.answer)){check(false,"two verified API addresses");return;}
  paint();
  button=hit(choices.rows[1].hit);
  check(button==11&&choices.choose(choices.atSlot(button-10),draft.answer)&&draft.clickToFill()&&
        draft.answer==L"http://example.net/b"&&choices.insertion(draft.answer)==&draft.answer&&
        labels.find(L"单击填入，不自动打开")!=wstring::npos&&hit(draft.copyBox)==5,
        "the clicked API address inserts only the URL and keeps Copy separate");
  draft.floating=true;check(!draft.clickToFill(),"a detached address result is preview only");draft.floating=false;
  draft.field=L'd';
  check(!draft.clickToFill()&&!WritingDraft::browserHost(L"notchrome.exe"),"text hosts cannot claim a browser by a label or suffix");
  draft.browser=WritingDraft::browserHost(L"C:\\Browser\\MSEdge.exe");
  check(draft.clickToFill(),"broker-detected browser omnibox can use the API packet without a streaming status");
  draft.navigation=true;draft.turn=wstring(32,L'a');paint();
  check(hit(draft.generateBox)==WritingDraft::generateButton&&draft.toggleSite(0)&&draft.toggleSite(1)&&
        draft.pageWire(WritingDraft::joinButton).rfind(L"iZ\t",0)==0&&draft.addressReceipt(draft.answer)==L"ic\t"+draft.turn+L"\t1",
        "verified API turns support selection, page tools and addressed URL receipts");
  draft.selection.clear();
  draft.codex=true;draft.modelLabel=L"Codex";draft.navigation=true;draft.turn=wstring(32,L'a');paint();
  check(draft.clickToFill()&&hit(choices.rows[1].hit)==11&&hit(draft.siteBoxes[1])==WritingDraft::siteButton+1&&
        !WritingDraft::choiceButton(hit(draft.siteBoxes[1]))&&draft.toggleSite(0)&&draft.answer==L"http://example.net/b"&&
        draft.addressReceipt(draft.answer)==L"ic\t"+draft.turn+L"\t1",
        "Codex row clicks and checkbox toggles use independent hits and keep the chosen URL receipt");
  draft.dialogue=L"网页链接 · 本输入框";
  check(!draft.clickToFill(),"a web-link answer cannot override the address action guard");

  // Every provider consumes the same packet. Select a color on page two
  // and check that neither the Chinese label nor the intro can be inserted.
  const wstring colors=L"~#\t\t颜色\t淡梅粉\tF5B7C78B\t温柔、清雅\t胭脂梅\tD94F708B\t古典、有韵味"
    L"\t朱砂梅\tC832468B\t浓郁、高贵\t雪中白梅\tFFF5F08B\t清冷、素雅\t烟粉梅\tDCA0AE8B\t含蓄、柔和"
    L"\t青梅\t8FB99B8B\t清新\t红梅\tB932468B\t明亮";
  for(auto name:{L"Codex",L"DeepSeek",L"兼容 API",L"OpenAI",L"AIOA",L"新模型 1.0"}){
    draft={};draft.active=true;draft.modelLabel=name;draft.codex=draft.modelLabel==L"Codex";
    draft.apiConfigured=!draft.codex;draft.modelSession.emplace(32,L'a');
    if(!choices.read(colors,draft.turn,draft.dialogue)||!choices.choose(0,draft.answer)){
      check(false,"load provider-independent Cocos colors");return;
    }
    paint();
    check(draft.configured()&&draft.clickToFill()&&choices.rows[0].intro==L"温柔、清雅"&&
      hit(draft.pinBox)==WritingDraft::pinButton&&hit(draft.nextChoiceBox)==WritingDraft::nextChoices&&
      choices.choose(choices.pageTarget(1),draft.answer),"all models expose color descriptions, pinning and paging");
    draft.pinned=draft.pinnedInput=true;paint();
    button=hit(choices.rows[6].hit);
    check(button==11&&draft.passesTyping()&&choices.choose(choices.atSlot(button-10),draft.answer)&&
      draft.clickToFill()&&draft.answer==L"B932468B"&&choices.insertion(draft.answer)==&draft.answer&&
      !choices.insertion(L"红梅")&&!choices.insertion(L"明亮"),"a pinned row sends only its exact RGBA value for every model");
  }
}
template<class Check>
void effortChecks(Check check){
  TestShortcutHive profiles;
  if(!profiles.start(false)){check(false,"create isolated provider settings");return;}
  check(WritingDraft::selectedLabel(false)==L"AI","missing provider name uses a neutral label");
  for(const auto* label:{L"OpenAI",L"兼容 API",L"AIOA",L"DeepSeek"}){
    check(profiles.setting(L"ModelLabel",REG_SZ,label,DWORD((wcslen(label)+1)*sizeof(wchar_t)))&&
          WritingDraft::selectedLabel(false)==label&&WritingDraft::selectedLabel(true)==L"Codex",
          "API name follows settings without changing Codex capabilities");
  }
  DWORD off=0,on=1;
  auto flag=[&](const wchar_t* key,DWORD value){return profiles.setting(key,REG_DWORD,&value,sizeof(value));};
  auto provider=[&](const wchar_t* name){return profiles.setting(L"ModelLabel",REG_SZ,name,DWORD((wcslen(name)+1)*sizeof(wchar_t)));};
  WritingDraft shot;shot.active=true;shot.modelLabel=WritingDraft::selectedLabel(false);
  wstring packet=L"i~P\ti~k\ti3\t正文";
  check(flag(L"UseCodex",off)&&flag(L"CodexWritingShot",on)&&!shot.configured()&&!shot.wrapApi(packet)&&
        !shot.writingShotEnabled()&&!shot.acceptsPictures()&&!shot.contextEnabled()&&
        flag(L"ModelConfigured",on),"API requires an explicitly configured provider");
  shot.bindProvider();
  check(shot.modelSession&&shot.modelSession->empty(),"only a missing ModelSession permits the legacy API envelope");
  check(shot.configured()&&shot.sameProvider()&&!shot.writingShotEnabled()&&
        flag(L"DeepSeekWritingShot",on)&&shot.writingShotEnabled()&&
        flag(L"UseCodex",on)&&!shot.writingShotEnabled()&&flag(L"UseCodex",off),
        "DeepSeek capture requires its own explicit permission and matching provider");
  check(shot.applyInputSettings(shot.writingShotEnabled(),1)&&shot.attach&&!shot.terminalControls()&&
        shot.acceptsPictures()&&wstring(shot.commandHeader(true,true))==L"iD4+\t"&&
        wstring(shot.commandHeader(false,false))==L"i3\t",
        "DeepSeek screenshot has a distinct header and never sends caret coordinates or grants terminal access");
  check(!shot.contextEnabled()&&shot.terminalSuffix(true)==L"\t@term:0"&&shot.terminalSuffix().empty()&&
        flag(L"ModelContext",on)&&shot.contextEnabled(),
        "editor and terminal access require independent API context permission");
  shot.terminalContext=shot.contextEnabled();
  check(shot.applyInputSettings(true,1)&&shot.previewMode()&&shot.terminalControls()&&
        shot.applyInputSettings(true,2)&&shot.terminalSuffix()==L"\t@term:0"&&
        flag(L"ModelContext",off)&&!shot.contextEnabled()&&shot.writingShotEnabled(),
        "terminal preview and opt-out remain independent of the screenshot switch");
  shot.terminalContext=false;
  for(auto inner:{L"i~P\ti~k\ti3\t",L"i~L\ti~n\t子指令\tiD+\t",L"i~Q\ti~X\ti3\t",L"i~Q\ti~Y\ti3\t",
                  L"i~Q\ti~z\ti3\t",L"if\ti3\t",L"it\t",L"iR\t",L"iw\t",L"iZ\t",L"a~\t",L"G~:a\t",L"r~\t",L"V~\t"}){
    packet=inner;
    check(shot.wrapApi(packet)&&packet==wstring(L"i~A\tDeepSeek\t")+inner,
          "API frame wraps the complete original request without a Codex effort");
  }
  check(!shot.wrapApi(packet)&&!shot.wrapApi(packet=L"i~E3\ti~k\ti3\t"),
        "API framing rejects duplicate providers and any effort frame");
  {
    const wstring initial=L"0123456789abcdef0123456789abcdef",next(32,L'b');
    auto session=[&](const wstring& value){
      return profiles.setting(L"ModelSession",REG_SZ,value.c_str(),DWORD((value.size()+1)*sizeof(wchar_t)));
    };
    auto removeSession=[&](){return profiles.setting(L"ModelSession",REG_SZ,nullptr,0);};
    WritingDraft missing;missing.apiConfigured=true;missing.modelLabel=L"DeepSeek";
    packet=L"G~\tpinyin";
    check(!missing.configured()&&!missing.sameProvider()&&!missing.wrapApi(packet)&&
          wstring(missing.connectionNotice()).find(L"未就绪")!=wstring::npos,
          "an uninitialized composition cannot masquerade as a legacy API");
    check(session(initial)&&!shot.sameProvider()&&!shot.wrapApi(packet)&&!shot.writingShotEnabled()&&
          packet==L"G~\tpinyin","publishing a session invalidates a legacy composition before a manual completion");
    WritingDraft first;first.bindProvider();
    check(first.configured()&&first.sameProvider()&&first.modelSession==initial&&first.wrapApi(packet)&&
          packet==L"i~A\tDeepSeek\t"+initial+L"\tG~\tpinyin",
          "ordinary spelling binds the provider session before the first manual completion");
    first.active=true;
    const wstring prefix=L"i~A\tDeepSeek\t"+initial+L"\t";
    for(auto inner:{L"i~P\ti~k\tiD+\t",L"i~Q\ti~Y\ti3\t",L"i~L\ti~n\t父\tiD+\t",L"it\t",L"if\ti3\t",
                    L"iw\t",L"iZ\t",L"iR\t",L"a~\t",L"G~\t",L"r~\t",L"V~\t"}){
      packet=inner;
      check(first.wrapApi(packet)&&packet==prefix+inner,
            "all model requests carry the session outside optional protocol frames");
    }
    packet=L"i~L\ti~n\t";packet.resize(WritingDraft::packetLimit+WritingDraft::limit+4,L'文');
    auto oversized=packet+L"x";
    check(first.wrapApi(packet)&&packet.size()==prefix.size()+oversized.size()-1&&
          !first.wrapApi(oversized),"session header preserves the entire nested payload without increasing its body limit");
    const wstring future=wstring(ModelBinding::labelLimit-8,L'新')+L" API_1-+";
    WritingDraft added;
    check(provider(future.c_str())&&flag(L"ModelWritingShot",on)&&flag(L"ModelContext",on),
          "publish a new provider with its own session");
    added.bindProvider();
    packet=oversized.substr(0,oversized.size()-1);
    check(added.configured()&&added.sameProvider()&&added.modelLabel==future&&added.contextEnabled()&&
          added.writingShotEnabled()&&wstring(added.commandHeader(true,true))==L"iA4+\t"&&
          added.wrapApi(packet)&&packet.size()==WritingDraft::wireLimit&&
          packet.rfind(L"i~A\t"+future+L"\t"+initial+L"\t",0)==0&&!added.wrapApi(oversized)&&!first.sameProvider(),
          "a new provider uses shared envelopes and permissions with no native registration");
    check(removeSession()&&!added.sameProvider(),"removing a new API session invalidates its composition");
    added.bindProvider();packet=L"i3\t";
    check(!added.configured()&&!added.sameProvider()&&!added.wrapApi(packet)&&session(initial),
          "new providers cannot downgrade to a legacy name-only session");
    for(auto bad:{L"",L"AI",L"codEX",L" A",L"X ",L"A\tB",L"A\r\n",L"X:Y",L"X\u202eY"}){
      check(provider(bad)&&WritingDraft::selectedLabel(false)==L"AI"&&!WritingDraft::apiSelected(bad),
            "provider labels exclude reserved names, controls and separators");
    }
    const wchar_t split[]=L"OpenAI\0Other";
    check(provider((future+L"X").c_str())&&WritingDraft::selectedLabel(false)==L"AI"&&
          profiles.setting(L"ModelLabel",REG_SZ,split,sizeof(split))&&WritingDraft::selectedLabel(false)==L"AI",
          "overlong or embedded-null model labels never alias another endpoint");
    check(provider(L"兼容 API")&&flag(L"ModelContext",on)&&flag(L"ModelWritingShot",on),
          "publish a configured compatible API with separate permissions");
    WritingDraft prior;prior.active=true;prior.bindProvider();
    const ModelBinding edit=prior;
    check(prior.contextEnabled()&&prior.writingShotEnabled()&&session(next),"change the endpoint with the same service label");
    WritingDraft child,queued;
    child.depth=2;child.active=true;child.bindProvider(&prior);queued.bindProvider(&edit);
    packet=L"i~P\ti~m\tiA+\t";
    check(!prior.sameProvider()&&!edit.contextEnabled()&&!prior.contextEnabled()&&!prior.writingShotEnabled()&&
          !prior.wrapApi(packet)&&!child.wrapApi(packet)&&!queued.wrapApi(packet)&&packet==L"i~P\ti~m\tiA+\t",
          "stale drafts, TSF edits, child requests and buffered spelling stay pinned to the original session");
    WritingDraft fresh;fresh.bindProvider();
    check(fresh.sameProvider()&&fresh.wrapApi(packet)&&packet==L"i~A\t兼容 API\t"+next+L"\ti~P\ti~m\tiA+\t"&&
          removeSession()&&!fresh.sameProvider()&&!fresh.contextEnabled()&&!fresh.writingShotEnabled(),
          "only a fresh composition uses a new same-label profile and removal never downgrades an active request");
    for(auto bad:{wstring{},wstring(31,L'0'),wstring(33,L'0'),wstring(32,L'A'),wstring(32,L'g'),wstring(32,L'\0')}){
      check(session(bad),"write malformed model session");
      fresh.bindProvider();packet=L"a~\tpinyin";
      check(!fresh.configured()&&!fresh.sameProvider()&&!fresh.wrapApi(packet)&&!fresh.contextEnabled(),
            "malformed session never falls back to a name-only completion");
    }
    check(flag(L"ModelSession",on)&&!ModelBinding::selectedSession()&&removeSession()&&provider(L"DeepSeek")&&
          flag(L"ModelContext",off)&&flag(L"ModelWritingShot",off)&&shot.sameProvider(),
          "a wrong registry type is invalid, while a truly absent key uses the legacy wire");
    check(session(initial)&&flag(L"ModelProtocol",2)&&flag(L"ModelReasoning",2)&&flag(L"ModelEffort",3)&&
          flag(L"ModelWritingShot",on)&&flag(L"ModelContext",on)&&flag(L"ModelVisionStages",on)&&
          provider(L"Future (V2)")&&!shot.sameProvider(),"upgrade invalidates cards opened under the old protocol");
    WritingDraft modern;modern.bindProvider();
    modern.effort.thinking=modern.textPicker;
    modern.effort.choice=CommandEffort::defaultLevel(true,modern.textPicker);
    packet=modern.effort.frame(L"i3\t正文");
    check(modern.sameProvider()&&modern.configured()&&modern.effortPicker()&&modern.textPicker&&
          modern.modelLabel==L"Future (V2)"&&modern.contextEnabled()&&modern.writingShotEnabled()&&
          modern.hasVisionStage()&&modern.effort.count()==4&&modern.wrapApi(packet)&&
          packet==L"i~M\t"+initial+L"\ti~T3\ti3\t正文"&&!modern.wrapApi(packet),
          "capabilities and opaque session, never display spelling, bind text thinking and screenshots");
    const wchar_t genericScale[]=L"服务默认\tminimal\tlow\tmedium\thigh\txhigh\textended";
    check(profiles.setting(L"ModelEffortLevels",REG_SZ,genericScale,sizeof(genericScale))&&flag(L"ModelEffort",6),
          "publish a model-specific set of effort options in the isolated registry");
    modern.effort.load(true,true);
    packet=modern.effort.frame(L"i3\t正文");
    check(modern.effort.dynamic()&&modern.effort.count()==7&&modern.effort.choice==6&&
          wstring(modern.effort.caption(6))==L"extended"&&modern.wrapApi(packet)&&
          packet==L"i~M\t"+initial+L"\ti~RG\ti3\t正文"&&
          modern.effort.select(CommandEffort::toggle)&&modern.effort.select(CommandEffort::priorPage)&&
          !modern.effort.select(CommandEffort::catalogFirst+6)&&modern.effort.select(CommandEffort::catalogFirst+5)&&
          modern.effort.choice==5&&modern.effort.frame(L"i3\t正文")==L"i~RF\ti3\t正文",
          "catalog effort choice and pagination stay scoped to the bound model");
    modern.effort.load(true,false);
    modern.effort.choice=0;
    modern.effort.begin(1000);
    check(modern.effort.receive(L"~\teffort\tF")&&!modern.effort.receive(L"~\teffort\tH")&&
          modern.effort.status().find(L"xhigh")!=wstring::npos,"automatic desktop effort displays the actual catalog item");
    check(profiles.setting(L"ModelEffortLevels",REG_SZ,L"",sizeof(wchar_t))&&
          provider(L"Codex")&&flag(L"UseCodex",on)&&flag(L"ModelContext",off)&&
          flag(L"ModelWritingShot",off)&&session(next)&&!modern.sameProvider()&&flag(L"ModelReasoning",1),
          "same session rules also invalidate desktop-account cards");
    modern.bindProvider();
    packet=L"i~E0\ti3\t正文";
    check(modern.sameProvider()&&modern.levelPicker&&!modern.textPicker&&!modern.contextEnabled()&&
          !modern.writingShotEnabled()&&modern.wrapApi(packet)&&packet==L"i~M\t"+next+L"\ti~E0\ti3\t正文"&&
          removeSession()&&!modern.sameProvider(),"desktop-account permissions and effort use the same envelope");
    modern.bindProvider();
    check(!modern.configured()&&flag(L"ModelProtocol",off)&&flag(L"UseCodex",off)&&provider(L"DeepSeek")&&
          shot.sameProvider(),"a missing current session cannot fall back to historical name-only routing");
  }
  shot.field=L'u';shot.applyInputSettings(true,0);bool restricted=!shot.attach;
  shot.field=L'd';shot.navigation=true;shot.applyInputSettings(true,0);
  check(restricted&&!shot.attach&&!shot.acceptsPictures(),"address and navigation commands cannot carry DeepSeek images");
  shot.navigation=false;shot.depth=2;shot.applyInputSettings(true,0);
  check(shot.attach&&wstring(shot.commandHeader(true,false))==L"iD+\t","nested command keeps the DeepSeek image header");
  packet=L"i~P\ti~k\tiD+\t";
  check(provider(L"OpenAI")&&!shot.sameProvider()&&!shot.wrapApi(packet)&&packet==L"i~P\ti~k\tiD+\t"&&
        shot.applyInputSettings(shot.writingShotEnabled(),0)&&!shot.attach,"changing API cannot forward a previous screenshot");
  for(auto name:{L"OpenAI",L"兼容 API"}){
    shot.modelLabel=name;packet=L"i~P\ti~m\tiA+\t";
    check(provider(name)&&shot.sameProvider()&&!shot.writingShotEnabled()&&flag(L"ModelWritingShot",on)&&
          shot.writingShotEnabled()&&wstring(shot.commandHeader(true,true))==L"iA4+\t"&&wstring(shot.commandHeader(true,false))==L"iA+\t"&&
          shot.wrapApi(packet)&&packet==wstring(L"i~A\t")+name+L"\ti~P\ti~m\tiA+\t"&&
          flag(L"ModelWritingShot",off),"API screenshot requires its own permission and no caret coordinates");
  }
  {
    WritingDraft ga;ga.active=true;
    const wstring session(32,L'a');
    check(provider(L"AIOA")&&profiles.setting(L"ModelSession",REG_SZ,session.c_str(),DWORD((session.size()+1)*sizeof(wchar_t))),
          "prepare a configured AIOA session with automatic capture off");
    ga.bindProvider();
    auto frame=[&](bool positioned,const wchar_t* header){
      ga.applyInputSettings(ga.writingShotEnabled(),0);
      wstring body=wstring(ga.commandHeader(ga.attach,positioned))+L"昨日 GA 数据";
      return ga.wrapApi(body)&&body==L"i~A\tAIOA\t"+session+L"\t"+header+L"昨日 GA 数据";
    };
    check(ga.configured()&&ga.sameProvider()&&ga.modelLabel==L"AIOA"&&ga.acceptsPictures()&&!ga.writingShotEnabled()&&
          frame(true,L"i3\t")&&!ga.attach,"AIOA manual pictures do not require or inherit automatic capture");
    for(const auto* spelling:{L"g~\twm",L"V~\twomen",L"a~\twm",L"r~\twm"}){
      wstring request=spelling;
      check(ga.wrapApi(request)&&request==L"i~A\tAIOA\t"+session+L"\t"+spelling,
            "AIOA spelling, vision and following pages pin the active session");
    }
    check(flag(L"ModelContext",on)&&ga.contextEnabled()&&flag(L"ModelContext",off)&&!ga.contextEnabled(),
          "AIOA extended context follows the same separate opt-in as other APIs");
    const wchar_t label[]=L"OpenAI / example";
    check(profiles.setting(L"ModelVisionLabel",REG_SZ,label,sizeof(label)),"publish a display-only vision assistant");
    WritingDraft assistant,child;
    assistant.bindProvider();child.bindProvider(&assistant);
    check(assistant.hasVisionStage()&&assistant.visionNotice()==L"辅助识图 · OpenAI / example"&&
          child.visionNotice()==assistant.visionNotice()&&assistant.modelLabel==ga.modelLabel&&
          !assistant.writingShotEnabled()&&profiles.setting(L"ModelVisionLabel",REG_SZ,nullptr,0),
          "assistant presentation never selects a different primary or grants screenshot permission");
    check(flag(L"ModelWritingShot",on)&&frame(false,L"iA+\t")&&ga.attach&&frame(true,L"iA4+\t")&&
          !ga.contextEnabled(),"AIOA captures the selected window only with explicit permission in the same session");
    ga.field=L'u';
    check(frame(false,L"i3\t")&&!ga.attach&&!ga.acceptsPictures(),"AIOA address commands exclude screenshots and images");
    ga.field=L'd';
    check(frame(false,L"iA+\t")&&flag(L"ModelWritingShot",off)&&frame(false,L"i3\t")&&!ga.attach&&ga.acceptsPictures(),
          "revoking AIOA screenshot permission preserves manual attachments");
    check(profiles.setting(L"ModelSession",REG_SZ,nullptr,0)&&!ga.sameProvider()&&!frame(false,L"i3\t"),
          "a stale AIOA session cannot send image or text commands");
  }
  shot.codex=true;shot.modelLabel=L"Codex";
  check(provider(L"DeepSeek")&&flag(L"UseCodex",on)&&shot.writingShotEnabled()&&!shot.wrapApi(packet)&&
        wstring(shot.commandHeader(true,true))==L"i4+\t"&&
        wstring(shot.commandHeader(true,false))==L"i3+\t"&&flag(L"UseCodex",off),
        "Codex keeps its separate permission and image headers");
  for(const auto* name:{L"OpenAI",L"兼容 API",L"AIOA",L"DeepSeek",L"Codex"}){
    WritingDraft current;current.active=true;
    const bool useCodex=wstring(name)==L"Codex";
    auto key=useCodex?L"CodexWritingShot":wstring(name)==L"DeepSeek"?L"DeepSeekWritingShot":L"ModelWritingShot";
    bool ok=provider(name)&&flag(L"UseCodex",useCodex?on:off)&&flag(key,on);
    current.bindProvider();
    current.applyInputSettings(current.writingShotEnabled(),0);
    ok=ok&&current.sameProvider()&&current.captureForSubmit(true)&&!current.captureForSubmit(false)&&!current.attach;
    current.applyInputSettings(true,0);
    ok=ok&&!current.applyInputSettings(false,0,true)&&!current.attach&&current.applyInputSettings(true,0,true)&&current.attach;
    ok=ok&&flag(key,off)&&!current.captureForSubmit(true)&&!current.attach&&current.sameProvider()&&flag(key,on);
    current.applyInputSettings(true,0);
    current.navigation=true;
    ok=ok&&!current.captureForSubmit(true)&&!current.attach&&!current.acceptsPictures();
    current.navigation=false;current.field=L'u';current.applyInputSettings(true,0);
    wstring wire=current.commandHeader(current.captureForSubmit(false),true);
    check(ok&&wire==L"i3\t"&&(useCodex||current.wrapApi(wire)&&wire==wstring(L"i~A\t")+name+L"\ti3\t"),
          "optional screenshot loss uses text from the same provider without sending geometry");
  }
  check(provider(L"DeepSeek")&&flag(L"UseCodex",off),"restore selected provider after text-only checks");
  WritingDraft draft;draft.active=draft.codex=draft.attach=true;
  draft.modelLabel=WritingDraft::selectedLabel(true);
  draft.append(L"用原来的方案再检查一下");
  auto& e=draft.effort;
  auto hit=[&](RECT r){return draft.hit(MAKELPARAM((r.left+r.right)/2,(r.top+r.bottom)/2));};
  for(int dpi:{96,144}){
    int width=dpi==96?480:375;
    auto px=[&](int v){return MulDiv(v,dpi,96);};
    SkinBuffer canvas(nullptr,px(width),px(300));
    if(!canvas.dc){check(false,"create effort selector surface");return;}
    BuddySpeech voice;ShortcutMap keys;RECT art={};wstring labels;
    auto text=[&](const wstring& s,auto...){labels+=s+L"\n";};
    auto font=[&](int size,int weight){return CreateFontW(-px(size),0,0,0,weight,0,0,0,DEFAULT_CHARSET,0,0,CLEARTYPE_QUALITY,0,L"Microsoft YaHei UI");};
    auto paint=[&](bool waiting=false){
      labels.clear();
      int h=draft.height(nullptr,px(width),dpi,voice.enabled);
      draft.draw(canvas,{0,0,px(width),px(h)},text,font,px,width,h,waiting||e.running,L"",voice,art,keys);
      return h;
    };
    auto height=paint();
    auto settings=draft.settingsBox;
    check(hit(settings)==WritingDraft::settingsButton&&settings.left>e.chip.right&&
          settings.right<draft.closeBox.left,"settings is reachable on normal and compact drafts");
    check(hit(e.chip)==CommandEffort::toggle&&hit(draft.closeBox)==4&&
          e.chip.right<draft.closeBox.left&&
          (width<375||hit(draft.chatBox)==7&&draft.chatBox.right<e.chip.left),
          "Codex selector leaves chat, settings and close independent");
    bool all=true;
    for(int i=0;i<CommandEffort::levels;++i){
      all=all&&e.select(hit(e.chip))&&paint()==height+CommandEffort::rowHeight&&
          labels.find(CommandEffort::label(i))!=wstring::npos&&e.options[i].bottom<draft.draftView.top&&
          e.select(hit(e.options[i]))&&e.choice==i&&!e.expanded&&paint()==height;
    }
    check(all&&e.choice==4&&draft.draftText()==L"用原来的方案再检查一下","all five efforts preserve the draft and collapse after selection");
    const wstring body=L"if\ti3\t测试";
    e.begin(1000);e.advance(3450);paint();
    check(e.frame(body)==L"i~E4\t"+body&&e.frame(body).size()==CommandEffort::headerSize+body.size()&&
          IsRectEmpty(&e.chip)&&!e.select(CommandEffort::toggle)&&hit(settings)==WritingDraft::settingsButton&&
          labels.find(L"Ultra · 2.4 秒")!=wstring::npos,"manual effort is locked and timed after submission");
    e.choice=0;e.begin(5000);
    check(e.receive(L"~\teffort\t2")&&e.receive(L"~\teffort\t3")&&
          !e.receive(L"~\teffort\t5")&&!e.receive(L"~\teffort\t11")&&!e.receive(L"~\taddress")&&
          e.advance(6200)&&!e.advance(6260)&&e.status()==L"自动 → High · 1.2 秒",
          "auto effort follows only valid status frames without resetting elapsed time");
    const auto stopBox=draft.back;
    const wstring progress=L"并行生成 1/3 · 1250 字";
    check(e.receiveTeam(L"~\tteam\t"+progress)&&!e.receiveTeam(L"~\tteam\t")&&
          !e.receiveTeam(L"~\tteam\t+\t写入")&&!e.receiveTeam(L"~\tteam\t"+wstring(33,L'长'))&&
          !e.receiveTeam(L"~\teffort\t2")&&e.progress==progress&&paint()==height&&
          EqualRect(&stopBox,&draft.back)&&hit(draft.back)==2&&labels.find(progress)!=wstring::npos&&
          labels.find(L"自动 → High · 1.2 秒")!=wstring::npos&&draft.answer.empty()&&draft.picks.rows.empty(),
          "team progress keeps stop, timer and effort in place without creating candidate text");
    check(e.advance(1005000)&&e.receiveTeam(L"~\tteam\t生成中 · 47500 字")&&paint()==height&&
          EqualRect(&stopBox,&draft.back)&&hit(draft.back)==2&&labels.find(L"生成中 · 47500 字")!=wstring::npos&&
          labels.find(L"自动 → High · 1000.0 秒")!=wstring::npos&&draft.answer.empty()&&draft.picks.rows.empty(),
          "long single script progress preserves elapsed time and stop without exposing a partial candidate");
    e.begin(7000);
    check(e.progress.empty(),"next request clears team status");
    e.running=false;
    draft.bindProvider();
    draft.applyInputSettings(false,1);paint();
    check(labels.find(L"DeepSeek")!=wstring::npos&&labels.find(L"文字补全")!=wstring::npos&&
          !draft.attach&&draft.acceptsPictures()&&hit(draft.chatBox)==7&&hit(draft.addPicture)==DraftPictures::addButton&&
          IsRectEmpty(&e.chip)&&hit(settings)==WritingDraft::settingsButton&&
          !e.receive(L"~\teffort\t4")&&!e.receiveTeam(L"~\tteam\t完成"),"API drafts show provider, attachments and chat without Codex effort");
    paint(true);
    check(labels.find(L"DeepSeek 正在处理指令")!=wstring::npos,"waiting state identifies the selected API");
    draft.applyInputSettings(draft.writingShotEnabled(),1);paint();
    check(labels.find(L"提交时发送整窗截图")!=wstring::npos&&labels.find(L"Flash 识图 · 所选模型回答")!=wstring::npos&&
          labels.find(L"Pro")==wstring::npos&&labels.find(L"2 次调用")==wstring::npos&&
          hit(settings)==WritingDraft::settingsButton&&hit(draft.addPicture)==DraftPictures::addButton&&hit(draft.chatBox)==7,
          "DeepSeek card names the selected model path without promising a Pro call");
    paint(true);
    check(labels.find(L"正在处理整窗截图")!=wstring::npos&&labels.find(L"所选模型回答")!=wstring::npos&&hit(draft.back)==2&&
          hit(settings)==WritingDraft::settingsButton,"DeepSeek waiting card retains stop and settings controls");
    check(e.receiveTeam(L"~\tteam\t"+progress,true)&&!e.receive(L"~\teffort\t4")&&paint(true)==height&&
          labels.find(progress)!=wstring::npos&&labels.find(L"推理")==wstring::npos&&labels.find(L"High")==wstring::npos&&
          !e.running&&hit(draft.back)==2,"API team progress never impersonates Codex reasoning");
    e.progress.clear();
    check(flag(L"DeepSeekWritingShot",off)&&draft.applyInputSettings(draft.writingShotEnabled(),0)&&
          !draft.attach&&flag(L"DeepSeekWritingShot",on),"turning off screenshot capture refreshes an existing draft");
    draft.codex=true;draft.apiConfigured=false;draft.modelLabel=WritingDraft::selectedLabel(true);draft.applyInputSettings(true,0);
    draft.turn=wstring(32,L'a');draft.answer=L"result";paint();
    check(hit(settings)==WritingDraft::settingsButton&&hit(draft.follow)==6&&
          (width<480||hit(draft.chatBox)==7&&draft.follow.right<draft.chatBox.left&&draft.chatBox.right<settings.left),
          "settings remains available with follow-up and chat on a result");
    draft.floating=true;paint();
    check(hit(settings)==WritingDraft::settingsButton&&hit(draft.closeBox)==4,"floating result retains separate settings and close");
    draft.turn.clear();draft.answer.clear();draft.floating=false;
    draft.codex=false;draft.apiConfigured=true;draft.modelLabel=L"AIOA";
    draft.applyInputSettings(false,0);paint();
    check(labels.find(L"文字补全")!=wstring::npos,"AIOA offers the same manual completion as any API");
    draft.visionAssistant=L"示例视觉服务";draft.applyInputSettings(true,0);paint();
    check(labels.find(L"辅助识图 · 示例视觉服务")!=wstring::npos&&labels.find(L"Flash")==wstring::npos,
          "automatic screenshot names the explicitly chosen assistant on an ordinary API card");
    draft.visionAssistant.clear();
    for(bool identifiedLate:{false,true}){
      draft.field=identifiedLate?L'd':L'u';draft.navigation=identifiedLate;
      draft.applyInputSettings(true,0);paint(true);
      check(!draft.attach&&labels.find(L"核对网址")!=wstring::npos,
            "AIOA address bar uses shared text-only verification for early and late field detection");
      draft.turn=wstring(32,L'1');draft.dialogue=L"AIOA · 仅文字";draft.answer=L"https://example.org/";paint();
      check(draft.copyAddressAnswer()&&hit(draft.action)==1&&IsRectEmpty(&draft.copyBox)&&
            labels.find(L"复制")!=wstring::npos&&labels.find(L"上屏")==wstring::npos&&
            !draft.canMakePage()&&!draft.clickToFill()&&draft.addressReceipt(draft.answer).empty(),
            "legacy AIOA text answers can be copied but never become verified URLs or site receipts");
      const wstring verified=L"~#\t"+draft.turn+L"\t网址 · AIOA · 已查证\t甲\thttps://example.org/a\t简介甲"
        L"\t乙\thttps://example.org/b\t简介乙";
      if(!draft.picks.read(verified,draft.turn,draft.dialogue)||!draft.picks.choose(0,draft.answer)){
        check(false,"load a verified AIOA address list");return;
      }
      paint();
      check(!draft.copyAddressAnswer()&&draft.clickToFill()&&draft.canMakePage()&&
            hit(draft.picks.rows[1].hit)==11&&draft.picks.choose(1,draft.answer)&&
            draft.answer==L"https://example.org/b"&&draft.picks.insertion(draft.answer)==&draft.answer&&
            draft.addressReceipt(draft.answer)==(identifiedLate?L"ic\t"+draft.turn+L"\t1":wstring{}),
            "AIOA verified URLs use the same click action, selection and receipt as other models");
      draft.picks={};
      draft.answer.clear();draft.dialogue.clear();draft.turn.clear();
    }
    draft.navigation=false;draft.field=L'd';draft.codex=true;draft.apiConfigured=false;draft.modelLabel=L"Codex";
    draft.applyInputSettings(true,0);
  }
}
template<class Check>
void draftCaretChecks(Check check){
  WritingDraft draft;draft.active=true;
  draft.append(L"甲\U0001F603\r\n乙");
  draft.setCaret(1);draft.moveCaret(true);
  check(draft.caret()==3,"Right crosses a complete surrogate pair");
  draft.moveCaret(true);
  check(draft.caret()==5,"Right crosses CRLF as one line break");
  draft.moveCaret(false);draft.erase();draft.eraseForward();
  check(draft.caret()==1&&draft.body==L"甲乙","Left, Backspace and Delete preserve both neighbours");
  draft.spelling=L"na";
  check(draft.draftText()==L"甲na乙"&&draft.commandBody()==L"甲\f乙"&&draft.completionContext()==L"甲",
        "pending pinyin stays at the caret, autocomplete sees only the prefix");
  draft.spelling.clear();
  check(draft.append(L"\t中文")&&draft.caret()==4&&draft.body==L"甲\t中文乙"&&draft.completionContext()==L"甲 中文",
        "insertion advances the caret and preserves the suffix");
  draft.setCaret(0);draft.moveCaret(false);draft.erase();
  draft.setCaret(draft.body.size());draft.moveCaret(true);draft.eraseForward();
  check(draft.caret()==5&&draft.body==L"甲\t中文乙","deletion at either outer edge is a no-op");
  draft.selectAll();
  check(draft.rangeStart()==0&&draft.rangeEnd()==5&&draft.append(L"11\r\n22\r\n")&&
        draft.body==L"11\r\n22\r\n"&&draft.caret()==8&&draft.rangeStart()==draft.rangeEnd(),
        "typing over a selection collapses it after the replacement");

  // Use the card's actual layout for line movement and hit testing, without
  // displaying a window, depending on the desktop DPI or touching the clipboard.
  SkinBuffer canvas(nullptr,480,216);
  if(!canvas.dc){check(false,"create draft surface");return;}
  BuddySpeech voice;voice.enabled=false;
  ShortcutMap shortcuts;RECT art={};
  auto text=[](const wstring&,auto...){};
  auto font=[](int size,int weight){return CreateFontW(-size,0,0,0,weight,0,0,0,DEFAULT_CHARSET,0,0,CLEARTYPE_QUALITY,0,L"Microsoft YaHei UI");};
  auto paint=[&](){draft.draw(canvas,{0,0,480,216},text,font,[](int v){return v;},480,216,false,L"",voice,art,shortcuts);};
  paint();
  check(draft.moveLine(VK_UP)&&draft.caret()==4&&draft.moveLine(VK_END)&&draft.caret()==6&&
        draft.moveLine(VK_HOME)&&draft.caret()==4&&draft.moveLine(VK_DOWN)&&draft.caret()==8,
        "line navigation skips CRLF and reaches the empty final line");
  check(draft.placeCaret(MAKELPARAM(25,86))&&draft.caret()==4,"mouse targets the second line");
  draft.selectAll();draft.append(L"为什么我我我我啊");paint();
  auto boundary=[&](int index){
    return MAKELPARAM(draft.draftView.left+draft.lineX(0,index+1),draft.draftView.top+10);
  };
  bool placed=draft.placeCaret(boundary(7));
  size_t base=draft.anchor();
  draft.dragSelect=true;
  placed=placed&&draft.placeCaret(boundary(4));
  draft.dragSelect=false;draft.mark=base;
  paint();
  draft.erase();
  check(placed&&draft.body==L"为什么我啊"&&draft.caret()==4,"backward selection removes only the three repeated Chinese characters");
  draft.selectAll();draft.append(wstring(200000,L'8'));paint();
  check(draft.body.size()==200000&&draft.caret()==200000&&draft.offset>0,
        "full-length replacement fits and its caret scrolls into view");
  draft.erase();draft.erase();paint();
  draft.append(L"\r\n");paint();
  check(draft.longEnds.size()>2&&draft.longEnds.back()==200001&&
        draft.lineStart(draft.caretRow())==200001&&draft.advances.size()==200001,
        "reflow handles a trailing blank row after a large paste");
  draft.erase();draft.append(L"88");paint();
  check(draft.longPreview==L"<"+draft.body&&draft.lineEnd(draft.caretRow())==200001,
        "replacing a final CRLF with two digits refreshes the last row");
  draft.scroll(-draft.maxOffset);paint();
  check(draft.offset==0&&draft.placeCaret(MAKELPARAM(25,64))&&draft.caret()==0,
        "manual scrolling survives repaint and clicking targets the visible line");
  check(draft.moveLine(VK_END)&&draft.caret()>0&&draft.caret()<draft.body.size()&&
        draft.moveLine(VK_HOME)&&draft.caret()==0,"End then Home stays on the first wrapped line");
}
// No server, real editor, key events or sleeps: delay page 1 until the
// entire subsequent burst has been recorded, then consume one word per reply.
template<class Check> static void typingTrailChecks(Check check){
  TypingTrail trail;
  check(trail.advance(false,false,L"mt",L"明天")==L"l+\tmt\t明天\t\t\t\t"&&
        trail.advance(true,false,L"",L"早上")==L"l+\t\t早上\tmt\t明天\t\t"&&
        trail.advance(true,true,L"jidian",L"几点")==L"L+\tjidian\t几点\t\t早上\tmt\t明天"&&
        trail.prefix==L"明天早上几点","adjacent choices preserve the two prior words, including a clicked suggestion");
  check(trail.advance(false,true,L"wo",L"我")==L"L+\two\t我\t\t\t\t"&&trail.prefix==L"我",
        "caret or editor change starts a fresh trail");
  trail.advance(true,false,L"jtwszyq",L"今天晚上在一起");
  check(trail.advance(true,false,L"cf",L"吃饭")==L"l+\tcf\t吃饭\t\t\t\t"&&
        trail.prefix==L"我今天晚上在一起吃饭","long previous choices cannot invalidate the next receipt");
  check(trail.advance(true,false,L"n",L"你，").empty()&&trail.prefix.empty()&&
        trail.advance(true,false,L"a\tb",L"早").empty()&&trail.previous.text.empty()&&
        trail.advance(true,false,L"a",L"abc123").empty(),"punctuation, identifiers and malformed input cannot join adjacent choices");
  for(int i=0;i<10;++i)trail.advance(true,true,L"xi'an",L"西安");
  check(trail.advance(true,false,L"d",L"的")==L"l+\td\t的\txi'an\t西安\txi'an\t西安"&&
        trail.prefix.size()==20&&trail.prefix.front()==L'安'&&trail.prefix.back()==L'的',
        "prediction text is bounded and keeps only the recent suffix");
  const auto words=TypingTrail::suggestions(L"+\t联想\t一\t二\t三\t四\t五");
  check(words.size()==5&&words[0]==L"一"&&words[4]==L"五","suggestions preserve order and support five entries");
  check(TypingTrail::suggestions(L"-\t").empty()&&TypingTrail::suggestions(L"+\t候选\t你好").empty()&&
        TypingTrail::suggestions(L"+\t联想\t你\t你").empty()&&TypingTrail::suggestions(L"+\t联想\t你\t").empty()&&
        TypingTrail::suggestions(L"+\t联想\tA").empty()&&TypingTrail::suggestions(L"+\t联想\t一\t二\t三\t四\t五\t六").empty(),
        "legacy, duplicate, malformed and oversized prediction replies stay hidden");
}
static int pinyinAheadChecks(){
  using Result=PinyinAhead::Result;
  int errors=0;
  auto check=[&](bool ok,const char* name){
    if(!ok)++errors;
    printf("%s %s\n",ok?"OK":"FAIL",name);
  };
  typingTrailChecks(check);
  PinyinAhead pending;
  auto hold=[&](WPARAM key){return pending.press(key,true,true)==Result::Held;};
  auto spell=[&](const wstring& spelling){
    for(auto ch:spelling)if(!hold(towupper(ch)))return false;
    return true;
  };
  auto match=[&](const wstring& spelling,int row,wchar_t suffix=0){
    if(pending.empty())return false;
    auto next=pending.take();
    return next.code==spelling&&next.row==row&&next.suffix==suffix;
  };
  check(pending.press('N',true,false)==Result::Pass&&pending.press(VK_SPACE,true,false)==Result::Pass&&
    pending.press(VK_ESCAPE,true,true)==Result::Pass&&pending.press(VK_TAB,true,true)==Result::Pass&&
    pending.press(VK_BACK,true,true)==Result::Pass&&pending.empty(),
    "ordinary spelling, shortcuts and editing the first spelling pass through");
  check(spell(L"shi")&&hold('2')&&spell(L"jie")&&hold(VK_SPACE)&&spell(L"ni")&&
    match(L"shi",1)&&match(L"jie",0)&&match(L"ni",-1)&&pending.empty(),
    "two quick confirmations keep the requested row and leave the last spelling uncommitted");
  check(spell(L"nihao")&&hold(VK_OEM_COMMA)&&spell(L"shijie")&&hold(VK_OEM_PERIOD)&&
    match(L"nihao",0,L'，')&&match(L"shijie",0,L'。')&&pending.empty(),
    "each punctuation mark stays attached to its own confirmation");
  check(spell(L"xi")&&hold(VK_OEM_7)&&spell(L"am")&&hold(VK_BACK)&&spell(L"n")&&
    hold('3')&&hold(VK_BACK)&&hold('2')&&match(L"xi'an",1),
    "backspace edits the newest pending word or undoes just its confirmation");
  check(spell(L"abc")&&hold(VK_BACK)&&hold(VK_BACK)&&hold(VK_BACK)&&pending.empty()&&
    pending.press(VK_OEM_7,false,true)==Result::Pass,
    "removing the last letter restores the original composition");
  check(spell(L"nihao")&&hold('2')&&spell(L"ma")&&pending.letters()==L"nihaoma"&&
    pending.press(VK_SPACE,true,false)==Result::Pass,
    "manual confirmation after a failed reply still targets the unresolved word");
  pending.clear();
  check(pending.empty()&&pending.letters().empty(),"cancellation clears letters and confirmation metadata");
  check(spell(wstring(PinyinAhead::maxLetters,L'a'))&&pending.press('B',true,true)==Result::Full&&
    hold('1')&&match(wstring(PinyinAhead::maxLetters,L'a'),0),"bounded spellings do not overwrite a word");
  for(size_t i=0;i<PinyinAhead::maxWords;++i){hold('X');hold('1');}
  check(pending.press('Y',true,true)==Result::Full&&pending.letters()==wstring(PinyinAhead::maxWords,L'x'),
    "bounded queue preserves its existing confirmations");
  return errors?1:0;
}
int run(int argc,wchar_t** argv){
  if(argc<2)return 1;
  if(argc==2&&!wcscmp(argv[1],L"--pinyin-ahead"))return pinyinAheadChecks();
  if(argc==2&&!wcscmp(argv[1],L"--model-protocol")){
    int errors=0;
    effortChecks([&](bool pass,const char* name){if(!pass)++errors;printf("%s %s\n",pass?"OK":"FAILED",name);});
    return errors?1:0;
  }
  if(argc==2&&!wcscmp(argv[1],L"--stickers")){
    int errors=0;
    stickerChecks([&](bool pass,const char* name){if(!pass)++errors;printf("%s %s\n",pass?"OK":"FAILED",name);});
    return errors?1:0;
  }
  if(argc==2&&!wcscmp(argv[1],L"--long-draft")){
    int errors=0;
    auto check=[&](bool pass,const char* name){if(!pass)++errors;printf("%s %s\n",pass?"OK":"FAILED",name);};
    typingTrailChecks(check);
    longReplyChecks(check);
    stickerChecks(check);
    for(int depth=1;depth<=WritingDraft::maxDepth;++depth){
      WritingDraft layer;layer.depth=depth;layer.active=true;
      wstring text=wstring(7997,L'x')+L"🌊\n"+wstring(191999,L'水')+L"尾";
      check(text.size()==200000&&layer.append(text)&&layer.body==text&&layer.commandBody()==text,
            "all five draft layers accept a complete 200000-unit result");
      layer.setCaret(1);
      check(!layer.append(L"x")&&layer.body==text&&layer.caret()==1,
            "oversized fill leaves parent, cursor and child untouched");
      layer.selectAll();
      check(layer.append(text)&&layer.body==text,"replacement takes selection into account");
      layer.answer=text;layer.offset=INT_MAX;
      auto dc=CreateCompatibleDC(nullptr);
      if(dc){
        const auto& ends=layer.previewLines(dc,text,300,18);
        check(!ends.empty()&&ends.back()==200000&&find(ends.begin(),ends.end(),8000)!=ends.end(),
              "multiline preview preserves the newline and final character");
        DeleteDC(dc);
      }else check(false,"multiline test display context");
    }
    WritingDraft draft;
    wstring error;
    auto pasted=[&](const wstring& s){return WritingDraft::pastedText(s.c_str(),s.size()+1,error);};
    check(WritingDraft::limit==200000&&WritingDraft::packetLimit==204096&&WritingDraft::draftLimit==720,
          "submission has its own 200000-unit budget and protocol headroom");
    wstring markup=L"<html>\r\n\t<p>甲</p>\n</html>";
    check(draft.append(pasted(markup))&&draft.body==markup&&draft.commandBody()==L"<html>\r\n\v<p>甲</p>\n</html>"&&
          draft.completionContext().find_first_of(L"\t\r\n\v")==wstring::npos,
          "tabs and line breaks preserved without widening the draft protocol");
    check(pasted(L"abc\vdef").empty()&&pasted(L"abc\fdef").empty()&&pasted(wstring(1,wchar_t(0xd800))).empty(),
          "reject reserved tab and pinyin markers and malformed characters");
    draft.append(wstring(720-draft.body.size(),L'a'));
    check(draft.completionContext().size()==720&&draft.append(L"x")&&draft.completionContext().empty(),
          "oversized draft is never transmitted to autocomplete");
    draft.setCaret(2);
    check(draft.completionContext().empty(),"short prefix of an oversized draft stays private");
    draft.setCaret(draft.body.size());
    draft.append(wstring(199998-draft.body.size(),L'b'));
    check(draft.append(L"\r\n")&&!draft.append(L"x")&&draft.commandBody().size()==200000&&draft.heading().size()<70,
          "200000-unit limit and bounded paint header");
    const auto original=draft.body;
    draft.setCaret(2);
    check(!draft.append(L"xyz")&&draft.body==original&&draft.caret()==2,
          "oversized middle insertion preserves text and caret");
    draft.setCaret(draft.body.size());
    check(pasted(draft.body)==draft.body&&pasted(draft.body+L"z").empty()&&error==WritingDraft::tooLong&&
          draft.body.size()==200000,"oversized paste is rejected as a whole without changing the draft");
    draft.erase();
    check(draft.body.size()==199998&&draft.append(L"\U0001F603")&&!draft.append(L"x"),"CRLF and supplementary text boundaries");
    draft.erase();
    check(draft.body.size()==199998,"erase does not split a surrogate pair");
    HDC dc=CreateCompatibleDC(nullptr);
    check(dc&&draft.editLines(dc,L"\r\n\r\na\nb\rc",256,true)==vector<int>{2,4,6,8,9},"multiline display offsets");
    auto lines=draft.editLines(dc,draft.body,420,true);
    check(!lines.empty()&&lines.back()==199998,"long preview reaches the last character");
    if(dc)DeleteDC(dc);
    draftCaretChecks(check);
    return errors?1:0;
  }
  if(argc>=3&&argc<=6&&!wcscmp(argv[1],L"--skins")){
    if(argc>=5&&(wcslen(argv[4])!=1||argv[4][0]<L'0'||argv[4][0]>L'9'))return 1;
    wchar_t* end=nullptr;
    DWORD palette=argc==6?wcstoul(argv[5],&end,10):0;
    if(argc==6&&(!*argv[5]||*end||palette>=2*PopupSkin::count))return 1;
    return skinChecks(argv[2],argc>=4?argv[3]:nullptr,argc>=5?argv[4][0]-L'0':2,palette);
  }
  if(!wcscmp(argv[1],L"--owner-buddy"))return ownerBuddyChecks();
  if(!wcscmp(argv[1],L"--live-mode"))return installed(true,true);
  if(!wcscmp(argv[1],L"--installed")||!wcscmp(argv[1],L"--live"))return installed(!wcscmp(argv[1],L"--live"));
  const bool chatInput=argc==3&&!wcscmp(argv[2],L"chatinput");
  TestShortcutHive chatProfile;
  if(chatInput){
    // Only the disposable helper-shaped host and its own bridge may participate.
    // Never let an installed profile's shortcuts or cloud settings influence this test.
    auto dir=wstring(argv[1]).substr(0,wstring(argv[1]).find_last_of(L"\\/")+1);
    if(dir.empty()||_wcsicmp(modulePath(nullptr).c_str(),(dir+L"EEVEE-IME.exe").c_str())||
       GetFileAttributesW((dir+L"test-only.flag").c_str())==INVALID_FILE_ATTRIBUTES)return 15;
    DWORD off=0;
    if(!chatProfile.start(false)||!chatProfile.setting(L"AutoSelected",REG_DWORD,&off,sizeof(off)))return 2;
  }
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
  if(argc==3&&(!wcscmp(argv[2],L"edit-smoke")||!wcscmp(argv[2],L"console-smoke"))){
    int errors=0;
    auto result=[&](bool ok,const char* name){
      printf("%s %s\n",ok?"OK":"FAIL",name);if(!ok)errors++;
    };
    if(!wcscmp(argv[2],L"console-smoke"))consoleChecks(ctx.Get(),id,store.Get(),result);
    else fieldEditChecks(ctx.Get(),id,store.Get(),result);
    doc->Pop(TF_POPF_ALL);ctx.Reset();doc.Reset();mgr->Deactivate();
    return errors?1:0;
  }
  VERIFY(mgr->SetFocus(doc.Get()));
  ComPtr<ITfClientId> ids;VERIFY(mgr.As(&ids));TfClientId serviceId=0;
  VERIFY(ids->GetClientId(CLSID_Eevee,&serviceId));
  printf("TSF application %lu service %lu\n",id,serviceId);
  ComPtr<TestManager> test;test.Attach(new TestManager);
  const bool reload=argc==5&&!wcscmp(argv[2],L"reload");
  TestShortcutHive reloadProfile;
  if(reload){
    // The bridge reads settings during activation. Isolate even the factory
    // phase so this fixture is independent of the user's current shortcuts.
    if(GetFileAttributesW(L"EEVEE-IME.exe")!=INVALID_FILE_ATTRIBUTES||
       GetFileAttributesW(L"test-only.flag")==INVALID_FILE_ATTRIBUTES)return 15;
    if(!reloadProfile.start(false))return 2;
    test->failNextLanguageKey=true;
  }
  VERIFY(tip->ActivateEx(test.Get(),id,0));
  if(test->keys.Get()!=keys.Get())return 9;
  int errors=0;
  auto check=[&](bool success,const char* n){printf("%s %s\n",success?"OK":"FAIL",n);fflush(stdout);if(!success)errors++;};
  auto key=[&](int k,LPARAM flags=0){
    BOOL test=FALSE,used=FALSE;
    keys->OnTestKeyDown(ctx.Get(),k,flags,&test);
    if(test)keys->OnKeyDown(ctx.Get(),k,flags,&used);
    BOOL u=FALSE;keys->OnKeyUp(ctx.Get(),k,0,&u);
    return test&&used;
  };
  auto type=[&](wstring s){for(auto c:s)if(!key(towupper(c)))return false;return true;};
  auto modified=[&](int vk,int mod=VK_SHIFT,LPARAM flags=0){
    BYTE original[256]={},state[256]={};
    if(!GetKeyboardState(original))return false;
    memcpy(state,original,sizeof(state));state[mod]|=0x80;
    if(!SetKeyboardState(state))return false;
    bool result=key(vk,flags);SetKeyboardState(original);return result;
  };
  auto less=[&](){return modified(VK_OEM_COMMA);};
  const bool caretCheck=argc==3&&!wcscmp(argv[2],L"caret");
  const bool pinCheck=argc==3&&!wcscmp(argv[2],L"pin-choices");
  const bool nestedCheck=argc==3&&!wcscmp(argv[2],L"nested");
  const bool backgroundCheck=pinCheck||(argc==3&&!wcscmp(argv[2],L"background-writing"));
  if(caretCheck||nestedCheck||backgroundCheck||(argc==3&&!wcscmp(argv[2],L"return-focus"))){
    // Real HWND focus and TSF document focus can change independently.
    // Dispatch mouse messages only to this thread's command card. Numeric
    // drafts need no candidate service. Only the private Store receives text.
    LASTINPUTINFO initial={sizeof(initial)};
    HWND testForeground=nullptr;
    auto idle=[&](){
      if(nestedCheck)return GetForegroundWindow()==testForeground;
      LASTINPUTINFO now={sizeof(now)};
      return GetLastInputInfo(&now)&&initial.dwTime==now.dwTime;
    };
    auto app=GetModuleHandleW(nullptr);
    HWND host=nullptr,away=nullptr;
    ComPtr<ITfDocumentMgr> second;ComPtr<ITfContext> alt;
    ComPtr<Store> other;other.Attach(new Store);
    auto exercise=[&]()->int{
      if(!nestedCheck&&(!GetLastInputInfo(&initial)||DWORD(GetTickCount()-initial.dwTime)<1000))return 11;
      // Nested tests only move focus between private child controls. Keep
      // their host hidden, with no foreground request or physical input.
      host=CreateWindowExW(WS_EX_TOOLWINDOW,L"STATIC",L"EEVEE 焦点测试",WS_POPUP|WS_CAPTION|(nestedCheck?0:WS_VISIBLE),
                           50,80,254,104,nullptr,nullptr,app,nullptr);
      if(!host)return 9;
      auto editor=[&](int y){return CreateWindowExW(0,L"EDIT",L"",WS_CHILD|WS_VISIBLE|WS_BORDER,
                                                   8,y,224,24,host,nullptr,app,nullptr);};
      auto first=editor(6),next=editor(38);
      if(!first||!next)return 9;
      if(!nestedCheck){
        if(!IsWindowVisible(host))ShowWindow(host,SW_SHOWNORMAL);
        SetForegroundWindow(host);SetActiveWindow(host);
      }
      SetFocus(first);pump(60);
      testForeground=nestedCheck?GetForegroundWindow():host;
      if(!idle()||GetForegroundWindow()!=testForeground||GetFocus()!=first){
        printf("Fixture: idle=%d foreground=%d active=%d focused=%d visible=%d\n",
          idle(),GetForegroundWindow()==host,GetActiveWindow()==host,GetFocus()==first,IsWindowVisible(host));
        return 11;
      }
      store->hwnd=first;other->hwnd=next;
      VERIFY(mgr->CreateDocumentMgr(&second));
      VERIFY(second->CreateContext(id,0,other.Get(),&alt,&cookie));VERIFY(second->Push(alt.Get()));
      auto literal=[&](){return modified(VK_RETURN,VK_CONTROL);};
      if(backgroundCheck){
        // The private core has a separate pipe, executable and test marker.
        // Verify all three before allowing a single synthetic submission.
        auto dir=modulePath(mod);
        dir=dir.substr(0,dir.find_last_of(L"\\/")+1);
        if(dir.empty()||GetFileAttributesW((dir+L"test-only.flag").c_str())==INVALID_FILE_ATTRIBUTES||
           GetFileAttributesW((dir+L"EEVEE-IME.exe").c_str())!=INVALID_FILE_ATTRIBUTES)return 15;
        DWORD sid=0;ProcessIdToSessionId(GetCurrentProcessId(),&sid);
        const auto pipeName=L"\\\\.\\pipe\\EeveeIme.2.2.1."+to_wstring(sid)+L".test";
        auto pipe=CreateFileW(pipeName.c_str(),GENERIC_READ|GENERIC_WRITE,0,nullptr,OPEN_EXISTING,
                              SECURITY_SQOS_PRESENT|SECURITY_IDENTIFICATION,nullptr);
        if(pipe==INVALID_HANDLE_VALUE)return 15;
        ULONG pid=0;GetNamedPipeServerProcessId(pipe,&pid);CloseHandle(pipe);
        auto process=OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION,FALSE,pid);
        wchar_t path[MAX_PATH]={};DWORD size=MAX_PATH;
        bool verified=process&&QueryFullProcessImageNameW(process,0,path,&size)&&
                      !_wcsicmp(path,(dir+L"EeveeImeCheck.exe").c_str());
        if(process)CloseHandle(process);
        if(!verified)return 15;
        auto mock=OpenEventW(SYNCHRONIZE,FALSE,(L"Local\\EEVEE.TestBroker."+to_wstring(pid)).c_str());
        if(!mock)return 15;
        CloseHandle(mock);
        auto accepted=CreateEventW(nullptr,FALSE,FALSE,(L"Local\\EEVEE.TestBackground."+to_wstring(pid)).c_str());
        if(!accepted)return 15;
        struct CloseEvent{HANDLE event;~CloseEvent(){CloseHandle(event);}} close{accepted};
        TestShortcutHive hive;DWORD on=1,off=0;
        if(!hive.start(false)||!hive.setting(L"UseCodex",REG_DWORD,&on,sizeof(on))||
           !hive.setting(L"AutoSelected",REG_DWORD,&off,sizeof(off)))return 2;
        VERIFY(mgr->SetFocus(doc.Get()));
        keys->OnSetFocus(TRUE);
        if(!less())return 12;
        auto card=candidateWindow();
        auto state=[&](){return reinterpret_cast<UINT_PTR>(GetPropW(card,L"EEVEE.Check.Background"));};
        if(!card||state()!=1)return 15;
        if(pinCheck){
          auto answers=[&](){
            if(!idle()||!type(L"777125")||!modified(VK_OEM_PERIOD))return false;
            for(int i=0;i<300&&idle()&&state()==2;++i)pump(10);
            UpdateWindow(card);
            return idle()&&state()==4&&GetPropW(card,L"EEVEE.Check.Pin");
          };
          auto click=[&](LPCWSTR button){
            if(!idle()||!IsWindowVisible(card)||state()!=4)return false;
            UpdateWindow(card);
            auto pt=reinterpret_cast<LPARAM>(GetPropW(card,button));
            if(!pt)return false;
            SendMessageW(card,WM_LBUTTONDOWN,MK_LBUTTON,pt);
            SendMessageW(card,WM_LBUTTONUP,0,pt);
            pump(35);return idle();
          };
          auto pin=L"EEVEE.Check.Pin",one=L"EEVEE.Check.First",two=L"EEVEE.Check.Second";
          check(answers()&&click(pin)&&store->text.empty(),"pin does not insert or dismiss the answer card");
          if(errors)return idle()?1:11;
          check(click(L"EEVEE.Check.Next")&&click(one)&&store->text==L"Item6"&&state()==4&&candidateWindow()==card,
                "pinned mouse insertion leaves the same card open on page two");
          check(!key('2')&&!key(VK_LEFT)&&!key(VK_RETURN)&&!key(VK_BACK)&&state()==4,
                "after a pinned fill digits, navigation, enter and editing belong to the host");
          if(errors)return idle()?1:11;
          store->replace(L"Item6,[]",7,7);
          check(click(two)&&store->text==L"Item6,[Item7]"&&state()==4,"the next item follows intervening typing and caret movement");
          check(key('N')&&key(VK_ESCAPE)&&state()==4&&candidateWindow()==card,"normal spelling handles its own Escape");
          if(errors)return idle()?1:11;
          store->replace(L"Item6,[Item7]",0,5);
          check(click(one)&&store->text==L"Item6,[Item7]"&&state()==4,"a fresh selection is not silently overwritten");
          store->replace(L"Item6,[Item7]",12,12);
          SetFocus(next);VERIFY(mgr->SetFocus(second.Get()));keys->OnSetFocus(FALSE);
          check(click(one)&&other->text.empty()&&store->text==L"Item6,[Item7]"&&state()==4,
                "a pinned preview never writes into a different editor");
          SetFocus(first);VERIFY(mgr->SetFocus(doc.Get()));keys->OnSetFocus(TRUE);
          check(click(two)&&store->text==L"Item6,[Item7Item7]"&&state()==4,"returning to the original editor allows another click");
          check(click(pin)&&click(one)&&store->text==L"Item6,[Item7Item7Item6]"&&!candidateWindow(),
                "unpinning restores single-use insertion");
          if(errors)return idle()?1:11;
          store->replace(L"",0,0);
          if(!less())return 12;
          card=candidateWindow();
          check(answers()&&click(pin)&&key('2')&&store->text.empty(),"the pinned first choice can still use the keyboard");
          BOOL used=FALSE;
          keys->OnKeyDown(ctx.Get(),VK_RETURN,0,&used);
          BOOL again=FALSE;
          keys->OnTestKeyDown(ctx.Get(),VK_RETURN,1LL<<30,&again);
          if(again)keys->OnKeyDown(ctx.Get(),VK_RETURN,1LL<<30,&again);
          BOOL released=FALSE;keys->OnKeyUp(ctx.Get(),VK_RETURN,0,&released);
          check(used&&again&&released&&store->text==L"Item2"&&state()==4&&!key(VK_RETURN),
                "held confirmation cannot insert twice or submit the host form");
          bool spelling=type(L"NI");pump(380);
          check(spelling&&key(VK_SPACE)&&store->text.size()>5&&store->text.substr(0,5)==L"Item2"&&state()==4,
                "pinyin can commit between two pinned choices");
          wstring typed=store->text;
          check(click(one)&&store->text==typed+L"Item1"&&state()==4,"a choice still appends after pinyin");
          check(key(VK_ESCAPE)&&!candidateWindow()&&other->text.empty(),"Escape closes only the pinned card");
          if(errors||!idle())return idle()?1:11;
          store->replace(L"",0,0);
          if(!less())return 12;
          card=candidateWindow();
          check(answers()&&click(one)&&store->text==L"Item1"&&!candidateWindow(),"a new card is unpinned by default");
          return !idle()?11:errors?1:0;
        }
        away=CreateWindowExW(WS_EX_TOOLWINDOW,L"STATIC",L"EEVEE 切换测试",WS_POPUP|WS_CAPTION,
                             320,80,190,68,nullptr,nullptr,app,nullptr);
        if(!away)return 9;
        auto unchanged=[&](){return candidateWindow()==card&&store->text.empty()&&other->text.empty();};
        auto runWhileAway=[&](UINT_PTR expected){
          if(!idle()||GetForegroundWindow()!=host||GetFocus()!=first||!modified(VK_OEM_PERIOD)||state()!=2)return false;
          bool started=false;
          for(int i=0;i<300&&idle()&&state()==2;++i){
            if(WaitForSingleObject(accepted,0)==WAIT_OBJECT_0){started=true;break;}
            pump(10);
          }
          if(!started||!idle())return false;
          ShowWindow(away,SW_SHOW);SetForegroundWindow(away);keys->OnSetFocus(FALSE);
          for(int i=0;i<300&&idle()&&state()==2;++i)pump(10);
          if(!idle()||GetForegroundWindow()!=away||state()!=expected||!unchanged())return false;
          keys->OnSetFocus(FALSE);pump(60);
          if(!idle()||GetForegroundWindow()!=away||state()!=expected||!unchanged())return false;
          SetForegroundWindow(host);SetActiveWindow(host);SetFocus(first);
          if(FAILED(mgr->SetFocus(doc.Get())))return false;
          keys->OnSetFocus(TRUE);pump(50);
          return idle()&&GetForegroundWindow()==host&&GetFocus()==first&&state()==expected&&unchanged();
        };
        check(type(L"777123")&&runWhileAway(3),"a mock service error reaches the same floating card without stealing focus");
        if(errors||!idle())return idle()?1:11;
        check(key(VK_HOME)&&key(VK_END)&&state()==3&&unchanged()&&WaitForSingleObject(accepted,0)==WAIT_TIMEOUT,
              "returning and moving the caret retain the failure and never resubmit");
        check(key(VK_BACK)&&key('4')&&state()==1&&unchanged(),"editing the draft clears its failure");
        if(errors||!idle())return idle()?1:11;
        check(runWhileAway(4),"a retry completes on the original card while the second window remains focused");
        if(errors||!idle())return idle()?1:11;
        check(key(VK_RETURN)&&store->text==L"意外输入"&&other->text.empty()&&!candidateWindow(),
              "only explicit confirmation in the original editor inserts the retry result");
        return errors?1:0;
      }
      if(caretCheck||nestedCheck){
        // Only this process sees factory shortcuts. A user binding for a
        // navigation key must never turn a test stroke into Generate or Paste.
        TestShortcutHive hive;
        if(!hive.start()||!hive.setting(L"ShortcutsV1",REG_SZ,nullptr,0))return 2;
        auto focused=[&](HWND w){return idle()&&GetForegroundWindow()==testForeground&&GetFocus()==w;};
        auto unchanged=[&](){
          return !store->draftReads&&!other->draftReads&&store->text==L"AB"&&store->a==1&&store->b==1&&
                 other->text==L"CD"&&other->a==1&&other->b==1;
        };
        HWND card=nullptr;
        auto begin=[&](){
          if(!focused(first)||FAILED(mgr->SetFocus(doc.Get())))return false;
          store->literalOnly=false;
          store->replace(L"AB",1,1);
          keys->OnSetFocus(TRUE);
          if(!focused(first)||!less())return false;
          store->literalOnly=true;
          card=candidateWindow();
          return card&&GetPropW(card,WritingWindows::card)&&unchanged();
        };
        auto press=[&](int vk,int mod=0){
          return focused(first)&&card&&candidateWindow()==card&&(mod?modified(vk,mod):key(vk))&&unchanged();
        };
        auto sequence=[&](initializer_list<int> strokes){
          for(int vk:strokes)if(!press(vk))return false;
          return true;
        };
        auto finish=[&](const wchar_t* expected){
          return focused(first)&&candidateWindow()==card&&unchanged()&&literal()&&!candidateWindow()&&
                 !store->draftReads&&store->text==expected&&other->text==L"CD"&&other->a==1&&other->b==1;
        };
        other->replace(L"CD",1,1);
        if(nestedCheck){
          // Keep the read-only preflight blocked throughout each draft. Only
          // the last literal shortcut may write to the private test store.
          auto ask=[&](){return press(VK_OEM_COMMA,VK_SHIFT)&&candidateWindow()==card;};
          auto child=[&](){return ask()&&press(VK_RETURN);};
          auto clickPrompt=[&](int fromRight){
            if(!focused(first)||candidateWindow()!=card)return false;
            UpdateWindow(card);RECT r={};GetClientRect(card,&r);
            int dpi=GetDpiForWindow(card);
            auto point=MAKELPARAM(fromRight<0?MulDiv(-fromRight,dpi,96):r.right-MulDiv(fromRight,dpi,96),
                                  r.bottom-MulDiv(26,dpi,96));
            SendMessageW(card,WM_LBUTTONDOWN,MK_LBUTTON,point);
            SendMessageW(card,WM_LBUTTONUP,0,point);
            return focused(first)&&candidateWindow()==card&&unchanged();
          };
          auto accept=[&](){return press(VK_RETURN,VK_CONTROL)&&candidateWindow()==card;};
          check(begin()&&finish(L"A<B"),"empty root Ctrl+Enter still types a single less-than");
          if(errors||!idle())return idle()?1:11;
          check(begin()&&press('1')&&ask()&&ask()&&press('8')&&press(VK_RETURN,VK_CONTROL)&&
                key(VK_RETURN,1LL<<30)&&press(VK_ESCAPE)&&press('2')&&finish(L"A<12>B"),
                "repeated opener, typing, literal and auto-repeat cannot confirm or edit a draft");
          if(errors||!idle())return idle()?1:11;
          check(begin()&&press('1')&&ask()&&clickPrompt(-54)&&press('2')&&finish(L"A<1<2>B"),
                "literal less-than only inserts punctuation into the current draft");
          if(errors||!idle())return idle()?1:11;
          check(begin()&&press('1')&&ask()&&clickPrompt(64)&&press('2')&&accept()&&finish(L"A<12>B"),
                "mouse confirmation opens a child without changing TSF focus");
          if(errors||!idle())return idle()?1:11;
          check(begin()&&child()&&press('2')&&accept()&&press('3')&&finish(L"A<23>B"),
                "confirmation opens an editable child without sending brackets to the host");
          if(errors||!idle())return idle()?1:11;
          check(begin()&&sequence({'1','4',VK_LEFT})&&child()&&press('2')&&accept()&&
                press('3')&&finish(L"A<1234>B"),"child fills the middle and leaves the caret before the suffix");
          if(errors||!idle())return idle()?1:11;
          auto selected=[&](){
            return begin()&&sequence({'1','8','9','4',VK_LEFT})&&press(VK_LEFT,VK_SHIFT)&&press(VK_LEFT,VK_SHIFT);
          };
          check(selected()&&ask()&&sequence({VK_ESCAPE,'2'})&&finish(L"A<124>B"),
                "Escape at confirmation leaves the original selection unchanged");
          if(errors||!idle())return idle()?1:11;
          check(selected()&&ask()&&clickPrompt(192)&&press('2')&&finish(L"A<124>B"),
                "mouse cancel preserves the parent selection");
          if(errors||!idle())return idle()?1:11;
          check(begin()&&press('1')&&child()&&press('2')&&ask()&&sequence({VK_ESCAPE,'3'})&&
                accept()&&finish(L"A<123>B"),"cancel at depth two stays in the current child");
          if(errors||!idle())return idle()?1:11;
          check(selected()&&child()&&sequence({'2','3'})&&accept()&&finish(L"A<1234>B"),
                "accepting a child replaces only the selected parent text");
          if(errors||!idle())return idle()?1:11;
          check(selected()&&child()&&sequence({'5',VK_ESCAPE})&&finish(L"A<1894>B"),
                "Escape discards only the child and restores the original parent text");
          if(errors||!idle())return idle()?1:11;
          check(selected()&&child()&&sequence({'5',VK_ESCAPE,'2'})&&finish(L"A<124>B"),
                "after cancellation the same two parent digits are still selected");
          if(errors||!idle())return idle()?1:11;
          check(begin()&&press('1')&&child()&&press('2')&&child()&&press('3')&&child()&&
                press('4')&&child()&&press('5')&&ask()&&press('6')&&
                accept()&&accept()&&accept()&&accept()&&finish(L"A<123456>B"),
                "five levels fill one at a time; a sixth opener adds neither a level nor a literal");
          if(errors||!idle())return idle()?1:11;

          check(begin()&&sequence({'1','3',VK_LEFT})&&child(),"open a blank child before changing focus");
          if(errors||!focused(first))return idle()?1:11;
          keys->OnSetFocus(FALSE);SetFocus(next);VERIFY(mgr->SetFocus(second.Get()));pump(25);
          check(focused(next)&&candidateWindow()==card&&unchanged(),"blank child with a nonempty parent stays parked");
          if(errors||!focused(next))return idle()?1:11;
          SetFocus(first);VERIFY(mgr->SetFocus(doc.Get()));keys->OnSetFocus(TRUE);
          check(press('2')&&accept()&&finish(L"A<123>B"),"return restores both the child and the parent insertion point");
          if(errors||!idle())return idle()?1:11;
          check(selected()&&ask(),"open confirmation on an existing selection before switching fields");
          if(errors||!focused(first))return idle()?1:11;
          keys->OnSetFocus(FALSE);SetFocus(next);VERIFY(mgr->SetFocus(second.Get()));pump(25);
          check(focused(next)&&candidateWindow()==card&&unchanged(),"no writes on leaving a pending confirmation");
          SetFocus(first);VERIFY(mgr->SetFocus(doc.Get()));keys->OnSetFocus(TRUE);
          check(press('2')&&finish(L"A<124>B"),"focus loss dismisses confirmation and restores the selection");
          if(errors||!idle())return idle()?1:11;
          check(begin()&&press('1'),"prepare the parent before applying temporary shortcuts");
          constexpr wchar_t custom[]=L"Command=77;Cancel=78;DraftEnter=79;";
          if(!hive.setting(L"ShortcutsV1",REG_SZ,custom,sizeof(custom)))return 2;
          pump(260);
          check(press(VK_F8)&&press(VK_RETURN)&&press(VK_F9)&&press('2')&&press(VK_F8)&&
                press(VK_F10)&&press('3')&&accept()&&finish(L"A<123>B"),
                "custom opener, cancel and confirm work together without leaking an unbound Enter");
          check(hive.restore(),"restore process settings after nested checks");
          return !idle()?11:errors?1:0;
        }
        check(begin()&&sequence({'1','2','5','6',VK_LEFT,VK_LEFT,'3',VK_DELETE,VK_RIGHT,VK_BACK,
                                VK_HOME,'0',VK_END,'4',VK_LEFT}),
              "draft consumes arrows, Home, End, Delete and Backspace without changing the host");
        if(errors||!focused(first))return idle()?1:11;
        // Leave the caret between 3 and 4, then change both kinds of focus.
        keys->OnSetFocus(FALSE);SetFocus(next);VERIFY(mgr->SetFocus(second.Get()));pump(25);
        check(focused(next)&&candidateWindow()==card&&unchanged(),"switching editors preserves both documents");
        if(errors||!focused(next))return idle()?1:11;
        SetFocus(first);VERIFY(mgr->SetFocus(doc.Get()));keys->OnSetFocus(TRUE);
        check(press('8')&&finish(L"A<012384>B"),"return restores the insertion point, Ctrl+Enter writes only the literal");
        if(errors||!idle())return idle()?1:11;

        check(begin()&&sequence({'5','6'}),"open a second draft for mouse positioning");
        if(errors||!focused(first))return idle()?1:11;
        UpdateWindow(card);
        int dpi=GetDpiForWindow(card);
        auto pt=MAKELPARAM(MulDiv(25,dpi,96),MulDiv(64,dpi,96));
        if(!dpi||!focused(first)||candidateWindow()!=card)return 11;
        SendMessageW(card,WM_LBUTTONDOWN,MK_LBUTTON,pt);SendMessageW(card,WM_LBUTTONUP,0,pt);
        check(unchanged()&&press('4')&&finish(L"A<456>B"),"click at the start of the draft inserts before its first digit");
        if(errors||!idle())return idle()?1:11;

        if(!begin()||!sequence({'1','2','3'}))return 1;
        UpdateWindow(card);
        auto farRight=MAKELPARAM(MulDiv(310,dpi,96),MulDiv(64,dpi,96));
        SendMessageW(card,WM_LBUTTONDOWN,MK_LBUTTON,farRight);
        SendMessageW(card,WM_MOUSEMOVE,MK_LBUTTON,pt);
        SendMessageW(card,WM_LBUTTONUP,0,pt);
        check(GetCapture()!=card&&unchanged()&&press('8')&&finish(L"A<8>B"),"drag-select across the draft and replace without touching the host");
        if(errors||!idle())return idle()?1:11;

        check(begin()&&sequence({'9','9'})&&press('A',VK_CONTROL)&&sequence({'1','3'})&&
              press(VK_LEFT,VK_SHIFT)&&sequence({'2','3',VK_HOME})&&press(VK_RIGHT,VK_SHIFT)&&
              press('4')&&finish(L"A<423>B"),"Ctrl+A and Shift+Left/Right replace only selected draft text");
        if(errors||!idle())return idle()?1:11;
        check(begin()&&sequence({'1','2','3','4','5',VK_LEFT,VK_LEFT})&&press(VK_HOME,VK_SHIFT)&&
              sequence({'6',VK_RIGHT})&&press(VK_END,VK_SHIFT)&&press('7')&&finish(L"A<647>B"),
              "Shift+Home/End select to each line edge");
        check(hive.restore(),"restore process settings after caret checks");
        return !idle()?11:errors?1:0;
      }
      auto parked=[&]()->HWND{
        if(!idle()||GetForegroundWindow()!=host||GetFocus()!=first||FAILED(mgr->SetFocus(doc.Get())))return nullptr;
        store->replace(L"",0,0);
        keys->OnSetFocus(TRUE);
        if(!less()||!key('8'))return nullptr;
        auto card=candidateWindow();
        // Park the first draft behind a sibling, then close the sibling.
        // Otherwise route() could restore it on the next key even if the
        // return button did nothing.
        keys->OnSetFocus(FALSE);keys->OnSetFocus(TRUE);
        if(!card||!less()||!key('9'))return nullptr;
        auto sibling=candidateWindow(card);if(!sibling)return nullptr;
        SendMessageW(sibling,WM_CLOSE,0,0);pump(35);
        return !literal()&&candidateWindow()==card&&store->text.empty()?card:nullptr;
      };
      auto click=[&](HWND card){
        if(!idle()||!card||candidateWindow()!=card||!GetPropW(card,WritingWindows::card))return false;
        UpdateWindow(card);
        RECT r={};GetClientRect(card,&r);int dpi=GetDpiForWindow(card);
        auto pt=MAKELPARAM(r.right-MulDiv(64,dpi,96),r.bottom-MulDiv(26,dpi,96));
        store->guardDraft=other->guardDraft=true;
        SendMessageW(card,WM_LBUTTONDOWN,MK_LBUTTON,pt);SendMessageW(card,WM_LBUTTONUP,0,pt);
        store->guardDraft=other->guardDraft=false;
        return !store->draftReads&&!other->draftReads&&store->text.empty()&&other->text.empty()&&IsWindowVisible(card);
      };
      auto card=parked();if(!card)return 12;
      SetFocus(next);VERIFY(mgr->SetFocus(second.Get()));
      check(GetFocus()==next&&click(card),"return click leaves both stores untouched");
      pump(15);
      check(GetFocus()==first&&GetForegroundWindow()==host,"one click returns to the original EDIT");
      VERIFY(mgr->SetFocus(doc.Get()));pump(60);
      check(click(card),"rapid second click cannot generate or commit");
      check(literal()&&store->text==L"<8>"&&!candidateWindow(),"explicit literal shortcut alone commits the restored draft");
      if(errors||!idle())return errors?1:11;

      card=parked();if(!card)return 12;
      away=CreateWindowExW(WS_EX_TOOLWINDOW,L"STATIC",L"EEVEE 切换测试",WS_POPUP|WS_CAPTION|WS_VISIBLE,
                           320,80,190,68,nullptr,nullptr,app,nullptr);
      if(!away)return 9;
      SetForegroundWindow(away);ShowWindow(host,SW_SHOWMINNOACTIVE);pump(40);
      check(IsIconic(host)&&GetForegroundWindow()==away&&click(card),"click while the original window is minimized");
      pump(90);
      check(!IsIconic(host)&&GetForegroundWindow()==host&&GetFocus()==first,
            "restore the window and focus its original editor");
      VERIFY(mgr->SetFocus(doc.Get()));pump(120);
      check(literal()&&store->text==L"<8>"&&!candidateWindow(),"restored window owns its original draft");
      if(errors||!idle())return errors?1:11;

      card=parked();if(!card)return 12;
      // A shared HWND may still have another field's TSF document when the
      // button is released. The host, not the IME, supplies the later change.
      other->hwnd=first;VERIFY(mgr->SetFocus(second.Get()));
      check(click(card),"same HWND with a different TSF document never submits");
      pump(40);
      ComPtr<ITfDocumentMgr> current;VERIFY(mgr->GetFocus(&current));
      ctx.Swap(alt);
      check(current==second&&!literal()&&other->text.empty()&&store->text.empty(),
            "the other document keeps TSF focus and cannot claim the draft");
      ctx.Swap(alt);
      VERIFY(mgr->SetFocus(doc.Get()));pump(120);
      check(literal()&&store->text==L"<8>"&&!candidateWindow(),"delayed TSF focus resumes the parked card without another click");
      if(errors||!idle())return errors?1:11;

      card=parked();if(!card)return 12;
      VERIFY(mgr->SetFocus(second.Get()));
      check(click(card),"unrelated document shares the original EDIT");
      pump(1050);
      VERIFY(mgr->SetFocus(doc.Get()));pump(60);
      check(!literal()&&store->text.empty()&&other->text.empty()&&IsWindowVisible(card),
            "an expired return cannot reclaim the draft when the old document reappears");
      if(candidateWindow()==card)SendMessageW(card,WM_CLOSE,0,0);
      if(errors||!idle())return errors?1:11;

      card=parked();if(!card)return 12;
      other->hwnd=next;SetFocus(next);VERIFY(mgr->SetFocus(second.Get()));
      DestroyWindow(first);store->hwnd=nullptr;
      check(click(card),"destroyed editor cannot submit the retained draft");
      pump(120);ctx.Swap(alt);
      check(GetFocus()==next&&!literal()&&store->text.empty()&&other->text.empty()&&IsWindowVisible(card),
            "a surviving editor never substitutes for the destroyed one");
      ctx.Swap(alt);
      return errors?1:0;
    };
    int result=exercise();
    if(result==11)printf("Desktop busy or focus unavailable, aborting %s check\n",pinCheck?"pin-choices":backgroundCheck?"background-writing":nestedCheck?"nested":caretCheck?"caret":"return-focus");
    if(result==12)printf("FAIL could not park a numeric draft\n");
    tip->Deactivate();keys.Reset();tip.Reset();f.Reset();
    mgr->SetFocus(nullptr);
    if(second)second->Pop(TF_POPF_ALL);
    alt.Reset();second.Reset();doc->Pop(TF_POPF_ALL);ctx.Reset();doc.Reset();
    if(away)DestroyWindow(away);
    if(host)DestroyWindow(host);
    mgr->Deactivate();
    return result;
  }
  if(argc==3&&!wcscmp(argv[2],L"card-settings")){
    // Opt-in live integration test. Exercise just the private TSF store and its
    // card. Never submit the draft, request a screenshot, or press Generate.
    auto before=store->text;
    keys->OnSetFocus(TRUE);
    check(less()&&key('8'),"open a numeric draft in the private store");
    pump(90);
    auto card=candidateWindow();
    check(card&&GetPropW(card,WritingWindows::card),"find command card");
    if(card&&GetPropW(card,WritingWindows::card)){
      RECT bounds={};GetClientRect(card,&bounds);
      int dpi=GetDpiForWindow(card);
      auto point=MAKELPARAM(bounds.right-MulDiv(59,dpi,96),MulDiv(20,dpi,96));
      SendMessageW(card,WM_LBUTTONDOWN,MK_LBUTTON,point);
      SendMessageW(card,WM_LBUTTONUP,0,point);
      pump(1200);
      check(IsWindowVisible(card)&&store->text==before,"settings preserves a populated draft without committing text");
      SendMessageW(card,WM_CLOSE,0,0);
    }
    tip->Deactivate();keys.Reset();tip.Reset();f.Reset();
    mgr->SetFocus(nullptr);doc->Pop(TF_POPF_ALL);ctx.Reset();doc.Reset();mgr->Deactivate();
    return errors?1:0;
  }
  if(argc==3&&!wcscmp(argv[2],L"command-smoke")){
    // Use the loaded text service and a private text store, without requesting
    // desktop focus, submitting an instruction, or sending keys to other apps.
    // Exercise the actual reader on a local disposable pipe. Nothing is
    // submitted to the broker, the desktop or a real shell.
    const wstring wire=L"+@\t"+wstring(32,L'a')+L"\t"+wstring(64,L'T')+L"\techo "+wstring(7994,L'x')+L"尾";
    auto replyTest=[&](bool streaming,const wstring& payload,bool odd=false,ReplyKind kind=ReplyKind::Ordinary,
                       bool reject=false,bool paged=false,bool effects=false){
      auto name=L"\\\\.\\pipe\\Eevee.Check.Reply."+to_wstring(GetCurrentProcessId())+L"."+to_wstring(GetTickCount64());
      HANDLE server=CreateNamedPipeW(name.c_str(),PIPE_ACCESS_DUPLEX|FILE_FLAG_FIRST_PIPE_INSTANCE,
        PIPE_TYPE_MESSAGE|PIPE_READMODE_MESSAGE|PIPE_REJECT_REMOTE_CLIENTS,1,UINT((payload.size()+128)*sizeof(wchar_t)),4096,0,nullptr);
      if(server==INVALID_HANDLE_VALUE)return false;
      HANDLE reader=CreateFileW(name.c_str(),GENERIC_READ|GENERIC_WRITE,0,nullptr,OPEN_EXISTING,0,nullptr);
      DWORD mode=PIPE_READMODE_MESSAGE;
      auto send=[&](const wstring& text,bool trim=false){
        DWORD sent=0,size=DWORD(text.size()*sizeof(wchar_t))-trim;
        return WriteFile(server,text.data(),size,&sent,nullptr)&&sent==size;
      };
      wstring out;
      bool team=kind==ReplyKind::ExtendedTask||kind==ReplyKind::ExtendedTaskEdit;
      bool ok=reader!=INVALID_HANDLE_VALUE&&readReply(reader,streaming,out,kind)==0&&
        (!streaming||SetNamedPipeHandleState(reader,&mode,nullptr,nullptr))&&
        (!streaming||odd||(send(L"~\taddress")&&send(L"~\teffort\t4")&&(!team||send(L"~\tteam\t汇总校验"))))&&
        send(payload,odd)&&(!streaming||odd||(readReply(reader,true,out,kind)==2&&out==L"~\taddress"&&
          readReply(reader,true,out,kind)==2&&out==L"~\teffort\t4"&&
          (!team||(readReply(reader,true,out,kind)==2&&out==L"~\tteam\t汇总校验"))));
      if(ok){
        out.clear();
        vector<wstring> launches;
        // Malformed frames can fail at PeekNamedPipe before any bytes
        // are consumed. Just like Channel, discard this request's pipe.
        ReplyIssue issue=ReplyIssue::None;
        int status=readReply(reader,streaming,out,kind,&launches,nullptr,paged,effects,&issue);
        wstring prefix;
        if(!launches.empty()){
          prefix=L"~T\t";
          for(auto& value:launches)prefix+=value+L"\t";
          prefix+=L"\n";
        }
        ok=(odd||reject||(kind==ReplyKind::Ordinary&&payload.size()>8192))?
          status==-1&&issue==ReplyIssue::Invalid&&out.empty()&&launches.empty():
          status==1&&issue==ReplyIssue::None&&prefix+out==payload;
      }
      if(reader!=INVALID_HANDLE_VALUE)CloseHandle(reader);
      CloseHandle(server);
      return ok;
    };
    check(replyTest(true,wire),"streamed status then 8000-unit linked command without truncation");
    check(replyTest(false,wire),"8000-unit command intact in byte mode");
    check(replyTest(true,wstring(8193,L'x'))&&replyTest(false,wstring(8193,L'x')),"reject oversized command frames");
    check(replyTest(true,wire,true)&&replyTest(false,wire,true),"reject odd byte counts without a partial preview");
    check(TerminalWire::caller(L"C:\\Windows\\CMD.EXE")&&TerminalWire::caller(L"pwsh.exe")&&
          TerminalWire::caller(L"WindowsTerminal.exe")&&TerminalWire::caller(L"conhost.exe")&&
          !TerminalWire::caller(L"notcmd.exe")&&!TerminalWire::caller(L"powershell.exe.old")&&
          !TerminalWire::caller(L"CocosCreator.exe"),"only exact terminal hosts opt in to long commands");
    check(scriptReplyMs>31ULL*60*1000&&scriptRequest(L"i~V\ti3\t",true)&&scriptRequest(L"i~W\ti3\t",true)&&
          scriptRequest(L"i~y\ti3\t",true)&&scriptRequest(L"i~z\ti3\t",true)&&
          !scriptRequest(L"i~k\ti3\t",true)&&!scriptRequest(L"i~n\ti3\t",true)&&
          !scriptRequest(L"iV\ti3\t",false)&&!scriptRequest(L"i~V\ti3\t",false),
          "terminal and Cocos replies outlive the broker pipe for every configured model");
    {
      const auto pid=GetCurrentProcessId();
      const auto name=L"Local\\EEVEE.TeamProgress."+to_wstring(pid);
      auto marker=CreateEventW(nullptr,TRUE,FALSE,name.c_str());
      auto effects=CreateEventW(nullptr,TRUE,FALSE,(L"Local\\EEVEE.EffectChoices."+to_wstring(pid)).c_str());
      check(effects&&TerminalWire::teamHeader(L"i~V\ti3\t",pid)==L'F'&&TerminalWire::teamHeader(L"i~W\ti3\t",pid)==L'G'&&
            !TerminalWire::teamHeader(L"iV\t",pid)&&!TerminalWire::teamHeader(L"i~z\t",pid)&&!TerminalWire::teamHeader(L"i~U\t",pid),
            "effect capability supersedes progress only for streamed extended terminal requests");
      if(effects)CloseHandle(effects);
      check(marker&&TerminalWire::teamHeader(L"i~V\ti3\t",pid)==L'X'&&TerminalWire::teamHeader(L"i~W\ti3\t",pid)==L'Y'&&
            !TerminalWire::teamHeader(L"iV\t",pid)&&!TerminalWire::teamHeader(L"i~U\t",pid)&&!TerminalWire::teamHeader(L"i~k\t",pid),
            "only streamed managed terminal clients negotiate team progress");
      if(marker)CloseHandle(marker);
      check(!TerminalWire::teamHeader(L"i~V\ti3\t",pid),"older broker keeps V/W without retrying the command");
      auto ordinary=CreateEventW(nullptr,TRUE,FALSE,(L"Local\\EEVEE.PagedChoices."+to_wstring(pid)).c_str());
      check(ordinary&&choiceEnvelope(L"i~z\t",pid,false)==L'P'&&!choiceEnvelope(L"i~W\t",pid,false),
        "an older broker still supports paged Cocos resource searches without script paging");
      auto scripts=CreateEventW(nullptr,TRUE,FALSE,(L"Local\\EEVEE.ScriptChoices."+to_wstring(pid)).c_str());
      check(scripts&&choiceEnvelope(L"i~z\t",pid,false)==L'Q'&&choiceEnvelope(L"i~y\t",pid,false)==L'Q'&&
        choiceEnvelope(L"i~V\t",pid,false)==L'Q'&&choiceEnvelope(L"i~W\t",pid,false)==L'Q'&&
        choiceEnvelope(L"i~k\t",pid,true)==L'P'&&!choiceEnvelope(L"i~U\t",pid,false)&&
        !choiceEnvelope(L"iz\t",pid,false)&&!choiceEnvelope(L"iV\t",pid,false),
        "script paging requires the negotiated marker and streamed Console or extended terminal request");
      if(scripts)CloseHandle(scripts);
      if(ordinary)CloseHandle(ordinary);
      check(!choiceEnvelope(L"i~z\t",pid,false)&&choiceEnvelope(L"i~m\t",pid,true)==L'L',
        "no choice markers preserves earlier transports");
    }
    const auto command=L"echo "+wstring(31992,L'x')+L"🌟尾";
    const auto linked=L"+@\t"+wstring(32,L'a')+L"\t"+wstring(64,L'T')+L"\t"+command;
    const auto replacement=L"!E\tR\t"+wstring(512,L'o')+L"\t"+command;
    const auto ps=L"& '"+helperPath()+L"' --task "+wstring(32,L'3')+L" run";
    const auto cmd=L"\""+helperPath()+L"\" --task "+wstring(32,L'4')+L" run";
    const auto wrapped=L"powershell.exe -NoProfile -Command \""+ps+L"\"";
    const auto one=L"~T\t"+ps+L"\t\n",pair=L"~T\t"+ps+L"\t"+cmd+L"\t\n";
    const auto options=L"~#\t"+wstring(32,L'a')+L"\t命令\t甲\techo a\t第一项\t乙\techo b\t第二项";
    const auto taskBody=L"echo "+wstring(199992,L'x')+L"🌟尾";
    const auto taskWire=L"+@\t"+wstring(32,L'b')+L"\t"+wstring(64,L'T')+L"\t"+taskBody;
    const auto taskReplacement=L"!E\tR\t"+wstring(512,L'o')+L"\t"+taskBody;
    {
      const vector<wstring> tickets={ps,cmd};
      const auto prefix=L"~V\t"+wstring(32,L'c')+L"\t终端特效";
      const auto packet=prefix+L"\t樱花\t"+taskBody+L"\t雨滴\techo rain";
      const wstring rows=L"\t甲\techo A\t乙\techo B",shortList=L"~V\t\t"+rows;
      const auto extended=ReplyKind::ExtendedTask,editing=ReplyKind::ExtendedTaskEdit;
      check(replyTest(true,pair+packet,false,extended,false,true,true)&&
            replyTest(true,pair+packet,false,editing,false,false,true)&&
            replyTest(true,pair+shortList,false,editing,false,true,true)&&
            replyTest(true,pair+options,false,extended,false,true,true)&&
            replyTest(true,one+taskReplacement,false,editing,false,true,true),
            "F/G accept paired long effects and preserve normal managed choices and edit previews");
      check(replyTest(true,pair+shortList,false,extended,true,true)&&
            replyTest(false,pair+shortList,false,extended,true,true,true)&&
            replyTest(true,pair+shortList,false,ReplyKind::TerminalTask,true,true,true)&&
            replyTest(true,shortList,false,extended,true,true,true)&&
            replyTest(true,shortList,false,ReplyKind::Ordinary,true)&&
            replyTest(true,shortList,false,ReplyKind::Console,true,true,true)&&
            replyTest(true,one+shortList,false,editing,true,true,true)&&
            replyTest(true,pair+shortList+L"\t丙\techo C",false,editing,true,true,true)&&
            replyTest(true,L"~T\t"+ps+L"\t"+wrapped+L"\t\n"+shortList,false,extended,true,true,true),
            "effect lists require negotiated streaming, exact row counts and distinct task IDs");
      const auto full=packet+wstring(TerminalWire::previewPacketLimit-packet.size(),L'a');
      check(TerminalWire::effectFields(full,tickets)&&!TerminalWire::effectFields(full+L"x",tickets)&&
            !TerminalWire::effectFields(prefix+L"\t甲\t"+taskBody+L"x\t乙\techo B",tickets)&&
            TerminalWire::effectFields(L"~V\t\t"+wstring(64,L'c')+L"\t"+wstring(30,L'n')+L"\tx\t乙\ty",tickets)&&
            !TerminalWire::effectFields(L"~V\t\t"+wstring(65,L'c')+rows,tickets)&&
            !TerminalWire::effectFields(prefix+L"\t"+wstring(31,L'n')+L"\tx\t乙\ty",tickets),
            "effect packet, command, context and name budgets use exact UTF-16 boundaries");
      check(!TerminalWire::effectFields(L"~V\tbad\t"+rows,tickets)&&
            !TerminalWire::effectFields(L"~V\t"+wstring(32,L'g')+L"\t"+rows,tickets)&&
            !TerminalWire::effectFields(prefix+L"\t\tx\t乙\ty",tickets)&&
            !TerminalWire::effectFields(prefix+L"\t　\tx\t乙\ty",tickets)&&
            !TerminalWire::effectFields(prefix+L"\t甲\tx\t乙\t ",tickets)&&
            !TerminalWire::effectFields(shortList+L"\t",tickets)&&!TerminalWire::effectFields(shortList+L"\r",tickets)&&
            !TerminalWire::effectFields(shortList+wchar_t(0xd800),tickets)&&
            !TerminalWire::effectFields(shortList,{ps,cmd+L" & exit"})&&
            !TerminalWire::effectFields(prefix+L"\t甲\tx",{ps}),
            "reject malformed effect IDs, blank fields, non-plain scripts, injected launchers and singletons");
      auto many=tickets;
      auto body=shortList;
      for(int i=3;i<=6;++i){
        many.push_back(L"& '"+helperPath()+L"' --task "+wstring(31,L'0')+to_wstring(i)+L" run");
        body+=L"\t特效"+to_wstring(i)+L"\techo "+to_wstring(i);
        check(TerminalWire::effectFields(body,many)==(i<=5),"accept up to five paired terminal effects");
      }
      effectChoiceChecks(check,packet,taskBody,tickets);
    }
    CommandChoices tasks;wstring taskTurn,taskScope,preview=command;
    tasks.launches={ps};
    check(tasks.insertion(preview)==&tasks.launches[0]&&preview==command,"single terminal task preserves the raw command");
    bool parsed=tasks.read(options,taskTurn,taskScope);
    check(parsed&&!tasks.managed(),"a new reply resets the previous task ticket");
    tasks.launches={ps,cmd};
    check(parsed&&tasks.preview()&&tasks.choose(1,preview)&&preview==L"echo b"&&
          tasks.insertion(preview)==&tasks.launches[1]&&!tasks.insertion(L"echo a")&&!tasks.extend(options,taskTurn,preview),
          "only the selected command can insert its own launch ticket");
    tasks.launches.pop_back();
    check(!tasks.insertion(preview),"mismatched ticket count never falls back to the original script");
    {
      wstring headers=L"~T\t",body=L"~#\t"+wstring(32,L'b')+L"\t命令";
      vector<wstring> tokens;
      for(int i=1;i<=65;i++){
        tokens.push_back(L"& '"+helperPath()+L"' --task "+wstring(30,L'0')+to_wstring(i+10)+L" run");
        headers+=tokens.back()+L"\t";
        body+=L"\t命令\techo "+to_wstring(i)+L"\t简介 "+to_wstring(i);
        if(i==11){
          auto frame=headers+L"\n"+body;
          check(replyTest(true,frame,false,ReplyKind::ExtendedTask,false,true)&&
                replyTest(true,frame,false,ReplyKind::ExtendedTaskEdit,false,true)&&
                replyTest(true,frame,false,ReplyKind::ExtendedTask,true)&&
                replyTest(true,frame,false,ReplyKind::TerminalTask,true,true)&&
                replyTest(true,frame+L"\t名称\techo 12\t说明",false,ReplyKind::ExtendedTask,true,true),
                "only negotiated managed V/W pair each paged preview with a separate ticket");
          vector<wstring> launches;
          bool ok=TerminalWire::unwrap(frame,false,launches,true,true)&&launches==tokens&&
            tasks.read(frame,taskTurn,taskScope)&&tasks.pages()==3;
          tasks.launches=move(launches);
          check(ok&&tasks.choose(tasks.pageTarget(1),preview)&&tasks.choose(tasks.atSlot(0),preview)&&
            preview==L"echo 6"&&tasks.rows[5].intro==L"简介 6"&&tasks.insertion(preview)==&tasks.launches[5]&&
            tasks.choose(tasks.relative(-1),preview)&&!tasks.insertion(L"echo 6")&&
            tasks.choose(tasks.wheelTarget(-240),preview)&&tasks.current==10&&preview==L"echo 11"&&
            tasks.insertion(preview)==&tasks.launches[10]&&tasks.atSlot(1)<0,
            "cross-page terminal copy uses the exact preview and insertion uses only its matching launcher");
        }
        if(i==64||i==65)check(replyTest(true,headers+L"\n"+body,false,ReplyKind::ExtendedTask,i==65,true),
          i==64?"entire inline ticket budget is usable":"reject ticket overflow atomically");
      }
    }
    for(bool stream:{false,true}){
      auto simple=replyKind(stream?L"i~p\t":L"ip\t"),editing=replyKind(stream?L"i~u\t":L"iu\t");
      auto task=replyKind(stream?L"i~P\t":L"iP\t"),taskEdit=replyKind(stream?L"i~U\t":L"iU\t");
      auto extended=replyKind(stream?L"i~V\t":L"iV\t"),extendedEdit=replyKind(stream?L"i~W\t":L"iW\t");
      check(extended==ReplyKind::ExtendedTask&&extendedEdit==ReplyKind::ExtendedTaskEdit&&
            replyTest(stream,one+L"+\t"+taskBody,false,extended)&&replyTest(stream,one+taskWire,false,extended)&&
            replyTest(stream,one+taskReplacement,false,extendedEdit)&&replyTest(stream,one+taskWire,false,extendedEdit)&&
            replyTest(stream,pair+options,false,extended)&&replyTest(stream,linked,false,extended)&&
            replyTest(stream,replacement,false,extendedEdit),
            "V/W accept 200000-unit managed previews and unchanged legacy commands in either pipe mode");
      check(replyTest(stream,one+taskWire+L"x",false,extended,true)&&
            replyTest(stream,one+taskReplacement+L"x",false,extendedEdit,true)&&
            replyTest(stream,one+taskReplacement,false,extended,true)&&
            replyTest(stream,one+taskWire,true,extended)&&replyTest(stream,pair+taskWire,false,extended,true)&&
            replyTest(stream,pair+options+wstring(2048,L'a'),false,extended,true)&&
            replyTest(stream,L"~T\t"+ps+L" & exit\t\n"+taskWire,false,extended,true)&&
            replyTest(stream,one+linked+L"x",false,task,true)&&replyTest(stream,one+replacement+L"x",false,taskEdit,true)&&
            replyTest(stream,linked+L"x",false,extended,true)&&replyTest(stream,replacement+L"x",false,extendedEdit,true)&&
            replyTest(stream,taskWire,false,extended,true)&&replyTest(stream,taskReplacement,false,extendedEdit,true),
            "V/W reject oversized, malformed, wrong-count and unticketed previews; P/U keep the old limit");
      check(task==ReplyKind::TerminalTask&&taskEdit==ReplyKind::TerminalTaskEdit&&
            replyTest(stream,one+linked,false,task)&&replyTest(stream,one+replacement,false,taskEdit)&&
            replyTest(stream,pair+options,false,task)&&replyTest(stream,L"~T\t"+wrapped+L"\t\n+\techo hello",false,task)&&
            replyTest(stream,linked,false,task)&&replyTest(stream,replacement,false,taskEdit),
            "managed task readers support long previews, choices, edits and legacy replies");
      check(replyTest(stream,one+wire,false,simple,true)&&replyTest(stream,one+wire,false,editing,true)&&
            replyTest(stream,one+wire,false,ReplyKind::Console,true)&&replyTest(stream,one+L"+\techo x",false,ReplyKind::Ordinary,true)&&
            replyTest(stream,one+replacement,false,task,true)&&replyTest(stream,pair+linked,false,task,true)&&
            replyTest(stream,one+options,false,task,true)&&
            replyTest(stream,L"~T\t"+ps+L"\n+\tx",false,task,true)&&replyTest(stream,L"~T\t"+ps+L" & exit\t\n+\tx",false,task,true)&&
            replyTest(stream,L"~T\t"+ps+L"\t"+ps+L"\t\n"+options,false,task,true)&&
            replyTest(stream,L"~T\t"+wstring(513,L'x')+L"\t\n+\tx",false,task,true)&&
            replyTest(stream,L"~T\t\"C:\\other.exe\" --task "+wstring(32,L'a')+L" run\t\n+\tx",false,task,true),
            "reject unrequested, malformed, stale or mismatched terminal launchers atomically");
      check(simple==ReplyKind::Terminal&&editing==ReplyKind::TerminalEdit&&
            replyTest(stream,L"+\t"+command,false,simple)&&replyTest(stream,linked,false,simple)&&
            replyTest(stream,replacement,false,editing)&&replyTest(stream,L"!\t已取消",false,editing),
            "complete terminal replies and cancellation in both pipe modes");
      check(replyTest(stream,linked+L"x",false,simple,true)&&replyTest(stream,replacement,false,simple,true)&&
            replyTest(stream,replacement+L"x",false,editing,true)&&replyTest(stream,linked,true,simple)&&
            replyTest(stream,L"+\ta\rb",false,simple,true)&&replyTest(stream,L"~J\tJS",false,simple,true)&&
            replyTest(stream,wstring(8193,L'!'),false,simple,true)&&replyTest(stream,linked)&&
            replyTest(stream,linked,false,ReplyKind::Console,true),
            "no oversized, incomplete, multiline or cross-protocol terminal replies");
    }
    backgroundWritingChecks(check);
    choiceClickChecks(check);
    effortChecks(check);
    fieldEditChecks(ctx.Get(),id,store.Get(),check);
    WritingDraft nav;
    nav.active=nav.codex=nav.navigation=true;
    nav.turn=L"0123456789abcdef0123456789abcdef";
    nav.answer=L"https://example.com/";
    check(nav.copyAddressAnswer()&&nav.addressReceipt(nav.answer).empty()&&!nav.canMakePage(),
          "an unverified URL-shaped answer cannot create a receipt even on Codex");
    nav.dialogue=L"网址 · 已联网";
    check(nav.addressReceipt(nav.answer)==L"ic\t"+nav.turn+L"\t0","scalar address receipt has only turn and index");
    nav.picks.rows={{L"A",nav.answer,L""},{L"B",L"https://example.org/",L""}};
    check(nav.picks.choose(1,nav.answer)&&nav.addressReceipt(nav.answer)==L"ic\t"+nav.turn+L"\t1"&&
          nav.addressReceipt(nav.picks.rows[0].value).empty(),"address receipt tracks exact selected candidate");
    nav.navigation=false;
    check(nav.addressReceipt(nav.answer).empty(),"ordinary command cannot confirm a website");
    nav.navigation=true;nav.asking=true;
    check(nav.addressReceipt(nav.answer).empty(),"clarification cannot confirm a website");
    nav.asking=false;nav.turn[0]=L'G';
    check(nav.addressReceipt(nav.answer).empty(),"malformed turn rejected");
    check(!modified('T',VK_CONTROL),"Ctrl+T is free in the host editor");
    check(less()&&candidateWindow(),"AI command editor opens");
    check(!modified('T',VK_CONTROL)&&candidateWindow(),"Ctrl+T does not trigger a prompt action");
    check(key(VK_ESCAPE)&&!candidateWindow()&&store->text.empty(),"cancel leaves the document unchanged");
    tip->Deactivate();keys.Reset();tip.Reset();f.Reset();
    mgr->SetFocus(nullptr);doc->Pop(TF_POPF_ALL);ctx.Reset();doc.Reset();mgr->Deactivate();
    return errors?1:0;
  }
  if(chatInput){
    // Send keys directly to the isolated TSF sink. Move focus only between
    // this thread's private controls, without requesting desktop activation.
    constexpr auto marker=L"EEVEE.Discussion.Input.v1";
    auto host=CreateWindowExW(WS_EX_TOOLWINDOW,L"STATIC",L"EEVEE 讨论输入测试",WS_POPUP,40,80,240,70,nullptr,nullptr,GetModuleHandle(nullptr),nullptr);
    if(!host)return 9;
    auto other=CreateWindowExW(0,L"STATIC",L"",WS_CHILD,0,0,1,1,host,nullptr,GetModuleHandle(nullptr),nullptr);
    if(!other){DestroyWindow(host);return 9;}
    SetActiveWindow(host);SetFocus(host);pump(50);
    store->hwnd=host;
    BYTE saved[256]={},neutral[256]={};
    if(!GetKeyboardState(saved)||!SetKeyboardState(neutral)){DestroyWindow(host);return 9;}
    check(GetActiveWindow()==host&&GetFocus()==host,"isolated editor owns the helper focus");
    check(!key('W')&&!candidateWindow(),"unmarked controls bypass composition");
    check(SetPropW(host,marker,host)&&type(L"ww")&&candidateWindow()&&store->text.empty(),
          "ww opens candidates in a marked task discussion without leaking raw letters");
    check(key(VK_ESCAPE)&&!candidateWindow()&&store->text.empty(),"escape cancels only the spelling");
    check(!less()&&!candidateWindow(),"internal editors never open a recursive command");
    check(type(L"ww")&&candidateWindow()&&RemovePropW(host,marker)==host&&
          !key(VK_SPACE)&&!candidateWindow()&&store->text.empty(),
          "revoking a marker on the same HWND prevents a stale commit");
    check(SetPropW(host,marker,host)&&type(L"ww")&&candidateWindow(),"restoring the marker re-enables pinyin");
    SetFocus(other);
    check(GetFocus()==other&&!key('W')&&!candidateWindow()&&store->text.empty(),
          "a different focused control cannot inherit the marked window's composition");
    SetFocus(host);
    check(type(L"ww")&&candidateWindow()&&SUCCEEDED(keys->OnSetFocus(FALSE))&&
          !candidateWindow()&&store->text.empty(),"TSF focus loss clears a pending spelling without inserting text");
    check(SUCCEEDED(keys->OnSetFocus(TRUE))&&type(L"nh")&&candidateWindow()&&key('1')&&
          store->text==L"你好"&&!candidateWindow(),"after refocus select a built-in candidate in the private document");
    RemovePropW(host,marker);
    check(!key('N')&&store->text==L"你好","read-only and other controls stay untouched");
    SetKeyboardState(saved);
    DestroyWindow(host);tip->Deactivate();keys.Reset();tip.Reset();f.Reset();
    mgr->SetFocus(nullptr);doc->Pop(TF_POPF_ALL);ctx.Reset();doc.Reset();mgr->Deactivate();
    return errors?1:0;
  }
  if(reload){
    check(test->languageAttempts==1&&!test->languageKey&&
          SUCCEEDED(keys->OnSetFocus(TRUE))&&test->languageAttempts==2&&test->languageKey&&
          SUCCEEDED(keys->OnSetFocus(TRUE))&&test->languageAttempts==2,
          "failed Ctrl+Space registration retries on focus, successful registration stays unique");
    // Use a neutral state on this test input queue, regardless of physical
    // Caps Lock. No hardware toggle, SendInput or system-wide hook.
    struct RestoreKeys{
      BYTE saved[256]={};
      bool valid=GetKeyboardState(saved)!=FALSE;
      ~RestoreKeys(){if(valid)SetKeyboardState(saved);}
    } restoreKeys;
    BYTE neutral[256]={};
    if(!restoreKeys.valid||!SetKeyboardState(neutral))return 17;
    auto publish=[&](LPCWSTR file){
      return MoveFileExW(file,L"EeveeLive.v1",MOVEFILE_REPLACE_EXISTING|MOVEFILE_WRITE_THROUGH)!=0;
    };
    auto loaded=[&](int i){return GetModuleHandleW(argv[i])!=nullptr;};
    const TfClientId keyboardClient=id;
    // Use an independent, in-memory map, never reading or writing the user's
    // shortcuts. Dispatch values are the original internal key combinations.
    ShortcutMap map;
    for(auto context:{Host,Compose,Lock,Draft,DraftCode})
      check(map.translate(VK_SPACE,MOD_CONTROL,context)==0x420&&
            map.translate(VK_SPACE,MOD_SHIFT,context)==0,"default language shortcut replaces Shift+Space");
    map.codes[unsigned(Shortcut::Language)]=0x254;
    check(map.translate('T',MOD_CONTROL,Host)==0x420&&map.translate('T',MOD_CONTROL,Compose)==0x420,
          "the retired Ctrl+T binding is available for another shortcut");
    map.codes[unsigned(Shortcut::Language)]=0x24C;
    for(auto context:{Host,Compose,Lock,Draft,DraftCode})
      check(map.translate('L',MOD_CONTROL,context)==0x420&&
            map.translate(VK_SPACE,MOD_CONTROL,context)==0&&map.label(Shortcut::Language)==L"Ctrl+L",
            "custom Ctrl+L replaces Ctrl+Space in host and draft, including active spelling");
    check(map.translate('L',MOD_CONTROL,Answer)!=0x420,"language shortcut excludes answer previews");
    map.codes[unsigned(Shortcut::Command)]=VK_F8;
    check(map.translate(VK_F8,0,Host)==0x4BC&&map.translate(VK_F8,0,Draft)==0x4BC&&
          map.translate(VK_OEM_COMMA,MOD_SHIFT,Host)==0,
          "custom command opener also works for a literal delimiter");
    map.codes[unsigned(Shortcut::Pick1)]='2';
    map.codes[unsigned(Shortcut::Pick2)]='1';
    check(map.translate('1',0,Compose)=='2'&&map.translate('2',0,Compose)=='1'&&
          map.translate(VK_NUMPAD1,0,Answer)=='2'&&map.translate('2',0,Answer)=='1',
          "swapping occupied number shortcuts remaps both candidates and answers");
    map.reset();
    check(map.translate(VK_SPACE,MOD_CONTROL,Host)==0x420&&map.translate('L',MOD_CONTROL,Host)!=0x420&&
          map.translate(VK_OEM_COMMA,MOD_SHIFT,Host)==0x4BC&&map.translate(VK_NUMPAD1,0,Answer)=='1',
          "restoring defaults removes custom bindings");
    BuddySpeech speech;
    speech.say(BuddySpeech::Options,1000);
    speech.say(BuddySpeech::Browse,1100);
    wstring chosen=speech.line;
    speech.say(BuddySpeech::Browse,1300);
    check(*speech.shortLine&&chosen==speech.line,"fast browsing keeps one reaction");
    speech.say(BuddySpeech::Browse,3100);
    check(chosen!=speech.line,"later selection rotates the line");
    for(unsigned i=0;i<6;i++)speech.typed(9000+i*80);
    check(speech.shortLineUntil>9400&&speech.burst==6,"typing has a short lived reaction");
    speech={};speech.enabled=false;speech.typed(400);speech.say(BuddySpeech::Copied,800);
    check(!*speech.line&&!speech.shortLineUntil,"quiet mode suppresses both speech surfaces");
    WritingDraft draft;
    check(draft.height(nullptr,480,96,true)==draft.height(nullptr,480,96,false)+draft.companionHeight,
          "muted drafts keep the original height");
    draft.picks.rows={{L"One",L"https://example.com/a",L"A"},{L"Two",L"https://example.com/b",L"B"}};
    auto band=draft.height(nullptr,480,96,true);
    draft.picks.choose(1,draft.answer);
    check(band==draft.height(nullptr,480,96,false)&&band==draft.height(nullptr,480,96,true)&&
      draft.answer==L"https://example.com/b","companion does not change option positions or inserted text");
    CommandChoices offers;
    wstring id,scope,value;
    check(offers.read(L"~@\t0123456789abcdef0123456789abcdef\t网址 · 已联网\t甲\thttps://example.com/a\t乙\thttps://example.com/b",id,scope)
      &&offers.choose(1,value)&&value==L"https://example.com/b"&&!offers.choose(2,value),"answer picks expose exactly the selected value");
    const wstring expanded=L"~@\t"+id+L"\t网址 · 已联网\t甲\thttps://example.com/a\t乙\thttps://example.com/b\t丙\thttps://example.com/c";
    check(!offers.extend(expanded,L"123",value)&&!offers.extend(expanded,id,L"changed")&&
      offers.extend(expanded,id,value)&&offers.current==1&&offers.rows.size()==3&&offers.rows[1].value==value,
      "late choices preserve the selected row and require the same turn");
    CommandChoices links;
    const wstring first=L"~#\t"+id+L"\t网址 · 已联网\t甲\thttps://example.com/a\t简介";
    check(links.read(first,id,scope)&&links.choose(0,value)&&value==L"https://example.com/a"&&
      links.extend(first+L"\t乙\thttps://example.com/b\t介绍",id,value)&&links.choose(1,value)&&
      links.extend(expanded,id,value)&&links.current==1&&value==L"https://example.com/b"&&
      !links.extend(first,id,value)&&!links.read(L"~@\t"+id+L"\t网址 · 已联网\t甲\tfile:///x",id,scope),
      "one verified URL is selectable before two later batches and keeps selection");
    CommandChoices single;
    check(!single.extend(expanded,id,value)&&single.extend(expanded,id,L"https://example.com/a")&&
      single.current==0&&!single.extend(expanded,id,value),"a scalar grows in place only when the first answer matches");
    offers.rows[1].hit={10,10,60,40};
    check(offers.rowAt({50,19})==1&&offers.rowAt({2,1})==-1&&!offers.read(L"~@\t\tText\t\tbad",id,scope),"answer row hit testing and malformed wire");
    check(offers.read(L"~#\t\t项目\t\tSampleMap.ts\t世界地图脚本\t\tSampleMapController\t地图调度入口",id,scope)
          &&offers.described()&&!offers.preview()&&offers.choose(1,value)&&value==L"SampleMapController"&&offers.rows[offers.current].intro==L"地图调度入口"
          &&offers.choose(0,value)&&value==L"SampleMap.ts"&&offers.rows[offers.current].intro==L"世界地图脚本","switch descriptions without inserting metadata");
    check(!offers.read(L"~#\t\tTest\t\tA\tbrief\t\tB",id,scope)&&!offers.read(L"~#\t\tTest\t\tA\tbrief\t\tB\t"+wstring(49,L'x'),id,scope),
          "reject truncated or excessive descriptions");
    check(loaded(3)&&!loaded(4),"first generation loaded");
    check(type(L"nh"),"start a composition with the previous default");
    if(!CopyFileW(L"second.manifest",L"retry.manifest",FALSE))return 16;
    check(publish(L"second.manifest")&&type(L"abc")&&!loaded(4),"active input keeps its engine");
    check(key(VK_RETURN)&&store->text==L"nhabc","typed letters survive publication");
    check(type(L"w")&&loaded(4)&&!loaded(3),"next spelling switches engine in the same TSF instance");
    check(key(VK_OEM_7)&&key(VK_RETURN)&&store->text==L"nhabcw'","hot update starts mixed pinyin without Tab");
    check(publish(L"bad.manifest")&&type(L"y")&&key(VK_RETURN)&&loaded(4),"invalid release keeps working engine");
    check(publish(L"missing.manifest")&&type(L"z")&&key(VK_RETURN)&&loaded(4),"missing binary keeps working engine");
    check(publish(L"first.manifest")&&type(L"x")&&key(VK_RETURN)&&loaded(3)&&!loaded(4),"rollback without reactivation");
    check(store->text==L"nhabcw'yzx","no lost or duplicated characters");
    // A fresh prompt, with no ordinary typing since publication, must see
    // the new version even when the user never types a Latin letter.
    BYTE saved[256]={},pressed[256]={};
    if(!GetKeyboardState(saved))return 17;
    memcpy(pressed,saved,sizeof(saved));pressed[VK_SHIFT]|=0x80;
    if(!publish(L"retry.manifest")||!SetKeyboardState(pressed))return 17;
    BOOL consumed=FALSE;
    keys->OnTestKeyDown(ctx.Get(),VK_OEM_COMMA,0,&consumed);
    SetKeyboardState(saved);
    check(loaded(4)&&!loaded(3),"opening '<' refreshes before a command owns the editor");
    check(type(L"n")&&key(VK_TAB)&&!key(VK_OEM_7),"Tab switches to initials");
    key(VK_ESCAPE);
    check(type(L"n")&&!key(VK_OEM_7),"manual initials persist for the next spelling");
    key(VK_ESCAPE);
    check(type(L"n")&&key(VK_TAB)&&key(VK_OEM_7),"Tab switches back to mixed pinyin");
    key(VK_ESCAPE);
    // Exercise the published core through the key sink in this disposable
    // directory. The draft never submits a request or changes the desktop.
    ComPtr<ITfLangBarItemMgr> bar;
    VERIFY(mgr.As(&bar));
    auto indicator=[&](){
      ComPtr<ITfLangBarItem> item;ComPtr<ITfLangBarItemButton> button;
      TF_LANGBARITEMINFO info={};
      if(SUCCEEDED(bar->GetItem(GUID_LBI_INPUTMODE,&item))&&item&&SUCCEEDED(item->GetInfo(&info))&&
         info.clsidService==CLSID_Eevee&&info.guidItem==GUID_LBI_INPUTMODE&&
         (info.dwStyle&TF_LBI_STYLE_BTN_BUTTON))item.As(&button);
      return button;
    };
    auto shows=[&](LPCWSTR text){
      auto b=indicator();if(!b)return false;
      BSTR label=nullptr,tooltip=nullptr;HICON glyph=nullptr;
      DWORD status=0;
      bool ok=SUCCEEDED(b->GetText(&label))&&label&&wcscmp(label,text)==0&&
              SUCCEEDED(b->GetTooltipString(&tooltip))&&tooltip&&wcsstr(tooltip,text)&&
              SUCCEEDED(b->GetStatus(&status))&&!status&&SUCCEEDED(b->GetIcon(&glyph))&&glyph;
      if(glyph)DestroyIcon(glyph);SysFreeString(label);SysFreeString(tooltip);return ok;
    };
    auto clickMode=[&](){
      auto b=indicator();RECT rect={};
      return b&&b->OnClick(TF_LBI_CLK_LEFT,{},&rect)==S_OK;
    };
    check(shows(L"中"),"native mode indicator registered in the TSF language bar");
    check(clickMode()&&shows(L"英")&&!key('N'),"mode icon switches to English passthrough");
    check(clickMode()&&shows(L"中")&&key('N')&&key(VK_ESCAPE),"mode icon switches back to Chinese");
    store->replace(L"",0,0);
    // Exercise the newly published engine through its TSF sink. A host may
    // only test pass-through modifiers, or may deliver both callbacks.
    auto shiftEvent=[&](int vk,bool down,bool deliver=false,bool ctrl=false){
      BYTE state[256]={};
      if(down)state[VK_SHIFT]=state[vk==VK_RSHIFT?VK_RSHIFT:VK_LSHIFT]=0x80;
      if(ctrl)state[VK_CONTROL]=state[VK_LCONTROL]=0x80;
      if(!SetKeyboardState(state))return false;
      LPARAM bits=1|((vk==VK_RSHIFT?0x36:0x2a)<<16);
      if(!down)bits|=0xc0000000u;
      BOOL used=TRUE;
      auto hr=down?keys->OnTestKeyDown(ctx.Get(),vk,bits,&used):keys->OnTestKeyUp(ctx.Get(),vk,bits,&used);
      if(FAILED(hr)||used)return false;
      if(!deliver)return true;
      used=TRUE;
      hr=down?keys->OnKeyDown(ctx.Get(),vk,bits,&used):keys->OnKeyUp(ctx.Get(),vk,bits,&used);
      return SUCCEEDED(hr)&&!used;
    };
    auto tap=[&](int vk,bool deliver=false){return shiftEvent(vk,true,deliver)&&shiftEvent(vk,false,deliver);};
    auto caps=[&](bool on){
      BYTE state[256]={};state[VK_CAPITAL]=on?1:0;
      return SetKeyboardState(state)&&!key(VK_CAPITAL);
    };
    check(shiftEvent(VK_SHIFT,true)&&shows(L"中")&&shiftEvent(VK_SHIFT,false)&&shows(L"中"),
          "test-only Shift passes through without switching on release");
    check(tap(VK_LSHIFT,true)&&shows(L"中")&&tap(VK_RSHIFT,true)&&shows(L"中")&&key('N')&&key(VK_ESCAPE),
          "left and right Shift keep pinyin across test and delivery");
    check(shiftEvent(VK_SHIFT,true)&&!key('A')&&shiftEvent(VK_SHIFT,false)&&shows(L"中")&&!candidateWindow(),
          "Shift+letter types uppercase without a language toggle");
    check(shiftEvent(VK_SHIFT,true)&&!key('1')&&shiftEvent(VK_SHIFT,false)&&shows(L"中")&&
          shiftEvent(VK_SHIFT,true)&&!key(VK_LEFT)&&shiftEvent(VK_SHIFT,false)&&shows(L"中"),
          "shifted punctuation and selection shortcuts preserve input mode");
    check(shiftEvent(VK_SHIFT,true,false,true)&&shiftEvent(VK_SHIFT,false)&&shows(L"中")&&
          shiftEvent(VK_SHIFT,true)&&!key(VK_CONTROL)&&shiftEvent(VK_SHIFT,false)&&shows(L"中"),
          "Ctrl+Shift in either order never counts as a solo tap");
    check(shiftEvent(VK_SHIFT,true)&&SUCCEEDED(keys->OnSetFocus(FALSE))&&SUCCEEDED(keys->OnSetFocus(TRUE))&&
          shiftEvent(VK_SHIFT,false)&&shows(L"中"),"Shift across focus changes keeps the language");
    check(caps(true)&&!key('A')&&!modified('B')&&!candidateWindow()&&caps(false)&&shows(L"中")&&key('N')&&key(VK_ESCAPE),
          "Caps Lock and Shift+Caps pass letters to the host, then restore pinyin");
    auto ctrlSpace=[&](){return modified(VK_SPACE,VK_CONTROL);};
    check(ctrlSpace()&&tap(VK_LSHIFT)&&shows(L"英")&&tap(VK_RSHIFT,true)&&shows(L"英")&&
          caps(true)&&!key('A')&&caps(false)&&!key('N')&&shows(L"英")&&ctrlSpace()&&shows(L"中"),
          "Shift taps and Caps Lock round trip preserve English direct input");
    check(type(L"abc")&&tap(VK_SHIFT)&&store->text.empty()&&shows(L"中")&&
          ctrlSpace()&&store->text==L"abc"&&shows(L"英")&&ctrlSpace()&&shows(L"中"),
          "only Ctrl+Space commits a pending spelling as literal text and switches mode");
    store->replace(L"",0,0);
    check(type(L"xyz")&&caps(true)&&store->text==L"xyz"&&!key('A')&&caps(false)&&shows(L"中"),
          "Caps Lock keeps the spelling without leaking a candidate");
    store->replace(L"",0,0);
    if(!privileged()){
      check(shiftEvent(VK_SHIFT,true)&&key(VK_OEM_COMMA)&&shiftEvent(VK_SHIFT,false)&&candidateWindow()&&
            caps(true)&&key('A')&&modified('B')&&caps(false)&&modified(VK_RETURN,VK_CONTROL)&&store->text==L"<Ab>"&&
            shows(L"中"),"command opener keeps mode and Caps Lock types literal draft letters");
      store->replace(L"",0,0);
      check(less()&&tap(VK_SHIFT)&&ctrlSpace()&&key('X')&&tap(VK_RSHIFT,true)&&ctrlSpace()&&type(L"nh")&&key('1')&&
            modified(VK_RETURN,VK_CONTROL)&&store->text==L"<x你好>"&&shows(L"中"),
            "Ctrl+Space switches a draft independently while Shift taps do nothing");
      store->replace(L"",0,0);
    }
    if(!SetKeyboardState(neutral))return 17;
    check(!modified('T',VK_CONTROL)&&key('N')&&!modified('T',VK_CONTROL)&&!candidateWindow()&&store->text.empty(),
          "Ctrl+T passes through both at rest and during composition without committing");
    check(!modified(VK_SPACE)&&shows(L"中"),"Shift+Space is no longer a language switch");
    auto preserved=[&](){
      BOOL used=FALSE;
      return SUCCEEDED(keys->OnPreservedKey(ctx.Get(),EeveeLanguageKey,&used))&&used;
    };
    BOOL spaceUp=FALSE;
    check(test->languageKey&&preserved()&&preserved()&&shows(L"英")&&
      SUCCEEDED(keys->OnKeyUp(ctx.Get(),VK_SPACE,0,&spaceUp))&&spaceUp&&preserved()&&shows(L"中")&&
      SUCCEEDED(keys->OnKeyUp(ctx.Get(),VK_SPACE,0,&spaceUp)),"TSF preserved Ctrl+Space switches once per press");
    check(preserved()&&modified(VK_SPACE,VK_CONTROL)&&shows(L"英")&&modified(VK_SPACE,VK_CONTROL)&&shows(L"中"),
          "a raw Ctrl+Space paired with a preserved key cannot toggle twice");
    BYTE heldCtrl[256]={};heldCtrl[VK_CONTROL]=heldCtrl[VK_LCONTROL]=0x80;
    if(!SetKeyboardState(heldCtrl))return 17;
    check(!key(VK_CONTROL)&&key(VK_SPACE)&&shows(L"英")&&key(VK_SPACE)&&shows(L"中"),
          "two distinct space presses while Ctrl stays down toggle twice");
    if(!SetKeyboardState(neutral))return 17;
    check(modified(VK_SPACE,VK_CONTROL)&&!key('A')&&!key(VK_OEM_COMMA)&&!modified(VK_OEM_PERIOD),
          "Ctrl+Space switches to English and leaves letters and punctuation alone");
    check(shows(L"英"),"keyboard switch refreshes the mode indicator");
    check(modified(VK_SPACE,VK_CONTROL,1L<<30)&&shows(L"英"),"holding Ctrl+Space does not toggle repeatedly");
    if(!privileged()){
      ComPtr<ITfCompartmentMgr> compartments;
      ComPtr<ITfCompartment> gate;
      VERIFY(ctx.As(&compartments));
      VERIFY(compartments->GetCompartment(GUID_COMPARTMENT_KEYBOARD_DISABLED,&gate));
      VARIANT block={};block.vt=VT_I4;block.lVal=1;
      VERIFY(gate->SetValue(keyboardClient,&block));
      check(!less()&&!candidateWindow(),"disabled fields reject commands even in English");
      block.lVal=0;VERIFY(gate->SetValue(keyboardClient,&block));
      check(less()&&!modified('T',VK_CONTROL)&&key('N')&&!modified('T',VK_CONTROL)&&
            candidateWindow()&&key(VK_ESCAPE)&&!candidateWindow()&&store->text.empty(),
            "Ctrl+T passes through the prompt and its pinyin candidates without submitting");
      check(less()&&candidateWindow()&&modified('G',VK_CONTROL)&&modified(VK_OEM_PERIOD)&&key(VK_RETURN)&&
            key(VK_ESCAPE)&&!candidateWindow()&&!key('A')&&store->text.empty(),
            "English '<' opens a draft, empty actions stay local, Escape restores passthrough");
      check(less()&&type(L"nh")&&key('1')&&store->text.empty()&&modified(VK_RETURN,VK_CONTROL)&&
            store->text==L"<你好>"&&!candidateWindow()&&!key('A'),
            "English draft accepts Chinese candidates and literal commit without changing language");
      store->replace(L"",0,0);
      check(less()&&type(L"nh")&&key(VK_NEXT)&&key(VK_ESCAPE)&&!key('A')&&store->text.empty(),
            "English draft supports candidate paging and cancellation");
      check(less()&&less()&&key(VK_RETURN)&&key(VK_ESCAPE)&&candidateWindow()&&key(VK_ESCAPE)&&
            !candidateWindow()&&!key('A')&&store->text.empty(),"English double '<' opens a child and Escape unwinds one level");
      check(less()&&modified(VK_RETURN,VK_CONTROL)&&store->text==L"<"&&!candidateWindow()&&!key('A'),
            "English empty draft literal shortcut inserts one less-than");
    }else check(!less(),"elevated English host rejects commands");
    check(shows(L"英"),"English command retains its host mode icon");
    check(modified(VK_SPACE,VK_CONTROL)&&key('N')&&key(VK_ESCAPE)&&shows(L"中"),"Ctrl+Space restores Chinese after an English command");
    if(!errors){
      store->replace(L"",0,0);
      bool started=reloadProfile.setting(L"ShortcutsV1",REG_SZ,TestShortcutHive::profile,sizeof(TestShortcutHive::profile));
      check(started,"custom shortcuts are written only to this test process's temporary profile");
      if(started){
        pump(300);
        check(!key(VK_CONTROL)&&!test->languageKey&&!preserved()&&!modified(VK_SPACE,VK_CONTROL)&&shows(L"中"),"old Ctrl+Space binding is inactive");
        auto ctrlL=[&](){return modified('L',VK_CONTROL);};
        check(type(L"abc")&&tap(VK_LSHIFT)&&store->text.empty()&&ctrlL()&&store->text==L"abc"&&shows(L"英")&&!key('N'),
              "live Ctrl+L switches a pending host spelling to English without losing letters");
        store->replace(L"",0,0);
        check(modified('L',VK_CONTROL,1L<<30)&&shows(L"英")&&tap(VK_RSHIFT,true)&&shows(L"英"),
              "repeated Ctrl+L and bare Shift cannot toggle English");
        if(!privileged()){
          check(!less()&&!candidateWindow(),"old command opener is inactive");
          check(key(VK_F8)&&candidateWindow(),"live F8 opens a prompt in English");
          check(key(VK_F8)&&key(VK_F9)&&candidateWindow()&&key(VK_F8)&&key(VK_RETURN)&&key(VK_F9)&&candidateWindow()&&store->text.empty(),
                "custom open and cancel keys also enter and leave one nested level");
          check(!key(VK_ESCAPE)&&candidateWindow(),"old cancel key leaves the prompt open");
          check(key(VK_F9)&&!candidateWindow()&&shows(L"英")&&store->text.empty(),
                "live F9 cancels without committing or changing host language");
          check(key(VK_F8)&&!ctrlSpace()&&!preserved()&&ctrlL()&&key('X')&&ctrlL()&&
                type(L"ab")&&!ctrlSpace()&&ctrlL()&&key('Y')&&ctrlL()&&type(L"nh")&&key('1')&&
                modified(VK_RETURN,VK_CONTROL)&&store->text==L"<xaby你好>"&&shows(L"英")&&!key('N'),
                "only Ctrl+L toggles draft input, including pending spelling, preserving host language");
          store->replace(L"",0,0);
        }else check(!key(VK_F8),"custom command key respects elevated host restrictions");
        check(ctrlL()&&shows(L"中"),"live Ctrl+L switches back to Chinese");
      }
      check(reloadProfile.setting(L"ShortcutsV1",REG_SZ,nullptr,0),"clear only the temporary shortcut value");
    }
    if(!errors){
      pump(300);
      check(!key(VK_CONTROL)&&test->languageKey&&!modified('L',VK_CONTROL)&&modified(VK_SPACE,VK_CONTROL)&&shows(L"英"),
            "original Ctrl+Space works again in the same TSF instance");
      if(!privileged())check(!key(VK_F8)&&less()&&candidateWindow()&&key(VK_ESCAPE)&&!candidateWindow(),
                             "original opener and cancel keys work after profile restoration");
      check(modified(VK_SPACE,VK_CONTROL)&&shows(L"中")&&store->text.empty()&&loaded(4),
            "shortcut changes preserve the text store and loaded engine");
    }
    tip->Deactivate();keys.Reset();tip.Reset();f.Reset();
    check(!indicator()&&!test->languageKey,"mode indicator and Ctrl+Space removed on detach");
    check(ready()==S_OK&&!loaded(3)&&!loaded(4),"clean detach");
    check(reloadProfile.restore(),"original HKCU restored and only the temporary hive removed");
    mgr->SetFocus(nullptr);doc->Pop(TF_POPF_ALL);ctx.Reset();doc.Reset();mgr->Deactivate();
    return errors?1:0;
  }
  check(type(L"ni")&&key(VK_OEM_7)&&type(L"hao")&&key(VK_ESCAPE),"fresh activation defaults to mixed pinyin");
  if(argc==3&&!wcscmp(argv[2],L"default-pinyin")){
    check(type(L"nihaosj")&&key(VK_ESCAPE)&&type(L"srf")&&key(VK_ESCAPE)&&
          type(L"woxiangqly")&&key(VK_ESCAPE),"accept mixed and abbreviated spellings without Tab");
    tip->Deactivate();keys.Reset();tip.Reset();f.Reset();
    mgr->SetFocus(nullptr);doc->Pop(TF_POPF_ALL);ctx.Reset();doc.Reset();mgr->Deactivate();
    return errors?1:0;
  }
  // Existing shortcut and ranking fixtures intentionally use initials.
  check(type(L"w")&&key(VK_TAB)&&key(VK_ESCAPE),"enable initials for abbreviation fixtures");
  // Use a simulated clock, independent of desktop FPS or focus.
  auto cycles=[](int period){
    BuddyMotion b;int travel=0;
    for(int t=0;t<5120;t+=16){
      int before=b.tail;
      if(t%period==0)b.press(1000+t);else b.advance(1000+t);
      travel+=abs(b.tail-before);
    }
    return double(travel)/(2*BuddyMotion::steps);
  };
  auto slow=cycles(320),normal=cycles(160),fast=cycles(80);
  printf("Measured tail cycles in 5.12 seconds: %.2f / %.2f / %.2f\n",slow,normal,fast);
  check(slow>4&&normal>slow+1&&fast>normal+2&&fast<16.5,"typing faster speeds up the tail within bounds");
  BuddyMotion motion;
  motion.press(1000);motion.press(1080);motion.press(1160);
  motion.advance(1350);
  bool swings=motion.tail>=5;
  motion.advance(1990);int before=motion.tail;motion.press(1990);motion.advance(1990);
  check(swings&&before<=3&&motion.tail==before,"tail eases home and resumes without jumping");
  motion.advance(3000);
  check(motion.tail==0&&!motion.lastPress,"tail settles within a second");
  BuddyMotion idle;idle.advance(1000);auto blink=idle.blinkAt;idle.earAt=blink+3500;idle.firstEar=false;
  idle.press(blink-130);idle.advance(blink+80);
  bool closed=idle.lid==3&&idle.tail>0;
  idle.press(blink+100);idle.advance(blink+200);
  check(closed&&idle.lid==0&&idle.blinkAt>blink+2200,"blink closes and opens independently during typing");
  idle.advance(blink+1400);
  check(idle.tail==0&&idle.delay(blink+1400)>500,"idle timer sleeps until the next blink");
  BuddyMotion ears;ears.advance(1000);
  auto when=ears.earAt;
  check(when>=2500&&when<3700,"initial idle ear twitch is delayed and bounded");
  ears.blinkAt=when+7000;
  check(ears.delay(when-400)==400,"idle clock wakes for whichever gesture is next");
  ears.advance(when+82);int firstEar=ears.ear;
  ears.advance(when+292);int rebound=ears.ear;
  ears.advance(when+365);
  check(abs(firstEar)==5&&abs(rebound)==2&&ears.ear==0&&ears.delay(when+365)>=3500,
        "ear flick rebounds and rests between twitches");
  ears.advance(ears.earAt+82);
  check(ears.ear==-firstEar,"successive ear twitches alternate sides");
  BuddyMotion typing;typing.press(2000);typing.press(2380);typing.press(2750);
  check(!typing.nodAt,"slow letters do not keep bobbing the head");
  typing.press(2850);typing.press(2950);typing.advance(3090);
  check(typing.nod==8&&typing.glint>0&&typing.tail>0,"quick burst nods over the ruff while wagging");
  typing.press(3130);typing.press(3220);
  check(typing.nodAt==2950&&typing.glint==4,"star accent peaks after the nod without retriggering");
  typing.advance(3470);typing.press(3480);
  check(!typing.nodAt&&!typing.glint&&!typing.nod,"nod settles during its cooldown");
  typing.press(4390);typing.press(4490);typing.press(4590);
  check(typing.nodAt==4590,"a later typing burst can trigger another nod");
  PawHop hop;
  hop.press(1000);hop.press(1070);
  check(hop.lift(1000)==0&&hop.lift(1120)==5&&hop.lift(1240)==0&&hop.lift(1280)>0&&
        !hop.active(1320)&&hop.lift(1500)==0,"paw hop coalesces key repeats and returns to rest");
  check(!key(VK_F2)&&!key('4'),"unrelated keys pass through");
  bool confirmed=type(L"nh")&&key(VK_SPACE);
  for(int i=0;i<60&&store->text.empty();i++)pump(20);
  check(confirmed&&store->text==L"你好","TSF insert at selection");
  keys->OnSetFocus(FALSE);keys->OnSetFocus(TRUE);
  store->a=0;store->b=(LONG)store->text.size();store->sink->OnSelectionChange();
  check(type(L"wx")&&key('2')&&store->text==L"我想","replace selected text with second choice");
  check(type(L"abc")&&key(VK_BACK)&&key(VK_RETURN)&&store->text==L"我想ab","raw and backspace");
  check(type(L"nh")&&key(VK_ESCAPE)&&store->text==L"我想ab","cancel");
  type(L"jh");keys->OnSetFocus(FALSE);check(!key(VK_SPACE)&&store->text==L"我想ab","focus change clears pending text");
  if(argc>2&&!wcscmp(argv[2],L"pins")){
    // Disposable test profile only. No desktop keyboard or mouse injection.
    keys->OnSetFocus(FALSE);keys->OnSetFocus(TRUE);store->replace(L"",0,0);
    check(type(L"clzqwhxhpq"),"start a pair");pump(680);
    auto w=candidateWindow();if(!w)return 19;
    auto px=[&](int dip){return MulDiv(dip,GetDpiForWindow(w),96);};
    auto hit=[&](int n){return MAKELPARAM(px(41)+n*px(16)+px(8),px(57));};
    auto pinned=[&](int n){
      UpdateWindow(w);auto dc=GetDC(w);
      COLORREF pixel=GetPixel(dc,px(41)+n*px(16)+px(7),px(69));
      ReleaseDC(w,dc);return pixel==RGB(0,144,114);
    };
    auto drag=[&](int start,int end){
      SendMessage(w,WM_LBUTTONDOWN,MK_LBUTTON,hit(start));
      SendMessage(w,WM_MOUSEMOVE,MK_LBUTTON,hit(end));
      SendMessage(w,WM_LBUTTONUP,0,hit(end));pump(550);
    };
    auto art=MAKELPARAM(px(330),px(146));
    SendMessage(w,WM_LBUTTONDOWN,MK_LBUTTON,art);SendMessage(w,WM_LBUTTONUP,0,art);
    SendMessage(w,WM_LBUTTONDOWN,MK_LBUTTON,art);SendMessage(w,WM_LBUTTONUP,0,hit(3));pump(50);
    check(store->text.empty()&&candidateWindow()==w,"Eevee art never selects a row on click or drag out");
    drag(9,8);
    check(store->text.empty()&&pinned(8)&&pinned(9)&&!pinned(7),"drag backwards pins a suffix without committing");
    check(key(VK_DOWN)&&key(VK_UP)&&key(VK_NEXT),"navigate while pinned");pump(630);
    check(pinned(8)&&pinned(9)&&key(VK_PRIOR),"paging preserves locked suffix");pump(120);
    SendMessage(w,WM_RBUTTONDOWN,0,hit(2));pump(500);
    check(pinned(2)&&pinned(8)&&!pinned(3),"right click adds a separate pin");
    SendMessage(w,WM_RBUTTONDOWN,0,hit(2));pump(500);
    check(!pinned(2)&&pinned(8),"right click toggles only one position");
    check(key(VK_F3),"clear all pins");pump(400);
    check(!pinned(2)&&!pinned(8)&&!pinned(9),"all positions released");
    check(key(VK_F2)&&key(VK_RIGHT)&&key(VK_RIGHT),"start a keyboard range");
    BYTE saved[256]={},down[256]={};GetKeyboardState(saved);CopyMemory(down,saved,sizeof(down));
    down[VK_SHIFT]=0x80;SetKeyboardState(down);bool extend=key(VK_RIGHT);SetKeyboardState(saved);
    check(extend&&key(VK_SPACE),"extend and lock keyboard range");pump(530);
    check(pinned(2)&&pinned(3)&&!pinned(1)&&!pinned(4)&&store->text.empty(),"keyboard range covers only intended positions");
    check(key(VK_F2)&&key(VK_ESCAPE)&&pinned(2),"cancel range preserves pins");
    check(key(VK_BACK),"edit spelling");pump(330);
    check(pinned(2)&&type(L"q"),"suffix edit keeps existing locks");pump(530);
    check(key(VK_SPACE),"commit pinned candidate");pump(250);
    check(store->text==L"除了足球我还喜欢排球","commit exactly once");
    keys->OnSetFocus(FALSE);keys->OnSetFocus(TRUE);store->replace(L"",0,0);
    type(L"clzqwhxhpq");pump(540);
    check(!pinned(2)&&!key(VK_F3),"no pins leaked to next composition");
    key(VK_ESCAPE);
  }else if(argc>2&&!wcscmp(argv[2],L"writing")){
    // Only our synthetic TSF context receives keys. SetKeyboardState changes
    // this test thread's modifier state, without sending desktop input.
    auto shifted=[&](int k,int modifier=VK_SHIFT){
      BYTE save[256]={},state[256]={};
      if(!GetKeyboardState(save))return false;
      memcpy(state,save,sizeof(state));state[modifier]|=0x80;
      if(!SetKeyboardState(state))return false;
      bool used=key(k);SetKeyboardState(save);return used;
    };
    auto reset=[&](){keys->OnSetFocus(FALSE);keys->OnSetFocus(TRUE);store->replace(L"",0,0);pump(50);};
    auto open=[&](){return shifted(VK_OEM_COMMA);};
    auto closePrompt=[&](){return shifted(VK_OEM_PERIOD);};
    reset();
    check(!closePrompt(),"standalone greater-than stays literal");
    check(open()&&open()&&key(VK_ESCAPE)&&candidateWindow()&&key(VK_ESCAPE)&&
          !candidateWindow()&&store->text.empty(),"double less-than opens a child without committing");
    check(open()&&shifted(VK_RETURN,VK_CONTROL)&&store->text==L"<","empty root literal shortcut types a less-than");
    reset();
    check(open()&&closePrompt()&&store->text.empty()&&candidateWindow(),"empty command remains editable");
    check(key(VK_ESCAPE)&&!candidateWindow(),"escape clears empty command");
    // Post to an inert test window on this queue. No clicks are injected into the desktop.
    auto outside=CreateWindowExW(0,L"STATIC",L"",0,0,0,0,0,HWND_MESSAGE,nullptr,GetModuleHandleW(nullptr),nullptr);
    auto clickAway=[&](){
      MSG msg={};
      if(!outside||!PostMessageW(outside,WM_LBUTTONDOWN,MK_LBUTTON,MAKELPARAM(3,4))||
         !PeekMessageW(&msg,outside,WM_LBUTTONDOWN,WM_LBUTTONDOWN,PM_REMOVE))return false;
      DispatchMessageW(&msg);
      return msg.hwnd==outside&&msg.message==WM_LBUTTONDOWN;
    };
    open();pump(45);
    if(auto empty=candidateWindow()){
      PostMessageW(empty,WM_LBUTTONDOWN,MK_LBUTTON,MAKELPARAM(62,65));
      PostMessageW(empty,WM_LBUTTONUP,0,MAKELPARAM(62,65));pump(40);
    }
    check(candidateWindow()&&clickAway(),"inside click retains blank prompt and outside click reaches host");
    pump(35);check(!candidateWindow()&&store->text.empty(),"same-field outside click closes empty command");
    open();type(L"x");key(VK_BACK);clickAway();pump(35);
    check(!candidateWindow(),"outside click after erasing final spelling closes prompt");
    open();key('9');clickAway();pump(35);
    check(candidateWindow()!=nullptr,"outside click preserves a typed draft");
    key(VK_BACK);clickAway();pump(35);check(!candidateWindow(),"outside click after erasing body closes prompt");
    open();key(VK_SPACE);keys->OnSetFocus(FALSE);pump(35);
    check(!candidateWindow(),"blank spaces do not pin an empty command");
    keys->OnSetFocus(TRUE);open();clickAway();type(L"x");pump(50);
    check(candidateWindow()&&key(VK_ESCAPE),"queued outside click cannot clear new spelling");
    open();clickAway();key(VK_ESCAPE);open();pump(40);
    check(candidateWindow()&&key(VK_ESCAPE),"stale outside click cannot close a reused window");
    if(outside)DestroyWindow(outside);
    check(open()&&type(L"nh")&&key(VK_SPACE),"compose a Chinese word into a prompt");
    pump(400);
    check(store->text.empty()&&candidateWindow(),"a prompt word never reaches the editor");
    check(closePrompt(),"submit a local prompt");
    check(key(VK_RETURN)&&store->text.empty(),"ignore confirmation during generation");
    pump(540);
    check(store->text.empty()&&candidateWindow(),"preview is uncommitted");
    check(key(VK_RETURN)&&store->text==L"风吹树梢\n月照小桥"&&!candidateWindow(),"insert a multiline answer exactly once");
    reset();
    check(open()&&type(L"scyssg")&&key(VK_SPACE),"select a full writing command");
    pump(380);
    check(shifted(VK_RETURN,VK_CONTROL)&&store->text==L"<生成一首诗歌>","writing candidates prefer actions to ordinary phrases");
    reset();
    check(open()&&type(L"scyssg")&&closePrompt(),"send a pending spelling");
    pump(560);
    check(key(VK_BACK)&&candidateWindow()&&store->text.empty(),"backspace edits the uncommitted prompt");
    check(closePrompt(),"regenerate edited prompt");pump(550);
    check(key(VK_RETURN)&&store->text==L"微光\n\n花开","preserve empty verse line");
    reset();open();type(L"scyssg");closePrompt();pump(55);
    check(key(VK_ESCAPE),"cancel before an answer arrives");pump(360);
    check(!candidateWindow()&&store->text.empty(),"late result cannot reopen or commit");
    open();type(L"scyssg");closePrompt();pump(45);
    auto card=candidateWindow();
    keys->OnSetFocus(FALSE);pump(550);
    check(card&&candidateWindow()==card&&store->text.empty()&&(GetWindowLongW(card,GWL_EXSTYLE)&WS_EX_TOPMOST),
          "loss of focus during generation retains a floating, uncommitted result");
    if(card){
      auto point=[&](int x,int y){auto dpi=GetDpiForWindow(card);return MAKELPARAM(MulDiv(x,dpi,96),MulDiv(y,dpi,96));};
      SendMessage(card,WM_LBUTTONDOWN,MK_LBUTTON,point(66,65));
      SendMessage(card,WM_LBUTTONUP,0,point(66,65));
      check(candidateWindow()==card&&store->text.empty(),"click in preview text does not dismiss or insert");
    }
    ComPtr<ITfDocumentMgr> second;ComPtr<ITfContext> alt;ComPtr<Store> other;other.Attach(new Store);
    VERIFY(mgr->CreateDocumentMgr(&second));
    VERIFY(second->CreateContext(id,0,other.Get(),&alt,&cookie));VERIFY(second->Push(alt.Get()));
    VERIFY(mgr->SetFocus(second.Get()));keys->OnSetFocus(FALSE);
    ctx.Swap(alt);
    check(!key(VK_RETURN)&&store->text.empty()&&other->text.empty(),"enter in a different editor cannot accept a floating result");
    check(type(L"abc")&&key(VK_RETURN)&&other->text==L"abc"&&store->text.empty()&&candidateWindow()==card,
          "another editor on the same thread keeps its normal TSF input");
    check(open()&&type(L"tag"),"second editor accepts an independent command");
    auto draft=candidateWindow(card);
    keys->OnSetFocus(FALSE);pump(85);
    RECT firstRect={},secondRect={},intersection={};
    check(card&&draft&&IsWindowVisible(card)&&IsWindowVisible(draft)&&GetWindowRect(card,&firstRect)&&
          GetWindowRect(draft,&secondRect)&&!IntersectRect(&intersection,&firstRect,&secondRect),
          "separate floating cards at the same caret do not overlap");
    keys->OnSetFocus(TRUE);
    check(shifted(VK_RETURN,VK_CONTROL)&&other->text==L"abc<tag>"&&store->text.empty()&&
          !IsWindowVisible(draft)&&IsWindowVisible(card),"committing a second draft preserves the first preview");
    check(open(),"second editor opens a blank card");
    keys->OnSetFocus(FALSE);pump(45);
    check(IsWindowVisible(card)&&!candidateWindow(card),"focus loss dismisses only the blank sibling");
    ctx.Swap(alt);VERIFY(mgr->SetFocus(doc.Get()));keys->OnSetFocus(TRUE);pump(40);
    check(key(VK_RETURN)&&store->text==L"微光\n\n花开"&&!candidateWindow(),"return to the original editor to commit exactly once");
    second->Pop(TF_POPF_ALL);alt.Reset();second.Reset();
    reset();open();type(L"scyssg");closePrompt();
    auto first=candidateWindow();
    check(open()&&key('9')&&closePrompt(),"same editor starts a second command during generation");
    auto next=candidateWindow(first);
    keys->OnSetFocus(FALSE);pump(620);keys->OnSetFocus(TRUE);
    check(first&&next&&IsWindowVisible(first)&&IsWindowVisible(next)&&store->text.empty(),
          "multiple pending cards finish independently while detached");
    check(key(VK_RETURN)&&store->text==L"意外输入"&&IsWindowVisible(first)&&!IsWindowVisible(next),
          "only the second answer is committed to the same editor");
    check(!key(VK_RETURN)&&IsWindowVisible(first),"enter cannot accidentally accept a parked sibling");
    if(first){
      RECT r={};GetClientRect(first,&r);int dpi=GetDpiForWindow(first);
      auto pt=MAKELPARAM(r.right-MulDiv(64,dpi,96),r.bottom-MulDiv(26,dpi,96));
      SendMessage(first,WM_LBUTTONDOWN,MK_LBUTTON,pt);SendMessage(first,WM_LBUTTONUP,0,pt);
      pump(50);
    }
    check(key(VK_RETURN)&&store->text==L"意外输入微光\n\n花开"&&!candidateWindow(),
          "return button restores the independent earlier answer");
    reset();open();type(L"tag");first=candidateWindow();
    keys->OnSetFocus(FALSE);keys->OnSetFocus(TRUE);key(VK_SHIFT);
    check(open()&&key('8'),"same editor can open another draft after focus loss");
    next=candidateWindow(first);keys->OnSetFocus(FALSE);pump(85);
    check(next&&first&&IsWindowVisible(first)&&IsWindowVisible(next),"multiple drafts survive focus loss");
    if(next)SendMessageW(next,WM_CLOSE,0,0);
    check(first&&IsWindowVisible(first)&&!candidateWindow(first),"closing one draft leaves the other visible");
    if(first)SendMessageW(first,WM_CLOSE,0,0);
    keys->OnSetFocus(TRUE);
    reset();open();type(L"tag");keys->OnSetFocus(FALSE);pump(180);
    check(candidateWindow()&&store->text.empty(),"unconfirmed draft survives focus loss");
    keys->OnSetFocus(TRUE);
    check(shifted(VK_RETURN,VK_CONTROL)&&store->text==L"<tag>","restore unfinished spelling on return");
    reset();open();type(L"scyssg");closePrompt();pump(570);
    card=candidateWindow();keys->OnSetFocus(FALSE);pump(120);
    check(card&&candidateWindow()==card&&store->text.empty(),"completed preview stays visible across focus changes");
    if(card){
      RECT rect={};GetClientRect(card,&rect);
      auto dpi=GetDpiForWindow(card);auto close=MAKELPARAM(rect.right-MulDiv(20,dpi,96),MulDiv(20,dpi,96));
      SendMessage(card,WM_LBUTTONDOWN,MK_LBUTTON,close);SendMessage(card,WM_LBUTTONUP,0,close);
    }
    check(!candidateWindow()&&store->text.empty(),"close floating card without committing");
    reset();open();type(L"scyssg");key(VK_SPACE);pump(430);
    auto actionClick=[&](){
      auto target=candidateWindow();if(!target)return;
      RECT rect={};GetClientRect(target,&rect);int dpi=GetDpiForWindow(target);
      auto click=MAKELPARAM(rect.right-MulDiv(64,dpi,96),rect.bottom-MulDiv(26,dpi,96));
      SendMessage(target,WM_LBUTTONDOWN,MK_LBUTTON,click);
      SendMessage(target,WM_LBUTTONUP,0,click);
    };
    actionClick();pump(540);actionClick();pump(80);
    check(!candidateWindow()&&store->text==L"微光\n\n花开","mouse generation and insertion verify the original TSF document");
    if(candidateWindow())key(VK_ESCAPE);
    reset();open();type(L"tag");
    check(shifted(VK_RETURN,VK_CONTROL)&&store->text==L"<tag>","literal bracket fallback");
    reset();open();type(L"w");key(VK_BACK);
    check(candidateWindow()&&key(VK_BACK)&&!candidateWindow(),"backspace edits spelling before leaving command");
    reset();open();type(L"scyssg");closePrompt();pump(545);
    auto ask=[&](){
      auto w=candidateWindow();if(!w)return;
      auto dpi=GetDpiForWindow(w);
      auto at=MAKELPARAM(MulDiv(152,dpi,96),MulDiv(21,dpi,96));
      SendMessageW(w,WM_LBUTTONDOWN,MK_LBUTTON,at);SendMessageW(w,WM_LBUTTONUP,0,at);
      pump(60);
    };
    ask();check(type(L"tag")&&key(VK_ESCAPE)&&candidateWindow(),"follow-up Escape restores the original preview");
    check(shifted(VK_RETURN,VK_CONTROL)&&key('9')&&closePrompt(),"Ctrl+Enter starts a follow-up without inserting");
    pump(560);
    ask();check(type(L"nh")&&key(VK_SPACE),"follow-up button opens another Chinese composition");
    pump(360);closePrompt();keys->OnSetFocus(FALSE);pump(550);keys->OnSetFocus(TRUE);
    check(store->text.empty()&&key(VK_RETURN)&&store->text==L"风吹树梢\n月照小桥"&&!candidateWindow(),
          "follow-up chain across focus changes inserts only the final answer");
    reset();open();type(L"scyssg");closePrompt();pump(550);ask();
    keys->OnSetFocus(FALSE);pump(85);keys->OnSetFocus(TRUE);
    check(key(VK_RETURN)&&store->text==L"微光\n\n花开","blank follow-up losing focus preserves original answer");
    reset();
    wstring longText=L"截去"+wstring(1998,L'远')+L"近处";
    store->replace(longText,LONG(longText.size()),LONG(longText.size()));
    check(type(L"czqw")&&shifted('G',VK_CONTROL),"request expanded manual context in a TSF store");
    pump(460);
    check(key(VK_SPACE)&&store->text==longText+L"长前文完整","expanded foreground prefix crosses the pipe intact");
  }else if(argc>2&&!wcscmp(argv[2],L"streaming")){
    // Isolated CHECK broker only. The final reply is deliberately 960 ms late.
    auto eventName=L"Local\\EEVEE.TestStream."+to_wstring(GetCurrentProcessId());
    auto marker=CreateEventW(nullptr,FALSE,FALSE,eventName.c_str());
    if(!marker)return 19;
    auto start=[&](bool manual,bool batch=false){
      keys->OnSetFocus(FALSE);keys->OnSetFocus(TRUE);store->replace(L"",0,0);
      check(type(batch?L"llms":L"llcs"),"start streaming composition");
      pump(180);
      if(manual){
        BYTE save[256]={},state[256]={};
        GetKeyboardState(save);memcpy(state,save,sizeof(state));state[VK_CONTROL]|=0x80;
        SetKeyboardState(state);bool ok=key('G');SetKeyboardState(save);
        check(ok,"request manual stream");
      }
      auto until=GetTickCount64()+3300;
      bool arrived=false;
      while(GetTickCount64()<until){
        if(WaitForSingleObject(marker,0)==WAIT_OBJECT_0){arrived=true;break;}
        pump(12);
      }
      check(arrived,"broker sent first row");
      pump(165);
    };
    start(false);
    check(key(VK_SPACE)&&store->text==L"流式首条","space selects first automatic result before completion");
    start(true);
    check(key('1')&&store->text==L"流式首条","manual streamed first candidate immediately selectable");
    pump(1060);
    check(store->text==L"流式首条"&&!candidateWindow(),"late final cannot duplicate a commit");
    start(true);
    auto w=candidateWindow();pump(1100);
    check(w&&candidateWindow()==w&&key('7')&&store->text==L"原句乙","seventh result arrives on the same popup");
    start(true,true);
    check(key('6')&&store->text==L"原句甲","back-to-back pipe messages stay separate");
    start(true);key(VK_ESCAPE);pump(1070);
    check(store->text.empty()&&!candidateWindow(),"escape cancels the remaining stream");
    start(true);key('M');pump(1060);
    check(key(VK_RETURN)&&store->text==L"llcsm","a new letter invalidates a streaming spelling");
    start(true);keys->OnSetFocus(FALSE);pump(1070);
    check(!candidateWindow()&&store->text.empty(),"focus loss discards the late page");
    CloseHandle(marker);
  }else if(argc>2&&!wcscmp(argv[2],L"readings")){
    // Run only with the isolated CHECK broker's readings fixture.
    auto start=[&](){
      keys->OnSetFocus(FALSE);keys->OnSetFocus(TRUE);store->replace(L"",0,0);
      check(type(L"qwnb"),"start sparse page");pump(540);
    };
    start();
    auto w=candidateWindow();if(!w)return 19;
    auto px=[&](int dip){return MulDiv(dip,GetDpiForWindow(w),96);};
    RECT first={};GetWindowRect(w,&first);
    check(first.bottom-first.top==px(316),"two extra slots have fixed height");
    check(key('4')&&store->text.empty()&&candidateWindow()==w,"empty fourth slot cannot commit");
    check(key('6')&&store->text==L"原句甲","6 commits first unfiltered reading");
    start();
    check(key('7')&&store->text==L"原句乙","7 commits second unfiltered reading");
    start();
    check(key(VK_DOWN)&&key(VK_DOWN)&&key(VK_SPACE)&&store->text==L"原句甲","arrow keys skip empty slots");
    start();
    check(key(VK_NEXT),"request fresh page");pump(480);
    check(key(VK_PRIOR),"return to cached page");pump(90);
    w=candidateWindow();if(!w)return 19;
    auto target=MAKELPARAM(px(55),px(40+6*34+17));
    SendMessageW(w,WM_LBUTTONDOWN,MK_LBUTTON,target);
    SendMessageW(w,WM_LBUTTONUP,0,target);pump(120);
    check(store->text==L"原句乙","click on restored seventh row");
    start();
    check(key(VK_SPACE)&&store->text==L"前往南部","space keeps the regular first candidate");
  }else if(argc>2&&!wcscmp(argv[2],L"stable")){
    // Only run against an isolated broker and disposable learning store.
    keys->OnSetFocus(FALSE);keys->OnSetFocus(TRUE);store->replace(L"",0,0);
    check(type(L"j"),"start stable popup");pump(380);
    auto w=candidateWindow();if(!w)return 19;
    RECT first={};GetWindowRect(w,&first);
    auto px=[&](int n){return MulDiv(n,GetDpiForWindow(w),96);};
    bool stable=first.bottom-first.top==px(248)||first.bottom-first.top==px(316);
    auto inspect=[&](){
      RECT rect={};
      if(w!=candidateWindow()||!GetWindowRect(w,&rect)||!EqualRect(&first,&rect))stable=false;
    };
    check(key('T'),"edit after the first page is visible");inspect();
    auto hit=MAKELPARAM(px(49),px(56));
    SendMessageW(w,WM_LBUTTONDOWN,MK_LBUTTON,hit);
    SendMessageW(w,WM_LBUTTONUP,0,hit);
    check(store->text.empty()&&candidateWindow()==w,"old visual page cannot be clicked");
    for(wchar_t c:wstring(L"WSYQCFM")){
      pump(125);inspect();check(key(c),"continue composition");inspect();
    }
    pump(400);inspect();
    check(key(VK_BACK),"backspace with an existing page");inspect();pump(230);inspect();
    check(key('M')&&key(VK_SPACE),"queue commit for latest spelling");
    for(int i=0;i<80&&store->text.empty();++i)pump(20);
    check(stable,"one stable popup through transient, empty and full results");
    check(store->text==L"今天晚上一起吃饭吗？"&&!candidateWindow(),"queued commit never uses the old spelling");
  }else if(argc>2&&!wcscmp(argv[2],L"paging")){
    // Only run this option with an isolated broker, since it commits choices.
    auto start=[&](wstring spelling){
      keys->OnSetFocus(FALSE);keys->OnSetFocus(TRUE);store->replace(L"",0,0);
      pump(110);check(type(spelling),"test document accepts spelling");pump(310);
    };
    auto clickPage=[&](int direction){
      auto w=candidateWindow();if(!w)return false;
      RECT r={};GetClientRect(w,&r);int dpi=GetDpiForWindow(w);
      LPARAM point=MAKELPARAM(r.right-MulDiv(direction>0?34:119,dpi,96),r.bottom-MulDiv(19,dpi,96));
      SendMessage(w,WM_MOUSEMOVE,0,point);SendMessage(w,WM_LBUTTONDOWN,MK_LBUTTON,point);
      SendMessage(w,WM_LBUTTONUP,0,point);pump(290);return true;
    };
    check(!key(VK_NEXT)&&!key(VK_PRIOR)&&!key(VK_OEM_PLUS)&&!key(VK_OEM_MINUS),"paging keys pass through outside composition");
    start(L"w");
    auto w=candidateWindow();RECT box={};
    if(!w)printf("No visible candidate window for initial w\n");
    else{GetClientRect(w,&box);printf("Candidate size %ld x %ld, DPI %u\n",box.right,box.bottom,GetDpiForWindow(w));}
    check(w&&GetClientRect(w,&box)&&(box.bottom==MulDiv(248,GetDpiForWindow(w),96)||box.bottom==MulDiv(316,GetDpiForWindow(w),96)),"popup reserves five regular rows and optionally two local rows");
    check(clickPage(1)&&clickPage(-1)&&store->text.empty(),"page controls do not commit");
    check(key(VK_NEXT)&&key('5'),"Page Down and number 5");
    pump(420);check(store->text==L"问","fifth candidate of the new page is committed");
    start(L"wx");
    check(key(VK_OEM_PLUS),"equals requests another page");pump(320);
    check(key(VK_OEM_MINUS)&&key('4'),"minus returns, number 4 selects");pump(210);
    check(store->text==L"玩笑","fourth candidate of restored page");
    start(L"nh");key(VK_NEXT);pump(300);key(VK_PRIOR);key(VK_SPACE);pump(200);
    check(store->text==L"你好","Page Up restores first candidate");
    start(L"zgsdyymxm");key(VK_NEXT);key(VK_ESCAPE);pump(420);
    check(!candidateWindow()&&store->text.empty(),"late regeneration cannot reopen or commit after Escape");
  }else if(argc>2&&!wcscmp(argv[2],L"habits")){
    // Run against an isolated helper and store. The earlier wx choice was 我想.
    pump(200);keys->OnSetFocus(TRUE);store->replace(L"",0,0);
    check(type(L"wx")&&key(VK_SPACE),"immediate space after learning");
    pump(500);
    check(store->text==L"我想","committed second choice becomes first across focus changes");
    keys->OnSetFocus(FALSE);keys->OnSetFocus(TRUE);
    store->replace(L"",0,0);
    type(L"wx");pump(250);key(VK_OEM_COMMA);pump(220);
    check(store->text==L"我想，","punctuation is inserted separately from the learned choice");
    keys->OnSetFocus(FALSE);keys->OnSetFocus(TRUE);
    store->replace(L"",0,0);
    type(L"wx");pump(250);
    auto win=candidateWindow();
    if(win){
      int dpi=GetDpiForWindow(win);
      SendMessage(win,WM_LBUTTONUP,0,MAKELPARAM(50,MulDiv(56,dpi,96)));
    }
    pump(160);
    check(store->text==L"我想","learned first candidate via mouse");
  }else if(argc>2&&(!wcscmp(argv[2],L"settings")||!wcscmp(argv[2],L"settings-key"))){
    keys->OnSetFocus(TRUE);
    auto before=store->text;
    bool byKey=!wcscmp(argv[2],L"settings-key");
    auto shortcut=[&](){
      BYTE state[256],saved[256];
      if(!GetKeyboardState(saved))return false;
      CopyMemory(state,saved,sizeof(state));state[VK_CONTROL]=0x80;
      if(!SetKeyboardState(state))return false;
      bool result=key(VK_OEM_COMMA);SetKeyboardState(saved);return result;
    };
    check(!shortcut(),"Ctrl+comma outside composition passes through");
    check(type(L"w"),"settings test composition");
    pump(320);
    auto win=candidateWindow();
    check(win!=nullptr,"candidate popup found");
    if(win){
      RECT rect={};GetClientRect(win,&rect);
      int dpi=GetDpiForWindow(win);
      auto button=MAKELPARAM(rect.right-MulDiv(39,dpi,96),MulDiv(20,dpi,96));
      if(byKey){
        check(key(VK_TAB)&&shortcut(),"Ctrl+comma in full pinyin");
      }else{
        SendMessage(win,WM_LBUTTONDOWN,MK_LBUTTON,button);
        SendMessage(win,WM_LBUTTONUP,0,MAKELPARAM(36,MulDiv(56,dpi,96)));
        check(store->text==before&&candidateWindow()==win,"drag off settings does not choose text");
        SendMessage(win,WM_MOUSEMOVE,0,button);
        SendMessage(win,WM_LBUTTONDOWN,MK_LBUTTON,button);
        SendMessage(win,WM_LBUTTONUP,0,button);
      }
      for(int i=0;i<100&&candidateWindow();i++)pump(50);
      check(!candidateWindow()&&store->text==before&&!key(VK_SPACE),"settings closes popup without committing");
    }
  }else if(argc>2&&!wcscmp(argv[2],L"local")){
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
