#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Collections.Generic;
namespace EeveeIme{
  internal static partial class Checks{
    static PanelApp panel;
    static string where=Environment.GetEnvironmentVariable("EEVEE_CHECK_DIR")??Path.GetTempPath();
    static string folder=Path.Combine(where,Guid.NewGuid().ToString("N"));
    static TextBox Box(string name)=>panel.Get<TextBox>(name);
    static ListBox List=>panel.Get<ListBox>("Options");
    static void Assert(bool ok,string msg){if(!ok)throw new Exception(msg);Console.WriteLine("OK "+msg);}
    static void Click(string name){panel.Get<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
    static void Snap(string name){
      var w=panel.Window;w.UpdateLayout();
      int width=(int)Math.Ceiling(w.ActualWidth),height=(int)Math.Ceiling(w.ActualHeight);
      var bmp=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
      bmp.Render(w);
      var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(bmp));
      using(var stream=File.Create(Path.Combine(where,name+".png")))enc.Save(stream);
    }
    static async Task<string> Result(){
      for(int i=0;i<200&&(!panel.Get<Button>("Confirm").IsEnabled||List.SelectedItem==null);i++)await Task.Delay(20);
      return (List.SelectedItem as Candidate)?.Text;
    }
    static async Task Test(string input,string expected){
      Box("Keys").Text=input;
      var text=await Result();
      Assert(text==expected,input+" = "+text+" (expected "+expected+")");
    }
    public static int Run(Application app){
      Console.OutputEncoding=new System.Text.UTF8Encoding(false);
      app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="broker"){
        if(Environment.GetEnvironmentVariable("EEVEE_REAL")=="1")ModelService.Folder=Environment.GetEnvironmentVariable("EEVEE_LLM_DIR");
        panel=new PanelApp(folder,false);app.MainWindow=panel.Window;
        new WindowInteropHelper(panel.Window).EnsureHandle();
        panel.StartIme();
        var runTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};int life=90;
        runTimer.Tick+=(s,e)=>{
          if(--life<=0||File.Exists(Path.Combine(where,"stop.test"))){
            runTimer.Stop();panel.Window.Close();app.Shutdown();
          }
        };
        runTimer.Start();return app.Run();
      }
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="select"){
        var box=new TextBox{Text="We meet at noon.",Margin=new Thickness(10),FontSize=18};
        var test=new Window{Title="EEVEE输入法 · 选区验证",Width=300,Height=103,Left=45,Top=96,WindowStartupLocation=WindowStartupLocation.Manual,Content=box,ShowActivated=false};
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(42)};
        timer.Tick+=(s,e)=>{timer.Stop();test.Close();};
        test.Closed+=(s,e)=>app.Shutdown();timer.Start();
        return app.Run(test);
      }
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="reader"){
        var p=ModelProfile.Preset(0);p.Secret="only-fake-test-key";p.Save(folder);
        panel=new PanelApp(folder,true);
        var mock=new SimulatedAPI();panel.TestService(new ModelService(mock));
        var window=panel.Window;window.Title="EEVEE输入法 · 划词验证";window.ShowActivated=false;
        window.WindowStartupLocation=WindowStartupLocation.Manual;window.Left=54;window.Top=115;
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(42)};
        timer.Tick+=(s,e)=>{timer.Stop();window.Close();};
        window.Closed+=(s,e)=>app.Shutdown();
        window.ContentRendered+=(s,e)=>{
          if(timer.IsEnabled)return;
          Console.WriteLine(panel.Get<TextBlock>("Note").Text);
          timer.Start();window.Hide();
          window.IsVisibleChanged+=async(sender,evt)=>{
            if(!window.IsVisible)return;
            await Task.Delay(550);
            Console.WriteLine("Selected="+(Box("SourceText").Text=="We meet at noon.")+" Requests="+mock.calls+" Output="+(Box("TranslationText").Text.Length>0));
            window.Close();
          };
        };
        return app.Run(window);
      }
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="delivery"){
        panel=new PanelApp(folder,true);
        var ui=panel.Window;
        ui.ShowActivated=false;
        ui.Title="EEVEE输入法 · 正在验证";
        ui.WindowStartupLocation=WindowStartupLocation.Manual;
        ui.Left=64;ui.Top=64;
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(45)};
        timer.Tick+=(s,e)=>{timer.Stop();ui.Close();};
        ui.Closed+=(s,e)=>app.Shutdown();
        ui.ContentRendered+=(s,e)=>{
          if(timer.IsEnabled)return;
          timer.Start();
          Console.WriteLine(panel.Get<TextBlock>("Shortcut").Text);
          ui.Hide();
          ui.IsVisibleChanged+=async(sender,evt)=>{
            if(!ui.IsVisible||!timer.IsEnabled)return;
            await Task.Delay(80);
            string note=panel.Get<TextBlock>("Note").Text;
            if(note!="回填目标   JyReceive"){Console.WriteLine("Unexpected target. Aborting.");ui.Close();return;}
            Box("Keys").Text="wbzdzmb";
            if(await Result()!="我不知道怎么办"){Console.WriteLine("Candidate failed");ui.Close();return;}
            Console.WriteLine("OK selected for own receiver");
            Click("Confirm");
            await Task.Delay(850);
            Console.WriteLine(ui.IsVisible?"Fallback":"Sent");
            ui.Close();
          };
        };
        return app.Run(ui);
      }
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="verify"){
        var box=new TextBox{FontSize=17,Margin=new Thickness(6)};
        var message=new TextBlock{Text="回填测试中，完成后自动关闭",Margin=new Thickness(6)};
        var content=new StackPanel();content.Children.Add(message);content.Children.Add(box);
        var test=new Window{Content=content,ShowActivated=false,Width=284,Height=121,WindowStartupLocation=WindowStartupLocation.Manual,Left=64,Top=64,Title="EEVEE输入法 · 接收验证"};
        test.Activated+=(s,e)=>box.Focus();
        test.Closed+=(s,e)=>app.Shutdown();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(45)};
        timer.Tick+=(s,e)=>{timer.Stop();test.Close();};timer.Start();
        box.TextChanged+=async(s,e)=>{
          if(!box.Text.Contains("我不知道怎么办"))return;
          await Task.Delay(100);
          Console.WriteLine(box.Text.EndsWith("我不知道怎么办")?"OK received exact Chinese ending":"Wrong ending");test.Close();
        };
        return app.Run(test);
      }
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="1"){
        var input=new TextBox{FontSize=19,Margin=new Thickness(12),VerticalContentAlignment=VerticalAlignment.Center};

        var test=new Window{Content=input,Width=380,Height=106,WindowStartupLocation=WindowStartupLocation.Manual,Left=64,Top=64,Title="EEVEE输入法 · 独立输入测试"};
        test.Loaded+=(s,e)=>input.Focus();
        test.Closed+=(s,e)=>app.Shutdown();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(180)};
        timer.Tick+=(s,e)=>{timer.Stop();test.Close();};timer.Start();
        return app.Run(test);
      }
      panel=new PanelApp(folder,false);
      var w=panel.Window;
      w.WindowStartupLocation=WindowStartupLocation.Manual;w.Left=-5000;w.Top=-2500;w.ShowActivated=false;
      w.ContentRendered+=async(s,e)=>{
        try{
          for(int i=0;i<100&&panel.Get<TextBlock>("EngineState").Text=="加载中";i++)await Task.Delay(30);
          Assert(panel.Get<TextBlock>("EngineState").Text=="本地 AI","AI loaded: "+panel.Get<TextBlock>("EngineState").ToolTip);
          Snap("empty");
          Click("Example1");Assert(await Result()=="今天晚上一起吃饭吗？","Example 1");Snap("one");
          Click("Example2");Assert(await Result()=="股价","Context");Snap("context");
          Box("Context").Text="打算几点见面？";await Test("8","八点可以吗？");
          Click("Example3");var personal=await Result();Assert(personal=="稍后联系","Personal "+Box("Keys").Text+" -> "+personal);
          await Test("nsmshhl","你什么时候回来");await Test("jttqzmy","今天天气怎么样");
          await Test("wbzdzmb","我不知道怎么办");
          await Test("nh,xx","你好，谢谢");
          Click("Edit");Box("NewKey").Text="jytst";Box("NewText").Text="EEVEE输入法测试";
          Click("Save");await Test("jytst","EEVEE输入法测试");
          Assert(new MemoryBook(folder).Snapshot()["jytst"]=="EEVEE输入法测试","Personal entry persisted");
          await Test("jytst?","EEVEE输入法测试？");
          Click("Book");Snap("book");Click("Back");
          Click("Pinyin");await Test("woxiangqulvyou","我想去旅游");
          Click("Initials");await Test("NS2","NS2");
          await Test("hs300","沪深300");
          await Test("kybwbgs","可以帮我办个事");
          await Test("wbzdzmb?","我不知道怎么办？");
          foreach(var code in new[]{"j","jt","jtw","jtws","jtwsy","jtwsyq","jtwsyqc","jtwsyqcf","jtwsyqcfm"}){
            Box("Keys").Text=code;await Task.Delay(12);
          }
          Assert(await Result()=="今天晚上一起吃饭吗？","Fast typing");
          Click("Help");Snap("help");Click("HelpBack");
          await Test("shlx","稍后联系");Click("Clear");
          Assert(!File.ReadAllText(Path.Combine(folder,"phrases.json")).Contains("nsmshhl"),"No automatic history");
          var book=new MemoryBook(folder);
          book.Save("jytst",null);
          Assert(!new MemoryBook(folder).Snapshot().ContainsKey("jytst"),"Personal entry deleted");
          Assert(!await Native.Insert(null,"EEVEE输入法"),"Missing destination rejected");
          var invalid=new Native.Target{Window=new WindowInteropHelper(w).Handle,Process=0};
          Assert(!await Native.Insert(invalid,"EEVEE输入法"),"Process mismatch rejected");
          Assert(!await Native.Insert(invalid,"不发送\r\n"),"Line breaks blocked");
          await CheckModels();
          w.Close();app.Shutdown(0);
        }catch(Exception ex){Console.WriteLine(ex.ToString());app.Shutdown(2);}
      };
      return app.Run(w);
    }
  }
}
#endif
