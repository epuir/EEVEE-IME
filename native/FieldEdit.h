#pragma once
#include "Identity.h"
#include "Reply.h"
#include <functional>

// Keep the offsets as numbers, never as live ranges that drift with edits.
// Neither these offsets nor any of the host's handles are accepted from AI.
struct FieldEdit {
  static constexpr LONG limit=512;
  static constexpr size_t replacementLimit=8000;
  wstring text;
  bool selection=false,consoleScript=false,terminalCommand=false,completeLine=false,requireLine=false;
  LONG position=-1;
  ComPtr<ITfContext> document;

  static bool eligible(wchar_t field){return field==L'd'||field==L'c';}
  static bool plain(const wstring& value){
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
  static bool continuation(const wchar_t* p,size_t n){
    if(!n)return false;
    if(IS_LOW_SURROGATE(p[0])||(p[0]>=0xfe00&&p[0]<=0xfe0f)||p[0]==0x200d)return true;
    if(IS_HIGH_SURROGATE(p[0])&&n>=2&&IS_LOW_SURROGATE(p[1])){
      unsigned value=0x10000u+((p[0]-0xd800)<<10)+(p[1]-0xdc00);
      return (value>=0x1f3fb&&value<=0x1f3ff)||(value>=0x1f1e6&&value<=0x1f1ff)||
        (value>=0xe0100&&value<=0xe01ef);
    }
    WORD type=0;
    return GetStringTypeW(CT_CTYPE3,p,1,&type)&&(type&(C3_NONSPACING|C3_DIACRITIC|C3_VOWELMARK));
  }
  static bool writable(ITfContext* ctx){
    TF_STATUS s={};
    return ctx&&ctx->GetStatus(&s)==S_OK&&!(s.dwDynamicFlags&(TF_SD_READONLY|TF_SD_LOADING))&&
      !(s.dwStaticFlags&(TF_SS_TRANSITORY|TF_SS_DISJOINTSEL));
  }
  static bool extent(ITfRange* range,LONG& start,LONG& length){
    ComPtr<ITfRangeACP> acp;
    return range&&SUCCEEDED(range->QueryInterface(IID_PPV_ARGS(&acp)))&&acp&&
      acp->GetExtent(&start,&length)==S_OK&&start>=0&&length>=0;
  }
  // A Console card contains a complete command. Inspect only the immediate
  // neighbours locally, never send text to the right of the insertion point.
  static bool coversLine(ITfRange* caret,TfEditCookie ec,LONG prefix=0){
    wchar_t adjacent[2]={};
    for(int side=0;side<2;side++){
      ComPtr<ITfRange> edge;
      if(FAILED(caret->Clone(&edge))||!edge)return false;
      LONG moved=0;
      if(!side&&prefix&&(FAILED(edge->ShiftStart(ec,-prefix,&moved,nullptr))||moved!=-prefix||
                       FAILED(edge->Collapse(ec,TF_ANCHOR_START))))return false;
      moved=0;
      if(FAILED(side?edge->ShiftEnd(ec,1,&moved,nullptr):edge->ShiftStart(ec,-1,&moved,nullptr)))return false;
      if(!moved)continue;
      ULONG got=0;
      if(moved!=(side?1:-1)||edge->GetText(ec,0,&adjacent[side],1,&got)!=S_OK||got!=1||
         !adjacent[side]||!wcschr(L"\r\n\u0085\u2028\u2029",adjacent[side]))return false;
    }
    return prefix||adjacent[0]!=L'\r'||adjacent[1]!=L'\n';
  }
  // The supplied range must be the current, non-interim TSF selection.
  // Never turn an oversized or multi-line selection into a prefix edit.
  bool read(ITfContext* ctx,TfEditCookie ec,ITfRange* range,bool inspectLine=false){
    *this={};
    LONG start=0,length=0;
    if(!writable(ctx)||!extent(range,start,length)||length>limit)return false;
    bool selected=length!=0;
    ComPtr<ITfRange> part;
    if(FAILED(range->Clone(&part))||!part)return false;
    if(!selected){
      LONG moved=0;
      TF_HALTCOND halt={nullptr,TF_ANCHOR_START,TF_HF_OBJECT};
      if(!start||FAILED(part->ShiftStart(ec,-min(limit+1,start),&moved,&halt))||
         moved>=0||moved<-(limit+1))return false;
      length=-moved;
    }
    wchar_t buffer[limit+1];ULONG count=0;
    HRESULT hr=part->GetText(ec,0,buffer,limit+1,&count);
    wstring value;
    if(hr==S_OK&&count==ULONG(length))value.assign(buffer,count);
    SecureZeroMemory(buffer,sizeof(buffer));
    if(!selected){
      size_t split=value.find_last_of(L"\r\n\u0085\u2028\u2029");
      if(split!=wstring::npos)value.erase(0,split+1);
      if(value.size()>size_t(limit)){
        size_t first=value.size()-limit;
        while(first<value.size()&&continuation(value.data()+first,value.size()-first))++first;
        value.erase(0,first);
      }
    }
    if(value.empty()||!plain(value)||continuation(value.data(),value.size()))return false;
    if(inspectLine&&!selected)completeLine=coversLine(range,ec,LONG(value.size()));
    position=start;selection=selected;text=move(value);document=ctx;
    return true;
  }
  bool matches(const wstring& oldText,const wstring& replacement,bool managedPreview=false)const{
    // The extra room belongs to the read-only preview. apply() rechecks
    // the actual insertion with the normal limit inside the TSF session.
    auto budget=consoleScript?ConsoleWire::commandLimit:!terminalCommand?replacementLimit:
                managedPreview?TerminalWire::taskPreviewLimit:TerminalWire::commandLimit;
    if(oldText.empty()||oldText.size()>text.size()||oldText==replacement||
       replacement.size()>budget||!plain(replacement))return false;
    if(requireLine&&(!completeLine||oldText!=text))return false;
    const size_t first=text.size()-oldText.size();
    return (!selection||!first)&&text.compare(first,oldText.size(),oldText)==0&&
      !continuation(oldText.data(),oldText.size())&&!continuation(replacement.data(),replacement.size());
  }
  bool proposal(const wstring& reply,wstring& oldText,wstring& replacement,bool managedPreview=false)const{
    oldText.clear();replacement.clear();
    bool remove=reply.rfind(L"!E\tD\t",0)==0;
    if(!remove&&reply.rfind(L"!E\tR\t",0)!=0)return false;
    auto split=reply.find(L'\t',5);
    if(remove!=(split==wstring::npos)||(!remove&&split+1==reply.size()))return false;
    auto original=reply.substr(5,split-5);
    auto next=remove?wstring{}:reply.substr(split+1);
    if(!matches(original,next,managedPreview))return false;
    oldText=move(original);replacement=move(next);return true;
  }
  // Check the two splice boundaries only on click. Adjacent code units
  // stay on the stack and are never included in the model input.
  static bool wholeEdges(ITfRange* target,TfEditCookie ec){
    for(bool right:{false,true}){
      ComPtr<ITfRange> edge;
      if(FAILED(target->Clone(&edge))||!edge||
         FAILED(edge->Collapse(ec,right?TF_ANCHOR_END:TF_ANCHOR_START)))return false;
      LONG moved=0;
      TF_HALTCOND halt={nullptr,TF_ANCHOR_START,TF_HF_OBJECT};
      auto hr=right?edge->ShiftEnd(ec,2,&moved,&halt):edge->ShiftStart(ec,-1,&moved,&halt);
      if(FAILED(hr))return false;
      if(moved==0)continue;
      wchar_t adjacent[2]={};ULONG n=0;
      hr=edge->GetText(ec,0,adjacent,2,&n);
      bool safe=hr==S_OK&&n&&n<=2&&(right?(moved==LONG(n)&&!continuation(adjacent,n)):
        (moved==-1&&n==1&&adjacent[0]!=0x200d&&!IS_HIGH_SURROGATE(adjacent[0])));
      SecureZeroMemory(adjacent,sizeof(adjacent));
      if(!safe)return false;
    }
    return true;
  }
  // The compare and the single SetText are deliberately in the same
  // synchronous read/write session. No selection change precedes the write.
  HRESULT apply(ITfContext* ctx,TfEditCookie ec,ITfRange* range,
                const wstring& oldText,const wstring& replacement,
                const function<bool()>& stillCurrent={})const{
    FieldEdit current;
    if(!document||document.Get()!=ctx||!matches(oldText,replacement)||!current.read(ctx,ec,range,requireLine)||
       (requireLine&&!current.completeLine)||
       current.position!=position||current.selection!=selection||current.text!=text)return E_ABORT;
    ComPtr<ITfRange> target;
    if(FAILED(range->Clone(&target))||!target)return E_ABORT;
    LONG length=LONG(oldText.size()),moved=0;
    if(!selection){
      TF_HALTCOND halt={nullptr,TF_ANCHOR_START,TF_HF_OBJECT};
      if(FAILED(target->ShiftStart(ec,-length,&moved,&halt))||moved!=-length)return E_ABORT;
    }
    LONG at=0,n=0;
    if(!extent(target.Get(),at,n)||n!=length||at!=(selection?position:position-length)||
       !wholeEdges(target.Get(),ec)||(stillCurrent&&!stillCurrent()))return E_ABORT;
    auto hr=target->SetText(ec,0,replacement.c_str(),LONG(replacement.size()));
    if(hr!=S_OK)return FAILED(hr)?hr:E_FAIL;
    // Some hosts update their caret themselves. A declined caret movement
    // must not trigger a second write after a successful replacement.
    if(target->Collapse(ec,TF_ANCHOR_END)==S_OK){
      TF_SELECTION caret={target.Get(),{TF_AE_NONE,FALSE}};
      ctx->SetSelection(ec,1,&caret);
    }
    return S_OK;
  }
};
