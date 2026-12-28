#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckTerminalDiscussion(){
      var home=Path.Combine(folder,"revision-dialog");
      const string shell="Windows PowerShell",script="Write-Output 'blue'",modified="Write-Output 'blue-green'";
      var source=EffectRecord.Program(shell,script,"示例色彩任务");
      source.DirectoryPath=@"C:\local-only\private-work";
      int calls=0;
      string received=null,reply="脚本会输出指定的颜色名称。";
      var slow=new TaskCompletionSource<string>();
      CancellationToken last=default;
      var host=new PanelApp(home,false);
      var owner=host.Window;
      owner.WindowStartupLocation=WindowStartupLocation.Manual;
      owner.Left=-6000;owner.Top=-3000;owner.ShowActivated=false;owner.ShowInTaskbar=false;
      owner.PreviewGotKeyboardFocus+=(s,e)=>e.Handled=true;
      var hub=host.TestHub;
      try{
        hub.CreateRevisionClient=()=>{
          var model=new ModelService();
          model.TestCodex=(rules,input,frame,token,progress)=>{
            calls++;received=input;last=token;
            Assert(frame==null&&model.TestPictures==null&&model.TestAgent==null&&model.TestSearch==null&&
              model.TestLinked==null&&model.TestDocuments==null&&!input.Contains(source.DirectoryPath)&&
              !input.Contains(source.Id)&&!input.Contains("other-private-script"),"Discussion: selected code and conversation only");
            return reply==null?slow.Task:Task.FromResult(reply);
          };
          return new RevisionClient(model,ModelProfile.Preset(ModelProfile.CodexId),()=>true,TerminalCommand.Limit,0);
        };
        var snow=EffectPlan.Parse("start snow pile=on","CMD",hub.Snapshot());
        Assert(hub.Apply(snow)==null&&hub.RecordPrograms(new[]{source,EffectRecord.Program(shell,"Write-Output 'other-private-script'","其他任务")})==null,
          "Discussion: synthetic tasks initialized without launching a shell");
        var starting=hub.Snapshot().Single();
        owner.Show();owner.UpdateLayout();
        int windows=Application.Current.Windows.Count;
        void Press(Button button){
          if(!button.IsVisible||!button.IsEnabled)throw new Exception("Missing panel action "+button.Name);
          button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));owner.UpdateLayout();
        }
        Press(host.Get<Button>("NavTerminal"));
        var center=(Grid)host.Get<ContentControl>("DeskContent").Content;
        Grid Current()=>(Grid)host.Get<ContentControl>("DeskConversation").Content;
        void Tap(string name)=>Press((Button)center.FindName(name));
        void Hit(string name)=>Press((Button)Current().FindName(name));
        Tap("DiscussCurrent");
        var live=Current();
        var livePrompt=(TextBox)live.FindName("Prompt");
        livePrompt.Text="本次特效草稿";
        Hit("ReturnToCenter");Tap("DiscussCurrent");
        Assert(live==Current()&&live.IsVisible&&livePrompt.Text=="本次特效草稿"&&calls==0,
          "Discussion: current task reopens in place, preserves draft and stays local");
        Hit("ReturnToCenter");
        Tap("RecentTab");Tap("DiscussRecord");
        Assert(Current()!=live&&((TextBox)Current().FindName("Prompt")).Text==""&&calls==0,
          "Discussion: recent record isolated from current task");
        Hit("ReturnToCenter");Tap("CurrentTab");Tap("DiscussCurrent");
        Hit("EndDiscussion");Hit("ConfirmEnd");
        Tap("RecentTab");
        Tap("RecordStar");Tap("FavoritesTab");Tap("DiscussRecord");
        var win=Current();
        Assert(Window.GetWindow(win)==owner&&Application.Current.Windows.Count==windows,
          "Discussion: current, recent and favorite actions share the control center");
        var prompt=(TextBox)win.FindName("Prompt");
        var messages=(StackPanel)win.FindName("Messages");
        var preview=(TextBox)win.FindName("ContentPreview");
        void Inspect(int index){
          var entry=(Border)messages.Children[index];
          var b=((StackPanel)entry.Child).Children.OfType<Button>().Single();
          b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));win.UpdateLayout();
        }
        async Task Ask(string text){
          prompt.Text=text;
          Hit("Send");
          await WaitFor(()=>!prompt.IsReadOnly,450);
          if(prompt.Text.Length!=0)throw new Exception("Discussion failed: "+((TextBlock)win.FindName("Status")).Text);
        }
        DrawTaskCenter(owner,"discussion-start");
        Hit("InspectBase");
        Assert(preview.Text==script&&!((Button)win.FindName("SaveRevision")).IsVisible&&calls==0,
          "Discussion: inspecting original makes no request and has no save action");
        Hit("Return");Hit("Explain");
        Assert(InternalIme.Eligible(owner,prompt)&&prompt.Text.Length>0&&calls==0,"Discussion: EEVEE and local suggestions");
        Hit("ReturnToCenter");
        Tap("RecentTab");((ListBox)center.FindName("Records")).SelectedIndex=1;
        DrawTaskCenter(owner,"discussion-center");
        Press(host.Get<Button>("ResumeDiscussion"));
        Assert(Current()==win&&InternalIme.Eligible(owner,prompt),"Discussion: resume restores the same editable view");
        await Ask("解释一下原理");
        Assert(calls==1&&received.Contains(script)&&hub.Recent().Length==2&&messages.Children.Count==3,
          "Discussion: switching rows never retargets, explanation does not create a version");
        reply="改为蓝绿色。\n"+TerminalRevision.Begin+"\nps 蓝绿色示例\n"+modified+"\n"+TerminalRevision.End;
        await Ask("改成蓝绿色");
        Assert(received.Contains("解释一下原理")&&received.Contains("脚本会输出")&&hub.Recent().Length==2,
          "Discussion: follow-up includes prior question and answer, draft not auto-saved");
        DrawTaskCenter(owner,"discussion-conversation");
        Inspect(4);
        Assert(preview.Text==modified&&preview.IsReadOnly&&hub.Favorites().Single().Command==script,
          "Discussion: full read-only preview leaves original intact");
        DrawTaskCenter(owner,"discussion-preview");
        Hit("Return");
        reply=reply.Replace("blue-green","orange").Replace("蓝绿色","橙色");
        await Ask("换成橙色");
        Assert(received.Contains(modified)&&!received.Contains(script)&&hub.Recent().Length==2,
          "Discussion: next revision uses latest unsaved code");
        Inspect(4);Hit("SaveRevision");
        var version=hub.Recent().First();
        Assert(version.Command==modified&&version.DirectoryPath==source.DirectoryPath&&!version.Executed&&!version.Starred&&
          !version.AtLogin&&version.Id!=source.Id&&hub.Favorites().Single().Command==script&&hub.Snapshot().Single()==starting&&
          ((TextBox)center.FindName("RecordCommand")).Text==modified,
          "Discussion: saves precisely the reviewed version as a new local record, selects it without running");
        Inspect(4);
        Assert(!((Button)win.FindName("SaveRevision")).IsVisible,"Discussion: a revision can only be saved once");
        Hit("Return");
        reply=null;prompt.Text="保留这条草稿";Hit("Send");await WaitFor(()=>calls==4);
        Hit("Send");slow.SetResult("不应追加");await WaitFor(()=>!prompt.IsReadOnly);
        Assert(last.IsCancellationRequested&&prompt.Text=="保留这条草稿"&&messages.Children.Count==7&&hub.Recent().Length==3,
          "Discussion: cancellation retains input and ignores a late response");
        owner.Hide();
        Assert(host.InDiscussion&&hub.Busy&&hub.Snapshot().Single()==starting,
          "Discussion: hiding the control center keeps the conversation and running task");
        owner.Show();owner.UpdateLayout();
        Assert(Current()==win&&prompt.Text=="保留这条草稿"&&messages.Children.Count==7,
          "Discussion: reopening the panel restores the draft and conversation");
        Hit("EndDiscussion");Hit("ConfirmEnd");
        Assert(!host.InDiscussion&&Current()==null&&hub.Snapshot().Single()==starting,
          "Discussion: ending the session never stops a live task");
      }finally{owner.Close();}
      using(var fresh=new EffectHub(true,home)){
        Assert(fresh.Recent().First().Command==modified&&fresh.Favorites().Single().Command==script&&fresh.RunningCount==0,
          "Discussion: original favorite and new version survive encrypted re-open without auto-start");
      }
      var library=new EffectLibrary(null);
      var full=Enumerable.Range(0,EffectLibrary.Keep).Select(i=>EffectRecord.Program(shell,"Write-Output "+i,"示例")).ToArray();
      library.AddBatch(full);
      var copy=EffectRecord.Program(shell,modified,"副本");
      Assert(library.AddRevision(copy,full.Last().Id)==null&&library.Rows(false).Length==EffectLibrary.Keep&&
        library.Rows(false).Last().Id==full.Last().Id&&library.AddRevision(copy,full.Last().Id)!=null,
        "Discussion: saving at the history limit retains the selected oldest original and rejects duplicate saves");
    }
  }
}
#endif
