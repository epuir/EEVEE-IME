#if CHECK
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace EeveeIme {
  internal static partial class Checks {
    static double NightContrast(Color a,Color b){
      double Linear(byte x){
        double c=x/255d;
        return c<=.04045?c/12.92:Math.Pow((c+.055)/1.055,2.4);
      }
      double L(Color c)=>.2126*Linear(c.R)+.7152*Linear(c.G)+.0722*Linear(c.B)+.05;
      return Math.Max(L(a),L(b))/Math.Min(L(a),L(b));
    }
    static void CheckNightSkins(){
      var toggle=panel.Get<ToggleButton>("SkinNight");
      var initial=SkinUI.Current;
      var cardBrush=SkinUI.Card;
      void Toggle()=>toggle.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
      Assert(toggle.IsChecked==false&&!initial.Dark,"Skins: daylight is the original default");
      Toggle();
      Assert(toggle.IsChecked==true&&SkinUI.Current.Id==initial.Id&&SkinUI.Current.Dark&&
        SkinCatalog.Get(-1,true)==SkinCatalog.Get(0,true),"Skins: night mode preserves skin id and safe fallback");
      for(int i=0;i<SkinCatalog.Count;i++){
        Click("Skin"+i);
        panel.Window.UpdateLayout();
        var current=SkinCatalog.Get(i,true);
        var control=panel.Get<Button>("Skin"+i);
        var tile=(Border)control.Template.FindName("tile",control);
        var backgrounds=new[]{current.Paper,current.Wash,current.Soft,current.Selected,current.Highlight};
        Assert(SkinUI.Current==current&&current.Buddy==SkinCatalog.Get(i).Buddy&&
          ((LinearGradientBrush)tile.Background).GradientStops.Last().Color==current.Soft&&
          ((SolidColorBrush)panel.Get<Border>("HubSurface").Background).Color==current.Paper&&
          cardBrush.Color==current.Wash&&toggle.IsChecked==true&&
          backgrounds.All(bg=>NightContrast(current.Ink,bg)>=4.5&&NightContrast(current.Accent,bg)>=4.5)&&
          NightContrast(SkinUI.OnAccent.Color,current.Accent)>=4.5&&
          NightContrast(SkinUI.Muted.Color,current.Soft)>=4.5,
          "Skins: night gallery, artwork, live brushes and contrast "+current.Name);
      }
      Click("Skin5");Snap("skins-dark");
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="skins"){
        foreach(var page in new[]{"Home","AI","Input","Chat","Memory","Tasks","General","Terminal"}){
          Click("Nav"+page);Snap("dark-"+page);
        }
        Click("NavSkin");
        Assert(toggle.IsChecked==true,"Skins: reopening appearance preserves the lighting");
      }
      Click("Skin"+initial.Id);Toggle();
      Assert(SkinUI.Current==initial&&toggle.IsChecked==false&&cardBrush.Color==Colors.White&&
        SkinUI.OnAccent.Color==Colors.White,"Skins: restore day colors without resetting the skin");
    }
  }
}
#endif
