#if CHECK
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace EeveeIme {
  internal static partial class Checks {
    static void CheckCommandLength(){
      Assert(PanelApp.ReadCommandLimit(16000)==16000&&PanelApp.ReadCommandLimit(null)==8000&&
        PanelApp.ReadCommandLimit(511)==8000&&PanelApp.ReadCommandLimit(200001)==8000&&
        PanelApp.ReadCommandLimit(200000)==200000&&PanelApp.ReadCommandLimit(32001)==32001&&
        PanelApp.ReadCommandLimit("9000")==8000,"Command length: valid registry DWORD or safe default");
      Click("ModelMenu");panel.Window.UpdateLayout();
      var input=Box("CommandLength");
      var hint=panel.Get<TextBlock>("CommandLengthHint");
      void Enter(){
        var press=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(input),0,Key.Return){
          RoutedEvent=Keyboard.PreviewKeyDownEvent};
        input.RaiseEvent(press);
        Assert(press.Handled,"Command length: Enter is handled inside the field");
      }
      try{
        Assert(input.IsVisible&&input.ActualWidth>=75&&input.Text=="8000"&&panel.CommandLimit==8000,
          "Command length: default setting visible in model panel");
        input.Text="32000";
        Assert(panel.CommandLimit==8000,"Command length: a draft does not change the active cap");
        Enter();
        Assert(panel.CommandLimit==32000&&hint.Text.Contains("终端")&&hint.Text.Contains("32000")&&hint.Text.Contains("CMD"),
          "Command length: terminal and Cocos share the upper bound, CMD keeps its own single-line limit");
        input.Text="200000";Enter();
        Assert(panel.CommandLimit==200000&&hint.Text.Contains("200000")&&hint.Text.Contains("32000"),
          "Command length: managed limit independent of the direct Cocos budget");
        Snap("command-length");
        foreach(var invalid in new[]{"","-1","512.0","511","200001","999999","xx"}){
          input.Text=invalid;
          input.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice,0,input,null){
            RoutedEvent=Keyboard.LostKeyboardFocusEvent});
          Assert(panel.CommandLimit==200000&&input.Text=="200000","Command length: reject invalid value "+invalid);
        }
        input.Text="512";
        input.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice,0,input,null){
          RoutedEvent=Keyboard.LostKeyboardFocusEvent});
        Assert(panel.CommandLimit==512&&hint.Text.Contains("512"),"Command length: blur accepts minimum");
      }finally{
        Click("ResetCommandLength");Click("SettingsBack");
      }
      Assert(input.Text=="8000"&&panel.CommandLimit==8000,"Command length: reset immediately restores 8000");
    }
  }
}
#endif
