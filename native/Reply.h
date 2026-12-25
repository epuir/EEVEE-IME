#pragma once
#include "Identity.h"

// The Cocos client advertises a larger command-card reader. The broker
// independently checks the caller and identifies the actual Console field.
namespace ConsoleWire {
constexpr size_t commandLimit=32000,packetLimit=162000;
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
constexpr size_t commandLimit=32000,packetLimit=32768;
inline bool caller(const wstring& path){
  auto name=path.substr(path.find_last_of(L"\\/")+1);
  for(auto host:{L"cmd.exe",L"powershell.exe",L"pwsh.exe",L"WindowsTerminal.exe",
                 L"WindowsTerminalPreview.exe",L"OpenConsole.exe",L"conhost.exe"})
    if(!_wcsicmp(name.c_str(),host))return true;
  return false;
}
inline bool editing(const wstring& message){
  return message.rfind(L"i~u\t",0)==0||message.rfind(L"iu\t",0)==0;
}
inline bool enabled(const wstring& message){
  return message.rfind(L"i~p\t",0)==0||message.rfind(L"ip\t",0)==0||editing(message);
}
// The extra space is only for one complete command, never for arbitrary
// text or for an unrequested replacement. The original, ID and status do
// not count against the command, but each has its own wire bound.
inline bool accepts(const wstring& frame,bool edit){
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
  return start<frame.size()&&frame.size()-start<=commandLimit&&
    frame.find_first_of(L"\r\n\t",start)==wstring::npos;
}
}

enum class ReplyKind { Ordinary,Console,Terminal,TerminalEdit };
inline ReplyKind replyKind(const wstring& message){
  if(ConsoleWire::enabled(message))return ReplyKind::Console;
  if(TerminalWire::editing(message))return ReplyKind::TerminalEdit;
  return TerminalWire::enabled(message)?ReplyKind::Terminal:ReplyKind::Ordinary;
}

// Read one complete reply. A long terminal preview has a separate budget
// from candidate lists. Never expose a prefix of a command on a short read.
static int readReply(HANDLE pipe,bool streaming,wstring& result,ReplyKind kind=ReplyKind::Ordinary){
  bool console=kind==ReplyKind::Console;
  bool terminal=kind==ReplyKind::Terminal||kind==ReplyKind::TerminalEdit;
  const DWORD maxBytes=DWORD((console?ConsoleWire::packetLimit:terminal?TerminalWire::packetLimit:8192)*sizeof(wchar_t));
  DWORD available=0,first=0,got=0;
  if(!PeekNamedPipe(pipe,nullptr,0,nullptr,&available,&first))return -1;
  if(!available)return 0;
  // The server is a message pipe, including when the client uses byte
  // reads. In streaming mode several complete messages may be queued.
  DWORD bytes=streaming?first:available;
  if(!bytes||bytes>maxBytes||bytes%sizeof(wchar_t)||bytes>available)return -1;
  wstring frame(bytes/sizeof(wchar_t),L'\0');
  if(!ReadFile(pipe,frame.data(),bytes,&got,nullptr)||got!=bytes)return -1;
  bool scripts=frame.rfind(L"~J\t",0)==0;
  if(scripts&&!console)return -1;
  if(terminal){
    if(!TerminalWire::accepts(frame,kind==ReplyKind::TerminalEdit))return -1;
  }else if(frame.size()>8192&&!scripts&&frame.rfind(L"!E\tR\t",0)!=0)return -1;
  result.swap(frame);
  return streaming&&result.rfind(L"~\t",0)==0?2:1;
}
