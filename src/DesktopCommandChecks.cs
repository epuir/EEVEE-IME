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
            Assert(api.calls==4&&api.body.Contains(TerminalTeamPlan.Tag)&&api.url==writer.Endpoint(),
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
      var window=OpenTestDesktop();
      TerminalOption item;
      try{
        item=await window.CheckDesktopGeneration(check,request);
        check(DesktopBusy&&DesktopCard==window,"one retained desktop window · "+profile.Name());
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
        try{DesktopCommands.TeamPlan(sample);}catch(InvalidOperationException){rejected=true;}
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
    DesktopCommandWindow OpenTestDesktop(){
      var window=DesktopCard;
      window.WindowStartupLocation=WindowStartupLocation.Manual;
      window.ShowActivated=false;window.ShowInTaskbar=false;window.Left=-4500;window.Top=30;
      window.PreviewGotKeyboardFocus+=(s,e)=>e.Handled=true;
      window.Show();
      return window;
    }
    internal async Task TestDesktopCommand(Action<bool,string> assert){
      var previous=profile;
      var model=service.TestCodex;
      try{
        profile=ModelProfile.Preset(ModelProfile.CodexId);
        await OpenTestDesktop().CheckFlow(assert);
      }finally{
        service.TestCodex=model;
        profile=previous;
        CloseDesktopCommand();
      }
    }
    sealed partial class DesktopCommandWindow {
      [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="SendMessageW")]
      static extern IntPtr FrameHitTest(IntPtr hwnd,uint message,IntPtr wParam,IntPtr position);
      int HitAt(FrameworkElement element,double x,double y){
        var p=element.PointToScreen(new Point(x,y));
        int packed=(((int)p.X)&65535)|((int)p.Y<<16);
        return FrameHitTest(new System.Windows.Interop.WindowInteropHelper(this).Handle,
          0x84,IntPtr.Zero,(IntPtr)packed).ToInt32();
      }
      internal async Task<TerminalOption> CheckDesktopGeneration(Action<bool,string> check,string request){
        Provider();
        if(owner.profile.Aioa)await CheckFrame(check);
        check(Title=="EEVEE · 桌面 AI 指令"&&mode.Text==owner.profile.Name()&&provider.Text.Contains("PowerShell")&&
          provider.Text.Contains(owner.profile.DisplayModel)&&hint.Text.Contains("不附截图")&&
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
        var frame=(System.Windows.Controls.Border)Content;
        var layout=(System.Windows.Controls.DockPanel)frame.Child;
        var header=(System.Windows.Controls.DockPanel)((System.Windows.Controls.Border)layout.Children[0]).Child;
        var avatar=header.Children.OfType<System.Windows.Controls.Image>().Single();
        var controls=header.Children.OfType<System.Windows.Controls.StackPanel>().First();
        var close=(System.Windows.Controls.Button)controls.Children[1];
        var links=header.Children.OfType<System.Windows.Controls.WrapPanel>().Single();
        var name=owner.profile.Aioa?"aioa-desktop":"desktop";
        check(links.Children.OfType<System.Windows.Controls.Button>().Select(b=>(string)b.Content)
          .SequenceEqual(new[]{"独立聊天","任务中心","设置"}),name+" links to independent chat and task center");
        var model=provider.Text;
        try{
          input.Text="保留这份草稿";
          for(int id=0;id<SkinCatalog.Count;id++)foreach(bool dark in new[]{false,true}){
            SkinUI.Apply(id,dark);UpdateLayout();
            var theme=SkinCatalog.Get(id,dark);
            Color ColorOf(Brush b)=>((SolidColorBrush)b).Color;
            check(WindowStyle==WindowStyle.None&&ColorOf(frame.Background)==theme.Paper&&
              ColorOf(frame.BorderBrush)==theme.Border&&ColorOf(input.Foreground)==theme.Ink&&
              ColorOf(generate.Background)==theme.Accent&&ColorOf(close.Foreground)==theme.Ink&&
              ColorOf(input.Background)==(dark?theme.Wash:Colors.White)&&
              avatar.Source==theme.Buddy&&input.Text=="保留这份草稿",name+" live frame and draft "+theme.Name+" "+dark);
          }
          SkinUI.Apply(5,true);
          input.Clear();
          await Snapshot(name+"-night");
          check(HitAt(avatar,12,12)==2&&HitAt(close,14,14)==1&&HitAt(links,22,16)==1&&HitAt(input,12,15)==1,
            name+" caption drags, buttons and input receive clicks");
          provider.Text=new string('M',260);
          UpdateLayout();
          check(provider.TranslatePoint(new Point(provider.ActualWidth,0),header).X<=links.TranslatePoint(new Point(),header).X&&
            provider.ActualHeight<26&&close.ActualWidth>=30,name+" long model names leave caption buttons usable");
          provider.Text=model;
          input.Text="关闭后恢复草稿";
          close.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
          check(!IsVisible&&input.Text=="关闭后恢复草稿",name+" caption close preserves the draft");
          Show();input.Clear();
        }finally{SkinUI.Apply(initial.Id,initial.Dark);provider.Text=model;}
      }
      async Task Snapshot(string name){
        string folder=Environment.GetEnvironmentVariable("EEVEE_DESKTOP_PREVIEW");
        if(string.IsNullOrEmpty(folder))return;
        await Task.Delay(100);UpdateLayout();
        var visual=(FrameworkElement)Content;
        var image=new RenderTargetBitmap((int)Math.Ceiling(visual.ActualWidth),(int)Math.Ceiling(visual.ActualHeight),96,96,PixelFormats.Pbgra32);
        image.Render(visual);
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using(var sink=File.Create(Path.Combine(folder,name+".png")))encoder.Save(sink);
      }
      internal async Task CheckFlow(Action<bool,string> check){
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
        int calls=0;
        bool attached=false;
        owner.service.TestCodex=(role,text,image,token,lines)=>{
          attached|=image!=null;sent=text;calls++;return Task.FromResult(response);
        };
        TestConfirm=_=>false;
        TestReview=_=>false;
        Provider();
        await CheckFrame(check);
        await Snapshot("desktop-command");
        check(InternalIme.Eligible(this,input)&&!InternalIme.Eligible(this,body),"Chinese composition is enabled only for editable requests");
        input.Text="Bearer synthetic_test_secret";Generate();await Idle();
        check(calls==0&&notice.Text.Contains("未发送"),"credentials rejected locally before model generation");
        Clear();
        input.Text="<屏幕上出现倒计时>";Generate();await Idle();
        check(calls==0&&question!=null&&input.Text==""&&notice.Text.Contains("多久"),"missing duration asks inline before calling the model");
        var sample=response;
        response="NONE";
        input.Text="10";Generate();await Idle();
        check(calls==1&&input.Text.Contains("倒计时")&&input.Text.Contains("10 秒")&&input.Text==sent,"failed follow-up preserves the full request");
        Clear();
        response=sample;
        input.Text="<检查窗口状态>";Generate();await Idle();
        Console.WriteLine("desktop: "+notice.Text+" choices="+choices.Items.Count);
        check(calls==2&&sent=="检查窗口状态"&&!attached&&Current?.Option.Text==broken&&input.IsReadOnly,"selected model receives only the desktop prompt");
        check(choices.Items.Count==3&&run.IsVisible&&Current.Result==null,"valid scripts survive a malformed option without running");
        check(!InternalIme.Eligible(this,input),"script preview never intercepts typing");
        await Snapshot("desktop-options");
        choices.SelectedIndex=2;
        check(!run.IsVisible&&!Current.Option.Ready&&fix.IsVisible,"failed syntax check blocks execution but allows repair");
        choices.SelectedIndex=0;
        Launch();
        check(!Busy&&Current.Result==null,"cancel confirmation leaves the option untouched");
        TestConfirm=item=>item.Text==broken||item.Text==replacement||item.Text==sleep;
        Launch();Close();
        check(!IsVisible&&Busy,"closing the command window keeps the job alive");
        await Idle();Show();
        var original=Current;
        Console.WriteLine("desktop result: "+notice.Text+" "+body.Text);
        check(original.Result?.ExitCode==1&&body.Text.Contains("找不到指定的窗口对象")&&body.Text.Contains("LOCALONLY")&&
          notice.Text.Contains("退出码 1")&&calls==2,"real PowerShell error, local stdout and exit code shown without sending diagnostics");
        await Snapshot("desktop-error");
        TestReview=text=>{reviewed=text;return false;};
        Repair(false);await Idle();
        check(calls==2&&reviewed!=null&&reviewed.Contains("退出码 1")&&!reviewed.Contains("LOCALONLY"),"cancel repair does not send logs or stdout");
        response=ReplacementTag+"\n"+replacement;
        TestReview=text=>text==reviewed;
        Repair(false);await Idle();
        Console.WriteLine("desktop repair: "+notice.Text);
        check(calls==3&&sent==reviewed&&!attached&&Current.Option.Text==replacement&&Current.Result==null&&
          choices.Items[0]==original&&choices.Items.Count==4,"only approved diagnostics sent, revision checked and kept separate");
        Launch();await Idle();
        check(Current.Result?.ExitCode==0&&body.Text.Contains("修复测试通过"),"manual confirmation runs the tested revision");
        await Snapshot("desktop-repaired");
        choices.SelectedIndex=1;Launch();await Task.Delay(180);RequestStop();await Idle();
        check(Current.Result?.Stopped==true&&original.Result.ExitCode==1,"stop targets only the active run and preserves earlier errors");
        response="NONE";
        Generate();await Idle();
        check(choices.Items.Count==4&&choices.Items[0]==original&&original.Result.ExitCode==1,
          "failed regeneration preserves previously reviewed scripts and diagnostics");
        Clear();
        check(input.Text==""&&!input.IsReadOnly&&choices.Items.Count==0&&!review.IsVisible,"new request clears the previous result");
      }
    }
  }
}
#endif
