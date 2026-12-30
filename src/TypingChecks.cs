#if CHECK
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal partial class PanelApp {
    internal Task<string> TestTyping(string message,string app="sample.exe")=>TypingAction(message.Split('\t'),app,0);
    internal Task<string> TestPrivateTyping(string raw)=>Candidates('q',true,raw,"",CancellationToken.None,app:"sample.exe",anonymous:true);
    internal bool TestReference(bool value){var saved=imeContext;imeContext=value;return saved;}
  }
  internal static partial class Checks {
    static async Task CheckSharedTyping(){
      var ct=CancellationToken.None;
      var lang=panel.TestDecoder;
      var store=panel.TestHabits;
      var profile=ModelProfile.Preset(0);profile.Secret="offline-only";
      var api=new SimulatedAPI();
      panel.TestService(new ModelService(api));panel.SwapTestProfile(profile);
      const string app="sample.exe";
      async Task<string[]> Words(string key,string prefix="",string program=app)=>
        (await panel.TestIme('q',key,before:prefix,app:program,autoSpelling:true)).Split('\t').Skip(2).ToArray();
      var saved=panel.TestReference(true);
      try{
        foreach(var pair in new[]{"xswl 笑死我了","pofangle 破防了","shekong 社恐","bingmeishi 冰美式","luosifen 螺蛳粉",
          "wuyu 无语","yibu 伊布","baobao 宝宝","xiabanlm 下班了吗","mingtianwsyqcfm 明天晚上一起吃饭吗","nihap 你好",
          "yibu 一步 往前","yibu 一部 看了","baobao 包包 今天买了","baobao 抱抱 那就给你一个","zai 再 下次","zai 在 我"}){
          var p=pair.Split(' ');var page=await Words(p[0],p.Length==3?p[2]:"");
          Assert(page.Length>0&&Lexicon.Identity(page[0])==p[1],"Shared chat: "+pair+" -> "+string.Join("/",page));
        }
        var custom=new Dictionary<string,string>{{"yibu","自选内容"}};
        Assert(Lexicon.Guess("yibu","往前",true,custom,lang,ct)[0].Text=="自选内容","Shared chat: manual dictionary outranks the next word");
        var toggle=panel.Get<CheckBox>("NextWords");
        void Set(bool enabled){toggle.IsChecked=enabled;toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
        Assert(toggle.IsChecked==true&&(await panel.TestTyping("n+\t明天")).StartsWith("+\t联想\t早上")&&
          (await panel.TestTyping("n+\t明天早上")).StartsWith("+\t联想\t几点"),"Next words: default on, longest suffix first");
        Set(false);
        Assert(await panel.TestTyping("n+\t明天")=="-\t","Next words: off hides suggestions");
        Set(true);panel.TestReference(false);
        Assert(await panel.TestTyping("n+\t明天")=="-\t","Next words: no context grant");
        panel.TestReference(true);
        Assert(await panel.TestTyping("n+\t密码")=="-\t"&&await panel.TestTyping("n+\t明天!")=="-\t"&&
          await panel.TestTyping("n+\t"+new string('甲',22))=="-\t","Next words: reject sensitive and malformed input");
        string pairMessage="L+\txiaocui\t小崔\tzaohua\t造化\t\t";
        // The stock decoder may already spell 造化小崔. Forgetting a
        // preference must restore that ranking, not blacklist the text.
        var originalShort=await Words("zhxc");
        var originalFull=await Words("zaohuaxiaocui");
        await panel.TestTyping(pairMessage);
        var first=await Words("zhxc");
        Assert(first.Contains("造化小崔"),"Phrases: first adjacency is offered");
        await panel.TestTyping(pairMessage);
        Assert((await Words("zhxc")).First()=="造化小崔"&&(await Words("zaohuaxiaocui")).First()=="造化小崔"&&
          (await panel.TestTyping("n+\t造化")).StartsWith("+\t联想\t小崔"),"Phrases: repeated adjacency gains short/full spellings and next word");
        Assert(!(await Words("zhxc","","other.exe")).Contains("造化小崔")&&
          !(await panel.TestPrivateTyping("zhxc")).Contains("造化小崔"),"Phrases: isolated by app and field privacy");
        await panel.TestTyping("l+\tsrf\t输入法\tbu\t布\tyi\t伊");
        Assert(store.All().Any(e=>e.Combined&&e.Text=="伊布输入法"&&e.Code=="ybsrf"),"Phrases: three selections and mixed readings");
        await panel.TestTyping("L+\tma\t码\tmi\t密\t\t");
        Assert(!store.All().Any(e=>e.Combined&&e.Text=="密码"),"Phrases: sensitive fragments never combine");
        await panel.TestTyping("L+\t\t早上\tmingtian\t明天\t\t");
        Assert(store.All().Any(e=>e.Combined&&e.Text=="明天早上"),"Phrases: a confirmed next word can continue the chain");
        Assert((await panel.TestTyping("f+\t\t早上")).StartsWith("+")&&
          (await panel.TestTyping("n+\t明天")).Contains("早上"),"Phrases: forget a learned link without removing built-in words");
        store.SetEnabled(false);
        await panel.TestTyping("L+\tcheng\t橙\tzi\t紫\t\t");
        Assert(!(await Words("zhxc")).Contains("造化小崔")&&!(await panel.TestTyping("n+\t造化")).Contains("小崔")&&
          !store.All().Any(e=>e.Text=="紫橙"),"Phrases: pause hides both input and output learning");
        store.SetEnabled(true);
        store.Record("zhxc",false,"造化小崔",app);
        store.Record("zaohuaxiaocui",true,"造化小崔",app);
        store.Record("zhxc",false,"造化小崔","other.exe");
        Assert((await panel.TestTyping("f+\tzhxc\t造化小崔")).StartsWith("+")&&
          !store.All().Any(e=>e.App==app&&e.Text=="造化小崔"),"Forget: remove a generated phrase and direct selections");
        Assert((await Words("zhxc")).SequenceEqual(originalShort)&&(await Words("zaohuaxiaocui")).SequenceEqual(originalFull),
          "Forget: restore the original ranking for both spellings");
        Assert((await Words("zhxc","","other.exe")).First()=="造化小崔","Forget: preserve other applications");
        await panel.TestTyping(pairMessage);
        Assert((await panel.TestTyping("f+\txiaocui\t小崔")).StartsWith("+")&&
          !(await panel.TestTyping("n+\t造化")).Contains("小崔"),"Forget: remove the learned successor from a regular candidate");
        Assert(store.Record("yibu",true,"移步",app)&&(await Words("yibu")).First()=="移步"&&
          (await panel.TestTyping("f+\tyibu\t移步")).StartsWith("+")&&(await Words("yibu")).First()=="伊布",
          "Forget: restore built-in choices after removing a learned preference");
        string dir=Path.Combine(folder,"words");
        using(var db=new HabitStore(dir)){
          db.JoinSelections(lang,app,"xiaocui","小崔","zaohua","造化","","");
          db.JoinSelections(lang,app,"xiaocui","小崔","zaohua","造化","","");
        }
        var bytes=File.ReadAllBytes(Path.Combine(dir,HabitStore.FileName));
        Assert(!Encoding.UTF8.GetString(bytes).Contains("造化")&&!Encoding.UTF8.GetString(bytes).Contains("xiaocui")&&
          !Encoding.Unicode.GetString(bytes).Contains("小崔"),"Phrases: no plain words on disk");
        using(var db=new HabitStore(dir)){
          Assert(db.Predict("造化",app).First()=="小崔","Phrases: restart restores suggestions");
          db.Remove(db.All().First(e=>e.Combined));
          Assert(db.All().Count==0&&!db.Predict("造化",app).Contains("小崔"),"Phrases: settings remove learned links");
        }
        store.Clear();
        Assert(store.All().Count==0&&api.calls==0,"Phrases: clear removes all links, no external requests");
      }finally{panel.TestReference(saved);}
    }
  }
}
#endif
