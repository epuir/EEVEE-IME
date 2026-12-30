#pragma once
#include "Identity.h"
#include "LongReply.h"
#include <string_view>

// A preview or field replacement must be a single, well-formed line.
// Reject invisible direction changes and embedded objects at the wire boundary.
namespace WireText {
inline bool plain(wstring_view value){
  for(size_t i=0;i<value.size();++i){
    wchar_t c=value[i];
    if(c<32||(c>=0x7f&&c<=0x9f)||c==0xfffc||c==0x00ad||c==0x061c||c==0xfeff||
       (c>=0x200b&&c<=0x200f)||(c>=0x2028&&c<=0x202e)||(c>=0x2060&&c<=0x206f))return false;
    if(IS_HIGH_SURROGATE(c)){
      if(++i==value.size()||!IS_LOW_SURROGATE(value[i]))return false;
    }else if(IS_LOW_SURROGATE(c))return false;
  }
  return true;
}
}

// The Cocos client advertises a larger command-card reader. The broker
// independently checks the caller and identifies the actual Console field.
namespace ConsoleWire {
constexpr size_t commandLimit=32000,packetLimit=162000,pagedPacketLimit=1048576;
inline bool caller(const wstring& path){
  auto name=path.substr(path.find_last_of(L"\\/")+1);
  return !_wcsicmp(name.c_str(),L"CocosCreator.exe")||!_wcsicmp(name.c_str(),L"Cocos Creator.exe");
}
inline bool enabled(const wstring& message){
  return message.rfind(L"i~z\t",0)==0||message.rfind(L"i~y\t",0)==0||
         message.rfind(L"iz\t",0)==0||message.rfind(L"iy\t",0)==0;
}
}

namespace TerminalWire {
constexpr size_t commandLimit=32000,packetLimit=32768,taskPacketLimit=36864;
// V/W can display a longer script only when it is paired with a launcher.
// A bare command, including a legacy reply to V/W, must fit commandLimit.
constexpr size_t taskPreviewLimit=200000,previewPacketLimit=200768,extendedTaskPacketLimit=204096;
// Only compact previews need tickets. Larger batches use the local chooser.
constexpr size_t ticketBudget=64;
inline bool caller(const wstring& path){
  auto name=path.substr(path.find_last_of(L"\\/")+1);
  for(auto host:{L"cmd.exe",L"powershell.exe",L"pwsh.exe",L"WindowsTerminal.exe",
                 L"WindowsTerminalPreview.exe",L"OpenConsole.exe",L"conhost.exe"})
    if(!_wcsicmp(name.c_str(),host))return true;
  return false;
}
inline bool extended(const wstring& message){
  return message.rfind(L"i~V\t",0)==0||message.rfind(L"iV\t",0)==0||
         message.rfind(L"i~W\t",0)==0||message.rfind(L"iW\t",0)==0;
}
// F/G add ticket-bound effect choices to X/Y progress. All variants keep
// the original V/W edit rights. Never retry a command after dispatch.
inline wchar_t teamHeader(const wstring& request,DWORD broker){
  if(!extended(request)||request[1]!=L'~')return 0;
  auto supported=[&](const wchar_t* prefix){
    auto name=prefix+to_wstring(broker);
    HANDLE marker=OpenEventW(SYNCHRONIZE,FALSE,name.c_str());
    if(!marker)return false;
    CloseHandle(marker);return true;
  };
  if(supported(L"Local\\EEVEE.EffectChoices."))return request[2]==L'V'?L'F':L'G';
  if(supported(L"Local\\EEVEE.TeamProgress."))return request[2]==L'V'?L'X':L'Y';
  return 0;
}
inline bool managed(const wstring& message){
  return extended(message)||message.rfind(L"i~P\t",0)==0||message.rfind(L"iP\t",0)==0||
         message.rfind(L"i~U\t",0)==0||message.rfind(L"iU\t",0)==0;
}
inline bool editing(const wstring& message){
  return message.rfind(L"i~u\t",0)==0||message.rfind(L"iu\t",0)==0||
         message.rfind(L"i~U\t",0)==0||message.rfind(L"iU\t",0)==0||
         message.rfind(L"i~W\t",0)==0||message.rfind(L"iW\t",0)==0;
}
inline bool enabled(const wstring& message){
  return message.rfind(L"i~p\t",0)==0||message.rfind(L"ip\t",0)==0||editing(message)||managed(message);
}
// The extra space is only for one complete command, never for arbitrary
// text or for an unrequested replacement. The original, ID and status do
// not count against the command, but each has its own wire bound.
inline bool accepts(const wstring& frame,bool edit,bool extendedPreview=false){
  if(frame.rfind(L"~V\t",0)==0)return false;
  size_t start=0;
  if(frame.rfind(L"+\t",0)==0)start=2;
  else if(frame.rfind(L"+@\t",0)==0){
    if(frame.size()<=36||frame[35]!=L'\t'||
       !all_of(frame.begin()+3,frame.begin()+35,[](wchar_t c){return iswxdigit(c)!=0;}))return false;
    auto divider=frame.find(L'\t',36);
    if(divider<=36||divider>100)return false;
    start=divider+1;
  }else if(frame.rfind(L"!E\tR\t",0)==0){
    if(!edit)return false;
    auto divider=frame.find(L'\t',5);
    if(divider<=5||divider>5+512)return false;
    start=divider+1;
  }else return frame.size()<=8192&&(edit||frame.rfind(L"!E\t",0)!=0);
  return start<frame.size()&&frame.size()-start<=(extendedPreview?taskPreviewLimit:commandLimit)&&
    frame.find_first_of(L"\r\n\t",start)==wstring::npos;
}
// Only an exact launcher for the verified adjacent helper is insertable.
// The script itself is preview-only. Never interpret an arbitrary prefix
// supplied by a model, or try to infer a token from the visible command.
inline bool launcher(const wstring& value){
  if(value.empty()||value.size()>512)return false;
  auto path=helperPath();
  if(path.empty()||path.find_first_of(L"'\"%!$\x60\r\n\t^\u2018\u2019\u201c\u201d")!=wstring::npos)return false;
  auto pos=value.find(L" --task ");
  if(pos==wstring::npos||value.size()<pos+8+32+4)return false;
  auto id=value.substr(pos+8,32);
  if(id.find_first_not_of(L"0123456789abcdefABCDEF")!=wstring::npos)return false;
  const auto tail=L" --task "+id+L" run";
  auto match=[&](const wstring& exe){
    auto ps=L"& '"+exe+L"'"+tail;
    return value==L"\""+exe+L"\""+tail||value==ps||
           value==L"powershell.exe -NoProfile -Command \""+ps+L"\"";
  };
#ifdef EEVEE_TASK_WIRE_TEST
  if(match(path.substr(0,path.find_last_of(L"\\/")+1)+L"EeveeImeCheck.exe"))return true;
#endif
  return match(path);
}
constexpr size_t maxEffects=5;
struct EffectFields {
  wstring_view turn,context,label[maxEffects],command[maxEffects];
};
// Views refer to the exact inner message. Validate both the complete message
// and every paired launcher before exposing any part of the list to the card.
inline bool effectFields(const wstring& frame,const vector<wstring>& launches,EffectFields* out=nullptr){
  const size_t count=launches.size();
  if(count<2||count>maxEffects||frame.size()>previewPacketLimit||frame.rfind(L"~V\t",0)!=0)return false;
  wstring_view wire(frame);
  size_t pos=3;
  auto take=[&](wstring_view& part,size_t limit,bool last=false){
    size_t end=wire.find(L'\t',pos);
    if((end==wstring_view::npos)!=last)return false;
    part=wire.substr(pos,end-pos);
    pos=last?wire.size():end+1;
    return part.size()<=limit&&WireText::plain(part);
  };
  auto blank=[](wstring_view value){
    return all_of(value.begin(),value.end(),[](wchar_t c){
      return iswspace(c)||c==0xa0||c==0x1680||(c>=0x2000&&c<=0x200a)||c==0x202f||c==0x205f||c==0x3000;
    });
  };
  EffectFields fields;
  if(!take(fields.turn,32)||(!fields.turn.empty()&&(fields.turn.size()!=32||
      fields.turn.find_first_not_of(L"0123456789abcdefABCDEF")!=wstring_view::npos))||
      !take(fields.context,64))return false;
  for(size_t i=0;i<count;++i){
    if(!launcher(launches[i])||!take(fields.label[i],30)||blank(fields.label[i])||
       !take(fields.command[i],taskPreviewLimit,i+1==count)||blank(fields.command[i]))return false;
    // One task ID cannot appear twice, even with different shell quoting.
    auto token=[](const wstring& value){return value.c_str()+value.find(L" --task ")+8;};
    for(size_t j=0;j<i;++j)if(!_wcsnicmp(token(launches[i]),token(launches[j]),32))return false;
  }
  if(out)*out=fields;
  return true;
}
// Unwrap atomically. A corrupt ticket must not degrade into inserting the
// untrusted preview. The original scalar, edit and choice formats still pass
// through their normal validation after this boundary check.
inline bool unwrap(wstring& frame,bool edit,vector<wstring>& launches,bool extendedPreview=false,bool pagedScripts=false,
                   bool effects=false){
  if(frame.size()>(extendedPreview?extendedTaskPacketLimit:taskPacketLimit)||frame.rfind(L"~T\t",0)!=0)return false;
  vector<wstring> rows;
  size_t pos=3;
  while(pos<frame.size()&&frame[pos]!=L'\n'){
    auto end=frame.find(L'\t',pos);
    if(end==wstring::npos||end-pos>512||rows.size()>=(extendedPreview&&pagedScripts?ticketBudget:5))return false;
    auto line=frame.substr(pos,end-pos);
    if(!launcher(line)||find(rows.begin(),rows.end(),line)!=rows.end())return false;
    rows.push_back(move(line));
    pos=end+1;
  }
  if(rows.empty()||pos>=frame.size())return false;
  auto inner=frame.substr(pos+1);
  if(inner.rfind(L"~V\t",0)==0){
    if(!effects||!extendedPreview||!effectFields(inner,rows))return false;
    frame.swap(inner);launches.swap(rows);return true;
  }
  if(inner.size()>(extendedPreview?previewPacketLimit:packetLimit)||!accepts(inner,edit,extendedPreview))return false;
  bool detailed=inner.rfind(L"~#\t",0)==0;
  if(detailed||inner.rfind(L"~@\t",0)==0){
    if(rows.size()<2||inner.size()>2048||
       size_t(count(inner.begin(),inner.end(),L'\t'))!=2+rows.size()*(detailed?3:2))return false;
  }else if(rows.size()!=1||(inner.rfind(L"+\t",0)!=0&&inner.rfind(L"+@\t",0)!=0&&inner.rfind(L"!E\tR\t",0)!=0))return false;
  frame.swap(inner);
  launches.swap(rows);
  return true;
}
}

// The broker monitors script generation (30 min) inside its 31 min pipe
// budget. Leave time for the final reply independently of team negotiation.
constexpr ULONGLONG scriptReplyMs=32ULL*60*1000;
inline bool scriptRequest(const wstring& request,bool configured){
  return configured&&request.rfind(L"i~",0)==0&&(TerminalWire::extended(request)||ConsoleWire::enabled(request));
}

// Look at the original request before adding effort or negotiating X/Y
// or F/G. Cocos also sends resource searches over the z/y channel.
inline bool toolCardRequest(const wstring& request){
  return request.rfind(L"i~k\t",0)==0||request.rfind(L"i~m\t",0)==0;
}
inline wchar_t choiceEnvelope(const wstring& request,DWORD pid,bool longText,bool unified=false){
  const bool console=request.rfind(L"i~z\t",0)==0||request.rfind(L"i~y\t",0)==0;
  auto supported=[&](const wchar_t* marker){
    auto name=marker+to_wstring(pid);
    HANDLE event=OpenEventW(SYNCHRONIZE,FALSE,name.c_str());
    if(!event)return false;
    CloseHandle(event);return true;
  };
  if((console||(TerminalWire::extended(request)&&request[1]==L'~'))&&supported(L"Local\\EEVEE.ScriptChoices."))return L'Q';
  if((longText||console)&&supported(L"Local\\EEVEE.PagedChoices.")){
    if(unified&&longText&&toolCardRequest(request)&&supported(L"Local\\EEVEE.ToolCards."))return L'K';
    return L'P';
  }
  return longText?L'L':0;
}

namespace StickerWire {
constexpr int count=6,side=96;
constexpr size_t pixels=side*side,limitBytes=count*pixels*sizeof(DWORD)+1024;
inline bool request(const wstring& wire){return wire.rfind(L"iB\t",0)==0;}
inline bool suggest(const wstring& wire){
  if(!request(wire))return false;
  auto fg=wire.find(L'\t',3);
  auto focus=fg==wstring::npos?wstring::npos:wire.find(L'\t',fg+1);
  return focus!=wstring::npos&&wire.compare(focus+1,8,L"suggest\t")==0;
}
// Inspect a complete message before exposing it to the UI. This is also
// the parser for dedicated iB replies, so both paths enforce one format.
struct Page {
  wstring_view token,mode,number,keyword,status,flags,data;
  bool read(wstring_view wire){
    if(wire.substr(0,3)!=L"~B\t")return false;
    wire.remove_prefix(3);
    for(auto field:{&token,&mode,&number,&keyword,&status,&flags}){
      auto tab=wire.find(L'\t');
      if(tab==wstring_view::npos||tab>64)return false;
      *field=wire.substr(0,tab);
      if(!WireText::plain(*field))return false;
      wire.remove_prefix(tab+1);
    }
    data=wire;
    return token.size()==32&&token.find_first_not_of(L"0123456789abcdef")==wstring_view::npos&&
      (mode==L"s"||mode==L"f")&&!number.empty()&&number.size()<=9&&number[0]!=L'0'&&
      number.find_first_not_of(L"0123456789")==wstring_view::npos&&
      keyword.size()<=32&&(mode==L"f"||!keyword.empty())&&flags.size()<=count&&
      flags.find_first_not_of(L"0123")==wstring_view::npos&&
      data.size()*sizeof(wchar_t)==flags.size()*pixels*sizeof(DWORD);
  }
};
}
enum class ReplyKind { Ordinary,Console,Terminal,TerminalEdit,TerminalTask,TerminalTaskEdit,ExtendedTask,ExtendedTaskEdit,Stickers,ToolCards };
// Distinct from a final text reply (1) and partial text/progress (2).
constexpr int toolCardReady=3;
// Keep an idle pipe distinct from a failed read. Only a confirmed exit of
// the verified peer is reported as a process exit.
enum class ReplyIssue { None,ConnectTimeout,Timeout,Disconnected,Exited,Read,Send,Invalid,Empty };
inline ReplyIssue pipeIssue(DWORD error,HANDLE peer=nullptr){
  if(error==ERROR_IO_PENDING||error==ERROR_PIPE_LISTENING||error==ERROR_PIPE_BUSY)return ReplyIssue::None;
  if(error==ERROR_MORE_DATA)return ReplyIssue::Invalid;
  DWORD code=STILL_ACTIVE;
  if(peer&&GetExitCodeProcess(peer,&code)&&code!=STILL_ACTIVE)return ReplyIssue::Exited;
  if(error==ERROR_BROKEN_PIPE||error==ERROR_PIPE_NOT_CONNECTED||error==ERROR_NO_DATA)return ReplyIssue::Disconnected;
  return ReplyIssue::Read;
}
inline const wchar_t* replyProblem(ReplyIssue issue){
  switch(issue){
    case ReplyIssue::ConnectTimeout:return L"未能连接 EEVEE 后台，指令未发送，请检查托盘服务";
    case ReplyIssue::Timeout:return L"等待模型返回结果超时，请检查网络或稍后重试";
    case ReplyIssue::Disconnected:return L"与 EEVEE 后台的连接已断开，未收到完整结果";
    case ReplyIssue::Exited:return L"EEVEE 后台进程已退出，未收到完整结果，请重新启动 EEVEE";
    case ReplyIssue::Read:return L"读取 EEVEE 后台回复失败，请重试";
    case ReplyIssue::Send:return L"向 EEVEE 后台发送指令失败，请检查服务状态";
    case ReplyIssue::Empty:return L"模型返回的内容为空，请补充要求后重试";
    default:return L"后台返回的结果格式不正确，请重新生成";
  }
}
inline ReplyKind replyKind(const wstring& message){
  if(StickerWire::request(message))return ReplyKind::Stickers;
  if(ConsoleWire::enabled(message))return ReplyKind::Console;
  if(TerminalWire::extended(message))return TerminalWire::editing(message)?ReplyKind::ExtendedTaskEdit:ReplyKind::ExtendedTask;
  if(TerminalWire::managed(message))return TerminalWire::editing(message)?ReplyKind::TerminalTaskEdit:ReplyKind::TerminalTask;
  if(TerminalWire::editing(message))return ReplyKind::TerminalEdit;
  return TerminalWire::enabled(message)?ReplyKind::Terminal:ReplyKind::Ordinary;
}

// Read one complete reply. A long terminal preview has a separate budget
// from candidate lists. Never expose a prefix of a command on a short read.
static int readReply(HANDLE pipe,bool streaming,wstring& result,ReplyKind kind=ReplyKind::Ordinary,
                     vector<wstring>* launches=nullptr,LongReplyReader* chunks=nullptr,bool pagedScripts=false,bool effects=false,
                     ReplyIssue* issue=nullptr,HANDLE peer=nullptr,bool* receivedSlice=nullptr){
  if(issue)*issue=ReplyIssue::None;
  if(receivedSlice)*receivedSlice=false;
  auto failed=[&](DWORD error){
    auto reason=pipeIssue(error,peer);
    if(issue)*issue=reason;
    return reason==ReplyIssue::None?0:-1;
  };
  bool console=kind==ReplyKind::Console;
  bool extended=kind==ReplyKind::ExtendedTask||kind==ReplyKind::ExtendedTaskEdit;
  bool managed=extended||kind==ReplyKind::TerminalTask||kind==ReplyKind::TerminalTaskEdit;
  bool edit=kind==ReplyKind::TerminalEdit||kind==ReplyKind::TerminalTaskEdit||kind==ReplyKind::ExtendedTaskEdit;
  bool terminal=managed||kind==ReplyKind::Terminal||edit;
  const auto consoleLimit=pagedScripts?ConsoleWire::pagedPacketLimit:ConsoleWire::packetLimit;
  const bool tools=kind==ReplyKind::ToolCards&&streaming&&chunks&&!chunks->active();
  const DWORD maxBytes=kind==ReplyKind::Stickers?DWORD(StickerWire::limitBytes):
                       DWORD((console?consoleLimit:extended?TerminalWire::extendedTaskPacketLimit:managed?TerminalWire::taskPacketLimit:
                             terminal?TerminalWire::packetLimit:8192)*sizeof(wchar_t));
  DWORD available=0,first=0,got=0;
  if(!PeekNamedPipe(pipe,nullptr,0,nullptr,&available,&first))return failed(GetLastError());
  if(!available)return 0;
  if(issue)*issue=ReplyIssue::Invalid;
  // The server is a message pipe, including when the client uses byte
  // reads. In streaming mode several complete messages may be queued.
  DWORD bytes=streaming?first:available;
  if(!bytes||bytes%sizeof(wchar_t)||bytes>available)return -1;
  if(bytes>maxBytes){
    // Keep the ordinary 8192-unit ceiling even for negotiated requests.
    // Inspect the tag before allocating a larger binary-only buffer.
    wchar_t tag[3];DWORD peeked=0;
    if(!tools||bytes>StickerWire::limitBytes||!PeekNamedPipe(pipe,tag,sizeof(tag),&peeked,nullptr,nullptr)||
       peeked!=sizeof(tag)||wstring_view(tag,3)!=L"~B\t")return -1;
  }
  wstring frame(bytes/sizeof(wchar_t),L'\0');
  if(!ReadFile(pipe,frame.data(),bytes,&got,nullptr))return failed(GetLastError());
  if(got!=bytes)return -1;
  // A sticker page is binary after its short UTF-16 header. It must never
  // reach a text/command consumer, even when the payload contains no tiles.
  if(frame.rfind(L"~B",0)==0){
    if((!tools&&kind!=ReplyKind::Stickers)||bytes!=available||!StickerWire::Page{}.read(frame))return -1;
    result.swap(frame);
    if(issue)*issue=ReplyIssue::None;
    return tools?toolCardReady:1;
  }
  if(kind==ReplyKind::Stickers){
    if(frame.rfind(L"!\t",0)!=0||frame.size()>514)return -1;
    result.swap(frame);
    if(issue)*issue=ReplyIssue::None;
    return 1;
  }
  if(frame.rfind(L"~\t~B",0)==0)return -1;
  if(frame.rfind(L"~V\t",0)==0)return -1;
  if(frame.rfind(L"~L",0)==0||(chunks&&chunks->active())){
    if(!chunks||!streaming||(kind!=ReplyKind::Ordinary&&kind!=ReplyKind::ToolCards))return -1;
    int status=chunks->consume(frame,result);
    if(status>=0&&issue)*issue=ReplyIssue::None;
    if(status==0&&receivedSlice)*receivedSlice=true;
    return status;
  }
  bool scripts=frame.rfind(L"~J\t",0)==0;
  if(scripts&&!console)return -1;
  if(console&&!scripts&&frame.size()>ConsoleWire::packetLimit)return -1;
  if(frame.rfind(L"~T\t",0)==0){
    if(!managed||!launches||!TerminalWire::unwrap(frame,edit,*launches,extended,pagedScripts,streaming&&effects))return -1;
  }else if(terminal){
    if(frame.size()>TerminalWire::packetLimit||!TerminalWire::accepts(frame,edit))return -1;
  }else if(frame.size()>8192&&!scripts&&frame.rfind(L"!E\tR\t",0)!=0)return -1;
  result.swap(frame);
  if(issue)*issue=ReplyIssue::None;
  return streaming&&result.rfind(L"~\t",0)==0?2:1;
}
