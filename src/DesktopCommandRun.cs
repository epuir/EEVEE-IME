using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace EeveeIme {
  internal partial class PanelApp {
    sealed partial class DesktopCommandView {
      void RequestStop(){
        if(!running||stopRequested)return;
        stopRequested=true;
        stop.IsEnabled=false;
        owner.desktopTabs.Refresh();
        Status("正在停止本次任务…");
      }
      async void Launch(){
        var version=Current;
        if(Busy||quitting||!DesktopCommands.CanRun(version?.Option,owner.CommandLimit))return;
        showOutput=showScript=false;Render();
        bool confirmed;
#if CHECK
        if(TestConfirm!=null)confirmed=TestConfirm(version.Option);
        else
#endif
        confirmed=TerminalPreviewWindow.Confirm(owner.Window,version.Option,version.Title+"  ·  "+version.Model);
        if(!confirmed||quitting||Busy||Current!=version||!DesktopCommands.CanRun(version.Option,owner.CommandLimit))return;
        running=true;stopRequested=false;requestError=null;
        version.Result=null;
        Render();Status("正在启动独立后台任务…");
        var elapsed=Stopwatch.StartNew();
        var token=lifetime.Token;
        try{
          // A lost reply must never cause a second launch. Only read or stop
          // the exact run we received, even when another copy is running.
          var state=await owner.effects.StartDesktopAsync(version.Option.Record,token);
          var id=state.Id;
          bool warned=false,stopSent=false;
          while(!quitting&&state.Running){
            if(string.IsNullOrEmpty(id)||state.Id!=id)throw new InvalidOperationException();
            var previous=version.Result;
            version.Result=state;
            if(previous==null||showOutput&&(previous.Output!=state.Output||previous.Stderr!=state.Stderr))Render();
            int seconds=(int)elapsed.Elapsed.TotalSeconds;
            if(stopRequested)Status("正在停止本次任务…");
            else if(seconds>=120){
              Status("已运行 "+seconds+" 秒。若任务没有响应，可点「停止任务」。",true);
              if(!warned){Notify("任务仍在运行，可返回查看或停止");warned=true;}
            }else Status("后台运行中 · "+seconds+" 秒 · 可在「当前」中查看或停止任务");
            await Task.Delay(400,token);
            bool stopNow=stopRequested&&!stopSent;
            stopSent|=stopNow;
            state=await owner.effects.ReadDesktopAsync(id,stopNow,token);
          }
          if(quitting)return;
          if(state.Error==null&&(string.IsNullOrEmpty(id)||state.Id!=id))throw new InvalidOperationException();
          version.Result=state;
        }catch(OperationCanceledException)when(quitting){return;}
        catch(Exception){
          version.Result=DesktopRunStatus.Failed("没有取得运行状态。请先在任务中心核对，避免重复运行。");
        }finally{
          running=false;stopRequested=false;
          if(!quitting)owner.deskView.CommandFinished();
        }
        if(quitting)return;
        showOutput=true;showScript=false;
        var result=version.Result;
        if(closeAfterStop){
          closeAfterStop=false;
          if(result.Stopped||result.ExitCode.HasValue){owner.RemoveDesktopCard(this);return;}
        }
        Render();
        bool problem=DesktopCommands.Issue(result);
        Notify(problem?"运行异常":result.Stopped?"任务已停止":"任务已完成",problem);
      }

      // The read-only preview is the exact text passed to the model. Keep
      // editing separate so a diagnostic cannot change the original script.
      string ReviewRepair(Version v,ModelProfile writer,int limit,bool effect){
        string diagnostic=DesktopCommands.Diagnostic(v.Option,v.Result);
#if CHECK
        if(TestReview!=null){
          var sample=DesktopCommands.RepairRequest(prompt,v.Option,diagnostic,limit,!LegacySource);
          return TestReview(sample)?sample:null;
        }
#endif
        var area=SystemParameters.WorkArea;
        var dialog=new System.Windows.Window{
          Owner=owner.Window,Title="EEVEE · 核对 AI 修复内容",WindowStartupLocation=WindowStartupLocation.CenterOwner,
          Width=Math.Min(635,area.Width-16),Height=Math.Min(590,area.Height-20),ShowInTaskbar=false,
          MinWidth=Math.Min(430,area.Width-16),MinHeight=Math.Min(390,area.Height-20),
          Background=SkinUI.Paper,Foreground=SkinUI.Ink,FontFamily=owner.Window.FontFamily,FontSize=14
        };
        new InternalIme(dialog);
        var root=new DockPanel{Margin=new Thickness(18,16,12,14)};
        DesktopWindowFrame.Mount(dialog,root,"核对 AI 修复内容");
        var fields=new StackPanel{Margin=new Thickness(0,0,6,5)};
        DockPanel.SetDock(fields,Dock.Top);root.Children.Add(fields);
        var title=Label("发送给 "+writer.Name()+" · "+DesktopCommands.Source(writer)+" 之前",SkinUI.Ink,18);
        title.FontWeight=FontWeights.SemiBold;fields.Children.Add(title);
        var hint=Label(effect?"描述预期和实际效果，例如「有声音，但屏幕没有出现数字」。":
          "可删改下方报错或补充说明。请检查脚本、路径和报错中是否含有隐私。",SkinUI.Muted);
        hint.Margin=new Thickness(0,7,0,8);fields.Children.Add(hint);
        var notes=Box("可编辑的报错或效果反馈");
        notes.Height=92;notes.MaxLength=9000;
        fields.Children.Add(notes);
        var previewTitle=Label("将发送的完整内容 · 不附截图和标准输出",SkinUI.Accent);
        previewTitle.Margin=new Thickness(0,12,0,5);fields.Children.Add(previewTitle);
        var bottom=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,9,0,0)};
        DockPanel.SetDock(bottom,Dock.Bottom);root.Children.Add(bottom);
        var preview=Box("将发送的完整内容",true);
        preview.Margin=new Thickness(0,0,6,0);
        root.Children.Add(preview);
        var back=ActionButton(bottom,"取消",()=>dialog.DialogResult=false);
        back.IsCancel=true;
        string approved=null;
        var submit=ActionButton(bottom,"确认发送并修复",()=>{
          approved=preview.Text;
          dialog.DialogResult=true;
        },true);
        void Update(){
          submit.IsEnabled=false;
          try{
            if(effect&&string.IsNullOrWhiteSpace(notes.Text)){
              preview.Text="先补充效果反馈，再核对要发送的内容。";return;
            }
            string note=effect?DesktopCommands.Summary(v.Result)+"\n用户反馈\n"+notes.Text:notes.Text;
            preview.Text=DesktopCommands.RepairRequest(prompt,v.Option,note,limit,!LegacySource);
            submit.IsEnabled=true;
          }catch(InvalidOperationException e){preview.Text=e.Message;}
        }
        notes.Text=effect?"":diagnostic;
        notes.TextChanged+=(s,e)=>Update();
        Update();
        dialog.Loaded+=(s,e)=>{if(effect)notes.Focus();else back.Focus();};
        return dialog.ShowDialog()==true?approved:null;
      }
      async void Repair(bool effect){
        var v=Current;
        if(Busy||quitting||v==null)return;
        try{
          var writer=owner.profile;
          int limit=owner.CommandLimit;
          if(choices.Items.Count>=16)throw new InvalidOperationException("已保留 16 份方案和修复版。请先收藏需要的版本，再新建指令。");
          if(!writer.Configured)throw new InvalidOperationException("请先在「AI 能力」中设置可用模型。");
          var sceneRequest=v.Option.Host==SceneProgram.Host?SceneRequest(writer):null;
          var approved=ReviewRepair(v,writer,limit,effect);
          if(approved==null||quitting||Current!=v||Busy)return;
          if(writer!=owner.profile||limit!=owner.CommandLimit)throw new InvalidOperationException(ModelFailure.Changed);
          TerminalOption item;
          if(sceneRequest!=null){
            var items=await Schedule(writer,limit,true,ct=>SceneGeneration.Repair(sceneRequest,approved,limit,ct,!LegacySource));
            item=items[0];
          }else{
            var review=EffectReview.For(prompt,TerminalVisual.From(prompt)!=null);
            item=await Schedule(writer,limit,true,ct=>owner.RepairOption(v.Option,writer,limit,
              ReasoningPolicy.ForRole(writer,prompt),ct,review,approved,independent:true));
          }
          Add(item,writer,repaired:true);
          choices.SelectedIndex=choices.Items.Count-1;
          EndRequest();
          if(item.Ready)Status("修复版已通过静态检查，尚未运行。");
          Notify(item.Ready?"修复版待确认":"修复未通过检查",!item.Ready);
        }catch(Exception ex){FailedRequest(ex);}
      }
    }
  }
}
