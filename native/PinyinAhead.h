#pragma once
#include "Identity.h"

// Local type-ahead for the time between confirming a spelling and receiving
// its first page. Keep logical choices, never raw shortcut events or answers.
struct PinyinAhead {
  static constexpr size_t maxWords=8,maxLetters=76;
  struct Word {
    wstring code;
    int row=-1;
    wchar_t suffix=0;
  };
  enum class Result { Pass, Held, Full };
  vector<Word> words;
  bool empty()const{return words.empty();}
  void clear(){words.clear();}
  Word take(){
    auto word=move(words.front());
    words.erase(words.begin());
    return word;
  }
  Result press(WPARAM k,bool full,bool waiting){
    if(!waiting&&empty())return Result::Pass;
    if(k==VK_BACK&&!empty()){
      auto& last=words.back();
      if(last.row>=0){last.row=-1;last.suffix=0;}
      else{
        last.code.pop_back();
        if(last.code.empty())words.pop_back();
      }
      return Result::Held;
    }
    if((k>='A'&&k<='Z')||(full&&k==VK_OEM_7&&!empty()&&words.back().row<0)){
      if(empty()||words.back().row>=0){
        if(words.size()>=maxWords)return Result::Full;
        words.emplace_back();
      }
      auto& spelling=words.back().code;
      if(spelling.size()>=maxLetters)return Result::Full;
      spelling+=k==VK_OEM_7?L'\'':wchar_t(k-'A'+L'a');
      return Result::Held;
    }
    if(waiting&&!empty()&&(k==VK_SPACE||(k>='1'&&k<='7')||k==VK_OEM_COMMA||k==VK_OEM_PERIOD)){
      auto& word=words.back();
      if(word.row<0){
        word.row=k>='1'&&k<='7'?int(k-'1'):0;
        word.suffix=k==VK_OEM_COMMA?L'，':k==VK_OEM_PERIOD?L'。':0;
      }
      return Result::Held;
    }
    return Result::Pass;
  }
  wstring letters()const{
    wstring value;
    for(const auto& word:words)value+=word.code;
    return value;
  }
};
