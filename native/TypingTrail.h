#pragma once
#include "Identity.h"

// Only words chosen in this input session may be joined. No surrounding
// document text, caret coordinates, or field identifiers go into the packets.
struct TypingTrail {
  struct Word{wstring code,text;};
  Word previous,older;
  wstring prefix;
  static bool han(const wstring& word,size_t limit=20){
    return !word.empty()&&word.size()<=limit&&all_of(word.begin(),word.end(),
      [](wchar_t c){return c>=0x4e00&&c<=0x9fff;});
  }
  static bool spelling(const wstring& code){
    return code.size()<=78&&code.find_first_not_of(L"abcdefghijklmnopqrstuvwxyz'")==wstring::npos;
  }
  void reset(){previous={};older={};prefix.clear();}
  wstring advance(bool adjacent,bool full,const wstring& code,const wstring& word){
    if(!adjacent)reset();
    if(!han(word)||!spelling(code)){reset();return {};}
    auto packet=wstring(full?L"L+\t":L"l+\t")+code+L"\t"+word+L"\t"+previous.code+L"\t"+
      previous.text+L"\t"+older.code+L"\t"+older.text;
    prefix+=word;
    if(prefix.size()>20)prefix.erase(0,prefix.size()-20);
    // The broker accepts up to six characters in either preceding slot.
    // A longer choice may still be useful for prediction, but must not
    // invalidate the next receipt or join words across it.
    if(word.size()>6){older={};previous={};}
    else{older=move(previous);previous={code,word};}
    return packet;
  }
  static vector<wstring> suggestions(const wstring& reply){
    vector<wstring> result;
    if(reply.rfind(L"+\t联想\t",0)!=0)return {};
    for(size_t at=5;;){
      auto next=reply.find(L'\t',at);
      auto word=reply.substr(at,next-at);
      if(!han(word)||result.size()>=5||find(result.begin(),result.end(),word)!=result.end())return {};
      result.push_back(move(word));
      if(next==wstring::npos)break;
      at=next+1;
    }
    return result;
  }
};
