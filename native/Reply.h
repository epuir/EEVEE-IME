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

// Read one complete reply. A long terminal preview has a separate budget
// from candidate lists. Never expose a prefix of a command on a short read.
static int readReply(HANDLE pipe,bool streaming,wstring& result,bool console=false){
  const DWORD maxBytes=DWORD((console?ConsoleWire::packetLimit:8192)*sizeof(wchar_t));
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
  if((scripts&&!console)||(frame.size()>8192&&!scripts&&frame.rfind(L"!E\tR\t",0)!=0))return -1;
  result.swap(frame);
  return streaming&&result.rfind(L"~\t",0)==0?2:1;
}
