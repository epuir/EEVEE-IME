#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckDesktopProviders(){
      await CheckPinnedTeamRoles();
      foreach(int id in ModelProfile.Providers.Where(id=>id!=ModelProfile.CodexId)){
        var writer=ModelProfile.Preset(id);
        writer.Secret="synthetic-desktop-credential";
        if(writer.Aioa)writer.AioaModelId="offline-desktop";
        if(id==1)writer.Model="deepseek-v4-pro";
        if(id==2){writer.Model="offline-script-model";writer.Base="https://example.invalid/v1";}
        var api=new SimulatedAPI{forced="[[TERMINAL]]\n[[SHELL:ps]]\n"+CommandChoice.Tag+"\nWrite-Output 42"+
          CommandChoice.InfoTag+"数值\nWrite-Output '42'"+CommandChoice.InfoTag+"文本"};
        using(var client=new ModelService(api))
        using(var book=new TaskBook(Path.Combine(folder,"desktop-provider-"+id),writer)){
          client.TestCodex=(a,b,c,d,e)=>throw new Exception("unexpected change of model");
          await panel.WithWritingModel(writer,client,book,async ()=>{
            await panel.TestDesktopProvider(Assert,()=>api.forced="[[EEVEE_REPLACEMENT]]\nWrite-Output 43");
            Assert(api.calls==2&&api.url==writer.Endpoint()&&api.key==writer.Secret&&api.body.Contains(writer.DisplayModel)&&
              !api.body.Contains("image_url")&&api.body.Contains("example_failure")&&!api.body.Contains("private_output"),
              "desktop generation and repair stay with "+writer.Name()+" without screenshot or stdout");
            await panel.CheckDesktopTeam(Assert,body=>api.forced=body,TeamSample,TeamEntry);
            Assert(api.calls==5&&api.body.Contains(TerminalTeamPlan.Tag)&&api.url==writer.Endpoint(),
              "desktop team planning uses the selected provider and no unrequested replans");
          });
        }
      }
    }
  }
  internal partial class PanelApp {
    internal async Task TestDesktopProvider(Action<bool,string> check,Action replace){
      var ct=System.Threading.CancellationToken.None;
      const string request="提供两个显示数值的方案";
      var window=OpenTestDesktop(powerShell:true);
      TerminalOption item;
      try{
        item=await window.CheckDesktopGeneration(check,request);
        check(DesktopBusy&&desktopCommand==window,"one retained task center editor · "+profile.Name());
      }finally{CloseDesktopCommand();}
      check(!DesktopBusy,"desktop shutdown · "+profile.Name());
      replace();
      var report=new DesktopRunStatus{ExitCode=0,Stderr="example_failure",Output="private_output"};
      var reviewed=DesktopCommands.RepairRequest(request,item,DesktopCommands.Diagnostic(item,report),CommandLimit);
      var fixedItem=await RepairOption(item,profile,CommandLimit,1,ct,reviewedInput:reviewed);
      check(DesktopCommands.Issue(report)&&fixedItem.Ready&&fixedItem.Text=="Write-Output 43",
        "desktop repair after a zero exit with stderr · "+profile.Name());
    }
    internal async Task CheckDesktopTeam(Action<bool,string> check,Action<string> reply,string sample,string entry){
      var old=terminalTeams;var share=profile.ShareContext;var prior=TestTeamAsk;
      int workers=0;
      try{
        profile.ShareContext=true;
        TestTeamAsk=(slot,rules,input,token,meter)=>{
          System.Threading.Interlocked.Increment(ref workers);
          return Task.FromResult(rules.Contains("发一条")?"使用 CountValue":rules.Contains("审查员")?"OK":slot==0?entry:
            "function CountItems { param([hashtable]$State) $State.CountValue=2 }");
        };
        bool rejected=false;
        reply(sample);
        try{await GenerateDesktop("生成统计脚本",default);}catch(InvalidOperationException){rejected=true;}
        check(rejected,"desktop rejects a team plan outside the terminal envelope");
        reply("[[TERMINAL]]\n"+sample);
        terminalTeams=false;rejected=false;
        try{await GenerateDesktop("生成统计脚本",default);}catch(InvalidOperationException){rejected=true;}
        check(rejected&&workers==0,"desktop team disabled cannot start a group");
        terminalTeams=true;
        var result=await GenerateDesktop("生成统计脚本",default);
        check(workers==5&&result.Items.Length==1&&result.Items[0].Text.Contains("CountItems")&&
          DesktopCommands.CanRun(result.Items[0],CommandLimit),"desktop team routes two tasks, integration review and checked preview only");
      }finally{terminalTeams=old;profile.ShareContext=share;TestTeamAsk=prior;}
    }
    DesktopCommandView OpenTestDesktop(bool powerShell=false){
      ModelHint();
      OpenDesktopCommand();
      if(powerShell)desktopCommand.SelectPowerShell();
      Window.UpdateLayout();
      return desktopCommand;
    }
    internal async Task TestDesktopCommand(Action<bool,string> assert){
      var previous=profile;
      var model=service.TestCodex;
      try{
        profile=ModelProfile.Preset(ModelProfile.CodexId);
        await OpenTestDesktop(powerShell:true).CheckTabs(assert);
        CloseDesktopCommand();
        await OpenTestDesktop(powerShell:true).CheckFlow(assert);
      }finally{
        service.TestCodex=model;
        profile=previous;
        CloseDesktopCommand();
      }
    }
    sealed partial class DesktopCommandView {
      internal void SelectPowerShell()=>Mode=Engine.PowerShell;
      System.Windows.Controls.Button CenterButton(string name)=>
        (System.Windows.Controls.Button)owner.deskView.EmbeddedView.FindName(name);
      void PressTab(string name){
        var button=CenterButton(name);
        if(!button.IsVisible)throw new Exception("Missing task center control: "+name);
        button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        owner.Window.UpdateLayout();
      }
      internal async Task<TerminalOption> CheckDesktopGeneration(Action<bool,string> check,string request){
        Provider();
        if(owner.profile.Aioa)await CheckFrame(check);
        check(Window.GetWindow(this)==owner.Window&&mode.Text==owner.profile.Name()&&model.ToolTip.ToString().Contains("PowerShell")&&
          model.ToolTip.ToString().Contains(owner.profile.DisplayModel)&&hint.Text.Contains("不附截图")&&model.IsVisible&&
          generate.IsEnabled&&(string)generate.Content=="生成方案","common desktop command entry · "+mode.Text);
        input.Text=request;
        Generate();
        for(int i=0;Busy&&i<240;i++)await Task.Delay(25);
        check(!Busy&&choices.Items.Count==2&&run.IsVisible&&choices.Items.Cast<Version>().All(v=>v.Option.Ready&&v.Result==null),
          "two checked desktop options without auto-run · "+mode.Text);
        var original=owner.profile;
        try{
          owner.profile=ModelProfile.Preset(2);
          owner.profile.Model="new-desktop-writer";
          owner.profile.ConnectionName="另一连接";
          Provider();
          check(mode.Text==original.Name()&&provider.Text.Contains(original.DisplayModel)&&
            !provider.Text.Contains("new-desktop-writer")&&hint.Text.Contains("new-desktop-writer")&&hint.Text.Contains("另一连接"),
            "desktop retains original version attribution and names the next recipient");
        }finally{owner.profile=original;Provider();}
        return Current.Option;
      }
      async Task CheckFrame(Action<bool,string> check){
        var initial=SkinUI.Current;
        var name=owner.profile.Aioa?"aioa-desktop":"desktop";
        var model=provider.Text;
        var center=owner.deskView.EmbeddedView;
        int windows=Application.Current.Windows.Count;
        try{
          input.Text="保留这份草稿";
          for(int id=0;id<SkinCatalog.Count;id++)foreach(bool dark in new[]{false,true}){
            SkinUI.Apply(id,dark);owner.Window.UpdateLayout();
            var theme=SkinCatalog.Get(id,dark);
            Color ColorOf(Brush b)=>((SolidColorBrush)b).Color;
            check(Window.GetWindow(this)==owner.Window&&ColorOf(Background)==ColorOf((Brush)owner.Window.FindResource("HubCanvas"))&&
              ColorOf(input.Foreground)==theme.Ink&&ColorOf(generate.Background)==theme.Accent&&
              ColorOf(input.Background)==SkinUI.Card.Color&&ColorOf(mode.Foreground)==theme.Accent&&
              ColorOf(CenterButton("CommandTab").Foreground)==theme.Accent&&input.Text=="保留这份草稿",
              name+" single task center and retained draft "+theme.Name+" "+dark);
          }
          SkinUI.Apply(5,true);
          input.Clear();await Snapshot(name+"-night");input.Text="保留这份草稿";
          provider.Text=new string('M',260);
          owner.Window.UpdateLayout();
          check(provider.ActualHeight<26&&provider.ActualWidth<ActualWidth-155&&
            CenterButton("FavoritesTab").ActualWidth>45,name+" long model names leave command actions and tabs usable");
          provider.Text=model;
          owner.deskView.Availability("测试重连");
          check(IsVisible&&input.IsVisible&&input.Text=="保留这份草稿",name+" host outages leave the editor usable");
          PressTab("CurrentTab");
          check(!IsVisible&&CenterButton("DeskRetry").IsVisible,name+" list reports connection errors");
          PressTab("CommandTab");
          owner.deskView.Availability(null);
          foreach(var tab in new[]{"RecentTab","FavoritesTab","CurrentTab"}){
            PressTab(tab);
            check(!IsVisible&&input.Text=="保留这份草稿"&&CenterButton("CommandTab").IsVisible,name+" draft survives "+tab);
            PressTab("CommandTab");
          }
          check(owner.TestHotkey("Terminal"),name+" list shortcut recognized");
          await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
          check(!IsVisible&&owner.currentPage=="TerminalPage",name+" list hotkey leaves the editor without losing it");
          check(owner.TestHotkey("DesktopCommand"),name+" desktop shortcut recognized");
          await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
          check(IsVisible&&owner.deskView.Composing&&input.Text=="保留这份草稿"&&
            ((System.Windows.Controls.TextBlock)center.FindName("CenterShortcut")).Text==Shortcuts.Label("DesktopCommand")&&
            Application.Current.Windows.Count==windows,name+" both hotkeys share the same window");
          owner.GoHub("HomePage");owner.OpenDesktopCommand();
          check(IsVisible&&input.Text=="保留这份草稿",name+" retained after leaving task center");
          input.Clear();
        }finally{SkinUI.Apply(initial.Id,initial.Dark);provider.Text=model;}
      }
      async Task Snapshot(string name){
        string folder=Environment.GetEnvironmentVariable("EEVEE_DESKTOP_PREVIEW");
        if(string.IsNullOrEmpty(folder))return;
        await Task.Delay(100);UpdateLayout();
        var visual=(FrameworkElement)owner.Window.Content;
        var image=new RenderTargetBitmap((int)Math.Ceiling(visual.ActualWidth),(int)Math.Ceiling(visual.ActualHeight),96,96,PixelFormats.Pbgra32);
        image.Render(visual);
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using(var sink=File.Create(Path.Combine(folder,name+".png")))encoder.Save(sink);
      }
      internal async Task CheckFlow(Action<bool,string> check){
        void Tap(System.Windows.Controls.Button button){
          if(!button.IsVisible||!button.IsEnabled)throw new Exception("Missing desktop action "+button.Content);
          button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
          owner.Window.UpdateLayout();
        }
        async Task Idle(){
          for(int i=0;Busy&&i<400;i++)await Task.Delay(50);
          if(Busy)throw new TimeoutException(notice.Text);
        }
        const string broken="Write-Output ('LOCAL'+'ONLY'); throw '找不到指定的窗口对象'";
        const string replacement="Write-Output '修复测试通过'";
        const string sleep="Start-Sleep -Seconds 20";
        string batch="[[TERMINAL]]\n[[SHELL:ps]]\n"+CommandChoice.Tag+"\n";
        string response=batch+broken+CommandChoice.InfoTag+"读取窗口状态\n"+
          sleep+CommandChoice.InfoTag+"等待窗口响应\nWrite-Output ("+CommandChoice.InfoTag+"异常方案";
        string sent=null,reviewed=null;
        int calls=0,repairCalls=0;
        bool attached=false;
        owner.service.TestCodex=(role,text,image,token,lines)=>{
          attached|=image!=null;
          if(role.StartsWith(TerminalValidation.RepairRules,StringComparison.Ordinal)){repairCalls++;return Task.FromResult("NONE");}
          sent=text;calls++;
          if(response==null)throw new InvalidOperationException("模拟服务不可用");
          return Task.FromResult(response);
        };
        TestConfirm=_=>false;
        TestReview=_=>false;
        Provider();
        await CheckFrame(check);
        await Snapshot("desktop-command");
        check(InternalIme.Eligible(owner.Window,input)&&!InternalIme.Eligible(owner.Window,body),"Chinese composition is enabled only for editable requests");
        var sampleButton=examples.Children.OfType<System.Windows.Controls.Button>().First();
        sampleButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        check(input.Text.Contains("倒计时")&&!examples.IsVisible&&!Busy&&calls==0,
          "example fills the editor without requesting or running a script");
        input.Clear();
        input.Text="Bearer synthetic_test_secret";Generate();await Idle();
        check(calls==0&&notice.Text.Contains("未发送")&&TabInfo().Caption=="私密草稿",
          "credentials rejected locally and kept out of tab captions");
        Clear();
        input.Text="<屏幕上出现倒计时>";Generate();await Idle();
        check(calls==0&&question!=null&&input.Text==""&&notice.Text.Contains("多久"),"missing duration asks inline before calling the model");
        var sample=response;
        response=null;
        input.Text="10";Generate();await Idle();
        check(calls==1&&input.Text.Contains("倒计时")&&input.Text.Contains("10 秒")&&input.Text==sent,"failed follow-up preserves the full request");
        Clear();
        response=sample;
        input.Text="<检查窗口状态>";Generate();await Idle();
        Console.WriteLine("desktop: "+notice.Text+" choices="+choices.Items.Count);
        check(calls==2&&sent=="检查窗口状态"&&!attached&&Current?.Option.Text==broken&&input.IsReadOnly,"selected model receives only the desktop prompt");
        check(repairCalls==1&&choices.Items.Count==3&&run.IsVisible&&Current.Result==null,"valid scripts survive a failed auto repair without running");
        check(!InternalIme.Eligible(owner.Window,input),"script preview never intercepts typing");
        check(!owner.CommandFocus&&versions.IsVisible&&!choices.IsVisible&&!body.IsVisible&&inspect.IsVisible&&
          !fix.IsVisible&&!debug.IsVisible&&more.IsVisible,"compact sidebar starts with selectable rows and collapsed code");
        await Snapshot("desktop-options");
        versions.SelectedIndex=1;
        check(Current.Option.Text==sleep&&!body.IsVisible,"direct row selection does not reveal or run a script");
        Tap(owner.B("CommandFocusToggle"));
        check(owner.CommandFocus&&!versions.IsVisible&&choices.IsVisible&&choices.SelectedIndex==1&&
          Current.Option.Text==sleep&&Current.Result==null,"focus mode keeps the selected script in the compact picker");
        await Snapshot("desktop-focus");
        async Task CheckExport(string expected){
          Tap(more);await Task.Delay(50);
          var copy=Checks.CaptureTaskExport(owner.Window,()=>Tap(export));
          check(copy.Record!=Current.Option.Record&&copy.Record.Command==expected&&copy.Values==null&&
            !extra.IsOpen&&!Busy&&calls==2,"desktop menu exports only the selected checked script without sending or running it");
        }
        await CheckExport(sleep);
        check(!owner.Get<FrameworkElement>("HubSidebar").IsVisible,"focus mode hides navigation");
        Tap(owner.B("Help"));
        check(owner.Get<FrameworkElement>("HubSidebar").IsVisible,"navigation is accessible in help while focused");
        Tap(owner.B("HelpKeys"));Tap(owner.B("ShortcutBack"));Tap(owner.B("HelpBack"));
        check(owner.currentPage=="TerminalPage"&&!owner.Get<FrameworkElement>("HubSidebar").IsVisible&&choices.IsVisible&&
          choices.SelectedIndex==1&&Current.Option.Text==sleep,"return from shortcuts restores focused command and selection");
        Tap(inspect);
        check(body.IsVisible&&body.IsReadOnly&&body.Text==sleep,"explicit inspection presents the entire selected script read-only");
        Tap(owner.B("CommandFocusToggle"));
        check(!owner.CommandFocus&&versions.IsVisible&&versions.SelectedIndex==1&&body.IsVisible&&body.Text==sleep,
          "returning to compact mode retains expanded inspection and version");
        Tap(inspect);
        check(!body.IsVisible&&Current.Option.Text==sleep,"hiding source never clears the selected option");
        var confirmation=TerminalPreviewWindow.Confirmation(owner.Window,Current.Option,Current.Title);
        confirmation.WindowStartupLocation=WindowStartupLocation.Manual;
        confirmation.Left=-6000;confirmation.Top=-3000;
        bool reviewedScript=false;
        confirmation.Loaded+=(sender,args)=>{
          try{
            var content=LogicalTreeHelper.FindLogicalNode(confirmation,"ConfirmScript") as System.Windows.Controls.TextBox;
            reviewedScript=content?.IsReadOnly==true&&content.Text==sleep&&content.IsVisible&&
              content.VerticalScrollBarVisibility==System.Windows.Controls.ScrollBarVisibility.Auto;
          }finally{confirmation.DialogResult=false;}
        };
        check(confirmation.ShowDialog()!=true&&reviewedScript&&Current.Result==null,
          "run confirmation shows the entire selected script even when the editor is collapsed");
        choices.SelectedIndex=2;
        check(!run.IsVisible&&!Current.Option.Ready&&fix.IsVisible&&notice.IsVisible&&export.Visibility==Visibility.Collapsed,
          "failed syntax check blocks execution and export but allows repair");
        choices.SelectedIndex=0;
        Launch();
        check(!Busy&&Current.Result==null,"cancel confirmation leaves the option untouched");
        TestConfirm=item=>item.Text==broken||item.Text==replacement||item.Text==sleep;
        Launch();owner.GoHub("HomePage");
        check(!IsVisible&&Busy,"leaving the command page keeps the job alive");
        await Idle();owner.OpenDesktopCommand();
        var original=Current;
        Console.WriteLine("desktop result: "+notice.Text+" "+body.Text);
        check(original.Result?.ExitCode==1&&body.IsVisible&&fix.IsVisible&&body.Text.Contains("找不到指定的窗口对象")&&body.Text.Contains("LOCALONLY")&&
          notice.Text.Contains("退出码 1")&&calls==2,"real PowerShell error, local stdout and exit code shown without sending diagnostics");
        await Snapshot("desktop-error");
        await CheckExport(broken);
        TestReview=text=>{reviewed=text;return false;};
        Repair(false);await Idle();
        check(calls==2&&reviewed!=null&&reviewed.Contains("退出码 1")&&!reviewed.Contains("LOCALONLY"),"cancel repair does not send logs or stdout");
        response=ReplacementTag+"\n"+replacement;
        TestReview=text=>text==reviewed;
        Repair(false);await Idle();
        Console.WriteLine("desktop repair: "+notice.Text);
        check(calls==3&&sent==reviewed&&!attached&&Current.Option.Text==replacement&&Current.Result==null&&
          choices.Items[0]==original&&choices.Items.Count==4&&choices.IsVisible&&!versions.IsVisible,
          "only approved diagnostics sent, fourth revision uses a picker and preserves the original");
        Launch();await Idle();
        check(Current.Result?.ExitCode==0&&body.Text.Contains("修复测试通过"),"manual confirmation runs the tested revision");
        await Snapshot("desktop-repaired");
        choices.SelectedIndex=1;Launch();await Task.Delay(180);
        var taskId=RunningTask;
        check(!string.IsNullOrEmpty(taskId)&&locate.IsVisible,"the running script has a public task ID");
        owner.desktopTabs.NewTab.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        owner.Window.UpdateLayout();
        var next=owner.desktopCommand;
        next.SelectPowerShell();
        check(next!=this&&next.Empty&&owner.desktopTabs.TabButton(next).IsVisible&&Busy&&RunningTask==taskId&&
          Window.GetWindow(next)==owner.Window,"new instruction while running stays in the same window");
        next.input.Text="另一项尚未提交的草稿";
        owner.desktopTabs.TabButton(this).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        owner.Window.UpdateLayout();
        check(owner.desktopCommand==this&&IsVisible&&RunningTask==taskId,"tab switch preserves the running task");
        await Snapshot("desktop-running");
        locate.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        owner.Window.UpdateLayout();
        string SelectedId()=>(((System.Windows.Controls.ListBox)owner.deskView.EmbeddedView.FindName("Tasks")).SelectedItem
          as System.Windows.Controls.ListBoxItem)?.Tag is EffectState row?row.Id:null;
        check(!IsVisible&&SelectedId()==taskId&&CenterButton("TaskOutput").IsVisible,"locate selects this run in current tasks");
        await Snapshot("desktop-current");
        PressTab("TaskOutput");
        check(IsVisible&&showOutput&&stop.IsVisible&&RunningTask==taskId,"task details return to the same private command output");
        owner.desktopTabs.TabButton(next).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        check(next.IsVisible&&owner.desktopCommand==next&&next.input.Text=="另一项尚未提交的草稿"&&!next.showOutput,
          "private output never replaces another draft");
        PressTab("CurrentTab");PressTab("TaskOutput");
        check(IsVisible&&RunningTask==taskId&&showOutput,"run ID resolves the correct editor even after switching drafts");
        RequestStop();await Idle();
        check(Current.Result?.Stopped==true&&original.Result.ExitCode==1,"stop targets only the active run and preserves earlier errors");
        Launch();await Task.Delay(180);
        check(RunningTask!=null&&taskId!=RunningTask,"launching the same option produces a new task");
        PressTab("CurrentTab");
        check(RunningTask==SelectedId(),"switching to current selects the newest run");
        PressTab("Stop");await Idle();PressTab("CommandTab");
        check(!Busy&&Current.Result?.Stopped==true&&choices.Items.Count==4,"stopping from the task list preserves outputs and versions");
        response="NONE";
        Generate();await Idle();
        check(choices.Items.Count==4&&choices.Items[0]==original&&original.Result.ExitCode==1,
          "failed regeneration preserves previously reviewed scripts and diagnostics");
        // Confirm two harmless, independently tracked jobs; closing a background
        // tab must never send the selected tab's ID to the task host.
        response=batch+sleep+CommandChoice.InfoTag+"等待测试";
        next.Generate();
        for(int i=0;i<300&&next.Busy;i++)await Task.Delay(20);
        check(next.Current?.Option.Text==sleep&&Current.Option.Text==sleep,"two independent checked script previews");
        next.TestConfirm=TestConfirm;
        Launch();next.Launch();
        try{
          for(int i=0;i<250&&(RunningTask==null||next.RunningTask==null);i++)await Task.Delay(20);
          var kept=RunningTask;
          check(!string.IsNullOrEmpty(kept)&&!string.IsNullOrEmpty(next.RunningTask)&&kept!=next.RunningTask&&
            !Generating&&!next.Generating,"two running PowerShell tasks own separate receipts and consume no generation slots");
          next.TestClose=_=>false;next.RequestClose();
          check(next.running&&!next.stopRequested,"decline close leaves the background script running");
          next.TestClose=message=>message.Contains("停止这个标签");
          next.RequestClose();
          for(int i=0;i<300&&owner.desktopCards.Contains(next);i++)await Task.Delay(20);
          check(!owner.desktopCards.Contains(next)&&next.Current.Result.Stopped&&RunningTask==kept&&
            owner.desktopCommand==this&&IsVisible,"closing the background tab only stops its own script");
        }finally{
          if(next.running)next.RequestStop();
          if(running)RequestStop();
          await Idle();
        }
        TestClose=message=>message.Contains("清空");
        Tap(more);
        await Task.Delay(50);
        check(extra.IsOpen&&reset.IsVisible&&debug.IsVisible,"extra actions are reachable through the themed menu");
        Tap(reset);
        check(!extra.IsOpen,"clear action closes its menu");
        check(input.Text==""&&!input.IsReadOnly&&choices.Items.Count==0&&!review.IsVisible,"new request clears the previous result");
      }
    }
  }
}
#endif
