using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal partial class PanelApp {
    static readonly string[] landingPages={"HomePage","Compose","ChatPage","MemoryPage","WebsitesPage"};
    int landing;
    string LandingPage=>landingPages[landing];
    void InitLanding(){
      var selector=Get<ComboBox>("LandingPage");
      selector.ItemsSource=new[]{"伊布小屋","输入面板","AI 对话","伊布记忆","网站管理"};
      selector.SelectedIndex=landing;
      selector.SelectionChanged+=(s,e)=>{
        int selected=selector.SelectedIndex;
        if(selected<0||selected==landing)return;
        try{
#if !CHECK
          using(var options=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(ImeOptions))
            options.SetValue("LandingPage",selected);
#endif
          landing=selected;
          Label("LandingNote").Text="已保存，下次启动或点托盘图标时生效。";
        }catch(Exception ex)when(ex is System.IO.IOException||ex is UnauthorizedAccessException||ex is System.Security.SecurityException){
          selector.SelectedIndex=landing;
          Label("LandingNote").Text="保存失败，仍使用原来的启动页。";
        }
      };
    }
    void InitHubSections(){
      InitLanding();
      On("HubCompose",()=>GoHub("Compose"));
      On("HubDictionary",()=>GoHub("DictionaryPage"));
      On("HubHelp",()=>GoHub("HelpPage"));
      On("HubMemorySettings",()=>GoHub("MemoryPage"));

      Label("HubBuildLabel").Text="当前版本  "+typeof(PanelApp).Assembly.GetName().Version.ToString(3);
      On("HubReleases",()=>{
        const string url="https://github.com/epuir/EEVEE-IME/releases";
        Show("HubReleaseStatus",false);
        try{
          // Open the public release list only at the user's explicit request.
          using(var browser=Process.Start(new ProcessStartInfo(url){UseShellExecute=true})){}
        }catch(Exception ex)when(ex is Win32Exception||ex is InvalidOperationException){
          Label("HubReleaseStatus").Text="请在浏览器中打开 "+url;
          Show("HubReleaseStatus",true);
        }
      });

      // The controls keep their existing save handlers. Mirror only their
      // own feedback here, never the unrelated connection or API key status.
      void Feedback(string name){
        var label=Label(name);
        label.Text=Label("ProfileStatus").Text;
        Show(name,!string.IsNullOrWhiteSpace(label.Text));
      }
      foreach(var id in new[]{"ImeHints","ImeContext","NextWords"})
        Get<CheckBox>(id).Click+=(s,e)=>Feedback("HubInputStatus");
      Get<CheckBox>("BuddySpeech").Click+=(s,e)=>Feedback("HubBuddyStatus");
      On("ClearRecall",()=>Feedback("HubClearStatus"));
      Get<ScrollViewer>("InputPage").IsVisibleChanged+=(s,e)=>Show("HubInputStatus",false);
      Get<ScrollViewer>("GeneralPage").IsVisibleChanged+=(s,e)=>{
        Show("HubBuddyStatus",false);Show("HubClearStatus",false);Show("HubReleaseStatus",false);
      };
      Get<ScrollViewer>("MemoryPage").IsVisibleChanged+=(s,e)=>{
        if(!(bool)e.NewValue||closing)return;
        UpdateHabitStatus();
        var work=taskBook.WorkSnapshot();
        Label("HubWorkingInfo").Text=!work.Available?"任务记忆已关闭":work.Enabled?"已开启":"已暂停";
      };
    }
  }
}
