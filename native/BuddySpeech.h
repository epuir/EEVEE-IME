#pragma once

// A popup owns its reactions. No drafts, answer text or identifiers enter
// this class. Only input events change the line (never a paint or a refill).
struct BuddySpeech {
  enum Event { Open, Typing, Sprint, Flip, Browse, Working, Result, Options,
               Copied, Follow, Rethink, Edit, Chat, Insert, Picture, Plain, Ask };
  bool enabled=true;
  const wchar_t *line=L"", *shortLine=L"";
  ULONGLONG lastKey=0, nextKeyLine=0, nextBrowse=0, shortLineUntil=0;
  unsigned burst=0, letters=0, variant=0;
  void begin(){
    *this={};
    DWORD on=1,size=sizeof(on);
    enabled=RegGetValueW(HKEY_CURRENT_USER,L"Software\\EEVEE-IME",L"BuddySpeech",
                         RRF_RT_REG_DWORD,nullptr,&on,&size)!=ERROR_SUCCESS||on!=0;
    variant=unsigned(GetTickCount64()%3);
  }
  void say(Event event,ULONGLONG now){
    if(!enabled)return;
    if(event==Browse||event==Flip){
      if(now<nextBrowse)return;
      nextBrowse=now+1650;
    }else nextBrowse=0;
    nextKeyLine=now+(event==Open?550:3200);
    if(event!=Typing&&event!=Sprint)letters=0;
    auto pick=[&](const wchar_t* a,const wchar_t* b,const wchar_t* c){
      const wchar_t* list[]={a,b,c};
      return list[variant++%3];
    };
    shortLine=L"";
    switch(event){
    case Open: line=pick(L"耳朵竖好了，今天想做点什么？",L"你来出题，我在这儿听。",L"我就坐这儿，等你开口。");break;
    case Typing: line=pick(L"嗯嗯，我听着呢。",L"别急，想好了再说。",L"你慢慢写，我把爪子放好。");shortLine=L"我听着呢";break;
    case Sprint: line=pick(L"打这么快，尾巴要跟不上啦！",L"刚才那阵风，是你的手速？",L"慢点慢点，耳朵要打结啦！");shortLine=pick(L"爪速惊人！",L"尾巴跟不上啦",L"好快好快！");break;
    case Flip: line=L"翻一页，换个方向看看。";shortLine=pick(L"翻个面儿",L"再翻一页",L"再找找看");break;
    case Browse: line=pick(L"翻得好快，我还没眨眼呢！",L"你挑，我先把爪子收好。",L"又换啦？我的耳朵跟上了！");shortLine=pick(L"再看看？",L"我跟上啦",L"你来挑！");break;
    case Working: line=pick(L"等一小会儿，我数数尾巴上的毛。",L"我在这儿帮你守着。",L"先伸个懒腰，等它回来。");break;
    case Result: line=pick(L"写好啦，先过过目？",L"看看合不合心意。",L"我先按住爪子，等你决定。");break;
    case Options: line=pick(L"挑一条顺眼的吧。",L"你来挑，我陪你看。",L"先看看，再下爪。");break;
    case Copied: line=L"复制好啦，爪印没带上！";break;
    case Follow: line=L"接着聊，我还在听。";break;
    case Rethink: line=L"一个都没看上？咱们换个方向。";break;
    case Edit: line=L"再改两笔，说不定就对味了。";break;
    case Chat: line=L"好，咱们去聊天窗聊。";break;
    case Insert: line=L"回来啦，先看看再填。";break;
    case Picture: line=L"截图开啦，提交前看看窗口里有什么。";break;
    case Plain: line=L"那就只用文字聊。";break;
    case Ask: line=L"还差一点线索，补一句吧。";break;
    }
    shortLineUntil=*shortLine?now+2200:0;
  }
  void typed(ULONGLONG now){
    if(!enabled)return;
    burst=lastKey&&now-lastKey<245?burst+1:1;
    lastKey=now;++letters;
    if(now<nextKeyLine)return;
    if(burst>=5||letters>=6){
      say(burst>=5?Sprint:Typing,now);
      letters=0;nextKeyLine=now+6200;
    }
  }
};
