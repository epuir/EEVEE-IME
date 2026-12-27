#pragma once
#include <cmath>

// One snapshot per candidate or command window. Pack.cs exports the desktop
// palette as 0xRRGGBB. Convert to GDI's BGR order only for text.
class PopupSkin {
  struct Palette {DWORD ink,accent,paper,wash,soft,border,selected,highlight;};
  inline static constexpr Palette colors[]={
#include "../tmp/theme/Skins.inc"
  };
  DWORD index=0;
  static COLORREF text(DWORD c){return RGB(c>>16,c>>8,c);}
public:
  // The palette index includes the mode. Portrait ids and stored SkinId do not.
  static constexpr DWORD count=_countof(colors)/2;
  static_assert(count&&_countof(colors)==2*count,"Rebuild both skin palettes with Pack.ps1");
  bool refresh(){
    auto read=[](LPCWSTR key){
      DWORD value=0,size=sizeof(value);
      return RegGetValueW(HKEY_CURRENT_USER,L"Software\\EEVEE-IME",key,RRF_RT_REG_DWORD,
                          nullptr,&value,&size)==ERROR_SUCCESS?value:0ul;
    };
    DWORD value=read(L"SkinId");
    if(value>=count)value=0;
    if(read(L"SkinDark")==1)value+=count;
    bool changed=index!=value;
    index=value;
    return changed;
  }
  DWORD id()const{return index%count;}
  bool dark()const{return index>=count;}
  int paw()const{return dark()?220+int(id()):index?210+int(id()):103;}
  COLORREF onAccent(COLORREF light=RGB(255,255,255))const{return dark()?text(colors[index].paper):light;}
  COLORREF errorText(COLORREF light)const{return dark()?RGB(255,161,148):light;}
  COLORREF successText(COLORREF light)const{return dark()?RGB(144,229,172):light;}
  // Preserve the original theme's distinct shades, including in edit previews.
  COLORREF ink(COLORREF classic=RGB(73,43,32))const{return index?text(colors[index].ink):classic;}
  COLORREF label(COLORREF classic)const{return index?text(colors[index].accent):classic;}
  COLORREF disabled()const{
    if(!index)return RGB(164,139,111);
    auto half=[](DWORD c){return (c&0xfefefe)>>1;};
    return text(half(colors[index].ink)+half(colors[index].paper));
  }
  DWORD accent(DWORD classic)const{return index?colors[index].accent:classic;}
  DWORD paper(DWORD classic=0xFFFCF5)const{return index?colors[index].paper:classic;}
  DWORD wash(DWORD classic=0xFFF8EA)const{return index?colors[index].wash:classic;}
  DWORD soft(DWORD classic)const{return index?colors[index].soft:classic;}
  DWORD border(DWORD classic=0xD4A878)const{return index?colors[index].border:classic;}
  DWORD selected(DWORD classic)const{return index?colors[index].selected:classic;}
  DWORD highlight(DWORD classic)const{return index?colors[index].highlight:classic;}
};

// Raster assets are compiled into each versioned core. The bridge is unchanged.
// Each input service caches just the sizes used on its current monitor.
class ThemeIcon {
  HICON handle=nullptr;
  int size=0,loaded=0;
public:
  ThemeIcon()=default;
  ThemeIcon(const ThemeIcon&)=delete;
  ~ThemeIcon(){if(handle)DestroyIcon(handle);}
  void draw(HDC dc,int resource,int x,int y,int side){
    if(side<=0)return;
    if(side!=size||resource!=loaded){
      if(handle)DestroyIcon(handle);
      handle=static_cast<HICON>(LoadImageW(instance,MAKEINTRESOURCEW(resource),IMAGE_ICON,side,side,0));
      size=side;loaded=resource;
    }
    if(handle)DrawIconEx(dc,x,y,handle,side,side,0,nullptr,DI_NORMAL);
  }
};

// The animation only receives elapsed times, never the spelling or context.
// Gesture samples are 32 ms apart. The second ear flick is a small rebound.
struct BuddyMotion {
  static constexpr int steps=16,earSteps=5;
  ULONGLONG earAt=0,nodAt=0,nodReady=0;
  int earSide=1,ear=0,nod=0,glint=0,run=0;
  bool firstEar=true;
  ULONGLONG lastPress=0,lastFrame=0,blinkAt=0;
  double phase=0,hz=1.18,target=1.18;
  int tail=0,lid=0;
  DWORD seed=0;
  DWORD jitter(DWORD span){
    seed=seed*1664525u+1013904223u;
    return (seed>>8)%span;
  }
  void advance(ULONGLONG now){
    if(!blinkAt){
      seed=DWORD(now)^DWORD(reinterpret_cast<UINT_PTR>(this));
      blinkAt=now+680+jitter(710);
    }
    if(!earAt){
      earSide=jitter(2)?1:-1;
      earAt=now+1500+jitter(1200);
    }
    if(now>=earAt){
      static constexpr int flick[]={1,3,5,5,4,2,1,0,1,2,1};
      auto index=(now-earAt)/32;
      if(index<_countof(flick))ear=earSide*flick[index];
      else{
        ear=0;earSide=-earSide;firstEar=false;
        earAt=now+3500+jitter(2650);
      }
    }
    if(nodAt){
      static constexpr int dip[]={0,1,3,6,8,8,6,4,2,1,0,0,0,0,0};
      static constexpr int light[]={0,0,0,0,1,2,3,4,4,3,3,2,2,1,1};
      auto index=(now-nodAt)/32;
      if(index<_countof(dip)){nod=dip[index];glint=light[index];}
      else{nod=glint=0;nodAt=0;}
    }
    if(now>=blinkAt){
      auto age=now-blinkAt;
      lid=age<30?1:age<58?2:age<121?3:age<152?2:age<186?1:0;
      if(!lid)blinkAt=now+2100+jitter(2600);
    }
    if(!lastPress)return;
    auto age=now-lastPress;
    if(age>=1000){
      tail=0;phase=0;hz=target=1.18;lastFrame=lastPress=0;
      return;
    }
    double dt=double(now-lastFrame)*.001;
    lastFrame=now;
    // Exponential smoothing preserves the phase across consecutive letters.
    hz+=(target-hz)*(1.-exp(-dt*13.));
    double fade=clamp((double(age)-260.)/740.,0.,1.);
    double strength=1.-fade*fade*(3.-2.*fade);
    phase+=dt*hz*(.38+.62*strength);
    phase-=floor(phase);
    tail=int(.5+steps*.5*(1.-cos(6.28318530718*phase))*strength);
  }
  void press(ULONGLONG now){
    advance(now);
    run=lastPress&&now-lastPress<=260?min(3,run+1):1;
    // Some short compositions get an early twitch. Never reschedule a
    // twitch already in progress, even during a long run of keystrokes.
    if(run==2&&firstEar&&earAt>now){
      firstEar=false;
      if(jitter(3)==0)earAt=min(earAt,now+45);
    }
    if(run>=3&&now>=nodReady){
      nodAt=now;nodReady=now+1320;
    }
    if(lastPress){
      if(now-lastPress>260){
        // Resume from the current angle after coasting, without snapping.
        double angle=acos(1.-2.*tail/steps)/6.28318530718;
        phase=phase>.5?1.-angle:angle;
      }
      double period=double(max<ULONGLONG>(now-lastPress,60));
      target=clamp(.72+175./period,1.05,3.2);
    }
    lastFrame=lastPress=now;
  }
  UINT delay(ULONGLONG now)const{
    auto due=min(blinkAt,earAt);
    if(lastPress||lid||nodAt||due<=now)return 32;
    return UINT(due-now);
  }
};

class BuddyLayers {
  ThemeIcon portrait,coat,head,tail[BuddyMotion::steps+1],eyes[4];
  ThemeIcon ears[2*BuddyMotion::earSteps+1],glints[5];
public:
  void draw(HDC dc,const BuddyMotion& pose,int x,int y,int size,const PopupSkin& skin={}){
    if(skin.id()){
      portrait.draw(dc,200+int(skin.id()),x,y,size);
      return;
    }
    glints[pose.glint].draw(dc,151+pose.glint,x,y,size);
    tail[pose.tail].draw(dc,110+pose.tail,x,y,size);
    coat.draw(dc,101,x,y,size);
    // The head moves over the ruff. Feet, tail and the contact shadow stay put.
    int top=y+MulDiv(size,pose.nod,256);
    ears[pose.ear+BuddyMotion::earSteps].draw(dc,145+pose.ear,x,top,size);
    head.draw(dc,134,x,top,size);
    eyes[pose.lid].draw(dc,130+pose.lid,x,top,size);
  }
};

// A short hop on the selection mark. Use elapsed time so slow frames do
// not prolong the animation, and coalesce key repeats during lift-off.
struct PawHop {
  static constexpr ULONGLONG duration=320;
  ULONGLONG start=0;
  bool active(ULONGLONG now)const{return start&&now-start<duration;}
  void press(ULONGLONG now){
    if(!start||now-start>=230)start=now;
  }
  double lift(ULONGLONG now)const{
    if(!active(now))return 0;
    double t=double(now-start)/duration;
    return t<.75?5.*t*(.75-t)/.140625:1.4*(t-.75)*(1.-t)/.015625;
  }
};

// A top-down DIB allows the rounded fills to be antialiased without starting
// GDI+ or a rendering thread in every application hosting the input method.
// Background colors below are written as 0xRRGGBB. Text still uses COLORREF.
class SkinBuffer {
  HBITMAP bitmap=nullptr;
  HGDIOBJ saved=nullptr;
  DWORD* pixels=nullptr;
  int width,height;
  static DWORD mix(DWORD a,DWORD b,int k){
    auto rb=((a&0xff00ff)*(256-k)+(b&0xff00ff)*k)>>8;
    auto g=((a&0xff00)*(256-k)+(b&0xff00)*k)>>8;
    return (rb&0xff00ff)|(g&0xff00);
  }
public:
  HDC dc=nullptr;
  const PopupSkin skin;
  SkinBuffer(HDC screen,int w,int h,PopupSkin theme={}):width(w),height(h),skin(theme){
    if(w<1||h<1)return;
    BITMAPINFO b={};b.bmiHeader.biSize=sizeof(BITMAPINFOHEADER);
    b.bmiHeader.biWidth=w;b.bmiHeader.biHeight=-h;b.bmiHeader.biPlanes=1;
    b.bmiHeader.biBitCount=32;b.bmiHeader.biCompression=BI_RGB;
    bitmap=CreateDIBSection(screen,&b,DIB_RGB_COLORS,(void**)&pixels,nullptr,0);
    if(!bitmap||!pixels)return;
    dc=CreateCompatibleDC(screen);
    if(dc)saved=SelectObject(dc,bitmap);
  }
  SkinBuffer(const SkinBuffer&)=delete;
  ~SkinBuffer(){
    if(dc){SelectObject(dc,saved);DeleteDC(dc);}
    if(bitmap)DeleteObject(bitmap);
  }
  void panel(RECT r,int radius,DWORD color,DWORD end=0){
    int w=r.right-r.left,h=r.bottom-r.top;
    if(w<=0||h<=0)return;
    radius=min(radius,min(w,h)/2);
    int left=max(0,int(r.left)),right=min(width,int(r.right));
    if(left>=right)return;
    for(int y=max(0,int(r.top));y<min(height,int(r.bottom));++y){
      DWORD ink=end?mix(color,end,(y-r.top)*256/max(1,h-1)):color;
      auto line=pixels+y*width;
      double inset=0;
      int dist=min(y-int(r.top),int(r.bottom)-1-y);
      if(dist<radius){
        double dy=radius-dist-.5;
        inset=radius-sqrt(radius*radius-dy*dy);
      }
      auto xl=r.left+int(inset),xr=r.right-int(inset);
      int fade=int((inset-int(inset))*256);
      int a=max(left,int(xl)),b=min(right,int(xr));
      if(a>=b)continue;
      if(fade&&a==xl){line[a]=mix(ink,line[a],fade);++a;}
      if(fade&&b==xr&&a<b){--b;line[b]=mix(ink,line[b],fade);}
      fill(line+a,line+b,ink);
    }
  }
};
