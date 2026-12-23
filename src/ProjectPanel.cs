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
    void InitProjectControls(){
      InitGitNames();
      var cloud=Get<CheckBox>("WorkCloud");
      cloud.Click+=(s,e)=>{taskBook.UseCodex(cloud.IsChecked==true);TaskChanged();};
      On("ProjectAddFile",()=>ChooseProject(false));
      On("ProjectAddFolder",()=>ChooseProject(true));
      On("ProjectRemove",()=>{
        var state=taskBook.Snapshot();
        var link=Get<ComboBox>("ProjectPicker").SelectedItem as ProjectLink;
        if(link==null)return;
        if(taskBook.Unbind(state.Active,link.Path))TaskChanged();
        else Label("ProjectNote").Text="当前任务已改变，请重新选择。";
      });
      On("ProjectRefresh",()=>{
        taskBook.RefreshFiles();
        Label("ProjectNote").Text="下次补全或使用指令时重新查找资料。";
      });
    }
    string lastReport;
    void DrawProjects(TaskBook.State s,TaskBook.Entry active){
      lastReport=taskBook.ProjectReport;
      Get<CheckBox>("WorkCloud").IsChecked=s.CodexSummary;
      bool bound=active!=null&&active.Files.Count!=0;
      Show("ProjectRow",bound);
      DrawGitNames(s,active);
      var options=Get<WrapPanel>("CommandProjectChoices");
      options.Children.Clear();
      if(bound&&s.Enabled&&s.Pinned&&s.Topics&&s.CodexSummary){
        foreach(var row in s.Items.Where(t=>t.Id!=active.Id&&!t.Archived&&t.Files.Count>0)){
          var choice=new CheckBox{Content=row.Title,IsChecked=active.CommandProjects.Contains(row.Id),
            ToolTip=string.Join("、",row.Files.Select(f=>f.Source)),Margin=new Thickness(0,5,16,4),MaxWidth=460};
          choice.Click+=(o,e)=>{
            taskBook.SetCommandProject(active.Id,row.Id,choice.IsChecked==true);
            TaskChanged();
          };
          options.Children.Add(choice);
        }
      }
      Show("OtherCommandProjects",options.Children.Count>0);
      B("ProjectAddFile").IsEnabled=B("ProjectAddFolder").IsEnabled=s.Enabled&&active!=null;
      var picker=Get<ComboBox>("ProjectPicker");
      if(!picker.IsDropDownOpen){
        var path=(picker.SelectedItem as ProjectLink)?.Path;
        picker.ItemsSource=active?.Files;
        picker.SelectedIndex=bound?Math.Max(0,active.Files.FindIndex(f=>f.Path==path)):-1;
      }
      Label("ProjectNote").Text=!s.Enabled?"任务记忆已暂停。":
        active==null?"先新建或选择任务，再绑定文件或项目文件夹。":
        !bound?"支持代码、Markdown、Word、Excel、CSV 等，可多选。":
        "已绑定 "+active.Files.Count+" 项 · "+(!s.Pinned?"自动识别期间暂停引用":!profile.Codex()?"切换到 Codex 后可引用":"指令可自主查证 · 只读项目和 Git");
      if(bound&&s.Enabled){
        Label("ProjectNote").Text+="\n"+string.Join("、",active.Files.Take(6).Select(f=>f.Source))+(active.Files.Count>6?" 等":"");
        if(s.Pinned&&profile.Codex()&&!string.IsNullOrEmpty(lastReport))Label("ProjectNote").Text+="\n"+lastReport;
      }
    }
    void ChooseProject(bool folder){
      string id=taskBook.Snapshot().Active;
      if(id==null)return;
      try{
        string[] paths;
        if(folder){
          using(var dialog=new Forms.FolderBrowserDialog{Description="选择允许 Codex 参考的本地项目文件夹。相关文件名和原文片段会发送给 OpenAI。",ShowNewFolderButton=false}){
            if(dialog.ShowDialog(new ProjectOwner{Handle=new WindowInteropHelper(Window).Handle})!=Forms.DialogResult.OK)return;
            paths=new[]{dialog.SelectedPath};
          }
        }else{
          var formats=string.Join(";",ProjectDocuments.Extensions.Split(' ').Select(ext=>"*"+ext));
          var pick=new Microsoft.Win32.OpenFileDialog{Multiselect=true,CheckFileExists=true,DereferenceLinks=false,
            Filter="支持的项目资料|"+formats+"|文档和表格|*.docx;*.xlsx;*.md;*.csv;*.tsv;*.txt",
            Title="绑定本地文件，相关文件名和原文片段将发送给 OpenAI"};
          if(pick.ShowDialog(Window)!=true)return;
          paths=pick.FileNames;
        }
        if(taskBook.Snapshot().Active!=id){Label("ProjectNote").Text="任务已切换，请重新选择要绑定的任务。";return;}
        if(taskBook.Bind(id,paths,folder))TaskChanged();
        else Label("ProjectNote").Text="绑定失败。每个任务最多 16 项，请选本地普通文件或项目目录，避开敏感文件、链接与系统目录。";
      }catch(Exception ex)when(ex is IOException||ex is ArgumentException||ex is UnauthorizedAccessException||ex is NotSupportedException||ex is System.ComponentModel.Win32Exception){
        Label("ProjectNote").Text="文件不可用，请选择本机上可读取的资料。";
      }
    }
  }
}
