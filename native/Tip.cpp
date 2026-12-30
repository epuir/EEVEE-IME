#include "Core.h"
#include "Shortcuts.h"
#include "Theme.h"
#include "ModeButton.h"
#include "Writing.h"
#include "Reply.h"
#include "FieldEdit.h"
#include "PinyinAhead.h"
#include "TypingTrail.h"
HINSTANCE instance=nullptr;
volatile LONG objects=0;
BOOL WINAPI DllMain(HINSTANCE h,DWORD reason,LPVOID){
  if(reason==DLL_PROCESS_ATTACH)instance=h;
  return TRUE;
}
// This GUID is declared by InputScope.h and is not exported by uuid.lib.
EXTERN_C const GUID GUID_PROP_INPUTSCOPE={0x1713dd5a,0x68e7,0x4a5b,{0x9a,0xf6,0x59,0x2a,0x59,0x5c,0x77,0x8d}};
static DWORD contextEpoch();
static bool nextWordsEnabled();
static bool disabled(ITfContext* c);
static bool focusedDocument(ITfContext* expected){
  // A single Chromium HWND can host multiple independent text fields.
  // Verify the focused TSF document, not just the top-level window.
  using CurrentManager=HRESULT (WINAPI*)(ITfThreadMgr**);
  auto mod=GetModuleHandleW(L"msctf.dll");
  auto current=mod?reinterpret_cast<CurrentManager>(GetProcAddress(mod,"TF_GetThreadMgr")):nullptr;
  ComPtr<ITfThreadMgr> mgr;ComPtr<ITfDocumentMgr> doc;ComPtr<ITfContext> top;
  return expected&&current&&SUCCEEDED(current(&mgr))&&mgr&&SUCCEEDED(mgr->GetFocus(&doc))&&doc&&
    SUCCEEDED(doc->GetTop(&top))&&top.Get()==expected&&!disabled(expected);
}

// Edit sessions operate only on the context supplied by TSF. No clipboard or simulated keys.
class Session final:public ITfEditSession {
  LONG refs=1;
public:
  ComPtr<ITfContext> ctx;
  wstring payload,prefix;
  bool readPrefix=false,prefixRead=false,prefixOnly=false;
  // The read and write sessions own separate copies. Even a deletion with
  // an empty payload must never fall through to InsertTextAtSelection.
  FieldEdit edit;
  wstring expected;
  ModelBinding editModel;
  bool captureEdit=false,applyEdit=false,guardInsert=false,guardAddress=false,guardEffect=false,selectionConflict=false,consoleLine=false;
  bool pinnedInsert=false;
  wchar_t expectedField=0;
  DWORD editEpoch=0;
  HWND originalWindow=nullptr,originalFocus=nullptr;
  LONG prefixLimit=144; // first keystroke stays small, expand only on demand
  RECT caret={};
  bool blocked=false,hasRect=false,canLearn=false,inserted=false,visibleRange=false;
  bool personal=false;
  // A collapsed TSF range lets the next insertion verify adjacency without
  // requesting any text from the host. Predictions also recheck it on click.
  ComPtr<ITfRange> priorCaret,committedCaret;
  bool trackCaret=false,adjacent=false,predicted=false,emptyCaret=false;
  wchar_t field=L'd';
  bool canCommand()const{return !blocked&&!personal&&(canLearn||field==L'u');}
  Session(ITfContext* c,const wstring& s):ctx(c),payload(s){InterlockedIncrement(&objects);}
  ~Session(){InterlockedDecrement(&objects);}
  HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id,void** p) override{
    if(!p)return E_POINTER;*p=nullptr;
    if(id!=IID_IUnknown&&id!=__uuidof(ITfEditSession))return E_NOINTERFACE;
    *p=static_cast<ITfEditSession*>(this);AddRef();return S_OK;
  }
  ULONG STDMETHODCALLTYPE AddRef() override{return InterlockedIncrement(&refs);}
  ULONG STDMETHODCALLTYPE Release() override{auto n=InterlockedDecrement(&refs);if(!n)delete this;return n;}
  HRESULT STDMETHODCALLTYPE DoEditSession(TfEditCookie ec) override{
    TF_SELECTION sel={};ULONG fetched=0;
    bool addressChecked=false;
    if(SUCCEEDED(ctx->GetSelection(ec,TF_DEFAULT_SELECTION,1,&sel,&fetched))&&fetched&&sel.range){
      canLearn=true;
      ComPtr<ITfRange> range;range.Attach(sel.range);
      ComPtr<ITfReadOnlyProperty> prop;
      if(SUCCEEDED(ctx->GetAppProperty(GUID_PROP_INPUTSCOPE,&prop))&&prop){
        VARIANT v;VariantInit(&v);
        if(SUCCEEDED(prop->GetValue(ec,range.Get(),&v))&&v.vt==VT_UNKNOWN&&v.punkVal){
          ComPtr<ITfInputScope> info;
          if(SUCCEEDED(v.punkVal->QueryInterface(IID_PPV_ARGS(&info)))){
            InputScope* values=nullptr;UINT n=0;
            if(SUCCEEDED(info->GetInputScopes(&values,&n))){
              for(UINT i=0;i<n;i++){
                auto s=values[i];
                if(s==IS_PASSWORD||s==IS_NUMERIC_PASSWORD||s==IS_PRIVATE||s==IS_NUMERIC_PIN||
                   s==IS_ALPHANUMERIC_PIN||s==IS_ALPHANUMERIC_PIN_SET)blocked=true;
                if(s==IS_EMAIL_USERNAME||s==IS_EMAIL_SMTPEMAILADDRESS||s==IS_LOGINNAME||
                   s==IS_EMAILNAME_OR_ADDRESS||s==IS_TELEPHONE_FULLTELEPHONENUMBER){canLearn=false;personal=true;}
                if(s==IS_URL){field=L'u';canLearn=false;}
                else if(field==L'd'){
                  if(s==IS_SEARCH||s==IS_SEARCH_INCREMENTAL)field=L's';
                  else if(s==IS_CHAT||s==IS_CHAT_WITHOUT_EMOJI)field=L'c';
                  else if(s==IS_NUMBER||s==IS_DIGITS||s==IS_NUMBER_FULLWIDTH)field=L'n';
                }
              }
            }
            CoTaskMemFree(values);
          }
        }
        VariantClear(&v);
      }
      if(blocked)return E_ACCESSDENIED;
      if(trackCaret&&canLearn&&!personal&&field!=L'n'&&!sel.style.fInterimChar){
        BOOL empty=FALSE;LONG delta=1;
        emptyCaret=range->IsEmpty(ec,&empty)==S_OK&&empty;
        adjacent=emptyCaret&&priorCaret&&range->CompareStart(ec,priorCaret.Get(),TF_ANCHOR_START,&delta)==S_OK&&!delta;
      }
      if(guardAddress){
        // IS_URL deliberately disables learning. Only this explicit URL
        // insertion can replace a complete selection without edit mode.
        if(!canCommand()||field!=expectedField||sel.style.fInterimChar||applyEdit||
           !WritingDraft::addressValue(payload))return E_ACCESSDENIED;
        if(!WritingDraft::wholeAddress(range.Get(),ec)){selectionConflict=true;return E_ABORT;}
        addressChecked=true;
      }
      if(applyEdit||guardInsert){
        if(!canCommand()||!canLearn||sel.style.fInterimChar||field!=expectedField||
           ((applyEdit||consoleLine)&&!FieldEdit::eligible(field))||disabled(ctx.Get()))return E_ACCESSDENIED;
        if(applyEdit){
          auto current=[this](){
            return editEpoch&&editEpoch==contextEpoch()&&editModel.contextEnabled()&&originalFocus&&
              originalWindow==GetForegroundWindow()&&originalFocus==GetFocus();
          };
          if(!current())return E_ABORT;
          return edit.apply(ctx.Get(),ec,range.Get(),expected,payload,current);
        }
        BOOL empty=FALSE;
        if(range->IsEmpty(ec,&empty)!=S_OK||!empty||(consoleLine&&!FieldEdit::coversLine(range.Get(),ec))){
          selectionConflict=true;return E_ABORT;
        }
      }
      if(payload.empty()){
        if(captureEdit&&!sel.style.fInterimChar&&canCommand()&&canLearn&&field==expectedField&&
           FieldEdit::eligible(field)&&editEpoch&&editEpoch==contextEpoch()&&editModel.contextEnabled())
          edit.read(ctx.Get(),ec,range.Get(),consoleLine);
        // Work on a clone. Never include a selection, anything following it,
        // or a preceding embedded object. Unsupported stores simply yield no prefix.
        if(readPrefix&&canLearn&&!personal&&field!=L'n'){
          ComPtr<ITfRange> before;
          TF_HALTCOND halt={nullptr,TF_ANCHOR_START,TF_HF_OBJECT};
          LONG moved=0;ULONG n=0;wchar_t buffer[2000];
          if(SUCCEEDED(range->Clone(&before))&&before&&
             SUCCEEDED(before->Collapse(ec,TF_ANCHOR_START))&&
             SUCCEEDED(before->ShiftStart(ec,-prefixLimit,&moved,&halt))&&
             (moved==0||(moved<0&&SUCCEEDED(before->GetText(ec,0,buffer,prefixLimit,&n))&&n<=ULONG(prefixLimit)))){
            prefixRead=true;prefix.assign(buffer,n);
            SecureZeroMemory(buffer,sizeof(wchar_t)*n);
            for(auto& ch:prefix)if(ch<32||ch==0xfffc)ch=L' ';
            if(!prefix.empty()&&IS_LOW_SURROGATE(prefix.front()))prefix.erase(0,1);
          }
        }
        if(prefixOnly)return S_OK;
        ComPtr<ITfContextView> view;BOOL clipped=FALSE;
        if(SUCCEEDED(ctx->GetActiveView(&view))&&view&&SUCCEEDED(view->GetTextExt(ec,range.Get(),&caret,&clipped))&&caret.bottom>caret.top){
          hasRect=true;visibleRange=!clipped;
        }
      }
    }
    if(applyEdit||(guardInsert&&!canLearn))return E_ABORT;
    if(payload.empty())return S_OK;
    if(predicted&&(!adjacent||!editEpoch||contextEpoch()!=editEpoch||!nextWordsEnabled()||!focusedDocument(ctx.Get())||
       originalWindow!=GetForegroundWindow()||originalFocus!=GetFocus()))return E_ABORT;
    ComPtr<ITfInsertAtSelection> insert;HRESULT hr=ctx.As(&insert);if(FAILED(hr))return hr;
    if(guardAddress&&!addressChecked)return E_ABORT;
    if((guardAddress||pinnedInsert)&&(!focusedDocument(ctx.Get())||!originalWindow||!originalFocus||
       originalWindow!=GetForegroundWindow()||originalFocus!=GetFocus()))return E_ABORT;
    if(guardEffect&&(!guardInsert||!canLearn||field!=L'd'||!TerminalWire::launcher(payload)||
       !editModel.sameProvider()||!focusedDocument(ctx.Get())||!originalWindow||!originalFocus||
       originalWindow!=GetForegroundWindow()||originalFocus!=GetFocus()))return E_ABORT;
    ComPtr<ITfRange> r;
    hr=insert->InsertTextAtSelection(ec,0,payload.c_str(),LONG(payload.size()),&r);
    inserted=hr==S_OK;
    if(SUCCEEDED(hr)&&r){
      auto collapsed=r->Collapse(ec,TF_ANCHOR_END);
      TF_SELECTION pos={r.Get(),{TF_AE_NONE,FALSE}};
      if(ctx->SetSelection(ec,1,&pos)==S_OK&&collapsed==S_OK&&emptyCaret){
        if(SUCCEEDED(r->Clone(&committedCaret))&&committedCaret)
          committedCaret->SetGravity(ec,TF_GRAVITY_BACKWARD,TF_GRAVITY_BACKWARD);
      }
    }
    return hr;
  }
};

static bool disabled(ITfContext* c){
  if(!c)return true;
  TF_STATUS st={};
  if(SUCCEEDED(c->GetStatus(&st))&&(st.dwStaticFlags&TF_SS_TRANSITORY)==0&&(st.dwDynamicFlags&TF_SD_READONLY))return true;
  auto h=GetFocus();
  if(h){
    wchar_t name[100]={};GetClassNameW(h,name,100);
    if((!_wcsicmp(name,L"Edit")||!_wcsnicmp(name,L"RichEdit",8))&&(GetWindowLongW(h,GWL_STYLE)&ES_PASSWORD))return true;
  }
  ComPtr<ITfCompartmentMgr> m;
  if(SUCCEEDED(c->QueryInterface(IID_PPV_ARGS(&m)))){
    for(auto id:{GUID_COMPARTMENT_KEYBOARD_DISABLED,GUID_COMPARTMENT_EMPTYCONTEXT}){
      ComPtr<ITfCompartment> v;
      if(SUCCEEDED(m->GetCompartment(id,&v))&&v){
        VARIANT val;VariantInit(&val);
        bool stop=SUCCEEDED(v->GetValue(&val))&&val.vt==VT_I4&&val.lVal;
        VariantClear(&val);if(stop)return true;
      }
    }
  }
  return false;
}
static bool held(int key){return (GetKeyState(key)&0x8000)!=0;}
// A new generation invalidates every in-memory snippet when the user clears history.
static DWORD contextEpoch(){
  DWORD flags=0,size=sizeof(flags);
  auto err=RegGetValueW(HKEY_CURRENT_USER,L"Software\\EEVEE-IME",L"ContextEpoch",RRF_RT_REG_DWORD,nullptr,&flags,&size);
  if(err==ERROR_FILE_NOT_FOUND||err==ERROR_PATH_NOT_FOUND)return 1;
  return err==ERROR_SUCCESS?flags:0;
}
constexpr int pageSize=5,totalSlots=pageSize+2;
static bool terminalContextEnabled(){
  DWORD enabled=0,size=sizeof(enabled);
  auto result=RegGetValueW(HKEY_CURRENT_USER,L"Software\\EEVEE-IME",L"TerminalContext",RRF_RT_REG_DWORD,
                           nullptr,&enabled,&size);
  return result==ERROR_FILE_NOT_FOUND||result==ERROR_PATH_NOT_FOUND||(result==ERROR_SUCCESS&&enabled==1);
}
// TerminalContext remains the master switch for older profiles and clients.
static int terminalReadMode(){
  if(!terminalContextEnabled())return 2;
  DWORD preview=0,size=sizeof(preview);
  auto result=RegGetValueW(HKEY_CURRENT_USER,L"Software\\EEVEE-IME",L"TerminalPreview",RRF_RT_REG_DWORD,
                           nullptr,&preview,&size);
  if(result==ERROR_FILE_NOT_FOUND||result==ERROR_PATH_NOT_FOUND)return 0;
  return result==ERROR_SUCCESS&&preview<=1?int(preview):2;
}
static bool automaticEnabled(){
  DWORD enabled=0,size=sizeof(enabled);
  return RegGetValueW(HKEY_CURRENT_USER,L"Software\\EEVEE-IME",L"AutoSelected",RRF_RT_REG_DWORD,
                     nullptr,&enabled,&size)==ERROR_SUCCESS&&enabled==1;
}
static bool nextWordsEnabled(){
  DWORD enabled=0,size=sizeof(enabled);
  auto err=RegGetValueW(HKEY_CURRENT_USER,L"Software\\EEVEE-IME",L"NextWords",RRF_RT_REG_DWORD,
    nullptr,&enabled,&size);
  return err==ERROR_FILE_NOT_FOUND||err==ERROR_PATH_NOT_FOUND||(err==ERROR_SUCCESS&&enabled==1);
}
struct WordEntry{const wchar_t* key;const wchar_t* words[pageSize];};
static const WordEntry dict[]={
#include "words.inc"
};
static vector<wstring> quick(const wstring& text){
  for(auto& row:dict)if(text==row.key){
    vector<wstring> items;
    for(auto s:row.words)if(s)items.emplace_back(s);
    return items;
  }
  return {};
}
static void startHelper(){
#ifdef EEVEE_BROKER_TEST
  return; // The fixture must supply its own isolated, pre-started peer.
#endif
  if(privileged())return;
  auto exe=helperPath();
  if(exe.empty()||GetFileAttributesW(exe.c_str())==INVALID_FILE_ATTRIBUTES)return;
  auto dir=exe.substr(0,exe.find_last_of(L'\\'));
  auto cmd=L"\""+exe+L"\" --ime";
  STARTUPINFOW si={sizeof(si)};PROCESS_INFORMATION pi={};
  if(CreateProcessW(exe.c_str(),cmd.data(),nullptr,nullptr,FALSE,CREATE_NO_WINDOW,nullptr,dir.c_str(),&si,&pi)){
    CloseHandle(pi.hThread);CloseHandle(pi.hProcess);
  }
}
class Channel {
  HANDLE h=INVALID_HANDLE_VALUE;
  HANDLE server=nullptr;
  bool writeFailed=false;
  bool streaming=false,modeError=false,longWriteError=false,team=false;
  bool longText=false,pagedScripts=false,effects=false;
  LongReplyReader chunks;
  ReplyKind kind=ReplyKind::Ordinary;
public:
  ~Channel(){close();}
  bool connected()const{return h!=INVALID_HANDLE_VALUE;}
  void close(){
    if(connected())CloseHandle(h);
    if(server)CloseHandle(server);
    server=nullptr;h=INVALID_HANDLE_VALUE;team=longText=pagedScripts=effects=false;chunks.reset();
  }
  bool teamEnabled()const{return team;}
  bool unsupported()const{return modeError;}
  bool longWriteFailed()const{return longWriteError;}
  bool sendFailed()const{return writeFailed;}
  bool connect(const wstring& request,const CommandEffort* effort=nullptr,const WritingDraft* api=nullptr){
    close();
    modeError=longWriteError=writeFailed=false;
    streaming=effort||api||(request.size()>1&&request[1]==L'~');
    // Select the allowed reply size from the original inner request.
    kind=replyKind(request);
    // Only contextual recommendations may cross the provider boundary.
    // Reject missing session bindings or unexpected effort wrappers.
    if(kind==ReplyKind::Stickers&&(effort||StickerWire::suggest(request)!=(api!=nullptr))){
      modeError=true;return false;
    }
    h=CreateFileW(endpoint().c_str(),GENERIC_READ|GENERIC_WRITE,0,nullptr,OPEN_EXISTING,
      SECURITY_SQOS_PRESENT|SECURITY_IDENTIFICATION,nullptr);
    if(!connected())return false;
    ULONG pid=0;
    if(!GetNamedPipeServerProcessId(h,&pid)){close();return false;}
    server=OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION,FALSE,pid);
    WCHAR path[MAX_PATH]={};DWORD n=MAX_PATH;
    bool trusted=server&&QueryFullProcessImageNameW(server,0,path,&n)&&!_wcsicmp(path,helperPath().c_str());
    if(!trusted){close();return false;}
    // Ask only a verified, compatible helper for segmented plain text.
    // This envelope never grants permission to edit a field or run a task.
    const bool child=request.rfind(L"i~n\t",0)==0;
    if(child||request.rfind(L"i~k\t",0)==0||request.rfind(L"i~m\t",0)==0||
       request.rfind(L"i3\t",0)==0||request.rfind(L"i3+\t",0)==0||request.rfind(L"i4+\t",0)==0||
       request.rfind(L"iD4+\t",0)==0||request.rfind(L"iA4+\t",0)==0||
       request.rfind(WritingDraft::deepSeekHeader,0)==0||request.rfind(WritingDraft::apiShotHeader,0)==0){
      const auto marker=L"Local\\EEVEE.LongReply."+to_wstring(pid);
      if(auto event=OpenEventW(SYNCHRONIZE,FALSE,marker.c_str())){
        CloseHandle(event);longText=streaming=true;chunks.reset(child);
      }else if(child&&request.size()+(effort?CommandEffort::headerSize:0)>WritingDraft::packetLimit){
        close();longWriteError=true;return false;
      }
    }
    // Only explicit requests to open a window may bring the verified panel forward.
    if(request==L"settings"||WritingDraft::pageFrame(request))AllowSetForegroundWindow(pid);
    // Streaming replies are separate messages, even if they arrive in one timer
    // tick. Byte mode would join them and corrupt the candidate numbers.
    if(streaming){
      DWORD mode=PIPE_READMODE_MESSAGE;
      if(!SetNamedPipeHandleState(h,&mode,nullptr,nullptr)){
        // Never retry without the chosen provider or manual effort.
        if(effort||longText||api){close();modeError=true;return false;}
        return connect(request.substr(0,1)+request.substr(2));
      }
    }
    wstring framed;
    if(effort||api){
      framed=effort?effort->frame(request):request;
      if(auto op=TerminalWire::teamHeader(request,pid)){
        framed[(effort?CommandEffort::headerSize:0)+2]=op;
        team=true;effects=op==L'F'||op==L'G';
      }
    }
    const auto envelope=choiceEnvelope(request,pid,longText,api&&api->unified&&api->acceptsToolCard());
    if(envelope==L'K')kind=ReplyKind::ToolCards;
    pagedScripts=envelope==L'Q';
    if(envelope){
      if(!effort&&!api)framed=request;
      framed.insert(effort?CommandEffort::headerSize:0,wstring(L"i~")+envelope+L"\t");
    }
    if(api&&((effort&&!api->unified)||!api->wrapApi(framed))){close();modeError=true;return false;}
    const auto& wire=effort||envelope||api?framed:request;
    if(wire.size()>WritingDraft::wireLimit){close();longWriteError=true;return false;}
    DWORD wrote=0;DWORD size=DWORD(wire.size()*sizeof(wchar_t));
    // TSF runs on the host UI thread. Above the legacy pipe budget, require
    // an atomic message write with enough room now. A full message pipe can
    // report success with zero bytes in NOWAIT mode. Never retry a prefix.
    const bool large=size>65536;
    if(large){
      DWORD mode=PIPE_READMODE_MESSAGE|PIPE_NOWAIT;
      if(!SetNamedPipeHandleState(h,&mode,nullptr,nullptr)){
        close();longWriteError=true;return false;
      }
    }
    if(!WriteFile(h,wire.c_str(),size,&wrote,nullptr)||wrote!=size){
      close();writeFailed=true;longWriteError=large;return false;
    }
    return true;
  }
  int poll(wstring& result,vector<wstring>* launches=nullptr,ReplyIssue* issue=nullptr,bool* receivedSlice=nullptr){
    if(!connected())return -1;
    int status=readReply(h,streaming,result,kind,launches,longText?&chunks:nullptr,pagedScripts,effects,issue,server,receivedSlice);
    // A streamed answer cannot later change into a binary tool result.
    // Progress alone does not start a text answer.
    if(status==2&&kind==ReplyKind::ToolCards&&result.rfind(L"~\teffort\t",0)!=0&&result.rfind(L"~\tteam\t",0)!=0)
      kind=ReplyKind::Ordinary;
    if(status==1||status==toolCardReady||status<0)close();
    return status;
  }
};

class Tip final:public EeveeCoreV1,public ITfCompartmentEventSink{
  LONG refs=1;
  TfClientId client=TF_CLIENTID_NULL;
  ComPtr<ITfContext> context;
  bool full=true,latin=false,bypass=false,allowHelper=false,inHelper=false;
  // Only a root engine owns a language-bar slot. A child command keeps
  // composing pinyin independently of the host's direct-input mode.
  ComPtr<ITfLangBarItemMgr> modeItems;
  ComPtr<ModeButton> modeButton;
  ComPtr<ITfSource> languageEvents;
  DWORD languageCookie=TF_INVALID_COOKIE;
  static ComPtr<ITfThreadMgr> threadManager(){
    using CurrentManager=HRESULT (WINAPI*)(ITfThreadMgr**);
    auto mod=GetModuleHandleW(L"msctf.dll");
    auto get=mod?reinterpret_cast<CurrentManager>(GetProcAddress(mod,"TF_GetThreadMgr")):nullptr;
    ComPtr<ITfThreadMgr> thread;
    if(get)get(&thread);
    return thread;
  }
  void observeLanguage(ITfThreadMgr* thread){
    if(languageEvents||!thread||stopped||owner||bypass)return;
    ComPtr<ITfCompartmentMgr> compartments;
    ComPtr<ITfCompartment> open;
    ComPtr<ITfSource> source;
    DWORD cookie=TF_INVALID_COOKIE;
    if(FAILED(thread->QueryInterface(IID_PPV_ARGS(&compartments)))||
       FAILED(compartments->GetCompartment(GUID_COMPARTMENT_KEYBOARD_OPENCLOSE,&open))||!open||
       FAILED(open.As(&source))||FAILED(source->AdviseSink(__uuidof(ITfCompartmentEventSink),
         static_cast<ITfCompartmentEventSink*>(this),&cookie)))return;
    if(stopped){source->UnadviseSink(cookie);return;}
    languageEvents=move(source);languageCookie=cookie;
  }
  bool attaching=false,stopped=false;
  ULONGLONG retryMode=0;
  void switchLanguage(){
    if(stopped||bypass)return;
    if(writing.active){
      if(!editableLanguage()||!finishSpelling())return;
      writing.directInput=!writing.directInput;
      note=writing.directInput?L"英文直输 · "+keyLabel(Shortcut::Language)+L" 切换拼音":
        L"中文拼音 · "+keyLabel(Shortcut::Language)+L" 切换英文";
      refreshWriting();return;
    }
    if(owner||!finishSpelling())return;
    clear();latin=!latin;
    if(modeButton)modeButton->sync(latin);
  }
  static void clickMode(void* data){
    ComPtr<Tip> self(static_cast<Tip*>(data));
    ++self->callbacks;
    try{self->switchLanguage();}catch(...){--self->callbacks;throw;}
    --self->callbacks;
  }
  void disconnectMode(){
    auto events=move(languageEvents);
    if(events)events->UnadviseSink(languageCookie);
    languageCookie=TF_INVALID_COOKIE;
    auto button=move(modeButton);auto items=move(modeItems);
    if(!button)return;
    button->detach();
    if(items)items->RemoveItem(button.Get());
    button->releaseSink();
  }
  HWND popup=nullptr,foreground=nullptr,focusWindow=nullptr;
  // Timer 1 belongs to generation and is stopped while a draft is floating.
  static constexpr UINT_PTR returnTimer=4,pageTimer=5,terminalTimer=6,settingsTimer=7;
  static constexpr UINT_PTR predictTimer=8,forgetTimer=9,trailTimer=10;
  struct ReturnState {
    ULONGLONG until=0;
    HWND previous=nullptr;
    bool activated=false,follow=false;
  } returning;
  ULONGLONG returnClick=0;
  POINT returnPoint={};
  RECT anchor={},artBox={};
  PopupSkin skin;
  UINT skinMessage=0;
  ThemeIcon ball,paw;
  BuddyLayers buddy;
  BuddyMotion pose;
  BuddySpeech voice;
  void react(BuddySpeech::Event event){
    auto now=GetTickCount64();
    voice.say(event,now);
    if(motion)pose.press(now);
  }
  PawHop hop;
  RECT markBox={};
  bool motion=false;
  ULONGLONG wakeAt=0;
  static constexpr UINT_PTR animationTimer=3;
  void onLetter(){
    voice.typed(GetTickCount64());
    if(!motion||!popup)return;
    auto now=GetTickCount64();
    hop.press(now);pose.press(now);
  }
  void stopMotion(bool keepLayout=false){
    if(popup&&wakeAt)KillTimer(popup,animationTimer);
    wakeAt=0;hop={};pose={};
    if(!keepLayout){markBox={};artBox={};}
  }
  // Read the setting only at composition start and on a panel notification.
  // A visible floating command retains its text, hit targets and selection.
  void refreshSkin(){
    if(skin.refresh())stopMotion(true);
    BOOL enabled=FALSE;
    motion=!skin.id()&&SystemParametersInfoW(SPI_GETCLIENTAREAANIMATION,0,&enabled,0)&&enabled;
  }
  void scheduleMotion(ULONGLONG now){
    if(!popup)return;
    UINT delay=motion&&!IsRectEmpty(&artBox)?pose.delay(now):0;
    if(!writingCard()&&voice.shortLineUntil>now){
      UINT expiry=UINT(voice.shortLineUntil-now);
      if(!delay||delay>expiry)delay=expiry;
    }
    if(hop.active(now)&&!IsRectEmpty(&markBox))delay=32;
    if(delay&&wakeAt&&wakeAt<=now+delay)return;
    if(wakeAt)KillTimer(popup,animationTimer);
    wakeAt=delay&&SetTimer(popup,animationTimer,delay,nullptr)?now+delay:0;
  }
  void animate(){
    if(!popup||!wakeAt)return;
    KillTimer(popup,animationTimer);wakeAt=0;
    if(!composing()||!IsWindowVisible(popup)){stopMotion();return;}
    if(!writingCard()&&voice.shortLineUntil&&GetTickCount64()>=voice.shortLineUntil){
      voice.shortLineUntil=0;
      InvalidateRect(popup,nullptr,FALSE);return;
    }
    if(hop.start&&!IsRectEmpty(&markBox))InvalidateRect(popup,&markBox,FALSE);
    if(!hop.active(GetTickCount64()))hop={};
    if(!IsRectEmpty(&artBox))InvalidateRect(popup,&artBox,FALSE);
  }
  bool ignoreClick=false;
  wstring klass,code,note,query;
  WritingDraft writing;
  FieldEdit edit,priorEdit;
  DWORD editEpoch=0,priorEditEpoch=0;
  // One physical card and TSF context per stack. Hidden parents hold no
  // live requests. In particular an inner answer has no host edit target.
  struct ParentDraft {
    WritingDraft draft;
    FieldEdit edit,priorEdit;
    DWORD epoch,priorEpoch;
    bool full;
  };
  vector<ParentDraft> parents;
  bool confirming=false;
  // A command has its own popup, channel and original TSF context. The outer
  // core can still serve ordinary typing in another document on this thread.
  vector<ComPtr<Tip>> commands;
  Tip* owner=nullptr; // only on child cards, cleared before the owner shuts down
  // Command cards share the currently active engine's shortcuts. Keep physical
  // VKs for routing and key-up pairing, logical strokes for the editor itself.
  ShortcutMap bindings;
  const ShortcutMap& shortcuts()const{return owner?owner->bindings:bindings;}
  wstring keyLabel(Shortcut id)const{return shortcuts().label(id);}
  struct Stroke{
    WPARAM key;
    unsigned mods;
    bool unbound;
    bool language=false;
    bool shift()const{return (mods&MOD_SHIFT)!=0;}
    bool ctrl()const{return (mods&MOD_CONTROL)!=0;}
    bool command()const{return !language&&!unbound&&key==VK_OEM_COMMA&&mods==MOD_SHIFT;}
  };
  static bool modifier(WPARAM k){
    return k==VK_SHIFT||k==VK_LSHIFT||k==VK_RSHIFT||k==VK_CONTROL||k==VK_LCONTROL||k==VK_RCONTROL||
      k==VK_MENU||k==VK_LMENU||k==VK_RMENU||k==VK_LWIN||k==VK_RWIN;
  }
  static bool capsLock(){return (GetKeyState(VK_CAPITAL)&1)!=0;}
  bool editableLanguage()const{
    return !writing.active||(!writing.stickers.active&&!writingBusy()&&writing.answer.empty()&&!writing.floating&&
        !writing.choosingPictures&&!writing.editPending&&!writing.childPending);
  }
  bool finishSpelling(){
    if(code.empty())return true;
    auto literal=code+ahead.letters();
    if(!writing.active)return commit(move(literal));
    if(!writing.append(literal)){note=WritingDraft::tooLong;show();return false;}
    finishWord();refreshWriting();return true;
  }
  // Modifier keys are never language shortcuts by themselves. Caps Lock
  // keeps its normal behaviour and commits pending letters before passthrough.
  void trackKey(Tip* target,ITfContext* c,WPARAM k,LPARAM flags){
    if(flags&(1LL<<30))return;
    if(k==VK_CONTROL||k==VK_LCONTROL||k==VK_RCONTROL)eaten[VK_SPACE]=false;
    if(k==VK_CAPITAL&&!bypass){
      if(modeButton)modeButton->sync(latin);
      if(target->editableLanguage()&&!target->code.empty()&&target->context.Get()==c&&
         target->sameFocus()&&!disabled(c))target->finishSpelling();
    }
  }
  static unsigned modifiers(){
    return (held(VK_MENU)?MOD_ALT:0)|(held(VK_CONTROL)?MOD_CONTROL:0)|(held(VK_SHIFT)?MOD_SHIFT:0)|
      ((held(VK_LWIN)||held(VK_RWIN))?MOD_WIN:0);
  }
  unsigned shortcutScope()const{
    if(writing.active){
      if(writing.stickers.active||writingBusy()||!writing.answer.empty())return Answer;
      return code.empty()?Draft:DraftCode;
    }
    return selecting?Lock:code.empty()?Host:Compose;
  }
  Stroke stroke(WPARAM raw,unsigned mods)const{
    if(raw>=256||modifier(raw))return {raw,mods,true};
    const auto scope=shortcutScope();
    const auto mapped=shortcuts().translate(raw,mods,scope);
    // A dispatch code only denotes Language where that action is in scope.
    // A literal Shift+Space in a read-only preview must never toggle it.
    const auto& language=ShortcutMap::entries[unsigned(Shortcut::Language)];
    if((scope&language.scope)&&mapped==language.target)return {raw,mods,false,true};
    return mapped?Stroke{mapped&255u,(mapped>>8)&15u,false}:Stroke{raw,mods,true};
  }
  bool composing()const{return writing.active||!code.empty();}
  bool writingCard()const{return writing.active&&code.empty();}
  bool writingBusy()const{return writing.active&&querying(L'i')&&!streamed;}
  bool refilling()const{return writing.active&&querying(L'i')&&streamed;}
  bool emptyWriting()const{
    return writingCard()&&!writing.failed()&&!writing.childPending&&!writing.nested()&&!writingBusy()&&!writing.choosingPictures&&writing.pictures.empty()&&writing.answer.empty()&&writing.spelling.empty()&&
      writing.body.find_first_not_of(L" \t\r\n　")==wstring::npos;
  }
  wstring prefix,recent,source;
  DWORD epoch=0;
  ULONGLONG lastCommit=0,autoDue=0;
  ITfContext* lastContext=nullptr; // identity only, invalidated on focus/pop
  HWND lastWindow=nullptr,lastControl=nullptr;
  TypingTrail trail;
  ComPtr<ITfRange> trailCaret;
  Channel predictions,removal;
  bool predicting=false;
  int predictionDown=-1,forgetRow=-1,forgetDown=0;
  ULONGLONG predictionStart=0,removalStart=0;
  void breakTrail(){
    trail.reset();trailCaret.Reset();
    if(popup)KillTimer(popup,trailTimer);
  }
  void forget(){
    breakTrail();
    recent.clear();prefix.clear();lastContext=nullptr;lastWindow=nullptr;lastControl=nullptr;lastCommit=0;
  }
  void checkScope(ITfContext* c){
    DWORD active=allowHelper?contextEpoch():0;
    if(!active||epoch!=active||(lastContext&&(c!=lastContext||lastWindow!=GetForegroundWindow()||
       lastControl!=GetFocus()||GetTickCount64()-lastCommit>120000)))forget();
    epoch=active;
  }
  vector<wstring> choices;
  // Display-only placeholders from the last page in this composition. These
  // never participate in selection, pinning or model requests.
  vector<wstring> preview;
  wstring lastFooter;
  bool rowsPresented=false;
  ULONGLONG previewSince=0;
  int selected=0,scale=96,widthDip=400,regionDpi=0;
  const vector<wstring>& visibleRows()const{return preview.empty()?choices:preview;}
  bool modelSlots=false,streamed=false,queryNeedsContext=false;
  bool canComplete()const{return learnableField||(writing.active&&writing.configured());}
  const WritingDraft* apiSender()const{return writing.apiConfigured&&!writing.codex?&writing:nullptr;}
  size_t excludedBeforeStream=0;
  static constexpr int extraLabelWidth=112;
  int rowSlots()const{
    if(predicting)return int(choices.size());
    if(!allowHelper)return int(choices.size());
    return modelSlots||visibleRows().size()>pageSize?totalSlots:pageSize;
  }
  // One BMP Han character per initial. Pins belong to this composition only.
  wstring pins;
  bool selecting=false,dragging=false;
  int rangeStart=0,rangeEnd=0;
  bool alignable(int row)const{
    if(!preview.empty()||!allowHelper||full||code.empty()||row<0||row>=pageSize||row>=int(choices.size()))return false;
    const auto& v=choices[row];
    if(v.find_last_not_of(L"。？！，!?,.")!=code.size()-1)return false;
    for(size_t i=0;i<code.size();i++)if(v[i]<0x3400||v[i]>0x9fff)return false;
    return true;
  }
  bool fitsPins(const wstring& v)const{
    if(pins.empty())return true;
    if(v.find_last_not_of(L"。？！，!?,.")!=pins.size()-1)return false;
    for(size_t i=0;i<pins.size();i++)if(pins[i]!=L'.'&&v[i]!=pins[i])return false;
    return true;
  }
  void endSelection(){
    selecting=false;dragging=false;
    if(popup&&GetCapture()==popup)ReleaseCapture();
  }
  void normalizePins(){
    if(pins.find_first_not_of(L'.')==wstring::npos)pins.clear();
  }
  void toggleRange(){
    if(!alignable(selected)||!sameFocus()||disabled(context.Get())){endSelection();return;}
    auto& text=choices[selected];
    if(pins.empty())pins.assign(code.size(),L'.');
    int first=min(rangeStart,rangeEnd),last=max(rangeStart,rangeEnd);
    bool remove=true;
    for(int i=first;i<=last;i++)if(pins[i]!=text[i])remove=false;
    for(int i=first;i<=last;i++)pins[i]=remove?L'.':text[i];
    normalizePins();endSelection();
    request(L'q');
  }
  int rowAt(LPARAM b)const{
    int dy=short(HIWORD(b))-px(40);
    return dy<0?-1:MulDiv(dy,96,scale)/34;
  }
  int firstShown(int row)const{
    if(!selecting||row!=selected)return 0;
    RECT box={};GetClientRect(popup,&box);
    int capacity=max(1,(int(box.right)-px(68))/max(1,px(16)));
    return max(0,rangeEnd-capacity+1);
  }
  int columnAt(LPARAM b,int row,bool clip)const{
    if(!alignable(row))return -1;
    int dx=short(LOWORD(b))-px(41);
    int pos=firstShown(row)+(dx<0?-1:dx/max(1,px(16)));
    if(clip)return max(0,min(pos,int(code.size())-1));
    return pos<0||pos>=int(code.size())?-1:pos;
  }
  bool mousePin(HWND w,LPARAM b,bool single){
    if(!rowsPresented||!sameFocus()||query==L"settings"||querying(L'p'))return false;
    int row=rowAt(b),pos=columnAt(b,row,false);
    if(pos<0)return false;
    stop();note.clear();selected=row;rangeStart=rangeEnd=pos;
    selecting=true;dragging=!single;
    if(single)toggleRange();
    else{SetCapture(w);InvalidateRect(w,nullptr,FALSE);}
    return true;
  }
  void pinKey(WPARAM k,bool shift){
    if(k==VK_F3){
      endSelection();pins.clear();request(L'q');return;
    }
    if(k==VK_F2||k==VK_ESCAPE){
      if(selecting){endSelection();note.clear();show();return;}
      if(!alignable(selected)){
        note=L"锁定需要简拼与汉字逐字对应";show();return;
      }
      stop();note.clear();selecting=true;rangeStart=rangeEnd=0;
    }else if(k==VK_UP||k==VK_DOWN){
      int n=int(choices.size());
      for(int d=1;d<n;d++){
        int next=(selected+(k==VK_UP?-d:d)+n)%n;
        if(alignable(next)){selected=next;break;}
      }
    }else if(k==VK_LEFT||k==VK_RIGHT){
      rangeEnd=max(0,min(int(code.size())-1,rangeEnd+(k==VK_LEFT?-1:1)));
      if(!shift)rangeStart=rangeEnd;
    }else if(k==VK_RETURN||k==VK_SPACE){toggleRange();return;}
    show();SetTimer(popup,1,140,nullptr);
  }
  struct Sheet{vector<wstring> values;wstring caption;int index;};
  vector<Sheet> earlier,later;
  vector<wstring> excluded;
  bool atEnd=false,nextAfterQuick=false;
  int pageDown=0,pageHover=0;
  bool querying(wchar_t op)const{return !query.empty()&&towlower(query[0])==op;}
  void resetPages(){
    earlier.clear();later.clear();excluded.clear();
    atEnd=nextAfterQuick=false;pageHover=pageDown=0;
  }
  void excludeCurrent(){
    for(const auto& s:choices)
      if(!s.empty()&&find(excluded.begin(),excluded.end(),s)==excluded.end())excluded.push_back(s);
  }
  bool pagerVisible()const{return !predicting&&forgetRow<0&&allowHelper&&!visibleRows().empty()&&!selecting;}
  bool canPage(int step)const{
    if(!pagerVisible()||query==L"settings")return false;
    if(step<0)return !earlier.empty()||querying(L'p');
    return !querying(L'p')&&(!later.empty()||!atEnd);
  }
  RECT pageBox(HWND w,int step)const{
    RECT r={};GetClientRect(w,&r);
    int top=px(40+rowSlots()*34);
    int right=r.right-px(step<0?93:8);
    return {right-px(52),top+px(5),right,top+px(33)};
  }
  int pageHit(HWND w,LPARAM coords)const{
    for(int step:{-1,1}){
      auto box=pageBox(w,step);
      if(canPage(step)&&PtInRect(&box,{short(LOWORD(coords)),short(HIWORD(coords))}))return step;
    }
    return 0;
  }
  void hoverPage(HWND w,int step){
    if(step==pageHover)return;
    pageHover=step;
    if(step){
      TRACKMOUSEEVENT track={sizeof(track),TME_LEAVE,w,0};
      TrackMouseEvent(&track);
    }
    InvalidateRect(w,nullptr,FALSE);
  }
  void turnPage(int step){
    if(!sameFocus()||!allowHelper||query==L"settings")return;
    if(querying(L'q')&&step>0){nextAfterQuick=true;return;}
    if(!canPage(step))return;
    react(BuddySpeech::Flip);
    bool cancel=querying(L'p');
    stop();note.clear();pageHover=0;
    if(!cancel){
      auto& from=step<0?earlier:later;
      auto& to=step<0?later:earlier;
      if(from.empty()){
        excludeCurrent();
        request(L'p');return;
      }
      to.push_back({choices,source,selected});
      auto sheet=move(from.back());from.pop_back();
      choices=move(sheet.values);source=move(sheet.caption);selected=sheet.index;
    }
    show();SetTimer(popup,1,140,nullptr);
  }
  bool settingsHover=false,settingsDown=false;
  BYTE eaten[256]={};
  int callbacks=0;
  Channel channel,receipt,page,terminalRead,cardSettings;
  ULONGLONG settingsUntil=0;
  ULONGLONG pageUntil=0,terminalUntil=0;
  wstring terminalRequest;
  bool learnableField=false,personalCandidates=false;
  vector<wstring> waitingChoices;
  ULONGLONG receiptDeadline=0;
  void deliverChoices(){
    if(!popup)return;
    if(GetTickCount64()>=receiptDeadline)waitingChoices.clear();
    // A fast first choice can arrive before the desktop helper has started.
    // Retry only failed connections, never a successful write.
    if(!waitingChoices.empty()&&receipt.connect(waitingChoices.front()))
      waitingChoices.erase(waitingChoices.begin());
    if(waitingChoices.empty())KillTimer(popup,2);
  }
  void notifyChoice(const wstring& selection){
    if(!popup||!allowHelper)return;
    if(waitingChoices.empty()){
      if(receipt.connect(selection))return;
      auto now=GetTickCount64();
      if(!inHelper&&(!lastLaunch||now-lastLaunch>5000)){lastLaunch=now;startHelper();}
      receiptDeadline=now+3000;
      if(!SetTimer(popup,2,65,nullptr))return;
    }
    if(waitingChoices.size()<8)waitingChoices.push_back(selection);
  }
  ULONGLONG since=0,lastLaunch=0,queueUntil=0,lastTry=0;
  int queued=-1;
  wchar_t queuedSuffix=0;
  PinyinAhead ahead;
  int px(int x)const{return MulDiv(x,scale,96);}
  RECT settingsBox(HWND w)const{
    RECT area={};GetClientRect(w,&area);
    return {area.right-px(70),px(6),area.right-px(8),px(34)};
  }
  bool overSettings(HWND w,LPARAM coords)const{
    auto box=settingsBox(w);
    return allowHelper&&PtInRect(&box,{short(LOWORD(coords)),short(HIWORD(coords))});
  }
  void hoverSettings(HWND w,bool over){
    if(over==settingsHover)return;
    settingsHover=over;
    if(over){
      TRACKMOUSEEVENT track={sizeof(track),TME_LEAVE,w,0};
      TrackMouseEvent(&track);
    }
    auto box=settingsBox(w);InvalidateRect(w,&box,FALSE);
  }
  // Settings only opens the control center. Never replace the active AI
  // stream, cancel a spelling request, or clear a completed draft on "ok".
  void stopCardSettings(){
    if(settingsUntil&&popup)KillTimer(popup,settingsTimer);
    settingsUntil=0;cardSettings.close();
  }
  void pollCardSettings(){
    if(!settingsUntil)return;
    auto now=GetTickCount64();
    if(now<settingsUntil){
      if(!cardSettings.connected()&&!cardSettings.connect(L"settings")){
        if(!inHelper&&settingsUntil-now<=4100&&(lastLaunch==0||now-lastLaunch>5000)){
          lastLaunch=now;startHelper();
        }
        return;
      }
      wstring reply;
      int status=cardSettings.poll(reply);
      if(!status)return;
      if(status>0&&reply==L"ok"){stopCardSettings();return;}
    }
    stopCardSettings();
    if(writing.active&&!writingBusy()){
      note=L"未打开设置，请从托盘进入 AI 能力";
      InvalidateRect(popup,nullptr,FALSE);
    }
  }
  void openCardSettings(){
    if(!allowHelper||!popup||settingsUntil||!writing.active||writing.choosingPictures||
       writing.childPending||writing.editPending)return;
    if(!SetTimer(popup,settingsTimer,45,nullptr)){
      note=L"无法打开设置，请重试";InvalidateRect(popup,nullptr,FALSE);return;
    }
    settingsUntil=GetTickCount64()+4200;
    pollCardSettings();
  }
  void openSettings(){
    if(writing.active){openCardSettings();return;}
    if(!allowHelper||code.empty()||!sameFocus()||query==L"settings")return;
    stop();query=L"settings";since=GetTickCount64();lastTry=0;
    note=L"正在打开设置…";show();SetTimer(popup,1,18,nullptr);tick();
  }
  // WPF opts in only while an eligible text field has keyboard focus.
  // The panel's own spelling box and shortcut controls handle keys directly.
  bool acceptsEditor()const{
    if(!inHelper)return true;
    auto w=GetFocus();
    return w&&w==GetActiveWindow()&&GetWindowThreadProcessId(w,nullptr)==GetCurrentThreadId()&&
      GetPropW(w,L"EEVEE.Discussion.Input.v1")==w;
  }
  bool sameFocus()const{
    return foreground==GetForegroundWindow()&&(!focusWindow||focusWindow==GetFocus())&&acceptsEditor();
  }
  void stop(bool keepPreview=false){
    if(!keepPreview)preview.clear();
    if(popup)KillTimer(popup,1);
    channel.close();query.clear();queued=-1;queuedSuffix=0;autoDue=0;streamed=false;
    queryNeedsContext=false;writing.effort.running=false;writing.effort.progress.clear();
  }
  void endRemoval(){
    if(popup)KillTimer(popup,forgetTimer);
    removal.close();forgetRow=-1;forgetDown=0;
  }
  void clear(bool keepTrail=false){
    if(!keepTrail)breakTrail();
    if(popup)KillTimer(popup,predictTimer);
    predicting=false;predictionDown=-1;predictions.close();endRemoval();
    ahead.clear();
    cancelReturn();stopPage();stopTerminal();stopCardSettings();returnClick=0;
    if(writing.active&&popup){
      WritingWindows::observe(popup,false);
      RemovePropW(popup,WritingWindows::card);
#ifdef EEVEE_BROKER_TEST
      RemovePropW(popup,L"EEVEE.Check.Background");
#endif
    }
    parents.clear();writing={};edit={};priorEdit={};editEpoch=priorEditEpoch=0;
    stopMotion();endSelection();pins.clear();resetPages();widthDip=400;lastFooter.clear();rowsPresented=false;
    stop();choices.clear();code.clear();note.clear();source.clear();prefix.clear();context.Reset();selected=0;
    learnableField=false;personalCandidates=false;
    ignoreClick=settingsDown=settingsHover=false;
    if(popup&&GetCapture()==popup)ReleaseCapture();
    if(popup&&IsWindowVisible(popup)){ShowWindow(popup,SW_HIDE);NotifyWinEvent(EVENT_OBJECT_IME_HIDE,popup,OBJID_CLIENT,CHILDID_SELF);}
  }
  bool sameEditor()const{
    return context&&context.Get()==lastContext&&foreground==lastWindow&&focusWindow==lastControl&&
      epoch&&epoch==contextEpoch()&&originalDocument();
  }
  // Predictions never take over the normal spelling channel, run cloud
  // completion or send a simulated key. A slow reply can simply be dropped.
  void offerNext(ITfContext* target){
    if(stopped||!popup||!trailCaret||trail.prefix.empty()||!nextWordsEnabled())return;
    context=target;
    if(!sameEditor()){clear();return;}
    if(!predictions.connect(L"n+\t"+trail.prefix)){context.Reset();return;}
    predicting=true;predictionStart=GetTickCount64();
    if(!SetTimer(popup,predictTimer,23,nullptr))clear(true);
  }
  void pollPrediction(){
    if(!predicting)return;
    const auto now=GetTickCount64();
    if(!trailCaret||!sameEditor()){clear();return;}
    if(!nextWordsEnabled()||now-predictionStart>12000){clear(true);return;}
    auto words=vector<wstring>{};
    if(predictions.connected()){
      if(now-predictionStart>900){clear(true);return;}
      wstring response;
      int state=predictions.poll(response);
      if(!state)return;
      if(state!=1||(words=TypingTrail::suggestions(response)).empty()){clear(true);return;}
    }
    // A click in the host can move its caret without a focus or key event.
    // A read-only session checks the range, never the surrounding text.
    auto original=context;
    ComPtr<Session> check;check.Attach(new Session(original.Get(),L""));
    check->trackCaret=true;check->priorCaret=trailCaret;
    HRESULT result=E_FAIL;
    auto hr=original->RequestEditSession(client,check.Get(),TF_ES_READ|TF_ES_SYNC,&result);
    if(!predicting||context!=original||trailCaret!=check->priorCaret)return;
    if(FAILED(hr)||FAILED(result)||!check->adjacent||!sameEditor()){clear();return;}
    if(check->hasRect&&!check->visibleRange){clear(true);return;}
    if(!words.empty()){
      if(check->hasRect)anchor=check->caret;
      choices=move(words);selected=-1;modelSlots=false;personalCandidates=learnableField=true;widthDip=296;
      if(!SetTimer(popup,predictTimer,220,nullptr)){clear(true);return;}
      show();
    }
  }
  // The inline confirmation uses the existing skin and does not open a
  // focus-stealing popup or a reentrant Windows menu loop in the host.
  bool canForget(int row)const{
    return personalCandidates&&learnableField&&rowsPresented&&!selecting&&!dragging&&preview.empty()&&
      row>=0&&row<int(choices.size())&&queued<0&&ahead.empty()&&query!=L"settings"&&!querying(L'p')&&
      !choices[row].empty()&&choices[row].size()<=96&&choices[row].find_first_of(L"\t\r\n")==wstring::npos;
  }
  void askForget(LPARAM pos){
    int i=rowAt(pos);
    if(!canForget(i)||!sameFocus()||!context||disabled(context.Get()))return;
    stop();endRemoval();note.clear();forgetRow=i;selected=i;
    show();if(!predicting)SetTimer(popup,1,160,nullptr);
  }
  int forgetHit(HWND w,LPARAM pos)const{
    if(forgetRow<0||!rowsPresented)return 0;
    RECT client={};GetClientRect(w,&client);
    int y=short(HIWORD(pos))-px(40+rowSlots()*34),x=client.right-short(LOWORD(pos));
    if(y<px(4)||y>px(34))return 0;
    return x>=px(9)&&x<=px(62)?2:x>=px(69)&&x<=px(125)?1:0;
  }
  void removeWord(){
    const int row=forgetRow;
    const bool valid=canForget(row)&&originalDocument();
    endRemoval();
    if(!valid||!context)return;
    auto spelling=code,word=choices[row];
    auto original=context;
    ComPtr<Session> check;check.Attach(new Session(original.Get(),L""));
    check->prefixOnly=true;check->trackCaret=true;check->priorCaret=trailCaret;
    HRESULT result=E_FAIL;
    auto hr=original->RequestEditSession(client,check.Get(),TF_ES_READ|TF_ES_SYNC,&result);
    if(original!=context||spelling!=code||!canForget(row)||word!=choices[row])return;
    if(FAILED(hr)||FAILED(result)||!check->canLearn||check->field==L'n'||!originalDocument()||
       (predicting&&(!check->adjacent||!sameEditor()))){clear();return;}
    removalStart=GetTickCount64();
    if(SetTimer(popup,forgetTimer,35,nullptr)&&removal.connect(L"f+\t"+spelling+L"\t"+word))
      note=L"正在忘记选词…";
    else{endRemoval();note=L"无法连接本机词库，请稍后重试";}
    show();
  }
  void pollRemoval(){
    if(!removal.connected())return;
    if(!sameFocus()||!context||disabled(context.Get())){clear();return;}
    wstring body;
    int status=removal.poll(body);
    if(!status&&GetTickCount64()-removalStart<1800)return;
    endRemoval();
    note=status==1&&body==L"+\t已忘记"?L"已忘记 · 下次输入生效":
      status==1&&body==L"-\t没有学习记录"?L"没有学习记录":L"未能确认忘记结果";
    show();
  }
  void destroy(){
    auto children=move(commands);
    for(auto& child:children){child->owner=nullptr;child->destroy();}
    waitingChoices.clear();receipt.close();if(popup)KillTimer(popup,2);
    forget();clear();if(popup){DestroyWindow(popup);popup=nullptr;}
    if(!klass.empty()){UnregisterClassW(klass.c_str(),instance);klass.clear();}
  }
  static LRESULT CALLBACK proc(HWND w,UINT msg,WPARAM a,LPARAM b){
    Tip* obj=reinterpret_cast<Tip*>(GetWindowLongPtrW(w,GWLP_USERDATA));
    if(msg==WM_NCCREATE){
      obj=static_cast<Tip*>(reinterpret_cast<CREATESTRUCTW*>(b)->lpCreateParams);
      SetWindowLongPtrW(w,GWLP_USERDATA,reinterpret_cast<LONG_PTR>(obj));
    }
    if(!obj)return DefWindowProcW(w,msg,a,b);
    struct Callback {
      Tip* t;
      explicit Callback(Tip* p):t(p){++t->callbacks;t->AddRef();InterlockedIncrement(&objects);}
      ~Callback(){--t->callbacks;t->Release();InterlockedDecrement(&objects);}
    } hold(obj);
    try{
      if(msg==WM_NCDESTROY){
        WritingWindows::observe(w,false);
        RemovePropW(w,WritingWindows::card);
        SetWindowLongPtrW(w,GWLP_USERDATA,0);
      }
      if(msg==WritingWindows::dismiss){
        // An earlier click must not close a newly opened or edited prompt.
        if(a&&reinterpret_cast<WPARAM>(GetPropW(w,WritingWindows::blank))==a&&obj->emptyWriting()){
          if(obj->writing.following())obj->restorePreview();else obj->clear();
        }
        return 0;
      }
      if(msg==WM_LBUTTONDOWN&&obj->writing.active)
        EnumWindows(WritingWindows::outside,reinterpret_cast<LPARAM>(w));
      if(msg==WM_CLOSE){obj->clear();return 0;}
      if(obj->skinMessage&&msg==obj->skinMessage){
        if(IsWindowVisible(w)){obj->refreshSkin();InvalidateRect(w,nullptr,FALSE);}
        return 0;
      }
      if(msg==WM_PAINT){obj->paint(w);return 0;}
      if(msg==WM_TIMER&&a==1){obj->tick();return 0;}
      if(msg==WM_TIMER&&a==2){obj->deliverChoices();return 0;}
      if(msg==WM_TIMER&&a==animationTimer){obj->animate();return 0;}
      if(msg==WM_TIMER&&a==returnTimer){obj->finishReturn();return 0;}
      if(msg==WM_TIMER&&a==pageTimer){obj->pollPage();return 0;}
      if(msg==WM_TIMER&&a==terminalTimer){obj->pollTerminal();return 0;}
      if(msg==WM_TIMER&&a==settingsTimer){obj->pollCardSettings();return 0;}
      if(msg==WM_TIMER&&a==predictTimer){obj->pollPrediction();return 0;}
      if(msg==WM_TIMER&&a==forgetTimer){obj->pollRemoval();return 0;}
      if(msg==WM_TIMER&&a==trailTimer){
        if(GetTickCount64()-obj->lastCommit<30000)return 0;
        if(obj->predicting)obj->clear();else obj->breakTrail();
        return 0;
      }
      if(msg==WM_MOUSEACTIVATE)return MA_NOACTIVATE;
      if(msg==WM_DROPFILES){
        auto drop=reinterpret_cast<HDROP>(a);
        struct ReleaseDrop{HDROP handle;~ReleaseDrop(){DragFinish(handle);}} release{drop};
        if(drop)obj->addPictures(false,drop);
        return 0;
      }
      if(obj->writingCard()&&obj->writingWindow(w,msg,a,b))return 0;
      if(msg==WM_RBUTTONDOWN){
        obj->predictionDown=-1;
        obj->endRemoval();
        // Right-click on a single aligned glyph retains the old shortcut.
        // The badge and space after the word always address the entire row.
        if(!obj->mousePin(w,b,true))obj->askForget(b);
        return 0;
      }
      if(obj->forgetRow>=0){
        if(msg==WM_LBUTTONDOWN){
          obj->forgetDown=obj->forgetHit(w,b);
          SetCapture(w);return 0;
        }
        if(msg==WM_LBUTTONUP){
          bool erase=obj->forgetDown==1&&obj->forgetHit(w,b)==1;
          if(GetCapture()==w)ReleaseCapture();
          if(erase)obj->removeWord();
          else{obj->endRemoval();obj->show();}
          return 0;
        }
      }
      if(msg==WM_MOUSEMOVE){
        if(obj->dragging){
          int i=obj->columnAt(b,obj->selected,true);
          if(i>=0&&i!=obj->rangeEnd){obj->rangeEnd=i;InvalidateRect(w,nullptr,FALSE);}
          return 0;
        }
        bool over=obj->overSettings(w,b);
        obj->hoverSettings(w,over);
        int step=obj->pageHit(w,b);obj->hoverPage(w,step);
        SetCursor(LoadCursorW(nullptr,over||step?IDC_HAND:IDC_ARROW));return 0;
      }
      if(msg==WM_MOUSELEAVE){obj->hoverSettings(w,false);obj->hoverPage(w,0);return 0;}
      if(msg==WM_LBUTTONDOWN&&(obj->pageDown=obj->pageHit(w,b))!=0){
        SetCapture(w);InvalidateRect(w,nullptr,FALSE);return 0;
      }
      if(msg==WM_LBUTTONDOWN&&obj->overSettings(w,b)){
        obj->settingsDown=true;SetCapture(w);InvalidateRect(w,nullptr,FALSE);return 0;
      }
      if(msg==WM_LBUTTONDOWN&&(!obj->rowsPresented||PtInRect(&obj->artBox,POINT{short(LOWORD(b)),short(HIWORD(b))}))){
        obj->ignoreClick=true;SetCapture(w);return 0;
      }
      if(msg==WM_LBUTTONUP&&obj->ignoreClick){
        obj->ignoreClick=false;if(GetCapture()==w)ReleaseCapture();return 0;
      }
      if(msg==WM_LBUTTONDOWN&&obj->predicting){
        obj->predictionDown=obj->rowAt(b);SetCapture(w);return 0;
      }
      if(msg==WM_LBUTTONDOWN&&obj->mousePin(w,b,false))return 0;
      if(msg==WM_CAPTURECHANGED){
        obj->predictionDown=-1;obj->forgetDown=0;
        if(obj->dragging)obj->selecting=obj->dragging=false;
        obj->ignoreClick=false;obj->settingsDown=false;obj->pageDown=0;InvalidateRect(w,nullptr,FALSE);return 0;
      }
      if(msg==WM_LBUTTONUP){
        if(obj->dragging){
          int row=obj->selected;
          int pos=obj->columnAt(b,row,true);
          bool inside=obj->rowAt(b)==row&&pos>=0&&obj->sameFocus();
          if(inside&&pos!=obj->rangeStart){obj->rangeEnd=pos;obj->toggleRange();}
          else{
            obj->endSelection();
            if(inside&&obj->alignable(row))obj->chooseCandidate(row);
            else InvalidateRect(w,nullptr,FALSE);
          }
          return 0;
        }
        if(obj->pageDown){
          int step=obj->pageDown;obj->pageDown=0;
          if(GetCapture()==w)ReleaseCapture();
          if(step==obj->pageHit(w,b))obj->turnPage(step);
          return 0;
        }
        if(obj->settingsDown){
          bool inside=obj->overSettings(w,b);
          obj->settingsDown=false;
          if(GetCapture()==w)ReleaseCapture();
          if(inside){
            if(obj->predicting)obj->clear();
            else obj->openSettings();
          }
          return 0;
        }
        if(!obj->rowsPresented||obj->query==L"settings"||obj->querying(L'p'))return 0;
        int y=short(HIWORD(b))-obj->px(40);
        int i=y>=0?y/std::max(1,obj->px(34)):-1;
        if(obj->predicting){
          RECT r={};GetClientRect(w,&r);
          bool hit=i==obj->predictionDown&&PtInRect(&r,{short(LOWORD(b)),short(HIWORD(b))});
          obj->predictionDown=-1;if(GetCapture()==w)ReleaseCapture();
          if(!hit||!obj->predicting)return 0;
        }
        if(i>=0&&i<int(obj->choices.size())&&obj->sameFocus())obj->chooseCandidate(i);
        return 0;
      }
      if(msg==WM_ERASEBKGND)return 1;
      if(msg==WM_DPICHANGED){obj->scale=HIWORD(a);obj->show();return 0;}
    }catch(...){obj->clear();return 0;}
    return DefWindowProcW(w,msg,a,b);
  }
  bool createPopup(){
    if(popup)return true;
    skinMessage=RegisterWindowMessageW(L"EEVEE.SkinChanged.v1");
    klass=L"EEVEE.Input."+to_wstring(reinterpret_cast<ULONG_PTR>(this));
    WNDCLASSW wc={};wc.lpfnWndProc=proc;wc.hInstance=instance;wc.lpszClassName=klass.c_str();wc.hCursor=LoadCursorW(nullptr,IDC_ARROW);
    if(!RegisterClassW(&wc)&&GetLastError()!=ERROR_CLASS_ALREADY_EXISTS)return false;
    popup=CreateWindowExW(WS_EX_NOACTIVATE|WS_EX_TOPMOST|WS_EX_TOOLWINDOW,klass.c_str(),label,WS_POPUP,0,0,0,0,nullptr,nullptr,instance,this);
    return popup!=nullptr;
  }
  void paint(HWND w){
    PAINTSTRUCT ps={};auto dc=BeginPaint(w,&ps);RECT r;GetClientRect(w,&r);
    auto now=GetTickCount64();
    if(motion)pose.advance(now);
    // Character updates never need to lay out the text or redraw the list.
    if(!IsRectEmpty(&artBox)&&EqualRect(&ps.rcPaint,&artBox)){
      int side=artBox.right-artBox.left,h=artBox.bottom-artBox.top;
      SkinBuffer tile(dc,side,h);
      if(tile.dc){
        int edge=max(1,px(1));
        tile.panel({0,edge-artBox.top,side,r.bottom-edge-artBox.top},0,skin.paper(),skin.wash());
        buddy.draw(tile.dc,pose,0,0,min(side,h),skin);
        BitBlt(dc,artBox.left,artBox.top,side,h,tile.dc,0,0,SRCCOPY);
        EndPaint(w,&ps);scheduleMotion(now);return;
      }
    }
    SkinBuffer canvas(dc,r.right,r.bottom,skin);auto mem=canvas.dc;
    if(!mem){EndPaint(w,&ps);return;}
    const auto& rows=visibleRows();
    int width=MulDiv(r.right,96,scale),bottom=40+34*rowSlots();
    const COLORREF cocoa=skin.ink(),chestnut=skin.label(RGB(130,67,31)),muted=skin.label(RGB(116,82,57));
    auto font=[&](int size,int weight,LPCWSTR face=L"Microsoft YaHei UI"){
      return CreateFontW(-px(size),0,0,0,weight,0,0,0,DEFAULT_CHARSET,0,0,CLEARTYPE_QUALITY,0,face);
    };
    auto text=[&](const wstring& s,int left,int top,int right,int height,int size,COLORREF color,int weight=400,
                  bool center=false,LPCWSTR face=L"Microsoft YaHei UI"){
      if(right<=left)return;
      auto f=font(size,weight,face);auto old=SelectObject(mem,f);SetTextColor(mem,color);
      RECT box={px(left),px(top),px(right),px(top+height)};
      DrawTextW(mem,s.c_str(),-1,&box,DT_SINGLELINE|DT_VCENTER|DT_END_ELLIPSIS|DT_NOPREFIX|(center?DT_CENTER:0));
      SelectObject(mem,old);DeleteObject(f);
    };
    if(writingCard()){
      markBox={};
#ifndef EEVEE_BROKER_TEST
      // Only a visible result may claim the one-time tip. Partial repaints
      // (animation, progress) can miss the bubble entirely.
      const bool wholeCard=EqualRect(&ps.rcPaint,&r)&&IsWindowVisible(w);
      if(wholeCard&&!writing.pinGuide.checked&&!writingBusy()&&!writing.floating&&
         !writing.pinned&&writing.canPin())writing.pinGuide.prepare();
#endif
      writing.draw(canvas,r,text,font,[&](int n){return px(n);},width,MulDiv(r.bottom,96,scale),writingBusy(),refilling()&&note.empty()?wstring(L"可上屏 · 补充中…"):note,voice,artBox,shortcuts());
#ifdef EEVEE_BROKER_TEST
      // Test clicks use actual painted centers, independent of DPI and skin.
      auto buttonCenter=[&](LPCWSTR prop,const RECT& box){
        if(IsRectEmpty(&box)){RemovePropW(w,prop);return;}
        SetPropW(w,prop,reinterpret_cast<HANDLE>(UINT_PTR(MAKELONG((box.left+box.right)/2,(box.top+box.bottom)/2))));
      };
      buttonCenter(L"EEVEE.Check.Pin",writing.pinBox);
      buttonCenter(L"EEVEE.Check.Next",writing.nextChoiceBox);
      for(int i=0;i<2;++i){
        int index=writing.picks.atSlot(i);
        buttonCenter(i?L"EEVEE.Check.Second":L"EEVEE.Check.First",index<0?RECT{}:writing.picks.rows[index].hit);
      }
#endif
      if(IsRectEmpty(&artBox))artBox={px(8),px(7),px(8)+px(28),px(7)+px(28)};
      else ball.draw(mem,102,px(13),px(11),px(20));
      buddy.draw(mem,pose,artBox.left,artBox.top,artBox.right-artBox.left,skin);
      rowsPresented=BitBlt(dc,0,0,r.right,r.bottom,mem,0,0,SRCCOPY)!=0;
#ifndef EEVEE_BROKER_TEST
      if(rowsPresented&&wholeCard)writing.pinGuide.presented();
#endif
      EndPaint(w,&ps);scheduleMotion(now);return;
    }
    // Reserve enough room for the actual glyphs, including bold text, symbols,
    // mixed scripts and DPI rounding. Shrink the illustration before any text.
    int longest=0;
    for(int weight:{400,600}){
      auto f=font(16,weight);auto old=SelectObject(mem,f);
      for(int i=0;i<min(int(rows.size()),pageSize);i++){
        const auto& s=rows[i];
        SIZE extent={};
        if(GetTextExtentPoint32W(mem,s.c_str(),int(s.size()),&extent))longest=max(longest,int(extent.cx));
        else longest=r.right;
      }
      SelectObject(mem,old);DeleteObject(f);
    }
    int regularBottom=min(bottom,40+34*pageSize);
    int space=width-75-MulDiv(longest,96,scale);
    int side=min(min(regularBottom-46,116),space);
    if(side<50||selecting)side=0;
    // Stable sizes avoid loading multiple raster variants as spelling grows.
    side=side/4*4;
    int artLeft=width-side-14,artTop=regularBottom-side-5;
    artBox=side?RECT{px(artLeft),px(artTop),px(artLeft)+px(side),px(artTop)+px(side)}:RECT{};
    auto box=[&](int x,int y,int right,int base,int radius,DWORD color,DWORD end=0){
      canvas.panel({px(x),px(y),px(right),px(base)},px(radius),color,end);
    };
    bool talking=voice.shortLineUntil>now&&side>=100&&artTop>=76;
    auto rowEnd=[&](int y){return side&&y<regularBottom&&y+33>artTop-(talking?34:0)?artLeft-7:width-8;};
    // The header and footer share the same rounded surface.
    canvas.panel(r,0,skin.border());
    RECT inner=r;InflateRect(&inner,-max(1,px(1)),-max(1,px(1)));
    canvas.panel(inner,px(12),skin.paper(),skin.wash());
    box(11,bottom,width-11,bottom+1,0,skin.soft(0xEDDCC6));
    if(bottom>regularBottom){
      box(8,regularBottom,width-8,bottom-2,10,skin.soft(0xF0F4E5),skin.wash(0xF6F6E8));
    }
    if(allowHelper){
      auto tile=settingsBox(w);
      canvas.panel(tile,px(9),settingsDown&&settingsHover?skin.highlight(0xEDC599):settingsHover?skin.selected(0xF8D9AD):skin.soft(0xF7EAD6));
    }
    for(int i=0,y=40;i<int(rows.size());++i,y+=34){
      if(rows[i].empty())continue;
      bool active=i==selected;
      if(active)box(8,y,rowEnd(y),y+33,9,skin.selected(0xFFE4AC),skin.highlight(0xFFDB9D));
      box(14,y+6,35,y+27,7,active?skin.accent(0xA04C22):i>=pageSize?skin.paper(0xD8E5C9):skin.soft(0xF6EAD8));
      if(alignable(i)&&(selecting||!pins.empty())){
        int start=firstShown(i);
        for(int j=start;j<int(code.size());j++){
          int x=px(41)+(j-start)*px(16);
          if(x+px(16)>r.right-px(8))break;
          if(selecting&&active&&j>=min(rangeStart,rangeEnd)&&j<=max(rangeStart,rangeEnd)){
            canvas.panel({x,px(y+4),x+px(16),px(y+30)},0,skin.dark()?skin.paper():skin.border(0xFFB557));
            if(skin.dark())canvas.panel({x,px(y+3),x+px(16),px(y+5)},0,skin.accent(0));
          }
          if(!pins.empty()&&pins[j]!=L'.')
            canvas.panel({x,px(y+28),x+px(16),px(y+31)},0,skin.dark()?0x54D8AB:0x009072);
        }
      }
    }
    if(pagerVisible()){
      for(int step:{-1,1}){
        auto key=pageBox(w,step);
        DWORD bg=!canPage(step)?skin.paper(0xF7EFE1):pageHover!=step?skin.soft(0xF6E3C5):
                 pageDown==step?skin.highlight(0xEDBF82):skin.selected(0xFFD79E);
        canvas.panel(key,px(9),bg);
      }
    }
    SetBkMode(mem,TRANSPARENT);
    if(side)ball.draw(mem,102,px(13),px(10),px(20));
    else buddy.draw(mem,pose,px(8),px(6),px(28),skin);
    int modeEnd=width-(allowHelper?78:10);
    // Always keep the most recently typed letters in view.
    auto inputFont=font(18,700,L"Segoe UI");auto previous=SelectObject(mem,inputFont);
    auto input=predicting?wstring(L"接着输入"):writing.active?writing.heading()+code:code;
    if(!ahead.empty())input+=(ahead.words.size()>1?L" … ":L"  ")+ahead.words.back().code;
    auto spelling=input;SIZE measured={};
    if(GetTextExtentPoint32W(mem,input.data(),int(input.size()),&measured)&&measured.cx>px(modeEnd-126)){
      size_t offset=0;
      do{
        ++offset;
        if(offset<input.size()&&IS_LOW_SURROGATE(input[offset]))++offset;
        spelling=L"…"+input.substr(offset);
        GetTextExtentPoint32W(mem,spelling.data(),int(spelling.size()),&measured);
      }while(offset<input.size()&&measured.cx>px(modeEnd-126));
    }
    SelectObject(mem,previous);DeleteObject(inputFont);
    text(spelling,41,0,modeEnd-85,39,18,cocoa,700,false,L"Segoe UI");
    text(writing.nested()?L"第"+to_wstring(writing.depth)+L"层":writing.active?L"指令":L"EEVEE",modeEnd-77,0,modeEnd-36,40,13,chestnut,700,false,L"Segoe UI");
    text(predicting?L"联想":full?L"混拼":L"简拼",modeEnd-32,0,modeEnd,40,12,muted,500);
    if(allowHelper){
      text(predicting?L"\xE711":L"\xE713",width-65,6,width-46,28,14,chestnut,400,true,L"Segoe MDL2 Assets");
      text(predicting?L"收起":L"设置",width-42,6,width-10,28,13,chestnut,500);
    }
    if(talking){
      int cx=artLeft+side/2;
      box(artLeft,artTop-34,width-14,artTop-8,10,skin.soft(0xFCE8C2));
      for(int i=0;i<6;i++)box(cx-6+i,artTop-8+i,cx+6-i,artTop-7+i,0,skin.soft(0xFCE8C2));
      text(voice.shortLine,artLeft+3,artTop-34,width-17,26,13,chestnut,500,true);
    }
    if(side)buddy.draw(mem,pose,artBox.left,artBox.top,px(side),skin);
    markBox={};
    int y=40;
    for(int i=0;i<int(rows.size());++i,y+=34){
      if(rows[i].empty())continue;
      bool active=i==selected;
      int end=rowEnd(y);
      if(i>=pageSize){
        end=width-extraLabelWidth;
        text(writing.modelLabel+L" 原句",end,y,width-12,33,12,skin.ink(RGB(77,105,61)),500,true);
      }
      text(predicting?wstring(L"›"):to_wstring(i+1),14,y,35,33,13,active?skin.onAccent(RGB(255,251,240)):muted,600,true,L"Segoe UI");
      text(rows[i].substr(firstShown(i)),41,y,end-5,33,16,active?skin.ink(RGB(84,39,16)):cocoa,active?600:400);
      if(active&&i<pageSize&&end-41>=MulDiv(longest,96,scale)+36){
        markBox={px(end-34),px(y+1),px(end-3),px(y+31)};
        double lift=hop.lift(now);
        if(lift>1.){
          int spread=int(lift*.5);
          box(end-22-spread,y+25,end-14+spread,y+27,1,skin.border(0xEDB66D));
          if(lift>3.){
            box(end-32,y+10,end-27,y+11,0,skin.accent(0xBF6726));
            box(end-30,y+8,end-29,y+13,0,skin.accent(0xBF6726));
            box(end-9,y+6,end-6,y+9,1,skin.accent(0xD58032));
          }
        }
        paw.draw(mem,skin.paw(),px(end-26),px(y+8)-int(lift*scale/96.+.5),px(16));
      }
    }
    if(bottom>regularBottom&&rows.size()<=pageSize){
      const auto& label=writing.modelLabel;
      wstring status=querying(L'a')||querying(L'r')?label+L" 正在补全…":autoDue?L"停顿后发送至 "+label:
        querying(L'q')||code.size()<2?label+L" 云端补全":L"暂无其他 "+label+L" 原句";
      if(writing.active){
        if(querying(L'g')||querying(L'a')||querying(L'r'))status=label+L" 正在补全指令 · 仅文字";
        else if(code.size()<2)status=L"再输入一个字母自动补全，或按 "+keyLabel(Shortcut::Complete);
        else if(autoDue)status=L"停顿后补全指令 · 仅文字";
      }
      if(streamed)status=L"首条可选，正在补全其余候选…";
      text(status,15,regularBottom,width-15,bottom-regularBottom-2,13,skin.label(RGB(89,110,74)),400,true);
    }
    y=bottom;
    auto label=source;
    const auto confirm=keyLabel(Shortcut::Confirm),complete=keyLabel(Shortcut::Complete);
    auto footer=label.empty()?confirm+L"上屏   "+keyLabel(Shortcut::Spelling)+L" 切换拼音":
      label+L"   "+complete+L" 补全";
    if(!full&&allowHelper&&alignable(selected)){
      if(label.rfind(L"语法快选",0)==0)label.replace(0,4,L"语法");
      footer=(label.empty()?L"简拼":label)+L"   "+keyLabel(Shortcut::LockWord)+L" 锁字   "+complete+L" 补全";
    }
    if(label.find(L" · 任务 ")!=wstring::npos||label.find(L" · 项目 ")!=wstring::npos)footer=label;
    if(writing.active){
      footer=confirm+L"选字";
      if(canComplete())footer=source.rfind(writing.modelLabel,0)==0?writing.modelLabel+L" · 仅文字   "+footer:footer+L"   "+complete+L" 文字补全";
      footer+=L"   "+keyLabel(Shortcut::Generate)+(writing.previewMode()?(writing.terminalReady()?L" 发送预览文本":L" 预览文本"):
        writing.attach?L" 附整窗截图生成":writing.pictures.empty()?L" 生成":L" 附图片生成");
      if(writing.hasVisionStage()&&writing.attach&&!writing.previewMode())footer=keyLabel(Shortcut::Generate)+L" 发整窗截图 · "+writing.visionNotice();
      if(writing.hasVisionStage()&&!writing.pictures.empty()&&(!writing.previewMode()||writing.terminalReady()))
        footer=keyLabel(Shortcut::Generate)+L" 附图片生成 · "+writing.visionNotice();
    }
    if(!pins.empty())footer=L"已锁定   "+keyLabel(Shortcut::LockWord)+L" 调整   "+keyLabel(Shortcut::Unlock)+L" 全部解锁";
    if(selecting)footer=keyLabel(Shortcut::Left)+L" "+keyLabel(Shortcut::Right)+L" 移动   "+
      keyLabel(Shortcut::ExtendLeft)+L" "+keyLabel(Shortcut::ExtendRight)+L" 扩选   "+
      confirm+L" 锁定或解锁   "+keyLabel(Shortcut::Cancel)+L" 返回";
    // Row badges are stable ordinals. Show the selected row's binding even
    // when a custom chord is too wide to fit inside its badge.
    if(!selecting&&selected>=0&&selected<totalSlots&&selected<int(rows.size())&&!rows[selected].empty()){
      auto pick=keyLabel(Shortcut(unsigned(Shortcut::Pick1)+selected));
      auto ordinal=to_wstring(selected+1);
      if(pick!=ordinal)footer=pick+L" 选第"+ordinal+L"项   "+footer;
    }
    if(pagerVisible()){
      for(int step:{-1,1}){
        int x=width-(step<0?145:60);
        text(step<0?L"‹ 上页":L"下页 ›",x,y+5,x+52,28,13,canPage(step)?chestnut:skin.disabled(),500,true);
      }
      text(to_wstring(earlier.size()+1),width-93,y+5,width-60,28,14,cocoa,700,true,L"Segoe UI");
    }
    // A fast refresh should not flash a one-frame status message.
    if(preview.empty())lastFooter=note.empty()?footer:note;
    const auto& message=preview.empty()||note.empty()?lastFooter:note;
    if(forgetRow>=0&&forgetRow<int(rows.size())){
      text(L"忘记「"+rows[forgetRow]+L"」的选词习惯？",14,y,width-130,38,12,muted);
      box(width-125,y+4,width-69,y+34,8,skin.selected(0xFFE4AC));
      box(width-62,y+4,width-9,y+34,8,skin.soft(0xF7EAD6));
      text(L"忘记",width-125,y+4,width-69,30,13,chestnut,600,true);
      text(L"取消",width-62,y+4,width-9,30,13,cocoa,500,true);
    }else if(predicting&&note.empty())text(L"点击上屏  ·  右键忘记  ·  Esc 收起",14,y,width-8,38,12,muted);
    else if(personalCandidates&&learnableField&&!full&&alignable(selected)&&note.empty()&&pins.empty()&&!selecting)
      text(keyLabel(Shortcut::LockWord)+L" 锁字  ·  右键序号忘记",14,y,width-(pagerVisible()?150:8),38,12,muted);
    else text(message,14,y,width-(pagerVisible()?150:8),38,12,muted);
    // A response can arrive before WM_PAINT. A click between the two must
    // not select a new word at the old word's screen position.
    bool displayed=BitBlt(dc,0,0,r.right,r.bottom,mem,0,0,SRCCOPY)!=0;
    rowsPresented=displayed&&preview.empty();
    EndPaint(w,&ps);scheduleMotion(now);
  }
  void show(){
    if(!popup||(!composing()&&(!predicting||choices.empty())))return;
    rowsPresented=false;
    bool drops=writingCard()&&writing.acceptsPictures()&&!writingBusy()&&!writing.choosingPictures;
    if(drops!=bool(GetWindowLongPtrW(popup,GWL_EXSTYLE)&WS_EX_ACCEPTFILES))DragAcceptFiles(popup,drops);
    bool visible=IsWindowVisible(popup)!=0;
    MONITORINFO info={sizeof(info)};
    auto monitor=writing.positioned?MonitorFromPoint(writing.position,MONITOR_DEFAULTTONEAREST):MonitorFromRect(&anchor,MONITOR_DEFAULTTONEAREST);
    GetMonitorInfoW(monitor,&info);
    // Reserve the full page including model alternatives from the first letter. Let long results
    // widen the popup once, then keep that width until commit/cancellation.
    RECT area=info.rcWork;
    const auto& rows=visibleRows();
    for(int i=0;i<int(rows.size());i++)
      widthDip=max(widthDip,min(780,(i>=pageSize?extraLabelWidth+46:70)+int(rows[i].size())*16));
    int cw=min(px(widthDip),int(area.right-area.left));
    int height=writingCard()?writing.height(popup,cw,scale,voice.enabled):78+rowSlots()*34;
    int ch=min(px(height),int(area.bottom-area.top));
    int x=max(int(area.left),min(int(anchor.left),int(area.right)-cw));
    int y=anchor.bottom+px(5);
    if(y+ch>area.bottom)y=max(int(area.top),int(anchor.top)-ch-px(4));
    if(writing.positioned){
      x=max(int(area.left),min(int(writing.position.x),int(area.right)-cw));
      y=max(int(area.top),min(int(writing.position.y),int(area.bottom)-ch));
    }
    RECT current={};GetWindowRect(popup,&current);
    bool resized=current.right-current.left!=cw||current.bottom-current.top!=ch;
    if(writing.active){
      if(!visible)SetPropW(popup,WritingWindows::card,reinterpret_cast<HANDLE>(1));
#ifdef EEVEE_BROKER_TEST
      // No prompt, reply, or other text is exposed by the fixture.
      const UINT_PTR state=writingBusy()?2:writing.failed()?3:!writing.answer.empty()||writing.stickers.active?4:1;
      SetPropW(popup,L"EEVEE.Check.Background",reinterpret_cast<HANDLE>(state));
#endif
      WritingWindows::observe(popup,emptyWriting());
      if(!writing.dragged&&(!visible||resized)){
        WritingWindows::Placement layout{popup};
        layout.place(area,x,y,cw,ch,px(8));
        writing.positioned=true;writing.position={x,y};
      }
    }
    // A pinned answer and the ordinary spelling popup may share a caret.
    // Move only the spelling popup, never the user's pinned list.
    if(!writing.active&&any_of(commands.begin(),commands.end(),[](const auto& child){return child->writing.passesTyping();})){
      WritingWindows::Placement layout{popup};
      layout.place(area,x,y,cw,ch,px(8));
    }
    if(resized||regionDpi!=scale){
      auto round=CreateRoundRectRgn(0,0,cw+1,ch+1,px(26),px(26));
      if(round){
        if(SetWindowRgn(popup,round,FALSE))regionDpi=scale;
        else DeleteObject(round);
      }
    }
    if(!visible||resized||x!=current.left||y!=current.top)
      SetWindowPos(popup,HWND_TOPMOST,x,y,cw,ch,SWP_NOACTIVATE|SWP_NOCOPYBITS|(visible?0:SWP_SHOWWINDOW));
    InvalidateRect(popup,nullptr,FALSE);
    NotifyWinEvent(visible?EVENT_OBJECT_IME_CHANGE:EVENT_OBJECT_IME_SHOW,popup,OBJID_CLIENT,CHILDID_SELF);
  }
  // Pin the displayed provider to this composition. A draft can remain
  // open across a settings change, including a change of recipient.
  bool sameProvider()const{return writing.sameProvider();}
  bool refreshInputSettings(bool submitting=false){
    if(!writing.active||!writing.answer.empty()||writing.editPending||writingBusy())return false;
    const bool allowed=!writing.nested()&&learnableField&&writing.contextEnabled();
    const bool editAllowed=allowed&&epoch&&FieldEdit::eligible(writing.field);
    const bool terminalAllowed=allowed&&writing.field==L'd'&&TerminalWire::caller(modulePath(nullptr));
    const bool changed=writing.editContext!=editAllowed||writing.terminalContext!=terminalAllowed;
    writing.editContext=editAllowed;writing.terminalContext=terminalAllowed;
    const int mode=writing.terminalControls()?terminalReadMode():0;
    if(mode!=writing.terminalMode)stopTerminal();
    return writing.applyInputSettings(learnableField&&writing.writingShotEnabled(),mode,submitting)||changed;
  }
  bool begin(ITfContext* c,const ModelBinding* pending=nullptr){
    foreground=GetForegroundWindow();focusWindow=GetFocus();
    if(!foreground||!c||disabled(c)){forget();return false;}
    // Pin the recipient before the first TSF read can pump host messages.
    // A word typed ahead already belongs to the previous composition.
    writing.bindProvider(pending);
    checkScope(c);
    scale=GetDpiForWindow(focusWindow?focusWindow:foreground);if(!scale)scale=96;
    ComPtr<Session> s;s.Attach(new Session(c,L""));
    s->readPrefix=!writing.active&&epoch!=0;
    HRESULT result=E_FAIL;
    auto hr=c->RequestEditSession(client,s.Get(),TF_ES_READ|TF_ES_SYNC,&result);
    if(FAILED(hr)||FAILED(result)||s->blocked){forget();return false;}
    learnableField=allowHelper&&s->canLearn;
    personalCandidates=learnableField&&s->field!=L'n'&&!writing.active;
    if(!personalCandidates)breakTrail();
    if(writing.active){
      if(!allowHelper||!s->canCommand())return false;
      writing.field=s->field;
      writing.browser=WritingDraft::browserHost(modulePath(nullptr));
      writing.stickerHost=learnableField&&!TerminalWire::caller(modulePath(nullptr));
    }
    voice.begin();
    refreshInputSettings();
    modelSlots=allowHelper&&writing.configured()&&canComplete()&&automaticEnabled();
    prefix=move(s->prefix);
    if(s->hasRect)anchor=s->caret;
    else{
      GUITHREADINFO gi={sizeof(gi)};
      if(GetGUIThreadInfo(GetCurrentThreadId(),&gi)&&gi.hwndCaret){
        anchor=gi.rcCaret;MapWindowPoints(gi.hwndCaret,nullptr,(POINT*)&anchor,2);
      }else{
        POINT p={};GetCursorPos(&p);anchor={p.x,p.y,p.x,p.y+px(18)};
      }
    }
    if(!createPopup())return false;
    refreshSkin();
    context=c;
    return true;
  }
  void chooseCandidate(int i,wchar_t suffix=0){
    if(i<0||i>=int(choices.size())||choices[i].empty())return;
    auto choice=choices[i];
    auto text=choice;if(suffix)text+=suffix;
    if(ahead.empty()){commit(move(text),move(choice));return;}
    // Commit only the spelling which owns this response. A TSF edit can
    // change the document, even when the application HWND stays the same.
    if(!originalDocument()){if(writing.active)floatWriting();else clear();return;}
    const auto doc=context;
    const bool draft=writing.active;
    const ModelBinding pendingModel=writing;
    PinyinAhead pending;
    pending.words.swap(ahead.words);
    bool accepted=commit(move(text),move(choice),false,false,true);
    if(stopped||!sameFocus()||writing.active!=draft||writing.floating||disabled(doc.Get()))return;
    if(!accepted||!code.empty()){
      if(context==doc&&!code.empty()&&ahead.empty())ahead.words.swap(pending.words);
      return;
    }
    // Restart through the normal first-letter path, with fresh caret,
    // prefix, learning scope and draft guards. No simulated keyboard input.
    if(!draft&&(context||!begin(doc.Get(),&pendingModel)))return;
    if(context!=doc||!originalDocument()){if(draft)floatWriting();else clear();return;}
    auto next=pending.take();
    ahead.words.swap(pending.words);
    code=move(next.code);
    request(L'q',true,&next);
  }
  void keepAnswer(){
    // An insertion consumes the old selection snapshot, never the answer
    // rows. Every later click must be checked at the *current* caret.
    edit={};editEpoch=0;priorEdit={};priorEditEpoch=0;
    if(owner)owner->forget();
    writing.pinnedInput=true;
    writing.pressed=0;note.clear();
    if(!sameFocus()||writing.parked)floatWriting();
    else refreshWriting();
  }
  bool commit(wstring text,wstring chosen=L"",bool finalWriting=false,bool clickedChoice=false,bool immediatelyTyping=false){
    if(writing.editPending||(finalWriting&&(writing.nested()||!parents.empty())))return false;
    const bool effect=finalWriting&&writing.picks.effects;
    const bool keep=finalWriting&&writing.pinned&&writing.canPin();
    if(!context||text.empty()||!sameFocus()||disabled(context.Get())){
      if(writing.active)floatWriting();else clear();
      return false;
    }
    if(writing.active&&!finalWriting){addWriting(text);return true;}
    // Recheck the broker's address marker after focus checks. A legacy
    // plain-text reply may look like a URL but only permits copying.
    if(finalWriting&&!writing.answer.empty()&&(writing.navigation||writing.addressTarget())&&
       (writing.unverifiedAddress()||text!=writing.answer))return false;
    if(effect){
      auto ticket=writing.picks.insertion(writing.answer);
      if(!writing.clickToFill()||!ticket||*ticket!=text)return false;
    }
    auto ctx=context;
    // Snapshot before the synchronous edit. The host may change focus during insertion.
    const auto address=finalWriting?writing.addressReceipt(text):wstring{};
    const auto scope=writing.field;
    const bool prediction=predicting;
    if(prediction&&(!trailCaret||!sameEditor()||!nextWordsEnabled())){clear();return false;}
    wstring learned;
    if(!finalWriting&&learnableField&&!chosen.empty()&&chosen!=code&&chosen.size()<=96)
      learned=wstring(full?L"L\t":L"l\t")+code+L"\t"+chosen;
    if(!keep||!refilling())stop();
    ComPtr<Session> s;s.Attach(new Session(ctx.Get(),text));
    s->predicted=prediction;
    s->trackCaret=!finalWriting&&learnableField&&epoch&&!learned.empty()&&chosen==text&&
      TypingTrail::han(chosen)&&TypingTrail::spelling(code);
    if(s->trackCaret){
      if(ctx.Get()==lastContext&&lastWindow==foreground&&lastControl==focusWindow)
        s->priorCaret=trailCaret;
      if(prediction){s->originalWindow=foreground;s->originalFocus=focusWindow;s->editEpoch=epoch;}
    }
    s->consoleLine=finalWriting&&writing.picks.scripts;
    s->guardAddress=finalWriting&&!writing.answer.empty()&&writing.addressTarget();
    s->guardEffect=effect;
    if(effect)s->editModel=writing;
    s->pinnedInsert=keep;
    if(s->guardAddress||effect||keep){s->originalWindow=foreground;s->originalFocus=focusWindow;}
    // A response label alone must never relax TSF selection checks on a
    // submission that can edit the host document.
    s->guardInsert=finalWriting&&!writing.answer.empty()&&
      (((clickedChoice||keep)&&!s->guardAddress)||eligibleEdit()||s->consoleLine||effect);
    s->expectedField=scope;
    HRESULT result=E_FAIL;
    HRESULT hr=ctx->RequestEditSession(client,s.Get(),TF_ES_SYNC|TF_ES_READWRITE,&result);
    if(SUCCEEDED(hr)&&SUCCEEDED(result)&&(!keep||s->inserted)){
      // Only confirmed candidates go to the local helper, never prefix/recent or
      // a punctuation key used to confirm. No wait for the SQLite write.
      bool linked=false;
      if(s->inserted&&s->canLearn&&s->field!=L'n'&&!learned.empty()){
        if(s->committedCaret&&context==ctx&&sameFocus()&&epoch&&epoch==contextEpoch()&&
           focusedDocument(ctx.Get())&&SetTimer(popup,trailTimer,30000,nullptr)){
          bool adjacent=s->adjacent&&s->priorCaret==trailCaret;
          auto combined=trail.advance(adjacent,full,code,chosen);
          trailCaret=s->committedCaret;linked=true;
          // Retain the legacy receipt for standalone choices.
          if(adjacent||prediction)learned=move(combined);
        }
        if(!prediction||linked)notifyChoice(learned);
      }
      // URL scopes intentionally disable ordinary typing history. Only
      // a completed command in the unchanged scope can confirm a site.
      if(s->inserted&&!address.empty()&&s->canCommand()&&s->field==scope)notifyChoice(address);
      if(!finalWriting&&s->inserted&&personalCandidates&&s->canLearn&&s->field!=L'n'&&
         context==ctx&&sameFocus()&&epoch&&epoch==contextEpoch()){
        recent+=text;
        if(recent.size()>3000)recent.erase(0,recent.size()-3000);
        if(!recent.empty()&&IS_LOW_SURROGATE(recent.front()))recent.erase(0,1);
        lastContext=ctx.Get();lastWindow=foreground;lastControl=focusWindow;lastCommit=GetTickCount64();
      }else forget();
      if(keep&&ctx==context&&writing.pinned&&writing.canPin()){
        keepAnswer();return true;
      }
      clear(linked);
      if(linked&&!immediatelyTyping)offerNext(ctx.Get());
      return true;
    }
    if(prediction){clear();return false;}
    if(s->blocked){clear();return false;}
    if(s->selectionConflict){
      note=s->guardAddress?L"请按 Ctrl+A 全选原网址，再点选":s->guardEffect?L"请取消终端选区后再点选":s->consoleLine?L"请清空后重新生成，或复制":
        keep?L"请先取消原框选区，再点选":clickedChoice&&!eligibleEdit()?L"原框有选区，按回车确认替换或复制候选":L"选区已变化或无法核对，请重新生成";
      refreshWriting();return false;
    }
    note=L"当前文本框未接受输入，请重试或按 "+keyLabel(Shortcut::Cancel)+L" 取消";show();SetTimer(popup,1,180,nullptr);return false;
  }
  // The prompt owns a normal pinyin sub-composition. Finishing one word
  // must not release the TSF context, write to the host, or train habits.
  void finishWord(){
    ahead.clear();
    stop();stopMotion();endSelection();pins.clear();resetPages();
    choices.clear();code.clear();note.clear();source.clear();selected=0;
    lastFooter.clear();widthDip=480;rowsPresented=false;
  }
  void refreshWriting(){
    show();
    if(writing.floating&&!writingBusy()&&!refilling())KillTimer(popup,1);
    else SetTimer(popup,1,querying(L'i')?55:160,nullptr);
  }
  bool startWriting(ITfContext* c){
    writing.active=true;
    if(!begin(c)||!writing.active){clear();return false;}
    if(writing.effortPicker()){
      writing.effort.load(writing.unified,writing.textPicker);
    }
    claimWriting();
    finishWord();react(BuddySpeech::Open);refreshWriting();return true;
  }
  // Only one card can receive keys from a given field. Starting another
  // request there leaves its predecessor accessible via "回原窗口" only.
  void claimWriting(){
    writing.parked=false;
    if(!owner)return;
    auto siblings=owner->commands;
    for(auto& other:siblings){
      if(other.Get()==this||!other->writing.active||other->context!=context||
         other->foreground!=foreground||other->focusWindow!=focusWindow)continue;
      other->cancelReturn();
      other->writing.parked=true;
      other->floatWriting();
    }
  }
  void floatWriting(){
    if(!writing.active)return;
    // The broker binds this short-lived page to one focused editor.
    if(writing.stickers.active){clear();return;}
    // A confirmation never follows the user into a different input field.
    writing.childPending=false;
    // Keep polling submitted choices while floating. Insertion still requires the original editor.
    // A drag out of Explorer can temporarily move focus off an empty card.
    if(emptyWriting()&&!(writing.acceptsPictures()&&(GetAsyncKeyState(VK_LBUTTON)&0x8000))){
      if(!writing.following()){clear();return;}
      restorePreview();
    }
    if(writing.floating)return;
    writing.floating=true;writing.effort.expanded=false;
    if(writing.terminalReading)stopTerminal();
    writing.terminalExpanded=false;
    if(writing.dragSelect&&GetCapture()==popup)ReleaseCapture();
    writing.dragSelect=false;
    writing.pressed=0;
    if(!code.empty()&&!writingBusy()&&!refilling()){
      // Preserve the unconfirmed pinyin but never deliver a queued choice
      // from a control that is no longer the active input target.
      writing.spelling=code+ahead.letters();
      finishWord();
    }
    refreshWriting();
  }
  void resumeWriting(){
    cancelReturn();
    if(!writing.floating)return;
    writing.floating=false;writing.pressed=0;
    if(!writingBusy()&&!sameProvider())note=writing.connectionNotice();
    refreshInputSettings();
    writing.revealCaret=true;
    if(!writingBusy()&&!refilling()&&writing.restoreSpelling()){
      code=move(writing.spelling);writing.spelling.clear();request(L'q');
    }else refreshWriting();
  }
  bool originalDocument()const{
    return sameFocus()&&focusedDocument(context.Get());
  }
  void cancelReturn(){
    if(returning.until&&popup)KillTimer(popup,returnTimer);
    if(returning.until&&note==L"正在返回原输入框…")note.clear();
    returning={};
  }
  bool returnTarget()const{
    DWORD pid=0;
    auto thread=GetWindowThreadProcessId(foreground,&pid);
    return thread&&pid==GetCurrentProcessId()&&(thread==GetCurrentThreadId()||returnControl())&&
      IsWindowVisible(foreground)&&IsWindowEnabled(foreground);
  }
  bool returnControl()const{
    return focusWindow&&GetWindowThreadProcessId(focusWindow,nullptr)==GetCurrentThreadId()&&
      GetAncestor(focusWindow,GA_ROOT)==foreground&&IsWindowEnabled(focusWindow)&&IsWindowVisible(focusWindow);
  }
  void failedReturn(){
    cancelReturn();
    if(!writing.active||!writing.floating)return;
    note=!IsWindow(foreground)?L"原窗口已关闭 · 可复制内容":
      foreground==GetForegroundWindow()?L"已回原窗口 · 请选中原输入框":L"暂时无法切回 · 可重试或复制";
    InvalidateRect(popup,nullptr,FALSE);
  }
  void finishReturn(){
    if(!returning.until)return;
    if(!writing.active||!writing.floating||!context||!popup){cancelReturn();return;}
    if(!returnTarget()||GetTickCount64()>=returning.until){failedReturn();return;}
    auto current=GetForegroundWindow();
    if(current!=foreground||IsIconic(foreground)){
      // Never reactivate the app after the user has moved on.
      if(returning.activated||(current&&current!=foreground&&current!=returning.previous))failedReturn();
      return;
    }
    if(!returning.activated){
      returning.activated=true;
      // SetFocus can reenter the host and synchronously detach this card.
      // Do this just once, never on every timer tick.
      if(focusWindow&&GetFocus()!=focusWindow){
        if(!returnControl()){failedReturn();return;}
        SetFocus(focusWindow);
      }
    }
    if(!returning.until||!writing.active||!writing.floating)return;
    // Document changes can trail WM_SETFOCUS. Do not force a TSF document
    // or synthesize a click: different fields can share the very same HWND.
    if(!originalDocument()||!returning.until||!writing.active||!writing.floating||!sameFocus())return;
    bool follow=returning.follow;
    cancelReturn();
    claimWriting();note.clear();resumeWriting();
    if(follow&&writing.active&&!writing.floating)followWriting();
  }
  void returnToEditor(bool follow){
    cancelReturn();
    if(owner)for(auto& other:owner->commands)if(other.Get()!=this)other->cancelReturn();
    bool matched=originalDocument();
    if(!writing.active||!writing.floating)return;
    if(matched){
      claimWriting();note.clear();resumeWriting();
      if(follow&&writing.active&&!writing.floating)followWriting();
      return;
    }
    if(!returnTarget()){failedReturn();return;}
    returning={GetTickCount64()+900,GetForegroundWindow(),false,follow};
    if(IsIconic(foreground)){
      if(GetWindowThreadProcessId(foreground,nullptr)==GetCurrentThreadId())ShowWindow(foreground,SW_RESTORE);
      else ShowWindowAsync(foreground,SW_RESTORE);
    }
    if(!returning.until)return;
    if(returnTarget()&&GetForegroundWindow()!=foreground)SetForegroundWindow(foreground);
    finishReturn();
    if(!returning.until)return;
    note=L"正在返回原输入框…";
    InvalidateRect(popup,nullptr,FALSE);
    if(!SetTimer(popup,returnTimer,25,nullptr))failedReturn();
  }
  bool eligibleEdit()const{
    // Only the separately framed address status can narrow the TSF scope.
    // A purpose label in a model response cannot bypass click confirmation.
    return !writing.nested()&&writing.editContext&&writing.configured()&&!writing.chatOnly&&!writing.navigation&&FieldEdit::eligible(writing.field);
  }
  bool currentEdit()const{
    return eligibleEdit()&&edit.document==context&&!edit.text.empty()&&editEpoch&&
      editEpoch==contextEpoch()&&writing.contextEnabled();
  }
  void previewEdit(wstring original,wstring replacement,wstring launch={}){
    // Discard the request and every old hit target. An in-flight mouse-up
    // for Generate / Insert cannot confirm a newly arrived destructive edit.
    stopPage();stop();writing.pressed=0;writing.moving=false;rowsPresented=false;
    if(popup&&GetCapture()==popup)ReleaseCapture();
    writing.previous={};priorEdit={};priorEditEpoch=0;
    writing.editEffect=writing.picks.effects;
    // Keep only a pinned choice set behind the explicit replacement preview.
    if(!writing.pinned||!writing.canPin()){writing.picks={};writing.turn.clear();}
    writing.asking=false;
    writing.editOriginal=move(original);writing.editReplacement=move(replacement);writing.editLaunch=move(launch);
    writing.editSelection=edit.selection;writing.editPending=true;writing.editFailed=false;
    writing.answer=L"待确认";writing.offset=0;note.clear();refreshWriting();
  }
  void confirmEdit(){
    if(confirming||!writing.editPending||writing.editFailed)return;
    if(!currentEdit()||!originalDocument()||(writing.editEffect&&!TerminalWire::launcher(writing.editLaunch))){
      writing.editFailed=true;
      note=L"原输入框或设置已变化，请重新生成";refreshWriting();return;
    }
    confirming=true;
    struct Finish{bool& flag;~Finish(){flag=false;}} done{confirming};
    auto ctx=context;
    ComPtr<Session> s;s.Attach(new Session(ctx.Get(),writing.editLaunch.empty()?writing.editReplacement:writing.editLaunch));
    s->applyEdit=true;s->edit=edit;s->expected=writing.editOriginal;
    s->expectedField=writing.field;s->editEpoch=editEpoch;s->editModel=writing;
    s->originalWindow=foreground;s->originalFocus=focusWindow;
    HRESULT result=E_FAIL;
    auto hr=ctx->RequestEditSession(client,s.Get(),TF_ES_SYNC|TF_ES_READWRITE,&result);
    s->editEpoch=0;
    if(!writing.active||!writing.editPending||ctx!=context)return;
    if(hr==S_OK&&result==S_OK){
      // Ordinary typing memory is owned by the parent, not the command card.
      // Don't re-introduce just-deleted text through its short-term context.
      if(owner)owner->forget();
      forget();
      if(writing.pinned&&writing.picks.choose(writing.picks.current,writing.answer)){
        writing.editPending=writing.editSelection=writing.editEffect=writing.editFailed=false;
        writing.editOriginal.clear();writing.editReplacement.clear();writing.editLaunch.clear();
        keepAnswer();return;
      }
      clear();return;
    }
    edit={};editEpoch=0;writing.editFailed=true;
    note=L"原文、选区已变化或不可编辑，请重新生成";refreshWriting();
  }
  void addWriting(const wstring& text){
    if(!writing.append(text))note=WritingDraft::tooLong;
    else{finishWord();onLetter();}
    refreshWriting();
  }
  void requestChild(){
    if(!writing.active||writing.floating||writingBusy()||writing.editPending||writing.childPending||
       writing.choosingPictures||!writing.answer.empty())return;
    if(!code.empty()){note=L"请先选字，再打开子指令";show();return;}
    if(writing.depth>=WritingDraft::maxDepth){note=L"最多 5 层，请先完成这一层";show();return;}
    writing.pressed=0;writing.dragSelect=writing.moving=false;
    if(popup&&GetCapture()==popup)ReleaseCapture();
    writing.childPending=true;
    refreshWriting();
    if(popup)UpdateWindow(popup);
  }
  void resolveChild(int button,bool mouse){
    if(!writing.childPending)return;
    if(button!=WritingDraft::createChild&&button!=WritingDraft::cancelChild&&button!=WritingDraft::literalLess)return;
    if(button!=WritingDraft::cancelChild&&!rowsPresented)return;
    if(button!=WritingDraft::cancelChild&&(writing.floating||!sameFocus()||
       (mouse&&!originalDocument()))){
      writing.childPending=false;floatWriting();return;
    }
    if(!writing.childPending)return; // TSF calls above may change focus.
    writing.childPending=false;
    writing.pressed=0;writing.dragSelect=writing.moving=false;
    if(popup&&GetCapture()==popup)ReleaseCapture();
    if(button==WritingDraft::cancelChild){refreshWriting();return;}
    if(button==WritingDraft::literalLess){addWriting(L"<");return;}
    if(!writingCard()||writingBusy()||writing.editPending||!writing.answer.empty()||
       writing.depth>=WritingDraft::maxDepth){refreshWriting();return;}
    WritingDraft child;
    child.active=true;child.depth=writing.depth+1;
    child.replacing=writing.hasSelection();child.hasParentText=!writing.body.empty();
    child.bindProvider(&writing);
    child.field=writing.field;child.browser=writing.browser;child.directInput=writing.directInput;
    child.effort.choice=writing.effort.choice;
    child.effort.thinking=writing.effort.thinking;
    child.effort.catalog=writing.effort.catalog;
    child.effort.page=writing.effort.page;
    writing.effort.expanded=false;
    child.navigation=writing.navigation||writing.field==L'u';
    child.omitWindow=writing.omitWindow||!writing.pictures.empty();
    child.position=writing.position;child.positioned=writing.positioned;child.dragged=writing.dragged;
    if(writing.terminalReading)stopTerminal();
    writing.terminalExpanded=false;
    parents.push_back({move(writing),move(edit),move(priorEdit),editEpoch,priorEditEpoch,full});
    edit={};priorEdit={};editEpoch=priorEditEpoch=0;
    writing=move(child);
    refreshInputSettings();
    finishWord();react(BuddySpeech::Open);refreshWriting();
  }
  void popDraft(const wstring* insert=nullptr){
    if(!writing.nested()||parents.empty())return;
    auto& frame=parents.back();
    if(insert){
      if(insert->empty()){note=L"请先输入内容，或取消返回上层";show();return;}
      if(!frame.draft.append(*insert)){note=L"填回超 20 万字，全文可复制";show();return;}
    }
    // Cancel the inner pipe before restoring the previous card. Neither
    // model text nor a pasted '<' is ever interpreted as another keystroke.
    cancelReturn();finishWord();
    if(GetCapture()==popup)ReleaseCapture();
    auto& outer=frame.draft;
    outer.floating=writing.floating;outer.parked=writing.parked;
    outer.position=writing.position;outer.positioned=writing.positioned;outer.dragged=writing.dragged;
    if(writing.navigation){outer.navigation=true;outer.attach=false;}
    outer.pressed=0;outer.dragSelect=outer.moving=false;
    writing=move(outer);edit=move(frame.edit);priorEdit=move(frame.priorEdit);
    editEpoch=frame.epoch;priorEditEpoch=frame.priorEpoch;full=frame.full;
    parents.pop_back();
    refreshInputSettings();
    if(insert){note=L"已填回上层，可继续编辑";onLetter();}
    refreshWriting();
  }
  void cancelDraft(){
    if(writing.nested())popDraft();
    else if(writing.following())restorePreview();
    else clear();
  }
  void followWriting(bool reject=false){
    if(writing.nested()||writing.editPending||writing.turn.empty()||writing.answer.empty())return;
    writing.failure.clear();
    stopPage();
    priorEdit=move(edit);priorEditEpoch=editEpoch;edit={};editEpoch=0;
    writing.previous={move(writing.body),move(writing.spelling),move(writing.answer),move(writing.parent),move(writing.dialogue),writing.attach,writing.asking,move(writing.picks),writing.rejected,writing.cursor,writing.mark};
    writing.previous.pictures=writing.pictures;
    writing.previous.terminalMode=writing.terminalMode;
    stopTerminal();
    if(!writing.pictures.empty())writing.attach=false;
    writing.rejected=reject;
    writing.picks={};
    writing.asking=false;
    writing.parent=move(writing.turn);writing.turn.clear();
    writing.body.clear();writing.spelling.clear();writing.answer.clear();writing.setCaret(0);
    writing.offset=0;finishWord();react(reject?BuddySpeech::Rethink:BuddySpeech::Follow);
    refreshInputSettings();refreshWriting();
  }
  void restorePreview(){
    stopTerminal();finishWord();
    edit=move(priorEdit);editEpoch=priorEditEpoch;priorEdit={};priorEditEpoch=0;
    auto& old=writing.previous;
    writing.body=move(old.body);writing.spelling=move(old.spelling);
    writing.setCaret(old.cursor);writing.mark=old.mark;
    writing.answer=move(old.answer);writing.turn=move(writing.parent);
    writing.parent=move(old.parent);writing.attach=old.attach;
    writing.pictures=move(old.pictures);
    writing.terminalMode=old.terminalMode;
    writing.rejected=old.rejected;
    writing.dialogue=move(old.dialogue);writing.asking=old.asking;writing.picks=move(old.picks);
    old={};writing.offset=0;react(writing.picks.rows.empty()?BuddySpeech::Result:BuddySpeech::Options);refreshWriting();
  }
  void editWriting(wstring failure={}){
    if(writing.editPending)return;
    writing.stickers={};
    writing.failure=move(failure);
    if(writing.previous.changingSites){restorePreview();return;}
    stopPage();
    if(!writing.following())writing.selection.clear();
    edit={};editEpoch=0;
    if(!writing.failed())react(BuddySpeech::Edit);
    stop();writing.turn.clear();writing.answer.clear();writing.picks={};writing.asking=false;writing.offset=0;writing.revealCaret=true;note.clear();
    refreshInputSettings();
    // Keep the original spelling on the failed card. Do not send a new
    // spelling/autocomplete request on failure or simply on returning.
    if(writing.failed()){refreshWriting();return;}
    code=move(writing.spelling);writing.spelling.clear();
    if(writing.floating){writing.spelling=move(code);code.clear();refreshWriting();}
    else if(!code.empty())request(L'q');else refreshWriting();
  }
  void addPictures(bool paste,HDROP drop=nullptr){
    if(!writingCard()||writingBusy()||writing.choosingPictures||!writing.acceptsPictures()||
       !writing.spelling.empty()||!learnableField)return;
    if(!sameProvider()){note=writing.connectionNotice();refreshWriting();return;}
    if(writing.pictures.items.size()>=DraftPictures::limit){note=DraftPictures::tooMany;refreshWriting();return;}
    auto original=context;
    writing.choosingPictures=true;
    WritingWindows::observe(popup,false);
    wstring error;
    auto batch=writing.pictures;
    bool success=false;
    try{
      vector<wstring> paths;
      if(paste||drop||DraftPictures::pick(popup,paths))success=batch.add(move(paths),drop,paste,error);
    }catch(...){error=L"无法添加图片，请缩小尺寸后再试";}
    // The modal picker or delayed clipboard rendering can pump host messages.
    if(!writing.choosingPictures||context!=original||!writing.active)return;
    writing.choosingPictures=false;
    if(!writing.acceptsPictures()||writingBusy())return;
    if(!sameProvider()){note=writing.connectionNotice();refreshWriting();return;}
    if(success){
      writing.failure.clear();
      writing.omitWindow=true;writing.attach=false;
      writing.pictures=move(batch);note.clear();
    }else note=move(error);
    if(writing.floating&&originalDocument())resumeWriting();
    else refreshWriting();
  }
  void requestStickers(const wstring& action,const wstring& argument,StickerCard::Intent intent=StickerCard::Intent::None){
    // The helper receives only the prompt or a page token. It independently
    // rechecks screenshot permission and the original window for "suggest".
    stop();
    query=L"iB\t"+to_wstring(reinterpret_cast<UINT_PTR>(foreground))+L"\t"+
      to_wstring(reinterpret_cast<UINT_PTR>(focusWindow))+L"\t"+action+L"\t"+argument;
    const bool suggest=action==L"suggest";
    writing.stickers.vision=suggest?(writing.hasVisionStage()?writing.visionNotice():L"由当前模型选词"):wstring{};
    note=intent!=StickerCard::Intent::None?WritingDraft::stickerNotice(intent,suggest):
      action==L"next"&&!writing.stickers.saved?L"正在换一批…":action.rfind(L"copy",0)==0?L"正在复制…":L"正在更新…";
    writing.pressed=0;since=GetTickCount64();lastTry=0;
    refreshWriting();tick();
  }
  void stickerAction(int button){
    if(button==4){clear();return;}
    if(button==2){editWriting();return;}
    if(writingBusy()||!rowsPresented)return;
    auto action=writing.stickers.action(button);
    if(action.empty())return;
    // A focus query can pump messages. Retain the exact page the user saw.
    auto id=writing.stickers.token;
    if(!originalDocument()||!writing.stickers.active||writingBusy()||writing.stickers.token!=id||
       !rowsPresented||!sameFocus())return;
    requestStickers(action,id);
  }
  void stickerResponse(int status,const wstring& response,ReplyIssue issue){
    stop();writing.pressed=0;
    if(status==1&&writing.stickers.read(response)){
      note.clear();react(BuddySpeech::Options);refreshWriting();return;
    }
    wstring failure=status<0?(issue==ReplyIssue::Timeout?L"表情请求超时，请稍后重试":replyProblem(issue)):
      response.rfind(L"!\t",0)==0?WritingDraft::safeFailure(wstring_view(response).substr(2)):L"表情结果格式错误，请重试";
    if(writing.stickers.token.empty())editWriting(move(failure));
    else{note=move(failure);refreshWriting();}
  }
  void toolCardResponse(const wstring& response){
    if(!context||!focusWindow||!writingBusy()||!toolCardRequest(query)||!writing.unified||!writing.acceptsToolCard()||
       !learnableField||writing.floating||!sameFocus()){
      if(writingBusy())editWriting(L"输入框已变化，请重新提交指令");
      return;
    }
    // Finish the model request before querying TSF, which can dispatch more
    // messages. A tool page owns neither an insertion nor an edit proposal.
    stop();stopPage();rowsPresented=false;
    edit={};priorEdit={};editEpoch=priorEditEpoch=0;
    writing.selection.clear();writing.turn.clear();writing.dialogue.clear();writing.failure.clear();
    writing.picks={};writing.pinGuide={};writing.pinned=writing.pinnedInput=false;
    writing.offset=writing.pressed=0;writing.asking=writing.effort.expanded=false;
    writing.stickers.active=true;
    auto original=context;
    ComPtr<Session> check;check.Attach(new Session(original.Get(),L""));
    check->prefixOnly=true;
    HRESULT result=E_FAIL;
    auto hr=original->RequestEditSession(client,check.Get(),TF_ES_READ|TF_ES_SYNC,&result);
    bool current=SUCCEEDED(hr)&&SUCCEEDED(result)&&check->canCommand()&&check->canLearn&&
      check->field==writing.field&&originalDocument();
    if(context!=original||!writing.stickers.active||!writing.stickers.token.empty()||writingBusy())return;
    if(!current||!sameFocus()||!sameProvider()){clear();return;}
    stickerResponse(1,response,ReplyIssue::None);
  }
  void submitWriting(){
    if(writingBusy()||!writing.answer.empty()||writing.choosingPictures)return;
    if(!ahead.empty()){note=L"请先确认正在拼写的文字";show();return;}
    if(!sameFocus()||disabled(context.Get())){floatWriting();return;}
    const bool resolved=!code.empty()&&preview.empty()&&selected<int(choices.size())&&!choices[selected].empty()&&
      (selected!=0||!source.empty()||!pins.empty());
    auto intent=code.empty()?writing.stickerIntent(writing.body):
      resolved&&writing.retainedSize()<96?writing.stickerIntent(writing.withSpelling(choices[selected])):StickerCard::Intent::None;
    bool stickers=intent!=StickerCard::Intent::None;
    // A pending pinyin candidate has no screenshot disclosure. It may
    // still request a generic reaction without sending anything to a model.
    const auto disclosed=intent==StickerCard::Intent::Context&&code.empty()&&rowsPresented?
      writing.stickerScreenPrompt:wstring{};
    if(!stickers&&!sameProvider()){
      note=writing.connectionNotice();refreshWriting();return;
    }
    if(!stickers&&!writing.configured()){
      note=writing.modelLabel==L"兼容 API"?L"请在设置中填写兼容 API 地址和模型":
        writing.modelLabel==L"AI"?L"请在设置中连接模型":L"请在设置中填写 "+writing.modelLabel+L" 的 API 密钥";
      refreshWriting();return;
    }
    if(!stickers&&refreshInputSettings(true)){
      note=L"设置已更新，请核对后再提交";refreshWriting();return;
    }
    const bool withPreview=writing.previewMode();
    if(withPreview&&writing.terminalReading)return;
    if(!code.empty()&&writing.retainedSize()+code.size()>WritingDraft::limit){
      note=WritingDraft::tooLong;refreshWriting();return;
    }
    if(code.empty()&&writing.spelling.empty()&&writing.body.find_first_not_of(L" \t\r\n　")==wstring::npos){
      if(writing.pictures.empty()){
        note=L"请先输入指令   "+keyLabel(Shortcut::Literal)+L" 可输入原文";refreshWriting();return;
      }
      writing.body=L"请描述所附图片的内容。";writing.setCaret(writing.body.size());
    }
    // Recheck for every command, including text-only submissions. A URL
    // permits an explicit request without enabling learning or screenshots.
    auto original=context;
    ComPtr<Session> check;check.Attach(new Session(original.Get(),L""));
    const auto caller=!writing.nested()&&writing.field==L'd'&&
      !writing.navigation?modulePath(nullptr):wstring{};
    const bool terminalHost=TerminalWire::caller(caller);
    const bool console=!writing.chatOnly&&ConsoleWire::caller(caller),terminal=!writing.chatOnly&&terminalHost;
    check->consoleLine=console;
    check->captureEdit=!stickers&&!writing.nested()&&writing.editContext&&!writing.chatOnly&&!writing.navigation&&
      !(writing.terminalControls()&&writing.terminalMode)&&epoch&&epoch==contextEpoch()&&writing.contextEnabled()&&originalDocument();
    check->expectedField=writing.field;check->editEpoch=epoch;check->editModel=writing;
    HRESULT result=E_FAIL;
    auto hr=original->RequestEditSession(client,check.Get(),TF_ES_READ|TF_ES_SYNC,&result);
    if(context!=original||!sameFocus()||!writing.active||disabled(original.Get())){floatWriting();return;}
    if(FAILED(hr)||FAILED(result)||!check->canCommand()||check->field!=writing.field||!focusWindow){
      note=L"输入框已变化或受保护，请重新打开";refreshWriting();return;
    }
    if(stickers){
      if(!check->canLearn||terminalHost||writingBusy())return;
      if(!code.empty()){
        if(!preview.empty()||selected>=int(choices.size())||choices[selected].empty()||
           writing.stickerIntent(writing.withSpelling(choices[selected]))!=intent)return;
        writing.append(choices[selected]);
      }
      if(writing.stickerIntent(writing.body)!=intent)return;
      bool suggest=disclosed==writing.body&&writing.suggestSticker(check->canLearn);
      finishWord();writing.failure.clear();writing.effort.expanded=false;
      writing.stickers.active=true;writing.stickers.saved=intent==StickerCard::Intent::Saved;
      requestStickers(suggest?L"suggest":L"find",writing.body,intent);return;
    }
    if(!sameProvider()){
      note=writing.connectionNotice();refreshWriting();return;
    }
    if(!writing.pictures.empty()&&(!writing.acceptsPictures()||!check->canLearn)){
      note=L"请在普通输入框中添加图片";refreshWriting();return;
    }
    if(terminalHost&&(!check->canLearn||writing.terminalContext!=writing.contextEnabled()||
       (writing.terminalContext&&writing.terminalMode!=terminalReadMode()))){
      note=L"终端或设置已变化，请重新打开指令";refreshWriting();return;
    }
    const bool attach=writing.captureForSubmit(check->canLearn);
    // Keep the displayed interpretation, including a streamed first choice.
    // Never submit a stale placeholder while the fast lookup is pending.
    if(!code.empty()&&preview.empty()&&selected<int(choices.size())&&!choices[selected].empty()&&
       (selected!=0||!source.empty()||!pins.empty())){
      if(!writing.append(choices[selected])){note=WritingDraft::tooLong;show();return;}
    }else if(withPreview&&!writing.terminalReady()&&!code.empty()){
      note=L"先确认拼音，再预览终端文本";show();return;
    }else if(!writing.previous.changingSites&&!code.empty())writing.spelling=code;
    writing.failure.clear();
    finishWord();
    // A persistent preview preference never starts collection on focus.
    // The first click is local. Only a second submission can use the token.
    if(withPreview&&!writing.terminalReady()){beginTerminalRead();return;}
    // The optional image marker is geometry only. The edit-capable envelope
    // below is opt-in by context, provider and the current TSF field.
    wstring mark;
    RECT bounds={};
    const auto& r=check->caret;
    if(attach&&writing.configured()&&check->visibleRange&&GetWindowRect(foreground,&bounds)&&
       bounds.right>bounds.left&&bounds.bottom>bounds.top&&r.left>=bounds.left&&r.right>=r.left&&
       r.right<=bounds.right&&r.top>=bounds.top&&r.bottom<=bounds.bottom){
      auto x=[&](LONG p){return to_wstring(MulDiv(p-bounds.left,10000,bounds.right-bounds.left));};
      auto y=[&](LONG p){return to_wstring(MulDiv(p-bounds.top,10000,bounds.bottom-bounds.top));};
      mark=x(r.left)+L","+y(r.top)+L","+x(r.right)+L","+y(r.bottom);
    }
    query=writing.commandHeader(attach,!mark.empty())+writing.commandBody()+L"\t"+writing.spelling+(full?L"\tf\t":L"\ts\t")+writing.parent;
    if(writing.previous.changingSites)query+=L"#0:"+writing.selectionFrame();
    else if(!writing.parent.empty()&&writing.rejected)query+=L"#0";
    else if(!writing.parent.empty()&&!writing.previous.picks.rows.empty())
      query+=L"#"+to_wstring(1+writing.previous.picks.current);
    query+=L"\t"+wstring(1,writing.field)+L"\t"+to_wstring(reinterpret_cast<UINT_PTR>(foreground))+
           L"\t"+to_wstring(reinterpret_cast<UINT_PTR>(focusWindow));
    if(!mark.empty())query+=L"\t"+mark;
    query+=writing.pictures.suffix();
    query+=writing.terminalSuffix(terminal);
    edit={};editEpoch=0;writing.dialogue.clear();
    if(writing.nested()){
      query=L"i~n\t"+parents.back().draft.childContext(writing.navigation)+L"\t"+query;
    }else if(check->captureEdit&&!check->edit.text.empty()&&check->editEpoch==contextEpoch()&&
       writing.contextEnabled()&&originalDocument()){
      edit=move(check->edit);editEpoch=check->editEpoch;
      query=(console?L"i~y\t":terminal?L"i~W\t":L"i~m\t")+query+(edit.selection?L"\tS":L"\tL")+edit.text;
    }else query=(writing.chatOnly?L"if\t":console?L"i~z\t":terminal?L"i~V\t":L"i~k\t")+query;
    if(query.size()+(writing.effortPicker()?CommandEffort::headerSize:0)>WritingDraft::packetLimit+(writing.nested()?WritingDraft::limit:0)){
      editWriting(writing.nested()?L"选区和子指令过长，请缩短后再试":L"指令和附加信息过长，请用独立聊天");return;
    }
    if(withPreview)stopTerminal(); // Only the single-use reference is in the request.
    queryNeedsContext=terminalHost&&writing.terminalContext;
    react(BuddySpeech::Working);
    since=GetTickCount64();lastTry=0;
    if(writing.effortPicker())writing.effort.begin(since);
    else writing.effort.progress.clear();
    refreshWriting();tick();
  }
  void writingResponse(int status,const wstring& response,vector<wstring> launches={},ReplyIssue issue=ReplyIssue::None){
    if(StickerWire::request(query)){stickerResponse(status,response,issue);return;}
    const bool transfer=query.rfind(L"it\t",0)==0;
    auto failure=WritingDraft::replyFailure(status,response,issue);
    if(!failure.empty()){
      if(transfer){
        stop();note.clear();writing.failure=move(failure);refreshWriting();
      }else editWriting(move(failure));
      return;
    }
    // A batch change can only replace the card with another address offer.
    // Retain the previous card on cancellation, stale focus or no new hits.
    const bool changing=writing.previous.changingSites;
    if(changing){
      CommandChoices next;wstring id,label;
      bool list=status>0&&next.read(response,id,label)&&!id.empty()&&
        next.rows.size()>writing.selection.size()&&label.rfind(L"网址",0)==0;
      for(size_t i=0;list&&i<writing.selection.size();++i)
        list=next.rows[i].value==writing.selection[i].value;
      bool single=status>0&&writing.selection.empty()&&response.rfind(L"+@\t",0)==0&&
        WritingDraft::turnAt(response,3)&&response.compare(35,3,L"\t网址")==0;
      if(!list&&!single){
        editWriting(L"未收到可用的新网址，已保留原列表");return;
      }
    }
    if(writing.nested()&&status>0&&response.rfind(L"+\t",0)!=0&&response.rfind(L"~#\t\t",0)!=0&&
       response.rfind(L"~@\t\t",0)!=0&&response.rfind(L"!\t",0)!=0){
      editWriting(L"子指令未返回可用文本，请重试");return;
    }
    if(status>0&&response==L"~\tchat"){clear();return;}
    if(transfer){
      stop();note.clear();writing.failure=L"转聊天未收到有效确认，请重试";
      refreshWriting();return;
    }
    const bool console=ConsoleWire::enabled(query),terminal=TerminalWire::enabled(query);
    const bool effects=response.rfind(L"~V\t",0)==0;
    if(effects&&(status!=1||!TerminalWire::extended(query)||launches.empty()||writing.field!=L'd')){
      editWriting(L"特效与当前终端不匹配，请重新生成");return;
    }
    if(!launches.empty()&&(status!=1||!TerminalWire::managed(query)||writing.nested()||writing.navigation||writing.chatOnly)){
      editWriting(L"终端任务与当前窗口不匹配");return;
    }
    bool editRequest=query.rfind(L"i~m\t",0)==0||query.rfind(L"i~y\t",0)==0||TerminalWire::editing(query);
    edit.terminalCommand=terminal&&editRequest;
    if(response.rfind(L"!E\t",0)==0){
      edit.consoleScript=console;
      wstring original,next;
      if(status==1&&editRequest&&currentEdit()&&edit.proposal(response,original,next,!launches.empty()&&TerminalWire::extended(query))&&
         (launches.empty()||edit.matches(original,launches.front())))
        previewEdit(move(original),move(next),launches.empty()?wstring{}:move(launches.front()));
      else{
        editWriting(L"无法核对原文，请重新生成");
      }
      return;
    }
    if(status==2){streamed=true;since=GetTickCount64();}
    else stop();
    writing.offset=0;writing.picks={};writing.pinGuide={};
    if(status>0&&(effects?writing.picks.readEffects(response,writing.turn,writing.dialogue,launches):
                          writing.picks.read(response,writing.turn,writing.dialogue,console&&status==1))){
      if(!launches.empty()&&(launches.size()!=writing.picks.rows.size()||
         any_of(writing.picks.rows.begin(),writing.picks.rows.end(),[](const auto& row){return !FieldEdit::plain(row.value);}))){
        editWriting(L"终端命令与启动项不匹配，请重新生成");return;
      }
      if(effects)writing.pressed=0;
      else writing.picks.launches=move(launches);
      writing.terminalPreview=terminal||writing.picks.managed();
      edit.consoleScript=writing.picks.scripts;
      // The broker snapshots the pinned prefix on the new turn. Use the
      // new row handles so repeated changes need no unbounded history.
      if(changing){
        for(size_t i=0;i<writing.selection.size();++i){
          writing.selection[i].turn=writing.turn;writing.selection[i].index=int(i);
        }
      }else writing.selection.clear();
      writing.pinnedInput=false;
      writing.asking=false;writing.previous={};priorEdit={};priorEditEpoch=0;
      if(writing.dialogue.rfind(L"网址",0)==0)writing.attach=false;
      react(BuddySpeech::Options);
      writing.picks.choose(int(writing.selection.size()),writing.answer);note.clear();refreshWriting();return;
    }
    bool linked=response.size()>36&&(response.rfind(L"+@\t",0)==0||response.rfind(L"?@\t",0)==0)&&response[35]==L'\t'&&
      all_of(response.begin()+3,response.begin()+35,[](wchar_t c){return iswxdigit(c)!=0;});
    size_t labelEnd=linked?response.find(L'\t',36):wstring::npos;
    linked=linked&&labelEnd>36&&labelEnd<=100;
    size_t start=linked?labelEnd+1:2;
    if(linked&&response.find_first_not_of(L" \r\n\t　",start)==wstring::npos){
      editWriting(replyProblem(ReplyIssue::Empty));return;
    }
    if(status>0&&response.size()>start&&(linked||response.rfind(L"+\t",0)==0)&&
       WritingDraft::displayable(response.data()+start,response.size()-start,true)&&
       none_of(response.begin()+start,response.end(),[](wchar_t c){return c<32&&c!=L'\n';})){
      auto value=response.substr(start);
      if(terminal&&response[0]==L'+'&&!FieldEdit::plain(value)){
        editWriting(L"终端只接受完整的单行命令，请重新生成");return;
      }
      writing.asking=linked&&response[0]==L'?';
      writing.selection.clear();
      writing.terminalPreview=terminal&&!writing.asking;
      writing.picks.launches=move(launches);
      writing.turn=linked?response.substr(3,32):L"";
      writing.dialogue=linked?response.substr(36,labelEnd-36):L"";
      // UI Automation may resolve an address bar even when TSF reported text.
      if(writing.dialogue.rfind(L"网址 · ",0)==0)writing.attach=false;
      react(writing.asking?BuddySpeech::Ask:BuddySpeech::Result);
      writing.previous={};priorEdit={};priorEditEpoch=0;
      writing.answer=move(value);note.clear();refreshWriting();return;
    }
    editWriting(replyProblem(ReplyIssue::Invalid));
  }
  // Keep the URL stream and selection live while the broker opens its own
  // window. Its acknowledgement can never reach writingResponse or commit.
  void stopPage(){
    if(pageUntil&&popup)KillTimer(popup,pageTimer);
    pageUntil=0;page.close();writing.pageRequest.clear();
  }
  void pollPage(){
    if(!pageUntil)return;
    if(!writing.samePageRequest()){stopPage();return;}
    if(!sameProvider()){stopPage();note=writing.connectionNotice();refreshWriting();return;}
    bool expired=GetTickCount64()>=pageUntil;
    if(!expired&&!page.connected()&&!page.connect(writing.pageRequest,nullptr,apiSender()))return;
    wstring reply;
    int status=page.poll(reply);
    if(!status&&!expired)return;
    stopPage();
    if(WritingDraft::pageAccepted(status,reply,note)){clear();return;}
    InvalidateRect(popup,nullptr,FALSE);
  }
  // A preview is independent of pinyin, generation and task responses. Closing
  // this channel cancels the pending probe and discards its result on a switch.
  void stopTerminal(){
    if(terminalUntil&&popup)KillTimer(popup,terminalTimer);
    terminalUntil=0;terminalRead.close();terminalRequest.clear();writing.resetTerminal();
  }
  void pollTerminal(){
    if(!terminalUntil)return;
    if(!writing.terminalReading||!writing.terminalControls()||writing.terminalMode!=1||
       writing.floating||writingBusy()){stopTerminal();return;}
    const auto now=GetTickCount64();
    wstring reply;
    if(!sameFocus()||!context||disabled(context.Get()))reply=L"!\t终端焦点已变化";
    else if(!writing.contextEnabled()||terminalReadMode()!=1)reply=L"!\t终端或设置已变化";
    else if(now>=terminalUntil)reply=L"!\t读取超时，请重新读取";
    else{
      if(!terminalRead.connected()&&!terminalRead.connect(terminalRequest,nullptr,apiSender())){
        if(!inHelper&&(!lastLaunch||now-lastLaunch>5000)){lastLaunch=now;startHelper();}
        return;
      }
      int status=terminalRead.poll(reply);
      if(!status)return;
      if(status!=1)reply=L"!\t读取中断，请重新读取";
      else if(terminalReadMode()!=1||!writing.contextEnabled()||!originalDocument())
        reply=L"!\t终端或设置已变化";
    }
    if(!terminalUntil)return;
    stopTerminal();
    writing.terminalReply(reply);
    writing.terminalExpanded=writing.terminalReady();
    writing.pressed=0;
    if(writingCard()){note.clear();refreshWriting();}
  }
  void beginTerminalRead(){
    stopTerminal();note.clear();
    auto original=context;
    if(!allowHelper||!learnableField||terminalReadMode()!=1||!writing.contextEnabled()||
       !TerminalWire::caller(modulePath(nullptr))||!focusWindow||!originalDocument()){
      writing.terminalError=L"请回到原终端输入区";
    }else{
      ComPtr<Session> check;check.Attach(new Session(original.Get(),L""));
      check->expectedField=writing.field;
      HRESULT result=E_FAIL;
      auto hr=original->RequestEditSession(client,check.Get(),TF_ES_READ|TF_ES_SYNC,&result);
      if(context!=original||!writing.terminalControls()||writing.terminalMode!=1||writing.floating)return;
      if(FAILED(hr)||FAILED(result)||!check->canLearn||!check->canCommand()||
         check->field!=writing.field||!sameFocus()||disabled(original.Get())||!writing.contextEnabled()){
        writing.terminalError=L"输入区已切换或受保护";
      }else if(!popup||!SetTimer(popup,terminalTimer,45,nullptr)){
        writing.terminalError=L"无法启动读取，请重试";
      }else{
        terminalRequest=L"iR\t"+to_wstring(reinterpret_cast<UINT_PTR>(foreground))+L"\t"+
          to_wstring(reinterpret_cast<UINT_PTR>(focusWindow));
        terminalUntil=GetTickCount64()+9500;
        writing.terminalReading=true;
      }
    }
    refreshWriting();
    if(terminalUntil)pollTerminal();
  }
  bool chooseAnswer(int index){
    if(writingBusy()||writing.editPending||writing.childPending)return false;
    auto& rows=writing.picks;
    int first=rows.first(),last=rows.current;
    if(!rows.choose(index,writing.answer))return false;
    if(last!=rows.current)react(BuddySpeech::Browse);
    writing.offset=0;note.clear();
    if(first!=rows.first()){
      writing.pressed=0;
      refreshWriting();
    }else InvalidateRect(popup,nullptr,FALSE);
    return true;
  }
  void writingAction(int button,bool mouse=false){
    if(!writing.active||writing.choosingPictures)return;
    if(writing.stickers.active){stickerAction(button);return;}
    if(writing.childPending){resolveChild(button,mouse);return;}
    if(mouse&&button==WritingDraft::settingsButton){openCardSettings();return;}
    if(button==WritingDraft::pinButton){
      if(!mouse||writingBusy()||!writing.canPin())return;
      writing.pinGuide.active=false;
      writing.pinned=!writing.pinned;
      writing.pinnedInput=false;
      note.clear();refreshWriting();return;
    }
    if(mouse&&!writingBusy()&&!writing.floating&&writing.terminalControls()){
      if(button==WritingDraft::terminalRetry&&writing.terminalMode==1){beginTerminalRead();return;}
      if(button==WritingDraft::terminalToggle&&writing.terminalMode==1&&writing.terminalReady()){
        writing.terminalExpanded=!writing.terminalExpanded;
        writing.effort.expanded=false;refreshWriting();return;
      }
    }
    if(mouse&&!writingBusy()&&writing.acceptsPictures()){
      if(button==DraftPictures::addButton){addPictures(false);return;}
      int i=button-DraftPictures::removeButton;
      if(i>=0&&i<int(writing.pictures.items.size())){
        writing.pictures.items.erase(writing.pictures.items.begin()+i);
        writing.failure.clear();
        note.clear();refreshWriting();return;
      }
    }
    if(mouse&&writing.effortPicker()&&!writing.floating&&!writingBusy()&&!writing.editPending&&writing.answer.empty()&&
       writing.effort.select(button)){
      refreshWriting();return;
    }
    if(writing.editPending){
      if(button==2||button==4){clear();return;}
      if(mouse&&button==5&&!writing.editLaunch.empty()){
        note=writing.copy(popup)?L"已复制原命令":L"复制失败，请重试";InvalidateRect(popup,nullptr,FALSE);return;
      }
      if(button!=1||writing.editFailed)return;
      if(!mouse){note=L"请点击确认按钮，或按 "+keyLabel(Shortcut::Cancel)+L" 取消";InvalidateRect(popup,nullptr,FALSE);return;}
    }
    if(button>=WritingDraft::siteButton&&button<=WritingDraft::clearSitesButton){
      if(!mouse||writingBusy()||!writing.pageRequest.empty()||!writing.canMakePage())return;
      if(button==WritingDraft::clearSitesButton)writing.selection.clear();
      else if(!writing.toggleSite(button-WritingDraft::siteButton))return;
      note.clear();refreshWriting();return;
    }
    if(button==WritingDraft::prevChoices||button==WritingDraft::nextChoices){
      chooseAnswer(writing.picks.pageTarget(button==WritingDraft::nextChoices?1:-1));
      return;
    }
    int clickedIndex=-1;
    if(WritingDraft::choiceButton(button)){
      clickedIndex=writing.picks.atSlot(button-10);
      if(!chooseAnswer(clickedIndex)||!mouse||!writing.clickToFill())return;
      // Continue through the same focus, selection and replacement checks
      // as the explicit Insert button. Keys and the wheel only chooseAnswer.
      button=1;
    }
    if(button==4){if(writing.nested())popDraft();else clear();return;}
    if(WritingDraft::pageAction(button)){
      if(writingBusy()||!writing.beginPage(button,mouse))return;
      // No editor access, even on a floating card. Never steal focus back
      // from the progress window or insert anything in the address bar.
      note.clear();
      if(!allowHelper||!sameProvider()||!SetTimer(popup,pageTimer,45,nullptr)){
        stopPage();note=L"无法打开网页工具，请检查模型设置";
      }else{
        pageUntil=GetTickCount64()+5000;
        pollPage();
      }
      InvalidateRect(popup,nullptr,FALSE);return;
    }
    if(writing.nested()&&(button==6||button==7||button==8))return;
    if(button==5||(button==1&&writing.copyAddressAnswer())){
      if(writing.copy(popup)){note=L"已复制";react(BuddySpeech::Copied);}
      else note=L"复制失败，请重试";
      InvalidateRect(popup,nullptr,FALSE);return;
    }
    if(button==7&&!writingBusy()&&writing.configured()){
      if(!sameProvider()){note=writing.connectionNotice();refreshWriting();return;}
      if(!writing.turn.empty()&&!writing.answer.empty()){
        writing.failure.clear();
        stop();query=L"it\t"+writing.turn+writing.pictures.suffix();since=GetTickCount64();lastTry=0;
        note=L"正在打开聊天…";refreshWriting();tick();return;
      }
      if(!writing.floating&&writing.answer.empty()){
        writing.failure.clear();
        writing.chatOnly=!writing.chatOnly;react(writing.chatOnly?BuddySpeech::Chat:BuddySpeech::Insert);note.clear();refreshWriting();
      }
      return;
    }
    if(query.rfind(L"it\t",0)==0){
      if(button==2){stop();note.clear();refreshWriting();}
      return;
    }
    if(button==2&&writingBusy()){editWriting();return;}
    if(writing.passesTyping()&&owner&&owner->composing()&&(button==1||button==6||button==8)){
      note=L"请先完成原窗口的拼音输入";InvalidateRect(popup,nullptr,FALSE);return;
    }
    // Checking TSF focus may dispatch another action. Keep a copy of the
    // selected launch command, never a row pointer across the focus check.
    wstring effectTicket;
    if(button==1&&writing.picks.effects){
      const auto* selected=writing.picks.insertion(writing.answer);
      if(!selected){note=L"特效启动命令已失效，请重新生成";refreshWriting();return;}
      effectTicket=*selected;
    }
    if(writing.floating||!sameFocus()||disabled(context.Get())||((mouse||writing.picks.effects)&&!originalDocument())){
      floatWriting();
      if(!writing.active)return;
      if(mouse&&clickedIndex<0&&(button==1||button==6)&&!writingBusy())returnToEditor(button==6);
      return;
    }
    // Resolving the original TSF document can pump messages.
    if(clickedIndex>=0&&(!writing.clickToFill()||writing.picks.current!=clickedIndex))return;
    if(button==8){
      if(!writing.canReject()||writingBusy()||!writing.pageRequest.empty())return;
      if(!writing.canMakePage()){followWriting(true);return;}
      if(writing.selection.size()>=WritingDraft::maxSites){
        note=L"已勾选 5 项，取消一项后可换批";refreshWriting();return;
      }
      followWriting(true);
      if(!writing.following())return;
      auto& prior=writing.previous;
      prior.changingSites=true;
      writing.body=prior.body;writing.spelling=prior.spelling;
      writing.setCaret(prior.cursor);writing.mark=prior.mark;
      writing.navigation=true;writing.attach=false;
      submitWriting();
      if(writing.previous.changingSites&&!writingBusy()){
        auto reason=note;restorePreview();note=move(reason);refreshWriting();
      }
      return;
    }
    if(button==6){followWriting();return;}
    if(button==2){editWriting();return;}
    if(button!=1||writingBusy())return;
    if(writing.picks.effects||!effectTicket.empty()){
      const auto* selected=writing.picks.insertion(writing.answer);
      if(!writing.picks.effects||!selected||*selected!=effectTicket||!writing.clickToFill()||
         !sameProvider()||!TerminalWire::caller(modulePath(nullptr))){
        note=L"终端、模型或特效已变化，请重新生成";refreshWriting();return;
      }
    }
    if(writing.nested()){
      if(writing.answer.empty())submitWriting();else popDraft(&writing.answer);
      return;
    }
    if(writing.editPending){confirmEdit();return;}
    if(writing.asking){followWriting();return;}
    // A normal candidate can itself replace a live selection. Intercept
    // this at the point of choice so multi-answer cards remain usable.
    // Never concatenate an entire JS command with a previous one. With no
    // selection, only a verifiable full line can enter the replacement UI.
    auto insert=writing.picks.insertion(writing.answer);
    if(!insert||(writing.terminalPreview&&insert->size()>TerminalWire::commandLimit)){
      note=L"候选已变化，请重新生成";refreshWriting();return;
    }
    if(!writing.answer.empty()&&eligibleEdit()&&(edit.selection||(writing.picks.scripts&&!edit.text.empty()))){
      edit.requireLine=writing.picks.scripts&&!edit.selection;
      if(!currentEdit()||!edit.matches(edit.text,writing.answer,writing.picks.managed())||
         (writing.picks.managed()&&!edit.matches(edit.text,*insert))){
        note=edit.requireLine?L"请清空后重新生成，或复制":L"无法核对替换内容，请复制或重新生成";
        refreshWriting();return;
      }
      previewEdit(edit.text,writing.answer,writing.picks.managed()?*insert:wstring{});return;
    }
    if(!writing.answer.empty())commit(*insert,L"",true,clickedIndex>=0);
    else submitWriting();
  }
  bool writingWindow(HWND w,UINT msg,WPARAM a,LPARAM b){
    if(msg==WM_CAPTURECHANGED){
      if(writing.pressed==WritingDraft::settingsButton)InvalidateRect(w,&writing.settingsBox,FALSE);
      writing.pressed=0;writing.moving=writing.dragSelect=false;return true;
    }
    bool draft=!writing.stickers.active&&!writingBusy()&&writing.answer.empty()&&writing.spelling.empty()&&!writing.editPending&&!writing.childPending;
    if(msg==WM_MOUSEWHEEL){
      if(writing.childPending)return true;
      int delta=-int(short(HIWORD(a)))*px(64)/WHEEL_DELTA;
      POINT pt={short(LOWORD(b)),short(HIWORD(b))};ScreenToClient(w,&pt);
      if(writing.picks.paged()&&PtInRect(&writing.choiceArea,pt)){
        chooseAnswer(writing.picks.wheelTarget(short(HIWORD(a))));
        return true;
      }
      if(writing.showTerminalText()&&PtInRect(&writing.terminalView,pt))writing.scrollTerminal(delta);
      else writing.scroll(delta);
      InvalidateRect(w,nullptr,FALSE);return true;
    }
    if(msg==WM_MOUSEMOVE){
      if(writing.dragSelect&&GetCapture()==w&&draft&&!writing.floating){
        auto base=writing.anchor();
        if(writing.placeCaret(b)){writing.mark=base;InvalidateRect(w,nullptr,FALSE);}
      }
      if(writing.moving&&GetCapture()==w){
        POINT mouse;
        if(GetCursorPos(&mouse)){
          writing.dragged=writing.positioned=true;
          writing.position={mouse.x-writing.grab.x,mouse.y-writing.grab.y};
          show();
        }
      }
      SetCursor(LoadCursorW(nullptr,writing.hit(b)?IDC_HAND:draft&&writing.inDraft(b)?IDC_IBEAM:
        short(HIWORD(b))<px(41)?IDC_SIZEALL:IDC_ARROW));return true;
    }
    if(msg==WM_LBUTTONDOWN){
      // The return button becomes Generate/Insert/Confirm in the same spot.
      // Ignore the second press of a double click, not an intentional Enter.
      if(returnClick){
        POINT pt={short(LOWORD(b)),short(HIWORD(b))};ClientToScreen(w,&pt);
        bool twice=GetTickCount64()-returnClick<=GetDoubleClickTime()&&
          abs(pt.x-returnPoint.x)<=GetSystemMetrics(SM_CXDOUBLECLK)/2&&
          abs(pt.y-returnPoint.y)<=GetSystemMetrics(SM_CYDOUBLECLK)/2;
        returnClick=0;
        if(twice){writing.pressed=0;return true;}
      }
      cancelReturn();
      if(rowsPresented){
        const int hit=writing.hit(b);
        // Returning by mouse/Alt+Tab may not have routed a key through the
        // original TSF document yet. Only resume an already focused card.
        // Do not bring any window forward or turn a parked preview into input.
        if(WritingDraft::choiceButton(hit)&&writing.floating&&writing.supportsChoiceFill()&&
           !writingBusy()&&!(owner&&owner->composing())&&sameProvider()&&originalDocument()){
          if(!writing.floating||!writing.supportsChoiceFill()||!sameFocus())return true;
          resumeWriting();
          UpdateWindow(w); // Repaint before checking the same row after resume.
          if(!writing.clickToFill()||!rowsPresented||writing.hit(b)!=hit||!sameFocus())return true;
        }
        writing.pressed=hit;
        if(writing.pressed==WritingDraft::settingsButton)InvalidateRect(w,&writing.settingsBox,FALSE);
        if(!writing.pressed&&draft){
          UpdateWindow(w);
          auto base=writing.anchor();
          if(writing.placeCaret(b)){
            if(a&MK_SHIFT)writing.mark=base;
            note.clear();
            if(writing.floating)returnToEditor(false);
            else{writing.dragSelect=true;SetCapture(w);}
            InvalidateRect(w,nullptr,FALSE);return true;
          }
        }
        if(!writing.pressed&&short(HIWORD(b))<px(41)){
          writing.moving=true;
          writing.grab={short(LOWORD(b)),short(HIWORD(b))};
        }
        if(writing.pressed||writing.moving)SetCapture(w);
      }
      return true;
    }
    if(msg==WM_LBUTTONUP){
      int pressed=writing.pressed;writing.pressed=0;writing.moving=writing.dragSelect=false;
      if(pressed==WritingDraft::settingsButton)InvalidateRect(w,&writing.settingsBox,FALSE);
      if(GetCapture()==w)ReleaseCapture();
      if(pressed&&pressed==writing.hit(b)&&rowsPresented){
        if(writing.childPending||WritingDraft::pageAction(pressed)||(writing.floating&&(pressed==1||pressed==6))||
           (pressed==1&&writing.pinned)||
           (WritingDraft::choiceButton(pressed)&&writing.clickToFill())||
           (writing.nested()&&(pressed==4||(pressed==1&&!writing.answer.empty())))){
          returnClick=GetTickCount64();
          returnPoint={short(LOWORD(b)),short(HIWORD(b))};ClientToScreen(w,&returnPoint);
        }
        writingAction(pressed,true);
      }
      return true;
    }
    return msg==WM_RBUTTONDOWN;
  }
  static bool draftEditKey(WPARAM k,bool ctrl,bool shift){
    return k==VK_LEFT||k==VK_RIGHT||k==VK_UP||k==VK_DOWN||k==VK_HOME||k==VK_END||
      k==VK_DELETE||(ctrl&&!shift&&(k=='A'||k=='C'||k=='X'));
  }
  void editDraft(WPARAM k,bool shift,bool ctrl,bool repeat){
    note.clear();
    if(ctrl&&(k=='C'||k=='X')){
      if(repeat||!writing.hasSelection())return;
      auto body=writing.body;
      auto a=writing.rangeStart(),b=writing.rangeEnd();
      bool copied=writing.copy(popup,true);
      if(!writing.active||writing.floating||!sameFocus()||body!=writing.body||
         a!=writing.rangeStart()||b!=writing.rangeEnd())return;
      if(!copied)note=L"复制失败，原文已保留";
      else if(k=='X')writing.erase();
      else note=L"已复制选中文字";
    }else if(ctrl&&k=='A')writing.selectAll();
    else if(k==VK_DELETE)writing.eraseForward();
    else if(k==VK_LEFT||k==VK_RIGHT)writing.moveCaret(k==VK_RIGHT,shift);
    else{
      auto base=writing.anchor();
      if(ctrl)writing.setCaret(k==VK_HOME||k==VK_UP?0:writing.body.size());
      else{
        // Consecutive edits can precede WM_PAINT. Use the latest wrapping.
        UpdateWindow(popup);
        if(!writing.moveLine(k))return;
      }
      if(shift)writing.mark=base;
    }
    refreshWriting();
  }
  bool writingKey(WPARAM k,bool shift,bool ctrl,LPARAM flags){
    bool repeat=(flags&(1LL<<30))!=0;
    if(writing.stickers.active){
      if(!repeat&&!ctrl&&!shift){
        if(k==VK_ESCAPE)clear();
        else if(k==VK_BACK)editWriting();
        else if(k==VK_NEXT)stickerAction(StickerCard::next);
        else if(k==VK_PRIOR)stickerAction(StickerCard::previous);
        else if(k>='1'&&k<='6')stickerAction(StickerCard::copy+int(k-'1'));
      }
      return true;
    }
    if(writing.childPending){
      if(!repeat&&!ctrl&&!shift){
        if(k==VK_ESCAPE)resolveChild(WritingDraft::cancelChild,false);
        else if(k==VK_RETURN)resolveChild(WritingDraft::createChild,false);
      }
      return true;
    }
    if(writing.effort.expanded&&k==VK_ESCAPE){
      if(!repeat){writing.effort.expanded=false;refreshWriting();}
      return true;
    }
    if(writingCard()&&writing.showTerminalText()){
      if(k==VK_ESCAPE){
        if(!repeat){writing.terminalExpanded=false;refreshWriting();}
        return true;
      }
      if(k==VK_PRIOR||k==VK_NEXT){
        writing.scrollTerminal(px(k==VK_PRIOR?-92:92));InvalidateRect(popup,nullptr,FALSE);return true;
      }
    }
    if(writing.editPending){
      if(k==VK_ESCAPE)clear();
      else if(k==VK_RETURN)writingAction(1);
      else if(k==VK_UP||k==VK_DOWN||k==VK_PRIOR||k==VK_NEXT){
        int d=k==VK_UP||k==VK_DOWN?px(26):writing.step;
        writing.scroll(k==VK_UP||k==VK_PRIOR?-d:d);InvalidateRect(popup,nullptr,FALSE);
      }
      return true;
    }
    if(k==VK_ESCAPE){
      if(!repeat)cancelDraft();
      return true;
    }
    if(writingBusy()||!writing.answer.empty()){
      if(k==VK_BACK&&!repeat)editWriting();
      else if(!writing.answer.empty()){
        if(!ctrl&&!shift&&(k=='0'||k==VK_NUMPAD0)){
          if(!repeat)writingAction(8);
          return true;
        }
        auto& picks=writing.picks;
        if(picks.paged()&&!ctrl&&!shift&&(k==VK_PRIOR||k==VK_NEXT)){
          chooseAnswer(picks.pageTarget(k==VK_PRIOR?-1:1));
        }else if(!picks.rows.empty()&&!ctrl&&!shift&&(k==VK_UP||k==VK_DOWN||(k>='1'&&k<='5')||(k>=VK_NUMPAD1&&k<=VK_NUMPAD5))){
          if(k==VK_UP||k==VK_DOWN)chooseAnswer(picks.relative(k==VK_UP?-1:1));
          else chooseAnswer(picks.atSlot(int(k)-(k>=VK_NUMPAD1?VK_NUMPAD1:'1')));
        }else if(k==VK_RETURN&&!repeat)writingAction(ctrl&&!writing.nested()?6:1);
        else if(k==VK_UP||k==VK_DOWN||k==VK_PRIOR||k==VK_NEXT){
          int d=k==VK_UP||k==VK_DOWN?px(26):writing.step;
          writing.scroll(k==VK_UP||k==VK_PRIOR?-d:d);
          InvalidateRect(popup,nullptr,FALSE);
        }
      }
      return true;
    }
    if(draftEditKey(k,ctrl,shift)){
      if(code.empty()){editDraft(k,shift,ctrl,repeat);return true;}
      // While spelling, arrows navigate candidates and the word lock.
      if(ctrl||k==VK_DELETE||k==VK_HOME||k==VK_END||(shift&&!selecting)){
        note=L"请先选字，再编辑指令";show();return true;
      }
    }
    if(ctrl){
      if(!repeat&&k=='G'){
        // Never fall through to the ordinary Ctrl+Shift+G capture path.
        if(shift||code.empty()){
          note=shift?L"输入时仅补全文字，按 "+keyLabel(Shortcut::Generate)+L" 才提交指令":
            L"先输入拼音，再按 "+keyLabel(Shortcut::Complete)+L" 补全";
          show();
        }else request(L'g');
      }else if(!repeat&&k==VK_RETURN){
        auto literal=writing.withSpelling(code.empty()?writing.spelling:code+ahead.letters());
        if(writing.nested())popDraft(&literal);
        else commit(literal.empty()?L"<":L"<"+literal+L">",L"",true);
      }
      else if(!repeat&&k=='V'){
        if(!code.empty()){note=L"请先选字再粘贴";show();return true;}
        if(writing.acceptsPictures()&&DraftPictures::clipboardImage()){
          addPictures(true);return true;
        }
        wstring error=L"请粘贴有效文本";
        auto text=WritingDraft::paste(popup,error);
        if(!writing.active||!sameFocus()){floatWriting();return true;}
        if(!text.empty())addWriting(text);
        else{note=move(error);show();}
      }
      return true;
    }
    if(shift&&k==VK_OEM_PERIOD){if(!repeat)submitWriting();return true;}
    if(shift&&k==VK_OEM_COMMA){
      if(!repeat)requestChild();return true;
    }
    if(!code.empty())return false;
    if(k==VK_BACK){
      if(writing.body.empty()){if(!repeat)cancelDraft();}
      else{writing.erase();note.clear();refreshWriting();}
      return true;
    }
    if(k==VK_TAB){if(!repeat)full=!full;note=full?L"已切换到自动混拼":L"已切换到简拼";show();return true;}
    if(k==VK_RETURN){if(!repeat)submitWriting();return true;}
    if(k==VK_PRIOR||k==VK_NEXT){
      writing.scroll(k==VK_PRIOR?-writing.step:writing.step);
      InvalidateRect(popup,nullptr,FALSE);return true;
    }
    if(auto ch=writing.literalSymbol(k,shift)){addWriting(wstring(1,ch));return true;}
    return false;
  }
  void tick(){
    if(!composing())return;
    if(writing.active){
      if(!writing.floating&&(!sameFocus()||disabled(context.Get())))floatWriting();
      if(!writing.active||(writing.floating&&!writingBusy()&&!refilling()))return;
    }else if(!sameFocus()||disabled(context.Get())){forget();clear();return;}
    auto now=GetTickCount64();
    if(query.empty()){
      if(autoDue&&now>=autoDue){autoDue=0;request(earlier.empty()?L'a':L'r');}
      return;
    }
    bool settings=query==L"settings";
    if(writing.effort.advance(now)){
      RECT bar={};GetClientRect(popup,&bar);bar.top=bar.bottom-px(45);
      InvalidateRect(popup,&bar,FALSE);
    }
    bool paging=querying(L'p'),firstPage=querying(L'q');
    bool fast=settings||firstPage;
    bool automatic=querying(L'a')||querying(L'r');
    const bool sticker=StickerWire::request(query),suggest=sticker&&StickerWire::suggest(query);
    if(suggest&&!channel.connected()&&!writing.stickerScreenEnabled()){
      requestStickers(L"find",writing.body,StickerCard::Intent::Context);return;
    }
    const bool modelOp=(querying(L'i')&&(!sticker||suggest))||automatic||querying(L'g')||querying(L'v');
    auto unavailable=[&](const wstring& reason){
      if(writingBusy()){writingResponse(1,L"!\t"+reason);return;}
      if(refilling()){stop();writing.failure=reason;refreshWriting();return;}
      stop();note=reason;show();SetTimer(popup,1,180,nullptr);
    };
    if(modelOp&&(!sameProvider()||(queryNeedsContext&&!writing.contextEnabled()))){
      unavailable(writing.connectionNotice());return;
    }
    if(firstPage&&!preview.empty()){
      // Measure from the first edit, not the most recent keystroke. A slow
      // or disconnected helper must not leave a stale page up indefinitely.
      if(now-previewSince>=350){
        preview.clear();
        if(note.empty()||note==L"正在更新候选…")note=choices.empty()?L"正在拼写…":L"";
        show();
      }else if(note.empty()&&now-previewSince>=150){
        note=L"正在更新候选…";InvalidateRect(popup,nullptr,FALSE);
      }
    }
    if(queued>=0&&now>=queueUntil){
      if(fast&&!settings&&queued<int(choices.size())&&!choices[queued].empty()){chooseCandidate(queued,queuedSuffix);return;}
      queued=-1;note=L"还在生成候选，请稍后按 "+keyLabel(Shortcut::Confirm)+L" 确认";show();
    }
    // Never move a button between pointer-down and pointer-up.
    if(refilling()&&(writing.pressed||writing.moving))return;
    const bool script=writingBusy()&&scriptRequest(query,writing.configured());
    const ULONGLONG timeout=fast?4200:refilling()?(writing.navigation?54000:11000):writingBusy()?(!channel.connected()?15000:script?scriptReplyMs:
      writing.effort.running||writing.nested()||TerminalWire::enabled(query)||apiSender()?308000:108000):
      // The broker knows the selected Pro effort. Leave room for Max on
      // explicit vision stages, without extending automatic completion.
      querying(L'v')?(writing.hasVisionStage()?365000:writing.textPicker?255000:91000):querying(L'g')&&(writing.textPicker||writing.deepSeek())?255000:56000;
    const bool expired=now-since>timeout;
    auto timedOut=[&](){
      if(refilling()){stop();refreshWriting();return;} // supplemental choices are optional
      if(writingBusy()){writingResponse(-1,L"",{},channel.connected()?ReplyIssue::Timeout:ReplyIssue::ConnectTimeout);return;}
      stop();note=L"服务未就绪，"+keyLabel(Shortcut::Raw)+L" 保留原文，"+keyLabel(Shortcut::Cancel)+L" 取消";show();SetTimer(popup,1,180,nullptr);return;
    };
    // A window switch (or a blocked host UI thread) can delay WM_TIMER.
    // Read an already queued reply before declaring this request overdue.
    if(expired&&(!querying(L'i')||!channel.connected())){timedOut();return;}
    if(!channel.connected()){
      if(now-lastTry<45)return;
      lastTry=now;
      if((query.rfind(L"i~m\t",0)==0||query.rfind(L"i~y\t",0)==0||TerminalWire::editing(query))&&!currentEdit()){
        writingResponse(1,L"!\t设置已变化，未发送原文");return;
      }
      if(!channel.connect(query,!sticker&&writing.effort.running?&writing.effort:nullptr,modelOp?apiSender():nullptr)){
        if(channel.unsupported()){unavailable(!sameProvider()?writing.connectionNotice():L"服务不兼容，未发送请求");return;}
        if(channel.longWriteFailed()){writingResponse(1,L"!\t长指令未发送，请更新或重启 EEVEE 后重试");return;}
        if(channel.sendFailed()&&writingBusy()){writingResponse(-1,L"",{},ReplyIssue::Send);return;}
        if(!inHelper&&now-since>=100&&(now-lastLaunch>5000||lastLaunch==0)){lastLaunch=now;startHelper();}
        return;
      }
      // Start the pipe budget at dispatch. The on-screen effort timer still
      // counts from submission, and progress frames never extend this cap.
      if(writingBusy())since=now;
    }
    vector<wstring> launches;
    ReplyIssue issue=ReplyIssue::None;bool receivedSlice=false;
    wstring response;int status=channel.poll(response,&launches,&issue,&receivedSlice);
    if(!status){if(expired&&!receivedSlice)timedOut();return;}
    if(modelOp&&!sameProvider()){unavailable(writing.connectionNotice());return;}
    if(status==toolCardReady){toolCardResponse(response);return;}
    if(status==2&&response.rfind(L"~\tteam",0)==0){
      // Progress never enters the preview, choice, edit or insertion paths.
      if(channel.teamEnabled()&&writing.effort.receiveTeam(response,apiSender()!=nullptr)){
        RECT bar={};GetClientRect(popup,&bar);bar.top=bar.bottom-px(45);
        InvalidateRect(popup,&bar,FALSE);
      }
      return;
    }
    if(status==2&&response.rfind(L"~\teffort\t",0)==0){
      if(writing.effortPicker()&&writing.effort.receive(response))InvalidateRect(popup,nullptr,FALSE);
      return;
    }
    if(refilling()){
      if(status==2){
        if(writing.picks.extend(response.substr(2),writing.turn,writing.answer)){
          since=now;refreshWriting();
        }
        return;
      }
      stop();
      if(status<0)writing.failure=replyProblem(issue);
      else if(response.rfind(L"!\t",0)==0)writing.failure=WritingDraft::safeFailure(wstring_view(response).substr(2));
      else if(status==1)writing.picks.extend(response,writing.turn,writing.answer);
      refreshWriting();return;
    }
    if(writingBusy()){
      if(status==2&&response==L"~\taddress"){
        // UIA can identify the browser toolbar after TSF reported a generic
        // edit. Leave the TSF scope untouched for later focus checks.
        writing.navigation=true;writing.attach=false;
        refreshWriting();return;
      }
      if(status==2&&response!=L"~\tchat")response.erase(0,2);
      writingResponse(status,response,move(launches),issue);return;
    }
    if(settings){
      if(status>0&&response==L"ok"){clear();return;}
      stop();note=L"设置未打开，请右键托盘图标打开大模型设置";show();SetTimer(popup,1,180,nullptr);return;
    }
    bool refining=querying(L'r');
    bool manual=querying(L'g')||querying(L'v');
    bool follow=firstPage&&nextAfterQuick;nextAfterQuick=false;
    bool partial=status==2,hadPartial=streamed;
    int choose=queued;auto suffix=queuedSuffix;
    if(!partial)stop();
    if(status<0||response.size()<3)note=automatic?L"":L"未能生成候选，请重新输入";
    else if(response[0]==L'!'){
      note=refining?L"":response.substr(2);
      if(!pins.empty()&&note==L"锁定位置与拼音不符"){
        pins.clear();request(L'q');note=L"首字母不匹配，已取消锁定";show();return;
      }
      if(paging&&note==L"没有更多不同的候选了")atEnd=true;
    }
    else{
      auto split=response.find(L'\t',2);
      if(split==wstring::npos||split>65){note=L"候选服务版本不匹配";show();return;}
      vector<wstring> result;
      auto rejectedEnd=hadPartial?excluded.begin()+min(excludedBeforeStream,excluded.size()):excluded.end();
      int slot=0;
      for(size_t start=split+1;start<response.size()&&slot<totalSlots;++slot){
        auto end=response.find(L'\t',start);auto s=response.substr(start,end-start);
        if(!s.empty()&&fitsPins(s)&&s.size()<=260&&none_of(s.begin(),s.end(),[](wchar_t u){return u<32;})&&
           (!(paging||refining)||find(excluded.begin(),rejectedEnd,s)==rejectedEnd)){
          if(slot>=pageSize){
            if(result.empty())break;
            if(result.size()<pageSize)result.resize(pageSize);
          }
          result.push_back(move(s));
        }
        if(end==wstring::npos)break;start=end+1;
      }
      if(!result.empty()){
        // Preserve this spelling's extra rows when a manual request returns
        // only regular candidates. Do not add the extra rows to the prompt.
        if(manual&&result.size()<=pageSize){
          for(size_t i=pageSize;i<choices.size();i++){
            const auto& s=choices[i];
            if(s.empty()||find(result.begin(),result.end(),s)!=result.end())continue;
            if(result.size()<pageSize)result.resize(pageSize);
            result.push_back(s);
          }
        }
        if(paging)earlier.push_back({choices,source,selected});
        else if(!firstPage&&!hadPartial){
          if(partial)excludedBeforeStream=excluded.size();
          excludeCurrent();
        }
        streamed=partial;
        source=response.substr(2,split-2);
        choices=move(result);selected=0;note.clear();
        if(ahead.empty()&&(firstPage||paging)&&response[0]==L'*'&&canComplete())
          autoDue=GetTickCount64()+600;
        if(follow){turnPage(1);return;}
        if(choose>=0&&choose<int(choices.size())&&!choices[choose].empty()){
          chooseCandidate(choose,suffix);return;
        }
        if(choose>=0&&!ahead.empty())note=L"没有这个候选，请先选当前词";
      }else note=L"暂无候选，"+keyLabel(Shortcut::Raw)+L" 保留原文";
    }
    show();SetTimer(popup,1,partial?18:autoDue?45:140,nullptr);
  }
  bool refreshPrefix(bool extended){
    // The host may finish its previous edit after our first keystroke.
    // Re-read only this composition's TSF selection on the input thread.
    if(!context)return false;
    bool draft=writing.active;
    auto original=context;auto spelling=code;
    ComPtr<Session> s;s.Attach(new Session(original.Get(),L""));
    // A command borrows the host field only to check its privacy scope.
    // Its prefix is the draft, never text in the host or a previous commit.
    s->readPrefix=!draft&&epoch!=0;s->prefixOnly=true;
    if(extended)s->prefixLimit=2000;
    HRESULT result=E_FAIL;
    auto hr=original->RequestEditSession(client,s.Get(),TF_ES_READ|TF_ES_SYNC,&result);
    if(original!=context||spelling!=code||draft!=writing.active)return false;
    if(draft){
      if(!sameFocus()||disabled(original.Get())){floatWriting();return false;}
      if(FAILED(hr)||FAILED(result)||!s->canCommand()||s->field!=writing.field){
        note=L"输入框已变化或受保护，已暂停补全";show();return false;
      }
      return true;
    }
    if(FAILED(hr)||FAILED(result)||!s->canLearn)learnableField=false;
    if(s->blocked||disabled(original.Get())||!sameFocus()){forget();clear();return false;}
    checkScope(original.Get());
    if(epoch&&SUCCEEDED(hr)&&SUCCEEDED(result)&&s->prefixRead)prefix=move(s->prefix);
    return true;
  }
  void request(wchar_t op,bool typing=false,const PinyinAhead::Word* pending=nullptr){
    bool basic=op==L'q';
    bool hold=basic&&typing&&allowHelper&&pins.empty();
    stop(hold);
    if(basic){
      resetPages();selected=0;
      if(pins.empty()){
        auto initial=quick(code);
        if(hold&&preview.empty()&&!choices.empty()&&(!source.empty()||initial.empty())){
          preview=move(choices);previewSince=GetTickCount64();
        }
        choices=move(initial);
      }
      else{
        if(choices.size()>pageSize)choices.resize(pageSize);
        choices.erase(remove_if(choices.begin(),choices.end(),[&](const wstring& v){return v.empty()||!fitsPins(v);}),choices.end());
      }
      source.clear();
    }
    if(!allowHelper){note=L"当前应用仅支持内置词库";show();SetTimer(popup,1,150,nullptr);return;}
    checkScope(context.Get());
    bool vision=op==L'v';
    const bool completing=op==L'a'||op==L'g'||op==L'r';
    if((completing||vision)&&!refreshPrefix(completing&&writing.contextEnabled()))return;
    if(writing.active&&vision)return;
    if((completing||vision)&&!sameProvider()){
      note=writing.connectionNotice();show();SetTimer(popup,1,140,nullptr);return;
    }
    if((completing||vision)&&!writing.configured()){
      note=L"请在设置中连接 "+writing.modelLabel;show();SetTimer(popup,1,140,nullptr);return;
    }
    if(completing&&!canComplete()){
      if(op==L'g')note=L"此输入框不支持模型补全";
      show();SetTimer(popup,1,140,nullptr);return;
    }
    if(vision&&(!learnableField||!sameFocus()||disabled(context.Get()))){
      note=L"无法在此处截图";show();SetTimer(popup,1,140,nullptr);return;
    }
    query=wstring(1,full?towupper(op):op);
    const bool privateLookup=(basic||op==L'p')&&!writing.active&&(!personalCandidates||!learnableField);
    if(privateLookup)query+=L'!';
    if(completing||vision)query+=L'~';
    if(!pins.empty())query+=L":"+pins;
    query+=L"\t"+code+L"\t";
    // The draft marker precedes an optional page count, so pagination
    // and manual completion cannot turn this into ordinary editor context.
    if(writing.active)query+=writing.field==L'u'?L"<u":L"<";
    bool manualPage=(op==L'g'||vision)&&(!earlier.empty()||!later.empty());
    int regular=0;
    while(regular<pageSize&&regular<int(choices.size())&&!choices[regular].empty())++regular;
    if(op==L'r'||manualPage)query+=to_wstring(regular);
    if(writing.active)query+=L"\t"+writing.completionContext()+L"\t";
    else if(privateLookup)query+=L"\t\t";
    else{
      // Only the current recipient may receive extended editor context.
      bool extended=completing&&writing.contextEnabled();
      queryNeedsContext=extended;
      auto tail=[](const wstring& s,size_t limit){
        size_t begin=s.size()>limit?s.size()-limit:0;
        if(begin&&IS_LOW_SURROGATE(s[begin]))++begin;
        return s.substr(begin);
      };
      query+=L"\t"+tail(prefix,extended?2000:144)+L"\t"+tail(recent,extended?3000:120);
    }
    if(vision)query+=L"\t"+to_wstring(reinterpret_cast<UINT_PTR>(foreground));
    if(op==L'p'||op==L'r'||manualPage){
      for(const auto& item:excluded){
        if(!manualPage||find(choices.begin(),choices.end(),item)==choices.end())query+=L"\t"+item;
      }
      // The newest page has not necessarily been rejected yet when navigating back.
      if(manualPage&&!later.empty())for(const auto& item:later.front().values)if(!item.empty())query+=L"\t"+item;
      if(op==L'r'||manualPage)for(int i=0;i<regular;i++)query+=L"\t"+choices[i];
      if(query.size()>32768){
        stop();atEnd=true;note=L"本次候选已达上限，请修改拼音";
        show();SetTimer(popup,1,140,nullptr);return;
      }
    }
    since=GetTickCount64();lastTry=0;
    if(basic&&pending&&pending->row>=0){
      queued=pending->row;queuedSuffix=pending->suffix;queueUntil=since+800;
      note=L"正在等待候选…";
    }else if(basic)note=preview.empty()&&choices.empty()?L"正在拼写…":L"";
    else if(op==L'p')note=L"正在生成新候选…";
    else if(op!=L'a'){
      note=vision?L"截图补全 · 请确认或等待":writing.modelLabel+L" 正在补全…";
      note+=L"   "+keyLabel(Shortcut::Cancel)+L" 取消";
    }
    if(op==L'a'){
      note=writing.modelLabel+L" 补全中";
      if(writing.active)note+=L" · 仅文字";
      else if(!prefix.empty())note+=L" · 前文"+to_wstring(prefix.size())+L"字";
      else if(!recent.empty())note+=L" · 上屏"+to_wstring(recent.size())+L"字";
      note+=L"    "+keyLabel(Shortcut::Confirm)+L"选词";
    }
    // Local pages can already be cached. Use the shorter poll only during
    // a pending spelling request, without changing cloud or idle timers.
    show();SetTimer(popup,1,basic?USER_TIMER_MINIMUM:18,nullptr);tick();
  }
  bool wants(ITfContext* c,const Stroke& key){
    if(!c||bypass||!acceptsEditor()||key.key>=256)return false;
    if(key.language)return editableLanguage();
    if(key.mods&(MOD_ALT|MOD_WIN))return false;
    const auto k=key.key;
    const bool shift=key.shift(),ctrl=key.ctrl();
    if(writing.stickers.active){
      if(ctrl)return k=='V'&&writingBusy();
      return !modifier(k)&&(!key.unbound||k==VK_RETURN);
    }
    // Freeze the draft while the prompt is visible. Consume typing and
    // draft shortcuts, but leave unrelated application shortcuts alone.
    if(writing.childPending){
      if(modifier(k))return false;
      if(ctrl)return k==VK_RETURN||k=='V'||k=='G'||draftEditKey(k,ctrl,shift);
      return !key.unbound||k==VK_RETURN||k==VK_ESCAPE||WritingDraft::symbol(k,shift)!=0;
    }
    // Moving '<' or '>' frees the old punctuation in the prompt editor, but
    // must never send it down the command/submit path or leak it into the app.
    if(key.unbound)return writingCard()&&!ctrl&&!writingBusy()&&writing.answer.empty()&&WritingDraft::symbol(k,shift);
    if(writing.active){
      if(!ctrl&&k>='A'&&k<='Z'&&(shift||capsLock()||writing.directInput))return true;
      if(!writingBusy()&&writing.answer.empty()&&!writing.editPending&&
         (draftEditKey(k,ctrl,shift)||(!ctrl&&k==VK_BACK)))return true;
      if(ctrl)return (!shift&&(k=='V'||k==VK_RETURN))||k=='G';
      if(!shift&&(k==VK_ESCAPE||k==VK_BACK||k==VK_RETURN||k==VK_TAB||k==VK_UP||k==VK_DOWN||k==VK_PRIOR||k==VK_NEXT))return true;
      if(shift&&(k==VK_OEM_PERIOD||k==VK_OEM_COMMA))return true;
      if(code.empty()&&WritingDraft::symbol(k,shift))return true;
    }
    if(inHelper&&ctrl&&shift&&k=='G')return false;
    // Opening the protected command editor is independent of the host language.
    if(!inHelper&&allowHelper&&!composing()&&key.command())return true;
    if(ctrl)return !code.empty()&&(k=='G'||(!shift&&allowHelper&&k==VK_OEM_COMMA));
    if(shift)return selecting&&(k==VK_LEFT||k==VK_RIGHT);
    // Only the host editor passes letters through. The draft needs the full
    // pinyin key map, including selection and paging, without changing mode.
    if(!writing.active&&(latin||capsLock()))return false;
    if(k>='A'&&k<='Z')return true;
    if(code.empty())return false;
    if(allowHelper&&!full&&(k==VK_F2||(k==VK_F3&&!pins.empty())))return true;
    if(allowHelper&&(k==VK_PRIOR||k==VK_NEXT||k==VK_OEM_MINUS||k==VK_OEM_PLUS))return true;
    if((k>='1'&&k<='7')||k==VK_ESCAPE||k==VK_SPACE||k==VK_RETURN||k==VK_BACK||k==VK_TAB||
       k==VK_UP||k==VK_DOWN||k==VK_LEFT||k==VK_RIGHT||(full&&k==VK_OEM_7))return true;
    return k==VK_OEM_COMMA||k==VK_OEM_PERIOD;
  }
  bool key(ITfContext* c,WPARAM raw,unsigned mods,LPARAM param){
    if(context&&(context.Get()!=c||!sameFocus())){if(writing.active){floatWriting();return false;}clear();}
    const auto mapped=stroke(raw,mods);
    if(!wants(c,mapped)){
      if(!writing.active&&composing()&&!modifier(raw))clear();
      return false;
    }
    if(disabled(c)){forget();if(writing.active)floatWriting();else clear();return false;}
    const auto k=mapped.key;
    const bool shift=mapped.shift(),ctrl=mapped.ctrl(),repeat=(param&(1LL<<30))!=0;
    if(writing.failed()&&writing.answer.empty()&&!writing.spelling.empty()&&!mapped.language){
      // Failed prompts keep their unresolved spelling. Revive pinyin only
      // when the user actually changes it, never on focus or a retry.
      if(!ctrl&&((k>='A'&&k<='Z')||k==VK_BACK)){
        code=move(writing.spelling);writing.spelling.clear();writing.failure.clear();
      }else if(k!=VK_RETURN&&k!=VK_ESCAPE&&k!=VK_PRIOR&&k!=VK_NEXT&&!(shift&&k==VK_OEM_PERIOD)){
        note=L"按退格修改拼音，或重新提交";show();return true;
      }
    }
    if(mapped.unbound){
      if(writing.childPending||writing.stickers.active)return true;
      addWriting(wstring(1,writing.literalSymbol(k,shift)));return true;
    }
    if(!writing.active&&mapped.command())return repeat||startWriting(c);
    if(mapped.language){if(!repeat)switchLanguage();return true;}
    if(writing.active&&editableLanguage()&&!ctrl&&k>='A'&&k<='Z'&&(shift||capsLock()||writing.directInput)){
      // A draft owns its text. Never pass a direct letter through to the
      // editor behind the card, even with a partially spelled word.
      const wchar_t ch=shift!=capsLock()?wchar_t(k):wchar_t(k-'A'+L'a');
      addWriting(code+ahead.letters()+ch);return true;
    }
    if(writing.active&&writingKey(k,shift,ctrl,param))return true;
    if(query!=L"settings"&&(k==VK_F2||k==VK_F3||(selecting&&(k==VK_ESCAPE||k==VK_LEFT||k==VK_RIGHT||
        k==VK_UP||k==VK_DOWN||k==VK_SPACE||k==VK_RETURN)))){
      if(!repeat||k==VK_LEFT||k==VK_RIGHT)pinKey(k,shift);
      return true;
    }
    if(selecting)endSelection();
    if(k==VK_ESCAPE&&querying(L'v')){
      stop();note=L"已停止看图";show();SetTimer(popup,1,140,nullptr);return true;
    }
    if(k==VK_ESCAPE){clear();return true;}
    if(ctrl){
      if(k==VK_OEM_COMMA){if(!repeat)openSettings();return true;}
      if(k!='G')return false;
      if(!repeat)request(shift?L'v':L'g');
      return true;
    }
    if(query==L"settings")return true;
    if(!ctrl&&!shift){
      const bool waiting=queued>=0&&querying(L'q');
      auto result=ahead.press(k,full,waiting);
      if(result!=PinyinAhead::Result::Pass){
        if(result==PinyinAhead::Result::Full)note=L"请先确认这段文字";
        else if(k>='A'&&k<='Z')onLetter();
        show();
        if(waiting&&channel.connected())tick();
        return true;
      }
    }
    if(k==VK_PRIOR||k==VK_NEXT||k==VK_OEM_MINUS||k==VK_OEM_PLUS){
      if(!repeat)turnPage(k==VK_PRIOR||k==VK_OEM_MINUS?-1:1);
      return true;
    }
    if(k==VK_BACK){
      if(!code.empty())code.pop_back();
      if(!pins.empty()){pins.pop_back();normalizePins();}
      if(code.empty()&&writing.active){finishWord();refreshWriting();}
      else if(code.empty())clear();else request(L'q',true);return true;
    }
    if(k==VK_TAB){if(!repeat){pins.clear();full=!full;request(L'q');}return true;}
    if(k==VK_RETURN){commit(code+ahead.letters());return true;}
    if(k==VK_UP||k==VK_LEFT||k==VK_DOWN||k==VK_RIGHT){
      if(preview.empty()&&!choices.empty()){
        stop();note.clear();int n=int(choices.size());
        react(BuddySpeech::Browse);
        do{selected=(selected+n+((k==VK_UP||k==VK_LEFT)?-1:1))%n;}while(choices[selected].empty());
        show();SetTimer(popup,1,140,nullptr);
      }
      return true;
    }
    if(k==VK_SPACE||(k>='1'&&k<='7')||k==VK_OEM_PERIOD||k==VK_OEM_COMMA){
      int i=(k>='1'&&k<='7')?int(k-'1'):selected;
      bool available=streamed&&i<int(choices.size())&&!choices[i].empty();
      if(!available&&!query.empty()&&!querying(L'a')&&!querying(L'r')&&
         (!preview.empty()||i>=int(choices.size())||towlower(query[0])!=L'q'||!prefix.empty()||!recent.empty()||
          (channel.connected()&&(k==VK_SPACE||k==VK_OEM_COMMA||k==VK_OEM_PERIOD)))){
        queuedSuffix=k==VK_OEM_PERIOD?L'。':k==VK_OEM_COMMA?L'，':0;
        queued=i;queueUntil=GetTickCount64()+800;note=L"正在等待候选…";show();
        // A local reply may already be in the pipe before the next timer tick.
        if(querying(L'q')&&channel.connected())tick();
        return true;
      }
      if(i<int(choices.size())&&!choices[i].empty()){
        chooseCandidate(i,k==VK_OEM_PERIOD?L'。':k==VK_OEM_COMMA?L'，':0);
      }else{note=L"没有这个候选，"+keyLabel(Shortcut::Raw)+L" 保留原文";show();}
      return true;
    }
    if(!context&&!begin(c))return false;
    if(code.size()>=PinyinAhead::maxLetters){note=L"请先确认这段文字";show();return true;}
    if(!pins.empty())pins+=L'.';
    if(writing.active)writing.failure.clear();
    onLetter();
    code+=k==VK_OEM_7?L'\'':wchar_t(L'a'+(k-'A'));request(L'q',true);return true;
  }
  Tip* route(ITfContext* c,WPARAM k,unsigned mods,LPARAM flags=0){
    if(!bypass)bindings.refresh();
    Tip* target=this;
    for(size_t i=0;i<commands.size();++i){
      auto card=commands[i].Get();
      if(!card->writing.active||card->writing.parked)continue;
      const bool typing=card->writing.passesTyping();
      if((composing()&&!typing)||card->context.Get()!=c||!card->sameFocus()||disabled(c)){
        card->floatWriting();
        continue;
      }
      if(typing&&composing())continue;
      // A modifier alone must not reclaim a suspended draft before we know
      // whether the next stroke starts a separate command in this editor.
      if(card->writing.floating&&modifier(k))continue;
      // Only an active editable draft receives the nested command shortcut.
      if(card->writing.stickers.active&&mods==MOD_CONTROL&&k=='V'&&!card->writingBusy()){
        // The actual paste is the user's shortcut, never a simulated keystroke.
        card->clear();continue;
      }
      if((card->writing.floating||card->writingBusy()||card->writing.stickers.active||!card->writing.answer.empty())&&stroke(k,mods).command())continue;
      if(card->writing.floating)card->resumeWriting();
      // Once a pinned row has been inserted the host owns typing again.
      // Escape closes the card only while no spelling is being composed.
      if(card->writing.passesTyping()){
        auto key=card->stroke(k,mods);
        // Don't pass a held confirmation key through to a chat or terminal.
        const bool heldEnter=key.key==VK_RETURN&&k<256&&eaten[k]&&(flags&(1LL<<30));
        if(key.unbound||key.mods||(key.key!=VK_ESCAPE&&!heldEnter))continue;
      }
      target=card;
    }
    return target;
  }
  Tip* newCommand(){
    breakTrail();
    for(auto& child:commands){
      if(!child->writing.active&&!child->callbacks)return child.Get();
    }
    EeveeModeV1 mode={};mode.setPinyin(full);mode.latin=latin;
    ComPtr<Tip> child;child.Attach(new Tip(client,0,mode));
    child->owner=this;
    commands.push_back(child);
    return child.Get();
  }
public:
  Tip(TfClientId id,DWORD flags,const EeveeModeV1& mode):client(id){
    full=mode.fullPinyin();latin=mode.latin!=FALSE;
    CopyMemory(eaten,mode.eaten,sizeof(eaten));
    inHelper=!_wcsicmp(modulePath(nullptr).c_str(),helperPath().c_str());
    bypass=(flags&(TF_TMAE_SECUREMODE|TF_TMAE_UIELEMENTENABLEDONLY))!=0;
    allowHelper=!bypass&&!privileged();
    InterlockedIncrement(&objects);
  }
  void connectMode(bool activation=false){
    if(owner||bypass||modeButton||stopped||attaching||(!activation&&GetTickCount64()<retryMode))return;
    // The installed bridge can load a new engine before the old engine
    // releases the slot. Retry on the first key after the handoff.
    attaching=true;
    struct Done{bool& flag;~Done(){flag=false;}} done{attaching};
    retryMode=activation?0:GetTickCount64()+2000;
    auto thread=threadManager();
    if(!thread)return;
    observeLanguage(thread.Get());
    ComPtr<ITfLangBarItemMgr> items;
    if(FAILED(thread.As(&items)))return;
    ComPtr<ITfLangBarItem> previous;
    if(SUCCEEDED(items->GetItem(GUID_LBI_INPUTMODE,&previous))&&previous)return;
    ComPtr<ModeButton> button;
    button.Attach(new(nothrow) ModeButton(this,clickMode,latin));
    if(!button)return;
    if(FAILED(items->AddItem(button.Get()))){button->detach();button->releaseSink();return;}
    modeItems=move(items);modeButton=move(button);
    if(stopped)disconnectMode();
  }
  ~Tip(){disconnectMode();InterlockedDecrement(&objects);}
  HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id,void** p) override{
    if(!p)return E_POINTER;*p=nullptr;
    if(id==IID_IUnknown||id==__uuidof(ITfKeyEventSink))*p=static_cast<ITfKeyEventSink*>(this);
    else if(id==__uuidof(ITfCompartmentEventSink))*p=static_cast<ITfCompartmentEventSink*>(this);
    else return E_NOINTERFACE;
    AddRef();return S_OK;
  }
  ULONG STDMETHODCALLTYPE AddRef() override{return InterlockedIncrement(&refs);}
  ULONG STDMETHODCALLTYPE Release() override{LONG n=InterlockedDecrement(&refs);if(!n)delete this;return n;}
  BOOL STDMETHODCALLTYPE Idle(EeveeModeV1* mode) override{
    if(!mode||callbacks||!code.empty()||context||!query.empty()||!waitingChoices.empty())return FALSE;
    for(auto& child:commands)if(child->writing.active||child->callbacks||!child->waitingChoices.empty())return FALSE;
    mode->latin=latin;mode->setPinyin(full);
    CopyMemory(mode->eaten,eaten,sizeof(eaten));
    return TRUE;
  }
  void STDMETHODCALLTYPE Shutdown() override{stopped=true;disconnectMode();destroy();}
  bool dismissPreview(ITfContext* c,WPARAM k,unsigned mods){
    if(!predicting&&!trailCaret&&forgetRow<0&&!removal.connected())return false;
    if(predicting&&!choices.empty()&&k==VK_ESCAPE&&!mods&&c==context.Get()&&sameFocus())return true;
    // Only a plain spelling key can continue a word chain. Never turn the
    // suggestion list into a composition that eats digits, Space or Enter.
    bool typing=!mods&&k>='A'&&k<='Z'&&!latin&&!capsLock()&&c==lastContext&&
      lastWindow==GetForegroundWindow()&&lastControl==GetFocus()&&epoch&&epoch==contextEpoch()&&
      GetTickCount64()-lastCommit<30000;
    if(predicting)clear(typing);
    if(forgetRow>=0||removal.connected()){
      endRemoval();note.clear();if(composing())InvalidateRect(popup,nullptr,FALSE);
    }
    if(trailCaret&&((code.empty()&&!typing)||k==VK_BACK))breakTrail();
    return false;
  }
  HRESULT STDMETHODCALLTYPE OnTestKeyDown(ITfContext* c,WPARAM k,LPARAM l,BOOL* eat) override{
    if(!eat)return E_POINTER;
    *eat=FALSE;
    try{
      if(!modeButton)connectMode();
      const auto mods=modifiers();
      if(dismissPreview(c,k,mods)){*eat=TRUE;return S_OK;}
      auto t=route(c,k,mods,l);
      trackKey(t,c,k,l);
      *eat=t->wants(c,t->stroke(k,mods))&&!disabled(c);
      if(!*eat&&composing()&&!modifier(k))clear();
    }catch(...){*eat=FALSE;}
    return S_OK;
  }
  HRESULT STDMETHODCALLTYPE OnKeyDown(ITfContext* c,WPARAM k,LPARAM l,BOOL* eat) override{
    if(!eat)return E_POINTER;
    *eat=FALSE;
    try{
      if(!modeButton)connectMode();
      const auto mods=modifiers();
      if(dismissPreview(c,k,mods)){clear();eaten[VK_ESCAPE]=true;*eat=TRUE;return S_OK;}
      auto t=route(c,k,mods,l);
      trackKey(t,c,k,l);
      if(k==VK_SPACE&&mods==MOD_CONTROL&&eaten[k]&&bindings.defaultLanguage()){
        *eat=TRUE;return S_OK;
      }
      if(t==this&&!composing()){
        const auto mapped=stroke(k,mods);
        if(mapped.command()&&wants(c,mapped)){
          t=newCommand();t->full=full;t->latin=latin;
        }
      }
      *eat=t->key(c,k,mods,l);
      if(t!=this)full=t->full;
      if(k<256)eaten[k]=*eat!=0;
    }catch(...){clear();}
    return S_OK;
  }
  HRESULT STDMETHODCALLTYPE OnTestKeyUp(ITfContext* c,WPARAM k,LPARAM l,BOOL* eat) override{
    if(!eat)return E_POINTER;
    *eat=k<256&&eaten[k];return S_OK;
  }
  HRESULT STDMETHODCALLTYPE OnKeyUp(ITfContext* c,WPARAM k,LPARAM l,BOOL* eat) override{
    if(!eat)return E_POINTER;
    *eat=k<256&&eaten[k];if(k<256)eaten[k]=false;return S_OK;
  }
  // The Simplified Chinese IME hotkey can consume Space before TSF key
  // dispatch. In that case Windows changes this thread's open/close flag.
  // Observe only the actual chord, never mirror an app changing the flag
  // on focus or write the flag back. The existing key path pairs releases
  // and deduplicates hosts which also deliver a raw or preserved event.
  HRESULT STDMETHODCALLTYPE OnChange(REFGUID id) override{
    if(id!=GUID_COMPARTMENT_KEYBOARD_OPENCLOSE||stopped||bypass||owner||!languageEvents||
       eaten[VK_SPACE]||modifiers()!=MOD_CONTROL||!held(VK_SPACE)||!acceptsEditor())return S_OK;
    ComPtr<Tip> keep(this);
    ++callbacks;
    struct Done{int& count;~Done(){--count;}} done{callbacks};
    try{
      auto thread=threadManager();
      ComPtr<ITfKeystrokeMgr> keys;
      ComPtr<ITfDocumentMgr> doc;
      ComPtr<ITfContext> field;
      BOOL focused=FALSE;
      CLSID keyboard={};
      if(!thread)return S_OK;
      // When returning to a window, the Win32 edit control can regain focus
      // before TSF sets its thread-focus flag. Still require a foreground
      // editor on this thread, the active EEVEE keyboard and a live document.
      const auto editor=GetFocus();
      const bool foregroundEditor=editor&&GetAncestor(editor,GA_ROOT)==GetForegroundWindow()&&
        GetWindowThreadProcessId(editor,nullptr)==GetCurrentThreadId();
      if(!foregroundEditor&&(FAILED(thread->IsThreadFocus(&focused))||!focused))return S_OK;
      if(FAILED(thread.As(&keys))||FAILED(keys->GetForeground(&keyboard))||keyboard!=CLSID_Eevee||
         FAILED(thread->GetFocus(&doc))||!doc||FAILED(doc->GetTop(&field))||!field)return S_OK;
      BOOL used=FALSE;
      return OnPreservedKey(field.Get(),EeveeLanguageKey,&used);
    }catch(...){return S_OK;}
  }
  HRESULT STDMETHODCALLTYPE OnPreservedKey(ITfContext* c,REFGUID id,BOOL* eat) override{
    if(!eat)return E_POINTER;
    *eat=FALSE;
    if(id!=EeveeLanguageKey||bypass||stopped||!acceptsEditor()||disabled(c))return S_OK;
    try{
      bindings.nextRead=0;bindings.refresh();
      if(!bindings.defaultLanguage())return S_OK;
      auto t=route(c,VK_SPACE,MOD_CONTROL);
      if(!t->editableLanguage())return S_OK;
      // Hosts may report auto-repeat, or both raw and preserved events.
      if(!eaten[VK_SPACE])eaten[VK_SPACE]=t->key(c,VK_SPACE,MOD_CONTROL,0);
      *eat=eaten[VK_SPACE]!=0;
    }catch(...){*eat=FALSE;}
    return S_OK;
  }
  HRESULT STDMETHODCALLTYPE OnSetFocus(BOOL active) override{
    eaten[VK_SPACE]=false;
    if(active){
      connectMode(true);
      if(modeButton)modeButton->sync(latin);
    }else{
      forget();clear();
      for(size_t i=0;i<commands.size();++i){
        auto card=commands[i].Get();
        card->forget();card->floatWriting();
      }
    }
    return S_OK;
  }
};
extern "C" HRESULT WINAPI EeveeCreateCoreV1(TfClientId id,DWORD flags,const EeveeModeV1* mode,EeveeCoreV1** out){
  if(!mode||!out)return E_POINTER;
  *out=nullptr;
  try{ComPtr<Tip> t;t.Attach(new Tip(id,flags,*mode));t->connectMode(true);*out=t.Detach();return S_OK;}
  catch(...){return E_OUTOFMEMORY;}
}
// Host-held TSF callbacks, edit sessions and mode buttons can outlive shutdown.
extern "C" HRESULT WINAPI EeveeCanUnloadV1(){return objects==0?S_OK:S_FALSE;}
