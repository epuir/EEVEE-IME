#include "Identity.h"
// This GUID is declared by InputScope.h and is not exported by uuid.lib.
EXTERN_C const GUID GUID_PROP_INPUTSCOPE={0x1713dd5a,0x68e7,0x4a5b,{0x9a,0xf6,0x59,0x2a,0x59,0x5c,0x77,0x8d}};

// Edit sessions operate only on the context supplied by TSF. No clipboard or simulated keys.
class Session final:public ITfEditSession {
  LONG refs=1;
public:
  ComPtr<ITfContext> ctx;
  wstring payload,prefix;
  bool readPrefix=false;
  RECT caret={};
  bool blocked=false,hasRect=false;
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
    if(SUCCEEDED(ctx->GetSelection(ec,TF_DEFAULT_SELECTION,1,&sel,&fetched))&&fetched&&sel.range){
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
                if(s==IS_PASSWORD||s==IS_NUMERIC_PASSWORD||s==IS_PRIVATE||s==IS_NUMERIC_PIN)blocked=true;
              }
            }
            CoTaskMemFree(values);
          }
        }
        VariantClear(&v);
      }
      if(blocked)return E_ACCESSDENIED;
      if(payload.empty()){
        // Work on a clone. Never include a selection, anything following it,
        // or a preceding embedded object. Unsupported stores simply yield no prefix.
        if(readPrefix){
          ComPtr<ITfRange> before;
          TF_HALTCOND halt={nullptr,TF_ANCHOR_START,TF_HF_OBJECT};
          LONG moved=0;ULONG n=0;wchar_t buffer[144]={};
          if(SUCCEEDED(range->Clone(&before))&&before&&
             SUCCEEDED(before->Collapse(ec,TF_ANCHOR_START))&&
             SUCCEEDED(before->ShiftStart(ec,-144,&moved,&halt))&&moved<0&&
             SUCCEEDED(before->GetText(ec,0,buffer,144,&n))&&n<=144){
            prefix.assign(buffer,n);
            SecureZeroMemory(buffer,sizeof(buffer));
            for(auto& ch:prefix)if(ch<32||ch==0xfffc)ch=L' ';
            if(!prefix.empty()&&IS_LOW_SURROGATE(prefix.front()))prefix.erase(0,1);
          }
        }
        ComPtr<ITfContextView> view;BOOL clipped=FALSE;
        if(SUCCEEDED(ctx->GetActiveView(&view))&&view&&SUCCEEDED(view->GetTextExt(ec,range.Get(),&caret,&clipped))&&caret.bottom>caret.top)hasRect=true;
      }
    }
    if(payload.empty())return S_OK;
    ComPtr<ITfInsertAtSelection> insert;HRESULT hr=ctx.As(&insert);if(FAILED(hr))return hr;
    ComPtr<ITfRange> r;
    hr=insert->InsertTextAtSelection(ec,0,payload.c_str(),LONG(payload.size()),&r);
    if(SUCCEEDED(hr)&&r){
      r->Collapse(ec,TF_ANCHOR_END);
      TF_SELECTION pos={r.Get(),{TF_AE_NONE,FALSE}};ctx->SetSelection(ec,1,&pos);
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
struct WordEntry{const wchar_t* key;const wchar_t* words[3];};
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
public:
  ~Channel(){close();}
  bool connected()const{return h!=INVALID_HANDLE_VALUE;}
  void close(){if(connected())CloseHandle(h);h=INVALID_HANDLE_VALUE;}
  bool connect(const wstring& request){
    close();
    h=CreateFileW(endpoint().c_str(),GENERIC_READ|GENERIC_WRITE,0,nullptr,OPEN_EXISTING,
      SECURITY_SQOS_PRESENT|SECURITY_IDENTIFICATION,nullptr);
    if(!connected())return false;
    ULONG pid=0;
    if(!GetNamedPipeServerProcessId(h,&pid)){close();return false;}
    HANDLE server=OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION,FALSE,pid);
    WCHAR path[MAX_PATH]={};DWORD n=MAX_PATH;
    bool trusted=server&&QueryFullProcessImageNameW(server,0,path,&n)&&!_wcsicmp(path,helperPath().c_str());
    if(server)CloseHandle(server);
    if(!trusted){close();return false;}
    DWORD wrote=0;DWORD size=DWORD(request.size()*sizeof(wchar_t));
    if(!WriteFile(h,request.c_str(),size,&wrote,nullptr)||wrote!=size){close();return false;}
    return true;
  }
  int poll(wstring& result){
    DWORD avail=0,got=0;WCHAR out[2048]={};
    if(!connected()||!PeekNamedPipe(h,nullptr,0,nullptr,&avail,nullptr))return -1;
    if(!avail)return 0;
    if(avail>sizeof(out)||avail%2||!ReadFile(h,out,avail,&got,nullptr)||got!=avail)return -1;
    result.assign(out,got/2);close();return 1;
  }
};

class Tip final:public ITfTextInputProcessorEx, public ITfKeyEventSink, public ITfThreadMgrEventSink{
  LONG refs=1;
  TfClientId client=TF_CLIENTID_NULL;
  ComPtr<ITfThreadMgr> manager;
  ComPtr<ITfContext> context;
  DWORD focusCookie=TF_INVALID_COOKIE;
  bool listening=false,full=false,latin=false,bypass=false,allowHelper=false;
  HWND popup=nullptr,foreground=nullptr,focusWindow=nullptr;
  RECT anchor={};
  wstring klass,code,note,query;
  wstring prefix,recent,source;
  DWORD epoch=0;
  ULONGLONG lastCommit=0,autoDue=0;
  ITfContext* lastContext=nullptr; // identity only, invalidated on focus/pop
  HWND lastWindow=nullptr,lastControl=nullptr;
  void forget(){
    recent.clear();prefix.clear();lastContext=nullptr;lastWindow=nullptr;lastControl=nullptr;lastCommit=0;
  }
  void checkScope(ITfContext* c){
    DWORD active=allowHelper?contextEpoch():0;
    if(!active||epoch!=active||(lastContext&&(c!=lastContext||lastWindow!=GetForegroundWindow()||
       lastControl!=GetFocus()||GetTickCount64()-lastCommit>120000)))forget();
    epoch=active;
  }
  vector<wstring> choices;
  int selected=0,scale=96;
  bool eaten[256]={};
  Channel channel;
  ULONGLONG since=0,lastLaunch=0,queueUntil=0,lastTry=0;
  int queued=-1;
  wchar_t queuedSuffix=0;
  int px(int x)const{return MulDiv(x,scale,96);}
  bool sameFocus()const{
    return foreground==GetForegroundWindow()&&(!focusWindow||focusWindow==GetFocus());
  }
  void stop(){
    if(popup)KillTimer(popup,1);
    channel.close();query.clear();queued=-1;queuedSuffix=0;autoDue=0;
  }
  void clear(){
    stop();choices.clear();code.clear();note.clear();source.clear();prefix.clear();context.Reset();selected=0;
    if(popup&&IsWindowVisible(popup)){ShowWindow(popup,SW_HIDE);NotifyWinEvent(EVENT_OBJECT_IME_HIDE,popup,OBJID_CLIENT,CHILDID_SELF);}
  }
  void destroy(){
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
    try{
      if(msg==WM_PAINT){obj->paint(w);return 0;}
      if(msg==WM_TIMER&&a==1){obj->tick();return 0;}
      if(msg==WM_MOUSEACTIVATE)return MA_NOACTIVATE;
      if(msg==WM_LBUTTONUP){
        int y=short(HIWORD(b))-obj->px(40);
        int i=y>=0?y/std::max(1,obj->px(34)):-1;
        if(i>=0&&i<int(obj->choices.size())&&obj->sameFocus())obj->commit(obj->choices[i]);
        return 0;
      }
      if(msg==WM_ERASEBKGND)return 1;
      if(msg==WM_DPICHANGED){obj->scale=HIWORD(a);obj->show();return 0;}
    }catch(...){obj->clear();return 0;}
    return DefWindowProcW(w,msg,a,b);
  }
  bool createPopup(){
    if(popup)return true;
    klass=L"EEVEE.Input."+to_wstring(reinterpret_cast<ULONG_PTR>(this));
    WNDCLASSW wc={};wc.lpfnWndProc=proc;wc.hInstance=instance;wc.lpszClassName=klass.c_str();wc.hCursor=LoadCursorW(nullptr,IDC_ARROW);
    if(!RegisterClassW(&wc)&&GetLastError()!=ERROR_CLASS_ALREADY_EXISTS)return false;
    popup=CreateWindowExW(WS_EX_NOACTIVATE|WS_EX_TOPMOST|WS_EX_TOOLWINDOW,klass.c_str(),label,WS_POPUP,0,0,0,0,nullptr,nullptr,instance,this);
    return popup!=nullptr;
  }
  void paint(HWND w){
    PAINTSTRUCT ps;auto dc=BeginPaint(w,&ps);RECT r;GetClientRect(w,&r);
    auto mem=CreateCompatibleDC(dc);auto bmp=CreateCompatibleBitmap(dc,r.right,r.bottom);auto oldBmp=SelectObject(mem,bmp);
    auto fill=[&](RECT box,COLORREF col){HBRUSH brush=CreateSolidBrush(col);FillRect(mem,&box,brush);DeleteObject(brush);};
    fill(r,RGB(181,197,230));RECT in=r;InflateRect(&in,-1,-1);fill(in,RGB(255,255,255));
    SetBkMode(mem,TRANSPARENT);
    auto text=[&](const wstring& s,int left,int top,int right,int height,int size,COLORREF color,int weight=400){
      auto f=CreateFontW(-px(size),0,0,0,weight,0,0,0,DEFAULT_CHARSET,0,0,CLEARTYPE_QUALITY,0,L"Microsoft YaHei UI");
      auto old=SelectObject(mem,f);SetTextColor(mem,color);
      RECT b={px(left),px(top),px(right),px(top+height)};
      DrawTextW(mem,s.c_str(),-1,&b,DT_SINGLELINE|DT_VCENTER|DT_END_ELLIPSIS|DT_NOPREFIX);
      SelectObject(mem,old);DeleteObject(f);
    };
    int width=MulDiv(r.right,96,scale);
    text(code.size()>30?L"…"+code.substr(code.size()-30):code,15,0,width-107,40,17,RGB(34,66,178),600);
    text(full?L"EEVEE  全拼":L"EEVEE  简拼",width-99,0,width-6,40,12,RGB(83,105,158));
    int y=40;
    for(int i=0;i<int(choices.size());i++,y+=34){
      if(i==selected)fill({px(6),px(y),r.right-px(6),px(y+34)},RGB(230,238,255));
      text(to_wstring(i+1),16,y,39,34,13,RGB(64,93,182));
      text(choices[i],41,y,width-13,34,16,i==selected?RGB(24,59,162):RGB(36,46,66),i==selected?600:400);
    }
    auto footer=source.empty()?L"空格上屏   Tab 切换拼音   Ctrl+G 补全   Ctrl+T 翻译":source+L"    Ctrl+G 补全   Ctrl+T 翻译";
    text(note.empty()?footer:note,14,y,width-8,31,12,RGB(81,99,133));
    BitBlt(dc,0,0,r.right,r.bottom,mem,0,0,SRCCOPY);
    SelectObject(mem,oldBmp);DeleteObject(bmp);DeleteDC(mem);EndPaint(w,&ps);
  }
  void show(){
    if(!popup||code.empty())return;
    bool visible=IsWindowVisible(popup)!=0;
    MONITORINFO info={sizeof(info)};GetMonitorInfoW(MonitorFromRect(&anchor,MONITOR_DEFAULTTONEAREST),&info);
    RECT area=info.rcWork;int width=360;
    for(auto& s:choices)width=max(width,min(780,70+int(s.size())*16));
    int cw=min(px(width),int(area.right-area.left)),ch=px(71+int(choices.size())*34);
    int x=max(int(area.left),min(int(anchor.left),int(area.right)-cw));
    int y=anchor.bottom+px(5);
    if(y+ch>area.bottom)y=max(int(area.top),int(anchor.top)-ch-px(4));
    SetWindowPos(popup,HWND_TOPMOST,x,y,cw,ch,SWP_NOACTIVATE|SWP_SHOWWINDOW);
    SetWindowRgn(popup,CreateRoundRectRgn(0,0,cw+1,ch+1,px(14),px(14)),TRUE);
    InvalidateRect(popup,nullptr,FALSE);
    NotifyWinEvent(visible?EVENT_OBJECT_IME_CHANGE:EVENT_OBJECT_IME_SHOW,popup,OBJID_CLIENT,CHILDID_SELF);
  }
  bool begin(ITfContext* c){
    foreground=GetForegroundWindow();focusWindow=GetFocus();
    if(!foreground||!c||disabled(c)){forget();return false;}
    checkScope(c);
    scale=GetDpiForWindow(focusWindow?focusWindow:foreground);if(!scale)scale=96;
    ComPtr<Session> s;s.Attach(new Session(c,L""));
    s->readPrefix=epoch!=0;
    HRESULT result=E_FAIL;
    auto hr=c->RequestEditSession(client,s.Get(),TF_ES_READ|TF_ES_SYNC,&result);
    if(FAILED(hr)||FAILED(result)||s->blocked){forget();return false;}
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
    context=c;
    return true;
  }
  bool commit(wstring text){
    if(!context||text.empty()||!sameFocus()||disabled(context.Get())){clear();return false;}
    auto ctx=context;
    stop();
    ComPtr<Session> s;s.Attach(new Session(ctx.Get(),text));
    HRESULT result=E_FAIL;
    HRESULT hr=ctx->RequestEditSession(client,s.Get(),TF_ES_SYNC|TF_ES_READWRITE,&result);
    if(SUCCEEDED(hr)&&SUCCEEDED(result)){
      if(context==ctx&&sameFocus()&&epoch&&epoch==contextEpoch()){
        recent+=text;
        if(recent.size()>120)recent.erase(0,recent.size()-120);
        if(!recent.empty()&&IS_LOW_SURROGATE(recent.front()))recent.erase(0,1);
        lastContext=ctx.Get();lastWindow=foreground;lastControl=focusWindow;lastCommit=GetTickCount64();
      }else forget();
      clear();return true;
    }
    if(s->blocked){clear();return false;}
    note=L"当前文本框未接受输入，请重试或按 Esc 取消";show();SetTimer(popup,1,180,nullptr);return false;
  }
  void tick(){
    if(code.empty())return;
    if(!sameFocus()||disabled(context.Get())){forget();clear();return;}
    auto now=GetTickCount64();
    if(query.empty()){
      if(autoDue&&now>=autoDue){autoDue=0;request(L'a');}
      return;
    }
    bool fast=towlower(query[0])==L'q';
    bool automatic=towlower(query[0])==L'a';
    if(queued>=0&&now>=queueUntil){
      queued=-1;note=L"还在生成候选，请稍后按空格确认";show();
    }
    if(now-since>(fast?4200:56000)){
      stop();note=L"服务未就绪，回车保留原文，Esc 取消";show();SetTimer(popup,1,180,nullptr);return;
    }
    if(!channel.connected()){
      if(now-lastTry<45)return;
      lastTry=now;
      if(!channel.connect(query)){
        if(now-since>=100&&(now-lastLaunch>5000||lastLaunch==0)){lastLaunch=now;startHelper();}
        return;
      }
    }
    wstring response;int status=channel.poll(response);
    if(!status)return;
    int choose=queued;auto suffix=queuedSuffix;stop();
    if(status<0||response.size()<3)note=automatic?L"":L"未能生成候选，请重新输入";
    else if(response[0]==L'!')note=response.substr(2);
    else{
      auto split=response.find(L'\t',2);
      if(split==wstring::npos||split>65){note=L"候选服务版本不匹配";show();return;}
      source=response.substr(2,split-2);
      vector<wstring> result;
      for(size_t start=split+1;start<response.size()&&result.size()<3;){
        auto end=response.find(L'\t',start);auto s=response.substr(start,end-start);
        if(!s.empty()&&s.size()<=260&&none_of(s.begin(),s.end(),[](wchar_t u){return u<32;}))result.push_back(move(s));
        if(end==wstring::npos)break;start=end+1;
      }
      if(!result.empty()){
        choices=move(result);selected=0;note.clear();
        if(fast&&response[0]==L'*')autoDue=GetTickCount64()+380;
        if(choose>=0&&choose<int(choices.size())){
          auto value=choices[choose];if(suffix)value+=suffix;commit(move(value));return;
        }
      }else note=L"暂无候选，回车保留原文";
    }
    show();SetTimer(popup,1,autoDue?45:140,nullptr);
  }
  void request(wchar_t op){
    stop();
    bool basic=op==L'q';
    if(basic){selected=0;choices=quick(code);source.clear();}
    if(!allowHelper){note=L"当前应用仅支持内置词库";show();SetTimer(popup,1,150,nullptr);return;}
    checkScope(context.Get());
    query=wstring(1,full?towupper(op):op)+L"\t"+code+L"\t";
    if(op==L't'&&!choices.empty())query+=choices[selected];
    query+=op==L't'?L"\t\t":L"\t"+prefix+L"\t"+recent;
    since=GetTickCount64();lastTry=0;
    note=basic?(choices.empty()?L"正在拼写…":L""):op==L'g'?L"正在补全整句…   Esc 取消":
         op==L'a'?L"本机千问正在补全…    空格可直接选词":L"本机千问正在翻译…   Esc 取消";
    show();SetTimer(popup,1,18,nullptr);tick();
  }
  bool wants(ITfContext* c,WPARAM k){
    if(!c||bypass||k>=256||held(VK_MENU)||held(VK_LWIN)||held(VK_RWIN))return false;
    if(held(VK_CONTROL))return !code.empty()&&(k=='G'||k=='T');
    if(held(VK_SHIFT))return k==VK_SPACE;
    if(latin)return false;
    if(k>='A'&&k<='Z')return true;
    if(code.empty())return false;
    if((k>='1'&&k<='3')||k==VK_ESCAPE||k==VK_SPACE||k==VK_RETURN||k==VK_BACK||k==VK_TAB||
       k==VK_UP||k==VK_DOWN||k==VK_LEFT||k==VK_RIGHT||(full&&k==VK_OEM_7))return true;
    return k==VK_OEM_COMMA||k==VK_OEM_PERIOD;
  }
  bool key(ITfContext* c,WPARAM k,LPARAM param){
    if(context&&(context.Get()!=c||!sameFocus()))clear();
    if(!wants(c,k)){
      if(!code.empty()&&k!=VK_SHIFT&&k!=VK_CONTROL&&k!=VK_LCONTROL&&k!=VK_RCONTROL&&k!=VK_LSHIFT&&k!=VK_RSHIFT)clear();
      return false;
    }
    if(disabled(c)){forget();clear();return false;}
    if(held(VK_SHIFT)&&k==VK_SPACE){if(!(param&(1LL<<30))){clear();latin=!latin;}return true;}
    if(k==VK_ESCAPE){clear();return true;}
    if(held(VK_CONTROL)){
      if(!(param&(1LL<<30)))request(k=='G'?L'g':L't');
      return true;
    }
    if(k==VK_BACK){
      if(!code.empty())code.pop_back();
      if(code.empty())clear();else request(L'q');return true;
    }
    if(k==VK_TAB){full=!full;request(L'q');return true;}
    if(k==VK_RETURN){commit(code);return true;}
    if(k==VK_UP||k==VK_LEFT||k==VK_DOWN||k==VK_RIGHT){
      if(!choices.empty()){
        stop();note.clear();int n=int(choices.size());
        selected=(selected+n+((k==VK_UP||k==VK_LEFT)?-1:1))%n;show();SetTimer(popup,1,140,nullptr);
      }
      return true;
    }
    if(k==VK_SPACE||(k>='1'&&k<='3')||k==VK_OEM_PERIOD||k==VK_OEM_COMMA){
      int i=(k>='1'&&k<='3')?int(k-'1'):selected;
      if(!query.empty()&&towlower(query[0])!=L'a'&&
         (i>=int(choices.size())||towlower(query[0])!=L'q'||!prefix.empty()||!recent.empty())){
        queuedSuffix=k==VK_OEM_PERIOD?L'。':k==VK_OEM_COMMA?L'，':0;
        queued=i;queueUntil=GetTickCount64()+800;note=L"正在等待候选…";show();return true;
      }
      if(i<int(choices.size())){
        wstring s=choices[i];if(k==VK_OEM_PERIOD)s+=L"。";if(k==VK_OEM_COMMA)s+=L"，";
        commit(move(s));
      }else{note=L"没有这个候选，回车保留原文";show();}
      return true;
    }
    if(!context&&!begin(c))return false;
    if(code.size()>=76){note=L"请先确认这段文字";show();return true;}
    code+=k==VK_OEM_7?L'\'':wchar_t(L'a'+(k-'A'));request(L'q');return true;
  }
public:
  Tip(){InterlockedIncrement(&objects);}
  ~Tip(){destroy();InterlockedDecrement(&objects);}
  HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id,void** p) override{
    if(!p)return E_POINTER;*p=nullptr;
    if(id==IID_IUnknown||id==__uuidof(ITfTextInputProcessor)||id==__uuidof(ITfTextInputProcessorEx))*p=static_cast<ITfTextInputProcessorEx*>(this);
    else if(id==__uuidof(ITfKeyEventSink))*p=static_cast<ITfKeyEventSink*>(this);
    else if(id==__uuidof(ITfThreadMgrEventSink))*p=static_cast<ITfThreadMgrEventSink*>(this);
    else return E_NOINTERFACE;
    AddRef();return S_OK;
  }
  ULONG STDMETHODCALLTYPE AddRef() override{return InterlockedIncrement(&refs);}
  ULONG STDMETHODCALLTYPE Release() override{LONG n=InterlockedDecrement(&refs);if(!n)delete this;return n;}
  HRESULT STDMETHODCALLTYPE Activate(ITfThreadMgr* m,TfClientId id) override{return ActivateEx(m,id,0);}
  HRESULT STDMETHODCALLTYPE ActivateEx(ITfThreadMgr* m,TfClientId id,DWORD flags) override{
    if(!m||manager)return E_INVALIDARG;
    try{
      manager=m;client=id;
      bypass=(flags&(TF_TMAE_SECUREMODE|TF_TMAE_UIELEMENTENABLEDONLY))!=0||!_wcsicmp(modulePath(nullptr).c_str(),helperPath().c_str());
      allowHelper=!bypass&&!privileged();
      ComPtr<ITfKeystrokeMgr> keys;
      HRESULT hr=m->QueryInterface(IID_PPV_ARGS(&keys));
      if(SUCCEEDED(hr))hr=keys->AdviseKeyEventSink(id,this,TRUE);
      if(FAILED(hr)){manager.Reset();return hr;}
      listening=true;
      ComPtr<ITfSource> source;
      if(SUCCEEDED(manager.As(&source)))source->AdviseSink(__uuidof(ITfThreadMgrEventSink),static_cast<ITfThreadMgrEventSink*>(this),&focusCookie);
      return S_OK;
    }catch(...){Deactivate();return E_FAIL;}
  }
  HRESULT STDMETHODCALLTYPE Deactivate() override{
    destroy();
    if(manager){
      ComPtr<ITfSource> src;
      if(focusCookie!=TF_INVALID_COOKIE&&SUCCEEDED(manager.As(&src)))src->UnadviseSink(focusCookie);
      ComPtr<ITfKeystrokeMgr> keys;
      if(listening&&SUCCEEDED(manager.As(&keys)))keys->UnadviseKeyEventSink(client);
    }
    manager.Reset();client=TF_CLIENTID_NULL;focusCookie=TF_INVALID_COOKIE;listening=false;return S_OK;
  }
  HRESULT STDMETHODCALLTYPE OnTestKeyDown(ITfContext* c,WPARAM k,LPARAM,BOOL* eat) override{
    if(!eat)return E_POINTER;
    *eat=wants(c,k)&&!disabled(c);
    if(!*eat&&!code.empty()&&k!=VK_SHIFT&&k!=VK_CONTROL&&k!=VK_LCONTROL&&k!=VK_RCONTROL&&k!=VK_LSHIFT&&k!=VK_RSHIFT)clear();
    return S_OK;
  }
  HRESULT STDMETHODCALLTYPE OnKeyDown(ITfContext* c,WPARAM k,LPARAM l,BOOL* eat) override{
    if(!eat)return E_POINTER;
    *eat=FALSE;
    try{*eat=key(c,k,l);if(k<256)eaten[k]=*eat!=0;}catch(...){clear();}
    return S_OK;
  }
  HRESULT STDMETHODCALLTYPE OnTestKeyUp(ITfContext*,WPARAM k,LPARAM,BOOL* eat) override{
    if(!eat)return E_POINTER;*eat=k<256&&eaten[k];return S_OK;
  }
  HRESULT STDMETHODCALLTYPE OnKeyUp(ITfContext*,WPARAM k,LPARAM,BOOL* eat) override{
    if(!eat)return E_POINTER;*eat=k<256&&eaten[k];if(k<256)eaten[k]=false;return S_OK;
  }
  HRESULT STDMETHODCALLTYPE OnPreservedKey(ITfContext*,REFGUID,BOOL* eat) override{
    if(!eat)return E_POINTER;*eat=FALSE;return S_OK;
  }
  HRESULT STDMETHODCALLTYPE OnSetFocus(BOOL active) override{if(!active){forget();clear();}return S_OK;}
  HRESULT STDMETHODCALLTYPE OnSetFocus(ITfDocumentMgr*,ITfDocumentMgr*) override{forget();clear();return S_OK;}
  HRESULT STDMETHODCALLTYPE OnInitDocumentMgr(ITfDocumentMgr*) override{return S_OK;}
  HRESULT STDMETHODCALLTYPE OnUninitDocumentMgr(ITfDocumentMgr*) override{return S_OK;}
  HRESULT STDMETHODCALLTYPE OnPushContext(ITfContext*) override{forget();clear();return S_OK;}
  HRESULT STDMETHODCALLTYPE OnPopContext(ITfContext*) override{forget();clear();return S_OK;}
};
HRESULT createTip(REFIID id,void** out){
  if(!out)return E_POINTER;*out=nullptr;
  try{
    auto t=new Tip;
    auto hr=t->QueryInterface(id,out);t->Release();return hr;
  }catch(...){return E_OUTOFMEMORY;}
}
