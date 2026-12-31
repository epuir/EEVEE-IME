using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace EeveeIme {
  internal partial class PanelApp {
    string workingOrigin,workingTask,workingEdit,workingClear;
    bool drawingWork;
    TaskBook.WorkView workingView;

    void InitWorkingPanel(){
      var page=Get<ScrollViewer>("WorkingPage");
      var picker=Get<ComboBox>("WorkingPicker");
      var enabled=Get<CheckBox>("WorkingEnabled");
      var timer=new DispatcherTimer(DispatcherPriority.Background){Interval=TimeSpan.FromSeconds(3)};
      timer.Tick+=(s,e)=>{
        if(!closing&&page.IsVisible&&workingEdit==null&&!picker.IsDropDownOpen)DrawWork();
      };
      Window.Closed+=(s,e)=>timer.Stop();
      page.IsVisibleChanged+=(s,e)=>{
        if(page.IsVisible){
          DrawWork();timer.Start();
        }else{
          timer.Stop();
          // Do not leave the previous task's contents in a hidden control.
          workingView=null;workingEdit=workingClear=workingTask=null;
          picker.ItemsSource=null;
          Get<StackPanel>("WorkingList").Children.Clear();
          foreach(var name in new[]{"WorkingSummary","WorkingFocus","WorkingApp","WorkingProjects","WorkingPreference","WorkingOwner"}){
            Label(name).Text="";Label(name).ToolTip=null;
          }
        }
      };
      On("WorkingSettings",OpenWorking);On("WorkingTasks",OpenWorking);On("WorkingBack",BackFromWorking);
      On("WorkingManage",()=>{
        topicSelection=workingView?.Id;
        OpenTasks();
      });
      On("WorkingOwnerLink",()=>{
        GoHub("MemoryPage");
        ShowOwnerDetails();
      });
      Window.PreviewKeyDown+=(s,e)=>{
        if(currentPage!="WorkingPage"||e.Key==Key.ImeProcessed||picker.IsDropDownOpen||!Shortcuts.Match("PanelCancel",e))return;
        e.Handled=true;
        if(e.IsRepeat)return;
        if(workingEdit!=null||workingClear!=null){workingEdit=workingClear=null;DrawWork(true);}
        else BackFromWorking();
      };
      picker.SelectionChanged+=(s,e)=>{
        if(drawingWork||!(picker.SelectedItem is TaskBook.Entry entry))return;
        // Browsing history never pins or changes the task used by the IME.
        workingTask=entry.Id;
        workingClear=null;
        DrawWork(true);
      };
      enabled.Click+=(s,e)=>{
        workingClear=null;
        bool changed=taskBook.EnableWork(enabled.IsChecked==true);
        if(changed)TaskChanged();
        DrawWork(true);
        if(!changed)Label("WorkingStatus").Text="未能保存开关，请检查任务记忆设置。";
      };
      On("WorkingClear",()=>{
        var id=workingView?.Id;
        if(id==null||workingEdit!=null)return;
        if(workingClear!=id){workingClear=id;DrawWork();return;}
        taskBook.ClearWork(id);workingClear=null;TaskChanged();DrawWork(true);
      });
    }

    void OpenWorking(){
      if(closing||transferring)return;
      if(currentPage!="WorkingPage"){
        workingOrigin=!Window.IsVisible?null:currentPage;
        if(workingOrigin==null)target=commandTarget=null;
        var page=Get<ScrollViewer>("WorkingPage");
        page.MaxHeight=Math.Max(180,Math.Min(580,SystemParameters.WorkArea.Height-174));
        Page("WorkingPage");
        page.ScrollToTop();
      }
      if(system){Window.Show();Window.WindowState=WindowState.Normal;Window.Activate();Native.SetForegroundWindow(hwnd);}
    }
    void BackFromWorking(){
      if(workingOrigin=="MemoryPage"){Page("MemoryPage");B("WorkingSettings").Focus();}
      else if(workingOrigin=="TasksPage"){Page("TasksPage");DrawTasks();B("WorkingTasks").Focus();}
      else{
        if(workingOrigin==null)Window.Hide();
        GoHub(workingOrigin??"HomePage");
      }
    }

    void DrawWork(bool redraw=false){
      if(closing||currentPage!="WorkingPage")return;
      var view=taskBook.WorkSnapshot(workingTask);
      var previous=workingView;
      workingView=view;
      if(workingTask!=null&&workingTask!=view.Id)workingTask=null;
      if(workingClear!=view.Id||view.Items.Length==0)workingClear=null;
      var picker=Get<ComboBox>("WorkingPicker");
      bool editing=workingEdit!=null;
      bool changed=previous==null||previous.Id!=view.Id;
      drawingWork=true;
      try{
        if(changed||!previous.Tasks.Select(t=>(t.Id,t.Title)).SequenceEqual(view.Tasks.Select(t=>(t.Id,t.Title)))){
          picker.ItemsSource=view.Tasks;
          picker.SelectedItem=view.Tasks.FirstOrDefault(t=>t.Id==view.Id);
        }
      }finally{drawingWork=false;}
      picker.IsEnabled=view.Tasks.Length>0&&!editing;
      var enabled=Get<CheckBox>("WorkingEnabled");
      enabled.IsEnabled=view.Available&&!editing;
      enabled.IsChecked=view.Enabled;
      B("WorkingManage").Content=view.Available?"管理任务":"任务设置";
      B("WorkingClear").IsEnabled=!editing&&view.Items.Length>0;
      B("WorkingClear").Content=workingClear==null?"清空记录":"确认清空";
      Label("WorkingCount").Text=view.Items.Length+" 条";
      Label("WorkingStatus").Text=workingClear!=null?"再次点击仅清空本任务的短期记录，保留已保存的任务摘要和问答。":
        !view.Available?"跨软件任务记忆已关闭，请先到「任务设置」中启用。":
        !view.Enabled?"已暂停记录和引用，已有记录仍会按时过期。":
        (view.Cloud?"补全只参考短期摘要。发指令时，当前模型可参考同任务最近 8 条记录。":"已暂停整理选词。允许当前模型使用任务和应用上下文并启用任务整理后恢复。")+
        "\n记录只在内存中保留 30 分钟。这里的修改不影响已保存的任务摘要和问答。";
      bool focus=!string.IsNullOrWhiteSpace(view.Focus)&&view.Focus!=view.Summary;
      Show("WorkingFocus",focus);
      Label("WorkingFocus").Text=focus?view.Focus:"";
      Label("WorkingSummary").Text=!string.IsNullOrEmpty(view.Summary)?"任务摘要  "+view.Summary:
        view.Id==null?"还没有可查看的任务。":focus?"":"暂时没有任务摘要。";
      Label("WorkingSummary").ToolTip=string.IsNullOrEmpty(view.Summary)?null:view.Summary;
      Show("WorkingSummary",Label("WorkingSummary").Text.Length>0);
      Show("WorkingPreference",!string.IsNullOrWhiteSpace(view.Preference));
      Label("WorkingPreference").Text="任务偏好  "+view.Preference;
      Show("WorkingApp",!string.IsNullOrWhiteSpace(view.App));
      Label("WorkingApp").Text=string.IsNullOrWhiteSpace(view.App)?"":"最近应用  "+AppScope.Name(view.App);
      var projects=Label("WorkingProjects");
      projects.Text=view.Projects.Length>0?"关联项目  "+string.Join("  ·  ",view.Projects):"暂未绑定项目";
      projects.ToolTip=view.Projects.Length>0?string.Join("\n",view.Projects):null;
      var personal=owner.View();
      Label("WorkingOwner").Text=personal.Enabled?personal.Summary:"主人记忆已关闭，可单独设置语气和篇幅。";
      Show("WorkingEmpty",view.Items.Length==0);
      Label("WorkingEmptyText").Text=!view.Available?"启用后，就能在这里查看最近的工作线索。":
        !view.Enabled?"短期工作记忆已暂停。":taskBook.Busy||taskBook.NeedsUpdate?taskBook.Status:
        "还没有近期活动。用 EEVEE 确认上屏或提交 AI 指令后，可以在这里查看本任务的新线索。";
      if(!redraw&&!changed&&previous.Items.Select(r=>(r.Id,r.Time,r.Text,r.App,r.Kind))
          .SequenceEqual(view.Items.Select(r=>(r.Id,r.Time,r.Text,r.App,r.Kind))))return;
      var list=Get<StackPanel>("WorkingList");
      list.Children.Clear();
      foreach(var item in view.Items)list.Children.Add(WorkRow(view.Id,item));
    }

    FrameworkElement WorkRow(string taskId,TaskBook.WorkItem item){
      bool edit=workingEdit==item.Id;
      var box=new Border{CornerRadius=new CornerRadius(10),Padding=new Thickness(11,7,7,8),Margin=new Thickness(0,2,0,2),
        Background=edit?SkinUI.Soft:SkinUI.Wash};
      var row=new DockPanel();box.Child=row;
      var actions=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
      DockPanel.SetDock(actions,Dock.Right);row.Children.Add(actions);
      var content=new StackPanel{Margin=new Thickness(0,0,8,0)};row.Children.Add(content);
      string source=item.Time.ToLocalTime().ToString("HH:mm")+"   "+AppScope.Name(item.App)+"   ·   "+item.Kind;
      content.Children.Add(new TextBlock{Text=source,Foreground=SkinUI.Accent,FontSize=12,FontWeight=FontWeights.SemiBold,
        TextTrimming=TextTrimming.CharacterEllipsis,Margin=new Thickness(0,0,0,3)});
      void ActionButton(string caption,Action click){
        var button=new Button{Content=caption,FontSize=13,Padding=new Thickness(9,5,9,5),
          IsEnabled=workingEdit==null||edit};
        AutomationProperties.SetName(button,caption+" "+source);
        button.Click+=(s,e)=>click();
        actions.Children.Add(button);
      }
      void EndEdit(){workingEdit=workingClear=null;DrawWork(true);}
      if(edit){
        var input=new TextBox{Name="WorkingText",Style=(Style)Window.FindResource("field"),Text=item.Text,
          IsUndoEnabled=false,TextWrapping=TextWrapping.Wrap,MaxLength=120};
        InternalIme.Allow(input);
        AutomationProperties.SetName(input,"纠正这条短期记忆");
        content.Children.Add(input);
        var error=new TextBlock{FontSize=12,Foreground=SkinUI.Accent,TextWrapping=TextWrapping.Wrap,Visibility=Visibility.Collapsed};
        content.Children.Add(error);
        ActionButton("保存",()=>{
          if(taskBook.EditWork(taskId,item.Id,input.Text.Trim())){TaskChanged();EndEdit();return;}
          error.Text="无法保存。请检查记录是否已过期，并使用 1 至 120 字的非敏感内容。";
          error.Visibility=Visibility.Visible;
        });
        ActionButton("取消",EndEdit);
        input.Loaded+=(s,e)=>{input.Focus();input.SelectAll();};
      }else{
        content.Children.Add(new TextBlock{Text=item.Text,TextWrapping=TextWrapping.Wrap,LineHeight=21});
        ActionButton("纠正",()=>{workingTask=taskId;workingEdit=item.Id;workingClear=null;DrawWork(true);});
        ActionButton("删除",()=>{
          bool removed=taskBook.RemoveWork(taskId,item.Id);
          if(removed)TaskChanged();
          EndEdit();
          if(!removed)Label("WorkingStatus").Text="这条记录已过期或已被删除。";
        });
      }
      return box;
    }
  }
}
