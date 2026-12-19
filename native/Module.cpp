#include "Identity.h"
HINSTANCE instance=nullptr;
volatile LONG objects=0;
HRESULT createTip(REFIID,void**);
BOOL WINAPI DllMain(HINSTANCE h,DWORD reason,LPVOID){
  if(reason==DLL_PROCESS_ATTACH)instance=h;
  return TRUE;
}
struct Factory final: IClassFactory {
  LONG refs=1;
  Factory(){InterlockedIncrement(&objects);}
  ~Factory(){InterlockedDecrement(&objects);}
  HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id,void** out) override {
    if(!out)return E_POINTER;
    *out=nullptr;
    if(id!=IID_IUnknown&&id!=IID_IClassFactory)return E_NOINTERFACE;
    *out=static_cast<IClassFactory*>(this);AddRef();return S_OK;
  }
  ULONG STDMETHODCALLTYPE AddRef() override{return InterlockedIncrement(&refs);}
  ULONG STDMETHODCALLTYPE Release() override{auto n=InterlockedDecrement(&refs);if(!n)delete this;return n;}
  HRESULT STDMETHODCALLTYPE CreateInstance(IUnknown* p,REFIID id,void** out) override{
    if(p)return CLASS_E_NOAGGREGATION;
    return createTip(id,out);
  }
  HRESULT STDMETHODCALLTYPE LockServer(BOOL lock) override{
    if(lock)InterlockedIncrement(&objects);else InterlockedDecrement(&objects);
    return S_OK;
  }
};
extern "C" HRESULT __stdcall DllGetClassObject(REFCLSID cls,REFIID id,void** out){
  if(!out)return E_POINTER;
  *out=nullptr;
  if(cls!=CLSID_Eevee)return CLASS_E_CLASSNOTAVAILABLE;
  auto obj=new(nothrow)Factory;
  if(!obj)return E_OUTOFMEMORY;
  auto hr=obj->QueryInterface(id,out);obj->Release();return hr;
}
extern "C" HRESULT __stdcall DllCanUnloadNow(){return objects==0?S_OK:S_FALSE;}
static wstring regKey(){return wstring(L"Software\\Classes\\CLSID\\")+tipClass;}
static HRESULT writeCom(const wstring& path){
  HKEY h=nullptr;
  auto key=regKey()+L"\\InprocServer32";
  auto r=RegCreateKeyExW(HKEY_LOCAL_MACHINE,key.c_str(),0,nullptr,0,KEY_SET_VALUE,nullptr,&h,nullptr);
  if(r!=ERROR_SUCCESS)return HRESULT_FROM_WIN32(r);
  r=RegSetValueExW(h,nullptr,0,REG_SZ,(const BYTE*)path.c_str(),DWORD((path.size()+1)*sizeof(wchar_t)));
  if(r==ERROR_SUCCESS)r=RegSetValueExW(h,L"ThreadingModel",0,REG_SZ,(const BYTE*)L"Apartment",sizeof(L"Apartment"));
  RegCloseKey(h);
  return HRESULT_FROM_WIN32(r);
}
static HRESULT registration(bool add){
  ComPtr<ITfInputProcessorProfileMgr> pm;
  ComPtr<ITfCategoryMgr> cat;
  HRESULT hr=CoCreateInstance(CLSID_TF_InputProcessorProfiles,nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(&pm));
  if(FAILED(hr))return hr;
  hr=CoCreateInstance(CLSID_TF_CategoryMgr,nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(&cat));
  if(FAILED(hr))return hr;
  const GUID cats[]={GUID_TFCAT_TIP_KEYBOARD,GUID_TFCAT_TIPCAP_IMMERSIVESUPPORT,GUID_TFCAT_TIPCAP_SYSTRAYSUPPORT};
  if(add){
    auto path=modulePath(instance);if(path.empty())return E_FAIL;
    hr=writeCom(path);if(FAILED(hr))return hr;
    for(auto& c:cats){
      hr=cat->RegisterCategory(CLSID_Eevee,c,CLSID_Eevee);
      if(FAILED(hr))return hr;
    }
    TF_INPUTPROCESSORPROFILE existing={};
    if(pm->GetProfile(TF_PROFILETYPE_INPUTPROCESSOR,zhCN,CLSID_Eevee,PROFILE_Eevee,nullptr,&existing)==S_OK)return S_OK;
    return pm->RegisterProfile(CLSID_Eevee,zhCN,PROFILE_Eevee,label,ULONG(wcslen(label)),path.c_str(),ULONG(path.size()),0,nullptr,0,FALSE,0);
  }
  pm->UnregisterProfile(CLSID_Eevee,zhCN,PROFILE_Eevee,0);
  for(auto& c:cats)cat->UnregisterCategory(CLSID_Eevee,c,CLSID_Eevee);
  ComPtr<ITfInputProcessorProfiles> profiles;
  if(SUCCEEDED(pm.As(&profiles)))profiles->Unregister(CLSID_Eevee);
  auto err=RegDeleteTreeW(HKEY_LOCAL_MACHINE,regKey().c_str());
  return (err==ERROR_FILE_NOT_FOUND||err==ERROR_PATH_NOT_FOUND)?S_OK:HRESULT_FROM_WIN32(err);
}
static HRESULT changeProfile(bool add){
  HRESULT init=CoInitializeEx(nullptr,COINIT_APARTMENTTHREADED);
  if(FAILED(init)&&init!=RPC_E_CHANGED_MODE)return init;
  HRESULT hr;
  try{hr=registration(add);}catch(...){hr=E_FAIL;}
  if(SUCCEEDED(init))CoUninitialize();
  return hr;
}
extern "C" HRESULT __stdcall DllRegisterServer(){return changeProfile(true);}
extern "C" HRESULT __stdcall DllUnregisterServer(){return changeProfile(false);}
