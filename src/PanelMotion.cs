using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace EeveeIme {
  // Independent local reactions for the main panel and each chat.
  internal sealed class PanelMotion {
    public static bool Talk=true;
    readonly FrameworkElement heading,callout;
    readonly TextBlock line;
    readonly DispatcherTimer quiet=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2.6)};
    readonly Stopwatch cooldown=Stopwatch.StartNew();
    bool hasSpoken;
    int streak;
    long lastTyped=-1000;
    public void Say(params string[] variants){
      if(!Talk||!window.IsVisible||window.WindowState==WindowState.Minimized||
         (hasSpoken&&cooldown.ElapsedMilliseconds<3200))return;
      int index=random.Next(variants.Length);
      if(line.Text==variants[index])index=(index+1)%variants.Length;
      line.Text=variants[index];
      heading.Visibility=Visibility.Hidden;callout.Visibility=Visibility.Visible;
      quiet.Start();hasSpoken=true;cooldown.Restart();lastTyped=-1000;streak=0;
      if(time.IsRunning){
        nodAt=time.ElapsedMilliseconds;nodReady=nodAt+1320;Render();
      }
    }
    public void Hush(){
      quiet.Stop();heading.Visibility=Visibility.Visible;callout.Visibility=Visibility.Hidden;
    }
    public void Browse(){Say("这条呢？","跟上啦！","我也看看","慢慢挑呀");}
    readonly Window window;
    readonly Image logo,example;
    readonly TextBox keys;
    readonly DispatcherTimer timer=new DispatcherTimer(DispatcherPriority.Background);
    readonly Stopwatch time=new Stopwatch();
    readonly Random random=new Random();
    // Cache individual layers, not every combination of the five moving parts.
    readonly DrawingImage[] tails=new DrawingImage[EeveeArt.Steps+1],eyes=new DrawingImage[4],
      ears=new DrawingImage[2*EeveeArt.EarSteps+1],stars=new DrawingImage[5],heads=new DrawingImage[4];
    readonly DrawingGroup scene=new DrawingGroup();
    readonly DrawingImage character;
    DrawingImage coat,head;
    static readonly int[] flick={1,3,5,5,4,2,1,0,1,2,1};
    static readonly int[] dip={0,1,3,6,8,8,6,4,2,1,0,0,0,0,0};
    static readonly int[] light={0,0,0,0,1,2,3,4,4,3,3,2,2,1,1};
    int ear,earSide,nod,glint,run;
    long last=-1,frame,blink,earAt,nodAt=-1,nodReady;
    bool firstEar;
    double phase,hz=1.18,target=1.18;
    int tail,lid;
    public PanelMotion(Window w,TextBox input,Image header,Image empty,OwnerMemory owner){
      window=w;keys=input;logo=header;example=empty;
      heading=(FrameworkElement)w.FindName("BuddyHeading");
      callout=(FrameworkElement)w.FindName("BuddyCallout");
      line=(TextBlock)w.FindName("BuddyLine");
      quiet.Tick+=(s,e)=>Hush();
      heads[0]=EeveeArt.Face;character=new DrawingImage(scene);
      SkinUI.Changed+=Reset;
      Reset();
      timer.Tick+=(s,e)=>Render();
      window.IsVisibleChanged+=(s,e)=>Reset();
      window.IsVisibleChanged+=(s,e)=>{
        if(!Talk||!window.IsVisible)return;
        string greeting=owner.Greeting();
        if(greeting!=null)Say(greeting);
      };
      window.StateChanged+=(s,e)=>Reset();
      window.Closed+=(s,e)=>{SkinUI.Changed-=Reset;quiet.Stop();timer.Stop();time.Stop();};
      keys.TextChanged+=(s,e)=>{
        if(keys.Text.Length==0){streak=0;last=-1;tail=0;phase=0;Render();return;}
        if(Talk&&keys.IsKeyboardFocused){
          long tick=cooldown.ElapsedMilliseconds;
          streak=tick-lastTyped<260?streak+1:1;lastTyped=tick;
          if(streak==5)Say("耳朵要飞啦","尾巴跟不上啦","好快的爪子！");
          else if(keys.Text.Length==3&&streak<3)Say("我在听呀","慢慢来呀","嗯嗯，继续");
        }
        if(!time.IsRunning)return;
        long now=time.ElapsedMilliseconds;
        Advance(now);
        run=last>=0&&now-last<=260?Math.Min(run+1,3):1;
        if(run==2&&firstEar&&earAt>now){
          firstEar=false;
          if(random.Next(3)==0)earAt=Math.Min(earAt,now+45);
        }
        if(run>=3&&now>=nodReady){nodAt=now;nodReady=now+1320;}
        if(last>=0){
          if(now-last>260){
            double angle=Math.Acos(1-2.0*tail/EeveeArt.Steps)/(2*Math.PI);
            phase=phase>.5?1-angle:angle;
          }
          target=Math.Min(3.2,Math.Max(1.05,.72+175.0/Math.Max(now-last,60)));
        }
        frame=last=now;Render();
      };
    }
    void Reset(){
      timer.Stop();time.Reset();last=-1;phase=0;hz=target=1.18;lid=tail=0;
      ear=nod=glint=run=0;nodAt=-1;nodReady=0;firstEar=true;
      earAt=random.Next(1500,2700);earSide=random.Next(2)==0?-1:1;
      Hush();streak=0;
      var skin=SkinUI.Current;
      logo.Source=example==null||skin.Id!=0?skin.Buddy:heads[0];
      if(example!=null)example.Source=skin.Buddy;
      if(skin.Id!=0)return;
      if(!window.IsVisible||window.WindowState==WindowState.Minimized||!SystemParameters.ClientAreaAnimation)return;
      blink=random.Next(680,1390);time.Start();Render();
    }
    void Advance(long now){
      if(now>=blink){
        long elapsed=now-blink;
        lid=elapsed<30?1:elapsed<58?2:elapsed<121?3:elapsed<152?2:elapsed<186?1:0;
        if(lid==0)blink=now+random.Next(2100,4700);
      }
      if(now>=earAt){
        long i=(now-earAt)/32;
        if(i<flick.Length)ear=earSide*flick[i];
        else{ear=0;earSide=-earSide;firstEar=false;earAt=now+random.Next(3500,6150);}
      }
      if(nodAt>=0){
        long i=(now-nodAt)/32;
        if(i<dip.Length){nod=dip[i];glint=light[i];}
        else{nod=glint=0;nodAt=-1;}
      }
      if(last<0)return;
      long age=now-last;
      if(age>=1000){last=-1;tail=0;phase=0;hz=target=1.18;return;}
      double dt=(now-frame)*.001;frame=now;
      hz+=(target-hz)*(1-Math.Exp(-13*dt));
      double fade=Math.Max(0,(age-260.0)/740.0);
      double strength=1-fade*fade*(3-2*fade);
      phase=(phase+dt*hz*(.38+.62*strength))%1;
      tail=(int)(.5+EeveeArt.Steps*.5*(1-Math.Cos(2*Math.PI*phase))*strength);
    }
    void Render(){
      timer.Stop();
      if(!time.IsRunning)return;
      if(!SystemParameters.ClientAreaAnimation){Reset();return;}
      long now=time.ElapsedMilliseconds;Advance(now);
      int side=ear+EeveeArt.EarSteps;
      if(coat==null){coat=EeveeArt.Make("Coat");head=EeveeArt.Make("Head");}
      if(tails[tail]==null)tails[tail]=EeveeArt.Make("Sweep",tail);
      if(ears[side]==null)ears[side]=EeveeArt.Make("Ears",ear);
      if(stars[glint]==null)stars[glint]=EeveeArt.Make("Glints",glint);
      if(eyes[lid]==null)eyes[lid]=EeveeArt.Make("Gaze",0,lid);
      if(heads[lid]==null)heads[lid]=EeveeArt.Make("Face",0,lid);
      var box=new Rect(0,0,256,256);
      using(var d=scene.Open()){
        d.PushClip(new RectangleGeometry(box));
        d.DrawImage(stars[glint],box);d.DrawImage(tails[tail],box);d.DrawImage(coat,box);
        box.Y=nod;
        d.DrawImage(ears[side],box);d.DrawImage(head,box);d.DrawImage(eyes[lid],box);
        d.Pop();
      }
      if(example!=null)example.Source=character;
      logo.Source=example==null||!example.IsVisible||quiet.IsEnabled||(keys.Text.Length>0&&keys.IsVisible)?character:heads[lid];
      long next=Math.Min(blink,earAt);
      timer.Interval=TimeSpan.FromMilliseconds(last>=0||lid!=0||nodAt>=0||next<=now?32:next-now);
      timer.Start();
    }
  }
}
