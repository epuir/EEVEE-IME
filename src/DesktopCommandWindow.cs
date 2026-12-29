using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace EeveeIme {
  internal partial class PanelApp {
    // One retained card per user session. Closing the card hides it, never
    // cancels an in-flight request or detaches a running job from its owner.
    sealed partial class DesktopCommandWindow:System.Windows.Window {
      sealed class Version {
        internal TerminalOption Option;
        internal DesktopRunStatus Result;
        // Retain attribution, never the credentials or the profile object.
        internal string Title,Service,Model,Session;
        public override string ToString()=>Title;
      }
      readonly PanelApp owner;
      readonly TextBlock provider,mode,notice,caption,hint;
      readonly TextBox input,body;
      readonly ComboBox choices;
      readonly Button generate,cancel,reset,run,stop,fix,feedback,debug,output,inspect,star;
      readonly StackPanel review;
      readonly CancellationTokenSource lifetime=new CancellationTokenSource();
      CancellationTokenSource operation;
      string prompt,question;
      bool running,stopRequested,quitting,showOutput;
      Version Current=>choices.SelectedItem as Version;
      internal bool Busy=>operation!=null||running;
#if CHECK
      internal Func<TerminalOption,bool> TestConfirm;
      internal Func<string,bool> TestReview;
#endif
      static TextBlock Label(string text,Brush color,double size=13)=>new TextBlock{
        Text=text,FontSize=size,Foreground=color,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap
      };
      static TextBox Box(string label,bool code=false){
        var text=new TextBox{FontSize=code?14:15,TextWrapping=TextWrapping.Wrap,Padding=new Thickness(10,8,10,8),
          VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Background=SkinUI.Card,Foreground=SkinUI.Ink,
          BorderBrush=SkinUI.Border,CaretBrush=SkinUI.Accent,IsReadOnly=code,AcceptsReturn=true,
          Style=Application.Current.MainWindow?.TryFindResource("field") as Style,VerticalContentAlignment=VerticalAlignment.Top,
          FontFamily=new FontFamily(code?"Consolas, Microsoft YaHei UI":"Microsoft YaHei UI")};
        AutomationProperties.SetName(text,label);
        if(code)InputMethod.SetIsInputMethodEnabled(text,false);
        else InternalIme.Allow(text);
        return text;
      }
      static Button ActionButton(Panel panel,string text,Action action,bool primary=false){
        var b=new Button{Content=text,Padding=new Thickness(12,7,12,7),Margin=new Thickness(0,3,7,3),
          Cursor=Cursors.Hand,Style=Application.Current.MainWindow?.TryFindResource(primary?(object)"primary":typeof(Button)) as Style};
        if(!primary)b.Background=SkinUI.Soft;
        b.Click+=(s,e)=>action();
        panel.Children.Add(b);
        return b;
      }
      static void Visible(UIElement control,bool show)=>control.Visibility=show?Visibility.Visible:Visibility.Collapsed;
      internal DesktopCommandWindow(PanelApp panel){
        owner=panel;
        new InternalIme(this);
        Title="EEVEE · 桌面 AI 指令";
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        Width=Math.Min(650,SystemParameters.WorkArea.Width-20);
        MaxHeight=SystemParameters.WorkArea.Height-16;
        ResizeMode=ResizeMode.CanMinimize;SizeToContent=SizeToContent.Height;
        Background=SkinUI.Paper;Foreground=SkinUI.Ink;UseLayoutRounding=true;
        FontFamily=new FontFamily("Microsoft YaHei UI");FontSize=14;
        foreach(var t in new[]{typeof(ComboBox),typeof(ComboBoxItem),typeof(ScrollBar)})
          if(panel.Window.TryFindResource(t) is Style style)Resources[t]=style;
        var root=new StackPanel{Margin=new Thickness(17,14,11,14)};
        var scroll=new ScrollViewer{Content=root,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        var links=new WrapPanel{VerticalAlignment=VerticalAlignment.Center};
        ActionButton(links,"独立聊天",owner.NewDiscussion);
        ActionButton(links,"任务中心",owner.RevealTerminal);
        ActionButton(links,"设置",owner.OpenSettings);
        provider=Label("",SkinUI.Muted,12);
        mode=Label("",SkinUI.Success,12);
        mode.FontWeight=FontWeights.SemiBold;
        DesktopWindowFrame.Mount(this,scroll,"桌面 AI 指令",provider,mode,links);
        input=Box("桌面任务需求");
        input.MinHeight=66;input.MaxHeight=106;input.MaxLength=DesktopCommands.PromptLimit;
        input.Margin=new Thickness(0,0,6,0);
        var editor=new Grid();
        editor.Children.Add(input);
        var placeholder=Label("输入想在电脑上完成的任务",SkinUI.Muted,14);
        placeholder.Margin=new Thickness(12,10,18,0);placeholder.VerticalAlignment=VerticalAlignment.Top;
        placeholder.IsHitTestVisible=false;placeholder.Opacity=.78;
        editor.Children.Add(placeholder);
        input.TextChanged+=(s,e)=>Visible(placeholder,input.Text.Length==0);
        root.Children.Add(editor);
        input.PreviewKeyDown+=(s,e)=>{
          if(input.IsReadOnly||e.Key==Key.ImeProcessed||e.Key==Key.DeadCharProcessed)return;
          if(e.Key==Key.Return&&Keyboard.Modifiers==ModifierKeys.None||
             Shortcuts.Match("Generate",e)&&input.SelectionLength==0&&input.CaretIndex==input.Text.Length){
            e.Handled=true;if(!Busy&&!e.IsRepeat)Generate();
          }
        };
        input.PreviewTextInput+=(s,e)=>{
          if(Shortcuts.Code("Generate")==0x4be&&(e.Text==">"||e.Text=="》")&&!input.IsReadOnly&&
             input.SelectionLength==0&&input.CaretIndex==input.Text.Length&&input.Text.Trim().Length>0){
            e.Handled=true;Generate();
          }
        };
        var bar=new DockPanel{Margin=new Thickness(0,8,0,7)};
        root.Children.Add(bar);
        var set=new WrapPanel();
        DockPanel.SetDock(set,Dock.Right);bar.Children.Add(set);
        reset=ActionButton(set,"新指令",Clear);
        cancel=ActionButton(set,"取消生成",()=>operation?.Cancel());
        generate=ActionButton(set,"生成方案",Generate,true);
        hint=Label("",SkinUI.Muted,12);
        bar.Children.Add(hint);
        notice=Label("",SkinUI.Muted);
        notice.Margin=new Thickness(0,2,8,3);
        root.Children.Add(notice);
        review=new StackPanel{Margin=new Thickness(0,8,0,0)};
        root.Children.Add(review);
        choices=new ComboBox{MinHeight=34,Margin=new Thickness(0,0,6,8),MaxDropDownHeight=250};
        AutomationProperties.SetName(choices,"切换脚本方案或版本");
        review.Children.Add(choices);
        var tools=new DockPanel();
        review.Children.Add(tools);
        var tabs=new WrapPanel();DockPanel.SetDock(tabs,Dock.Right);tools.Children.Add(tabs);
        inspect=ActionButton(tabs,"查看脚本",()=>{showOutput=false;Render();});
        output=ActionButton(tabs,"运行输出",()=>{showOutput=true;Render();});
        caption=Label("",SkinUI.Muted);
        tools.Children.Add(caption);
        body=Box("脚本和本机运行结果",true);
        body.Height=Math.Max(110,Math.Min(216,SystemParameters.WorkArea.Height-475));
        body.Margin=new Thickness(0,5,6,7);
        review.Children.Add(body);
        var actions=new WrapPanel();review.Children.Add(actions);
        run=ActionButton(actions,"运行…",Launch,true);
        stop=ActionButton(actions,"停止任务",RequestStop,true);
        fix=ActionButton(actions,"AI 修复",()=>Repair(false));
        feedback=ActionButton(actions,"效果不对",()=>Repair(true));
        debug=ActionButton(actions,"在 PowerShell 中打开",DebugShell);
        star=ActionButton(actions,"收藏",Favorite);
        choices.SelectionChanged+=(s,e)=>{
          showOutput=Current?.Result!=null;
          Render();
        };
        PreviewKeyDown+=(s,e)=>{
          if(e.Key==Key.Escape&&!choices.IsDropDownOpen){e.Handled=true;Close();}
        };
        Activated+=(s,e)=>Provider();
        Closing+=(s,e)=>{
          if(!quitting&&!owner.closing){e.Cancel=true;Hide();}
        };
        SizeChanged+=(s,e)=>{
          if(!IsLoaded||!IsVisible)return;
          var bounds=SystemParameters.WorkArea;
          if(Top>=bounds.Top&&Top<bounds.Bottom&&Top+ActualHeight>bounds.Bottom)
            Top=Math.Max(bounds.Top,bounds.Bottom-ActualHeight-8);
        };
        Clear();
      }
      void Provider(){
        var writer=owner.profile;
        var version=Current;
        mode.Text=version?.Service??writer.Name();
        provider.Text="PowerShell 5.1  ·  "+(version==null?DesktopCommands.Source(writer):"本版由 "+version.Model+" 生成");
        provider.ToolTip=provider.Text;
        UpdateHint();
      }
      void UpdateHint(){
        var writer=owner.profile;
        hint.Text=Busy?"关闭窗口后可从托盘返回":Current!=null&&(Current.Session!=writer.Session||
          Current.Service!=writer.Name()||Current.Model!=DesktopCommands.Source(writer))?
          "重新生成和修复将使用 "+writer.Name()+" · "+DesktopCommands.Source(writer):Current==null?
          "Enter 或 "+Shortcuts.Label("Generate")+" 生成 · Shift + Enter 换行 · 不附截图":
          "共 "+choices.Items.Count+" 项 · 从下拉列表切换方案或版本";
      }
      internal void Reveal(){
        Provider();
        if(!IsVisible)Show();
        if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal;
        Activate();
        if(!Busy){
          if(Current!=null)choices.Focus();
          else{input.Focus();input.CaretIndex=input.Text.Length;}
        }
      }
      internal void Shutdown(){
        quitting=true;
        operation?.Cancel();
        lifetime.Cancel();
        Close();
        lifetime.Dispose();
      }
      void Clear(){
        if(Busy)return;
        prompt=question=null;
        choices.Items.Clear();input.Text="";body.Clear();showOutput=false;
        Render();input.Focus();
      }
      void Status(string message,bool error=false){
        notice.Text=message;
        notice.Foreground=error?SkinUI.Danger:SkinUI.Muted;
      }
      void Notify(string title,bool error=false){
        if(!quitting&&(!IsVisible||WindowState==WindowState.Minimized||!IsActive))
          owner.NotifyDesktop("EEVEE · "+title,"点击返回桌面 AI 指令，查看本次任务。",error);
      }
      void Render(){
        Provider();
        var v=Current;var item=v?.Option;var result=v?.Result;
        bool valid=DesktopCommands.CanRun(item,owner.CommandLimit);
        bool issue=DesktopCommands.Issue(result);
        generate.Content=question!=null?"补充并生成":item==null?"生成方案":"重新生成";
        input.IsReadOnly=Busy||item!=null;
        Visible(generate,!Busy);Visible(cancel,operation!=null);
        Visible(reset,!Busy&&(prompt!=null||question!=null));
        Visible(review,item!=null);
        choices.IsEnabled=!Busy;
        if(item==null){
          Status(question??"试试「在屏幕上显示 10 秒倒计时」。选中方案后，还需确认才会运行。");
          return;
        }
        Visible(run,!Busy&&valid);
        bool needsFix=issue||!valid;
        run.Style=owner.Window.TryFindResource(needsFix?(object)typeof(Button):"primary") as Style;
        fix.Style=owner.Window.TryFindResource(needsFix?(object)"primary":typeof(Button)) as Style;
        if(needsFix){run.Background=SkinUI.Soft;fix.ClearValue(BackgroundProperty);}
        else{fix.Background=SkinUI.Soft;run.ClearValue(BackgroundProperty);}
        run.Content=result==null?"运行…":"再次运行…";
        Visible(stop,running);stop.IsEnabled=!stopRequested;
        Visible(fix,!Busy);Visible(feedback,!Busy&&result!=null);Visible(debug,!Busy&&valid);Visible(star,!Busy&&valid);
        Visible(output,result!=null&&!showOutput);Visible(inspect,showOutput);
        output.Content=issue?"查看报错":"运行输出";
        if(showOutput&&result!=null){
          caption.Text=issue?"错误详情 · 仅本机":"运行输出 · 仅本机";
          var error=result.Stderr?.Trim();
          var content=(string.IsNullOrEmpty(error)?"":error+"\n\n")+(result.Output??"");
          if(!string.IsNullOrEmpty(result.Error))content=result.Error+"\n"+content;
          body.Text=string.IsNullOrWhiteSpace(content)?(running?"等待脚本输出…":"没有文字输出。若效果不符合预期，可点「效果不对」。"):content.Trim();
        }else{
          caption.Text="完整脚本 · "+item.Text.Length.ToString("N0")+" 字符";
          body.Text=item.Text;
        }
        body.ScrollToHome();
        if(result!=null){
          Status(DesktopCommands.Summary(result),issue);
          if(!issue&&!result.Stopped&&result.ExitCode==0)notice.Foreground=SkinUI.Success;
        }
        else if(!valid)Status(item.Error??"内容或长度上限已变化，请重新生成。",true);
        else Status("请先核对脚本。它将以当前用户权限运行，可能修改文件或系统设置。");
      }
      async void Generate(){
        if(Busy||quitting)return;
        try{
          string text=DesktopCommands.Request(input.Text);
          if(question!=null&&TerminalVisual.CountsDown(prompt)&&System.Text.RegularExpressions.Regex.IsMatch(text,@"^\d{1,6}$"))
            text+=" 秒";
          prompt=DesktopCommands.Request(question==null?text:prompt+"\n补充："+text);
          input.Text=prompt;
          question=null;
          Provider();
          operation=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
          var writer=owner.profile;
          var active=operation;
          operation.CancelAfter(owner.terminalTeams&&writer.ContextEnabled?ModelFailure.TerminalCapMs:5*60*1000);
          Render();Status("正在用 "+DesktopCommands.Source(writer)+" 生成并检查方案，可以切换窗口。");
          void Update(string message)=>Dispatcher.BeginInvoke(new Action(()=>{
            if(!quitting&&operation==active&&!active.IsCancellationRequested)Status(message);
          }));
          var reply=await owner.GenerateDesktop(prompt,operation.Token,Update);
          operation.Token.ThrowIfCancellationRequested();
          if(writer!=owner.profile)throw new InvalidOperationException(ModelFailure.Changed);
          choices.Items.Clear();
          question=reply.Question;
          if(question!=null){
            input.Clear();
            Notify("需要补充信息");
          }else{
            foreach(var item in reply.Items)Add(item,writer);
            choices.SelectedIndex=0;
            Notify(Current.Option.Ready?"方案已就绪":"脚本未通过检查",!Current.Option.Ready);
          }
          EndRequest();
          if(question!=null&&IsActive)input.Focus();
        }catch(Exception ex){FailedRequest(ex);}
      }
      void Add(TerminalOption item,ModelProfile writer,bool repaired=false){
        string source=DesktopCommands.Source(writer);
        choices.Items.Add(new Version{Option=item,Service=writer.Name(),Model=source,Session=writer.Session,
          Title=(choices.Items.Count+1)+"   "+(repaired?"修复版 · ":"")+item.Name+(item.Ready?"":"   ·   未通过检查")+"   ·   "+source});
      }
      void EndRequest(){
        operation?.Dispose();operation=null;
        if(!quitting)Render();
      }
      void FailedRequest(Exception ex){
        EndRequest();
        if(quitting)return;
        Status(ex is OperationCanceledException?"请求已取消或超时，未运行脚本。":
          ex is InvalidOperationException?BrokerFailure.Notice(ex.Message):BrokerFailure.Describe(BrokerFailure.Stage.Generate,ex),true);
        Notify("未能生成方案",true);
      }
      void Favorite(){
        if(Busy||!DesktopCommands.CanRun(Current?.Option,owner.CommandLimit))return;
        var error=owner.effects.UsePreview(Current.Option.Record,false);
        Status(error??"已加入终端任务中心的收藏。",error!=null);
      }
      void DebugShell(){
        var v=Current;
        if(Busy||!DesktopCommands.CanRun(v?.Option,owner.CommandLimit))return;
        if(MessageBox.Show(this,"将覆盖剪贴板并打开 PowerShell。请自行粘贴、核对后再执行。","复制脚本并打开 PowerShell？",
           MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
        try{
          Clipboard.SetText(v.Option.Text);
          using(var shell=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"),"-NoProfile"){
            WorkingDirectory=EffectRecord.DefaultDirectory,UseShellExecute=true
          })){}
          Status("已复制脚本并打开 PowerShell，未自动执行。");
        }catch(Exception ex){Status(BrokerFailure.Describe(BrokerFailure.Stage.Preview,ex),true);}
      }
    }
  }
}
