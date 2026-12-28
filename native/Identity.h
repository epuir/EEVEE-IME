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
constexpr GUID CLSID_Eevee={0xb55d4c55,0x1236,0x433c,{0xb4,0x88,0x80,0x57,0x95,0x33,0x75,0xbf}};
constexpr GUID PROFILE_Eevee={0x5dce4474,0xcaec,0x4188,{0xb3,0x91,0x7f,0x95,0xf6,0xd2,0x99,0x5f}};
constexpr GUID EeveeLanguageKey={0xd7994903,0x57e9,0x4d56,{0xa8,0xca,0xf6,0x59,0x5f,0x0b,0x68,0x12}};
constexpr WCHAR tipClass[]=L"{B55D4C55-1236-433C-B488-8057953375BF}";
constexpr WCHAR profileId[]=L"{5DCE4474-CAEC-4188-B391-7F95F6D2995F}";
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
#ifdef EEVEE_BROKER_TEST
  return p.empty()?L"":p.substr(0,p.find_last_of(L"\\/")+1)+L"EeveeImeCheck.exe";
#else
  return p.empty()?L"":p.substr(0,p.find_last_of(L"\\/")+1)+L"EEVEE-IME.exe";
#endif
}
inline bool privileged(){
  HANDLE token;TOKEN_ELEVATION elevation={};DWORD size;
  if(!OpenProcessToken(GetCurrentProcess(),TOKEN_QUERY,&token))return true;
  bool ok=GetTokenInformation(token,TokenElevation,&elevation,sizeof(elevation),&size)!=0;
  CloseHandle(token);return !ok||elevation.TokenIsElevated!=0;
}
inline wstring endpoint(){
  DWORD sid=0;ProcessIdToSessionId(GetCurrentProcessId(),&sid);
#ifdef EEVEE_BROKER_TEST
  return L"\\\\.\\pipe\\EeveeIme.2.2.1."+to_wstring(sid)+L".test";
#else
  return L"\\\\.\\pipe\\EeveeIme.2.2.1."+to_wstring(sid);
#endif
}
