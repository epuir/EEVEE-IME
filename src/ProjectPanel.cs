using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Forms=System.Windows.Forms;

namespace EeveeIme {
  internal partial class PanelApp {
    sealed class ProjectOwner:Forms.IWin32Window {
      public IntPtr Handle{get;set;}
    }
    enum LibraryMode { NewProject, Rename, NewTask, LinkTask }
    LibraryMode libraryMode;
    string editingProject,deleteProjectId,lastReport;
    Func<bool> confirmLibraryChange;
    string[] pendingSources;
    bool pendingFolder;
    LibraryTask[] linkable=Array.Empty<LibraryTask>();

    void InitProjectControls(){
      InitGitNames();
      InitTaskMaterials();
      var cloud=Get<CheckBox>("WorkCloud");
      cloud.Click+=(s,e)=>{taskBook.UseSummary(cloud.IsChecked==true);TaskChanged();};
      var access=Get<CheckBox>("ProjectAccess");
      access.Click+=(s,e)=>{
        bool ok=taskBook.EnableProjectAccess(access.IsChecked==true);
        TaskChanged();
        if(!ok)LibraryMessage("未保存项目查询设置，请检查本机数据目录。");
      };
      var allApps=Get<CheckBox>("ProjectAllApps");
      allApps.Click+=(s,e)=>{
        bool ok=taskBook.EnableProjectAllApps(allApps.IsChecked==true);
        TaskChanged();
        if(!ok)Label("WorkStatus").Text="未保存项目查询范围，请检查本机数据目录。";
      };
      Get<ItemsControl>("LibraryCards").AddHandler(Button.ClickEvent,new RoutedEventHandler(ProjectAction));
      On("LibraryNew",()=>EditProject(null));
      On("ProjectAddFile",()=>ChooseProject(null,false));
      On("ProjectAddFolder",()=>ChooseProject(null,true));
      On("LibraryCancel",()=>FinishLibraryEdit(false));
      On("LibrarySave",SaveProject);
      var input=Get<TextBox>("LibraryName");
      input.TextChanged+=(s,e)=>{if(libraryMode==LibraryMode.LinkTask)FilterLibraryTasks();};
      input.KeyDown+=(s,e)=>{
        if(e.Key!=System.Windows.Input.Key.Enter)return;
        e.Handled=true;
        if(!e.IsRepeat)SaveProject();
      };
      Get<ItemsControl>("LinkChoices").AddHandler(Button.ClickEvent,new RoutedEventHandler((s,e)=>{
        if(e.OriginalSource is Button button&&button.DataContext is LibraryTask task&&
           Visible("LibraryEditor")&&libraryMode==LibraryMode.LinkTask&&editingProject==task.ProjectId){
          if(taskBook.SetCommandProject(taskId:task.TaskId,projectId:editingProject,associate:true))FinishLibraryEdit(true);
          else LibraryMessage("无法关联此任务，请检查项目和任务是否仍然存在。");
        }
      }));
      On("LibraryKeep",()=>{
        string id=deleteProjectId;
        CancelProjectDelete();RevealProject(id);
      });
      On("LibraryConfirm",()=>{
        string id=deleteProjectId;
        var change=confirmLibraryChange;
        if(id==null||change==null)return;
        CancelProjectDelete();
        if(change()){TaskChanged();RevealProject(id);}
        else LibraryMessage("更改未保存，请检查项目和资料是否仍然存在。");
      });
    }
    void ConfirmLibraryChange(string id,string action,string message,Func<bool> change){
      deleteProjectId=id;confirmLibraryChange=change;
      B("LibraryConfirm").Content=action;
      LibraryMessage(message);
    }
    // Every action targets its own immutable IDs, never a selected project or row index.
    void ProjectAction(object sender,RoutedEventArgs e){
      if(drawingTasks||!(e.OriginalSource is System.Windows.Controls.Primitives.ButtonBase button)||
         !(button.DataContext is LibraryItem item))return;
      CancelProjectDelete();
      LibraryMessage("");
      string id=item.ProjectId;
      var state=taskBook.Snapshot();
      var row=state.Projects.Find(p=>p.Id==id);
      if(row==null){DrawTasks();return;}
      bool ok;
      switch(button.Name){
        case "LibraryEnabled":ok=taskBook.EnableProject(id,((CheckBox)button).IsChecked==true);break;
        case "LibraryRename":EditProject(row);return;
        case "LibraryDelete":
          ConfirmLibraryChange(id,"确认删除","从所有模型的工作空间删除「"+row.Title+"」及其关联、账号绑定、子任务资料绑定和网页快照？原文件和任务会保留。",()=>taskBook.DeleteProject(id));
          return;
        case "AddFile":ChooseProject(id,false);return;
        case "AddFolder":ChooseProject(id,true);return;
        case "ProjectRefresh":
          taskBook.RefreshFiles();DrawTasks();
          LibraryMessage("下次查询时将重新查找资料。",false);return;
        case "ProjectGit":OpenGitNames(state,row);return;
        case "ProjectRemove":ok=taskBook.Unbind(id,((LibrarySource)item).FullPath);break;
        case "NewProjectTask":EditProject(row,mode:LibraryMode.NewTask);return;
        case "LinkProjectTask":EditProject(row,mode:LibraryMode.LinkTask);return;
        case "BindMaterials":EditTaskMaterials(row,(LibraryTask)item);return;
        case "RevokeAutoRead":ok=taskBook.SetAutoRead(id,((LibraryTask)item).TaskId,false);break;
        case "OpenTaskSite":OpenTaskSite((LibraryMaterial)item);return;
        case "ViewTaskSnapshot":ViewTaskSnapshot((LibraryMaterial)item);return;
        case "RemoveMaterial":case "ClearSnapshot":
          ConfirmMaterialRemoval((LibraryMaterial)item,button.Name=="ClearSnapshot");return;
        case "UnlinkProjectTask":
          var child=(LibraryTask)item;
          if(state.Items.Any(t=>t.Id==child.TaskId&&t.Materials.Any(m=>m.ProjectId==id))){
            ConfirmLibraryChange(id,"确认解除","解除「"+child.Title+"」与「"+row.Title+"」的关联？将清除本项目下该子任务的资料绑定和网页快照，保留任务和原文件。",
              ()=>taskBook.SetCommandProject(child.TaskId,id,false));return;
          }
          ok=taskBook.SetCommandProject(child.TaskId,id,false);break;
        case "OpenProjectTask":
          var taskId=((LibraryTask)item).TaskId;
          if(!taskBook.OpenProjectTask(id,taskId)){
            DrawTasks();LibraryMessage("此任务或关联已更改，请重新选择。");return;
          }
          TaskChanged();OpenTaskMemory();return;
        default:return;
      }
      TaskChanged();
      if(!ok)LibraryMessage("更改未保存，请检查项目和资料是否仍然存在。");
    }
    void LibraryMessage(string text,bool error=true){
      var message=Label("LibraryMessage");
      message.Text=text;
      message.SetResourceReference(TextBlock.ForegroundProperty,error?"Ink":"Accent");
      Show("LibraryNotice",text.Length!=0);
      Show("LibraryKeep",deleteProjectId!=null);
      Show("LibraryConfirm",deleteProjectId!=null);
      if(text.Length!=0)Get<FrameworkElement>("LibraryNotice").BringIntoView();
    }
    void CancelProjectDelete(){
      if(deleteProjectId==null)return;
      deleteProjectId=null;confirmLibraryChange=null;
      LibraryMessage("");
    }
    void RevealProject(string id){
      if(id==null)return;
      var list=Get<ItemsControl>("LibraryCards");
      var item=list.Items.Cast<LibraryCard>().FirstOrDefault(p=>p.ProjectId==id);
      if(item==null)return;
      list.UpdateLayout();
      (list.ItemContainerGenerator.ContainerFromItem(item) as FrameworkElement)?.BringIntoView();
    }
    void EditProject(TaskBook.Entry row,string[] paths=null,bool folder=false,LibraryMode mode=LibraryMode.Rename){
      CancelProjectDelete();
      LibraryMessage("");
      pendingSources=paths;pendingFolder=folder;editingProject=row?.Id;
      libraryMode=row==null?LibraryMode.NewProject:mode;
      bool link=libraryMode==LibraryMode.LinkTask,child=libraryMode==LibraryMode.NewTask;
      var input=Get<TextBox>("LibraryName");
      string title=libraryMode==LibraryMode.Rename?row.Title:"";
      string caption=link?"关联已有任务 · "+row.Title:child?"新建子任务 · "+row.Title:row!=null?"修改项目名称":"新建项目";
      if(paths!=null){
        title=folder?Path.GetFileName(paths[0]):Path.GetFileNameWithoutExtension(paths[0]);
        caption="添加 "+(folder?"文件夹":"文件")+"「"+Path.GetFileName(paths[0])+"」"+(paths.Length>1?" 等 "+paths.Length+" 项":"");
      }
      input.Text=title.Substring(0,Math.Min(title.Length,input.MaxLength));
      Label("LibraryPending").Text=caption;
      Label("LibraryHint").Text=link?"搜索任务名称":child?"输入子任务名称":"项目名称，例如「游戏客户端」";
      B("LibrarySave").Content=child?"创建并关联":row!=null?"保存改名":paths!=null?"创建并添加":"创建项目";
      Show("LibrarySave",!link);
      Show("LinkResults",link);
      Show("LibraryTaskNote",link||child);
      Label("LibraryTaskNote").Text="关联不会切换任务。固定任务仅手动关联一个可用项目时，普通补全也可引用其资料。";
      Show("LibraryEditor",true);
      DrawTasks();
      Get<ScrollViewer>("WorkspaceBody").ScrollToTop();
      input.Focus();input.SelectAll();
    }
    void CloseProjectEditor(){
      Show("LibraryEditor",false);
      CloseMaterialEditor();
      editingProject=null;pendingSources=null;libraryMode=LibraryMode.NewProject;
      linkable=Array.Empty<LibraryTask>();
      Get<ItemsControl>("LinkChoices").ItemsSource=null;
      Get<TextBox>("LibraryName").Clear();
      Label("LibraryPending").Text="";
      LibraryMessage("");
    }
    void FinishLibraryEdit(bool saved){
      string id=editingProject;
      CloseProjectEditor();
      if(saved)TaskChanged();else DrawTasks();
      RevealProject(id);
    }
    void SaveProject(){
      if(!Visible("LibraryEditor")||libraryMode==LibraryMode.LinkTask)return;
      string title=Get<TextBox>("LibraryName").Text.Trim();
      if(libraryMode==LibraryMode.NewTask){
        if(!taskBook.CreateProjectTask(editingProject,title)){
          LibraryMessage("无法新建子任务。请使用不重复、不含敏感信息的简短名称，最多保留 96 个任务。");return;
        }
      }else if(title.Length==0){LibraryMessage("请输入项目名称。");return;}
      else if(libraryMode==LibraryMode.Rename){
        if(!taskBook.RenameProject(editingProject,title)){LibraryMessage("改名失败，请换一个不重复且不含敏感信息的名称。");return;}
      }else{
        editingProject=taskBook.CreateProject(title,pendingSources,pendingFolder);
        if(editingProject==null){
          LibraryMessage("请检查项目名是否重复或含敏感信息，最多保留 96 个项目。"+
            (pendingSources!=null?"请使用本地文件或目录，避开系统目录、敏感文件和链接。":""));
          return;
        }
      }
      FinishLibraryEdit(true);
    }
    void FilterLibraryTasks(){
      string query=Get<TextBox>("LibraryName").Text.Trim();
      var rows=linkable.Where(t=>t.Title.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0).ToArray();
      Get<ItemsControl>("LinkChoices").ItemsSource=rows;
      Get<ScrollViewer>("LinkResults").ScrollToTop();
      Show("LinkEmpty",rows.Length==0);
      Label("LinkEmpty").Text=linkable.Length==0?"没有可关联的其他任务，可以直接新建子任务。":"没有匹配的任务，请换个关键词。";
    }
    void DrawProjects(TaskBook.State s,TaskBook.Entry active){
      lastReport=taskBook.ProjectReport;
      Get<CheckBox>("WorkCloud").Content="把近期确认的选词交给 "+profile.Name()+" 整理任务";
      Get<CheckBox>("WorkCloud").IsChecked=s.CodexSummary;
      Get<CheckBox>("ProjectAccess").IsChecked=s.ProjectAccess;
      Get<CheckBox>("ProjectAllApps").IsChecked=s.ProjectAllApps;
      if(editingProject!=null&&(!s.Projects.Any(p=>p.Id==editingProject)||
        editingTask!=null&&!s.Items.Any(t=>t.Id==editingTask&&Linked(t,editingProject))))CloseProjectEditor();
      if(deleteProjectId!=null&&!s.Projects.Any(p=>p.Id==deleteProjectId))CancelProjectDelete();
      bool editing=Visible("LibraryEditor")||Visible("MaterialEditor");
      Label("LibraryTitle").Text="我的项目  ·  "+s.Projects.Count;
      Show("LibraryNew",!editing);
      Show("LibraryEmpty",!editing&&s.Projects.Count==0);
      var list=Get<ItemsControl>("LibraryCards");
      list.IsEnabled=!editing;
      list.ItemsSource=s.Projects.Select(row=>CreateLibraryCard(s,row)).ToArray();
      if(libraryMode==LibraryMode.LinkTask){
        linkable=s.Items.Where(t=>!t.CommandProjects.Contains(editingProject))
          .OrderBy(t=>t.Archived).ThenByDescending(t=>t.Last)
          .Select(t=>new LibraryTask(editingProject,s,t)).ToArray();
        FilterLibraryTasks();
      }
      DrawGitNames(s,s.Projects.Find(p=>p.Id==gitProject));
      DrawTaskProjects(s,active);
    }
    void DrawTaskProjects(TaskBook.State s,TaskBook.Entry task){
      var options=Get<WrapPanel>("CommandProjectChoices");
      options.Children.Clear();
      if(task!=null){
        foreach(var project in s.Projects){
          bool manual=task.CommandProjects.Contains(project.Id);
          bool suggested=task.SuggestedProjects.Contains(project.Id)&&!manual;
          string label=project.Title+(suggested?"（自动）":"")+(!project.AvailableForCommands?"（已停用）":"");
          var choice=new CheckBox{Content=label,IsChecked=manual||suggested,
            ToolTip=project.Files.Count==0?"尚未添加资料":string.Join("、",project.Files.Select(f=>f.Source)),
            Margin=new Thickness(0,5,16,4),MaxWidth=490};
          choice.Click+=(o,e)=>{
            if(choice.IsChecked!=true&&!ConfirmTaskMaterialLoss(task.Id,project.Id)){choice.IsChecked=true;return;}
            taskBook.SetCommandProject(task.Id,project.Id,choice.IsChecked==true);
            TaskChanged();
          };
          options.Children.Add(choice);
        }
      }
      Show("OtherCommandProjects",options.Children.Count>0);
    }
    void ChooseProject(string id,bool folder,string taskId=null){
      CancelProjectDelete();
      try{
        string[] paths;
        if(folder){
          using(var dialog=new Forms.FolderBrowserDialog{Description=taskId==null?
            "所有模型共用此项目授权。查询时仅向当次选用的模型发送相关文件名和原文片段。":
            "选择子任务资料。授权查询后，相关文件名和原文片段会发送给 "+profile.Name()+"。",ShowNewFolderButton=false}){
            if(dialog.ShowDialog(new ProjectOwner{Handle=new WindowInteropHelper(Window).Handle})!=Forms.DialogResult.OK)return;
            paths=new[]{dialog.SelectedPath};
          }
        }else{
          var formats=string.Join(";",ProjectDocuments.Extensions.Split(' ').Select(ext=>"*"+ext));
          var pick=new Microsoft.Win32.OpenFileDialog{Multiselect=true,CheckFileExists=true,DereferenceLinks=false,
            Filter="支持的项目资料|"+formats+"|文档和表格|*.docx;*.xlsx;*.xlsm;*.md;*.csv;*.tsv;*.txt",
            Title=taskId==null?"所有模型共用此项目授权，查询时仅向当次选用的模型发送相关内容":
              "绑定子任务文件，授权查询后相关文件名和原文片段将发送给 "+profile.Name()};
          if(pick.ShowDialog(Window)!=true)return;
          paths=pick.FileNames;
        }
        if(taskId!=null){SaveTaskFiles(id,taskId,paths,folder);return;}
        if(paths.Length>16){LibraryMessage("每个项目最多 16 项，请减少选择的文件。");return;}
        if(id==null){EditProject(null,paths,folder);return;}
        if(taskBook.Bind(id,paths,folder))TaskChanged();
        else LibraryMessage("绑定失败。每个项目最多 16 项，请选本地普通文件或项目目录，避开敏感文件、链接与系统目录。");
      }catch(Exception ex)when(ex is IOException||ex is ArgumentException||ex is UnauthorizedAccessException||ex is NotSupportedException||ex is System.ComponentModel.Win32Exception){
        LibraryMessage("文件不可用，请选择本机上可读取的资料。");
      }
    }
  }
}
