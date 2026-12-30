#pragma once
#include "Reply.h"

// A sticker page owns only the broker's opaque, single-page capability and
// small display pixels. Never interpret an image or URL as an insertable value.
struct StickerCard {
  enum class Intent { None,Find,Saved,Context };
  static Intent intent(wstring_view value){
    if(value.size()>96||!WireText::plain(value))return Intent::None;
    auto start=value.find_first_not_of(L" 　");
    if(start==wstring_view::npos)return Intent::None;
    value.remove_prefix(start);
    value=value.substr(0,value.find_last_not_of(L" 　。！!")+1);
    auto starts=[&](wstring_view word){return value.substr(0,word.size())==word;};
    auto strip=[&](initializer_list<wstring_view> words){
      for(auto word:words)if(starts(word)){
        value.remove_prefix(word.size());
        while(!value.empty()&&(value.front()==L' '||value.front()==L'　'))value.remove_prefix(1);
        return true;
      }
      return false;
    };
    // A direct search never uses the screen, even for "应景" or "聊天".
    for(wstring_view prefix:{L"表情包",L"表情",L"搜表情包",L"搜表情",L"搜索表情包",L"搜索表情"}){
      if(value.size()>prefix.size()&&starts(prefix)&&wcschr(L" 　:：",value[prefix.size()]))
        return Intent::Find;
    }
    value=value.substr(0,value.find_last_not_of(L" 　。！？!?～~呀啊啦哦噢喔吧呗呢嘛吗哈哇")+1);
    for(auto name:{L"我的表情收藏",L"收藏的表情包",L"表情收藏",L"我的收藏表情",L"我的收藏表情包",
                   L"我的表情包",L"收藏的表情",L"表情包收藏"})
      if(value==name)return Intent::Saved;
    auto contains=[&](initializer_list<wstring_view> words){
      for(auto word:words)if(value.find(word)!=wstring_view::npos)return true;
      return false;
    };
    if(!contains({L"表情",L"动图",L"梗图",L"斗图"}))return Intent::None;
    if(contains({L"如何",L"什么是",L"为什么",L"教我",L"讲讲",L"介绍",L"制作",L"生成",L"设计",L"科普",
                 L"教程",L"解释",L"文案",L"文件名",L"文字方案",L"写一个",L"写个",L"做个",L"做一",L"画个",L"画一"}))
      return Intent::None;
    for(size_t i=0;(i=value.find(L"怎么",i))!=wstring_view::npos;i+=2)
      if(i+2>=value.size()||(value[i+2]!=L'回'&&value[i+2]!=L'接'))return Intent::None;
    const bool context=contains({L"应景",L"合适",L"适合",L"贴切",L"符合",L"搭配",L"当前",L"场景",L"语境",
      L"上下文",L"聊天",L"对话",L"这句",L"这段",L"回复",L"回他",L"回她",L"回对方",L"接话",L"怎么回",L"怎么接",L"配合",L"斗图"});
    while(strip({L"能不能",L"能否",L"可以",L"请你",L"请",L"麻烦",L"帮我",L"再"})){}
    bool request=strip({L"给我",L"我想要",L"想要"});
    if(strip({L"有没有",L"找一下",L"找找",L"找",L"搜索",L"搜搜",L"搜",L"给",L"来",L"换",L"推荐",
              L"挑",L"选",L"整",L"配",L"发",L"回",L"求",L"要",L"弄",L"上"}))request=true;
    if(!request&&!starts(L"表情")&&!starts(L"动图")&&!starts(L"梗图")&&!starts(L"斗图")&&
       !(context&&(starts(L"用")||starts(L"根据")||starts(L"结合")||starts(L"看")||starts(L"怎么回")||starts(L"怎么接"))))
      return Intent::None;
    if(starts(L"做")||starts(L"画")||starts(L"写"))return Intent::None;
    if(context&&contains({L"表情包回",L"表情包接",L"表情回",L"表情接",L"动图回",L"动图接",L"梗图回",L"梗图接"}))
      return Intent::Context;
    for(wstring_view word:{L"表情包",L"表情",L"动图",L"梗图",L"斗图"}){
      if(value.size()<word.size()||value.substr(value.size()-word.size())!=word)continue;
      if(context)return Intent::Context;
      value.remove_suffix(word.size());
      strip({L"一个",L"一张",L"一组",L"一套",L"一款",L"一些",L"几个",L"几张",L"个",L"张",L"点"});
      if(!value.empty()&&value.back()==L'的')value.remove_suffix(1);
      return value.find_first_not_of(L" 　“”「」\"")==wstring_view::npos?Intent::Context:Intent::Find;
    }
    return Intent::None;
  }

  bool active=false,saved=false;
  wstring token,keyword,page,status,flags,vision;
  vector<DWORD> images;
  static constexpr int count=StickerWire::count;
  static constexpr int copy=300,star=310,next=320,previous=321,toggle=322;
  RECT tile[count]={},favorite[count]={},more={},prev={},list={},edit={},close={};
  bool read(wstring_view wire){
    StickerWire::Page frame;
    if(!frame.read(wire))return false;
    images.resize(frame.flags.size()*StickerWire::pixels);
    if(!images.empty())memcpy(images.data(),frame.data.data(),images.size()*sizeof(DWORD));
    token=frame.token;saved=frame.mode==L"f";page=frame.number;
    keyword=frame.keyword;status=frame.status;flags=frame.flags;
    vision.clear();active=true;return true;
  }
  int hit(POINT p)const{
    if(PtInRect(&close,p))return 4;
    if(PtInRect(&edit,p))return 2;
    if(PtInRect(&more,p))return next;
    if(PtInRect(&prev,p))return previous;
    if(PtInRect(&list,p))return toggle;
    for(int i=0;i<int(flags.size());++i){
      if(PtInRect(&favorite[i],p))return star+i;
      if(PtInRect(&tile[i],p))return copy+i;
    }
    return 0;
  }
  wstring action(int button)const{
    if(!active||token.empty())return {};
    if(button>=copy&&button<copy+int(flags.size()))return L"copy"+to_wstring(button-copy);
    if(button>=star&&button<star+int(flags.size()))return L"star"+to_wstring(button-star);
    if(button==toggle&&(!saved||!keyword.empty()))return saved?L"back":L"saved";
    if(button==previous&&saved&&page!=L"1")return L"prev";
    if(button==next&&!flags.empty())return L"next";
    return {};
  }
  int height()const{return flags.empty()?198:382;}
  template<class Text,class Px>
  void draw(SkinBuffer& canvas,Text text,Px px,int width,int height,bool waiting,const wstring& notice){
    const auto& skin=canvas.skin;
    const auto ink=skin.ink(),accent=skin.label(RGB(141,68,27)),muted=skin.label(RGB(116,82,57));
    auto rect=[&](int x,int y,int right,int bottom){return RECT{px(x),px(y),px(right),px(bottom)};};
    auto title=saved?wstring(L"我的收藏"):keyword.empty()?wstring(L"表情包"):L"表情包 · "+keyword;
    text(title,41,0,width-113,42,16,ink,700);
    if(!page.empty())text(L"第 "+page+L" 页",width-112,0,width-46,42,13,muted,500,true);
    close=rect(width-40,6,width-10,36);
    text(L"×",width-40,5,width-10,30,20,muted,500,true);
    const int footer=height-76;
    if(flags.empty()){
      bool identify=waiting&&!vision.empty();
      text(waiting?(saved?L"正在打开收藏…":L"正在搜索表情包…"):saved?L"还没有收藏的表情":L"暂时没有匹配的表情",
           14,42,width-14,footer-42-(identify?26:0),16,muted,500,true);
      if(identify)text(vision,14,footer-35,width-14,24,12,muted,500,true);
    }
    BITMAPINFO info={};auto& h=info.bmiHeader;
    h.biSize=sizeof(h);h.biWidth=StickerWire::side;h.biHeight=-StickerWire::side;
    h.biPlanes=1;h.biBitCount=32;h.biCompression=BI_RGB;
    const auto dc=canvas.dc;
    int old=SetStretchBltMode(dc,HALFTONE);
    POINT brush={};SetBrushOrgEx(dc,0,0,&brush);
    for(int i=0;i<int(flags.size());++i){
      int x=12+(i%3)*(width-16)/3,right=4+(i%3+1)*(width-16)/3;
      int y=42+(i/3)*(footer-42)/2,bottom=y+(footer-42)/2-6;
      int size=min({96,right-x-10,bottom-y-30});
      if(size<1){tile[i]=favorite[i]={};continue;}
      const bool marked=(flags[i]-L'0')&1,animated=(flags[i]-L'0')&2;
      tile[i]=rect(x,y,right,bottom);
      canvas.panel(tile[i],px(9),skin.border());
      canvas.panel(rect(x+1,y+1,right-1,bottom-1),px(8),skin.paper());
      int left=(x+right-size)/2;
      StretchDIBits(dc,px(left),px(y+4),px(size),px(size),0,0,h.biWidth,-h.biHeight,
        images.data()+i*StickerWire::pixels,&info,DIB_RGB_COLORS,SRCCOPY);
      int bar=bottom-25;
      int split=right-min(66,(right-x)*3/5);
      text(to_wstring(i+1)+(animated?L" · GIF":L""),x+8,bar,split-2,24,12,muted,600);
      favorite[i]=rect(split,bar-1,right-2,bottom-1);
      canvas.panel(favorite[i],px(7),marked?skin.selected(0xFCE4BA):skin.soft(0xF6E9D6));
      text(marked?L"★ 已收藏":L"☆ 收藏",split,bar,right-2,23,12,accent,600,true);
    }
    SetBrushOrgEx(dc,brush.x,brush.y,nullptr);SetStretchBltMode(dc,old);
    text(notice.empty()?status:notice,14,footer,width-14,30,13,notice.empty()?muted:accent,500);
    more=prev=list=edit={};
    const int y=height-42;
    auto button=[&](RECT& box,int left,int right,const wchar_t* label,bool primary=false){
      box=rect(left,y,right,y+32);
      canvas.panel(box,px(9),primary?skin.selected(0xFFE1A4):skin.soft(0xF6E9D6));
      text(label,left,y,right,32,13,accent,600,true);
    };
    button(edit,12,min(94,width/4),waiting?L"停止":L"修改指令");
    if(waiting)return;
    int right=width-12,span=min(92,(width-40)/4);
    if(!flags.empty()){
      button(more,right-span,right,saved?L"下一页":L"换一批",true);
      right-=span+6;
    }
    if(saved&&page!=L"1"){
      button(prev,right-span,right,L"上一页");right-=span+6;
    }
    if(!saved||!keyword.empty())button(list,right-span,right,saved?L"返回搜索":L"我的收藏");
  }
};
