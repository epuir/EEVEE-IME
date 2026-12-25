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
      Highlight=new SolidColorBrush();
    static bool ready;
    public static void Apply(int id){
      var skin=SkinCatalog.Get(id);
      if(ready&&skin==Current)return;
      var resources=Application.Current.Resources;
      void Set(string name,SolidColorBrush brush,Color color){
        brush.Color=color;
        resources[name]=new SolidColorBrush(color);
      }
      var c=skin.Ink;
      Set("Muted",Muted,Color.FromRgb((byte)((c.R*4+255)/5),(byte)((c.G*4+255)/5),(byte)((c.B*4+255)/5)));
      Set("Ink",Ink,c);Set("Accent",Accent,skin.Accent);
      Set("Paper",Paper,skin.Paper);Set("Wash",Wash,skin.Wash);Set("Soft",Soft,skin.Soft);
      Set("Line",Border,skin.Border);Set("Selected",Selected,skin.Selected);Set("Highlight",Highlight,skin.Highlight);
      resources["SkinHeader"]=new LinearGradientBrush(skin.Selected,skin.Wash,0);
      Color Light(Color v,int weight)=>Color.FromRgb((byte)(255-(255-v.R)*weight/100),
        (byte)(255-(255-v.G)*weight/100),(byte)(255-(255-v.B)*weight/100));
      resources["HubRule"]=new SolidColorBrush(Light(skin.Ink,13));
      resources["HubSide"]=new LinearGradientBrush(Light(skin.Soft,68),Light(skin.Soft,28),90);
      resources["HubSky"]=new LinearGradientBrush(Light(skin.Soft,66),Light(skin.Border,57),-12);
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
      var limit=Math.Max(180,SystemParameters.WorkArea.Height-186);
      Get<ScrollViewer>("SkinPage").MaxHeight=limit;
    }
    void OpenSkins(){
      var cards=Get<UniformGrid>("SkinCards");
      if(cards.Children.Count==0){
        var template=(ControlTemplate)Window.FindResource("SkinCard");
        for(int i=0;i<SkinCatalog.Count;i++){
          var item=SkinCatalog.Get(i);
          var card=new Button{
            Name="Skin"+i,Template=template,Focusable=true,
            DataContext=new {
              item.Name,item.Element,item.Buddy,
              TextColor=new SolidColorBrush(item.Ink),Tint=new SolidColorBrush(item.Accent),
              Badge=new SolidColorBrush(item.Soft),Line=new SolidColorBrush(item.Border),
              Surface=new LinearGradientBrush(item.Paper,item.Soft,90)
            },
            Margin=new Thickness(5),Height=132,ToolTip="使用"+item.Name+"皮肤"
          };
          InputMethod.SetIsInputMethodEnabled(card,false);
          card.Click+=(s,e)=>SelectSkin(item);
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
      Label("SkinStatus").Text="当前 · "+skin.Name+(skin.Id==0?"   随打字互动":"   静态插画");
      for(int i=0;i<SkinCatalog.Count;i++){
        var card=B("Skin"+i);bool selected=i==skin.Id;
        card.Tag=selected?"Current":null;
        AutomationProperties.SetName(card,SkinCatalog.Get(i).Name+(selected?"，当前皮肤":""));
      }
    }
    void CloseSkins(){GoHub("HomePage");}
    void SelectSkin(SkinCatalog item){
#if !CHECK
      if(system){
        try{
          using(var options=Registry.CurrentUser.CreateSubKey(ImeOptions))
            options.SetValue("SkinId",item.Id,RegistryValueKind.DWord);
        }catch(Exception ex)when(ex is UnauthorizedAccessException||ex is System.IO.IOException||
                                ex is System.Security.SecurityException){
          Label("SkinStatus").Text="皮肤无法保存，请稍后再试";return;
        }
        // TSF windows only re-read this user's choice. Never block on a host.
        uint message=RegisterWindowMessage("EEVEE.SkinChanged.v1");
        if(message!=0)PostMessage(new IntPtr(0xffff),message,IntPtr.Zero,IntPtr.Zero);
      }
#endif
      SkinUI.Apply(item.Id);
      MarkSkin();
    }
  }
}
