#pragma once
#include "Identity.h"

// One assembler per negotiated pipe. A prefix is never a candidate or an
// insertable draft. Both the offsets and the text limit count UTF-16 units.
class LongReplyReader {
  static constexpr size_t bodyLimit=200000,sliceSize=8000;
  wstring received;
  size_t total=0;
  bool nested=false,expectPair=false;

  static bool number(const wstring& frame,size_t& pos,size_t& value){
    size_t first=pos;
    value=0;
    while(pos<frame.size()&&frame[pos]>=L'0'&&frame[pos]<=L'9'){
      if(pos-first>=6||(pos!=first&&frame[first]==L'0'))return false;
      value=value*10+size_t(frame[pos++]-L'0');
    }
    return pos!=first&&pos<frame.size()&&frame[pos++]==L'\t';
  }
  static bool text(const wstring& frame,size_t start,size_t end,bool lines){
    for(size_t i=start;i<end;++i){
      auto c=frame[i];
      if(IS_HIGH_SURROGATE(c)){
        if(++i==end||!IS_LOW_SURROGATE(frame[i]))return false;
      }else if(IS_LOW_SURROGATE(c)||(c<32&&!(lines&&c==L'\n'))||(c>=127&&c<=159))return false;
    }
    return true;
  }
  // The whole scalar header must fit in the first slice. In particular,
  // nested text cannot smuggle a turn handle or any host operation.
  size_t header(const wstring& frame,size_t at)const{
    if(frame.compare(at,2,L"+\t")==0)return 2;
    if(nested||frame.compare(at,3,L"+@\t")!=0||frame.size()<=at+36||frame[at+35]!=L'\t')return 0;
    for(size_t i=at+3;i<at+35;++i)if(!iswxdigit(frame[i]))return 0;
    auto end=frame.find(L'\t',at+36);
    if(end<=at+36||end>at+100||!text(frame,at+36,end,false))return 0;
    return end-at+1;
  }
public:
  void reset(bool child=false){
    received.clear();total=0;nested=child;expectPair=false;
  }
  bool active()const{return total!=0;}
  int consume(const wstring& frame,wstring& result){
    size_t pos=3,offset=0,size=0;
    if(frame.rfind(L"~L\t",0)!=0||!number(frame,pos,offset)||!number(frame,pos,size)||
       offset!=received.size()||size<=8192||offset>=size||(active()&&size!=total))return -1;
    auto count=frame.size()-pos;
    if(!count||count>sliceSize||count>size-offset)return -1;
    // A non-final short slice is only legal just before a surrogate pair.
    if(count<size-offset&&count<sliceSize-1)return -1;
    if(expectPair&&!IS_HIGH_SURROGATE(frame[pos]))return -1;
    size_t prefix=active()?0:header(frame,pos);
    if(!active()&&(!prefix||size>bodyLimit+prefix))return -1;
    if(!text(frame,pos+prefix,frame.size(),true))return -1;
    if(!active()){total=size;received.reserve(total);}
    received.append(frame,pos,count);
    if(received.size()!=total){expectPair=count==sliceSize-1;return 0;}
    result.swap(received);
    reset(nested);
    return 1;
  }
};
