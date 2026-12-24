#pragma once
#include "CommandChoices.h"
#include "BuddySpeech.h"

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

// Temporary composition only. All commits of individual words go here until
// the user explicitly accepts an answer or requests the literal brackets.
struct WritingDraft {
  static constexpr size_t limit=720;
  bool active=false,codex=false,canAttach=false,attach=false;
  wchar_t field=L'd'; // TSF purpose only, never the field value or URL
  wstring body,spelling,answer;
  // Opaque broker handles. Keep a single preview locally so an unfinished
  // follow-up can be abandoned without destroying the result on screen.
  wstring parent,turn,dialogue;
  bool asking=false,rejected=false,navigation=false;
  // An edit proposal is never an insertable answer. Keep the exact two
  // values separate from the ordinary composition and its shortcuts.
  bool editContext=false,editPending=false,editSelection=false,editFailed=false;
  wstring editOriginal,editReplacement;
  bool canReject()const{return !editPending&&codex&&!asking&&!turn.empty()&&!answer.empty();}
  CommandChoices picks;
  // The broker owns the offered URLs. A receipt only identifies the turn
  // and the exact selected row, even if more rows arrive later.
  wstring addressReceipt(const wstring& value)const{
    if(editPending||!active||!codex||!navigation||chatOnly||asking||answer!=value||
       (value.rfind(L"https://",0)!=0&&value.rfind(L"http://",0)!=0)||
       turn.size()!=32||turn.find_first_not_of(L"0123456789abcdef")!=wstring::npos)return {};
    int index=picks.rows.empty()?0:picks.current;
    if(index<0||index>=5||(!picks.rows.empty()&&(index>=int(picks.rows.size())||picks.rows[index].value!=value)))return {};
    return L"ic\t"+turn+L"\t"+to_wstring(index);
  }
  struct Previous {wstring body,spelling,answer,parent,dialogue;bool attach=false,asking=false;CommandChoices picks;bool rejected=false;} previous;
  RECT follow={},chatBox={},rejectBox={};
  bool chatOnly=false;
  bool following()const{return !previous.answer.empty();}
  int offset=0,maxOffset=0,step=0,pressed=0;
  RECT action={},back={},attachment={},closeBox={},copyBox={};
  bool floating=false,parked=false,moving=false,positioned=false,dragged=false;
  POINT position={},grab={};
  bool copy(HWND owner)const{
    // Only an explicit click on Copy may write to the clipboard.
    if(editPending)return false;
    wstring value=answer.empty()?body+spelling:answer;
    if(value.empty())return false;
    wstring normalized;
    for(auto c:value){if(c==L'\n')normalized+=L'\r';normalized+=c;}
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
    if(body.size()+s.size()>limit)return false;
    body+=s;offset=-1;return true;
  }
  void erase(){
    if(body.empty())return;
    bool pair=IS_LOW_SURROGATE(body.back());
    body.pop_back();
    if(pair&&!body.empty()&&IS_HIGH_SURROGATE(body.back()))body.pop_back();
    offset=-1;
  }
  int hit(LPARAM coords)const{
    POINT pt={short(LOWORD(coords)),short(HIWORD(coords))};
    if(editPending)return !editFailed&&PtInRect(&action,pt)?1:PtInRect(&back,pt)?2:PtInRect(&closeBox,pt)?4:0;
    if(canReject()&&PtInRect(&rejectBox,pt))return 8;
    int row=picks.rowAt(pt);
    if(row>=0)return 10+row;
    return PtInRect(&closeBox,pt)?4:PtInRect(&chatBox,pt)?7:PtInRect(&follow,pt)?6:PtInRect(&copyBox,pt)?5:PtInRect(&action,pt)?1:PtInRect(&back,pt)?2:PtInRect(&attachment,pt)?3:0;
  }
  void scroll(int amount){
    offset=max(0,min(maxOffset,offset+amount));
  }
  // Only invoked by an explicit Ctrl+V while the prompt editor is open.
  static wstring paste(HWND owner){
    if(!OpenClipboard(owner))return {};
    struct Close { ~Close(){CloseClipboard();} } close;
    auto handle=GetClipboardData(CF_UNICODETEXT);
    if(!handle)return {};
    size_t size=min(size_t(GlobalSize(handle)/sizeof(wchar_t)),limit+3);
    auto text=static_cast<const wchar_t*>(GlobalLock(handle));
    if(!text)return {};
    struct Unlock { HANDLE h;~Unlock(){GlobalUnlock(h);} } lock{handle};
    size_t n=0;while(n<size&&text[n])n++;
    if(!n||n>=size)return {};
    wstring s(text,n);
    for(auto& c:s)if(c<32)c=L' ';
    if(s.size()>=2&&s.front()==L'<'&&s.back()==L'>')s=s.substr(1,s.size()-2);
    return s;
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
  static vector<int> editLines(HDC dc,const wstring& value,int width){
    vector<int> ends;
    for(int pos=0,posEnd=int(value.size());pos<posEnd;){
      int fit=0;SIZE extent={};
      int count=min(posEnd-pos,128);
      if(!GetTextExtentExPointW(dc,value.data()+pos,count,max(1,width),&fit,nullptr,&extent))return {};
      int end=pos+max(1,fit);
      if(end<posEnd&&IS_HIGH_SURROGATE(value[end-1])&&IS_LOW_SURROGATE(value[end]))
        end+=end==pos+1?1:-1;
      ends.push_back(end);pos=end;
    }
    return ends;
  }
  // Reserve the same area for every selection. No focusable second
  // window, no resize under the pointer, and no extra hit target.
  static constexpr int introHeight=86, companionHeight=56;
  int height(HWND window,int width,int dpi,bool talk)const{
    if(editPending){
      auto dc=GetDC(window);if(!dc)return 362;
      auto face=CreateFontW(-MulDiv(16,dpi,96),0,0,0,400,0,0,0,DEFAULT_CHARSET,0,0,CLEARTYPE_QUALITY,0,L"Microsoft YaHei UI");
      auto old=SelectObject(dc,face);
      int span=width-MulDiv(112,dpi,96);
      int lines=int(editLines(dc,editOriginal,span).size()+editLines(dc,editReplacement,span).size());
      SelectObject(dc,old);DeleteObject(face);ReleaseDC(window,dc);
      return clamp(122+lines*25+(editReplacement.empty()?0:24),164,362);
    }
    int extra=(canReject()?36:0)+(talk&&!picks.described()?companionHeight:0);
    if(!picks.rows.empty())return extra+94+36*int(picks.rows.size())+(picks.scripts?146:picks.preview()?84:0)+(picks.described()?introHeight:0);
    if(answer.empty())return extra+(body.size()>38?216:154);
    auto dc=GetDC(window);if(!dc)return 362+extra;
    auto font=CreateFontW(-MulDiv(16,dpi,96),0,0,0,400,0,0,0,DEFAULT_CHARSET,0,0,CLEARTYPE_QUALITY,0,L"Microsoft YaHei UI");
    auto old=SelectObject(dc,font);
    RECT area={0,0,max(1,width-MulDiv(53,dpi,96)),0};
    DrawTextW(dc,answer.c_str(),-1,&area,layout|DT_CALCRECT);
    SelectObject(dc,old);DeleteObject(font);ReleaseDC(window,dc);
    return extra+min(362,max(164,120+MulDiv(area.bottom,96,dpi)));
  }

  template<class Text,class Font,class Px>
  void drawEdit(SkinBuffer& canvas,Text text,Font font,Px px,int width,int height,const wstring& notice){
    const bool removing=editReplacement.empty();
    const auto& skin=canvas.skin;
    const COLORREF ink=skin.ink(),muted=skin.label(RGB(123,82,54)),red=RGB(153,53,32),green=RGB(53,95,50);
    follow=chatBox=copyBox=attachment=rejectBox=action=back={};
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
    const auto after=editLines(dc,editReplacement,view.right-left);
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
        DrawTextW(dc,replacement?L"改为":removing?L"删除":L"原文",-1,&tag,DT_SINGLELINE|DT_VCENTER|DT_CENTER);
        SetTextColor(dc,ink);
        int start=0;
        for(int end:ends){
          RECT area={left,y,view.right,y+line};
          if(y<view.bottom&&y+line>view.top)
            DrawTextW(dc,value.data()+start,end-start,&area,DT_SINGLELINE|DT_VCENTER|DT_NOPREFIX);
          start=end;y+=line;
        }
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
      text(floating?L"回原窗口":removing?L"确认删除":L"确认替换",width-122,y,width-12,33,14,RGB(255,255,255),600,true);
    }
    int cancelAt=width-(IsRectEmpty(&action)?86:204);
    back={px(cancelAt),px(y),px(cancelAt+74),px(y+33)};
    canvas.panel(back,px(9),skin.soft(0xF6E9D6));
    text(L"取消",cancelAt,y,cancelAt+74,33,13,muted,500,true);
    auto hint=editFailed?L"原文已变化，请重新生成":!visible?L"无法显示完整预览，请取消":floating?L"请回原输入框确认":
              maxOffset?L"滚动查看全文 · 点击确认后修改":L"点击确认后才会修改原文";
    text(notice.empty()?wstring(hint):notice,15,y,cancelAt-6,33,12,notice.empty()&&visible&&!editFailed?muted:red);
  }

  // Draw the complete response with a clipped, scrollable text area, so that
  // line breaks are independent of the single-line candidate protocol.
  template<class Text,class Font,class Px>
  void draw(SkinBuffer& canvas,RECT rect,Text text,Font font,Px px,int width,int height,bool waiting,
            const wstring& notice,const BuddySpeech& voice,RECT& art,const ShortcutMap& shortcuts){
    HDC dc=canvas.dc;
    const bool ready=!answer.empty();
    const auto& skin=canvas.skin;
    const COLORREF ink=skin.ink(),muted=skin.label(RGB(123,82,54)),accent=skin.label(RGB(142,65,28)),green=RGB(64,98,49);
    canvas.panel(rect,0,skin.border());
    RECT inner=rect;InflateRect(&inner,-max(1,px(1)),-max(1,px(1)));
    canvas.panel(inner,px(12),skin.paper(),skin.wash());
    SetBkMode(dc,TRANSPARENT);
    if(editPending){art={};drawEdit(canvas,text,font,px,width,height,notice);return;}
    text(picks.scripts?L"JS 命令":!picks.rows.empty()?L"选择答案":ready?(asking?L"请补充":L"结果预览"):following()?(rejected?L"换个方向":previous.asking?L"回答问题":L"继续追问"):field==L'u'?L"获取网址":L"AI 指令",40,0,width-(canAttach?265:132),42,16,ink,700);
    follow=chatBox={};
    const bool offer=codex&&!navigation&&field!=L'u'&&!waiting&&width>=(canAttach?480:355)&&
                     (ready?(!turn.empty()&&dialogue.rfind(L"网址 · ",0)!=0):!floating);
    if(ready&&!waiting&&!asking&&!turn.empty()&&width>=(canAttach?464:340)){
      int x=offer?109:119,r=offer?153:191;
      follow={px(x),px(8),px(r),px(34)};
      canvas.panel(follow,px(9),skin.selected(0xFCE4BA));
      text(offer?L"追问":L"＋ 追问",x,8,r,26,13,accent,600,true);
    }
    if(offer){
      int x=ready?159:119,r=ready?215:193;
      chatBox={px(x),px(8),px(r),px(34)};
      canvas.panel(chatBox,px(9),chatOnly?skin.accent(0x9D471F):skin.soft(0xF6E9D6));
      text(ready?L"转聊天":chatOnly?L"✓ 聊天":L"聊天",x,8,r,26,13,chatOnly?RGB(255,255,255):accent,600,true);
    }
    closeBox={px(width-38),px(5),px(width-6),px(36)};
    text(L"×",width-38,4,width-6,32,22,muted,500,true,L"Segoe UI");
    attachment={};
    if(canAttach){
      RECT area={px(width-257),px(8),px(width-131),px(33)};
      bool editable=!navigation&&!waiting&&!ready&&!floating;
      if(editable)attachment=area;
      canvas.panel(area,px(9),attach?skin.selected(0xFCE4BA):skin.soft(0xF1EDE5));
      if(editable){
        canvas.panel({px(width-249),px(13),px(width-223),px(28)},px(8),attach?skin.accent(0xB75920):0x9B9289);
        int pos=width-(attach?236:247);
        canvas.panel({px(pos),px(15),px(pos+11),px(26)},px(6),0xFFFFFF);
      }
      text(attach?(ready?L"已附整窗截图":L"附整窗截图"):L"仅文字",
           width-(editable?219:257),8,width-131,25,12,attach?accent:muted,600,true);
    }
    canvas.panel({px(width-123),px(8),px(width-41),px(33)},px(9),0xEAF0DF);
    text(codex?L"Codex 云端":L"本机千问",width-123,8,width-41,25,12,green,600,true);
    int top=44,base=height-50;
    rejectBox={};
    if(canReject()){
      base-=36;
      if(!waiting&&!floating){
        int y=base+4;
        rejectBox={px(12),px(y),px(width-12),px(y+30)};
        canvas.panel(rejectBox,px(9),skin.soft(0xF7EDDF));
        canvas.panel({px(19),px(y+5),px(41),px(y+25)},px(6),skin.paper(0xFFF9F1));
        auto reject=shortcuts.label(Shortcut::Reject);
        text(reject.size()==1?reject:L"…",19,y+4,41,22,13,muted,600,true);
        text(L"都不是我想要的",51,y,width-122,30,14,ink,500);
        text(L"补充要求  ›",width-119,y,width-15,30,13,accent,600,true);
      }
    }
    for(int i=0;i<int(picks.rows.size());i++){
      auto& row=picks.rows[i];
      const bool chosen=picks.current==i;
      int y=top+i*36;
      row.hit={px(12),px(y),px(width-12),px(y+34)};
      canvas.panel(row.hit,px(9),chosen?skin.selected(0xFFDF9F):skin.wash(0xFFF6E7));
      canvas.panel({px(19),px(y+6),px(41),px(y+28)},px(7),chosen?skin.accent(0xA64B20):skin.soft(0xF5E5D2));
      text(to_wstring(i+1),19,y+6,41,22,13,chosen?RGB(255,255,255):accent,600,true);
      if(picks.scripts){
        text(row.label.empty()?L"命令 "+to_wstring(i+1):row.label,51,y,width-123,34,15,ink,chosen?600:400);
        text(L"JS · "+to_wstring(row.value.size())+L" 字符",width-118,y,width-18,34,12,muted,500,true);
        continue;
      }
      int x=51;
      if(!row.label.empty()){
        x=min(204,width/2);
        text(row.label,51,y,x-8,34,14,ink,600);
      }
      text(row.value,x,y,width-22,34,row.label.empty()?15:13,chosen?ink:muted,chosen?600:400);
    }
    if(!picks.rows.empty())top+=36*int(picks.rows.size())+4;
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
      text(to_wstring(picks.current+1)+L"  简介",95,y+6,154,22,13,accent,600,true);
      if(voice.enabled)text(voice.line,164,y+5,width-22,24,13,muted,400);
      auto face=font(14,400);auto old=SelectObject(dc,face);
      SetTextColor(dc,ink);
      const auto& description=!row.intro.empty()?row.intro:!row.label.empty()?row.label:picks.scripts?wstring(L"仅填入 Console，不会自动执行。"):row.value;
      RECT area={px(95),px(y+29),px(width-23),px(y+h-4)},measured=area;
      constexpr UINT flags=DT_WORDBREAK|DT_NOPREFIX|DT_EDITCONTROL;
      DrawTextW(dc,description.c_str(),-1,&measured,flags|DT_CALCRECT);
      area.top+=max(0L,(area.bottom-area.top-measured.bottom+measured.top)/2);
      DrawTextW(dc,description.c_str(),-1,&area,flags|DT_END_ELLIPSIS);
      SelectObject(dc,old);DeleteObject(face);
      top+=introHeight;
    }else if(!picks.described()&&voice.enabled&&base-top>=companionHeight-5+(picks.rows.empty()||picks.preview()?48:0)){
      base-=companionHeight;
      companion(15,base+6,46);
      int right=min(width-12,98+14*int(wcslen(voice.line)));
      bubble(72,base+12,right,34);
      text(voice.line,84,base+12,right-9,34,14,ink,400);
    }
    bool empty=body.empty()&&spelling.empty();
    if(picks.rows.empty()||picks.preview()){
      canvas.panel({px(12),px(top),px(width-12),px(base)},px(9),skin.border(0xF2E1CA));
      canvas.panel({px(13),px(top+1),px(width-13),px(base-1)},px(8),skin.paper(0xFFFEFB));
      RECT viewport={px(24),px(top+10),px(width-29),px(base-10)};
      int span=max(1,int(viewport.bottom-viewport.top));
      int saved=SaveDC(dc);
      IntersectClipRect(dc,viewport.left,viewport.top,viewport.right,viewport.bottom);
      if(picks.scripts){
        auto& row=picks.rows[picks.current];
        auto face=CreateFontW(-px(15),0,0,0,400,0,0,0,DEFAULT_CHARSET,0,0,CLEARTYPE_QUALITY,0,L"Consolas");
        auto old=SelectObject(dc,face);SetTextColor(dc,RGB(57,56,65));
        int line=px(20),wrap=viewport.right-viewport.left;
        if(row.ends.empty()||row.wrapWidth!=wrap||row.lineHeight!=line){
          row.ends=editLines(dc,row.value,wrap);
          row.wrapWidth=wrap;row.lineHeight=line;
        }
        // Code may be one unbroken token. Draw only visible hard-wrapped
        // slices. The inserted value has no display-only line separators.
        maxOffset=max(0,int(row.ends.size())*line-span);
        offset=clamp(offset,0,maxOffset);step=max(line,span-line);
        int y=viewport.top-offset%line;
        for(int i=offset/line;i<int(row.ends.size())&&y<viewport.bottom;++i,y+=line){
          int start=i?row.ends[i-1]:0;
          RECT slice={viewport.left,y,viewport.right,y+line};
          DrawTextW(dc,row.value.data()+start,row.ends[i]-start,&slice,DT_SINGLELINE|DT_VCENTER|DT_NOPREFIX);
        }
        SelectObject(dc,old);DeleteObject(face);
      }else{
        wstring value=ready?answer:empty?(rejected?L"你更想要什么样的？补充一句，我换个方向找。":previous.asking?previous.answer:following()?L"接着上一条问，例如“再简短一点”":L"输入要求，例如“生成一首诗歌”"):L"<"+body+spelling+(waiting?L">":floating?L"":L"│");
        auto face=font(16,400);auto old=SelectObject(dc,face);
        SetTextColor(dc,empty?skin.label(RGB(155,124,96)):ink);
        RECT content=viewport;
        DrawTextW(dc,value.c_str(),-1,&content,layout|DT_CALCRECT);
        maxOffset=max(0,int(content.bottom-content.top)-span);
        if(offset<0)offset=maxOffset;
        offset=min(offset,maxOffset);
        step=max(px(22),span-px(26));
        content.right=viewport.right;OffsetRect(&content,0,-offset);
        DrawTextW(dc,value.c_str(),-1,&content,layout);
        SelectObject(dc,old);DeleteObject(face);
      }
      RestoreDC(dc,saved);
      if(maxOffset){
        int thumb=max(px(14),int(span*span/(maxOffset+span)));
        int y=int(viewport.top)+(span-thumb)*offset/maxOffset;
        canvas.panel({px(width-21),y,px(width-17),y+thumb},px(2),skin.border(0xCD9B6B));
      }
    }else offset=maxOffset=step=0;
    copyBox=back=action={};
    auto key=[&](Shortcut id){return shortcuts.label(id);};
    auto esc=key(Shortcut::Cancel),generate=key(Shortcut::Generate),enter=key(Shortcut::DraftEnter);
    wstring hint=key(Shortcut::Confirm)+L"选字   "+(codex?key(Shortcut::Complete)+L" 文字补全   ":L"")+key(Shortcut::Paste)+L" 粘贴";
    if(ready){
      hint=esc+L" 取消";
      if(maxOffset)hint=key(Shortcut::Up)+L" "+key(Shortcut::Down)+L" 滚动   "+hint;
      if(!turn.empty())hint=dialogue;
      if(!picks.rows.empty()){
        auto slots=shortcuts.picks(unsigned(picks.rows.size()));
        if(slots==L"自定义键")slots=key(Shortcut(unsigned(Shortcut::Pick1)+picks.current));
        hint=picks.scripts?slots+L" 选择 · 仅填入，不执行":slots+L" 选择   "+key(Shortcut::Up)+L" "+key(Shortcut::Down)+L" 切换";
      }
    }else if(waiting){
      hint=field==L'u'?L"正在查找并核对网址…":attach?L"Codex 正在结合窗口截图处理…":codex?L"Codex 正在处理指令…":L"千问正在处理指令…";
    }else{
      if(attach)hint=L"生成时发送完整窗口截图和应用名   "+esc+L" 取消";
      if(codex&&!body.empty())hint=attach?L"发送整窗截图 · 固定任务可查项目和 Git":L"仅文字 · 固定任务可查项目和 Git   "+esc+L" 取消";
      if(field==L'u')hint=L"仅文字 · 查找网页，确认后填入";
      if(following())hint=(previous.asking?L"回答后按 "+generate:wstring(L"继续追问"))+(attach?L" · 附新截图   ":L" · 仅文字   ")+esc+L" 返回";
      if(following()&&rejected)hint=generate+(attach?L" 附新截图继续   ":L" 继续   ")+esc+L" 返回原选项";
    }
    if(!ready&&chatOnly&&!waiting)hint=attach?L"附整窗截图 · 仅聊天，不上屏":L"仅文字 · 仅聊天，不上屏";
    if(!ready&&!waiting&&codex&&editContext&&!chatOnly&&!navigation)
      hint=attach?L"可附选区或光标前文字及整窗截图":L"可附选区或光标前文字";
    int y=height-42;
    if(floating&&(!ready||dialogue.empty()))hint=waiting?L"后台生成中 · 可切换软件":ready?L"可拖动标题栏 · 回原窗口上屏":L"草稿已保留 · 回原窗口继续";
    if(navigation&&!ready&&waiting)hint=L"地址栏 · 仅文字 · 正在查找并核对网址…";
    if(!waiting){
      action={px(width-122),px(y),px(width-12),px(y+33)};
      canvas.panel(action,px(9),skin.selected(0xFFE1A4),skin.highlight(0xFFD18C));
      auto binding=ready?enter:generate;
      auto verb=asking?L"回答":ready?L"上屏":chatOnly?L"发到聊天":previous.asking?L"继续":following()?L"追问":L"生成";
      text(floating?L"回原窗口":(binding.size()>5?wstring():binding+L"  ")+verb,width-122,y,width-12,33,14,skin.ink(accent),600,true);
    }
    if((ready&&!floating)||waiting){
      int x=width-(waiting?94:212);
      back={px(x),px(y),px(x+82),px(y+33)};
      canvas.panel(back,px(9),skin.soft(0xF6E9D6));
      text(waiting?L"停止":L"修改指令",x,y,x+82,33,13,muted,500,true);
    }
    int left=width-(waiting?101:ready&&!floating?217:128);
    if(ready||(floating&&!waiting&&!empty)){
      copyBox={px(left-63),px(y),px(left),px(y+33)};
      canvas.panel(copyBox,px(9),skin.soft(0xF6E9D6));
      text(L"复制",left-63,y,left,33,13,accent,600,true);
      left-=70;
    }
    text(notice.empty()?hint:notice,15,y,left,33,12,
      notice.empty()?muted:accent);
  }
};
