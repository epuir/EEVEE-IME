#if CHECK
using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal sealed partial class HabitStore {
    // Match the on-disk representation used before per-application learning.
    internal void SeedLegacy(){
      var payload=Encoding.UTF8.GetBytes(new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(
        new[]{new{Code="xm",Full=false,Text="旧版用词",Count=9,Last=DateTime.UtcNow.Ticks,Weight=9.0}}));
      Run("INSERT INTO habits(tag,data) VALUES(?,?)",Index("xm",false,null),Protect(payload));
    }
  }
  internal partial class PanelApp{
    internal HabitStore TestHabits=>habits;
  }
  internal static partial class Checks {
    static async Task CheckHabits(){
      string pipeName="EeveeIme.ScopeTest."+Guid.NewGuid().ToString("N");
      using(var server=new NamedPipeServerStream(pipeName,PipeDirection.InOut,1,PipeTransmissionMode.Message,PipeOptions.Asynchronous))
      using(var client=new NamedPipeClientStream(".",pipeName,PipeDirection.InOut,PipeOptions.Asynchronous)){
        var wait=server.WaitForConnectionAsync();
        await client.ConnectAsync(2000);await wait;
        var caller=AppScope.Caller(server);
        Assert(!string.IsNullOrEmpty(caller)&&caller==AppScope.FromFile(System.Reflection.Assembly.GetExecutingAssembly().Location),
          "Resolve the actual local pipe caller without using foreground focus");
      }
      string path=Path.Combine(folder,"personalization");
      const string spelling="mytestspelling";
      using(var db=new HabitStore(path)){
        Assert(db.Enabled,"Fresh database ready");
        Assert(!db.Record("raw",false,"RAW")&&!db.Record("pwd",false,"验证码123456")&&
               !db.Record("mail",false,"邮箱a@test.invalid")&&!db.Record("xx",false,"群号123456")&&
               !db.Record("invalid key",false,"不可用")&&db.All().Count==0,"Exclude raw, sensitive and malformed selections");
        Assert(db.Record(spelling,false,"加密检查用词")&&db.Record("WX",false,"我想")&&
               db.Record("wx",false,"我想")&&db.Record("wx",false,"微信")&&
               db.Record("wx",true,"我先"),"Save normalized spellings and variants");
        Assert(db.Find("wx",false).SequenceEqual(new[]{"我想","微信"})&&db.Find("wx",true).Single()=="我先","Frequency and full pinyin isolation");
        Assert(db.Record("wx",false,"微信")&&db.Find("wx",false).First()=="微信","Recency breaks frequency ties");
        var manual=new System.Collections.Generic.List<Candidate>{new Candidate{Text="无限",Kind="个人"}};
        Assert(db.Rank("wx",false,manual).First().Text=="无限","Manual entries outrank learned choices");
        Assert(db.SetEnabled(false)&&!db.Record("wx",false,"危险")&&db.Find("wx",false).Length==0,"Pause both recording and ranking");
      }
      var persisted=File.ReadAllBytes(Path.Combine(path,HabitStore.FileName));
      Assert(!Encoding.UTF8.GetString(persisted).Contains(spelling)&&!Encoding.UTF8.GetString(persisted).Contains("加密检查用词")&&
             !Encoding.Unicode.GetString(persisted).Contains("加密检查用词"),"No plain spelling or text in SQLite");
      using(var db=new HabitStore(path)){
        Assert(!db.Enabled&&db.SetEnabled(true)&&db.Find(spelling,false).Single()=="加密检查用词","Persistence after reopen and resume");
        var rows=db.All();
        Assert(rows.Single(r=>r.Text=="微信").Count==2&&rows.Count==4,"One count per confirmed pair");
        db.Remove(rows.First(r=>r.Text=="微信"));
        Assert(db.Find("wx",false).Single()=="我想","Forget one variant only");
        db.Clear();
      }
      using(var again=new HabitStore(path))Assert(again.All().Count==0,"Clear survives reopening");
      string codeApp=AppScope.FromFile(@"C:\One\Code.EXE"),chatApp=AppScope.FromFile(@"C:\Two\DingTalk.exe");
      Assert(codeApp=="code.exe"&&AppScope.FromFile(@"D:\Three\code.exe")==codeApp&&
        AppScope.Name(codeApp)=="VS Code"&&AppScope.FromFile("unknown")==null,"App identity uses only the executable name");
      using(var scoped=new HabitStore(path)){
        scoped.SeedLegacy();
        Assert(!scoped.Record("xm",false,"错误归类",null)&&scoped.Find("xm",false,null).Length==0&&
          scoped.Find("xm",false,codeApp).Length==0&&scoped.Find("xm",false).Length==0,"Do not reuse unclassified history or learn from unknown apps");
        Assert(scoped.Record("xm",false,"项目",codeApp)&&scoped.Record("xm",false,"小明",chatApp)&&
          scoped.Record("xm",true,"小米",codeApp),"Independent app/mode records");
        Assert(scoped.Examples("xmjd",false,codeApp).SequenceEqual(new[]{"xm → 项目"})&&
          scoped.Examples("xmjd",false,chatApp).SequenceEqual(new[]{"xm → 小明"})&&
          scoped.Examples("xmjd",true,chatApp).Length==0&&scoped.Examples("abc",false,codeApp).Length==0,
          "Only matching parts of initials guide longer sentences in this app");
        Assert(scoped.Examples("xm",false,codeApp,new[]{"项目！"}).Length==0,"Rejected memories stay off the next page");
        var alternatives=new System.Collections.Generic.List<Candidate>{new Candidate{Text="小明",Kind="本机千问"}};
        var adjusted=scoped.Rank("xm",false,alternatives,codeApp,"小明");
        Assert(adjusted[0].Text=="小明"&&adjusted[1].Text=="项目"&&scoped.Find("xm",false,codeApp).Single()=="项目",
          "Current Qwen context can outweigh a past habit without training on the prediction");
        string sys,user;
        var examples=scoped.Examples("xmjd",false,codeApp);
        ModelService.ComposePrompt(ModelProfile.Preset(3),"xmjd","同步一下",new[]{"姓名记得"},false,true,null,codeApp,examples,out sys,out user);
        Assert(user.Contains("VS Code")&&user.Contains("同步一下")&&user.Contains("xm → 项目")&&user.Contains("xmjd")&&
          !user.Contains("小明")&&!user.Contains("旧版用词"),"Qwen receives app, context and only matching local habits");
        ModelService.ComposePrompt(ModelProfile.Preset(0),"xmjd","同步一下",new[]{"姓名记得"},false,true,null,codeApp,examples,out sys,out user);
        Assert(!user.Contains("项目")&&!user.Contains("VS Code")&&!user.Contains(codeApp)&&user.Contains("同步一下"),"Remote prompt omits app and learned examples even when provided");
        Assert(scoped.SetEnabled(false)&&!scoped.Record("xm",false,"新名",codeApp)&&scoped.Examples("xmjd",false,codeApp).Length==0&&
          scoped.SetEnabled(true),"Pause also disables app-specific examples");
      }
      var file=File.ReadAllBytes(Path.Combine(path,HabitStore.FileName));
      Assert(!Encoding.UTF8.GetString(file).Contains(codeApp)&&!Encoding.Unicode.GetString(file).Contains(chatApp),"App names not visible in database");
      using(var scoped=new HabitStore(path)){
        Assert(scoped.Find("xm",false,codeApp).Single()=="项目"&&scoped.Find("xm",false,chatApp).Single()=="小明"&&
          scoped.Find("xm",true,codeApp).Single()=="小米","Application separation survives restart");
        scoped.Remove(scoped.All().Single(x=>x.AppName=="旧版未分类"));
        scoped.Remove(scoped.All().Single(x=>x.Text=="小明"));
        Assert(scoped.Find("xm",false,chatApp).Length==0&&scoped.Find("xm",false,codeApp).Single()=="项目"&&
          scoped.All().Count==2,"Forget only the selected application's entry or legacy row");
      }
      var live=panel.TestHabits;
      Assert(live.Record("wx",false,"我想")&&live.Record("gj",false,"感觉")&&
        live.Record("bwtjdgithub",false,"帮我提交到 GitHub"),"Seed isolated UI fixtures");
      var ranked=await panel.TestIme('q',"wx");
      Assert(ranked.Split('\t')[2]=="我想"&&ranked.Contains("个人习惯"),"Learned candidate first in TSF");
      Assert((await panel.TestIme('q',"gj",before:"这只股票的")).Split('\t')[2]=="股价","Specific context overrides a generic preference");
      await Test("wx","我想");
      Assert((List.SelectedItem as Candidate).Kind==HabitStore.Label,"Independent panel shares the preference");
      live.Record("xm",false,"项目",codeApp);
      live.Record("xm",false,"小明",chatApp);
      Assert((await panel.TestIme('q',"xm",app:codeApp)).Split('\t')[2]=="项目"&&
        (await panel.TestIme('q',"xm",app:chatApp)).Split('\t')[2]=="小明","TSF ranks the same initials separately per app");
      Click("Clear");Click("NavMemory");Click("ManageHabits");
      var rowsView=panel.Get<ListBox>("HabitRows");
      await WaitFor(()=>rowsView.Items.Count==5);
      Snap("habits");
      Box("HabitSearch").Text="钉钉";
      Assert(rowsView.Items.Count==1&&((HabitStore.Entry)rowsView.Items[0]).Text=="小明","Search by application name");
      Box("HabitSearch").Text="github";
      Assert(rowsView.Items.Count==1,"Search learned choices");
      rowsView.SelectedIndex=0;Click("ForgetHabit");
      await WaitFor(()=>panel.Get<Button>("EraseHabits").IsEnabled);
      Assert(!live.All().Any(e=>e.Code=="bwtjdgithub"),"Forget from settings");
      var toggle=panel.Get<CheckBox>("LearnHabits");
      toggle.IsChecked=false;toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      Assert((await panel.TestIme('q',"wx")).Split('\t')[2]=="微信"&&!live.Record("wx",false,"我先"),"Settings switch stops ranking and writes");
      toggle.IsChecked=true;toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      Click("QuickCompose");
      Assert(rowsView.ItemsSource==null&&Box("HabitSearch").Text==""&&live.Find("wx",false).Single()=="我想","Close discards visible history only");
      live.Clear();
    }
  }
}
#endif
