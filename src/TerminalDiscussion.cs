using System;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace EeveeIme {
  internal sealed class TerminalDiscussionView : IDisposable {
    sealed class VersionEntry {
      internal EffectRecord Record;
      internal string Label,Summary;
      internal bool Saved;
      internal Button Button;
    }
    // A retained discussion must not send a task or its history to a
    // newly selected endpoint. Bind it once, until the user ends the session.
    readonly RevisionClient client;
    readonly Func<EffectRecord,string> save;
    readonly VersionEntry original;
    readonly string tuning;
    readonly StringBuilder history=new StringBuilder();
    readonly TextBox prompt;
    readonly Button send;
    readonly DispatcherTimer clock=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
    readonly Stopwatch elapsed=new Stopwatch();
    VersionEntry latest,view;
    CancellationTokenSource pending;
    string stage;
    int number=1;
    bool closed;
    internal Grid Root{get;}
    internal bool HasContent=>pending!=null||history.Length>0||prompt.Text.Length>0;
    bool Active=>Root.IsVisible&&Window.GetWindow(Root)?.IsActive==true;
    T Get<T>(string name) where T:FrameworkElement=>(T)Root.FindName(name);
    TextBlock Label(string name)=>Get<TextBlock>(name);
    internal TerminalDiscussionView(string title,EffectRecord source,string tuning,Func<RevisionClient> create,
        Func<EffectRecord,string> save,Action leave,Action end){
      this.save=save;this.tuning=tuning;
      original=latest=new VersionEntry{Record=source,Label="原版",Summary="打开讨论时的任务快照"+tuning};
      using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("TerminalDiscussion.xaml"))
        Root=(Grid)XamlReader.Load(stream);
      Label("TaskName").Text=title;Label("TaskName").ToolTip=title;
      prompt=Get<TextBox>("Prompt");send=Get<Button>("Send");
      InternalIme.Allow(prompt);
      void Suggest(string name,string text){
        var b=Get<Button>(name);
        b.Click+=(s,e)=>{if(pending==null&&prompt.Text.Length==0){prompt.Text=text;prompt.CaretIndex=text.Length;prompt.Focus();}};
      }
      Suggest("Explain","帮我解释这个任务的实现方式和主要参数。");
      Suggest("Improve","哪些地方值得优化？先给建议，不改代码。");
      Suggest("Iterate","保留现有功能，帮我生成一个新版本，具体修改为");
      prompt.TextChanged+=(s,e)=>RefreshComposer();
      prompt.PreviewKeyDown+=(s,e)=>{
        if(e.Key!=Key.Return||Keyboard.Modifiers!=ModifierKeys.None)return;
        e.Handled=true;
        if(!e.IsRepeat&&pending==null&&send.IsEnabled)send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      };
      send.Click+=async (s,e)=>{
        if(pending==null)await Send();
        else{pending.Cancel();send.IsEnabled=false;}
      };
      Get<Button>("InspectBase").Click+=(s,e)=>Review(original);
      Get<Button>("Return").Click+=(s,e)=>Back();
      Get<Button>("SaveRevision").Click+=(s,e)=>Save();
      Get<Button>("ReturnToCenter").Click+=(s,e)=>leave();
      Get<Button>("EndDiscussion").Click+=(s,e)=>{
        if(!HasContent){end();return;}
        ConfirmEnd(true);
      };
      Get<Button>("KeepDiscussing").Click+=(s,e)=>ConfirmEnd(false);
      Get<Button>("ConfirmEnd").Click+=(s,e)=>end();
      Root.KeyDown+=(s,e)=>{
        if(e.Key!=Key.Escape||e.IsRepeat)return;
        if(Get<Grid>("EndQuestion").IsVisible)ConfirmEnd(false);
        else if(view!=null)Back();
        else leave();
        e.Handled=true;
      };
      clock.Tick+=(s,e)=>ShowProgress();
      Root.Loaded+=(s,e)=>{if(Active)FocusPage();};
      client=create();
      RefreshComposer();Describe();
    }

    void FocusPage(){
      if(Get<Grid>("EndQuestion").IsVisible)Get<Button>("KeepDiscussing").Focus();
      else if(view==null)prompt.Focus();
      else Get<TextBox>("ContentPreview").Focus();
    }
    void ConfirmEnd(bool asking){
      Get<Grid>("EndQuestion").Visibility=asking?Visibility.Visible:Visibility.Collapsed;
      Get<DockPanel>("TaskHeading").Visibility=asking?Visibility.Collapsed:Visibility.Visible;
      Get<Grid>("ChatPage").IsEnabled=Get<Grid>("ReviewPage").IsEnabled=!asking;
      if(asking)Get<Button>("KeepDiscussing").Focus();
      else if(Active)FocusPage();
    }
    public void Dispose(){
      if(closed)return;
      closed=true;clock.Stop();pending?.Cancel();client?.Dispose();
    }

    void Describe(){
      var item=latest.Record;
      Label("Basis").Text=(client?.Provider??"未配置模型")+"   ·   基于"+latest.Label+"   ·   "+Details(item);
      Label("Status").Text=client==null?"请在「AI 能力」配置模型后重新打开任务讨论。":
        "发送时将本任务的完整"+(item.Script?"脚本":"配置")+"和本轮讨论发给 "+client.Provider+"，不附截图或工作目录。";
    }
    static string Details(EffectRecord item)=>item.Script?
      item.Origin+"  "+(item.SavedBody??item.Command).Length.ToString("N0")+" 字符":item.OriginalTitle;
    void RefreshComposer(){
      bool busy=pending!=null,has=prompt.Text.Length>0;
      prompt.IsReadOnly=busy;
      send.Content=busy?"停止":"发送";
      send.IsEnabled=busy||!string.IsNullOrWhiteSpace(prompt.Text);
      Label("Placeholder").Visibility=has?Visibility.Collapsed:Visibility.Visible;
      foreach(string name in new[]{"Explain","Improve","Iterate"})Get<Button>(name).IsEnabled=!has&&!busy;
      Get<Button>("InspectBase").IsEnabled=!busy;
      Label("KeyHint").Text=busy?"正在讨论 · 可停止":"回车发送　Shift + 回车换行";
    }
    void ShowProgress(){
      if(pending!=null)Label("Status").Text=stage+"   ·   "+(int)elapsed.Elapsed.TotalSeconds+" 秒";
    }
    void Message(bool mine,string text,VersionEntry entry=null){
      var content=new StackPanel();
      content.Children.Add(new TextBlock{Text=mine?"我":client.Provider,FontSize=12,Foreground=SkinUI.Accent,FontWeight=FontWeights.SemiBold});
      content.Children.Add(new TextBox{Text=text,IsReadOnly=true,IsUndoEnabled=false,BorderThickness=new Thickness(0),
        Background=Brushes.Transparent,Foreground=SkinUI.Ink,Padding=new Thickness(0),Margin=new Thickness(0,5,0,0),
        TextWrapping=TextWrapping.Wrap,MaxHeight=245,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
      if(entry!=null){
        var b=entry.Button=new Button{Content="预览"+entry.Label+"  ›",Foreground=SkinUI.Accent,Background=SkinUI.Card,HorizontalAlignment=HorizontalAlignment.Left,
          FontWeight=FontWeights.SemiBold,Padding=new Thickness(13,6,13,6),Margin=new Thickness(0,10,0,0)};
        b.Click+=(s,e)=>Review(entry);content.Children.Add(b);
      }
      var bubble=new Border{CornerRadius=new CornerRadius(11),Background=mine?SkinUI.Soft:SkinUI.Wash,
        Padding=new Thickness(13,10,13,10),Margin=new Thickness(mine?36:0,0,mine?0:36,10),Child=content};
      Get<StackPanel>("Messages").Children.Add(bubble);
      Get<ScrollViewer>("Feed").ScrollToEnd();
    }
    void Review(VersionEntry entry){
      if(pending!=null||closed)return;
      view=entry;
      var item=entry.Record;
      Label("Basis").Text="正在预览"+entry.Label+"   ·   "+Details(item);
      Get<Grid>("ChatPage").Visibility=Visibility.Collapsed;
      Get<Grid>("ReviewPage").Visibility=Visibility.Visible;
      Get<Button>("InspectBase").Visibility=Visibility.Collapsed;
      Label("ReviewTitle").Text=item.Title;
      Label("ReviewTitle").ToolTip=item.Title;
      Label("ReviewInfo").Text=entry.Summary;Label("ReviewInfo").ToolTip=entry.Summary;
      var box=Get<TextBox>("ContentPreview");
      box.Text=TerminalRevision.Preview(item);box.CaretIndex=0;box.ScrollToHome();
      if(Active)box.Focus();
      Get<Button>("SaveRevision").Visibility=entry==original||entry.Saved?Visibility.Collapsed:Visibility.Visible;
      Label("ReviewHint").Text=entry==original?"原版只读。返回讨论可继续修改。":entry.Saved?"已另存到「最近」，未运行。":
        (item.Script?"核对 "+box.Text.Length.ToString("N0")+" 字符。":"核对效果参数。")+"另存不会运行或替换原任务。";
    }
    void Back(){
      view=null;
      Describe();
      Get<TextBox>("ContentPreview").Clear();
      Get<Grid>("ChatPage").Visibility=Visibility.Visible;
      Get<Grid>("ReviewPage").Visibility=Visibility.Collapsed;
      Get<Button>("InspectBase").Visibility=Visibility.Visible;
      prompt.Focus();
    }
    void Save(){
      var entry=view;
      if(closed||pending!=null||entry==null||entry==original||entry.Saved)return;
      var error=save(entry.Record);
      if(error!=null){Label("ReviewHint").Text=error;return;}
      entry.Saved=true;entry.Button.Content="查看"+entry.Label+"  ·  已另存";
      Back();
      Label("Status").Text=entry.Label+"已另存到「最近」，可手动运行或收藏。原任务未变。";
    }
    async Task Send(){
      var text=prompt.Text.Trim();
      if(text.Length==0||closed||view!=null)return;
      if(text.Length>TerminalCommand.Limit||history.Length+text.Length>TerminalCommand.Limit*2){
        Label("Status").Text="讨论文字太长，未发送。请缩短要求或从已保存的版本新开讨论。";return;
      }
      if(client==null||!client.Current){
        Label("Status").Text="模型未配置或设置已变化，未发送。请结束讨论，确认模型设置后重新打开。";return;
      }
      var request=pending=new CancellationTokenSource();
      var ct=request.Token;
      request.CancelAfter(TimeSpan.FromMinutes(30));
      Get<StackPanel>("Welcome").Visibility=Visibility.Collapsed;
      RefreshComposer();
      try{
        int level=client.Effort(text);
        string prefix=client.Display(level)+"   ·   ";
        stage=prefix+"正在处理";elapsed.Restart();clock.Start();ShowProgress();
        var basis=latest;
        string prior=history.ToString();
        var progress=new Progress<string>(s=>{
          if(!closed&&request==pending){stage=prefix+s;ShowProgress();}
        });
        var answer=await Task.Run(()=>client.Reply(basis.Record,basis==original?tuning:"",prior,text,level,
          ((IProgress<string>)progress).Report,ct),ct);
        ct.ThrowIfCancellationRequested();
        if(closed)return;
        if(!client.Current)throw new InvalidOperationException(ModelFailure.Changed);
        history.Append("用户（基于").Append(basis.Label).Append("）\n").AppendLine(text);
        VersionEntry entry=null;
        if(answer.Proposal!=null){
          entry=latest=new VersionEntry{Label="第 "+(++number)+" 版",Summary=answer.Text,Record=answer.Proposal};
        }
        history.Append(client.Provider).Append(entry==null?"":"（已提出"+entry.Label+"）").Append('\n').AppendLine(answer.Text);
        prompt.Clear();Message(true,text);Message(false,answer.Text,entry);
        Describe();
        if(entry!=null)Label("Status").Text=entry.Label+"尚未保存。可预览后另存，或直接基于这版继续讨论。";
      }catch(OperationCanceledException){
        if(!closed)Label("Status").Text=elapsed.Elapsed.TotalMinutes>=30?"讨论超时，草稿已保留。":"已停止，草稿已保留。";
      }catch(Exception ex){
        if(!closed)Label("Status").Text=ex is InvalidOperationException?ex.Message:"这次讨论未完成，草稿已保留，请重试。";
      }finally{
        clock.Stop();elapsed.Stop();pending=null;request.Dispose();
        if(!closed){
          RefreshComposer();
          if(history.Length==0)Get<StackPanel>("Welcome").Visibility=Visibility.Visible;
          if(Active&&view==null&&Root.IsKeyboardFocusWithin)prompt.Focus();
        }
      }
    }
  }
}
