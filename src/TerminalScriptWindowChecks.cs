#if CHECK
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal static partial class Checks {
    static int TerminalScriptWindowProbe(System.Windows.Application app){
      // Apply only in this standalone test process. Move the native window
      // before its first show without adding a test branch to the real dialog.
      var hidden=DependencyProperty.RegisterAttached("OffscreenPreview",typeof(bool),typeof(Checks),
        new PropertyMetadata(false,(sender,args)=>{
          if(!(bool)args.NewValue)return;
          var window=(Window)sender;
          window.PreviewGotKeyboardFocus+=(s,e)=>e.Handled=true;
          window.SourceInitialized+=(s,e)=>{
            window.WindowStartupLocation=WindowStartupLocation.Manual;
            window.Topmost=false;
            window.Left=-30000;window.Top=-30000;
          };
        }));
      var style=new Style(typeof(Window));
      style.Setters.Add(new Setter(hidden,true));
      style.Setters.Add(new Setter(UIElement.OpacityProperty,0d));
      app.Resources[typeof(Window)]=style;
      SkinUI.Apply(8);
      app.Dispatcher.BeginInvoke(new Action(async ()=>{
        int exit=1;
        try{
          const string start="Write-Output '",tail="终点🐾'";
          string script=start+new string('a',32000-start.Length-tail.Length)+tail;
          const string path=@"C:\EEVEE 示例\只读预览.ps1";
          string launcher="powershell.exe -NoProfile -File \""+path+"\"";
          async Task Check(bool canDirect,string action,TerminalChoice expected){
            using(var cancel=new CancellationTokenSource()){
              bool valid=true;
              var pending=TerminalScriptWindow.Choose(script,path,launcher,canDirect,()=>valid,cancel.Token);
              var dialog=app.Windows.Cast<Window>().Single(w=>w.FindName("TerminalScriptBody")!=null);
              try{
                dialog.UpdateLayout();
                Button Find(string name)=>dialog.FindName("TerminalScript"+name) as Button;
                if(action=="Close"){
                  var body=(TextBox)dialog.FindName("TerminalScriptBody");
                  body.SelectAll();
                  Assert(!pending.IsCompleted&&!dialog.ShowActivated&&!dialog.IsActive&&body.IsReadOnly&&
                    body.TextWrapping==TextWrapping.Wrap&&body.Text==script&&body.SelectedText==script&&
                    ((TextBox)dialog.FindName("TerminalScriptPath")).Text==path&&
                    ((TextBox)dialog.FindName("TerminalScriptLauncher")).Text==launcher,
                    "Terminal preview: selectable 32,000 UTF-16 units, path and launcher remain intact without activation");
                }
                Assert(Find("Save")?.IsDefault==false&&Find("Cancel")!=null&&
                  (Find("Direct")!=null)==canDirect&&Find("Direct")?.IsDefault!=true,
                  "Terminal preview: no default save or direct action, PowerShell opt-in = "+canDirect);
                if(action=="Close")dialog.Close();
                else if(action=="Token")cancel.Cancel();
                else if(action=="Stale")valid=false;
                else Find(action).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert(await Task.WhenAny(pending,Task.Delay(3000))==pending&&await pending==expected&&!dialog.IsVisible,
                  "Terminal preview: "+action+" returns "+expected+" and closes");
              }finally{if(dialog.IsVisible)dialog.Close();}
            }
          }
          await Check(false,"Close",TerminalChoice.Cancel);
          await Check(false,"Save",TerminalChoice.Save);
          await Check(true,"Direct",TerminalChoice.Direct);
          await Check(true,"Cancel",TerminalChoice.Cancel);
          await Check(true,"Token",TerminalChoice.Cancel);
          script="$shape='3D'\r\n\tWrite-Output $shape";
          await Check(false,"Cancel",TerminalChoice.Cancel);
          await Check(false,"Stale",TerminalChoice.Cancel);
          exit=0;
        }catch(Exception ex){Console.WriteLine(ex);}
        finally{app.Shutdown(exit);}
      }));
      return app.Run();
    }
  }
}
#endif
