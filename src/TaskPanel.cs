using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace EeveeIme {
  internal partial class PanelApp {
    internal TaskBook taskBook;
    readonly DispatcherTimer workTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
    bool drawingTasks,taskOverlay;
    string deleteId,forgetId;
    readonly List<string> appChoices=new List<string>(TaskBook.WorkApps);
    void RecordConfirmed(string spelling,bool wasFull,string text,string app){
      _=RecordTopic(app,text,0);habits.Record(spelling,wasFull,text,app);
    }
    async Task RecordTopic(string app,string text,uint caller){
      var book=taskBook;
      long epoch=book.ModelEpoch;
      if(book.ActiveTopics&&CommandField.Browser(app)){
        // The host's URL input scope already blocks learning. In browsers
        // without this hint, require the original focused page as well.
        var t=Native.Capture(IntPtr.Zero);
        if(t==null||caller!=0&&t.Process!=caller||t.App!=app||!await CommandField.PageEditor(t).ConfigureAwait(false))return;
        if(!book.ActiveTopics)return;
      }
      book.Record(app,text,epoch);
    }
    void InitTasks(string directory){
      taskBook=new TaskBook(directory,profile){Service=writer=>!closing&&profile==writer?service:null};
#if !CHECK
      // Import a per-user provider choice made while a previous release was
      // still running. Only the new broker migrates its own encrypted store.
      if(system&&profile.Codex())try{
        using(var options=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(ImeOptions,true)){
          if(options?.GetValue("PendingTopics248") is int topics&&topics==1&&taskBook.ConfigureTopics(true,true,true))
            options.DeleteValue("PendingTopics248",false);
          if(options?.GetValue("PendingCodexTaskSummary") is int requested&&requested==1&&taskBook.UseSummary(true))
            options.DeleteValue("PendingCodexTaskSummary",false);
        }
      }catch{}
#endif
      InitProjectControls();InitTopics();
      var book=taskBook;
      var log=book.Dialogues;
      book.Changed=()=>{
        if(!closing)Window.Dispatcher.BeginInvoke(new Action(()=>{
          if(closing||book!=taskBook)return;
          var epoch=book.ModelEpoch;
          foreach(var job in briefJobs.Values.Where(j=>j.Epoch!=epoch).ToArray())job.Stop?.Cancel();
          if(log!=book.Dialogues){
            // Do not offer a pending file selection or draft from another service.
            log=book.Dialogues;
            CancelProjectDelete();CloseProjectEditor();
            appChoices.Clear();appChoices.AddRange(TaskBook.WorkApps);
            topicSelection=topicEdit=topicDelete=deleteId=forgetId=null;
            foreach(string name in new[]{"WorkTitle","TopicTitle","TopicSummary","TopicPreference"})Get<TextBox>(name).Clear();
          }
          DrawTasks();
        }));
      };
      workTimer.Tick+=(s,e)=>{
        taskBook.ExpireWork();
        if(taskBook.NeedsUpdate)_=Task.Run(()=>taskBook.Update());
        if(currentPage=="TasksPage"){
          if(taskBook.Busy||taskBook.NeedsUpdate)Label("WorkStatus").Text=taskBook.Status;
          if(lastReport!=taskBook.ProjectReport)DrawTasks();
          B("WorkNow").IsEnabled=taskBook.NeedsUpdate;
        }
        if(currentPage=="Compose"&&Window.IsVisible)TaskBadge();
      };
      if(system)workTimer.Start();
      On("TaskButton",OpenTasks);On("WorkBack",TasksBack);
      On("WorkNew",()=>{
        var input=Get<TextBox>("WorkTitle");
        if(!taskBook.Create(input.Text)){
          Label("WorkStatus").Text="请使用不同的简短任务名，避开敏感内容。最多保留 96 个任务。";return;
        }
        input.Clear();TaskChanged();
      });
      On("WorkForget",()=>{
        string id=taskBook.Snapshot().Active;
        if(id==null)return;
        if(forgetId!=id){forgetId=id;B("WorkForget").Content="确认清空";return;}
        forgetId=null;
        bool cleared=taskBook.ClearDialogue(id);
        DrawTasks();
        Label("WorkStatus").Text=cleared?"已清空本任务对话和查证线索，保留摘要及项目关联。":"清空失败，请检查数据目录。";
      });
      On("WorkDelete",()=>{
        var state=taskBook.Snapshot();
        if(state.Active==null)return;
        if(state.Items.Any(t=>t.Id==state.Active&&t.Materials.Count>0)){
          if(!ConfirmTaskMaterialLoss(state.Active))return;
        }else if(deleteId!=state.Active){deleteId=state.Active;B("WorkDelete").Content="确认删除";return;}
        taskBook.Delete(state.Active);TaskChanged();
      });
      On("WorkNow",async ()=>{
        B("WorkNow").IsEnabled=false;
        await Task.Run(()=>taskBook.Update(true));
        if(!closing)DrawTasks();
      });
      On("WorkAddApp",()=>{
        var pick=new Microsoft.Win32.OpenFileDialog{Filter="Windows 应用程序|*.exe",Title="允许 EEVEE 在此应用中使用项目查询和任务记忆"};
        if(pick.ShowDialog(Window)!=true)return;
        var app=AppScope.FromFile(pick.FileName);
        if(app==null||taskBook.Snapshot().Apps.Contains(app))return;
        if(taskBook.Snapshot().Apps.Length>=40){Label("WorkStatus").Text="允许的软件已达 40 个。";return;}
        if(!appChoices.Contains(app))appChoices.Add(app);
        taskBook.Apps(taskBook.Snapshot().Apps.Concat(new[]{app}));TaskChanged();
      });
      var enabled=Get<CheckBox>("WorkEnabled");
      enabled.Click+=(s,e)=>{taskBook.Enable(enabled.IsChecked==true);TaskChanged();};
      Get<ComboBox>("WorkPicker").SelectionChanged+=(s,e)=>{
        var picker=Get<ComboBox>("WorkPicker");
        if(drawingTasks||picker.SelectedIndex<0)return;
        taskBook.Select((picker.SelectedItem as TaskBook.Entry)?.Id);TaskChanged();
      };
      TaskBadge();
    }
    void TaskChanged(){
      CancelProjectDelete();
      forgetId=deleteId=null;pending?.Cancel();CancelExpand();ClearMemory();
      // Invalidate the same-field commit cache on the next native spelling.
#if !CHECK
      if(imeContext)try{
        using(var options=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(ImeOptions))
          options.SetValue("ContextEpoch",Guid.NewGuid().GetHashCode()|1);
      }catch{}
#endif
      DrawTasks();
    }
    void TaskBadge(){
      var current=taskBook.Hint(CurrentApp);
      Label("WorkBadge").Text=current==null?"对话任务":current.Title;
      B("TaskButton").ToolTip=(current==null?"选择对话任务":current.Title+"  "+current.Summary)+(HotRegistered("Tasks")?"  "+KeyHint("Tasks"):"");
    }
    void OpenTasks(){
      if(closing||transferring)return;
      if(currentPage!="TasksPage"){
        taskOverlay=!Window.IsVisible;
        if(taskOverlay)target=commandTarget=null;
        Page("TasksPage");
      }
      forgetId=deleteId=null;DrawTasks();
      if(system){Window.Show();Window.WindowState=WindowState.Normal;Window.Activate();Native.SetForegroundWindow(hwnd);}
    }
    void TasksBack(){
      bool hide=taskOverlay;taskOverlay=false;
      if(hide){Window.Hide();Page("HomePage");}else GoHub(taskOrigin);
    }
    void DrawTasks(){
      TaskBadge();
      if(currentPage!="TasksPage")return;
      drawingTasks=true;
      try{
        var s=taskBook.Snapshot();
        var active=s.Items.Find(t=>t.Id==s.Active);
        var picker=Get<ComboBox>("WorkPicker");
        if(!picker.IsDropDownOpen){
          picker.ItemsSource=new object[]{"自动识别任务"}.Concat(s.Items.Cast<object>()).ToList();
          picker.SelectedIndex=s.Pinned&&active!=null?s.Items.IndexOf(active)+1:0;
        }
        DrawProjects(s,active);DrawTopics(s);
        var enabled=Get<CheckBox>("WorkEnabled");enabled.IsChecked=s.Enabled;
        var expired=active!=null&&!s.Pinned&&DateTime.UtcNow.Ticks-active.Last>TimeSpan.FromMinutes(30).Ticks;
        var project=s.Projects.Find(p=>p.Id==s.PinnedProject);
        Label("WorkCurrent").Text=active==null?"等待工作线索":(s.Pinned?"已固定  ":expired?"已过期  ":"自动  ")+active.Title+
          (project==null?"":"  ·  "+project.Title);
        Label("WorkSummary").Text=active==null?"选择已有任务即可固定，也可以创建一个新任务。":
          !string.IsNullOrEmpty(active.Summary)?active.Summary:
          s.Enabled&&s.CodexSummary&&taskBook.ContextReady?"暂时按任务名理解输入，"+profile.Name()+" 会根据后续选词补充摘要。":"暂无摘要，可手动编辑任务。";
        Label("WorkDialogue").Text=!taskBook.ContextReady?"当前模型未获工作空间授权。任务保存在本机，仍可手动管理。":
          !s.Enabled||active==null?"启用后，同一任务的指令框可共享对话。":
          "同任务共享问答 · 每次最多参考 20 轮。记录在本机加密保存，相关内容会发给 "+profile.Name()+"。";
        B("WorkForget").IsEnabled=active!=null;
        B("WorkForget").Content=forgetId!=null&&forgetId==s.Active?"确认清空":"清空对话";
        Label("WorkStatus").Text=taskBook.Status;
        B("WorkNow").IsEnabled=taskBook.NeedsUpdate;
        B("WorkDelete").IsEnabled=active!=null;
        B("WorkDelete").Content=deleteId!=null&&deleteId==s.Active?"确认删除":"删除任务";
        var apps=Get<WrapPanel>("WorkApps");apps.Children.Clear();
        foreach(string app in s.Apps)if(!appChoices.Contains(app))appChoices.Add(app);
        foreach(string app in appChoices){
          var choice=new CheckBox{Content=AppScope.Name(app),ToolTip=s.Excluded.Contains(app)?"此软件已排除。移除排除项后可修改。":app==AppScope.Panel?"EEVEE 独立面板":app,
            IsEnabled=!s.Excluded.Contains(app),Margin=new Thickness(0,5,17,5),VerticalContentAlignment=VerticalAlignment.Center,IsChecked=s.Apps.Contains(app),MaxWidth=480};
          choice.Click+=(o,e)=>{
            var names=taskBook.Snapshot().Apps.ToList();
            if(choice.IsChecked==true)names.Add(app);else names.Remove(app);
            taskBook.Apps(names);TaskChanged();
          };
          apps.Children.Add(choice);
        }
      }finally{drawingTasks=false;}
    }
    void CloseTasks(){
      CloseGitNames();
      CloseBriefs();
      workTimer.Stop();
      taskBook.Changed=null;taskBook.Dispose();
    }
  }
}
