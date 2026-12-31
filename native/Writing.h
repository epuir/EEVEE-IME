#pragma once
#include "CommandChoices.h"
#include "BuddySpeech.h"
#include "CommandEffort.h"
#include "DraftPictures.h"
#include "StickerCard.h"
#include <optional>

namespace WritingWindows {
constexpr wchar_t card[]=L"EEVEE.Command.Window.v1";
constexpr wchar_t blank[]=L"EEVEE.Command.Empty.v1";
constexpr UINT dismiss=WM_APP+174;
// A click in the very same edit control need not cause any TSF focus
// notification. Observe the host UI thread only while its prompt is empty.
// Never capture, remove or replay the click. Defer cleanup until dispatch.
struct Watch { HWND target;HHOOK hook;WPARAM serial; };
static thread_local Watch watch={};
static LRESULT CALLBACK queued(int n,WPARAM action,LPARAM data){
  InterlockedIncrement(&objects);
  if(n==HC_ACTION&&action==PM_REMOVE&&watch.target&&data){
    auto msg=reinterpret_cast<const MSG*>(data);
    switch(msg->message){
      case WM_POINTERDOWN:case WM_LBUTTONDBLCLK:case WM_RBUTTONDBLCLK:
      case WM_LBUTTONDOWN:case WM_RBUTTONDOWN:case WM_MBUTTONDOWN:case WM_XBUTTONDOWN:
      case WM_NCLBUTTONDOWN:case WM_NCRBUTTONDOWN:case WM_NCMBUTTONDOWN:case WM_NCXBUTTONDOWN:
        if(msg->hwnd!=watch.target)
          PostMessageW(watch.target,dismiss,watch.serial,0);
        break;
    }
  }
  // The next hook may pump messages and detach this engine.
  auto result=CallNextHookEx(nullptr,n,action,data);
  InterlockedDecrement(&objects);
  return result;
}
static void observe(HWND w,bool empty){
  if(!w)return;
  if(!empty){
    RemovePropW(w,blank);
    if(watch.target==w){
      watch.target=nullptr;
      if(watch.hook&&UnhookWindowsHookEx(watch.hook))watch.hook=nullptr;
    }
  }else if(watch.target!=w){
    if(watch.target)PostMessageW(watch.target,dismiss,watch.serial,0);
    watch.target=w;
    if(!++watch.serial)++watch.serial;
    SetPropW(w,blank,reinterpret_cast<HANDLE>(watch.serial));
    if(!watch.hook)watch.hook=SetWindowsHookExW(WH_GETMESSAGE,queued,nullptr,GetCurrentThreadId());
  }
}
// Clicking a no-activate card in another application also leaves focus alone.
static BOOL CALLBACK outside(HWND w,LPARAM clicked){
  if(w!=reinterpret_cast<HWND>(clicked)){
    if(auto ticket=GetPropW(w,blank))PostMessageW(w,dismiss,reinterpret_cast<WPARAM>(ticket),0);
  }
  return TRUE;
}

// Compare only marked command rectangles, including those hosted by other
// applications. Prefer the caret, then a nearby free edge on this monitor.
struct Placement {
  HWND self;
  RECT rects[32];
  int count=0;
  static BOOL CALLBACK collect(HWND w,LPARAM data){
    auto& p=*reinterpret_cast<Placement*>(data);
    if(w!=p.self&&GetPropW(w,card)&&IsWindowVisible(w)&&GetWindowRect(w,&p.rects[p.count]))++p.count;
    return p.count<32;
  }
  void place(const RECT& area,int& x,int& y,int width,int height,int gap){
    EnumWindows(collect,reinterpret_cast<LPARAM>(this));
    if(!count)return;
    int left=x,top=y;
    long long best=-1,distance=0;
    auto offer=[&](int a,int b){
      a=clamp(a,int(area.left),int(area.right)-width);
      b=clamp(b,int(area.top),int(area.bottom)-height);
      RECT box={a,b,a+width,b+height},overlap;
      long long covered=0,d=abs(a-left)+abs(b-top);
      for(int j=0;j<count;++j)
        if(IntersectRect(&overlap,&box,&rects[j]))
          covered+=1LL*(overlap.right-overlap.left)*(overlap.bottom-overlap.top);
      if(best<0||covered<best||(covered==best&&d<distance)){
        x=a;y=b;best=covered;distance=d;
      }
    };
    offer(x,y);
    if(!best)return;
    for(int i=0;i<count;++i){
      auto r=rects[i];
      offer(left,r.bottom+gap);offer(left,r.top-height-gap);
      offer(r.right+gap,top);offer(r.left-width-gap,top);
      offer(r.right+gap,r.top);offer(r.left-width-gap,r.top);
      offer(r.left,r.bottom+gap);offer(r.left,r.top-height-gap);
    }
  }
};
}

// One recipient per composition, including buffered spelling and nested
// drafts. The opaque profile ID is independent of the displayed service
// name. The broker alone knows the endpoint, model and credentials.
struct ModelBinding {
  bool codex=false,apiConfigured=false;
  bool unified=false,levelPicker=false,textPicker=false,visionStages=false;
  bool effortPicker()const{return codex||levelPicker||textPicker;}
  wstring modelLabel=L"AI";
  // Display only. No credentials, route IDs or model selection cross the
  // TSF boundary. A change of assistant creates a new broker session.
  wstring visionAssistant;
  bool visionSelf=false;
  static constexpr size_t sessionLength=32,labelLimit=32;
  // nullopt is uninitialized or invalid. An empty ID specifically means
  // the registry reported that the older helper has no session value.
  optional<wstring> modelSession;
  static optional<wstring> selectedSession(){
    wchar_t value[sessionLength+1]={};DWORD bytes=sizeof(value),type=0;
    auto rc=RegGetValueW(HKEY_CURRENT_USER,L"Software\\EEVEE-IME",L"ModelSession",
                         RRF_RT_REG_SZ|RRF_NOEXPAND,&type,value,&bytes);
    if(rc==ERROR_FILE_NOT_FOUND)return wstring{};
    if(rc!=ERROR_SUCCESS||type!=REG_SZ||bytes!=sizeof(value)||value[sessionLength])return nullopt;
    wstring id(value,sessionLength);
    if(id.find_first_not_of(L"0123456789abcdef")!=wstring::npos)return nullopt;
    return id;
  }
  static bool apiLabel(const wstring& name){
    // The broker publishes a display name and an independent session ID.
    // Names cannot supply frame delimiters or impersonate a reserved mode.
    if(name.empty()||name.size()>labelLimit||name.back()==L' '||
       !_wcsicmp(name.c_str(),L"AI")||!_wcsicmp(name.c_str(),L"Codex"))return false;
    auto letter=[](wchar_t c){return (c>=L'A'&&c<=L'Z')||(c>=L'a'&&c<=L'z')||
      (c>=L'0'&&c<=L'9')||(c>=0x3400&&c<=0x4dbf)||(c>=0x4e00&&c<=0x9fff);};
    return letter(name.front())&&all_of(name.begin(),name.end(),[&](wchar_t c){
      return letter(c)||c==L' '||c==L'.'||c==L'_'||c==L'+'||c==L'-';
    });
  }
  static bool setting(const wchar_t* key,DWORD expected=1){
    DWORD value=0,size=sizeof(value);
    return RegGetValueW(HKEY_CURRENT_USER,L"Software\\EEVEE-IME",key,RRF_RT_REG_DWORD,
                       nullptr,&value,&size)==ERROR_SUCCESS&&value==expected;
  }
  static wstring selectedLabel(bool useCodex){
    if(useCodex)return L"Codex";
    wchar_t value[labelLimit+1]={};DWORD size=sizeof(value),type=0;
    if(RegGetValueW(HKEY_CURRENT_USER,L"Software\\EEVEE-IME",L"ModelLabel",RRF_RT_REG_SZ|RRF_NOEXPAND,
                    &type,value,&size)==ERROR_SUCCESS&&type==REG_SZ&&size>=sizeof(wchar_t)&&
                    size%sizeof(wchar_t)==0&&size<=sizeof(value)&&!value[size/sizeof(wchar_t)-1]){
      wstring name(value,size/sizeof(wchar_t)-1);
      if(apiLabel(name))return name;
    }
    return L"AI";
  }
  static bool apiSelected(const wstring& name){
    return apiLabel(name)&&setting(L"UseCodex",0)&&setting(L"ModelConfigured")&&selectedLabel(false)==name;
  }
  static wstring selectedVisionLabel(){
    wchar_t value[257]={};DWORD bytes=sizeof(value);
    auto rc=RegGetValueW(HKEY_CURRENT_USER,L"Software\\EEVEE-IME",L"ModelVisionLabel",
                         RRF_RT_REG_SZ|RRF_NOEXPAND,nullptr,value,&bytes);
    if(rc==ERROR_FILE_NOT_FOUND)return {};
    if(rc!=ERROR_SUCCESS||bytes<sizeof(wchar_t)||bytes>sizeof(value)||bytes%sizeof(wchar_t)||
       value[bytes/sizeof(wchar_t)-1])return L"辅助模型";
    wstring label(value,bytes/sizeof(wchar_t)-1);
    for(auto c:label)if(c<32||c==127||(c>=0x202a&&c<=0x202e)||(c>=0x2066&&c<=0x2069))return L"辅助模型";
    return label;
  }
  // The current protocol never uses display text for authorization. It is
  // safe to shorten an unfamiliar label instead of disabling its provider.
  static wstring displayLabel(){
    wchar_t value[257]={};DWORD bytes=sizeof(value);
    if(RegGetValueW(HKEY_CURRENT_USER,L"Software\\EEVEE-IME",L"ModelLabel",
        RRF_RT_REG_SZ|RRF_NOEXPAND,nullptr,value,&bytes)!=ERROR_SUCCESS||
        bytes<=sizeof(wchar_t)||bytes>sizeof(value)||bytes%sizeof(wchar_t)||value[bytes/sizeof(wchar_t)-1])return L"AI";
    wstring label(value,bytes/sizeof(wchar_t)-1);
    for(auto c:label)if(c<32||c==127||(c>=0x202a&&c<=0x202e)||(c>=0x2066&&c<=0x2069))return L"AI";
    if(label.size()>labelLimit)label.resize(labelLimit);
    if(IS_HIGH_SURROGATE(label.back()))label.pop_back();
    return label.empty()?L"AI":label;
  }
  void bindProvider(const ModelBinding* prior=nullptr){
    if(prior){*this=*prior;return;}
    unified=setting(L"ModelProtocol",2);
    levelPicker=textPicker=visionStages=false;
    if(unified){
      codex=false;
      modelSession=selectedSession();
      modelLabel=displayLabel();
      apiConfigured=setting(L"ModelConfigured");
      visionAssistant=apiConfigured?selectedVisionLabel():wstring{};
      visionStages=setting(L"ModelVisionStages");
      levelPicker=apiConfigured&&setting(L"ModelReasoning",1);
      textPicker=apiConfigured&&setting(L"ModelReasoning",2);
      return;
    }
    // Compatibility with resident 2.99.19 and earlier helpers.
    codex=setting(L"UseCodex");
    modelSession=codex?nullopt:selectedSession();
    modelLabel=selectedLabel(codex);
    apiConfigured=!codex&&apiSelected(modelLabel);
    visionAssistant=(apiConfigured||codex)?selectedVisionLabel():wstring{};
    visionSelf=apiConfigured&&setting(L"ModelVisionSelf");
  }
  bool configured()const{
    if(unified)return apiConfigured&&modelSession&&!modelSession->empty();
    if(codex)return true;
    if(!apiConfigured||!modelSession||!apiLabel(modelLabel))return false;
    if(!modelSession->empty())return true;
    // Only pre-session helpers use the historical name-only envelope.
    return modelLabel==L"DeepSeek"||modelLabel==L"OpenAI"||modelLabel==L"兼容 API"||modelLabel==L"AIOA";
  }
  bool sameProvider()const{
    if(unified!=setting(L"ModelProtocol",2))return false;
    if(unified)return modelSession&&!modelSession->empty()&&modelSession==selectedSession()&&
      apiConfigured==setting(L"ModelConfigured");
    if(codex)return setting(L"UseCodex")&&visionAssistant==selectedVisionLabel();
    if(apiConfigured)return configured()&&apiSelected(modelLabel)&&modelSession==selectedSession();
    return !setting(L"UseCodex")&&modelLabel==selectedLabel(false)&&!apiSelected(modelLabel);
  }
  bool contextEnabled()const{return configured()&&sameProvider()&&(codex||setting(L"ModelContext"));}
};

// Temporary composition only. All commits of individual words go here until
// the user explicitly accepts an answer or requests the literal brackets.
struct WritingDraft:ModelBinding {
  // UTF-16 units. Reserve space for the optional field snapshot, handles
  // and geometry. The autocomplete budget stays independent of submission.
  static constexpr size_t limit=200000,packetLimit=204096,draftLimit=720;
  static constexpr size_t apiHeaderLimit=4+labelLimit+1+sessionLength+1;
  static constexpr size_t wireLimit=packetLimit+limit+4+apiHeaderLimit;
  static constexpr int maxDepth=5;
  int depth=1;
  // This prompt belongs to the current draft. No stack frame exists until
  // the user confirms. Give it distinct hit IDs, even over old buttons.
  static constexpr int createChild=240,cancelChild=241,literalLess=242;
  bool childPending=false;
  RECT childCreateBox={},childCancelBox={},childLessBox={},childCloseBox={};
  bool replacing=false,hasParentText=false;
  bool nested()const{return depth>1;}
  static constexpr auto tooLong=L"指令超过 200,000 字，请缩短后再试";
  bool active=false,omitWindow=false,attach=false;
  bool stickerHost=false;
  StickerCard stickers;
  wstring stickerScreenPrompt;
  const wchar_t* connectionNotice()const{
    if(apiConfigured&&!modelSession)
      return active?L"模型连接未就绪，请重新打开指令":L"模型连接未就绪，请重新输入";
    return active?L"模型设置已变化，请重新打开指令":L"模型设置已变化，请重新输入";
  }
  // Bind the outermost packet to this draft's recipient. It must remain
  // outside the optional paging, long reply and terminal envelopes.
  bool wrapApi(wstring& packet)const{
    if(codex||!configured()||!sameProvider()||packet.empty()||packet.size()>wireLimit-apiHeaderLimit||
       packet.rfind(L"i~A\t",0)==0||packet.rfind(L"i~M\t",0)==0)return false;
    if(StickerWire::request(packet)&&(!StickerWire::suggest(packet)||!stickerScreenEnabled()))return false;
    if(unified){
      if((packet.rfind(L"i~E",0)==0&&!levelPicker)||(packet.rfind(L"i~T",0)==0&&!textPicker)||
         (packet.rfind(L"i~R",0)==0&&!effortPicker()))return false;
      packet.insert(0,L"i~M\t"+*modelSession+L"\t");
      return true;
    }
    if(packet.rfind(L"i~E",0)==0||packet.rfind(L"i~T",0)==0||packet.rfind(L"i~R",0)==0)return false;
    wstring header=L"i~A\t"+modelLabel+L"\t";
    if(!modelSession->empty())header+=*modelSession+L"\t";
    packet.insert(0,header);
    return true;
  }
  bool deepSeek()const{return !unified&&!codex&&modelLabel==L"DeepSeek";}
  static constexpr auto deepSeekVision=L"Flash 识图 · 所选模型回答";
  bool hasVisionStage()const{return !visionAssistant.empty()||visionStages||(deepSeek()&&!visionSelf);}
  wstring visionNotice()const{
    if(!visionAssistant.empty())return L"辅助识图 · "+visionAssistant;
    return visionStages?L"按当前图片设置识别":hasVisionStage()?deepSeekVision:L"";
  }
  bool writingShotEnabled()const{
    return configured()&&sameProvider()&&
      setting(codex?L"CodexWritingShot":deepSeek()?L"DeepSeekWritingShot":L"ModelWritingShot");
  }
  static constexpr auto deepSeekHeader=L"iD+\t";
  static constexpr auto apiShotHeader=L"iA+\t";
  const wchar_t* commandHeader(bool withShot,bool positioned)const{
    if(!withShot||!configured())return L"i3\t";
    if(!codex){
      if(positioned)return deepSeek()?L"iD4+\t":L"iA4+\t";
      return deepSeek()?deepSeekHeader:apiShotHeader;
    }
    return positioned?L"i4+\t":L"i3+\t";
  }
  bool directInput=false; // Each command starts in pinyin, independent of the host.
  DraftPictures pictures;
  bool choosingPictures=false;
  bool acceptsPictures()const{
    return active&&!stickers.active&&configured()&&!nested()&&field!=L'u'&&!navigation&&!editPending&&!childPending&&answer.empty();
  }
  RECT addPicture={},removePicture[DraftPictures::limit]={};
  // The AI settings own both preferences. Only the broker reads the terminal.
  // Send its single-use opaque reference, never the preview, with a draft.
  static constexpr int terminalToggle=223,terminalRetry=224;
  static constexpr int terminalInfoRow=33,terminalPanel=118;
  static constexpr size_t terminalLimit=8000;
  bool terminalContext=false;
  int terminalMode=0;
  RECT terminalToggleBox={},terminalRetryBox={},terminalView={};
  bool terminalReading=false,terminalMasked=false,terminalExpanded=false;
  wstring terminalText,terminalError,terminalToken;
  int terminalOffset=0,terminalMaxOffset=0,terminalWidth=0,terminalLine=0;
  vector<int> terminalEnds;
  void resetTerminal(){
    terminalReading=terminalMasked=terminalExpanded=false;
    terminalText.clear();terminalError.clear();terminalToken.clear();
    terminalOffset=terminalMaxOffset=terminalWidth=terminalLine=0;
    terminalEnds.clear();
    terminalToggleBox=terminalRetryBox=terminalView={};
  }
  bool terminalReady()const{
    return !terminalReading&&terminalError.empty()&&terminalToken.size()==32&&
      !terminalText.empty()&&terminalText.size()<=terminalLimit;
  }
  // + TAB token TAB masked TAB text. Split only the fixed header, since
  // the excerpt itself may contain tabs, newlines and protocol-like text.
  void terminalReply(const wstring& reply){
    resetTerminal();
    constexpr size_t start=37;
    if(reply.size()>start&&reply.size()<=start+terminalLimit&&reply.rfind(L"+\t",0)==0&&
       reply[34]==L'\t'&&(reply[35]==L'0'||reply[35]==L'1')&&reply[36]==L'\t'&&
       reply.find_first_not_of(L"0123456789abcdef",2)==34&&
       displayable(reply.data()+start,reply.size()-start,true)){
      terminalToken=reply.substr(2,32);
      terminalMasked=reply[35]==L'1';
      terminalText=reply.substr(start);
    }else if(reply.size()>2&&reply.size()<=82&&reply.rfind(L"!\t",0)==0&&
             displayable(reply.data()+2,reply.size()-2,false)){
      terminalError=reply.substr(2);
    }else terminalError=L"读取结果无效，请重试";
  }
  void scrollTerminal(int deltaPx){
    if(terminalExpanded&&!IsRectEmpty(&terminalView))
      terminalOffset=clamp(terminalOffset+deltaPx,0,terminalMaxOffset);
  }
  bool terminalControls()const{
    return terminalContext&&active&&configured()&&!nested()&&field==L'd'&&!navigation&&!editPending&&answer.empty();
  }
  bool previewMode()const{return terminalControls()&&terminalMode==1;}
  bool showTerminalPanel()const{
    return previewMode()&&(terminalReading||terminalReady()||!terminalError.empty());
  }
  bool showTerminalText()const{
    return previewMode()&&terminalExpanded&&!floating&&terminalReady();
  }
  bool canAttachWindow()const{
    return active&&configured()&&!navigation&&field!=L'u'&&!omitWindow&&pictures.empty();
  }
  // A synchronous TSF read can pump settings changes. Only remove a
  // previously advertised screenshot here, never add a new one.
  bool captureForSubmit(bool learnable){
    if(attach&&(!learnable||!canAttachWindow()||!writingShotEnabled()))attach=false;
    return attach&&!previewMode();
  }
  bool applyInputSettings(bool screen,int mode,bool submitting=false){
    bool next=screen&&canAttachWindow();
    if(!terminalControls())mode=0;
    if(next==attach&&mode==terminalMode)return false;
    bool droppedOnly=submitting&&attach&&!next&&mode==terminalMode;
    if(mode!=terminalMode)resetTerminal();
    attach=next;terminalMode=mode;return !droppedOnly;
  }
  wstring terminalSuffix(bool terminalHost=false)const{
    if(terminalHost&&!terminalContext&&!codex&&configured())return L"\t@term:0";
    if(!terminalControls()||!terminalMode)return {};
    if(terminalMode==2)return L"\t@term:0";
    return terminalReady()?L"\t@term:1:"+terminalToken:wstring();
  }
  CommandEffort effort;
  wchar_t field=L'd'; // TSF purpose only, never the field value or URL
  wstring body,spelling,answer;
  // This belongs to the submitted draft. The short-lived clipboard, focus
  // and candidate notices must never replace a generation failure.
  wstring failure;
  bool failed()const{return !failure.empty();}
  static wstring safeFailure(wstring_view reason){
    constexpr auto hidden=L"后台报告请求失败，详细信息不适合显示，请检查模型设置";
    const auto first=reason.find_first_not_of(L" 　");
    if(first==wstring_view::npos)return L"后台报告请求失败，未提供具体原因";
    reason=reason.substr(first,reason.find_last_not_of(L" 　")-first+1);
    if(reason.size()>512||!WireText::plain(reason))return hidden;
    wstring lower(reason);
    for(auto& c:lower)if(c>=L'A'&&c<=L'Z')c+=L'a'-L'A';
    for(auto unsafe:{L"://",L"\\",L"bearer ",L"authorization",L"sk-",L"api_key=",L"token=",L"password=",
                     L"[[",L"{",L"<html",L"exception:",L"stack trace"})
      if(lower.find(unsafe)!=wstring::npos)return hidden;
    int run=0;
    for(auto c:lower){
      if((c>=L'a'&&c<=L'z')||(c>=L'0'&&c<=L'9')||c==L'_'||c==L'-'||c==L'/'||c==L'+'){
        if(++run>=32)return hidden;
      }else run=0;
    }
    if(reason.size()<=120)return wstring(reason);
    return wstring(reason.substr(0,IS_HIGH_SURROGATE(reason[118])?118:119))+L"…";
  }
  static wstring replyFailure(int status,const wstring& response,ReplyIssue issue){
    if(status<0)return replyProblem(issue);
    if(response.empty()||(response.rfind(L"+\t",0)==0&&response.find_first_not_of(L" \r\n\t　",2)==wstring::npos))
      return replyProblem(ReplyIssue::Empty);
    if(response.rfind(L"!\t",0)==0)return safeFailure(wstring_view(response).substr(2));
    return {};
  }
  bool restoreSpelling()const{return !failed()&&answer.empty()&&!spelling.empty();}
  vector<wstring> failureLines(int width)const{
    vector<wstring> lines;
    const size_t count=max(6,(width-52)/15);
    for(size_t start=0;start<failure.size();){
      size_t end=snap(failure,start+count);
      lines.push_back(failure.substr(start,end-start));
      start=end;
    }
    return lines;
  }
  // These are offsets in the draft only. The opening '<', pending pinyin
  // and the host application's insertion point are not part of this range.
  size_t cursor=wstring::npos,mark=wstring::npos;
  bool revealCaret=true,dragSelect=false;
  static size_t snap(const wstring& s,size_t i){
    if(i>=s.size())return s.size();
    if(i&&((IS_HIGH_SURROGATE(s[i-1])&&IS_LOW_SURROGATE(s[i]))||
           (s[i-1]==L'\r'&&s[i]==L'\n')))return i-1;
    return i;
  }
  size_t caret()const{return snap(body,cursor);}
  size_t anchor()const{return snap(body,mark);}
  size_t rangeStart()const{return min(anchor(),caret());}
  size_t rangeEnd()const{return max(anchor(),caret());}
  bool hasSelection()const{return caret()!=anchor();}
  void setCaret(size_t i){
    cursor=mark=snap(body,i);revealCaret=true;resetCaretColumn();
  }
  void selectAll(){setCaret(body.size());mark=0;}
  size_t adjacent(size_t i,bool right)const{
    if(!right)return i?snap(body,i-1):0;
    if(i>=body.size())return body.size();
    return snap(body,i+1)==i?i+2:i+1;
  }
  void moveCaret(bool right,bool extend=false){
    auto base=anchor();
    setCaret(!extend&&hasSelection()?(right?rangeEnd():rangeStart()):adjacent(caret(),right));
    if(extend)mark=base;
  }
  size_t retainedSize()const{return body.size()-(rangeEnd()-rangeStart());}
  wstring withSpelling(const wstring& value)const{
    if(value.empty())return body;
    return body.substr(0,rangeStart())+value+body.substr(rangeEnd());
  }
  wstring draftText()const{return withSpelling(spelling);}
  // Opaque broker handles. Keep a single preview locally so an unfinished
  // follow-up can be abandoned without destroying the result on screen.
  wstring parent,turn,dialogue;
  bool asking=false,rejected=false,navigation=false,browser=false;
  // Only the broker's first context field reports this turn's query. A
  // project title, answer or candidate description is never a receipt.
  wstring projectStatus()const{
    if(answer.empty()||navigation||field==L'u'||nested())return {};
    auto end=dialogue.find(L" · ");
    if(end==wstring::npos)return {};
    auto status=dialogue.substr(0,end);
    if(status==L"已查项目"||status==L"未查项目"||status==L"仅查来源"||
       status==L"项目查询失败"||status==L"已查无匹配")return status;
    return {};
  }
  // An edit proposal is never an insertable answer. Keep the exact two
  // values separate from the ordinary composition and its shortcuts.
  bool editContext=false,editPending=false,editSelection=false,editFailed=false,editEffect=false;
  wstring editOriginal,editReplacement,editLaunch;
  bool canReject()const{return !nested()&&!editPending&&configured()&&!asking&&!turn.empty()&&!answer.empty();}
  CommandChoices picks;
  // Pinning controls the lifetime of the result, never permission to insert.
  bool pinned=false,pinnedInput=false;
  bool canPin()const{
    return active&&!nested()&&!childPending&&!editPending&&!chatOnly&&!asking&&
           !answer.empty()&&!unverifiedAddress()&&picks.rows.size()>1;
  }
  // Keep the hint on this answer, including repaints and page changes.
  // The normal off-screen rendering path never opens the settings key.
  struct PinGuide {
    bool checked=false,active=false,drawn=false,recorded=false;
    void prepare(){
      if(checked)return;
      checked=true;
      active=!ModelBinding::setting(L"GuideTipsOff")&&!ModelBinding::setting(L"GuidePinSeen");
    }
    void presented(){
      if(!active||!drawn||recorded)return;
      recorded=true;
      DWORD seen=1;
      RegSetKeyValueW(HKEY_CURRENT_USER,L"Software\\EEVEE-IME",L"GuidePinSeen",REG_DWORD,&seen,sizeof(seen));
    }
  } pinGuide;
  bool passesTyping()const{return pinned&&pinnedInput&&canPin();}
  static bool choiceButton(int button){return button>=10&&button<10+CommandChoices::perPage;}
  // Some address bars report a generic text/search scope. Match the browser
  // hosts probed by CommandField, and require the broker's address result.
  static bool browserHost(const wstring& path){
    auto name=path.substr(path.find_last_of(L"\\/")+1);
    for(auto host:{L"chrome.exe",L"msedge.exe",L"firefox.exe",L"brave.exe",L"vivaldi.exe",L"opera.exe",
                   L"arc.exe",L"360chrome.exe",L"qqbrowser.exe",L"slbrowser.exe"})
      if(!_wcsicmp(name.c_str(),host))return true;
    return false;
  }
  // Older helpers can send plain answers in an address bar. Only the
  // broker's destination frame can authorize a URL, regardless of provider.
  bool unverifiedAddress()const{
    return (navigation||addressTarget())&&(dialogue.rfind(L"网址 · ",0)!=0||!addressValue(answer));
  }
  bool copyAddressAnswer()const{
    return unverifiedAddress()&&!floating&&!nested()&&!asking&&!editPending&&!answer.empty();
  }
  bool addressTarget()const{
    return field==L'u'||((field==L'd'||field==L's')&&
      (navigation||(browser&&dialogue.rfind(L"网址 · ",0)==0)));
  }
  // Check both boundaries on a clone, without reading the current URL or
  // moving the host's selection. Only an empty bar or Select All is safe.
  static bool wholeAddress(ITfRange* range,TfEditCookie ec){
    ComPtr<ITfRange> probe;
    LONG before=-1,after=1;
    return range&&range->Clone(&probe)==S_OK&&probe&&
      SUCCEEDED(probe->ShiftStart(ec,-1,&before,nullptr))&&!before&&
      SUCCEEDED(probe->ShiftEnd(ec,1,&after,nullptr))&&!after;
  }
  // Only the negotiated, ticket-bound effect list opts in among terminal
  // replies. A turn ID is optional and grants no edit rights.
  bool clickToFill()const{return !floating&&supportsChoiceFill();}
  bool supportsChoiceFill()const{
    if(!active||parked||nested()||chatOnly||asking||childPending||editPending||unverifiedAddress()||
       picks.scripts||picks.rows.empty()||answer.empty()||
       !pageRequest.empty()||dialogue.rfind(L"网页链接",0)==0)return false;
    if(picks.effects)return terminalPreview&&configured()&&field==L'd'&&!navigation&&
      dialogue.rfind(L"网址",0)!=0&&picks.insertion(answer)!=nullptr;
    if(terminalPreview||picks.managed())return false;
    if(navigation||field==L'u'||dialogue.rfind(L"网址",0)==0)
      return addressTarget()&&dialogue.rfind(L"网址 · ",0)==0&&addressValue(answer);
    return true;
  }
  // The broker owns the offered URLs. A receipt only identifies the turn
  // and the exact selected row, even if more rows arrive later.
  static bool addressValue(const wstring& value){
    return CommandChoices::addressValue(value);
  }
  static bool turnAt(const wstring& wire,size_t pos){
    return wire.size()>=pos+32&&wire.find_first_not_of(L"0123456789abcdef",pos)>=pos+32;
  }
  int addressRow()const{
    if(!active||!canReject()||chatOnly||picks.scripts||terminalPreview||unverifiedAddress()||
       turn.size()!=32||!turnAt(turn,0)||!addressValue(answer))return -1;
    if(picks.rows.empty())return 0;
    int i=picks.current;
    return i>=0&&i<int(picks.rows.size())&&picks.rows[i].value==answer?i:-1;
  }
  wstring addressReceipt(const wstring& value)const{
    int index=navigation&&value==answer?addressRow():-1;
    if(index<0)return {};
    return L"ic\t"+turn+L"\t"+to_wstring(index);
  }
  // The byte-mode fallback has the broker's URL status but no separate
  // address frame. This shortcut never grants permission to edit the host.
  // Both actions are mouse only. Candidate hits occupy 10 through 14.
  static constexpr int generateButton=9,joinButton=15,pageRow=38;
  static constexpr int prevChoices=16,nextChoices=17,pagerHeight=34;
  RECT prevChoiceBox={},nextChoiceBox={},choiceArea={};
  static constexpr int maxSites=5,siteButton=20,clearSitesButton=25;
  struct Site {wstring turn,value;int index;};
  vector<Site> selection;
  RECT generateBox={},joinBox={},siteBoxes[maxSites]={},clearSitesBox={};
  wstring pageRequest;
  static bool pageAction(int button){return button==generateButton||button==joinButton;}
  static bool pageFrame(const wstring& wire){
    if((wire.rfind(L"iZ\t",0)!=0&&wire.rfind(L"iw\t",0)!=0)||!turnAt(wire,3))return false;
    if(wire.size()==35)return true; // older clients selected in the helper
    if(wire[35]!=L'\t'||wire.size()<=36)return false;
    bool wide=wire[36]==L'@',required=false;
    size_t start=wide?37:36,stride=wide?36:33,count=(wire.size()-start)/stride;
    if(count<(wire[1]==L'Z'?2u:1u)||count>maxSites||(wire.size()-start)%stride)return false;
    for(size_t i=start;i<wire.size();i+=stride){
      if(!turnAt(wire,i))return false;
      int index=0;
      for(size_t n=i+32;n<i+stride;++n){
        if(wire[n]<L'0'||wire[n]>L'9')return false;
        index=index*10+wire[n]-L'0';
      }
      if(index>=CommandChoices::maxRows)return false;
      if(index>=maxSites)required=true;
      for(size_t j=start;j<i;j+=stride)if(!wire.compare(i,stride,wire,j,stride))return false;
    }
    return required==wide;
  }
  bool canMakePage()const{
    return (navigation||dialogue.rfind(L"网址 · ",0)==0)&&
      dialogue.find(L" · 不保存")==wstring::npos&&dialogue.rfind(L"网页链接",0)!=0&&addressRow()>=0;
  }
  // Store the original offer even if a later batch repeats the same URL
  // at a different index. Checking a URL never changes the active row.
  bool siteChecked(const wstring& url)const{
    return any_of(selection.begin(),selection.end(),[&](const Site& site){return site.value==url;});
  }
  bool toggleSite(int slot){
    int index=picks.rows.empty()?(slot==0?0:-1):picks.atSlot(slot);
    if(!pageRequest.empty()||!canMakePage()||index<0)return false;
    const auto& url=picks.rows.empty()?answer:picks.rows[index].value;
    if(!addressValue(url))return false;
    auto it=find_if(selection.begin(),selection.end(),[&](const Site& site){return site.value==url;});
    if(it!=selection.end())selection.erase(it);
    else if(selection.size()<maxSites)selection.push_back({turn,url,index});
    else return false;
    return true;
  }
  wstring selectionFrame()const{
    if(selection.size()>maxSites)return {};
    bool wide=any_of(selection.begin(),selection.end(),[](const Site& site){return site.index>=maxSites;});
    wstring refs=wide?L"@":L"";
    for(const auto& site:selection){
      if(site.turn.size()!=32||!turnAt(site.turn,0)||site.index<0||site.index>=CommandChoices::maxRows)return {};
      refs+=site.turn;
      if(wide)refs+=to_wstring(10000+site.index).substr(1);
      else refs+=wchar_t(L'0'+site.index);
    }
    return refs;
  }
  wstring pageWire(int button)const{
    if(!pageAction(button)||!canMakePage()||(button==joinButton&&selection.size()<2))return {};
    wstring wire=(button==joinButton?L"iZ\t":L"iw\t")+turn;
    if(!selection.empty())wire+=L"\t"+selectionFrame();
    return pageFrame(wire)?wire:wstring{};
  }
  bool samePageRequest()const{
    return !pageRequest.empty()&&pageRequest==pageWire(pageRequest.rfind(L"iZ\t",0)==0?joinButton:generateButton);
  }
  bool beginPage(int button,bool mouse){
    if(!mouse||!pageRequest.empty())return false;
    pageRequest=pageWire(button);
    return !pageRequest.empty();
  }
  static bool pageAccepted(int status,const wstring& reply,wstring& notice){
    if(status==1&&reply==L"ok")return true;
    notice=status==1&&reply.rfind(L"!\t",0)==0&&reply.size()>2?reply.substr(2):L"未能打开网页工具，请重试";
    return false;
  }
  struct Previous {
    wstring body,spelling,answer,parent,dialogue;bool attach=false,asking=false;CommandChoices picks;bool rejected=false;
    size_t cursor=wstring::npos,mark=wstring::npos;
    bool changingSites=false;
    DraftPictures pictures;
    int terminalMode=0;
  } previous;
  RECT follow={},chatBox={},rejectBox={};
  bool chatOnly=false;
  bool following()const{return !previous.answer.empty();}
  bool acceptsToolCard()const{
    return active&&stickerHost&&!nested()&&!following()&&parent.empty()&&!chatOnly&&!navigation&&
      (field==L'd'||field==L'c')&&pictures.empty()&&!editPending&&!childPending&&!stickers.active&&answer.empty();
  }
  StickerCard::Intent stickerIntent(wstring_view prompt)const{
    return acceptsToolCard()&&spelling.empty()?StickerCard::intent(prompt):StickerCard::Intent::None;
  }
  bool stickerScreenEnabled()const{
    return unified&&attach&&canAttachWindow()&&!previewMode()&&writingShotEnabled();
  }
  // Only the same visible prompt can authorize a contextual suggestion.
  // Turning screenshots on after the previous paint must not upgrade a search.
  bool suggestSticker(bool learnable){
    return !stickerScreenPrompt.empty()&&stickerScreenPrompt==body&&
      stickerIntent(body)==StickerCard::Intent::Context&&unified&&captureForSubmit(learnable);
  }
  static const wchar_t* stickerNotice(StickerCard::Intent intent,bool screen){
    if(intent==StickerCard::Intent::Saved)return L"仅查看本机收藏";
    if(intent==StickerCard::Intent::Context)return screen?L"看整窗截图 · 仅搜通用词":L"不截图 · 推荐常用表情";
    return L"仅联网搜索关键词 · 不截图";
  }
  int offset=0,maxOffset=0,step=0,pressed=0;
  static constexpr int settingsButton=225,pinButton=226;
  RECT action={},back={},settingsBox={},pinBox={},closeBox={},copyBox={};
  bool floating=false,parked=false,moving=false,positioned=false,dragged=false;
  POINT position={},grab={};
  bool copy(HWND owner,bool selectionOnly=false)const{
    // Only an explicit copy or cut may write to the clipboard.
    if((editPending&&(editLaunch.empty()||selectionOnly))||(selectionOnly&&!hasSelection()))return false;
    wstring value=editPending?editReplacement:selectionOnly?body.substr(rangeStart(),rangeEnd()-rangeStart()):answer.empty()?draftText():answer;
    if(value.empty())return false;
    wstring normalized;
    for(auto c:value){
      if(c==L'\n'&&(normalized.empty()||normalized.back()!=L'\r'))normalized+=L'\r';
      normalized+=c;
    }
    size_t bytes=(normalized.size()+1)*sizeof(wchar_t);
    auto block=GlobalAlloc(GMEM_MOVEABLE,bytes);if(!block)return false;
    auto buffer=GlobalLock(block);
    if(!buffer){GlobalFree(block);return false;}
    memcpy(buffer,normalized.c_str(),bytes);GlobalUnlock(block);
    if(!OpenClipboard(owner)){GlobalFree(block);return false;}
    bool copied=EmptyClipboard()&&SetClipboardData(CF_UNICODETEXT,block);
    CloseClipboard();if(!copied)GlobalFree(block);
    return copied;
  }
  bool append(const wstring& s){
    if(retainedSize()+s.size()>limit)return false;
    if(!s.empty()||hasSelection())failure.clear();
    size_t at=rangeStart();
    body.replace(at,rangeEnd()-at,s);
    setCaret(at+s.size());return true;
  }
  // Only an explicitly submitted command may send the full body. Never
  // send even a prefix or suffix of an oversized draft to autocomplete.
  wstring completionContext()const{
    if(body.size()>draftLimit)return {};
    auto value=body.substr(0,rangeStart());
    for(auto& c:value)if(c==L'\t'||c==L'\r'||c==L'\n')c=L' ';
    return value;
  }
  wstring commandBody()const{
    // A pending syllable is resolved by the broker. The reserved form feed
    // marks the insertion slot only when there is a suffix to preserve.
    auto value=spelling.empty()?body:body.substr(0,rangeStart());
    if(!spelling.empty()&&rangeEnd()<body.size()){
      value+=L'\f';value.append(body,rangeEnd(),wstring::npos);
    }
    replace(value.begin(),value.end(),L'\t',L'\v');
    return value;
  }
  // Send the selection OR the bounded neighbours of the insertion point.
  // Never walk earlier layers or read the host application's field here.
  wstring childContext(bool address)const{
    wstring value;
    if(hasSelection())value=L"S"+body.substr(rangeStart(),rangeEnd()-rangeStart());
    else if(address)value=L"C\f";
    else{
      size_t at=caret(),start=at>240?at-240:0;
      if(snap(body,start)!=start)++start;
      value=L"C"+body.substr(start,at-start)+L"\f"+body.substr(at,snap(body,at+240)-at);
    }
    replace(value.begin(),value.end(),L'\t',L'\v');
    return value;
  }
  wstring heading()const{
    // The candidate strip only displays the tail. Measuring every suffix
    // of a large paste in the paint loop would freeze the host application.
    size_t end=rangeStart(),start=end>64?end-64:0;
    if(start&&IS_LOW_SURROGATE(body[start]))++start;
    auto value=body.substr(start,end-start);
    for(auto& c:value)if(c==L'\t'||c==L'\r'||c==L'\n')c=L' ';
    return (start?L"…":L"<")+value+L" ";
  }
  void erase(bool forward=false){
    size_t a=rangeStart(),b=rangeEnd();
    if(a==b){
      if(forward)b=adjacent(b,true);
      else a=adjacent(a,false);
    }
    if(a!=b)failure.clear();
    body.erase(a,b-a);setCaret(a);
  }
  void eraseForward(){erase(true);}
  int hit(LPARAM coords)const{
    POINT pt={short(LOWORD(coords)),short(HIWORD(coords))};
    if(stickers.active)return stickers.hit(pt);
    if(childPending)return PtInRect(&childCreateBox,pt)?createChild:
      PtInRect(&childCancelBox,pt)||PtInRect(&childCloseBox,pt)?cancelChild:
      PtInRect(&childLessBox,pt)?literalLess:0;
    if(editPending)return !editFailed&&PtInRect(&action,pt)?1:PtInRect(&back,pt)?2:PtInRect(&closeBox,pt)?4:
      !editLaunch.empty()&&PtInRect(&copyBox,pt)?5:0;
    if(PtInRect(&settingsBox,pt))return settingsButton;
    if(canPin()&&PtInRect(&pinBox,pt))return pinButton;
    if(acceptsPictures()){
      if(PtInRect(&addPicture,pt))return DraftPictures::addButton;
      for(int i=0;i<int(pictures.items.size());++i)
        if(PtInRect(&removePicture[i],pt))return DraftPictures::removeButton+i;
    }
    if(previewMode()&&!floating&&!terminalReading){
      if(terminalReady()&&PtInRect(&terminalToggleBox,pt))return terminalToggle;
      if(PtInRect(&terminalRetryBox,pt))return terminalRetry;
    }
    if(effortPicker()&&answer.empty()&&!floating)if(int choice=effort.hit(pt))return choice;
    if(picks.paged()){
      if(PtInRect(&prevChoiceBox,pt))return prevChoices;
      if(PtInRect(&nextChoiceBox,pt))return nextChoices;
    }
    if(pageRequest.empty()){
      for(int i=0;i<maxSites;i++)if(PtInRect(&siteBoxes[i],pt)&&canMakePage())return siteButton+i;
      if(!selection.empty()&&PtInRect(&clearSitesBox,pt)&&canMakePage())return clearSitesButton;
      if(selection.size()>=2&&PtInRect(&joinBox,pt)&&canMakePage())return joinButton;
      if(PtInRect(&generateBox,pt)&&canMakePage())return generateButton;
    }
    if(canReject()&&PtInRect(&rejectBox,pt))return 8;
    int row=picks.rowAt(pt);
    if(row>=0)return 10+row;
    return PtInRect(&closeBox,pt)?4:PtInRect(&chatBox,pt)?7:PtInRect(&follow,pt)?6:PtInRect(&copyBox,pt)?5:PtInRect(&action,pt)?1:PtInRect(&back,pt)?2:0;
  }
  void scroll(int amount){
    offset=max(0,min(maxOffset,offset+amount));
  }
  static bool displayable(const wchar_t* text,size_t n,bool multiline){
    for(size_t i=0;i<n;++i){
      auto c=text[i];
      if(IS_HIGH_SURROGATE(c)&&i+1<n&&IS_LOW_SURROGATE(text[i+1])){++i;continue;}
      if(multiline&&(c==L'\t'||c==L'\n'||c==L'\r'))continue;
      if(IS_HIGH_SURROGATE(c)||IS_LOW_SURROGATE(c)||c<32||(c>=0x7f&&c<=0x9f))return false;
    }
    return true;
  }
  // Only invoked by an explicit Ctrl+V while the prompt editor is open.
  static wstring pastedText(const wchar_t* text,size_t size,wstring& error){
    size_t n=0;while(n<size&&n<=limit&&text[n])n++;
    if(n>limit){error=tooLong;return {};}
    if(!n||n>=size)return {};
    if(!displayable(text,n,true)){
      error=L"含不支持的控制符或无效文字，未粘贴";return {};
    }
    return wstring(text,n);
  }
  static wstring paste(HWND owner,wstring& error){
    if(!OpenClipboard(owner))return {};
    struct Close { ~Close(){CloseClipboard();} } close;
    auto handle=GetClipboardData(CF_UNICODETEXT);
    if(!handle)return {};
    size_t size=size_t(GlobalSize(handle)/sizeof(wchar_t));
    auto text=static_cast<const wchar_t*>(GlobalLock(handle));
    if(!text)return {};
    struct Unlock { HANDLE h;~Unlock(){GlobalUnlock(h);} } lock{handle};
    return pastedText(text,size,error);
  }
  wchar_t literalSymbol(WPARAM k,bool shift)const{
    if(directInput){
      switch(k){
        case VK_OEM_COMMA:return shift?L'<':L',';
        case VK_OEM_PERIOD:return shift?L'>':L'.';
        case VK_OEM_1:return shift?L':':L';';
        case VK_OEM_2:return shift?L'?':L'/';
        case VK_OEM_4:return shift?L'{':L'[';
        case VK_OEM_6:return shift?L'}':L']';
      }
    }
    return symbol(k,shift);
  }
  static wchar_t symbol(WPARAM k,bool shift){
    if(k>='0'&&k<='9')return shift?L")!@#$%^&*("[k-'0']:wchar_t(k);
    if(k>=VK_NUMPAD0&&k<=VK_NUMPAD9)return wchar_t(L'0'+k-VK_NUMPAD0);
    if(k>='A'&&k<='Z'&&shift)return wchar_t(k);
    switch(k){
      case VK_SPACE:return L' ';
      case VK_OEM_COMMA:return shift?L'<':L'，';
      case VK_OEM_PERIOD:return shift?L'>':L'。';
      case VK_OEM_1:return shift?L'：':L'；';
      case VK_OEM_2:return shift?L'？':L'/';
      case VK_OEM_3:return shift?L'~':L'\x60';
      case VK_OEM_4:return shift?L'{':L'【';
      case VK_OEM_5:return shift?L'|':L'\\';
      case VK_OEM_6:return shift?L'}':L'】';
      case VK_OEM_7:return shift?L'"':L'\'';
      case VK_OEM_MINUS:return shift?L'_':L'-';
      case VK_OEM_PLUS:return shift?L'+':L'=';
    }
    return 0;
  }

  // The preview shows exactly what will be inserted. Measure it with the
  // same font, wrapping and margins as draw(), capped for long replies.
  static constexpr UINT layout=DT_NOPREFIX|DT_WORDBREAK|DT_EDITCONTROL|DT_EXPANDTABS;
  // Hard-wrap long paths, URLs and unbroken identifiers too. The lines are
  // slices into the original text; leading/trailing spaces are never trimmed.
  // Long pasted scripts can be a single line or have thousands of lines.
  // Cache display-only offsets so animation frames only paint visible rows.
  wstring longPreview;
  wstring measuredBody,measuredSpelling;
  size_t measuredStart=0,measuredEnd=0;
  bool measuredWaiting=false;
  vector<int> longEnds,advances;
  bool terminalPreview=false;
  wstring previewText;
  vector<int> previewEnds;
  int previewWidth=0,previewHeight=0;
  int longWidth=0,longHeight=0,preferredX=-1;
  RECT draftView={};
  bool atWrapEnd=false;
  static vector<int> editLines(HDC dc,const wstring& value,int width,bool multiline=false,vector<int>* widths=nullptr,
                               int first=0,size_t maxLines=wstring::npos){
    vector<int> ends;
    if(widths){
      widths->resize(value.size());
      fill(widths->begin()+first,widths->end(),0);
    }
    for(int pos=first,posEnd=int(value.size());pos<posEnd&&ends.size()<maxLines;){
      int fit=0;SIZE extent={};
      int count=min(posEnd-pos,128);
      if(pos+count<posEnd&&IS_HIGH_SURROGATE(value[pos+count-1]))--count;
      if(multiline)for(int i=0;i<count;++i)
        if(value[pos+i]==L'\r'||value[pos+i]==L'\n'){count=i;break;}
      // GDI supplies row-relative cumulative advances in the same call
      // that fits the line. Do not measure individual glyphs on click.
      if(count&&!GetTextExtentExPointW(dc,value.data()+pos,count,max(1,width),&fit,
                                        widths?widths->data()+pos:nullptr,&extent))return {};
      int end=pos+(count?max(1,fit):0);
      if(end>pos&&end<posEnd&&IS_HIGH_SURROGATE(value[end-1])&&IS_LOW_SURROGATE(value[end]))
        end+=end==pos+1?1:-1;
      if(widths&&end>pos+fit){
        if(!GetTextExtentPoint32W(dc,value.data()+pos,end-pos,&extent))return {};
        (*widths)[end-1]=extent.cx;
      }
      if(multiline){
        if(end<posEnd&&value[end]==L'\r')++end;
        if(end<posEnd&&value[end]==L'\n')++end;
      }
      ends.push_back(end);pos=end;
    }
    // A terminal newline leaves a real, editable blank line.
    if(multiline&&!value.empty()&&(value.back()==L'\r'||value.back()==L'\n'))ends.push_back(int(value.size()));
    return ends;
  }
  // A single script can contain 200,000 code units. Keep a small measured
  // buffer ahead of the viewport and extend it only as the user scrolls.
  void scriptLines(HDC dc,const wstring& value,int width,int line,int span,vector<int>& ends)const{
    if(int(ends.size())>=max(0,offset)/line+span/line+8)return;
    int first=ends.empty()?0:ends.back();
    if(first>=int(value.size()))return;
    auto more=editLines(dc,value,width,false,nullptr,first,64);
    ends.insert(ends.end(),more.begin(),more.end());
  }
  // Repainting the mascot or scrolling must not rebuild a large pasted
  // draft. After an edit, keep all complete rows before the first change.
  void measureDraft(HDC dc,int wrap,int line,bool waiting,bool editable){
    const bool reuse=longWidth==wrap&&longHeight==line&&!longEnds.empty();
    if(reuse&&measuredWaiting==waiting&&measuredSpelling==spelling&&
       (spelling.empty()||(measuredStart==rangeStart()&&measuredEnd==rangeEnd()))&&
       measuredBody==body)return;
    measuredWaiting=waiting;measuredBody=body;measuredSpelling=spelling;
    measuredStart=rangeStart();measuredEnd=rangeEnd();
    wstring value;value.reserve(body.size()+spelling.size()+2);
    value+=L'<';
    if(spelling.empty())value+=body;
    else value+=draftText();
    if(waiting)value+=L'>';
    replace(value.begin(),value.end(),L'\t',L'　');
    if(reuse){
      auto diff=mismatch(value.begin(),value.end(),longPreview.begin(),longPreview.end());
      // Re-measure the preceding row on an exact boundary too. It can
      // absorb the next character or a newly inserted line break.
      auto row=lower_bound(longEnds.begin(),longEnds.end(),int(diff.first-value.begin()));
      longEnds.erase(row,longEnds.end());
    }else longEnds.clear();
    longPreview=move(value);longWidth=wrap;longHeight=line;
    int first=longEnds.empty()?0:longEnds.back();
    auto suffix=editLines(dc,longPreview,wrap,true,&advances,first);
    if(suffix.empty())longEnds.clear();
    else longEnds.insert(longEnds.end(),suffix.begin(),suffix.end());
    if(editable)revealCaret=true;
  }
  // Long replacements and scalar terminal commands are read-only. Cache
  // their display offsets independently of the editable draft's caret.
  const vector<int>& previewLines(HDC dc,const wstring& value,int width,int line,int scriptSpan=0){
    if(previewWidth!=width||previewHeight!=line||previewText!=value||previewEnds.empty()){
      previewEnds.clear();
      previewText=value;previewWidth=width;previewHeight=line;
    }
    if(scriptSpan>0)scriptLines(dc,value,width,line,scriptSpan,previewEnds);
    else if(previewEnds.empty()||previewEnds.back()!=int(value.size()))previewEnds=editLines(dc,value,width,true);
    return previewEnds;
  }
  // Display offsets include the leading '<'. A soft wrap shares one text
  // position between two rows. End and a click at the right edge belong to
  // the preceding row, whereas Home on the next row stays on that row.
  void resetCaretColumn(){preferredX=-1;atWrapEnd=false;}
  int lineStart(int row)const{return row?longEnds[row-1]:0;}
  int lineEnd(int row)const{
    int end=longEnds[row],start=lineStart(row);
    while(end>start&&(longPreview[end-1]==L'\r'||longPreview[end-1]==L'\n'))--end;
    return end;
  }
  int caretRow()const{
    int pos=1+int(caret());
    auto it=atWrapEnd?lower_bound(longEnds.begin(),longEnds.end(),pos):upper_bound(longEnds.begin(),longEnds.end(),pos);
    return min(int(it-longEnds.begin()),int(longEnds.size())-1);
  }
  int lineX(int row,int pos)const{return pos<=lineStart(row)?0:advances[pos-1];}
  int nearestPosition(int row,int x)const{
    int pos=max(1,lineStart(row)),end=lineEnd(row);
    for(int next=pos+1;next<=end;++next){
      if(snap(longPreview,next)!=size_t(next))continue;
      if(x*2<lineX(row,pos)+lineX(row,next))break;
      pos=next;
    }
    return pos;
  }
  void setRowPosition(int row,int pos){
    setCaret(size_t(pos-1));
    atWrapEnd=row+1<int(longEnds.size())&&pos==longEnds[row]&&pos==lineEnd(row);
  }
  bool draftVisible()const{
    return active&&!editPending&&answer.empty()&&spelling.empty()&&picks.rows.empty()&&
      !IsRectEmpty(&draftView)&&(body.empty()||(!longEnds.empty()&&longPreview.size()==body.size()+1));
  }
  bool inDraft(LPARAM coords)const{
    POINT pt={short(LOWORD(coords)),short(HIWORD(coords))};
    return draftVisible()&&PtInRect(&draftView,pt);
  }
  bool placeCaret(LPARAM coords){
    // Only a drag that started in this draft can extend past its edges.
    if(dragSelect?(floating||!draftVisible()):!inDraft(coords))return false;
    if(body.empty()){setCaret(0);return true;}
    int y=short(HIWORD(coords))-draftView.top+offset;
    int row=y/longHeight;
    if(y<0)setCaret(0);
    else if(row>=int(longEnds.size()))setCaret(body.size());
    else setRowPosition(row,nearestPosition(row,short(LOWORD(coords))-draftView.left));
    return true;
  }
  bool moveLine(WPARAM key){
    if((key!=VK_UP&&key!=VK_DOWN&&key!=VK_HOME&&key!=VK_END)||floating||!draftVisible())return false;
    if(body.empty()){setCaret(0);return true;}
    int row=caretRow();
    if(key==VK_HOME||key==VK_END)setRowPosition(row,key==VK_HOME?max(1,lineStart(row)):lineEnd(row));
    else{
      int x=preferredX>=0?preferredX:lineX(row,1+int(caret()));
      row=clamp(row+(key==VK_UP?-1:1),0,int(longEnds.size())-1);
      setRowPosition(row,nearestPosition(row,x));
      preferredX=x;
    }
    return true;
  }
  // Reserve the same area for every selection. No focusable second
  // window, no resize under the pointer, and no extra hit target.
  static constexpr int introHeight=86, companionHeight=56;
  int height(HWND window,int width,int dpi,bool talk)const{
    if(stickers.active)return stickers.height();
    if(childPending)return 154;
    if(editPending){
      if(editReplacement.size()>512)return 362;
      auto dc=GetDC(window);if(!dc)return 362;
      auto face=CreateFontW(-MulDiv(16,dpi,96),0,0,0,400,0,0,0,DEFAULT_CHARSET,0,0,CLEARTYPE_QUALITY,0,L"Microsoft YaHei UI");
      auto old=SelectObject(dc,face);
      int span=width-MulDiv(112,dpi,96);
      int lines=int(editLines(dc,editOriginal,span).size()+editLines(dc,editReplacement,span).size());
      SelectObject(dc,old);DeleteObject(face);ReleaseDC(window,dc);
      return clamp(122+lines*25+(editReplacement.empty()?0:24),164,362);
    }
    const bool pages=canMakePage();
    int extra=(canReject()?36:0)+(pages?pageRow:0)+(talk&&!failed()&&!picks.described()?companionHeight:0);
    if(failed())extra+=32+20*int(failureLines(MulDiv(width,96,dpi)).size());
    if(!picks.rows.empty())return extra+94+36*picks.visible()+(picks.paged()?pagerHeight:0)+(picks.effects?26:0)+
      (picks.scripts||picks.managed()?146:picks.preview()?84:0)+(picks.described()?introHeight:0);
    if(answer.empty()){
      if(showTerminalPanel())extra+=terminalInfoRow+(showTerminalText()?terminalPanel:0);
      return extra+(!pictures.empty()&&acceptsPictures()?58:0)+
        (body.size()>38?216:154)+(effort.expanded?CommandEffort::rowHeight:0);
    }
    if(answer.size()>512)return extra+362;
    auto dc=GetDC(window);if(!dc)return 362+extra;
    auto font=CreateFontW(-MulDiv(16,dpi,96),0,0,0,400,0,0,0,DEFAULT_CHARSET,0,0,CLEARTYPE_QUALITY,0,L"Microsoft YaHei UI");
    auto old=SelectObject(dc,font);
    RECT area={0,0,max(1,width-MulDiv(pages?76:53,dpi,96)),0};
    if(terminalPreview)area.bottom=LONG(editLines(dc,answer,area.right).size())*MulDiv(22,dpi,96);
    else DrawTextW(dc,answer.c_str(),-1,&area,layout|DT_CALCRECT);
    SelectObject(dc,old);DeleteObject(font);ReleaseDC(window,dc);
    return extra+min(362,max(164,120+MulDiv(area.bottom,96,dpi)));
  }

  template<class Text,class Font,class Px>
  void drawEdit(SkinBuffer& canvas,Text text,Font font,Px px,int width,int height,const wstring& notice){
    const bool removing=editReplacement.empty();
    const auto& skin=canvas.skin;
    const COLORREF ink=skin.ink(),muted=skin.label(RGB(123,82,54)),
                   red=skin.errorText(RGB(153,53,32)),green=skin.successText(RGB(53,95,50));
    follow=chatBox=copyBox=rejectBox=action=back={};
    text(removing?L"删除预览":L"替换预览",40,0,width-40,42,16,ink,700);
    if(width>=300){
      canvas.panel({px(120),px(8),px(228),px(34)},px(9),skin.soft(0xF6E9D6));
      text(editSelection?L"已选中的文字":L"光标前的文字",120,8,228,26,13,muted,500,true);
    }
    closeBox={px(width-38),px(5),px(width-6),px(36)};
    text(L"×",width-38,4,width-6,32,22,muted,500,true,L"Segoe UI");
    canvas.panel({px(12),px(44),px(width-12),px(height-50)},px(9),skin.border(0xF2E1CA));
    canvas.panel({px(13),px(45),px(width-13),px(height-51)},px(8),skin.paper(0xFFFEFB));
    auto dc=canvas.dc;
    auto face=font(16,400);auto old=SelectObject(dc,face);
    RECT view={px(22),px(54),px(width-29),px(height-60)};
    const int left=px(83),line=px(25),gap=px(24),span=max(1,int(view.bottom-view.top));
    const auto before=editLines(dc,editOriginal,view.right-left);
    const auto& after=previewLines(dc,editReplacement,view.right-left,line,editEffect?span:0);
    int content=int(before.size()+after.size())*line+(removing?0:gap);
    maxOffset=max(0,content-span);offset=clamp(offset,0,maxOffset);step=max(line,span-line);
    int saved=SaveDC(dc);
    bool visible=face&&saved&&!before.empty()&&(removing||!after.empty())&&span>=line&&view.right-left>=px(32);
    if(visible){
      IntersectClipRect(dc,view.left,view.top,view.right,view.bottom);
      int y=int(view.top)+max(0,(span-content)/2)-offset;
      auto block=[&](const wstring& value,const vector<int>& ends,bool replacement){
        int tagY=clamp(int(view.top),y,y+(int(ends.size())-1)*line);
        RECT tag={view.left,tagY,left-px(10),tagY+line};
        SetTextColor(dc,replacement?green:red);
        DrawTextW(dc,replacement?(editLaunch.empty()?L"改为":L"命令"):removing?L"删除":L"原文",-1,&tag,DT_SINGLELINE|DT_VCENTER|DT_CENTER);
        SetTextColor(dc,ink);
        int top=y;
        for(int i=max(0,(int(view.top)-top)/line);i<int(ends.size())&&top+i*line<view.bottom;++i){
          int start=i?ends[i-1]:0,end=ends[i];
          y=top+i*line;
          RECT area={left,y,view.right,y+line};
          DrawTextW(dc,value.data()+start,end-start,&area,DT_SINGLELINE|DT_VCENTER|DT_NOPREFIX);
        }
        y=top+int(ends.size())*line;
      };
      block(editOriginal,before,false);
      if(!removing){
        y+=gap/2;
        if(y>=view.top&&y<view.bottom)canvas.panel({view.left,y,view.right,y+px(1)},0,skin.soft(0xF2E1CA));
        y+=gap-gap/2;
        block(editReplacement,after,true);
      }
    }
    if(saved)RestoreDC(dc,saved);
    SelectObject(dc,old);DeleteObject(face);
    if(maxOffset){
      int thumb=max(px(14),MulDiv(span,span,content));
      int y=int(view.top)+MulDiv(span-thumb,offset,maxOffset);
      canvas.panel({px(width-21),y,px(width-17),y+thumb},px(2),skin.border(0xCD9B6B));
    }
    const int y=height-42;
    if(visible&&!editFailed){
      action={px(width-122),px(y),px(width-12),px(y+33)};
      canvas.panel(action,px(9),floating?skin.accent(0x8C582E):removing?0xAC4128:skin.accent(0x9D471F));
      text(floating?L"回原窗口":removing?L"确认删除":L"确认替换",width-122,y,width-12,33,14,
           removing&&!floating?RGB(255,255,255):skin.onAccent(),600,true);
    }
    int cancelAt=width-(IsRectEmpty(&action)?86:204);
    back={px(cancelAt),px(y),px(cancelAt+74),px(y+33)};
    canvas.panel(back,px(9),skin.soft(0xF6E9D6));
    text(L"取消",cancelAt,y,cancelAt+74,33,13,muted,500,true);
    if(!editLaunch.empty()){
      copyBox={px(cancelAt-80),px(y),px(cancelAt-6),px(y+33)};
      canvas.panel(copyBox,px(9),skin.soft(0xF6E9D6));
      text(L"复制命令",cancelAt-80,y,cancelAt-6,33,13,muted,500,true);
      cancelAt-=80;
    }
    auto hint=editFailed?L"原文已变化，请重新生成":!visible?L"无法显示完整预览，请取消":floating?L"请回原输入框确认":
              !editLaunch.empty()?L"仅替换为启动命令，不执行":
              maxOffset?L"滚动查看全文 · 点击确认后修改":L"点击确认后才会修改原文";
    text(notice.empty()?wstring(hint):notice,15,y,cancelAt-6,33,12,notice.empty()&&visible&&!editFailed?muted:red);
  }

  // Reuse the no-activate card. A modal system dialog would move TSF focus
  // away from the field and could detach or discard the draft.
  template<class Text,class Px>
  void drawChildPrompt(SkinBuffer& canvas,Text text,Px px,int width,int height,const ShortcutMap& shortcuts){
    const auto& skin=canvas.skin;
    auto ink=skin.ink(),muted=skin.label(RGB(123,82,54));
    childCloseBox={px(width-38),px(5),px(width-6),px(36)};
    text(L"创建第 "+to_wstring(depth+1)+L" 层子指令？",42,0,width-40,42,16,ink,700);
    text(L"×",width-38,4,width-6,32,22,muted,500,true,L"Segoe UI");
    auto target=L"第 "+to_wstring(depth)+L" 层";
    canvas.panel({px(12),px(43),px(width-12),px(99)},px(9),skin.wash(0xFFF6E7));
    text(hasSelection()?L"填回时将替换"+target+L"选中的文字。":L"结果可填回"+target+L"的光标位置。",
      22,47,width-20,24,14,ink,600);
    text(L"创建只会打开新草稿，不会发送内容。",22,71,width-20,23,13,muted);
    int y=height-43;
    int createWidth=min(134,(width-30)*2/5),cancelWidth=min(98,(width-30)*3/10);
    auto button=[&](RECT& box,int x,int right,const wstring& label,bool primary=false){
      box={px(x),px(y),px(right),px(y+33)};
      canvas.panel(box,px(9),primary?skin.accent(0x9D471F):skin.soft(0xF6E9D6));
      text(label,x+3,y,right-3,33,14,primary?skin.onAccent():ink,primary?600:500,true);
    };
    auto caption=[&](const wchar_t* title,Shortcut id,int span){
      auto key=shortcuts.label(id);
      return key.size()<=4&&span>=90?wstring(title)+L"  "+key:wstring(title);
    };
    int x=width-12-createWidth;
    button(childCreateBox,x,width-12,caption(L"创建",Shortcut::DraftEnter,createWidth),true);
    button(childCancelBox,x-8-cancelWidth,x-8,caption(L"取消",Shortcut::Cancel,cancelWidth));
    button(childLessBox,12,min(114,x-16-cancelWidth),L"只输入 <");
  }

  // The preview is read-only and has its own viewport. It never shares the
  // draft's line offsets, selection, or clipboard/insert targets.
  template<class Font,class Px>
  void drawTerminalText(SkinBuffer& canvas,Font font,Px px,int width,int top,int height){
    auto dc=canvas.dc;
    const auto& skin=canvas.skin;
    terminalView={px(12),px(top),px(width-12),px(top+height-7)};
    canvas.panel(terminalView,px(8),skin.soft(0xF6E9D6));
    RECT view={px(22),px(top+5),px(width-28),px(top+height-12)};
    int wrap=int(view.right-view.left),span=int(view.bottom-view.top),line=max(1,px(20));
    auto face=font(14,400);auto old=SelectObject(dc,face);
    // The broker's snapshot is immutable until resetTerminal().
    if(terminalWidth!=wrap||terminalLine!=line||terminalEnds.empty()){
      terminalEnds=editLines(dc,terminalText,wrap,true);
      terminalWidth=wrap;terminalLine=line;
    }
    terminalMaxOffset=max(0,int(terminalEnds.size())*line-span);
    terminalOffset=clamp(terminalOffset,0,terminalMaxOffset);
    int saved=SaveDC(dc);
    if(saved){
      IntersectClipRect(dc,view.left,view.top,view.right,view.bottom);
      SetTextColor(dc,skin.ink());
      int y=view.top-terminalOffset%line;
      for(int i=terminalOffset/line;i<int(terminalEnds.size())&&y<view.bottom;++i,y+=line){
        int start=i?terminalEnds[i-1]:0,end=terminalEnds[i];
        while(end>start&&(terminalText[end-1]==L'\r'||terminalText[end-1]==L'\n'))--end;
        RECT slice={view.left,y,view.right,y+line};
        if(end>start)DrawTextW(dc,terminalText.data()+start,end-start,&slice,DT_SINGLELINE|DT_VCENTER|DT_NOPREFIX);
      }
      RestoreDC(dc,saved);
    }
    SelectObject(dc,old);DeleteObject(face);
    if(terminalMaxOffset){
      int thumb=min(span,max(px(14),MulDiv(span,span,terminalMaxOffset+span)));
      int y=int(view.top)+MulDiv(span-thumb,terminalOffset,terminalMaxOffset);
      canvas.panel({px(width-21),y,px(width-17),y+thumb},px(2),skin.border(0xCD9B6B));
    }
  }

  template<class Text,class Font,class Px>
  int drawTerminal(SkinBuffer& canvas,Text text,Font font,Px px,int width,int top,int base,bool waiting){
    const auto& skin=canvas.skin;
    const auto accent=skin.label(RGB(142,65,28)),muted=skin.label(RGB(123,82,54));
    const bool locked=waiting||floating;
    const bool ok=terminalReady();
    int right=width-12;
    auto button=[&](RECT& box,const wchar_t* label,int size){
      int left=right-size;
      box={px(left),px(top),px(right),px(top+26)};
      canvas.panel(box,px(8),skin.soft(0xF6E9D6));
      text(label,left,top,right,26,12,accent,600,true);
      right=left-6;
    };
    if(!locked&&ok){
      button(terminalRetryBox,L"重新读取",72);
      button(terminalToggleBox,terminalExpanded?L"收起":L"预览",54);
    }
    wstring status;
    if(ok){
      int lines=0;
      for(size_t i=0;i<terminalText.size();++i)
        if(terminalText[i]==L'\n'||(terminalText[i]==L'\r'&&
           (i+1==terminalText.size()||terminalText[i+1]!=L'\n')))++lines;
      if(terminalText.back()!=L'\r'&&terminalText.back()!=L'\n')++lines;
      status=L"已读取 "+to_wstring(lines)+L" 行";
      if(terminalMasked)status+=L" · 已脱敏";
    }else if(waiting)status=L"正在处理终端文本…";
    else if(terminalReading)status=L"正在读取终端文本…";
    else status=terminalError.empty()?L"请重新读取终端文本":terminalError;
    text(status,17,top,right,26,13,ok||terminalReading||waiting?muted:skin.errorText(RGB(161,57,30)),500);
    top+=terminalInfoRow;
    if(!locked&&showTerminalText()){
      // Let the panel shrink before the editor on small work areas.
      int available=base-top-48-(!pictures.empty()&&acceptsPictures()?58:0);
      int height=min(terminalPanel,available);
      if(height>=38){
        drawTerminalText(canvas,font,px,width,top,height);
        top+=height;
      }
    }
    return top;
  }

  // Draw the complete response with a clipped, scrollable text area, so that
  // line breaks are independent of the single-line candidate protocol.
  template<class Text,class Font,class Px>
  void draw(SkinBuffer& canvas,RECT rect,Text text,Font font,Px px,int width,int height,bool waiting,
            const wstring& notice,const BuddySpeech& voice,RECT& art,const ShortcutMap& shortcuts){
    HDC dc=canvas.dc;
    const bool ready=!answer.empty(),typing=passesTyping();
    stickerScreenPrompt.clear();
    pinGuide.drawn=false;
    const bool enteringDraft=IsRectEmpty(&draftView);
    draftView=generateBox=joinBox=clearSitesBox=addPicture=settingsBox=pinBox={};
    prevChoiceBox=nextChoiceBox=choiceArea={};
    for(auto& box:removePicture)box={};
    terminalToggleBox=terminalRetryBox=terminalView={};
    for(auto& box:siteBoxes)box={};
    const auto& skin=canvas.skin;
    const COLORREF ink=skin.ink(),muted=skin.label(RGB(123,82,54)),accent=skin.label(RGB(142,65,28)),
                   green=skin.successText(RGB(64,98,49));
    canvas.panel(rect,0,skin.border());
    RECT inner=rect;InflateRect(&inner,-max(1,px(1)),-max(1,px(1)));
    canvas.panel(inner,px(12),skin.paper(),skin.wash());
    SetBkMode(dc,TRANSPARENT);
    if(stickers.active){art={};stickers.draw(canvas,text,px,width,height,waiting,notice);return;}
    if(childPending){art={};drawChildPrompt(canvas,text,px,width,height,shortcuts);return;}
    if(editPending){art={};drawEdit(canvas,text,font,px,width,height,notice);return;}
    const bool chooseEffort=effortPicker()&&!waiting&&!ready&&!floating;
    // Anchor Settings next to Close, including during generation and preview.
    // Allocate the other controls from the right so their hit areas never overlap.
    const bool iconOnly=width<448,shortModel=width<375;
    const int settingsRight=width-42,settingsLeft=settingsRight-(iconOnly?30:56);
    const int modelRight=settingsLeft-8,modelLeft=modelRight-(chooseEffort?(shortModel?62:unified?116:98):(shortModel&&codex?52:76));
    const int titleEnd=modelLeft-8;
    const bool offer=!nested()&&configured()&&!navigation&&field!=L'u'&&!waiting&&titleEnd>=(ready?206:160)&&
                     (ready?(!turn.empty()&&dialogue.rfind(L"网址 · ",0)!=0):!floating);
    const bool showFollow=!nested()&&ready&&!waiting&&!asking&&!turn.empty()&&titleEnd>=150;
    // Reserve the same space for both pin states. Shorten the title first
    // so that adding Pin never crowds out Follow up or Chat on narrow cards.
    const bool showPin=canPin()&&!waiting;
    const int buttonsEnd=offer?206:showFollow?150:104;
    const int shift=showPin&&titleEnd-buttonsEnd<50?34:0;
    const int pinWidth=showPin?min(70,titleEnd-buttonsEnd+shift-6):0;
    const int pinLeft=titleEnd-pinWidth;
    const bool guidePin=pinGuide.active&&pinWidth>=24&&!pinned&&!floating&&!failed()&&notice.empty();
    const auto pinTip=pinWidth>=44?L"点「固定」就能连续选答案":L"点图钉就能连续选答案";
    if(nested()){
      // Keep the destination visible in draft, preview and candidate states.
      auto level=L"第 "+to_wstring(depth)+L" 层";
      if(titleEnd>=202){
        text(L"子指令",40,0,95,42,16,ink,700);
        int right=min(215,titleEnd);
        canvas.panel({px(99),px(8),px(right),px(34)},px(9),skin.soft(0xF6E9D6));
        text(level+(replacing?L" · 替换选区":L" · 插入文字"),99,8,right,26,12,accent,600,true);
      }else text(level+(replacing?L" · 选区":L" · 插入"),40,0,titleEnd,42,14,ink,700);
    }else if(shift)text(picks.effects?L"特效":picks.scripts?L"JS":picks.managed()?L"任务":L"答案",40,0,74,42,15,ink,700);
    else text(picks.effects?L"选择特效":picks.scripts?L"JS 命令":picks.managed()?L"任务预览":!picks.rows.empty()?L"选择答案":ready?(asking?L"请补充":L"结果预览"):following()?(rejected?L"换个方向":previous.asking?L"回答问题":L"继续追问"):field==L'u'?L"获取网址":L"AI 指令",40,0,titleEnd,42,16,ink,700);
    follow=chatBox={};
    if(showFollow){
      int x=109-shift,r=offer?150-shift:min(191-shift,showPin?pinLeft-6:titleEnd);
      follow={px(x),px(8),px(r),px(34)};
      canvas.panel(follow,px(9),skin.selected(0xFCE4BA));
      text(r-x<58?L"追问":L"＋ 追问",x,8,r,26,13,accent,600,true);
    }
    if(offer){
      int x=ready?156-shift:110,r=ready?206-shift:min(184,titleEnd);
      chatBox={px(x),px(8),px(r),px(34)};
      canvas.panel(chatBox,px(9),chatOnly?skin.accent(0x9D471F):skin.soft(0xF6E9D6));
      text(ready?L"转聊天":chatOnly?L"✓ 聊天":L"聊天",x,8,r,26,13,chatOnly?skin.onAccent():accent,600,true);
    }
    if(pinWidth>=24){
      pinBox={px(pinLeft),px(8),px(titleEnd),px(34)};
      canvas.panel(pinBox,px(9),pinned?skin.accent(0x9D471F):pressed==pinButton||guidePin?skin.selected(0xFCE4BA):skin.soft(0xF6E9D6));
      const auto color=pinned?skin.onAccent():accent;
      const bool caption=pinWidth>=44,icon=!caption||pinWidth>=68;
      if(guidePin&&!voice.enabled&&pinWidth>=54){
        text(L"固定连选",pinLeft,8,titleEnd,26,12,color,600,true);
        pinGuide.drawn=true;
      }else{
        if(icon)text(pinned?L"\xE840":L"\xE718",pinLeft+(caption?3:0),8,caption?pinLeft+23:titleEnd,26,14,color,400,true,L"Segoe MDL2 Assets");
        if(caption)text(pinned?L"已固定":L"固定",pinLeft+(icon?22:0),8,titleEnd-(icon?3:0),26,12,color,600,true);
      }
    }
    closeBox={px(width-38),px(5),px(width-6),px(36)};
    text(L"×",width-38,4,width-6,32,22,muted,500,true,L"Segoe UI");
    settingsBox={px(settingsLeft),px(8),px(settingsRight),px(34)};
    canvas.panel(settingsBox,px(9),pressed==settingsButton?skin.selected(0xFCE4BA):skin.soft(0xF6E9D6));
    text(L"\xE713",settingsLeft+(iconOnly?0:3),8,iconOnly?settingsRight:settingsLeft+23,26,14,accent,400,true,L"Segoe MDL2 Assets");
    if(!iconOnly)text(L"设置",settingsLeft+23,8,settingsRight-3,26,12,accent,600,true);
    RECT model={px(modelLeft),px(8),px(modelRight),px(34)};
    canvas.panel(model,px(9),skin.dark()?0x1B382E:0xEAF0DF);
    effort.chip=chooseEffort?model:RECT{};
    if(chooseEffort){
      text((shortModel?wstring{}:(codex?wstring(L"Codex"):modelLabel)+L"  ")+effort.caption(effort.choice),modelLeft+2,8,modelRight-16,26,12,green,600,true);
      text(effort.expanded?L"\uE70E":L"\uE70D",modelRight-17,8,modelRight-3,26,10,green,500,true,L"Segoe MDL2 Assets");
    }else text(codex?(shortModel?L"Codex":L"Codex 云端"):modelLabel,modelLeft,8,modelRight,26,12,green,600,true);
    int top=44,base=height-50;
    if(failed()&&!waiting){
      const auto lines=failureLines(width);
      const int count=min(int(lines.size()),max(1,(base-top-80)/20));
      const int panelHeight=28+20*count;
      const auto red=skin.errorText(RGB(155,53,31));
      canvas.panel({px(12),px(top),px(width-12),px(top+panelHeight)},px(9),skin.soft(0xFFF0E9));
      text(L"请求失败",22,top+3,width-22,21,14,red,700);
      for(int i=0;i<count;++i)
        text(i+1==count&&count<int(lines.size())?lines[i]+L"…":lines[i],
             22,top+24+20*i,width-22,20,13,red,500);
      top+=panelHeight+4;
    }
    // Paint a disclosure row inside the no-activate card. A native popup
    // menu would steal the host editor's focus in some TSF applications.
    if(chooseEffort&&effort.expanded){
      bool caption=width>=416&&!effort.paged();
      if(caption)text(L"推理强度",17,top,83,28,13,muted,600);
      int x=caption?87:12,span=width-12-x;
      if(effort.paged()){
        effort.priorBox={px(10),px(top),px(40),px(top+28)};
        effort.nextBox={px(width-40),px(top),px(width-10),px(top+28)};
        canvas.panel(effort.priorBox,px(8),skin.soft(0xF6E9D6));
        canvas.panel(effort.nextBox,px(8),skin.soft(0xF6E9D6));
        text(L"‹",10,top,40,28,17,ink,600,true);
        text(L"›",width-40,top,width-10,28,17,ink,600,true);
        x=44;span=width-85;
      }
      for(int slot=0;slot<effort.visible();++slot){
        int i=effort.firstVisible()+slot;
        int left=x+slot*span/effort.visible(),right=x+(slot+1)*span/effort.visible()-3;
        auto& box=effort.options[i];
        box={px(left),px(top),px(right),px(top+28)};
        bool selected=i==effort.choice;
        canvas.panel(box,px(8),selected?skin.accent(0x9D471F):skin.soft(0xF6E9D6));
        text(effort.caption(i),left,top,right,28,width>=355?13:11,
             selected?skin.onAccent():ink,selected?700:500,true);
      }
      top+=CommandEffort::rowHeight;
    }
    if(showTerminalPanel())top=drawTerminal(canvas,text,font,px,width,top,base,waiting);
    if(!pictures.empty()&&acceptsPictures()){
      int cell=min(86,(width-24)/int(pictures.items.size()));
      for(int i=0;i<int(pictures.items.size());++i){
        int x=12+cell*i,right=x+cell-5;
        canvas.panel({px(x),px(top),px(right),px(top+52)},px(8),skin.soft(0xF9EAD4));
        pictures.items[i]->draw(dc,{px(x+4),px(top+4),px(right-21),px(top+48)});
        if(!waiting){
          removePicture[i]={px(right-22),px(top),px(right),px(top+24)};
          text(L"×",right-22,top,right,23,16,accent,600,true);
        }
        text(to_wstring(i+1),right-22,top+27,right,21,12,muted,600,true);
      }
      top+=58;
    }
    const bool pages=canMakePage();
    rejectBox={};
    const int slotsShown=picks.visible();
    if(picks.paged()){
      const bool shortCard=base-top<slotsShown*36+pagerHeight+(pages?pageRow:0)+(canReject()?36:0);
      const int h=shortCard?24:pagerHeight,buttonHeight=h-5,y=top+1;
      // Keep page controls above the list so a short last page doesn't move
      // the controls away from the pointer. The footer stays free for status.
      const int right=width-12,bw=width<400?59:67,mid=width<400?62:76,left=right-bw*2-mid;
      auto pageButton=[&](int x,int delta,RECT& target,const wchar_t* title){
        bool available=picks.pageTarget(delta)>=0;
        RECT r={px(x),px(y),px(x+bw),px(y+buttonHeight)};
        if(available)target=r;
        canvas.panel(r,px(8),available?skin.soft(0xF6E9D6):skin.wash(0xFFF6E7));
        text(title,x,y,x+bw,buttonHeight,12,available?accent:muted,available?600:400,true);
      };
      pageButton(left,-1,prevChoiceBox,L"‹ 上一页");
      pageButton(right-bw,1,nextChoiceBox,L"下一页 ›");
      text(to_wstring(picks.current/CommandChoices::perPage+1)+L" / "+to_wstring(picks.pages()),
           left+bw,y,right-bw,buttonHeight,13,ink,600,true);
      wstring keys=shortcuts.label(Shortcut::PreviousPage)+L" / "+shortcuts.label(Shortcut::NextPage);
      text(L"共 "+to_wstring(picks.rows.size())+L" 项   "+(!typing&&left>=232&&keys.size()<=14?keys:L"滚轮")+L" 翻页",
           16,y,left-4,buttonHeight,12,muted,400);
      top+=h;
    }
    // Keep the two toolbar rows in place while checking URLs. The join
    // action takes half of the generation row only once there are two.
    bool compact=pages&&base-36-pageRow<top+(picks.rows.empty()?42:18*slotsShown);
    int barHeight=compact?24:30;
    if(pages){
      base-=compact?30:pageRow;
      if(!waiting){
        const int y=base+4,middle=width/2,h=compact?24:32;
        const bool pending=!pageRequest.empty(),joining=pageRequest.rfind(L"iZ\t",0)==0;
        int left=12;
        if(selection.size()>=2){
          RECT join={px(left),px(y),px(middle-4),px(y+h)};
          if(!pending)joinBox=join;
          canvas.panel(join,px(9),pending?skin.soft(0xF6E9D6):skin.accent(0x9D471F));
          text(joining?L"正在打开…":L"拼接原网页",left,y,middle-4,h,14,pending?muted:skin.onAccent(),600,true);
          left=middle+4;
        }
        RECT generate={px(left),px(y),px(width-12),px(y+h)};
        if(!pending)generateBox=generate;
        canvas.panel(generate,px(9),pending?skin.soft(0xF6E9D6):skin.selected(0xFCE4BA));
        text(pending&&!joining?L"正在打开…":L"AI 生成网页",left,y,width-12,h,14,pending?muted:accent,600,true);
      }
    }
    if(canReject()){
      base-=barHeight+6;
      int y=base+4,right=width-12;
      if(!waiting&&pages){
        const bool any=!selection.empty();
        int x=right-(any?105:69);
        RECT counter={px(x),px(y),px(right),px(y+barHeight)};
        if(any&&pageRequest.empty())clearSitesBox=counter;
        canvas.panel(counter,px(9),any?skin.soft(0xF6E9D6):skin.wash(0xFFF6E7));
        text(L"已选 "+to_wstring(selection.size())+(any?L" · 清空":L""),x,y,right,barHeight,13,any?accent:muted,600,true);
        right=x-8;
      }
      if(!waiting&&!floating){
        rejectBox={px(12),px(y),px(right),px(y+barHeight)};
        canvas.panel(rejectBox,px(9),skin.soft(0xF7EDDF));
        int keyTop=y+(barHeight-20)/2;
        canvas.panel({px(19),px(keyTop),px(41),px(keyTop+20)},px(6),skin.paper(0xFFF9F1));
        auto reject=shortcuts.label(Shortcut::Reject);
        if(typing)text(L"\xE72C",19,keyTop-1,41,22,13,muted,400,true,L"Segoe MDL2 Assets");
        else text(reject.size()==1?reject:L"…",19,keyTop-1,41,22,13,muted,600,true);
        if(pages)text(L"换一批",51,y,102,barHeight,14,ink,600);
        else{
          text(L"都不是我想要的",51,y,right-(right>=270?110:6),30,14,ink,500);
          if(right>=270)text(L"补充要求  ›",right-107,y,right-3,30,13,accent,600,true);
        }
      }
      if(!waiting&&pages){
        auto tip=selection.size()>=2?L"保留已选网址":right<232&&!floating?L"选 2 个可拼接":L"勾选 2 个网址可拼接";
        text(tip,floating?12:max(103,right-145),y,right-6,barHeight,12,muted,400,true);
      }
    }
    // On short monitors, reserve all five number targets before the preview.
    if(picks.effects){
      text(floating?L"当前仅预览，请回原终端填入":L"单击填入启动命令，不自动执行",12,top,width-12,26,13,accent,600,true);
      top+=26;
    }
    const int rowStep=(pages||picks.paged()||picks.effects)&&slotsShown?clamp((base-top)/slotsShown,10,36):36;
    const int rowHeight=rowStep-(rowStep<18?1:2),badge=min(22,rowHeight),badgeTop=(rowHeight-badge)/2;
    auto checkbox=[&](int index,const wstring& url,int y,int h){
      if(index>=maxSites||!addressValue(url))return;
      bool checked=siteChecked(url);
      int side=min(18,h-2),x=28-side/2,t=y+(h-side)/2;
      if(pageRequest.empty())siteBoxes[index]={px(12),px(y),px(44),px(y+h)};
      canvas.panel({px(x),px(t),px(x+side),px(t+side)},px(5),
        checked?skin.accent(0x9D471F):skin.border(0xC88F59));
      if(checked)text(L"✓",x,t-1,x+side,side+1,side-2,skin.onAccent(),700,true,L"Segoe UI Symbol");
      else canvas.panel({px(x+1),px(t+1),px(x+side-1),px(t+side-1)},px(4),skin.paper(0xFFFEFB));
    };
    int num=pages?48:19;
    for(int i=0;i<slotsShown;i++){
      auto& row=picks.rows[picks.first()+i];
      const bool chosen=picks.slot()==i;
      int y=top+i*rowStep;
      row.hit={px(12),px(y),px(width-12),px(y+rowHeight)};
      canvas.panel(row.hit,px(9),chosen?skin.selected(0xFFDF9F):skin.wash(0xFFF6E7));
      if(pages){
        checkbox(i,row.value,y,rowHeight);
        row.hit.left=px(44);
      }
      canvas.panel({px(num),px(y+badgeTop),px(num+22),px(y+badgeTop+badge)},px(7),chosen?skin.accent(0xA64B20):skin.soft(0xF5E5D2));
      text(to_wstring(i+1),num,y+badgeTop,num+22,badge,13,chosen?skin.onAccent():accent,600,true);
      if(picks.scripts||picks.effects){
        text(row.label.empty()?L"命令 "+to_wstring(i+1):row.label,51,y,width-123,rowHeight,15,ink,chosen?600:400);
        text((picks.effects?L"":L"JS · ")+to_wstring(row.value.size())+L" 字符",width-118,y,width-18,rowHeight,12,muted,500,true);
        continue;
      }
      int x=num+32;
      if(!row.label.empty()){
        x=min(num+185,width/2);
        text(row.label,num+32,y,x-8,rowHeight,14,ink,600);
      }
      text(row.value,x,y,width-22,rowHeight,row.label.empty()?15:13,chosen?ink:muted,chosen?600:400);
    }
    if(!picks.rows.empty()){
      top+=rowStep*slotsShown+4;
      choiceArea={px(12),px(44),px(width-12),px(top)};
    }
    // A fixed-height speech row leaves the number keys, hit boxes and
    // answer viewport independent of the length of the current reaction.
    art={};
    auto companion=[&](int x,int y,int side){
      art={px(x),px(y),px(x)+px(side),px(y)+px(side)};
    };
    auto bubble=[&](int x,int y,int right,int h){
      for(int inset=0;inset<=1;inset++){
        DWORD fill=inset?skin.paper(0xFFFEF9):skin.border(0xEBC688);
        canvas.panel({px(x+inset),px(y+inset),px(right-inset),px(y+h-inset)},px(11-inset),fill);
        int tip=px(x-7+inset*2),cy=px(y+h/2);
        for(int j=tip;j<=px(x+inset);j++){
          int dy=j-tip;
          canvas.panel({j,cy-dy,j+1,cy+dy+1},0,fill);
        }
      }
    };
    if(picks.described()&&base-top>=introHeight-5){
      const auto& row=picks.rows[picks.current];
      int y=top+2,h=introHeight-8;
      companion(12,y+8,62);
      bubble(84,y,width-12,h);
      canvas.panel({px(95),px(y+6),px(154),px(y+28)},px(7),skin.soft(0xFCEBD1));
      text(to_wstring(picks.slot()+1)+L"  简介",95,y+6,154,22,13,accent,600,true);
      if(voice.enabled&&!failed()){
        pinGuide.drawn=guidePin&&width>=346;
        text(pinGuide.drawn?pinTip:voice.line,164,y+5,width-22,24,13,pinGuide.drawn?accent:muted,pinGuide.drawn?600:400);
      }
      auto face=font(14,400);auto old=SelectObject(dc,face);
      SetTextColor(dc,ink);
      const auto& description=!row.intro.empty()?row.intro:!row.label.empty()?row.label:picks.scripts&&!nested()?wstring(L"仅填入 Console，不会自动执行。"):row.value;
      RECT area={px(95),px(y+29),px(width-23),px(y+h-4)},measured=area;
      constexpr UINT flags=DT_WORDBREAK|DT_NOPREFIX|DT_EDITCONTROL;
      DrawTextW(dc,description.c_str(),-1,&measured,flags|DT_CALCRECT);
      area.top+=max(0L,(area.bottom-area.top-measured.bottom+measured.top)/2);
      DrawTextW(dc,description.c_str(),-1,&area,flags|DT_END_ELLIPSIS);
      SelectObject(dc,old);DeleteObject(face);
      top+=introHeight;
    }else if(!failed()&&!picks.described()&&voice.enabled&&base-top>=companionHeight-5+(picks.rows.empty()||picks.preview()?48:0)){
      base-=companionHeight;
      companion(15,base+6,46);
      pinGuide.drawn=guidePin&&width>=280;
      auto words=pinGuide.drawn?pinTip:voice.line;
      int right=min(width-12,98+14*int(wcslen(words)));
      bubble(72,base+12,right,34);
      text(words,84,base+12,right-9,34,14,pinGuide.drawn?accent:ink,pinGuide.drawn?600:400);
    }
    bool empty=body.empty()&&spelling.empty();
    if(picks.rows.empty()||(picks.preview()&&((!pages&&!picks.paged()&&!picks.effects)||base-top>=42))){
      canvas.panel({px(12),px(top),px(width-12),px(base)},px(9),skin.border(0xF2E1CA));
      canvas.panel({px(13),px(top+1),px(width-13),px(base-1)},px(8),skin.paper(0xFFFEFB));
      RECT viewport={px(24),px(top+10),px(width-29),px(base-10)};
      if(pages&&picks.rows.empty()){
        checkbox(0,answer,top+4,34);
        viewport.left=px(47);
      }
      int span=max(1,int(viewport.bottom-viewport.top));
      int saved=SaveDC(dc);
      IntersectClipRect(dc,viewport.left,viewport.top,viewport.right,viewport.bottom);
      const bool draft=!ready&&picks.rows.empty();
      if(draft&&active&&!waiting&&spelling.empty()&&(!floating||!empty))draftView=viewport;
      const bool editable=!floating&&!IsRectEmpty(&draftView);
      const int stroke=max(1,px(2));
      // The TSF host keeps focus and owns the system caret. Paint the draft
      // caret in the clipped back buffer, without inserting a glyph into it.
      auto paintCaret=[&](int x,int y){
        x=min(x,int(viewport.right)-stroke);
        RECT bar={x,y+px(2),x+stroke,y+px(20)};
        SetDCBrushColor(dc,accent);
        FillRect(dc,&bar,static_cast<HBRUSH>(GetStockObject(DC_BRUSH)));
      };
      const bool cached=ready&&!picks.effects&&(((terminalPreview||answer.size()>512)&&picks.rows.empty())||picks.managed());
      const bool mono=picks.scripts||picks.effects;
      if(cached||mono||(draft&&!empty)){
        auto face=mono?CreateFontW(-px(15),0,0,0,400,0,0,0,DEFAULT_CHARSET,0,0,CLEARTYPE_QUALITY,0,L"Consolas"):font(16,400);
        auto old=SelectObject(dc,face);SetTextColor(dc,skin.dark()?ink:RGB(57,56,65));
        int line=max(1,px(mono?20:22)),wrap=viewport.right-viewport.left-(draft?stroke:0);
        if(draft){
          measureDraft(dc,wrap,line,waiting,editable);
          SetTextColor(dc,ink);
        }else if(cached){
          SetTextColor(dc,ink);
        }else{
          auto& row=picks.rows[picks.current];
          if(row.wrapWidth!=wrap||row.lineHeight!=line){
            row.ends.clear();
            row.wrapWidth=wrap;row.lineHeight=line;
          }
          if(picks.effects)scriptLines(dc,row.value,wrap,line,span,row.ends);
          else if(row.ends.empty())row.ends=editLines(dc,row.value,wrap);
        }
        const auto& ends=draft?longEnds:cached?previewLines(dc,answer,wrap,line):picks.rows[picks.current].ends;
        const auto& value=draft?longPreview:cached?answer:picks.rows[picks.current].value;
        // Code may be one unbroken token. Draw only visible hard-wrapped
        // slices. The inserted value has no display-only line separators.
        maxOffset=max(0,int(ends.size())*line-span);
        if(draft&&offset<0)offset=maxOffset;
        offset=clamp(offset,0,maxOffset);step=max(line,span-line);
        const int current=editable&&!ends.empty()?caretRow():-1;
        // Only an edit or a caret move should undo manual scrolling.
        if(current>=0&&(enteringDraft||revealCaret)){
          int topY=current*line;
          offset=clamp(offset,max(0,topY+min(line,span)-span),min(topY,maxOffset));
          revealCaret=false;
        }
        const int from=1+int(rangeStart()),to=1+int(rangeEnd());
        const auto fill=skin.selected(0xFFDF9F);
        int y=viewport.top-offset%line;
        for(int i=offset/line;i<int(ends.size())&&y<viewport.bottom;++i,y+=line){
          int start=i?ends[i-1]:0,end=draft?lineEnd(i):ends[i];
          if(cached)while(end>start&&(value[end-1]==L'\n'||value[end-1]==L'\r'))--end;
          RECT slice={viewport.left,y,viewport.right,y+line};
          if(editable&&from<to&&from<ends[i]&&to>start){
            int left=viewport.left+lineX(i,max(from,start));
            int right=viewport.left+lineX(i,min(to,end));
            if(to>end&&ends[i]>end)right+=px(6); // selected line break
            RECT highlight={left,y,right,y+line};
            SetDCBrushColor(dc,RGB(fill>>16,fill>>8,fill));
            FillRect(dc,&highlight,static_cast<HBRUSH>(GetStockObject(DC_BRUSH)));
          }
          if(end>start)DrawTextW(dc,value.data()+start,end-start,&slice,DT_SINGLELINE|DT_VCENTER|DT_NOPREFIX);
          if(i==current)paintCaret(viewport.left+lineX(i,1+int(caret())),y);
        }
        SelectObject(dc,old);DeleteObject(face);
      }else{
        wstring value;
        if(ready)value=answer;
        else if(nested())value=replacing?L"说明怎样修改选中的文字，例如“再简短一点”":L"输入子指令，选好结果后填回上层";
        else if(rejected)value=L"你更想要什么样的？补充一句，我换个方向找。";
        else if(previous.asking)value=previous.answer;
        else if(waiting&&terminalControls())value=L"正在处理终端指令…";
        else if(!pictures.empty())value=L"说说要看什么，或直接生成图片描述";
        else if(following())value=L"接着上一条问，例如“再简短一点”";
        else value=L"输入要求，或按 "+shortcuts.label(Shortcut::Command)+L" 插入子指令";
        auto face=font(16,400);auto old=SelectObject(dc,face);
        SetTextColor(dc,empty?skin.label(RGB(155,124,96)):ink);
        RECT content=viewport;
        if(editable){
          content.left+=px(4);
          if(revealCaret||enteringDraft)offset=0;
          revealCaret=false;
        }
        DrawTextW(dc,value.c_str(),-1,&content,layout|DT_CALCRECT);
        maxOffset=max(0,int(content.bottom-content.top)-span);
        if(offset<0)offset=maxOffset;
        offset=min(offset,maxOffset);
        step=max(px(22),span-px(26));
        content.right=viewport.right;OffsetRect(&content,0,-offset);
        DrawTextW(dc,value.c_str(),-1,&content,layout);
        if(editable)paintCaret(viewport.left,content.top);
        SelectObject(dc,old);DeleteObject(face);
      }
      RestoreDC(dc,saved);
      if(maxOffset){
        int thumb=max(px(14),MulDiv(span,span,maxOffset+span));
        int y=int(viewport.top)+MulDiv(span-thumb,offset,maxOffset);
        canvas.panel({px(width-21),y,px(width-17),y+thumb},px(2),skin.border(0xCD9B6B));
      }
    }else offset=maxOffset=step=0;
    copyBox=back=action={};
    auto key=[&](Shortcut id){return shortcuts.label(id);};
    auto esc=key(Shortcut::Cancel),generate=key(Shortcut::Generate),enter=key(Shortcut::DraftEnter);
    auto sticker=waiting?StickerCard::Intent::None:stickerIntent(body);
    wstring hint=key(Shortcut::Confirm)+L"选字   ";
    hint+=key(Shortcut::Complete)+L" 文字补全   ";
    hint+=key(Shortcut::Paste)+L" 粘贴";
    if(ready){
      hint=esc+L" 取消";
      if(maxOffset)hint=key(Shortcut::Up)+L" "+key(Shortcut::Down)+L" 滚动   "+hint;
      if(nested())hint=esc+L" 取消并返回上层";
      else if(picks.managed())hint=L"仅填入启动命令，不自动执行";
      else if(!turn.empty())hint=dialogue;
      if(!picks.rows.empty()){
        auto slots=shortcuts.picks(unsigned(slotsShown));
        if(slots==L"自定义键")slots=key(Shortcut(unsigned(Shortcut::Pick1)+picks.slot()));
        if(nested())hint=slots+L" 选择   "+esc+L" 返回上层";
        else if(typing)hint=floating?L"回原窗口继续输入":width<375?L"可打字":width<445?L"可继续打字":
                           clickToFill()?L"可继续点选，也可直接打字":L"鼠标操作 · 原窗口可打字";
        else if(picks.effects)hint=floating?slots+L" 预览":slots+L" 预览 · "+enter+L" 填入";
        else if(picks.managed())hint=slots+L" 选择 · 仅填启动命令";
        else if(clickToFill()&&addressTarget())hint=width<430?L"点选仅填入":L"单击填入，不自动打开";
        else if(clickToFill())hint=L"单击填入 · "+slots+L" 预览";
        else hint=picks.scripts?slots+L" 选择 · 仅填入，不执行":slots+L" 选择   "+key(Shortcut::Up)+L" "+key(Shortcut::Down)+L" 切换";
      }
    }else if(nested()){
      if(waiting)hint=L"正在生成子指令结果…";
      else{
        if(replacing)hint=L"附上层选区";
        else if(hasParentText&&!navigation&&field!=L'u')hint=L"附上层光标附近文字";
        else hint=attach?L"本层文字":L"仅本层文字";
        if(attach)hint+=L"和整窗截图";
      }
      hint+=L"   "+esc+L" 取消并返回上层";
    }else if(waiting){
      hint=field==L'u'?L"正在查找并核对网址…":terminalControls()?modelLabel+L" 正在处理终端指令…":
        attach?modelLabel+L" 正在结合窗口截图处理…":modelLabel+L" 正在处理指令…";
    }else{
      if(attach)hint=codex?L"生成时发送完整窗口截图和应用名   "+esc+L" 取消":L"生成时发送整窗截图 · 模型需支持识图";
      if(!body.empty()&&contextEnabled())hint=attach?L"发送整窗截图 · 按授权查项目和 Git":L"仅文字 · 按授权查项目和 Git   "+esc+L" 取消";
      if(field==L'u')hint=L"查找网址 · 点选填入，不自动打开";
      if(following())hint=(previous.asking?L"回答后按 "+generate:wstring(L"继续追问"))+(attach?L" · 附新截图   ":L" · 仅文字   ")+esc+L" 返回";
      if(following()&&rejected)hint=generate+(attach?L" 附新截图继续   ":L" 继续   ")+esc+L" 返回原选项";
      if(chatOnly)hint=attach?L"附整窗截图 · 仅聊天，不上屏":L"仅文字 · 仅聊天，不上屏";
      if(editContext&&!chatOnly&&!navigation)
        hint=attach?L"可附选区或光标前文字及整窗截图":L"可附选区或光标前文字";
    }
    int y=height-42;
    if(floating&&!failed()&&(!ready||dialogue.empty()||nested()))
      hint=waiting?L"后台生成中 · 可切换软件":!ready?L"草稿已保留 · 回原窗口继续":nested()?L"回原窗口后可填回上层":L"可拖动标题栏 · 回原窗口上屏";
    if(!nested()&&navigation&&!ready&&waiting)
      hint=previous.changingSites?L"正在换一批 · 已选 "+to_wstring(selection.size())+L" 个网址":L"地址栏 · 仅文字 · 正在查找并核对网址…";
    if(!waiting&&!floating&&previewMode()&&!terminalReady()){
      RECT button={px(width-122),px(y),px(width-12),px(y+33)};
      if(!terminalReading)action=button;
      canvas.panel(button,px(9),terminalReading?(skin.dark()?skin.soft(0):0xEBEDEC):skin.selected(0xFFE1A4));
      text(terminalReading?L"读取中…":terminalError.empty()?L"预览文本":L"重新预览",width-122,y,width-12,33,14,
           terminalReading?(skin.dark()?muted:RGB(94,99,101)):skin.ink(accent),600,true);
    }else if(!waiting){
      action={px(width-122),px(y),px(width-12),px(y+33)};
      canvas.panel(action,px(9),skin.selected(0xFFE1A4),skin.highlight(0xFFD18C));
      auto binding=ready?enter:generate;
      auto verb=sticker==StickerCard::Intent::Context?L"推荐表情":sticker==StickerCard::Intent::Find?L"搜表情":
        sticker==StickerCard::Intent::Saved?L"看收藏":
        nested()&&ready?L"填回上层":asking?L"回答":picks.managed()?L"填入":copyAddressAnswer()?L"复制":ready?L"上屏":chatOnly?L"发到聊天":previous.asking?L"继续":following()?L"追问":L"生成";
      text(floating?L"回原窗口":(typing||binding.size()>(nested()&&ready?3u:5u)?wstring():binding+L"  ")+verb,width-122,y,width-12,33,14,skin.ink(accent),600,true);
    }
    if((ready&&!floating)||waiting){
      int x=width-(waiting?94:212);
      back={px(x),px(y),px(x+82),px(y+33)};
      canvas.panel(back,px(9),skin.soft(0xF6E9D6));
      text(waiting?L"停止":L"修改指令",x,y,x+82,33,13,muted,500,true);
    }
    int left=width-(waiting?101:ready&&!floating?217:128);
    if((ready&&!copyAddressAnswer())||(floating&&!waiting&&!empty)){
      copyBox={px(left-63),px(y),px(left),px(y+33)};
      canvas.panel(copyBox,px(9),skin.soft(0xF6E9D6));
      text(picks.effects?L"复制脚本":picks.managed()?L"复制命令":L"复制",left-63,y,left,33,13,accent,600,true);
      left-=70;
    }
    int start=15;
    if(acceptsPictures()&&!waiting&&pictures.items.size()<DraftPictures::limit){
      addPicture={px(12),px(y),px(82),px(y+33)};
      canvas.panel(addPicture,px(9),skin.soft(0xF6E9D6));
      text(L"＋ 图片",12,y,82,33,13,accent,600,true);
      start=90;
    }
    const auto query=waiting?wstring{}:projectStatus();
    if(failed()&&!waiting){
      text(!notice.empty()?notice:floating?L"回原窗口后可重试":ready?L"已保留原结果":L"可修改指令后重试",start,y,left,33,12,muted);
    }else if(!query.empty()){
      // Reuse the two-line progress area. Keep the shortcuts, pin guidance
      // and transient notices independent of the query result on every page.
      auto color=query==L"已查项目"?green:query==L"项目查询失败"?skin.errorText(RGB(155,53,31)):muted;
      text(query,start,y-1,left,18,left-start<80?11:12,color,600);
      if(hint==dialogue)hint=dialogue.substr(query.size()+3);
      if(!notice.empty())hint=notice;
      else if(effort.running)hint=effort.status()+L" · 补充中";
      text(hint,start,y+17,left,16,11,notice.empty()?muted:accent,500);
    }else if(sticker!=StickerCard::Intent::None&&!floating){
      if(sticker==StickerCard::Intent::Context&&notice.empty()&&stickerScreenEnabled()){
        stickerScreenPrompt=body;
        text(stickerNotice(sticker,true),start,y-1,left,18,12,accent,600);
        text(hasVisionStage()?visionNotice():L"由当前模型选词",start,y+17,left,16,11,muted,500);
      }else text(!notice.empty()?notice:stickerNotice(sticker,false),start,y,left,33,12,accent,600);
    }else if(waiting&&!effort.running&&!effort.progress.empty()){
      text(effort.progress,start,y,left,33,12,accent,600);
    }else if(hasVisionStage()&&((attach&&!previewMode())||(!pictures.empty()&&(!previewMode()||terminalReady()||waiting)))&&
             !ready&&!floating&&notice.empty()){
      wstring scope=!pictures.empty()?waiting?L"正在处理所附图片":terminalReady()?L"发送预览文本和所附图片":
        to_wstring(pictures.items.size())+L" 张图片 · 不截窗口":
        waiting?L"正在处理整窗截图":nested()&&replacing?L"附上层选区和整窗截图":
        nested()&&hasParentText?L"附上层前后文和整窗截图":terminalControls()&&terminalMode==0?L"按需读终端 · 可附整窗截图":
        editContext&&!chatOnly&&!terminalControls()?L"可附前文或选区及整窗截图":L"提交时发送整窗截图";
      text(scope,start,y-1,left,18,12,accent,600);
      text(visionNotice(),start,y+17,left,16,11,muted,500);
    }else if(waiting&&effort.running&&!effort.progress.empty()){
      // Keep the stop button fixed, even on the compact 375-DIP card.
      text(effort.progress,15,y-1,left,18,12,accent,600);
      text(effort.status(),15,y+17,left,16,11,muted,500);
    }else if(effort.running){
      auto timing=effort.status();
      if(waiting)timing+=L"    "+(notice.empty()?hint:notice);
      else timing+=L" · 补充中";
      text(timing,15,y,left,33,12,accent,600);
    }else{
      if(acceptsPictures()&&!waiting){
        if(!pictures.empty()&&!floating)
          hint=to_wstring(pictures.items.size())+(attach?L" 张图片和整窗截图 · 生成时发送":L" 张图片 · 不截窗口 · 生成时发送");
        else if(empty&&!following()&&!floating&&!chatOnly)
          hint=key(Shortcut::Paste)+(attach?L" 粘图或拖入 · 当前附整窗截图":L" 粘图或拖入 · 当前不截图");
      }
      if(terminalControls()&&!waiting&&!floating){
        if(terminalMode==1){
          if(terminalReading)hint=L"本机预览 · 不截窗口";
          else if(!terminalError.empty())hint=L"可在设置中改为不读取";
          else if(!terminalReady())hint=L"先预览，再发送 · 最多 100 行";
          else hint=pictures.empty()?L"生成时发送预览文本":L"生成时发送预览文本和图片";
        }else if(!pictures.empty())hint=L"仅附所选图片";
        else if(terminalMode==2)hint=attach?L"将附整窗截图":L"仅文字";
        else hint=attach?L"按需读终端 · 可能附整窗截图":L"按需读终端 · 不截窗口";
      }
      if(directInput&&!waiting&&!ready&&!floating&&!terminalControls()&&!attach&&pictures.empty()&&!editContext)
        hint=L"英文直输 · "+key(Shortcut::Language)+L" 切换拼音";
      if(!configured()&&!waiting&&!ready&&!floating)
        hint=apiConfigured?connectionNotice():L"请在设置中连接所选模型";
      else if(!codex&&!hasVisionStage()&&!pictures.empty()&&!waiting&&!ready&&!floating&&!terminalControls())
        hint=to_wstring(pictures.items.size())+L" 张图片 · 模型需支持识图";
      text(notice.empty()?hint:notice,start,y,left,33,12,notice.empty()?muted:accent);
    }
  }
};
