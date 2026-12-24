using System;
using System.Linq;
using System.Windows.Controls;

namespace EeveeIme {
  internal partial class PanelApp {
    void InitSiteMemorySettings(){
      var card=Get<Border>("SiteMemoryCard");
      var toggle=Get<CheckBox>("RememberSites");
      var rows=Get<ListBox>("SiteRows");
      void ConfirmClear(bool asking){
        Show("SiteActions",!asking);
        Show("SiteClearPrompt",asking);
        if(asking)B("CancelClearSites").Focus();
      }
      void Refresh(string status=null){
        ConfirmClear(false);
        toggle.IsChecked=sites.Enabled;
        Label("SiteHint").Text=sites.Enabled
          ?"用 AI 指令选中官网并确认填入地址栏后，本机会记住它。下次点名访问时直接给出首页，无需联网搜索。"
          :"已暂停官网记忆。已有记录保留在本机，重新开启后可继续使用。";
        bool expanded=Visible("SiteDetails");
        B("ManageSites").Content=expanded?"收起记录":"管理官网";
        rows.ItemsSource=null;
        try{
          var entries=sites.Snapshot();
          Label("SiteCount").Text="本机 · "+entries.Length+" 条";
          if(expanded)rows.ItemsSource=entries.Select(e=>new{e.Key,Host=new Uri(e.Value).Host}).ToArray();
          Show("SiteEmpty",entries.Length==0&&string.IsNullOrEmpty(sites.Problem));
          B("ClearSites").IsEnabled=entries.Length>0||!string.IsNullOrEmpty(sites.Problem);
        }catch(InvalidOperationException ex){
          Label("SiteCount").Text="";
          Show("SiteEmpty",false);
          B("ClearSites").IsEnabled=true;
          status=ex.Message;
        }
        Label("SiteStatus").Text=status??sites.Problem??"";
        Show("SiteStatus",Label("SiteStatus").Text.Length!=0);
      }
      void Change(Action save,string message=null){
        try{save();}
        catch(InvalidOperationException ex){message=ex.Message;}
        Refresh(message);
      }
      toggle.Click+=(s,e)=>Change(()=>sites.Enabled=toggle.IsChecked==true);
      On("ManageSites",()=>{
        Show("SiteDetails",!Visible("SiteDetails"));
        Refresh();
        Window.UpdateLayout();card.BringIntoView();
      });
      rows.SelectionChanged+=(s,e)=>B("ForgetSite").IsEnabled=rows.SelectedItem!=null;
      On("ForgetSite",()=>{
        if(rows.SelectedValue is string key)Change(()=>sites.Forget(key),"已忘记「"+key+"」的官网。");
      });
      On("ClearSites",()=>ConfirmClear(true));
      On("CancelClearSites",()=>ConfirmClear(false));
      On("ConfirmClearSites",()=>Change(sites.Clear,"已清空官网记忆。"));
      card.IsVisibleChanged+=(s,e)=>{
        if(card.IsVisible)Refresh();
        else{
          Show("SiteDetails",false);
          rows.ItemsSource=null;
          Label("SiteStatus").Text="";
        }
      };
    }
  }
}
