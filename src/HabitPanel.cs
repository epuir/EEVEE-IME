using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal partial class PanelApp {
    int habitView;
    List<HabitStore.Entry> shownHabits;
    void InitHabits(){
      InitPredictionControls();
      var toggle=Get<CheckBox>("LearnHabits");
      toggle.Click+=(s,e)=>{
        bool saved=habits.SetEnabled(toggle.IsChecked==true);
        UpdateHabitStatus();
        if(!saved)Label("HabitStatus").Text="设置未能保存，请检查数据目录的写入权限。";
      };
      On("ManageHabits",()=>{if(Visible("HabitDetails"))CloseHabits();else LoadHabits();});
      On("RefreshHabits",LoadHabits);
      Get<TextBox>("HabitSearch").TextChanged+=(s,e)=>FilterHabits();
      var rows=Get<ListBox>("HabitRows");
      rows.SelectionChanged+=(s,e)=>B("ForgetHabit").IsEnabled=rows.SelectedItem!=null;
      On("ForgetHabit",()=>{
        var row=rows.SelectedItem as HabitStore.Entry;
        if(row==null)return;
        try{habits.Remove(row);LoadHabits();}
        catch{Label("HabitStatus").Text="未能删除这条记录，请重试。";}
      });
      On("EraseHabits",()=>{
        if(MessageBox.Show(Window,"确定清空所有自动学习的记录吗？个人词库会保留。此操作无法撤销。","清空长期记忆",
          MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        try{habits.Clear();LoadHabits();}
        catch{Label("HabitStatus").Text="未能清空记录，请重试。";}
      });
      UpdateHabitStatus();
    }
    void UpdateHabitStatus(){
      var toggle=Get<CheckBox>("LearnHabits");
      toggle.IsChecked=habits.Enabled;
      toggle.IsEnabled=B("ManageHabits").IsEnabled=habits.Available;
      Label("HabitStatus").Text=habits.Problem??(habits.Enabled
        ?"按软件分别学习。选词记录在本机参与排序，不附加到云端请求。"
        :"已暂停学习和推荐。已有记录保留在本机，随时可以删除。");
    }
    void CloseHabits(){
      habitView++;shownHabits=null;
      Get<ListBox>("HabitRows").ItemsSource=null;
      Get<TextBox>("HabitSearch").Clear();
      Show("HabitDetails",false);B("ManageHabits").Content="管理记录";
      Get<ScrollViewer>("MemoryPage").ScrollToTop();
    }
    async void LoadHabits(){
      int request=++habitView;
      B("ManageHabits").Content="收起记录";Show("HabitDetails",true);
      shownHabits=null;Get<ListBox>("HabitRows").ItemsSource=null;
      B("EraseHabits").IsEnabled=false;Label("HabitCount").Text="";
      Show("HabitEmpty",true);Label("HabitEmpty").Text="正在读取本地记录…";
      try{
        var records=await Task.Run(()=>habits.All());
        if(closing||habitView!=request)return;
        shownHabits=records;
        FilterHabits();UpdateHabitStatus();
        B("EraseHabits").IsEnabled=records.Count>0;
      }catch{
        if(closing||habitView!=request)return;
        Label("HabitEmpty").Text="记录无法读取，请确认当前 Windows 账户。";
        B("EraseHabits").IsEnabled=habits.Available;
      }
      Window.UpdateLayout();Get<Border>("HabitCard").BringIntoView();
    }
    void FilterHabits(){
      if(shownHabits==null)return;
      var q=Get<TextBox>("HabitSearch").Text.Trim();
      var filtered=q.Length==0?shownHabits:shownHabits.Where(e=>
        e.AppName.IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0||
        (e.App??"").IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0||
        e.Spelling.IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0||
        e.Text.IndexOf(q,StringComparison.OrdinalIgnoreCase)>=0).ToList();
      var rows=Get<ListBox>("HabitRows");rows.ItemsSource=filtered;
      if(filtered.Count>0)rows.ScrollIntoView(filtered[0]);
      Label("HabitCount").Text=q.Length==0?"共 "+filtered.Count+" 条":filtered.Count+" / "+shownHabits.Count+" 条";
      Show("HabitEmpty",filtered.Count==0);
      Label("HabitEmpty").Text=q.Length==0?"还没有学习记录":"没有匹配的记录";
    }
  }
}
