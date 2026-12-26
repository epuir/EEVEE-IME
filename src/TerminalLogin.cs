using System;
using System.Linq;
using System.Security.Principal;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace EeveeIme {
  internal partial class PanelApp {
    internal void QueueTerminalLogin(){
      Window.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(()=>{
        if(closing)return;
        bool elevated;
        try{
          using(var identity=WindowsIdentity.GetCurrent())
            elevated=new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }catch{return;}
        effects.RestoreTerminalLogin(elevated);
      }));
    }
  }

  internal sealed partial class TerminalCenter {
    EffectRecord loginTarget;
    void InitLogin(){
      foreach(string key in new[]{"LoginRecord","LoginCurrent"}){
        var box=Get<CheckBox>(key);
        box.Click+=(s,e)=>{
          var favorite=box.Tag as EffectRecord;
          box.IsChecked=favorite?.AtLogin==true;
          if(closed||libraryBusy||updating||loadingRecords||loginTarget!=null||renaming!=null||
             favorite==null||!box.IsVisible||!box.IsEnabled||WindowState==WindowState.Minimized)return;
          if(favorite.AtLogin){SaveLogin(favorite,false);return;}
          loginTarget=favorite;
          Label("LoginTitle").Text=favorite.Title;
          Label("LoginSummary").Text=favorite.Script?
            favorite.Origin+"  ·  工作目录  "+(favorite.DirectoryPath??EffectRecord.DefaultDirectory):
            favorite.Summary+(favorite.HasPlayer?"\n"+favorite.SessionFile:"");
          var command=Get<TextBox>("LoginCommand");
          command.Visibility=favorite.Script?Visibility.Visible:Visibility.Collapsed;
          command.Text=(favorite.Command??"")+(favorite.SavedBody==null?"":"\n\n"+favorite.SavedBody);
          command.ScrollToHome();
          Label("LoginHint").Text=(favorite.Script?"请核对原命令，只开启你信任的脚本。":"")+
            "取消勾选或取消收藏即可关闭自启。关闭当前任务只会停止本次运行。";
          Get<Grid>("CenterBody").IsEnabled=false;
          Get<Grid>("LoginLayer").Visibility=Visibility.Visible;
          Get<ScrollViewer>("LoginDetail").ScrollToTop();
          Get<Button>("CancelLogin").Focus();
        };
      }
      Get<Button>("CancelLogin").Click+=(s,e)=>EndLogin();
      Get<Button>("ConfirmLogin").Click+=(s,e)=>{
        if(closed||loginTarget==null||!IsVisible||WindowState==WindowState.Minimized)return;
        var target=loginTarget;
        EndLogin();
        SaveLogin(target,true);
      };
    }
    void EndLogin(){
      if(loginTarget==null)return;
      loginTarget=null;
      Get<TextBox>("LoginCommand").Clear();
      Label("LoginTitle").Text=Label("LoginSummary").Text="";
      Get<Grid>("LoginLayer").Visibility=Visibility.Collapsed;
      Get<Grid>("CenterBody").IsEnabled=true;
      if(!closed)Get<CheckBox>(page==Page.Current?"LoginCurrent":"LoginRecord").Focus();
    }
    void SaveLogin(EffectRecord item,bool enabled){
      LibraryAction(()=>hub.SetLogin(item,enabled)??(enabled?
        "已开启开机自启，下次登录 Windows 时运行。":"已关闭开机自启，当前运行的任务不受影响。"));
    }
    void ShowLogin(string key,EffectRecord item,bool visible){
      var box=Get<CheckBox>(key);
      if(box.IsMouseCaptured&&(box.Tag as EffectRecord)?.Id!=item?.Id)box.ReleaseMouseCapture();
      box.Visibility=visible?Visibility.Visible:Visibility.Collapsed;
      box.Tag=item;
      box.IsEnabled=item!=null;
      box.IsChecked=item?.AtLogin==true;
      box.ToolTip=item==null?"请先收藏这项任务，再设置开机自启。":
        item.AtLogin?"下次登录 Windows 时不再运行，当前任务不受影响。":"每次登录 Windows 时自动运行这条收藏。";
    }
  }

  internal sealed partial class EffectHub {
    bool loginHandled;
    internal string SetLogin(EffectRecord item,bool enabled)=>closed?Missing:library.SetLogin(item,enabled);
    internal void RestoreTerminalLogin(bool elevated){
      if(closed||loginHandled)return;
      loginHandled=true;
      if(!library.HasLogin)return;
      if(elevated){
        Error?.Invoke("当前 EEVEE 正以管理员身份运行，已跳过开机自启任务。");
        return;
      }
      int failed=0;
      foreach(var item in Favorites().Where(f=>f.AtLogin)){
        if(closed)return;
        try{
          // The user may have launched a favorite before Windows delivered
          // the startup notification. Respect existing (even paused) tasks.
          if(tasks.Any(t=>(!t.State.Script||t.Job!=null)&&FavoriteFor(t.State)?.Id==item.Id))continue;
          if(Replay(item,true)!=null)failed++;
        }catch(Exception){failed++;}
      }
      if(failed!=0)Error?.Invoke("有 "+failed+" 项开机自启任务未能启动。请在「收藏」中检查原命令、目录或音乐文件。");
    }
  }
}
