#pragma once
#define NOMINMAX
#define WIN32_LEAN_AND_MEAN
#define _WIN32_WINNT 0x0A00
#include <windows.h>
#include <msctf.h>
#include <inputscope.h>
#include <objbase.h>
#include <string>
#include <vector>
#include <algorithm>
#include <new>
#include <cwctype>
#include <atomic>
#include <wrl/client.h>
using Microsoft::WRL::ComPtr;
using namespace std;
constexpr GUID CLSID_Eevee={0x04c7d8e6,0x9d84,0x4b79,{0xa9,0xe1,0xef,0x0c,0x22,0x14,0x98,0x12}};
constexpr GUID PROFILE_Eevee={0xf613cdb3,0x1950,0x4d6e,{0x9d,0x03,0xc7,0x7f,0x99,0x72,0x63,0xa4}};
constexpr WCHAR tipClass[]=L"{04C7D8E6-9D84-4B79-A9E1-EF0C22149812}";
constexpr WCHAR profileId[]=L"{F613CDB3-1950-4D6E-9D03-C77F997263A4}";
constexpr WCHAR label[]=L"EEVEE输入法";
constexpr LANGID zhCN=0x0804;
extern HINSTANCE instance;
extern volatile LONG objects;
inline wstring modulePath(HINSTANCE mod){
  wchar_t p[MAX_PATH]={};
  auto n=GetModuleFileNameW(mod,p,MAX_PATH);
  return n>0&&n<MAX_PATH?wstring(p,n):L"";
}
inline wstring helperPath(){
  auto p=modulePath(instance);
  return p.empty()?L"":p.substr(0,p.find_last_of(L"\\/")+1)+L"EEVEE-IME.exe";
}
inline bool privileged(){
  HANDLE token;TOKEN_ELEVATION elevation={};DWORD size;
  if(!OpenProcessToken(GetCurrentProcess(),TOKEN_QUERY,&token))return true;
  bool ok=GetTokenInformation(token,TokenElevation,&elevation,sizeof(elevation),&size)!=0;
  CloseHandle(token);return !ok||elevation.TokenIsElevated!=0;
}
inline wstring endpoint(){
  DWORD sid=0;ProcessIdToSessionId(GetCurrentProcessId(),&sid);
  return L"\\\\.\\pipe\\EeveeIme.2.2.1."+to_wstring(sid);
}
