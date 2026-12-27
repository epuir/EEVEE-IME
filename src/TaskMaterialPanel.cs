using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace EeveeIme {
  internal partial class PanelApp {
    string editingTask;

    void InitTaskMaterials(){
      On("TaskAddFile",()=>ChooseProject(editingProject,false,editingTask));
      On("TaskAddFolder",()=>ChooseProject(editingProject,true,editingTask));
      On("MaterialCancel",()=>FinishLibraryEdit(false));
      On("TaskSiteSave",SaveTaskSite);
      Get<TextBox>("TaskSiteUrl").KeyDown+=(s,e)=>{
        if(e.Key!=Key.Enter)return;
        e.Handled=true;
        if(!e.IsRepeat)SaveTaskSite();
      };
    }
    void EditTaskMaterials(TaskBook.Entry project,LibraryTask task){
      editingProject=project.Id;editingTask=task.TaskId;
      Label("MaterialTitle").Text="绑定资料 · "+project.Title+" / "+task.Title;
      Show("MaterialEditor",true);
      DrawTasks();
      Get<ScrollViewer>("WorkspaceBody").ScrollToTop();
      Get<TextBox>("TaskSiteUrl").Focus();
    }
    void CloseMaterialEditor(){
      editingTask=null;
      Show("MaterialEditor",false);
      Get<TextBox>("TaskSiteName").Clear();
      Get<TextBox>("TaskSiteUrl").Clear();
      Label("MaterialTitle").Text="";
    }
    void SaveTaskFiles(string projectId,string taskId,string[] paths,bool folder){
      if(taskId==null||editingTask!=taskId||editingProject!=projectId)return;
      if(taskBook.BindTaskFiles(projectId,taskId,paths,folder))FinishLibraryEdit(true);
      else LibraryMessage("绑定失败。请选可读取的本地文件或目录，避开敏感文件、链接与系统目录。每个子任务最多 "+TaskBook.MaxLinks+" 项。");
    }
    void SaveTaskSite(){
      if(editingTask==null||!Visible("MaterialEditor"))return;
      string url=Get<TextBox>("TaskSiteUrl").Text.Trim();
      if(TaskWebsite.Normalize(url)==null){
        LibraryMessage("请填写完整的 http:// 或 https:// 网址，去掉空格、密码和登录令牌。");return;
      }
      if(taskBook.BindTaskWebsite(editingProject,editingTask,Get<TextBox>("TaskSiteName").Text,url))FinishLibraryEdit(true);
      else LibraryMessage("未能绑定网页，请检查名称及剩余容量。每个子任务最多 "+TaskBook.MaxLinks+" 项。");
    }
    void OpenTaskSite(LibraryMaterial item){
      var task=taskBook.Snapshot().Items.Find(t=>t.Id==item.TaskId);
      var site=task?.Materials.Find(m=>m.ProjectId==item.ProjectId&&m.Id==item.MaterialId&&m.Website);
      if(site==null){DrawTasks();LibraryMessage("网页已解绑，请重新选择。");return;}
      bool saved=false;
      bool Save(string text,byte[][] images)=>saved=taskBook.SaveTaskSnapshot(item.ProjectId,item.TaskId,item.MaterialId,text,images);
      new TaskWebReader(site.Label,site.Path,Save,item.ProjectId,site.Pictures.Length,
        taskBook.BriefAllowed(item.ProjectId,item.TaskId),taskBook.HasBrief(site.Id,site.Captured)){Owner=Window}.ShowDialog();
      if(saved){
        TaskChanged();RevealProject(item.ProjectId);
        ViewTaskSnapshot(item,true);
      }
    }
    void ConfirmMaterialRemoval(LibraryMaterial item,bool clear){
      string id=item.ProjectId,taskId=item.TaskId,source=item.MaterialId;
      if(clear)ConfirmLibraryChange(id,"确认清除","清除「"+item.Title+"」的本地快照、图片和 AI 摘要？保留网页链接。",
        ()=>taskBook.SaveTaskSnapshot(id,taskId,source,""));
      else ConfirmLibraryChange(id,"确认解绑","解绑「"+item.Title+"」？"+(item.ShowClear==Visibility.Visible?"同时清除本地快照。":"")+"不影响原文件或网站。",
        ()=>taskBook.RemoveTaskMaterial(id,taskId,source));
    }
    bool ConfirmTaskMaterialLoss(string taskId,string projectId=null){
      var state=taskBook.Snapshot();
      var task=state.Items.Find(t=>t.Id==taskId);
      if(task==null)return false;
      if(!task.Materials.Any(m=>projectId==null||m.ProjectId==projectId))return true;
      string action=projectId==null?"删除任务「"+task.Title+"」及其对话？将清除该任务在所有项目中的资料绑定和网页快照。":
        "解除「"+task.Title+"」与「"+state.Projects.Find(p=>p.Id==projectId)?.Title+"」的关联？将清除此项目下该子任务的资料绑定和网页快照。";
      return MessageBox.Show(Window,action+"原文件和网站不受影响。",projectId==null?"删除任务":"解除关联",
        MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes;
    }
  }
}
