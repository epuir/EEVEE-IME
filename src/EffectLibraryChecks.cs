#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckFavoriteNames(){
      var home=Path.Combine(folder,"names");
      const string script="Write-Output 'MagicSnow'";
      const string alias="桌面魔法飘雪";
      int calls=0;
      string sent=null;
      var namer=new FavoriteNaming("Codex",(rules,input,ct)=>{
        ++calls;sent=input;return Task.FromResult("「"+alias+"」");
      });
      using(var hub=new EffectHub(true,home)){
        hub.CreateNamer=()=>namer;
        var snow=EffectPlan.Parse("start snow","CMD",hub.Snapshot());
        hub.RecordGenerated(snow);
        Assert(hub.Apply(snow)==null,"Names: create isolated preview");
        var state=hub.Snapshot().Single();
        var win=OffscreenTasks(hub);
        try{
          win.Show();win.UpdateLayout();
          var box=(TextBox)win.FindName("FavoriteName");
          var title=(TextBlock)win.FindName("TaskTitle");
          Assert(!((Button)win.FindName("RenameCurrent")).IsVisible,"Names: unstarred item has no rename action");
          TapTaskButton(win,"Star");
          TapTaskButton(win,"RenameCurrent");
          Assert(box.IsVisible&&InputMethod.GetIsInputMethodEnabled(box)&&box.Text==state.Title&&
            !((Button)win.FindName("StopAll")).IsEnabled,"Names: editable Chinese name and disabled task actions");
          box.Text="  ";
          Assert(!((Button)win.FindName("SaveName")).IsEnabled,"Names: reject blank title");
          box.Text="  冬日飘雪  ";
          TapTaskButton(win,"SaveName");
          Assert(title.Text=="冬日飘雪"&&hub.Recent().Single().Title==title.Text&&hub.Snapshot().Single()==state&&
            state.Title=="桌面飘雪"&&calls==0,"Names: live and recent labels update without modifying the effect or using AI");
          var row=EffectRecord.Program("Windows PowerShell",script,"可以的");
          row.DirectoryPath=@"C:\Example\OnlyLocal";
          hub.RecordPrograms(new[]{row});
          hub.ToggleStar(hub.Recent().First());
          TapTaskButton(win,"FavoritesTab");
          var stale=hub.Favorites().First();
          var active=(TextBlock)win.FindName("RecordTitle");
          Assert(active.Text=="可以的"&&TaskKey(win,Key.F2)&&box.IsVisible,"Names: F2 opens favorite editor");
          box.Text="应当取消";
          Assert(TaskKey(win,Key.Escape)&&!box.IsVisible&&active.Text=="可以的","Names: Esc retains previous title");
          TapTaskButton(win,"RenameRecord");
          DrawTaskCenter(win,"name-editor");
          TapTaskButton(win,"SuggestName");
          await WaitFor(()=>box.Text==alias);
          Assert(calls==1&&sent.Contains(script)&&!sent.Contains("OnlyLocal")&&!sent.Contains("可以的")&&
            active.Text=="可以的","Names: explicit AI click, no directory, suggestion waits for confirmation");
          TapTaskButton(win,"SaveName");
          DrawTaskCenter(win,"name-saved");
          var item=hub.Favorites().First();
          Assert(item.Id==stale.Id&&item.Title==alias&&active.Text==alias&&item.Same(stale)&&
            item.ScriptName=="可以的"&&item.Command==script&&item.DirectoryPath==row.DirectoryPath&&
            item.ValidProgram()&&hub.Snapshot().Single()==state,"Names: command, directory, original title and active job intact");
          Assert(hub.RenameFavorite(stale,"迟到的结果")!=null&&hub.RenameFavorite(item,"非法\n名称")!=null&&
            hub.RenameFavorite(item,new string('长',33))!=null,"Names: reject stale and invalid edits");
          var pending=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
          CancellationToken request=default;
          hub.CreateNamer=()=>new FavoriteNaming("Codex",(r,i,c)=>{request=c;return pending.Task;});
          TapTaskButton(win,"RecentTab");
          TapTaskButton(win,"RenameRecord");
          TapTaskButton(win,"SuggestName");
          await WaitFor(()=>request.CanBeCanceled);
          box.Text="手动输入";
          pending.SetResult("迟到的结果");await Task.Delay(40);
          Assert(request.IsCancellationRequested&&box.Text=="手动输入","Names: late AI request cannot overwrite typing");
          TapTaskButton(win,"CancelName");
          var sensitive=EffectRecord.Program("CMD","echo password=example","示例");
          bool rejected=false;
          try{await namer.Suggest(sensitive,CancellationToken.None);}catch(InvalidOperationException){rejected=true;}
          Assert(rejected&&calls==1,"Names: sensitive scripts never reach the provider");
          Assert(hub.ClearRecent()==null,"Names: clear temporary recent records");
        }finally{win.Close();}
      }
      using(var reopened=new EffectHub(true,home)){
        var saved=reopened.Favorites().First();
        Assert(reopened.LibraryError==null&&saved.Title==alias&&saved.Command==script&&saved.OriginalTitle=="可以的"&&
          reopened.Favorites().Last().Title=="冬日飘雪"&&!reopened.HasTasks,"Names: encrypted names survive restart and clearing recent");
        Assert(reopened.ToggleStar(saved)==null&&reopened.RenameFavorite(saved,"过期")!=null&&reopened.Favorites().Length==1,
          "Names: removed favorite cannot be recreated by a stale editor");
      }
    }

    static void CheckEffectLibrary(){
      var home=Path.Combine(folder,"effect-library");
      Directory.CreateDirectory(home);
      string originalId,editedId;
      bool Tuned(EffectState s)=>s.Kind=="snow"&&s.Source=="output"&&s.Pile&&s.Speed==1.6&&
        s.Wind==-.5&&s.Density==1.2&&s.Sensitivity==1.7&&s.Color=="#7FBAFF";
      using(var hub=new EffectHub(true,home)){
        EffectPlan Generate(string command){
          var plan=EffectPlan.Parse(command,"CMD",hub.Snapshot());
          hub.RecordGenerated(plan);
          return plan;
        }
        Assert(hub.LibraryError==null&&!hub.Recent().Any()&&!hub.Favorites().Any(),"Task library starts empty");
        var start=Generate("start snow wind=-0.5 color=#7fbaff density=1.2");
        var preview=hub.Recent().Single();
        Assert(!preview.Executed&&preview.Kind=="snow"&&preview.Origin=="CMD"&&!hub.Snapshot().Any(),
          "Task library saves a generated preset without starting it");
        Assert(hub.Apply(start)==null&&hub.Recent().Single().Id==preview.Id&&hub.Recent()[0].Executed&&
          hub.Recent()[0].Status!=preview.Status,"Execution updates the existing preview");
        originalId=hub.Snapshot().Single().Id;
        var edit=Generate("set "+originalId+" pile=on speed=1.6 source=output sensitivity=1.7");
        editedId=hub.Recent()[0].Id;
        Assert(editedId!=preview.Id&&!hub.Recent()[0].Executed&&!hub.Snapshot().Single().Pile&&
          hub.Apply(edit)==null&&hub.Recent()[0].Id==editedId&&hub.Recent()[0].Executed&&Tuned(hub.Snapshot().Single()),
          "A generated edit is a separate preset with inherited settings");
        var snow=hub.Snapshot().Single();
        var unstarred=hub.Recent()[0];
        Generate("pause "+originalId);
        Generate("resume "+originalId);
        Assert(hub.Recent().Length==2,"Transient controls do not become replayable presets");
        Generate("start music");
        Assert(hub.Recent()[0].Music&&hub.Recent()[0].NeedsFile&&!hub.Recent()[0].Executed,
          "Music previews require a local file and do not open a player");

        var win=OffscreenTasks(hub);
        var records=(ListBox)win.FindName("Records");
        try{
          win.Show();
          TapTaskButton(win,"Star");
          Assert(hub.Starred(snow)&&hub.Favorites().Single().Source=="output"&&hub.Recent()[1].Starred,
            "Current and recent tasks share the same favorite");
          Assert(hub.ToggleStar(unstarred)!=null&&hub.Favorites().Length==1,
            "A stale favorite button cannot duplicate or undo a newer selection");
          TapTaskButton(win,"RecentTab");
          Assert(records.IsVisible&&records.Items.Count==3,"Recent list contains previews and completed operations");
          records.SelectedIndex=1;
          DrawTaskCenter(win,"task-recent");
          records.SelectedIndex=2;
          TapTaskButton(win,"RecordStar");
          Assert(hub.Favorites().Length==2,"Different settings of one effect can be saved separately");
          TapTaskButton(win,"RecordStar");
          Assert(hub.Favorites().Length==1&&hub.Starred(snow)&&!hub.Recent()[2].Starred,
            "Removing a favorite leaves the other version intact");
          TapTaskButton(win,"Replay");
          var initial=hub.Snapshot().Last();
          Assert(!records.IsVisible&&initial.Id!=originalId&&!initial.Pile&&initial.Source==""&&initial.Wind==-.5,
            "Recent replay restores the selected earlier version");
          CheckTaskWindowLifetime(win,hub);
          win=OffscreenTasks(hub);win.Show();
          records=(ListBox)win.FindName("Records");
          ((ListBox)win.FindName("Tasks")).SelectedIndex=1;
          TapTaskButton(win,"Stop");
          Assert(hub.Snapshot().Single()==snow,"Manual close removes the recent replay without touching its original");
          Assert(hub.Control(snow,"set speed=3 source=none")==null&&!hub.Starred(hub.Snapshot().Single()),
            "Editing a running effect leaves its saved settings unchanged");
          var changed=hub.Snapshot().Single();
          TapTaskButton(win,"FavoritesTab");
          DrawTaskCenter(win,"task-favorites");
          var quick=ButtonIn(records,"QuickReplay");
          Assert(records.Items.Count==1&&quick!=null&&quick.IsVisible&&quick.IsEnabled&&
            (quick.Tag as EffectRecord)?.Id==hub.Favorites().Single().Id,"Favorite row exposes one-click replay");
          quick.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
          var copy=hub.Snapshot().Last();
          Assert(hub.Snapshot().Length==2&&copy.Id!=originalId&&Tuned(copy)&&hub.Starred(copy)&&
            hub.Favorites().Length==1&&hub.Snapshot()[0]==changed,"One click creates an independent task sharing the saved preset");
          Assert(hub.Control(copy,"set wind=2")==null&&hub.Snapshot()[0]==changed&&changed.Wind==-.5&&changed.Speed==3,
            "Retuning the copy does not change the original");
          TapTaskButton(win,"RecentTab");
          int count=records.Items.Count;
          records.SelectedItem=records.Items.Cast<ListBoxItem>().Single(item=>((EffectRecord)item.Tag).Music);
          TapTaskButton(win,"Forget");
          Assert(records.Items.Count==count-1&&hub.Recent().Length==count-1&&!hub.Recent().Any(r=>r.Music),
            "Forget removes only the selected recent entry");
          TapTaskButton(win,"CurrentTab");
          CheckTaskWindowLifetime(win,hub);
          Assert(hub.Snapshot().Length==2,"Closing the library keeps both live effects");
          win=OffscreenTasks(hub);win.Show();
          TapTaskButton(win,"StopAll");
          Assert(!hub.Snapshot().Any()&&hub.Favorites().Length==1&&hub.Recent().Length==count-1,
            "Manual close-all ends the favorite replay and the original without removing saved settings");
        }finally{if(win.IsVisible)win.Close();}
      }
      using(var hub=new EffectHub(true,home)){
        Assert(!hub.Snapshot().Any()&&hub.Recent().Any(r=>r.Id==editedId&&r.Executed&&r.Starred)&&
          hub.Favorites().Length==1,"Restart restores records without auto-starting effects");
        var win=OffscreenTasks(hub);
        try{
          win.Show();
          TapTaskButton(win,"RecentTab");
          TapTaskButton(win,"ClearRecent");
          Assert(hub.Recent().Any(),"Clearing recent tasks requires confirmation");
          TapTaskButton(win,"ClearRecent");
          Assert(!hub.Recent().Any()&&hub.Favorites().Length==1,"Clearing recent tasks preserves favorites");
        }finally{win.Close();}
      }
      using(var hub=new EffectHub(true,home)){
        var saved=hub.Favorites().Single();
        Assert(!hub.Recent().Any()&&hub.Replay(saved)==null&&Tuned(hub.Snapshot().Single())&&
          hub.Snapshot()[0].Id!=originalId,"Saved settings survive clearing and restart");
        Assert(hub.ToggleStar(saved)==null&&!hub.Favorites().Any()&&!hub.Starred(hub.Snapshot()[0]),
          "Removing a saved preset updates the running task");
        Assert(hub.Replay(saved)!=null&&hub.Snapshot().Length==1,"A removed favorite cannot be replayed from a stale row");
        var ids=new string[21];
        for(int i=0;i<ids.Length;i++){
          hub.RecordGenerated(EffectPlan.Parse("start rain speed=1."+i.ToString("00"),"CMD",hub.Snapshot()));
          ids[i]=hub.Recent()[0].Id;
        }
        Assert(hub.Recent().Select(r=>r.Id).SequenceEqual(ids.Reverse().Take(20))&&hub.LibraryError==null,
          "Recent tasks keep only the newest 20 records in order");
      }
    }
  }
}
#endif
