using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal sealed partial class TaskBook {
    internal bool Correct(string id,string title,string summary,string preference){
      lock(sync){
        title=title.Trim();summary=summary.Trim();preference=preference.Trim();
        if(!Safe(title,32)||summary.Length>0&&!Safe(summary,2000)||preference.Length>0&&!Safe(preference,100)||
           !state.Items.Any(t=>t.Id==id)||state.Items.Any(t=>t.Id!=id&&Key(t.Title)==Key(title)))return false;
        return Change(s=>{
          var row=s.Items.Find(t=>t.Id==id);
          row.Title=title;row.Summary=summary;row.Preference=preference;
          row.Related=Array.Empty<string>();
        });
      }
    }
  }
  internal partial class PanelApp {
    string topicSelection,topicEdit,topicDelete;
    TaskBook.Entry ChosenTopic=>Get<ComboBox>("TopicPicker").SelectedItem as TaskBook.Entry;
    void InitTopics(){
      foreach(string name in new[]{"TopicEnabled","TopicAll","TopicRelated"}){
        Get<CheckBox>(name).Click+=(o,e)=>{
          taskBook.ConfigureTopics(Get<CheckBox>("TopicEnabled").IsChecked==true,
            Get<CheckBox>("TopicAll").IsChecked==true,Get<CheckBox>("TopicRelated").IsChecked==true,activate:name=="TopicEnabled");
          TaskChanged();
        };
      }
      On("TopicExclude",()=>{
        var dialog=new Microsoft.Win32.OpenFileDialog{Filter="Windows 应用程序|*.exe",Title="停止在此软件中使用项目查询和任务记忆"};
        if(dialog.ShowDialog(Window)==true&&taskBook.Exclude(AppScope.FromFile(dialog.FileName),true))TaskChanged();
      });
      var picker=Get<ComboBox>("TopicPicker");
      picker.SelectionChanged+=(o,e)=>{
        if(drawingTasks||ChosenTopic==null)return;
        topicSelection=ChosenTopic.Id;topicDelete=null;topicEdit=null;
        DescribeTopic(taskBook.Snapshot());
      };
      void ChangeTopic(string action){
        if(ChosenTopic==null)return;
        var id=ChosenTopic.Id;
        if(taskBook.ManageTopic(id,action)){topicSelection=action=="use"?null:id;topicEdit=topicDelete=null;TaskChanged();}
      }
      On("TopicUse",()=>ChangeTopic("use"));
      On("TopicKeep",()=>ChangeTopic("keep"));
      On("TopicArchive",()=>ChangeTopic("archive"));
      On("TopicDelete",()=>{
        var row=ChosenTopic;if(row==null)return;
        if(topicDelete!=row.Id){topicDelete=row.Id;B("TopicDelete").Content="确认删除";return;}
        if(!ConfirmTaskMaterialLoss(row.Id))return;
        taskBook.Delete(row.Id);topicSelection=topicEdit=topicDelete=null;TaskChanged();
      });
      On("TopicCorrect",()=>{
        var row=ChosenTopic;if(row==null)return;
        topicEdit=row.Id;
        Get<TextBox>("TopicTitle").Text=row.Title;
        Get<TextBox>("TopicSummary").Text=row.Summary;
        Get<TextBox>("TopicPreference").Text=row.Preference;
        Show("TopicEditBox",true);
      });
      On("TopicCancel",()=>{topicEdit=null;Show("TopicEditBox",false);});
      On("TopicSave",()=>{
        if(!taskBook.Correct(topicEdit,Get<TextBox>("TopicTitle").Text,Get<TextBox>("TopicSummary").Text,Get<TextBox>("TopicPreference").Text)){
          Label("TopicNote").Text="请检查话题名是否重复，避开敏感内容。";return;
        }
        topicSelection=topicEdit;topicEdit=null;TaskChanged();
      });
    }
    void DescribeTopic(TaskBook.State s){
      var row=ChosenTopic;
      bool valid=row!=null;
      B("TopicUse").IsEnabled=valid;
      B("TopicKeep").IsEnabled=valid&&row.Automatic&&!row.LongTerm;
      B("TopicArchive").IsEnabled=valid&&!row.Archived;
      B("TopicDelete").IsEnabled=valid;
      B("TopicCorrect").IsEnabled=valid;
      B("TopicDelete").Content=valid&&row.Id==topicDelete?"确认删除":"删除";
      Show("TopicEditBox",valid&&row.Id==topicEdit);
      if(!valid){Label("TopicNote").Text="在任意允许的软件中输入内容后，话题会显示在这里。";return;}
      bool archived=TaskBook.Archived(row,DateTime.UtcNow.Ticks);
      string status=archived?"已归档":row.LongTerm||!row.Automatic?"长期话题":"近期话题";
      var refs=s.Items.Where(t=>row.Related.Contains(t.Id)&&!TaskBook.Archived(t,DateTime.UtcNow.Ticks)).Select(t=>t.Title);
      Label("TopicNote").Text=status+" · "+(string.IsNullOrEmpty(row.Summary)?"等待更多线索":row.Summary)+
        (row.Preference.Length>0?"\n偏好  "+row.Preference:"")+(s.ShareRelated&&refs.Any()?"\n相关  "+string.Join("、",refs):"");
    }
    void DrawTopics(TaskBook.State s){
      bool enabled=s.Topics&&s.CodexSummary;
      Get<CheckBox>("TopicEnabled").Content="用 "+profile.Name()+" 自动归类话题";
      Get<CheckBox>("TopicEnabled").IsChecked=enabled;
      Get<CheckBox>("TopicAll").IsChecked=s.AllApps;
      Get<CheckBox>("TopicRelated").IsEnabled=enabled;
      Get<CheckBox>("TopicRelated").IsChecked=s.ShareRelated;
      Show("TopicBody",enabled);
      bool all=enabled&&taskBook.ContextReady&&s.AllApps;
      Label("WorkAppsTitle").Text=s.ProjectAllApps?(all?"可共享项目记忆的软件":"可使用任务记忆的软件"):
        all?"可查询项目的软件":"允许使用的软件";
      Label("WorkAppsHelp").Text=s.ProjectAllApps?
        (all?"仅勾选的软件可共享项目任务记忆和关联对话。取消勾选不影响项目查询和普通话题归类。":
        "仅勾选的软件参与任务记忆。要阻止某个软件查询项目，请将它加入排除列表。"):
        all?"仅勾选的软件可查询项目。其他软件仍可参与话题归类。":
        "任务记忆和项目查询仅在勾选的软件中生效。取消勾选会保留已有记录。";
      var exclude=Get<WrapPanel>("TopicBlocked");exclude.Children.Clear();
      foreach(var app in s.Excluded){
        var button=new Button{Content="已排除 "+AppScope.Name(app)+" ×",ToolTip="恢复 "+app,FontSize=12,Padding=new Thickness(8,4,8,4),Margin=new Thickness(0,3,5,0)};
        button.Click+=(o,e)=>{taskBook.Exclude(app,false);TaskChanged();};exclude.Children.Add(button);
      }
      if(!enabled)return;
      var last=s.Items.Find(t=>t.Id==s.Latest);
      Label("TopicNow").Text=!s.Enabled?"话题记忆已暂停":!taskBook.ContextReady?"当前模型未启用任务上下文，自动归类已暂停":last==null?"等待新话题":"最近话题 · "+last.Title;
      var picker=Get<ComboBox>("TopicPicker");
      if(!picker.IsDropDownOpen){
        var now=DateTime.UtcNow.Ticks;
        picker.ItemsSource=s.Items.OrderBy(t=>TaskBook.Archived(t,now)).ThenByDescending(t=>t.Last).ToArray();
        picker.SelectedItem=s.Items.Find(t=>t.Id==(topicEdit??topicSelection))??last??s.Items.FirstOrDefault();
      }
      DescribeTopic(s);
    }
  }
}
