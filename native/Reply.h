#pragma once
#include "Identity.h"
#include "LongReply.h"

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
// X/Y add progress events to streamed V/W requests without changing their
// preview or edit rights. Check after verifying the connected broker. An
// older broker gets the original request once, never a retry of a command.
inline wchar_t teamHeader(const wstring& request,DWORD broker){
  if(!extended(request)||request[1]!=L'~')return 0;
  const auto name=L"Local\\EEVEE.TeamProgress."+to_wstring(broker);
  HANDLE marker=OpenEventW(SYNCHRONIZE,FALSE,name.c_str());
  if(!marker)return 0;
  CloseHandle(marker);
  return request[2]==L'V'?L'X':L'Y';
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
// Unwrap atomically. A corrupt ticket must not degrade into inserting the
// untrusted preview. The original scalar, edit and choice formats still pass
// through their normal validation after this boundary check.
inline bool unwrap(wstring& frame,bool edit,vector<wstring>& launches,bool extendedPreview=false,bool pagedScripts=false){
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
inline bool codexScriptRequest(const wstring& request,bool codex){
  return codex&&request.rfind(L"i~",0)==0&&(TerminalWire::extended(request)||ConsoleWire::enabled(request));
}

// Look at the original request before adding effort or translating V/W to
// the team's X/Y. Cocos also sends resource searches over the z/y channel.
inline wchar_t choiceEnvelope(const wstring& request,DWORD pid,bool longText){
  const bool console=request.rfind(L"i~z\t",0)==0||request.rfind(L"i~y\t",0)==0;
  auto supported=[&](const wchar_t* marker){
    auto name=marker+to_wstring(pid);
    HANDLE event=OpenEventW(SYNCHRONIZE,FALSE,name.c_str());
    if(!event)return false;
    CloseHandle(event);return true;
  };
  if((console||(TerminalWire::extended(request)&&request[1]==L'~'))&&supported(L"Local\\EEVEE.ScriptChoices."))return L'Q';
  if((longText||console)&&supported(L"Local\\EEVEE.PagedChoices."))return L'P';
  return longText?L'L':0;
}

enum class ReplyKind { Ordinary,Console,Terminal,TerminalEdit,TerminalTask,TerminalTaskEdit,ExtendedTask,ExtendedTaskEdit };
inline ReplyKind replyKind(const wstring& message){
  if(ConsoleWire::enabled(message))return ReplyKind::Console;
  if(TerminalWire::extended(message))return TerminalWire::editing(message)?ReplyKind::ExtendedTaskEdit:ReplyKind::ExtendedTask;
  if(TerminalWire::managed(message))return TerminalWire::editing(message)?ReplyKind::TerminalTaskEdit:ReplyKind::TerminalTask;
  if(TerminalWire::editing(message))return ReplyKind::TerminalEdit;
  return TerminalWire::enabled(message)?ReplyKind::Terminal:ReplyKind::Ordinary;
}

// Read one complete reply. A long terminal preview has a separate budget
// from candidate lists. Never expose a prefix of a command on a short read.
static int readReply(HANDLE pipe,bool streaming,wstring& result,ReplyKind kind=ReplyKind::Ordinary,
                     vector<wstring>* launches=nullptr,LongReplyReader* chunks=nullptr,bool pagedScripts=false){
  bool console=kind==ReplyKind::Console;
  bool extended=kind==ReplyKind::ExtendedTask||kind==ReplyKind::ExtendedTaskEdit;
  bool managed=extended||kind==ReplyKind::TerminalTask||kind==ReplyKind::TerminalTaskEdit;
  bool edit=kind==ReplyKind::TerminalEdit||kind==ReplyKind::TerminalTaskEdit||kind==ReplyKind::ExtendedTaskEdit;
  bool terminal=managed||kind==ReplyKind::Terminal||edit;
  const auto consoleLimit=pagedScripts?ConsoleWire::pagedPacketLimit:ConsoleWire::packetLimit;
  const DWORD maxBytes=DWORD((console?consoleLimit:extended?TerminalWire::extendedTaskPacketLimit:managed?TerminalWire::taskPacketLimit:
                             terminal?TerminalWire::packetLimit:8192)*sizeof(wchar_t));
  DWORD available=0,first=0,got=0;
  if(!PeekNamedPipe(pipe,nullptr,0,nullptr,&available,&first))return -1;
  if(!available)return 0;
  // The server is a message pipe, including when the client uses byte
  // reads. In streaming mode several complete messages may be queued.
  DWORD bytes=streaming?first:available;
  if(!bytes||bytes>maxBytes||bytes%sizeof(wchar_t)||bytes>available)return -1;
  wstring frame(bytes/sizeof(wchar_t),L'\0');
  if(!ReadFile(pipe,frame.data(),bytes,&got,nullptr)||got!=bytes)return -1;
  if(frame.rfind(L"~L",0)==0||(chunks&&chunks->active())){
    if(!chunks||!streaming||kind!=ReplyKind::Ordinary)return -1;
    return chunks->consume(frame,result);
  }
  bool scripts=frame.rfind(L"~J\t",0)==0;
  if(scripts&&!console)return -1;
  if(console&&!scripts&&frame.size()>ConsoleWire::packetLimit)return -1;
  if(frame.rfind(L"~T\t",0)==0){
    if(!managed||!launches||!TerminalWire::unwrap(frame,edit,*launches,extended,pagedScripts))return -1;
  }else if(terminal){
    if(frame.size()>TerminalWire::packetLimit||!TerminalWire::accepts(frame,edit))return -1;
  }else if(frame.size()>8192&&!scripts&&frame.rfind(L"!E\tR\t",0)!=0)return -1;
  result.swap(frame);
  return streaming&&result.rfind(L"~\t",0)==0?2:1;
}
