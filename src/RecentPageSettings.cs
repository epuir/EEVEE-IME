using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Controls;

namespace EeveeIme {
  internal partial class PanelApp {
    void InitRecentPageSettings(){
      var toggle=Get<CheckBox>("RememberPages");
      var editor=Get<TextBox>("ExcludedPageHosts");
      var card=Get<Border>("RecentPageCard");
      void Status(string text){
        Label("RecentPageStatus").Text=text;
        Show("RecentPageStatus",text.Length!=0);
        Window.UpdateLayout();card.BringIntoView();
      }
      void Edit(bool open){
        editor.Text=open?(RecentPages.ExcludedHosts??"").Replace(",",Environment.NewLine):"";
        B("EditPageExclusions").Content=open?"取消编辑":"排除网站";
        Show("PageExclusions",open);
        if(open)editor.Focus();
      }
      toggle.IsChecked=RecentPages.Enabled;
      toggle.Click+=(s,e)=>{
        try{
          RecentPages.Enabled=toggle.IsChecked==true;
          Status(RecentPages.Enabled?"已开启，允许当前模型使用上下文时生效。":"已关闭并清空网页短期记忆。");
        }catch{
          toggle.IsChecked=RecentPages.Enabled;
          Status("网页短期记忆设置未能保存，请重试。");
        }
      };
      On("ClearRecentPages",()=>{
        RecentPages.Clear();
        Status("已清空网页短期记忆。");
      });
      On("EditPageExclusions",()=>{
        Edit(!Visible("PageExclusions"));
        Status("");
      });
      On("SavePageExclusions",()=>{
        var hosts=PageExclusionList(editor.Text);
        if(hosts==null){
          Status("请填写完整域名，如 example.com，去掉网址前缀和路径。");
          editor.Focus();return;
        }
        try{RecentPages.ExcludedHosts=hosts;}
        catch{Status("排除列表未能保存，请重试。");return;}
        Edit(false);
        Status(hosts.Length==0?"已清空排除列表和网页记忆。":"已保存排除列表，并清空网页记忆。");
      });
      card.IsVisibleChanged+=(s,e)=>{
        if(!card.IsVisible)Show("RecentPageStatus",false);
      };
    }

    // Reject the entire edit if any entry would silently fail to match.
    internal static string PageExclusionList(string text){
      var entries=new List<string>();
      var unique=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      var idn=new IdnMapping{UseStd3AsciiRules=true};
      foreach(var entry in text.Split(new[]{' ','\r','\n','\t',',','，',';','；','、'},StringSplitOptions.RemoveEmptyEntries)){
        string host;
        try{host=idn.GetAscii(entry.TrimEnd('.')).ToLowerInvariant();}
        catch(ArgumentException){return null;}
        if(!host.Contains(".")||Uri.CheckHostName(host)!=UriHostNameType.Dns)return null;
        if(unique.Add(host))entries.Add(host);
      }
      return string.Join(",",entries);
    }
  }
}
