using System;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal partial class PanelApp {
    OwnerMemory.Snapshot ownerSaved;
    bool loadingOwner,ownerEdited;

    void InitOwnerPanel(){
      Get<Image>("OwnerBuddy").SetResourceReference(Image.SourceProperty,"SkinBuddy");
      Get<ComboBox>("OwnerTone").ItemsSource=new[]{"自动","温柔","活泼","沉稳"};
      Get<ComboBox>("OwnerDetail").ItemsSource=new[]{"自动","简短","详细"};
      foreach(var id in new[]{"OwnerEnabled","OwnerLearn"}){
        var toggle=Get<CheckBox>(id);
        toggle.Checked+=(s,e)=>OwnerStatus();
        toggle.Unchecked+=(s,e)=>OwnerStatus();
      }
      Get<TextBox>("OwnerNickname").TextChanged+=(s,e)=>OwnerStatus();
      Get<ComboBox>("OwnerTone").SelectionChanged+=(s,e)=>OwnerStatus();
      Get<ComboBox>("OwnerDetail").SelectionChanged+=(s,e)=>OwnerStatus();
      On("ManageOwner",()=>{
        if(!Visible("OwnerDetails")){ShowOwnerDetails();return;}
        Show("OwnerDetails",false);B("ManageOwner").Content="管理偏好";
      });
      On("RevertOwner",()=>ReadOwner(true));
      On("SaveOwner",()=>ApplyOwner(()=>owner.Configure(
        Get<CheckBox>("OwnerEnabled").IsChecked==true,Get<CheckBox>("OwnerLearn").IsChecked==true,
        Get<TextBox>("OwnerNickname").Text,Get<ComboBox>("OwnerTone").SelectedIndex,
        Get<ComboBox>("OwnerDetail").SelectedIndex),true,"已保存主人记忆偏好。"));
      On("ForgetOwnerLearned",()=>{
        if(MessageBox.Show(Window,"忘记学到的表达偏好和任务统计吗？你设定的称呼、语气和篇幅会保留。","忘记学习记录",
          MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes)
          ApplyOwner(()=>owner.ForgetLearned(),false,"已忘记学习记录。");
      });
      On("ClearOwner",()=>{
        var prompt="清空称呼、偏好和学习记录，并关闭主人记忆吗？"+(ownerEdited?"未保存的更改也会丢失。":"")+"此操作无法撤销。";
        if(MessageBox.Show(Window,prompt,"清空并关闭主人记忆",MessageBoxButton.YesNo,
          MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes)
          ApplyOwner(()=>owner.Clear(),true,"已清空并关闭主人记忆。");
      });
      Get<Border>("OwnerCard").IsVisibleChanged+=(s,e)=>{if((bool)e.NewValue)ReadOwner();};
      ReadOwner();
    }

    internal void ShowOwnerDetails(){
      ReadOwner();
      Show("OwnerDetails",true);B("ManageOwner").Content="收起偏好";
      Window.UpdateLayout();Get<Border>("OwnerCard").BringIntoView();
    }

    void ApplyOwner(Action change,bool resetDraft,string message){
      try{change();ReadOwner(resetDraft,message);}
      catch(Exception ex)when(ex is ArgumentException||ex is InvalidOperationException){ReadOwner(false,ex.Message);}
      Window.UpdateLayout();Get<Border>("OwnerCard").BringIntoView();
    }

    void ReadOwner(bool resetDraft=false,string message=null){
      ownerSaved=owner.View();
      // A new summary or greeting must not overwrite an unfinished edit.
      if(resetDraft||!ownerEdited){
        loadingOwner=true;
        try{
          Get<CheckBox>("OwnerEnabled").IsChecked=ownerSaved.Enabled;
          Get<CheckBox>("OwnerLearn").IsChecked=ownerSaved.Learn;
          Get<TextBox>("OwnerNickname").Text=ownerSaved.Nickname??"";
          Get<ComboBox>("OwnerTone").SelectedIndex=ownerSaved.Tone;
          Get<ComboBox>("OwnerDetail").SelectedIndex=ownerSaved.Detail;
        }finally{loadingOwner=false;}
      }
      Label("OwnerGreeting").Text=ownerSaved.Greeting;
      Label("OwnerSummary").Text=ownerSaved.Summary;
      OwnerStatus(!string.IsNullOrEmpty(ownerSaved.Problem)?ownerSaved.Problem:message);
    }

    void OwnerStatus(string message=null){
      if(loadingOwner)return;
      ownerEdited=(Get<CheckBox>("OwnerEnabled").IsChecked==true)!=ownerSaved.Enabled||
        (Get<CheckBox>("OwnerLearn").IsChecked==true)!=ownerSaved.Learn||
        Get<TextBox>("OwnerNickname").Text!=(ownerSaved.Nickname??"")||
        Get<ComboBox>("OwnerTone").SelectedIndex!=ownerSaved.Tone||
        Get<ComboBox>("OwnerDetail").SelectedIndex!=ownerSaved.Detail;
      B("RevertOwner").IsEnabled=ownerEdited;
      B("SaveOwner").IsEnabled=ownerEdited||!string.IsNullOrEmpty(ownerSaved.Problem);
      Label("OwnerState").Text=ownerEdited?"有未保存的更改":!string.IsNullOrEmpty(ownerSaved.Problem)?"查看提示":
        !ownerSaved.Enabled?"已关闭":ownerSaved.Learn?"已开启 · 自动学习":"已开启 · 学习已暂停";
      Label("OwnerStatus").Text=message??ownerSaved.Problem??"";
      Show("OwnerStatus",Label("OwnerStatus").Text.Length>0);
    }
  }
}
