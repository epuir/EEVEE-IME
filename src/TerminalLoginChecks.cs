#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckTerminalLogin(){
      var dir=Path.GetFullPath(Path.Combine(folder,"login"));
      var link=new TerminalLoginLink(typeof(Checks).Assembly.Location,Path.Combine(dir,"test-startup"));
      var effect=EffectPlan.Parse("start snow pile=on wind=1","CMD",Array.Empty<EffectState>());
      var cmd=EffectRecord.Program("CMD","echo EEVEE-login-check","终端问候");
      cmd.DirectoryPath=dir;
      using(var hub=new EffectHub(true,dir)){
        hub.RecordGenerated(effect);
        hub.RecordPrograms(new[]{cmd});
        hub.ToggleStar(hub.Recent().First());
        hub.ToggleStar(hub.Recent().Last());
        var win=OffscreenTasks(hub);
        CheckBox Box(string id)=>(CheckBox)win.FindName(id);
        void Toggle(string id){
          var box=Box(id);
          Assert(box.IsVisible&&box.IsEnabled,"Login: checkbox available "+id);
          box.IsChecked=!box.IsChecked;
          box.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
          win.UpdateLayout();
        }
        var records=(ListBox)win.FindName("Records");
        try{
          win.Show();TapTaskButton(win,"RecentTab");
          Assert(!Box("LoginRecord").IsVisible&&!link.Registered&&hub.Favorites().All(f=>!f.AtLogin)&&
            hub.SetLogin(hub.Recent()[0],true)!=null,"Login: no implicit enrollment or direct recent record");
          TapTaskButton(win,"FavoritesTab");
          records.SelectedIndex=1;
          Toggle("LoginRecord");
          Assert(((TextBox)win.FindName("LoginCommand")).Text==cmd.Command&&
            ((TextBlock)win.FindName("LoginSummary")).Text.Contains(dir)&&
            !((Grid)win.FindName("CenterBody")).IsEnabled&&!link.Registered&&
            !((Button)win.FindName("ConfirmLogin")).IsDefault,"Login: review exact command/directory before consent");
          Assert(TaskKey(win,Key.Escape)&&!link.Registered&&Box("LoginRecord").IsChecked==false,"Login: Esc cancels");
          Toggle("LoginRecord");
          TapTaskButton(win,"CancelLogin");
          Assert(!File.Exists(link.PathName)&&!hub.HasTasks,"Login: cancel has no side effects");
          records.SelectedIndex=0;
          Toggle("LoginRecord");
          DrawTaskCenter(win,"login-confirm");
          TapTaskButton(win,"ConfirmLogin");
          DrawTaskCenter(win,"login-favorite");
          Assert(link.Registered&&hub.Favorites().Single(f=>f.AtLogin).Kind=="snow"&&!hub.HasTasks&&
            Box("LoginRecord").IsChecked==true,"Login: visible test shortcut added only after confirmation, no immediate launch");
          Assert(hub.RenameFavorite(hub.Favorites()[0],"冬日飘雪")==null&&hub.Favorites()[0].AtLogin,
            "Login: membership follows favorite ID through rename");
          TapTaskButton(win,"Replay");
          Assert(Box("LoginCurrent").IsChecked==true&&hub.Snapshot().Length==1,"Login: current shows the same flag");
          DrawTaskCenter(win,"login-current");
          Toggle("LoginCurrent");
          Assert(!File.Exists(link.PathName)&&hub.HasTasks&&hub.Favorites().All(f=>!f.AtLogin),
            "Login: disabling last removes shortcut without closing active task");
          Toggle("LoginCurrent");TapTaskButton(win,"ConfirmLogin");
          TapTaskButton(win,"StopAll");
          Assert(link.Registered&&!hub.HasTasks&&hub.Favorites()[0].AtLogin,"Login: stopping this session preserves selection");
          var old=hub.Favorites()[1];
          var altered=old.Copy();altered.Command="echo changed";
          Assert(hub.SetLogin(altered,true)!=null&&!hub.Favorites()[1].AtLogin,"Login: reject changed snapshot");
          Assert(hub.SetLogin(old,true)==null&&hub.SetLogin(old,true)!=null&&hub.Favorites().All(f=>f.AtLogin)&&
            Directory.GetFiles(Path.GetDirectoryName(link.PathName)).Length==1,"Login: one shortcut, independent opt-ins");
          hub.ClearRecent();
        }finally{win.Close();}
      }
      using(var admin=new EffectHub(true,dir)){
        string warning=null;
        admin.Error+=s=>warning=s;
        admin.RestoreTerminalLogin(true);
        Assert(warning!=null&&!admin.HasTasks&&admin.Snapshot().Length==0,"Login: no elevated execution");
      }
      using(var hub=new EffectHub(true,dir)){
        Assert(hub.Favorites().Count(f=>f.AtLogin)==2&&!hub.HasTasks&&hub.Recent().Length==0,
          "Login: encrypted selections survive clear and reopen, ordinary startup inert");
        hub.RestoreTerminalLogin(false);
        var running=hub.Snapshot();
        Assert(running.Length==2&&running.Any(t=>t.Kind=="snow"&&t.Pile&&t.Wind==1)&&
          running.Any(t=>t.Command==cmd.Command&&t.DirectoryPath==dir),"Login: replay only saved settings and fixed local echo command");
        hub.RestoreTerminalLogin(false);
        Assert(hub.Snapshot().Length==2,"Login: duplicate signals are ignored");
        var script=running.Single(t=>t.Script);
        Assert(hub.ToggleStar(script)==null&&link.Registered&&hub.Favorites().Length==1,
          "Login: unstar from live task retains other startup selections");
        Assert(hub.ToggleStar(script)==null&&!hub.Favorites().First().AtLogin,"Login: re-favoriting does not restore authorization");
        hub.CloseAllTasks();
      }
      using(var hub=new EffectHub(true,dir)){
        hub.Replay(hub.Favorites().Single(f=>f.AtLogin));
        hub.RestoreTerminalLogin(false);
        Assert(hub.Snapshot().Length==1&&!hub.Snapshot()[0].Script,"Login: no duplicate for manually started task or unselected script");
        hub.ToggleStar(hub.Favorites().Single(f=>f.AtLogin));
        Assert(!File.Exists(link.PathName)&&hub.HasTasks,"Login: unstar last removes registration");
        hub.SetLogin(hub.Favorites().Single(),true);
        Assert(link.Remove()==null,"Login: simulate uninstall, keep encrypted library");
      }
      using(var hub=new EffectHub(true,dir)){
        hub.RestoreTerminalLogin(false);
        Assert(!hub.Favorites().Single().AtLogin&&hub.Snapshot().Length==0,"Login: missing shortcut revokes previous authorization");
        File.WriteAllText(link.PathName,"different shortcut");
        Assert(hub.SetLogin(hub.Favorites()[0],true)!=null&&!hub.Favorites()[0].AtLogin&&
          link.Remove()!=null&&File.ReadAllText(link.PathName)=="different shortcut","Login: never replace or remove an unrelated shortcut");
        File.Delete(link.PathName);
        var file=Path.Combine(dir,"terminal-effects-v1.dat");
        using(var locked=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.None))
          Assert(hub.SetLogin(hub.Favorites()[0],true)!=null&&!link.Registered&&!hub.Favorites()[0].AtLogin,
            "Login: failed data write rolls back new shortcut and checkbox");
      }
      using(var hub=new EffectHub(true,dir)){
        var bad=EffectRecord.Program("CMD","echo never-run","缺失工作目录");
        bad.DirectoryPath=Path.Combine(dir,"missing");
        hub.RecordPrograms(new[]{bad});hub.ToggleStar(hub.Recent()[0]);
        hub.SetLogin(hub.Favorites()[0],true);
        hub.RecordGenerated(EffectPlan.Parse("start rain","CMD",hub.Snapshot()));
        hub.ToggleStar(hub.Recent()[0]);hub.SetLogin(hub.Favorites()[0],true);
        string warning=null;hub.Error+=s=>warning=s;
        hub.RestoreTerminalLogin(false);
        Assert(warning!=null&&hub.Snapshot().Single().Kind=="rain","Login: unavailable location does not block other tasks or prompt");
        foreach(var item in hub.Favorites().Where(f=>f.AtLogin))hub.SetLogin(item,false);
      }
      if(Environment.GetEnvironmentVariable("EEVEE_UI")=="terminal-login"){
        using(var hub=new EffectHub(true,Path.Combine(dir,"examples"))){
          foreach(var sample in TerminalSample.All.Reverse()){
            var option=await sample.Inspect(System.Threading.CancellationToken.None);
            Assert(option.Ready&&hub.UsePreview(option.Record,false)==null,"Login: preview and save "+sample.Id);
          }
          var win=OffscreenTasks(hub);
          try{
            win.Show();TapTaskButton(win,"FavoritesTab");
            var box=(CheckBox)win.FindName("LoginRecord");
            var scroll=(ScrollViewer)win.FindName("RecordDetail");
            Assert(box.TransformToAncestor(scroll).Transform(new Point(0,box.ActualHeight)).Y<=scroll.ActualHeight,
              "Login: long script checkbox visible without scrolling");
            box.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            win.UpdateLayout();
            Assert(((TextBox)win.FindName("LoginCommand")).Text==hub.Favorites()[0].Command,
              "Login: full sample script visible for review");
            TapTaskButton(win,"ConfirmLogin");
            Assert(hub.Favorites().Length==6&&hub.Favorites().Single(f=>f.AtLogin).Title==TerminalSample.All[0].Title&&
              hub.Snapshot().Length==0,"Login: select only Rain among six samples without running it");
            DrawTaskCenter(win,"login-samples");
            box.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            Assert(!hub.Favorites().Any(f=>f.AtLogin),"Login: sample opt-out leaves all six inactive");
          }finally{win.Close();}
        }
        panel.TestTaskListener();
        Assert(await Task.Run(()=>PanelApp.ForwardTerminalLogin())==0,"Login: single-instance notification through isolated same-program pipe");
      }
    }
  }
}
#endif
