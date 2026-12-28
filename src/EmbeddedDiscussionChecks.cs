#if CHECK
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckEmbeddedDiscussions(){
      var slot=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
      var panel=new DockPanel();
      var owner=new Window{Content=panel,WindowStyle=WindowStyle.None,Width=612,Height=568,
        WindowStartupLocation=WindowStartupLocation.Manual,Left=-6000,Top=-3000,ShowActivated=false,ShowInTaskbar=false};
      owner.PreviewGotKeyboardFocus+=(s,e)=>e.Handled=true;
      var source=EffectRecord.Program("Windows PowerShell","Write-Output 'gold'","示例任务");
      var reply=new TaskCompletionSource<string>();
      var token=CancellationToken.None;
      int calls=0,saves=0;
      string saved=null;
      RevisionClient Create(){
        var service=new ModelService();
        service.TestCodex=(rules,input,frame,ct,progress)=>{token=ct;Interlocked.Increment(ref calls);return reply.Task;};
        return new RevisionClient(service,ModelProfile.Preset(ModelProfile.CodexId),()=>true,TerminalCommand.Limit,0);
      }
      string Save(EffectRecord proposal,string id){
        if(id!=source.Id||proposal.Id==source.Id)throw new Exception("Missing discussion snapshot");
        saves++;saved=proposal.Command;return null;
      }
      using(var discussions=new EmbeddedDiscussions(owner,page=>slot.Content=page,()=>slot.Content=null,Create,Save)){
        DockPanel.SetDock(discussions.ResumeButton,Dock.Top);
        panel.Children.Add(discussions.ResumeButton);panel.Children.Add(slot);
        try{
          owner.Show();
          void Open(){discussions.Open("current:1",source,source.Title,"");owner.UpdateLayout();}
          Open();
          var grid=(Grid)slot.Content;
          var prompt=(TextBox)grid.FindName("Prompt");
          var messages=(StackPanel)grid.FindName("Messages");
          void Click(Button button){
            owner.UpdateLayout();
            if(!button.IsVisible||!button.IsEnabled)throw new Exception("Hidden discussion action "+button.Name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));owner.UpdateLayout();
          }
          void Hit(string name)=>Click((Button)grid.FindName(name));
          Assert(discussions.Active&&!discussions.Busy&&Window.GetWindow(prompt)==owner&&calls==0,
            "Embedded discussion: real panel child, empty composer does not block updates");
          prompt.Text="改为蓝色";Hit("ReturnToCenter");
          Assert(!discussions.Active&&slot.Content==null&&discussions.Busy&&calls==0,"Embedded discussion: leave keeps draft locally");
          Click(discussions.ResumeButton);
          Assert(slot.Content==grid&&prompt.Text=="改为蓝色","Embedded discussion: resume restores the same composer");
          Hit("Send");await WaitFor(()=>calls==1);
          Hit("ReturnToCenter");
          Assert(!discussions.Active&&slot.Content==null&&prompt.IsReadOnly&&
                 !InternalIme.Eligible(owner,prompt)&&discussions.Busy,
            "Embedded discussion: returning to the list keeps the pending request and revokes input");
          var other=EffectRecord.Program("Windows PowerShell","Write-Output 'green'","另一项任务");
          discussions.Open("record:2",other,other.Title,"");owner.UpdateLayout();
          var second=(Grid)slot.Content;
          var draft=(TextBox)second.FindName("Prompt");
          Assert(second!=grid&&draft.Text==""&&!draft.IsReadOnly&&InternalIme.Eligible(owner,draft),
            "Embedded discussion: a second task has its own editable draft");
          draft.Text="留给另一项任务";
          Open();
          Assert(discussions.Active&&slot.Content==grid&&calls==1&&!token.IsCancellationRequested,
            "Embedded discussion: resume without cancellation or repeated send");
          reply.SetResult("已改为蓝色。\n"+TerminalRevision.Begin+"\nps 蓝色\nWrite-Output 'blue'\n"+TerminalRevision.End);
          await WaitFor(()=>!prompt.IsReadOnly,450);
          Assert(InternalIme.Eligible(owner,prompt),"Embedded discussion: composer regains EEVEE after completing the request");
          discussions.Open("record:2",other,other.Title,"");owner.UpdateLayout();
          Assert(slot.Content==second&&draft.Text=="留给另一项任务"&&calls==1,
            "Embedded discussion: a completed reply does not overwrite another task's draft");
          Click((Button)second.FindName("EndDiscussion"));Click((Button)second.FindName("ConfirmEnd"));
          Click(discussions.ResumeButton);
          Assert(slot.Content==grid&&messages.Children.Count==3,"Embedded discussion: ending one session keeps the other reply");
          var bubble=(Border)messages.Children[messages.Children.Count-1];
          Click(((StackPanel)bubble.Child).Children.OfType<Button>().Single());
          Hit("ReturnToCenter");Open();
          Assert(((TextBox)grid.FindName("ContentPreview")).Text=="Write-Output 'blue'"&&saves==0,
            "Embedded discussion: returning to the list preserves an unsaved preview");
          Hit("SaveRevision");
          Assert(saves==1&&saved=="Write-Output 'blue'"&&source.Command=="Write-Output 'gold'",
            "Embedded discussion: explicit save only, original intact");
          Hit("EndDiscussion");Hit("KeepDiscussing");
          Assert(discussions.Active&&discussions.Busy,"Embedded discussion: cancel preserves ongoing conversation");
          reply=new TaskCompletionSource<string>();prompt.Text="继续";Hit("Send");await WaitFor(()=>calls==2);
          Hit("EndDiscussion");Hit("ConfirmEnd");
          bool cancelled=token.IsCancellationRequested;
          reply.SetResult("迟到的答复");
          Assert(cancelled&&!discussions.Busy&&!discussions.Active&&!discussions.ResumeButton.IsVisible&&saves==1,
            "Embedded discussion: explicit end cancels pending request and releases update lock");
        }finally{owner.Close();}
      }
    }
  }
}
#endif
