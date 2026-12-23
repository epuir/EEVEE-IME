#pragma once
#include <wincrypt.h>
#include <dpapi.h>
#ifdef _MSC_VER
#pragma comment(lib,"crypt32.lib")
#endif

// Only input events change the bubble (never a paint or a refill). No draft,
// answer, document or application identifier enters this class.
struct BuddySpeech {
  enum Event { Open, Typing, Sprint, Flip, Browse, Working, Result, Options,
               Copied, Follow, Rethink, Edit, Chat, Insert, Picture, Plain, Ask };
  struct Owner {
    wchar_t name[7]={};
    unsigned tone=0,level=0,favorite=0;
    static Owner parse(const wchar_t* s,size_t n){
      // UTF-16 without a terminator: name|tone|level|favorite.
      if(!s||n<7||n>12)return {};
      size_t end=n-6;
      auto p=s+end;
      if(p[0]!=L'|'||p[2]!=L'|'||p[4]!=L'|'||p[1]<L'1'||p[1]>L'3'||
         p[3]<L'0'||p[3]>L'2'||p[5]<L'0'||p[5]>L'4')return {};
      for(size_t i=0;i<end;i++){
        auto c=s[i];
        if(!(c>=L'A'&&c<=L'Z')&&!(c>=L'a'&&c<=L'z')&&!(c>=L'0'&&c<=L'9')&&
           !(c>=0x3400&&c<=0x4dbf)&&!(c>=0x4e00&&c<=0x9fff))return {};
      }
      Owner value;
      wmemcpy(value.name,s,end);
      value.tone=p[1]-L'0';value.level=p[3]-L'0';value.favorite=p[5]-L'0';
      return value;
    }
    static Owner read(){
      BYTE bytes[2048];
      DWORD size=sizeof(bytes);
      if(RegGetValueW(HKEY_CURRENT_USER,L"Software\\EEVEE-IME",L"OwnerBuddyV1",
                      RRF_RT_REG_BINARY,nullptr,bytes,&size)!=ERROR_SUCCESS||!size)return {};
      DATA_BLOB data={size,bytes},plain={};
      if(!CryptUnprotectData(&data,nullptr,nullptr,nullptr,nullptr,CRYPTPROTECT_UI_FORBIDDEN,&plain))return {};
      Owner value;
      if(plain.pbData){
        if(!(plain.cbData%sizeof(wchar_t)))
          value=parse(reinterpret_cast<const wchar_t*>(plain.pbData),plain.cbData/sizeof(wchar_t));
        SecureZeroMemory(plain.pbData,plain.cbData);
        LocalFree(plain.pbData);
      }
      return value;
    }
  } owner;
  bool enabled=true;
  wchar_t line[21]={};
  const wchar_t *shortLine=L"";
  ULONGLONG lastKey=0, nextKeyLine=0, nextBrowse=0, shortLineUntil=0;
  unsigned burst=0, letters=0, variant=0;
  ~BuddySpeech(){
    SecureZeroMemory(&owner,sizeof(owner));
    SecureZeroMemory(line,sizeof(line));
  }
  void begin(){
    *this={};
    DWORD on=1,size=sizeof(on);
    enabled=RegGetValueW(HKEY_CURRENT_USER,L"Software\\EEVEE-IME",L"BuddySpeech",
                         RRF_RT_REG_DWORD,nullptr,&on,&size)!=ERROR_SUCCESS||on!=0;
    variant=unsigned(GetTickCount64()%3);
  }
  void bubble(Event event,const wchar_t* words,unsigned turn){
    auto tone=[&](const wchar_t* gentle,const wchar_t* lively,const wchar_t* calm){
      return owner.tone==1?gentle:owner.tone==2?lively:calm;
    };
    bool named=false;
    if(owner.tone)switch(event){
    case Open:
      named=true;
      if(owner.level==2&&owner.favorite&&turn%3==0){
        // An occasional invitation, never a claim about the current task.
        const wchar_t* ideas[]={L"",L"要一起想想怎么回吗？",L"要一起看看命令吗？",
                               L"今天想查点什么？",L"要一起理理计划吗？"};
        words=ideas[owner.favorite];
      }else if(turn%3==1){
        SYSTEMTIME local={};
        GetLocalTime(&local);
        if(local.wHour<6||local.wHour>=23)words=tone(L"夜深啦，我还在。",L"夜猫子伊布上线啦！",L"夜里好，慢慢来。");
        else if(local.wHour<12)words=tone(L"早上好呀。",L"早呀，今天也元气满满！",L"早上好。");
        else if(local.wHour<18)words=tone(L"下午好，慢慢说。",L"下午好，尾巴摇起来啦！",L"下午好。");
        else words=tone(L"晚上好，辛苦啦。",L"晚上好呀，击个爪！",L"晚上好。");
      }else if(turn%3==2)words=tone(L"我在呢，慢慢说。",L"耳朵竖好啦！",L"需要我做什么？");
      else if(!owner.level)words=tone(L"你好呀，我是伊布。",L"嗨！伊布来报到啦！",L"你好，我在听。");
      else if(owner.level==1)words=tone(L"又见面了，真好。",L"你来啦！击个爪！",L"又见面了，请说。");
      else words=tone(L"今天也陪你慢慢写。",L"老搭档，开工啦！",L"老搭档，我准备好了。");
      break;
    case Typing: words=tone(L"慢慢写，我在呢。",L"耳朵竖好啦，继续！",L"不急，想好再写。");break;
    case Sprint: words=tone(L"手指累了就歇一歇。",L"哇，爪子都追不上啦！",L"别忘了让手指休息一下。");break;
    case Working: words=tone(L"等一小会儿，我陪着你。",L"我来守着，你伸个懒腰！",L"正在准备，稍等片刻。");break;
    case Result:
      named=owner.level>0&&turn%3==0;
      words=tone(L"看看合不合心意？",L"写好啦！快瞧瞧！",L"写好了，请先过目。");break;
    case Follow:
      named=owner.level==2;
      words=tone(L"我还在，接着说吧。",L"好呀，咱们接着来！",L"我们接着聊。");break;
    default:break;
    }
    size_t prefix=named?wcslen(owner.name)+1:0,n=wcslen(words);
    if(prefix+n>=_countof(line)){line[0]=0;return;}
    if(prefix){
      wmemcpy(line,owner.name,prefix-1);
      line[prefix-1]=L'，';
    }
    wmemcpy(line+prefix,words,n+1);
  }
  void say(Event event,ULONGLONG now){
    if(!enabled)return;
    // Open fires once per AI card. Ordinary pinyin compositions, keystrokes
    // and repaints never load the profile. Each new card reads a fresh value.
    if(event==Open)owner=Owner::read();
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
    unsigned turn=variant;
    const wchar_t* words=L"";
    switch(event){
    case Open: words=pick(L"耳朵竖好了，今天想做点什么？",L"你来出题，我在这儿听。",L"我就坐这儿，等你开口。");break;
    case Typing: words=pick(L"嗯嗯，我听着呢。",L"别急，想好了再说。",L"你慢慢写，我把爪子放好。");shortLine=L"我听着呢";break;
    case Sprint: words=pick(L"打这么快，尾巴要跟不上啦！",L"刚才那阵风，是你的手速？",L"慢点慢点，耳朵要打结啦！");shortLine=pick(L"爪速惊人！",L"尾巴跟不上啦",L"好快好快！");break;
    case Flip: words=L"翻一页，换个方向看看。";shortLine=pick(L"翻个面儿",L"再翻一页",L"再找找看");break;
    case Browse: words=pick(L"翻得好快，我还没眨眼呢！",L"你挑，我先把爪子收好。",L"又换啦？我的耳朵跟上了！");shortLine=pick(L"再看看？",L"我跟上啦",L"你来挑！");break;
    case Working: words=pick(L"等一小会儿，我数数尾巴上的毛。",L"我在这儿帮你守着。",L"先伸个懒腰，等它回来。");break;
    case Result: words=pick(L"写好啦，先过过目？",L"看看合不合心意。",L"我先按住爪子，等你决定。");break;
    case Options: words=pick(L"挑一条顺眼的吧。",L"你来挑，我陪你看。",L"先看看，再下爪。");break;
    case Copied: words=L"复制好啦，爪印没带上！";break;
    case Follow: words=L"接着聊，我还在听。";break;
    case Rethink: words=L"一个都没看上？咱们换个方向。";break;
    case Edit: words=L"再改两笔，说不定就对味了。";break;
    case Chat: words=L"好，咱们去聊天窗聊。";break;
    case Insert: words=L"回来啦，先看看再填。";break;
    case Picture: words=L"截图开啦，提交前看看窗口里有什么。";break;
    case Plain: words=L"那就只用文字聊。";break;
    case Ask: words=L"还差一点线索，补一句吧。";break;
    }
    bubble(event,words,turn);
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
