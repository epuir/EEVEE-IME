#if CHECK
using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Controls;
using System.Windows.Input;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.IO;
using System.Diagnostics;

namespace EeveeIme {
  internal partial class PanelApp {
    internal EffectHub TestHub=>effects;
    internal Task<string> ProposeEffect(string host,string prompt,string owner,CancellationToken ct){
      if(!profile.Codex()||taskBook.Snapshot().Enabled)throw new InvalidOperationException("isolated Codex profile required");
      return WriteFromPrompt("i\t"+prompt+"\t\ts",ct,appName:host,owner:owner,field:FieldKind.Text,
        fieldKey:"test-"+owner,chat:new Discussion{CanChoose=true,CanDescribe=true},nativeText:true,terminalClient:true);
    }
    internal void TestTaskListener(){
      Environment.SetEnvironmentVariable("EEVEE_TEST_INSTANCE",Guid.NewGuid().ToString("N"));
      pipeName=TaskPipe();
      Task.Run(()=>AcceptRequests(stopPipes.Token,false));
    }
    internal string ValidatedReceipt(string command,string shell){
      // Never pass a model-generated command to the test shell. Rebuild a fixed
      // local launcher for a ticket already registered by the typed planner.
      var ticket=taskTickets.SingleOrDefault(t=>TaskLauncher(shell,t.Text)==command);
      if(ticket==null)throw new InvalidOperationException("No approved typed task ticket for this command.");
      return ticket.Text;
    }
    internal string TestReceipt(EffectPlan plan,string shell){
      return ValidatedReceipt(RegisterTask(plan,shell,512,CancellationToken.None),shell);
    }
    internal string TestRedeem(string text)=>RedeemTask(text,CancellationToken.None);
  }
  internal static partial class Checks {
    internal static TerminalCenter OffscreenTasks(EffectHub hub)=>new TerminalCenter(hub){
      WindowStartupLocation=WindowStartupLocation.Manual,Left=-5000,Top=-2500,ShowActivated=false,ShowInTaskbar=false};
    static void TapTaskButton(TerminalCenter win,string name){
      var button=(Button)win.FindName(name);
      if(!button.IsVisible||!button.IsEnabled)throw new Exception("Task button unavailable: "+name);
      button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      win.UpdateLayout();
    }
    // Exercise WPF input routing locally. Never inject global keys, capture the
    // desktop or alter the user's clipboard to test screenshot/copy shortcuts.
    static bool TaskKey(Window win,Key key){
      var stroke=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(win),0,key){
        RoutedEvent=Keyboard.PreviewKeyDownEvent};
      win.RaiseEvent(stroke);
      if(!stroke.Handled&&win.IsVisible){
        stroke.RoutedEvent=Keyboard.KeyDownEvent;
        win.RaiseEvent(stroke);
      }
      return stroke.Handled;
    }
    // SetKeyboardState changes only this isolated test thread's key state.
    // No global input, clipboard writes or desktop capture.
    [DllImport("user32.dll")]static extern bool GetKeyboardState([Out]byte[] state);
    [DllImport("user32.dll")]static extern bool SetKeyboardState(byte[] state);
    static void CheckTaskShortcut(Window win,Key key,ModifierKeys modifiers){
      var original=new byte[256];
      if(!GetKeyboardState(original))throw new Exception("Unable to save test modifiers");
      var local=new byte[256];
      if(modifiers.HasFlag(ModifierKeys.Control))local[0x11]=local[0xA2]=128;
      if(modifiers.HasFlag(ModifierKeys.Shift))local[0x10]=local[0xA0]=128;
      if(modifiers.HasFlag(ModifierKeys.Windows))local[0x5B]=128;
      try{
        if(!SetKeyboardState(local))throw new Exception("Unable to set test modifiers");
        // WPF omits the Windows key from Keyboard.Modifiers on this runtime.
        var observed=Keyboard.Modifiers;
        if(Keyboard.IsKeyDown(Key.LWin))observed|=ModifierKeys.Windows;
        bool handled=TaskKey(win,key);
        if(handled||observed!=modifiers)
          throw new Exception("Shortcut "+modifiers+"+"+key+" observed="+observed+" handled="+handled);
      }finally{SetKeyboardState(original);}
    }
    static void CheckTaskWindowLifetime(TerminalCenter win,EffectHub hub){
      var live=hub.Snapshot();
      var views=live.Where(t=>!t.Music&&!t.Script).Select(t=>hub.View(t.Id)).ToArray();
      bool Intact()=>live.SequenceEqual(hub.Snapshot())&&views.All(v=>v.Count>0);
      foreach(var name in new[]{"Stop","StopAll"}){
        var button=(Button)win.FindName(name);
        Assert(!button.Focusable&&!button.IsTabStop&&!button.IsDefault&&!button.IsCancel,
          "Tasks: "+name+" cannot receive focus or act as the Enter/Esc button");
      }
      CheckTaskShortcut(win,Key.A,ModifierKeys.Control|ModifierKeys.Shift);
      CheckTaskShortcut(win,Key.S,ModifierKeys.Windows|ModifierKeys.Shift);
      CheckTaskShortcut(win,Key.C,ModifierKeys.Control);
      CheckTaskShortcut(win,Key.V,ModifierKeys.Control);
      Assert(Intact(),
        "Tasks: Ctrl+Shift+A, Win+Shift+S, Ctrl+C and Ctrl+V pass through without affecting tasks");
      foreach(var key in new[]{Key.PrintScreen,Key.Delete,Key.Enter,Key.Space})TaskKey(win,key);
      win.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice,0,win,null){
        RoutedEvent=Keyboard.LostKeyboardFocusEvent});
      win.WindowState=WindowState.Minimized;
      Assert(Intact(),"Tasks: screenshot, copy/paste key events, focus loss and minimize preserve live instances");
      win.WindowState=WindowState.Normal;
      TaskKey(win,Key.Escape);
      Assert(Intact(),"Tasks: Esc does not close or pause a task");
      if(win.IsVisible)win.Close();
      Assert(hub.Busy&&Intact(),"Tasks: closing the management window preserves all live instances");
    }
    static void CheckEffectPanelExit(){
      var app=new PanelApp(Path.Combine(folder,"task-exit"),false);
      var hub=app.TestHub;
      var w=app.Window;
      bool closed=false;
      w.Closed+=(s,e)=>closed=true;
      try{
        w.WindowStartupLocation=WindowStartupLocation.Manual;w.Left=-5000;w.Top=-2500;
        w.ShowActivated=false;w.ShowInTaskbar=false;w.PreviewGotKeyboardFocus+=(s,e)=>e.Handled=true;
        w.Show();
        var plan=EffectPlan.Parse("start stars","CMD",hub.Snapshot());
        Assert(hub.Apply(plan)==null,"Tasks: isolated backend started an effect");
        w.Close();
        Assert(!closed&&app.RunningEffects&&hub.Snapshot().Single()==plan.After,
          "Tasks: closing the input panel cannot terminate a live task or its backend");
      }finally{
        if(!closed){hub.CloseAllTasks();w.Close();}
      }
      Assert(closed,"Tasks: backend can exit normally after manual task closure");
    }
    static void DrawTaskCenter(TerminalCenter view,string name){
      view.UpdateLayout();
      var frame=new RenderTargetBitmap((int)view.ActualWidth,(int)view.ActualHeight,96,96,PixelFormats.Pbgra32);
      frame.Render(view);
      var png=new PngBitmapEncoder();
      png.Frames.Add(BitmapFrame.Create(frame));
      using(var output=File.Create(Path.Combine(where,name+".png")))png.Save(output);
    }
    static void CheckEffects(){
      var hub=panel.TestHub;
      EffectPlan Parse(string body)=>EffectPlan.Parse(body,"CMD",hub.Snapshot());
      bool Invalid(string body){
        try{Parse(body);return false;}
        catch(InvalidOperationException){return true;}
      }
      var win=OffscreenTasks(hub);
      try{
        win.Show();DrawTaskCenter(win,"task-empty");
        Assert(new[]{"start snow;calc","start snow\nstop","start snow color=#bad","start snow speed=0",
          "start snow speed=1 speed=2","start music path=c:\\temp","pause 1","start snow density=NaN",
          "start snow source=fake","set unknown pile=on","start snow density=5","start music speed=1",
          "start snow | echo"}.All(Invalid),"Tasks: rejects injected syntax, arbitrary files, bad values and missing IDs");
        var snow=Parse("start snow wind=-0.5 color=#AAddee");
        Window[] hosts;
        using(var screens=new TaskParticles()){
          screens.Apply(snow.After);
          screens.Show();
          Assert(screens.Count>0,"Tasks: real desktop windows pass no-activation and click-through style checks at zero opacity");
          hosts=screens.Hosts;
          foreach(var host in hosts){TaskKey(host,Key.Escape);host.Close();}
          Assert(hosts.Length>0&&hosts.All(h=>h.IsVisible)&&screens.Count>0,
            "Tasks: Esc and direct overlay close requests leave every monitor active");
        }
        Assert(hosts.All(h=>!h.IsVisible),"Tasks: disposing the owner releases all overlay windows");
        var cmd=panel.TestReceipt(snow,"CMD");
        Assert(!hub.Recent()[0].Executed&&hub.Recent()[0].Origin=="CMD","Tasks: generated launcher is visible in recent before its receipt");
        Assert(hub.Snapshot().Length==0&&panel.TestRedeem(cmd+"x")!=null&&hub.Snapshot().Length==0,
          "Tasks: preview and tampering cannot run effects");
        Assert(panel.TestRedeem(cmd)==null&&panel.TestRedeem(cmd)!=null&&hub.Snapshot().Length==1,
          "Tasks: receipt runs once only");
        var a=hub.Snapshot().Single();
        var view=hub.View(a.Id);
        view.Advance(8);
        Assert(view.Count>0&&view.Deposit==0,"Tasks: no accumulation until requested");
        Assert(Invalid("stop "+a.Id)&&Invalid("STOP "+a.Id)&&Invalid("stop all")&&
          hub.Control(a,"stop")!=null&&hub.Snapshot().Single()==a,
          "Tasks: neither a terminal plan nor a generic control can close a live task");
        var stale=panel.TestReceipt(Parse("pause "+a.Id),"PowerShell 7");
        var ps=panel.TestReceipt(Parse("set "+a.Id+" pile=on"),"Windows PowerShell");
        Assert(panel.TestRedeem(ps)==null&&panel.TestRedeem(stale)!=null&&hub.Control(a,"pause")!=null,
          "Tasks: stale previews and stale UI rows rejected");
        var b=hub.Snapshot().Single();
        Assert(hub.Recent().Length==2&&hub.Recent().All(t=>t.Executed)&&hub.Recent()[0].Pile&&!hub.Recent()[1].Pile,
          "Tasks: redemption updates only the matching recent version and ignores pause controls");
        view.Advance(18);
        Assert(a.Id==b.Id&&b.Started==a.Started&&b.Wind==-.5&&b.Color=="#AADDEE"&&b.Pile&&view.Deposit>0&&
          view==hub.View(b.Id),"Tasks: another terminal adds accumulation without recreating a snowstorm");
        double deposit=view.Deposit;
        var link=panel.TestReceipt(Parse("link "+a.Id+" output"),"终端");
        Assert(panel.TestRedeem(link)==null&&view.Deposit==deposit,"Tasks: Windows Terminal can link without losing the pile");
        var frame=view.PreviewFrame();
        byte[] Pixels(BitmapSource bitmap){
          var bytes=new byte[bitmap.PixelWidth*bitmap.PixelHeight*4];
          bitmap.CopyPixels(bytes,bitmap.PixelWidth*4,0);return bytes;
        }
        hub.TestLevels(.72,0);
        var pixels=Pixels(frame);
        Assert(pixels.Any(v=>v!=0)&&!pixels.SequenceEqual(Pixels(view.PreviewFrame())),
          "Tasks: pulse changes the rendered particle image without advancing the clock");
        Assert(view.Reaction>.7&&hub.Status(hub.Snapshot().Single())=="等待音源","Tasks: reactive signal and missing-device status");
        hub.Apply(Parse("start stars"));
        hub.Apply(Parse("start rain speed=1.2"));
        hub.Apply(Parse("start confetti"));
        var targets=hub.Snapshot();
        Assert(targets.Length==4&&targets.Select(t=>t.Id).Distinct().Count()==4&&
          targets.Skip(1).All(t=>hub.View(t.Id).Reaction==0),"Tasks: independent scenes have distinct IDs, no accidental audio links");
        DrawTaskCenter(win,"task-center");
        ((Button)win.FindName("Pause")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        view.Advance(3);
        Assert(hub.Snapshot()[0].Paused&&view.Deposit==deposit&&hub.Snapshot().Skip(1).All(s=>!s.Paused),"Tasks: pause freezes only the selected simulation");
        ((Button)win.FindName("Pause")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        ((ComboBox)win.FindName("Audio")).SelectedIndex=0;
        Assert(!hub.Snapshot()[0].Paused&&hub.Snapshot()[0].Source==""&&hub.Control(hub.Snapshot()[0],"set speed=2 density=2")==null,
          "Tasks: resume, disconnect and retune in the center");
        CheckTaskWindowLifetime(win,hub);
        win=OffscreenTasks(hub);win.Show();
        var rows=(ListBox)win.FindName("Tasks");
        Assert(rows.Items.Count==4&&hub.View(a.Id)==view,"Tasks: reopening the center finds the same live effects");
        rows.SelectedIndex=1;
        var removed=hub.View(targets[1].Id);
        TapTaskButton(win,"Stop");
        Assert(rows.Items.Count==3&&removed.Count==0&&hub.Snapshot().Select(t=>t.Id).SequenceEqual(
          targets.Where(t=>t.Id!=targets[1].Id).Select(t=>t.Id)),"Tasks: one click closes only the selected effect");
        hub.CloseTask(targets[1].Id);
        Assert(rows.Items.Count==3&&hub.Snapshot().Length==3,"Tasks: stale close cannot target the next row");
        TapTaskButton(win,"Pause");
        Assert(hub.Snapshot().Count(t=>t.Paused)==1,"Tasks: mixed live and paused test group ready");
        TapTaskButton(win,"StopAll");
        Assert(rows.Items.Count==0&&!hub.Snapshot().Any()&&view.Count==0,
          "Tasks: one click releases all live and paused tasks and clears their UI rows");
      }finally{if(win.IsVisible)win.Close();}
      CheckEffectPanelExit();
    }

    static async Task RunReceipt(string shell,string receipt,bool ps){
      string command=PanelApp.TaskLauncher(shell,receipt);
      var info=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,ps?@"WindowsPowerShell\v1.0\powershell.exe":"cmd.exe"),
        ps?"-NoProfile -NonInteractive -Command -":"/D /Q"){
        UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true
      };
      using(var p=Process.Start(info)){
        var errors=p.StandardError.ReadToEndAsync();
        var stdout=p.StandardOutput.ReadToEndAsync();
        p.StandardInput.WriteLine(command);
        p.StandardInput.Close();
        if(!await Task.Run(()=>p.WaitForExit(16000)))throw new Exception("task shell timeout");
        await stdout;
        Console.WriteLine("shell="+(ps?"PowerShell":"CMD")+" pid="+p.Id+" exit="+p.ExitCode);
        if(p.ExitCode!=0||(await errors).Trim().Length>0)throw new Exception("task launcher rejected");
      }
    }
    static int EffectProbe(Application app,bool real){
      app.Dispatcher.BeginInvoke(new Action(async ()=>{
        int code=1;
        try{
          PanelApp.TestOptions=(name,fallback)=>name=="UseCodex"?1:name=="CommandLimit"?32000:fallback;
          panel=new PanelApp(folder,false);
          var hub=panel.TestHub;
          panel.TestTaskListener();
          int turn=0;
          async Task Execute(string appName,string prompt,string fallback,bool ps){
            var host=TerminalCommand.Host(appName,FieldKind.Text);
            var prior=hub.Snapshot();string receipt;
            var watch=Stopwatch.StartNew();
            if(real){
              using(var cts=new CancellationTokenSource(TimeSpan.FromSeconds(95))){
                var response=await panel.ProposeEffect(appName,prompt,(700+(++turn)).ToString(),cts.Token);
                var parts=response.Split(new[]{'\t'},4);
                Console.WriteLine("Codex reply format="+parts[0].Substring(0,Math.Min(parts[0].Length,3))+" ms="+watch.ElapsedMilliseconds);
                if(parts[0]!="+@"&&parts[0]!="+")throw new Exception("not a command preview");
                receipt=panel.ValidatedReceipt(parts.Last(),host);
              }
            }else receipt=panel.TestReceipt(EffectPlan.Parse(fallback,host,prior),host);
            Assert(hub.Snapshot().SequenceEqual(prior),"Tasks: no mutation at preview");
            Console.WriteLine("plan="+receipt.Substring(17));
            await RunReceipt(host,receipt,ps);
          }
          await Execute("cmd.exe","我想要屏幕下雪","start snow",false);
          var snow=hub.Snapshot().Single();
          var view=hub.View(snow.Id);
          view.Advance(5);
          Assert(snow.Kind=="snow"&&!snow.Pile&&view.Count>0&&view.Deposit==0,"CMD started snow");
          await Execute("powershell.exe","我想要下雪，雪可以在底部积累","set "+snow.Id+" pile=on",true);
          view.Advance(18);
          var pile=view.Deposit;
          Assert(hub.Snapshot().Single().Pile&&hub.View(snow.Id)==view&&pile>0,"PowerShell reused the task and accumulated snow");
          await Execute("WindowsTerminal.exe","让之前的雪跟随音乐","link "+snow.Id+" output",false);
          Assert(hub.Snapshot().Single().Source=="output"&&view.Deposit==pile&&hub.View(snow.Id)==view,"Another CMD linked system playback to the same task");
          Console.WriteLine("id="+snow.Id+" flakes="+view.Count+" pile="+pile.ToString("0.00"));
          hub.TestLevels(.8,0);
          Assert(view.Reaction>0,"System mix drives existing view");
          if(!real){
            await Execute("WindowsTerminal.exe","","set "+snow.Id+" speed=1.6 color=#ff9933",true);
            Assert(hub.Snapshot()[0].Speed==1.6&&hub.Snapshot()[0].Color=="#FF9933","Generic Terminal launch in PowerShell");
          }
          if(!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("EEVEE_TEST_WAV")))
            await EffectAudioProbe(hub,snow.Id,view);
          hub.CloseAllTasks();
          Assert(!hub.Snapshot().Any(),"Tasks: explicit closure releases cross-terminal tasks");
          code=0;
        }catch(Exception e){Console.Error.WriteLine(e.ToString());}
        finally{panel?.Window.Close();app.Shutdown(code);}
      }));
      return app.Run();
    }
    static async Task EffectAudioProbe(EffectHub hub,string id,TaskParticles view){
      var file=Environment.GetEnvironmentVariable("EEVEE_TEST_WAV");
      if(!File.Exists(file)||Path.GetExtension(file)!=".wav")throw new Exception("missing test WAV");
      hub.TestFile=file;
      hub.UseMeters=true;
      view.Advance(4);
      hub.Apply(EffectPlan.Parse("start music","CMD",hub.Snapshot()));
      var song=hub.Snapshot().Single(t=>t.Music);
      var stats=new System.Collections.Generic.List<double>();
      var own=new System.Collections.Generic.List<double>();
      int n=0;
      for(;n<164;n++){
        await Task.Delay(31);
        if(hub.Snapshot().Length!=2)break;
        if(n==70){
          Assert(hub.Control(hub.Snapshot()[0],"link "+song.Id)==null&&hub.Snapshot()[0].Source==song.Id,"Switched to EEVEE player");
          view.Advance(3);
        }
        view.Advance(.031);
        (n<70?stats:own).Add(view.Reaction);
      }
      Console.WriteLine("frames="+n+" output="+stats.DefaultIfEmpty().Max().ToString("0.00000")+" local="+own.DefaultIfEmpty().Max().ToString("0.00000"));
      Assert(stats.Any(v=>v>.0005)&&own.Any(v=>v>.0005),"Tasks: actual system and player levels change snow reaction");
      hub.CloseTask(song.Id);
      Assert(hub.Snapshot().Single().Source=="","Tasks: player closure unlinks without switching to another source");
    }
  }
}
#endif
