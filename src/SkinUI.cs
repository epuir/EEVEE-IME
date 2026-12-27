using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace EeveeIme {
  // WPF freezes application resources. XAML uses dynamic references to
  // frozen snapshots, while existing chat turns keep their mutable brushes.
  internal static class SkinUI {
    public static SkinCatalog Current { get; private set; }=SkinCatalog.Get(0);
    public static event Action Changed;
    public static readonly SolidColorBrush Ink=new SolidColorBrush(),Accent=new SolidColorBrush(),
      Muted=new SolidColorBrush(),Paper=new SolidColorBrush(),Wash=new SolidColorBrush(),
      Soft=new SolidColorBrush(),Border=new SolidColorBrush(),Selected=new SolidColorBrush(),
      Highlight=new SolidColorBrush(),Card=new SolidColorBrush(),OnAccent=new SolidColorBrush(),
      Danger=new SolidColorBrush(),Success=new SolidColorBrush(),SuccessSurface=new SolidColorBrush(),
      ConsolePaper=new SolidColorBrush(),ConsoleText=new SolidColorBrush();
    static bool ready;
    static Color Mix(Color from,Color to,int percent){
      byte Channel(byte a,byte b)=>(byte)((a*(100-percent)+b*percent)/100);
      return Color.FromRgb(Channel(from.R,to.R),Channel(from.G,to.G),Channel(from.B,to.B));
    }
    public static void Apply(int id,bool dark=false){
      var skin=SkinCatalog.Get(id,dark);
      if(ready&&skin==Current)return;
      var resources=Application.Current.Resources;
      void Set(string name,SolidColorBrush brush,Color color){
        brush.Color=color;
        resources[name]=new SolidColorBrush(color);
      }
      var c=skin.Ink;
      Set("Muted",Muted,Mix(c,dark?skin.Paper:Colors.White,20));
      Set("OnAccent",OnAccent,dark?skin.Paper:Colors.White);
      Set("Card",Card,dark?skin.Wash:Colors.White);
      Set("Danger",Danger,dark?Color.FromRgb(255,161,151):Color.FromRgb(165,60,40));
      Set("Success",Success,dark?Color.FromRgb(151,230,188):Color.FromRgb(49,102,65));
      Set("SuccessSurface",SuccessSurface,dark?Color.FromRgb(30,57,50):Color.FromRgb(233,239,223));
      Set("ConsolePaper",ConsolePaper,dark?Mix(skin.Paper,Colors.Black,34):skin.Ink);
      Set("ConsoleText",ConsoleText,dark?skin.Ink:Colors.White);
      Set("Ink",Ink,c);Set("Accent",Accent,skin.Accent);
      Set("Paper",Paper,skin.Paper);Set("Wash",Wash,skin.Wash);Set("Soft",Soft,skin.Soft);
      Set("Line",Border,skin.Border);Set("Selected",Selected,skin.Selected);Set("Highlight",Highlight,skin.Highlight);
      resources["SkinHeader"]=new LinearGradientBrush(skin.Selected,skin.Wash,0);
      Color Light(Color v,int weight)=>Color.FromRgb((byte)(255-(255-v.R)*weight/100),
        (byte)(255-(255-v.G)*weight/100),(byte)(255-(255-v.B)*weight/100));
      resources["HubCanvas"]=new SolidColorBrush(dark?skin.Paper:Colors.White);
      resources["HubRule"]=new SolidColorBrush(dark?Mix(skin.Paper,skin.Ink,16):Light(skin.Ink,13));
      resources["HubSide"]=dark?new LinearGradientBrush(skin.Wash,Mix(skin.Wash,skin.Paper,52),90):
        new LinearGradientBrush(Light(skin.Soft,68),Light(skin.Soft,28),90);
      resources["HubSky"]=dark?new LinearGradientBrush(skin.Wash,skin.Selected,-12):
        new LinearGradientBrush(Light(skin.Soft,66),Light(skin.Border,57),-12);
      resources["HubCloud"]=new SolidColorBrush(dark?skin.Border:Colors.White);
      resources["SkinBuddy"]=skin.Buddy;
      resources["SkinIcon"]=skin.Id==0?EeveeArt.Face:skin.Buddy;
      resources["SkinPaw"]=skin.Id==0?EeveeArt.PawPrint:EeveeArt.PawFor(skin.Accent);
      Current=skin;ready=true;
      Changed?.Invoke();
    }

    public static Image Mascot(double size,double gap){
      var image=new Image{Width=size,Height=size,Margin=new Thickness(0,0,gap,0)};
      image.SetResourceReference(Image.SourceProperty,"SkinBuddy");
      return image;
    }
  }

  internal partial class PanelApp {
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern bool PostMessage(IntPtr hwnd,uint message,IntPtr wparam,IntPtr lparam);

    void InitSkins(){
      On("SkinBack",CloseSkins);
      Get<ToggleButton>("SkinNight").Click+=(s,e)=>SelectSkin(SkinUI.Current.Id,!SkinUI.Current.Dark);
      var limit=Math.Max(180,SystemParameters.WorkArea.Height-186);
      Get<ScrollViewer>("SkinPage").MaxHeight=limit;
    }
    void OpenSkins(){
      var cards=Get<UniformGrid>("SkinCards");
      if(cards.Children.Count==0){
        var template=(ControlTemplate)Window.FindResource("SkinCard");
        for(int i=0;i<SkinCatalog.Count;i++){
          int id=i;
          var card=new Button{
            Name="Skin"+i,Template=template,Focusable=true,
            Margin=new Thickness(5),Height=132,ToolTip="使用"+SkinCatalog.Get(id).Name+"皮肤"
          };
          InputMethod.SetIsInputMethodEnabled(card,false);
          card.Click+=(s,e)=>SelectSkin(id,SkinUI.Current.Dark);
          Window.RegisterName(card.Name,card);
          cards.Children.Add(card);
        }
      }
      Page("SkinPage");
      MarkSkin();
      B("Skin"+SkinUI.Current.Id).Focus();
    }
    void MarkSkin(){
      var skin=SkinUI.Current;
      Get<ToggleButton>("SkinNight").IsChecked=skin.Dark;
      Label("SkinStatus").Text="当前 · "+skin.Name+(skin.Id==0?"   随打字互动":"   静态插画");
      for(int i=0;i<SkinCatalog.Count;i++){
        var card=B("Skin"+i);bool selected=i==skin.Id;
        var item=SkinCatalog.Get(i,skin.Dark);
        card.DataContext=new {
          item.Name,item.Element,item.Buddy,
          TextColor=new SolidColorBrush(item.Ink),Tint=new SolidColorBrush(item.Accent),
          Badge=new SolidColorBrush(item.Soft),Line=new SolidColorBrush(item.Border),
          Glow=new SolidColorBrush(item.Dark?item.Border:Colors.White),
          Surface=new LinearGradientBrush(item.Dark?item.Wash:item.Paper,item.Soft,90)
        };
        card.Tag=selected?"Current":null;
        AutomationProperties.SetName(card,item.Name+(selected?"，当前皮肤":""));
      }
    }
    void CloseSkins(){GoHub("HomePage");}
    void SelectSkin(int id,bool dark){
#if !CHECK
      if(system){
        try{
          using(var options=Registry.CurrentUser.CreateSubKey(ImeOptions)){
            if(dark!=SkinUI.Current.Dark)options.SetValue("SkinDark",dark?1:0,RegistryValueKind.DWord);
            else options.SetValue("SkinId",id,RegistryValueKind.DWord);
          }
        }catch(Exception ex)when(ex is UnauthorizedAccessException||ex is System.IO.IOException||
                                ex is System.Security.SecurityException){
          MarkSkin();Label("SkinStatus").Text="外观无法保存，请稍后再试";return;
        }
        // TSF windows only re-read this user's choice. Never block on a host.
        uint message=RegisterWindowMessage("EEVEE.SkinChanged.v1");
        if(message!=0)PostMessage(new IntPtr(0xffff),message,IntPtr.Zero,IntPtr.Zero);
      }
#endif
      SkinUI.Apply(id,dark);
#if !CHECK
      if(system)effects.SyncAppearance();
#endif
      MarkSkin();
    }
  }
}
