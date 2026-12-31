using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal partial class PanelApp {
    enum BriefConsent { Skip,Once,Automatic }
    sealed class BriefJob {
      internal string Project,TaskId,Error;
      internal bool Once;
      internal long Captured,Epoch;
      internal CancellationTokenSource Stop;
    }
    // One live operation per snapshot. The viewer can close and reopen
    // without losing the result or making a second model request.
    readonly Dictionary<string,BriefJob> briefJobs=new Dictionary<string,BriefJob>();
    event Action<string> BriefUpdated;
    void CloseBriefs(){
      foreach(var job in briefJobs.Values)job.Stop?.Cancel();
      briefJobs.Clear();
      BriefUpdated=null;
    }
    static BriefConsent ConfirmBrief(Window owner,string project,string task,int images,bool enableOnly,ModelProfile writer){
      var dialog=new Window{Owner=owner,Title="EEVEE · 快照总结",WindowStartupLocation=WindowStartupLocation.CenterOwner,
        ResizeMode=ResizeMode.NoResize,Width=Math.Min(492,SystemParameters.WorkArea.Width-20),SizeToContent=SizeToContent.Height,
        Background=SkinUI.Paper,Foreground=SkinUI.Ink,FontFamily=owner.FontFamily,Icon=SkinUI.Current.Buddy,ShowInTaskbar=false};
      var layout=new StackPanel{Margin=new Thickness(20,17,20,18)};
      dialog.Content=layout;
      var head=new DockPanel();
      head.Children.Add(SkinUI.Mascot(38,10));
      head.Children.Add(new TextBlock{Text=enableOnly?"为这个子任务开启自动总结？":"用 "+writer.Name()+" 整理这份快照？",
        FontSize=17,FontWeight=FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center});
      layout.Children.Add(head);
      layout.Children.Add(new Border{CornerRadius=new CornerRadius(8),Padding=new Thickness(12,9,12,9),
        Background=SkinUI.Wash,Margin=new Thickness(0,10,0,10),Child=new TextBlock{Text=project+"  /  "+task,
          TextWrapping=TextWrapping.Wrap,FontSize=14,Foreground=SkinUI.Ink,FontWeight=FontWeights.SemiBold}});
      string payload=images>0?"正文和已勾选的 "+images+" 张图片":"已保存的正文";
      string cost=writer.Codex()?"，消耗当前账号额度。":writer.PrivatePictures&&!writer.Has(ModelFeatures.DirectPictures)&&(enableOnly||images>0)?
        "。有图片时由 "+writer.Adapter.ReaderName+" 识图、所选模型总结，可能产生两次 API 费用。":"，可能产生 API 费用。";
      layout.Children.Add(new TextBlock{Text=(enableOnly?"开启后，每次保存该子任务下的网页快照时，都会将正文和勾选的图片":
        "本次将把"+payload)+"发给 "+writer.Name()+cost+"摘要加密保存在本机。此操作不会为 AI 指令开通资料读取权限。"+
        (enableOnly?"":"\n选择「开启自动总结」后，该子任务以后保存的网页快照也会自动总结。"),
        TextWrapping=TextWrapping.Wrap,LineHeight=22,Foreground=SkinUI.Ink,FontSize=13});
      var actions=new WrapPanel{Margin=new Thickness(0,16,0,0),HorizontalAlignment=HorizontalAlignment.Right};
      layout.Children.Add(actions);
      var choice=BriefConsent.Skip;
      Button Option(string name,string text,BriefConsent selected){
        var b=StitchWindow.Chip(name,text,text,()=>{choice=selected;dialog.Close();});
        actions.Children.Add(b);return b;
      }
      Option("SkipBrief",enableOnly?"取消":"仅保存在本机",BriefConsent.Skip).IsCancel=true;
      if(!enableOnly)Option("OnceBrief","只总结这次",BriefConsent.Once);
      Option("AllowBrief","开启自动总结",BriefConsent.Automatic).Background=SkinUI.Selected;
      dialog.ShowDialog();
      return choice;
    }
    void ViewTaskSnapshot(LibraryMaterial item,bool afterSave=false){
      var book=taskBook;
      var writer=profile;
      var epoch=book.ModelEpoch;
      string project=item.ProjectId,task=item.TaskId,site=item.MaterialId;
      var state=book.Snapshot();
      var row=state.Items.Find(t=>t.Id==task);
      var page=row?.Materials.Find(m=>m.ProjectId==project&&m.Id==site&&m.Website);
      var parent=state.Projects.Find(p=>p.Id==project);
      if(page==null||page.Captured<=0||parent==null){DrawTasks();LibraryMessage("快照已清除或解绑，请重新选择。");return;}
      long time=page.Captured;
      if(briefJobs.TryGetValue(site,out var old)&&(old.Captured!=time||old.Epoch!=epoch)){
        old.Stop?.Cancel();briefJobs.Remove(site);
      }
      TaskWebPreview viewer=null;
      bool Auto()=>book.BriefAllowed(project,task);
      bool CanGenerate()=>!closing&&book==taskBook&&writer==profile&&book.ModelCurrent(writer,epoch)&&book.BriefCurrent(project,task,site,time);
      TaskBrief Saved()=>book.ReadBrief(project,task,site,time);
      void Update(string id){
        if(id!=site||closing||viewer==null)return;
        briefJobs.TryGetValue(site,out var job);
        viewer.UpdateBrief(Saved(),job?.Stop!=null,job?.Error,Auto());
      }
      void Error(string message){
        if(viewer!=null)viewer.UpdateBrief(Saved(),false,message,Auto());
        else LibraryMessage(message);
      }
      bool Toggle(bool on){
        if(on&&!book.ModelCurrent(writer,epoch)){Error("请先在「AI 能力」中允许当前模型使用任务和应用上下文。");return false;}
        if(on&&!CanGenerate()){Error("请先启用此项目的查询权限，并确认子任务未归档。");return false;}
        if(on&&(ConfirmBrief(viewer??Window,parent.Title,row.Title,page.Pictures.Length,true,writer)!=BriefConsent.Automatic||!CanGenerate()))return Auto();
        if(!book.SetBriefAllowed(project,task,on)){Error("自动总结设置未保存，请检查项目状态。");return Auto();}
        if(!on)foreach(var work in briefJobs.Values.Where(j=>!j.Once&&j.Project==project&&j.TaskId==task).ToArray())
          work.Stop?.Cancel();
        return Auto();
      }
      bool Start(){
        if(!book.ModelCurrent(writer,epoch)){Error("快照已保存在本机。请先在「AI 能力」中允许当前模型使用任务和应用上下文。");return false;}
        if(!CanGenerate()){Error("快照已保存在本机。请启用项目查询并确认子任务未归档后再总结。");return false;}
        if(briefJobs.TryGetValue(site,out var running)&&running.Stop!=null)return true;
        var consent=Auto()?BriefConsent.Automatic:ConfirmBrief(viewer??Window,parent.Title,row.Title,page.Pictures.Length,false,writer);
        if(consent==BriefConsent.Skip||!CanGenerate())return false;
        bool once=consent==BriefConsent.Once;
        if(!once&&!Auto()&&!book.SetBriefAllowed(project,task,true)){Error("未保存授权，本次没有发送快照。");return false;}
        _=RunBrief(book,project,task,site,time,once,writer,epoch);
        return true;
      }
      if(afterSave&&!Start())return;
      var images=page.Pictures.Select(id=>book.LoadTaskPicture(project,task,site,id)).ToArray();
      viewer=new TaskWebPreview(page.Label,page.Snapshot,images,Saved(),time,Auto(),()=>Start(),Toggle){Owner=Window};
      BriefUpdated+=Update;
      try{Update(site);viewer.ShowDialog();}
      finally{BriefUpdated-=Update;}
    }

    async Task RunBrief(TaskBook book,string project,string task,string site,long time,bool once,ModelProfile writer,long epoch){
      var client=service;
      var stop=new CancellationTokenSource(TimeSpan.FromMinutes(3));
      var job=new BriefJob{Project=project,TaskId=task,Captured=time,Epoch=epoch,Once=once,Stop=stop};
      briefJobs[site]=job;
      BriefUpdated?.Invoke(site);
      try{
        await Task.Run(()=>TaskBrief.Generate(book,project,task,site,time,once,client,writer,epoch,stop.Token));
      }catch(TaskBrief.Failure e){job.Error=e.Message;}
       catch(OperationCanceledException){job.Error="总结已取消或超时，原快照仍保存在本机。";}
       catch(Exception){job.Error="总结未完成。原快照仍保存在本机，请检查模型连接和图片支持后重试。";}
      finally{
        job.Stop=null;stop.Dispose();
        if(!closing&&book==taskBook&&briefJobs.TryGetValue(site,out var active)&&active==job){
          if(job.Error==null||!book.ModelCurrent(writer,epoch)||!book.BriefCurrent(project,task,site,time))briefJobs.Remove(site);
          BriefUpdated?.Invoke(site);
          if(currentPage=="TasksPage")DrawTasks();
        }
      }
    }
  }
}
