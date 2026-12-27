using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal partial class PanelApp {
    CancellationTokenSource gitLoad;
    string gitProject,gitPaths;
    GitBinding gitEditing;
    GitBinding[] gitRows=Array.Empty<GitBinding>();
    string[] gitAccounts=Array.Empty<string>();
    bool gitUpdating,gitRemoving;
    void OpenGitNames(TaskBook.State state,TaskBook.Entry active){
      if(active.Files.Count==0)return;
      if(gitProject!=active.Id){
        if(gitProject!=null)CloseGitNames();
        gitProject=active.Id;gitPaths=GitSources(state,active);
        DrawGitNames(state,active);
        EditGitName(null);
        _=LoadGitAuthors(state,active);
      }
      Get<FrameworkElement>("GitNamesSection").BringIntoView();
    }
    void InitGitNames(){
      On("GitManage",()=>{string id=gitProject;CloseGitNames();RevealProject(id);});
      Get<TextBox>("GitFilter").TextChanged+=(o,e)=>{if(gitProject!=null)FilterGitNames();};
      Get<ListBox>("GitNameRows").SelectionChanged+=(o,e)=>{
        if(!gitUpdating)EditGitName(Get<ListBox>("GitNameRows").SelectedItem as GitBinding);
      };
      On("GitNew",()=>{
        Get<TextBox>("GitFilter").Clear();
        Get<ListBox>("GitNameRows").SelectedIndex=-1;
        EditGitName(null);Get<TextBox>("GitName").Focus();
      });
      On("GitRemove",()=>{
        if(gitEditing==null)return;
        if(!gitRemoving){
          gitRemoving=true;B("GitRemove").Content="确认删除";
          Label("GitNameNote").Text="将删除 "+gitEditing.Name+" 的对应关系，原有 Git 记录不受影响。";
          return;
        }
        SaveGitName(null);
      });
      On("GitSave",()=>{
        var account=Get<ComboBox>("GitAccount").Text.Trim();
        var name=Get<TextBox>("GitName").Text.Trim();
        var qualifier=Get<TextBox>("GitQualifier").Text.Trim();
        string known=gitAccounts.FirstOrDefault(n=>n.Equals(account,StringComparison.OrdinalIgnoreCase));
        if(known==null){Label("GitNameNote").Text="请从本项目的 Git 作者中选择账号。";return;}
        var next=new GitBinding{Name=name,Qualifier=qualifier,Account=known};
        if(!next.Valid()){Label("GitNameNote").Text="请检查姓名和标识，避开敏感信息。";return;}
        SaveGitName(next);
      });
    }
    static string GitSources(TaskBook.State state,TaskBook.Entry row)=>state.ProjectAccess+"|"+row.AvailableForCommands+"|"+string.Join("|",row.Files.Select(f=>f.Path));
    void DrawGitNames(TaskBook.State state,TaskBook.Entry active){
      if(gitProject==null)return;
      if(active==null||active.Id!=gitProject||gitPaths!=GitSources(state,active)){CloseGitNames();return;}
      Show("GitNamesSection",true);Show("GitNameEditor",true);
      Label("GitProjectTitle").Text="钉钉姓名与 Git 账号 · "+active.Title;
      Label("GitProjectTitle").ToolTip=active.Title;
      Label("GitNameCount").Text=active.GitNames.Count+" 条绑定";
      gitRows=active.GitNames.OrderBy(n=>n.Name).ThenBy(n=>n.Qualifier).ToArray();
      FilterGitNames();
    }
    void FilterGitNames(){
      var text=Get<TextBox>("GitFilter").Text.Trim();
      var rows=gitRows.Where(b=>(b.Display+" "+b.Account).IndexOf(text,StringComparison.OrdinalIgnoreCase)>=0).ToArray();
      var list=Get<ListBox>("GitNameRows");
      gitUpdating=true;
      try{
        list.ItemsSource=rows;
        list.SelectedItem=rows.FirstOrDefault(b=>b.Same(gitEditing));
      }finally{gitUpdating=false;}
      if(gitEditing!=null&&list.SelectedItem==null)EditGitName(null);
      Show("GitEmpty",rows.Length==0);Show("GitNameRows",rows.Length!=0);
      Label("GitEmpty").Text=gitRows.Length==0?"尚无绑定，可手动添加或在查提交时选人。":"没有匹配的绑定。";
    }
    async Task LoadGitAuthors(TaskBook.State state,TaskBook.Entry row){
      B("GitSave").IsEnabled=false;
      if(!state.ProjectAccess||!row.AvailableForCommands){Label("GitNameNote").Text="项目查询已关闭，未读取仓库。";return;}
      Label("GitNameNote").Text="正在读取本地 Git 作者…";
      using(var load=new CancellationTokenSource(TimeSpan.FromSeconds(25))){
        gitLoad=load;
        try{
          var accounts=await Task.Run(()=>new ProjectContext.Agent(new ProjectContext(row.Files)).LocalAuthors(load.Token),load.Token);
          if(gitLoad!=load||closing)return;
          gitAccounts=accounts;
          var combo=Get<ComboBox>("GitAccount");
          combo.ItemsSource=accounts;
          combo.Text=gitEditing?.Account??"";
          B("GitSave").IsEnabled=accounts.Length>0;
          Label("GitNameNote").Text=accounts.Length==0?"未找到可用的 Git 作者。":"找到 "+accounts.Length+" 个本地账号，点选已有绑定可修改。";
        }catch(Exception){
          if(gitLoad==load&&!closing)Label("GitNameNote").Text="未能读取作者。请检查本地仓库，收起后可重试。";
        }finally{if(gitLoad==load)gitLoad=null;}
      }
    }
    void EditGitName(GitBinding binding){
      gitEditing=binding;gitRemoving=false;
      Get<TextBox>("GitName").Text=binding?.Name??"";
      Get<TextBox>("GitQualifier").Text=binding?.Qualifier??"";
      Get<ComboBox>("GitAccount").Text=binding?.Account??"";
      B("GitSave").Content=binding==null?"添加绑定":"保存修改";
      B("GitRemove").Content="删除";
      Show("GitRemove",binding!=null);
      if(gitAccounts.Length!=0)Label("GitNameNote").Text=binding==null?"同名时请填写标题中的单位或标识。":"修改只对当前项目生效。";
    }
    void SaveGitName(GitBinding row){
      if(!taskBook.EditBinding(gitProject,gitEditing,row)){
        Label("GitNameNote").Text="未保存，请检查是否重名、标识重复或已切换项目。";return;
      }
      Get<TextBox>("GitFilter").Clear();
      EditGitName(null);
      DrawTasks();
      Label("GitNameNote").Text=row==null?"已删除，下次按当前姓名重新匹配。":"已保存  "+row.Name+" → "+row.Account;
    }
    void CloseGitNames(){
      gitLoad?.Cancel();gitLoad=null;gitProject=gitPaths=null;
      gitRows=Array.Empty<GitBinding>();gitAccounts=Array.Empty<string>();
      Get<TextBox>("GitFilter").Clear();
      Get<ListBox>("GitNameRows").ItemsSource=null;
      Get<ComboBox>("GitAccount").ItemsSource=null;
      EditGitName(null);
      Show("GitNamesSection",false);Show("GitNameEditor",false);
    }
  }
}
