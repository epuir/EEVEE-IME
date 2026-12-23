#pragma once
#include "Identity.h"

// Keep this boundary stable. No C++ library objects, allocations or TSF
// document references cross from one engine generation into another.
struct EeveeModeV1 {
  BOOL full;
  BOOL latin;
  BYTE eaten[256];

  // The original bridge starts with a zeroed V1 record. Older engines also
  // export 0 for the old default. Distinguish an explicit Tab choice after
  // migration without changing the size or layout of the live bridge ABI.
  // Migrate both V1 initials (0) and the pre-mixed Tab selection (2)
  // to automatic spelling once. Keep later explicit choices across reloads.
  static constexpr BOOL initials=3;
  bool fullPinyin()const{return full!=initials;}
  void setPinyin(bool enabled){full=enabled?TRUE:initials;}
};
struct EeveeCoreV1 : ITfKeyEventSink {
  virtual BOOL STDMETHODCALLTYPE Idle(EeveeModeV1* mode)=0;
  virtual void STDMETHODCALLTYPE Shutdown()=0;
};
using MakeCoreV1=HRESULT (WINAPI*)(TfClientId,DWORD,const EeveeModeV1*,EeveeCoreV1**);
using CoreUnused=HRESULT (WINAPI*)();
