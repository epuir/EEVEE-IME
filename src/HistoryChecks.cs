#if CHECK
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal static partial class Checks {
    const string fileQuery="这些文件他提交了吗什么时候提交的给我时间和相关的记录就好";
    static async Task<int> HistoryFileDemo(){
      byte[] jpeg;
      using(var doc=new SyntheticDocument()){
        doc.Text="林夏 - 单聊（模拟对话）";
        doc.Controls[0].Text="林夏    今天 15:26\r\n\r\n  SummerFest_PrizePop\r\n\r\n  SummerFest_PrizePageL\r\n  SummerFest_PrizePageS\r\n  剩下这几个，L 是长版，S 是短版。\r\n\r\n请输入消息…";
        doc.Show();doc.Refresh();
        jpeg=WindowShot.Render(doc.Handle);
      }
      if(jpeg==null)return 1;
      using(var cloud=new CodexText()){
        var raw=await cloud.Generate(GitFileEvidence.Prompt(true),"应用名（仅作参考）：模拟聊天\n用户指令："+fileQuery,jpeg,CancellationToken.None).ConfigureAwait(false);
        Console.WriteLine(raw);
        var targets=GitFileEvidence.Read(raw,out var seen);
        if(seen!="林夏"||targets==null||targets.Length!=3||
          !new[]{"SummerFest_PrizePop","SummerFest_PrizePageL","SummerFest_PrizePageS"}.All(targets.Contains))return 2;
        var entries=ProjectGit.Parse("\0\u0001"+new string('a',40)+"\0lin.xia\02026-01-02 2026-01-02 15:24:35 +0800\0夏日奖品资源\0\nui/SummerFest_PrizePop.bin\0ui/SummerFest_PrizePageL.bin\0ui/SummerFest_PrizePageS.bin\0","demo/client");
        var proof=HistoryQuery.Select(entries,fileQuery,seen,1,1,targets:targets);
        if(proof.Data==null)return 3;
        var text=await cloud.Generate(HistoryQuery.Instruction+"\n"+GitFileEvidence.Answer,"本地 Git 检索结果（只读）"+proof.Data+"\n用户指令："+fileQuery,null,CancellationToken.None).ConfigureAwait(false);
        Console.WriteLine(text);
        return text.Contains("15:24:35")&&text.Contains("夏日奖品资源")?0:4;
      }
    }
    static async Task<int> HistoryWindowDemo(){
      byte[] jpeg,unclear,single;
      using(var doc=new SyntheticDocument()){
        doc.Text="星河项目讨论组 (5) - 模拟聊天";
        doc.Controls[0].Text="星河项目讨论组 (5)\r\n\r\n林夏      10:10   我改好了兑换提示。\r\n周远      10:12   收到。\r\n\r\n当前正在回复  林夏：我改好了兑换提示。\r\n请输入消息…";
        doc.Show();doc.Refresh();
        jpeg=WindowShot.Render(doc.Handle);
        doc.Controls[0].Text="星河项目讨论组 (5)\r\n\r\n林夏      10:10   我改好了兑换提示。\r\n周远      10:12   收到。\r\n\r\n请输入消息…";
        doc.Refresh();unclear=WindowShot.Render(doc.Handle);
        doc.Text="林夏 - 单聊";doc.Controls[0].Text="林夏    今天 10:10   改完了。\r\n\r\n我    今天 10:12   收到。\r\n\r\n请输入消息…";
        doc.Refresh();single=WindowShot.Render(doc.Handle);
      }
      if(jpeg==null||single==null||unclear==null)return 1;
      File.WriteAllBytes(Path.Combine(where,"synthetic-history.jpg"),jpeg);
      using(var cloud=new CodexText()){
        const string prompt="看一下他最近的git提交记录上图的内容他提交了吗";
        var rawName=await cloud.Generate(HistoryQuery.Identify,"应用名（仅作参考）：模拟聊天\n用户指令："+prompt,jpeg,CancellationToken.None).ConfigureAwait(false);
        var name=GitIdentity.Name(rawName);
        Console.WriteLine("Simulated window target: "+rawName);
        if(name!="林夏")return 2;
        string data="\0\u0001"+new string('a',40)+"\0lin.xia\02026-01-02\0补充兑换提示\0\nassets/Shop.ts\0"+
          "\0\u0001"+new string('b',40)+"\0zhouyuan\02026-01-03\0other-author\0\nOther.ts\0";
        var result=HistoryQuery.Select(ProjectGit.Parse(data,"demo/client"),prompt,name,1,1);
        if(result.Data==null||result.Data.Contains("zhouyuan")||!result.Data.Contains("lin.xia"))return 3;
        var text=await cloud.Generate(HistoryQuery.Instruction+"\n"+HistoryQuery.ComparePicture,"本地 Git 检索结果（只读）"+result.Data+"\n用户指令："+prompt,jpeg,CancellationToken.None).ConfigureAwait(false);
        Console.WriteLine(text);
        if(!text.Contains("lin.xia")||!text.Contains("Shop.ts")||text.Contains("Other.ts"))return 4;
        var second=await cloud.Generate(HistoryQuery.Identify,"应用名（仅作参考）：模拟聊天\n用户指令："+prompt,unclear,CancellationToken.None).ConfigureAwait(false);
        Console.WriteLine("Group without target: "+second);
        if(GitIdentity.Name(second)!=null)return 5;
        var third=await cloud.Generate(HistoryQuery.Identify,"应用名（仅作参考）：模拟聊天\n用户指令："+prompt,single,CancellationToken.None).ConfigureAwait(false);
        Console.WriteLine("Single chat: "+third);
        return GitIdentity.Name(third)=="林夏"?0:6;
      }
    }
    static async Task<int> HistoryDemo(){
      string data="\0\u0001"+new string('a',40)+"\0DemoAuthor\02026-01-02\0补充活动的兑换次数提示\0\nassets/Shop.ts\0"+
        "\0\u0001"+new string('b',40)+"\0OtherAuthor\02026-01-03\0not-selected\0\nOther.ts\0";
      string prompt="查看 DemoAuthor 最近的提交记录，写出作者、日期、提交号、标题和文件名。";
      var result=HistoryQuery.Select(ProjectGit.Parse(data,"demo/client"),prompt,null,1,1);
      if(result.Data==null||result.Data.Contains("OtherAuthor"))return 1;
      using(var cloud=new CodexText()){
        var output=await cloud.Generate(HistoryQuery.Instruction,"本地 Git 检索结果（只读）"+result.Data+"\n用户指令："+prompt,null,CancellationToken.None);
        Console.WriteLine(output);
        return output.Contains("DemoAuthor")&&output.Contains("Shop.ts")&&output.Contains("aaaaaaa")&&!output.Contains("OtherAuthor")?0:2;
      }
    }
    static Window AuthorWindow()=>Application.Current.Windows.OfType<Window>().FirstOrDefault(w=>w.Title=="EEVEE · 选择 Git 作者");
    static void Press(Window w,string button)=>ButtonIn(w,button).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    static async Task CheckPicker(){
      var options=Enumerable.Range(1,9).Select(i=>new GitIdentity.Choice{Author=i==1?"lin.xia":"author"+i,
        Source="demo/client",Date="2026-01-0"+i}).ToArray();
      bool valid=true;
      var choose=WindowShot.PickAuthor("林霞霞",options,()=>valid,CancellationToken.None,binding:"测试项目 · 林霞霞");
      await Task.Delay(100);var dialog=AuthorWindow();dialog.UpdateLayout();
      Assert(!choose.IsCompleted&&!ButtonIn(dialog,"AuthorConfirm").IsEnabled&&
        Native.GetForegroundWindow()!=new System.Windows.Interop.WindowInteropHelper(dialog).Handle,
        "Account choice is never preapproved and never steals focus");
      Press(dialog,"AuthorRow0");dialog.UpdateLayout();
      var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)dialog.ActualWidth,(int)dialog.ActualHeight,96,96,System.Windows.Media.PixelFormats.Pbgra32);
      bitmap.Render(dialog);
      var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();
      encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
      using(var file=File.Create(Path.Combine(where,"synthetic-author.png")))encoder.Save(file);
      Press(dialog,"AuthorNext");dialog.UpdateLayout();
      Assert(!ButtonIn(dialog,"AuthorConfirm").IsEnabled,"Paging clears a pending account choice");
      Press(dialog,"AuthorRow0");Press(dialog,"AuthorConfirm");
      Assert(await choose=="author8","Only the current page selection is returned");
      choose=WindowShot.PickAuthor("?",options,()=>valid,CancellationToken.None);
      await Task.Delay(50);dialog=AuthorWindow();dialog.UpdateLayout();Press(dialog,"AuthorCancel");
      Assert(await choose==null,"Cancelling account selection returns no author");
      choose=WindowShot.PickAuthor("?",options,()=>valid,CancellationToken.None);
      valid=false;
      Assert(await choose==null,"Window or task changes cancel the selection");
    }
    static async Task CheckGitBranches(string root){
      var repo=new ProjectContext(new[]{new ProjectLink{Folder=true,Path=root}});
      async Task<string> Read(string q){
        var result=await repo.History(q,null,CancellationToken.None);
        return result.Data??"";
      }
      var all=await Read("查最近的 Git 提交记录");
      Assert(new[]{"tracking-only","feature-only","current-only","demo-subject","origin/dev/dev","feature/demo"}.All(all.Contains)&&
        !all.Contains("tag-only")&&!all.Contains("origin/HEAD")&&all.Split(new[]{"demo-subject"},StringSplitOptions.None).Length==2,
        "Default reads local branches and tracking refs, deduplicates ancestry, excludes tags and symbolic refs");
      var parsed=(System.Collections.Generic.Dictionary<string,object>)new System.Web.Script.Serialization.JavaScriptSerializer().DeserializeObject(all);
      var entries=((object[])parsed["提交"]).Cast<System.Collections.Generic.Dictionary<string,object>>().ToList();
      var shared=(System.Collections.Generic.Dictionary<string,object>)entries.Single(e=>(string)e["标题"]=="demo-subject")["分支"];
      Assert((int)shared["包含分支数"]==3&&(bool)shared["当前分支包含"],"Shared commit reachable from all three branch tips");
      var remote=await Read("查 origin/dev/dev 分支的提交记录");
      var local=await Read("查 dev/dev 分支的提交记录");
      Assert(remote.Contains("tracking-only")&&!remote.Contains("current-only")&&local.Contains("current-only")&&!local.Contains("tracking-only"),
        "Local branch and its remote-tracking name are separate scopes");
      var active=await Read("只查当前分支的提交记录");
      var others=await Read("查哪些提交还没合入当前分支");
      Assert(active.Contains("current-only")&&!active.Contains("feature-only")&&others.Contains("feature-only")&&
        others.Contains("tracking-only")&&!others.Contains("demo-subject"),"Current-only and not-yet-in-current filters");
      string sha=(string)entries.Single(e=>(string)e["标题"]=="tracking-only")["提交号"];
      var membership=await Read("查提交 "+sha+" 在哪些分支");
      var missing=await Read("查提交 "+sha+" 是否合入 dev/dev 分支");
      var present=await Read("查提交 "+sha+" 是否合入 origin/dev/dev 分支");
      Assert(membership.Contains("origin/dev/dev")&&membership.Contains("\"当前分支包含\":false")&&
        missing.Contains("\"包含此提交\":false")&&present.Contains("\"包含此提交\":true"),
        "Report actual reachability even when the named branch lacks the requested commit");
      Assert((await Read("查 origin/missing 分支最近的提交记录")).Length==0,"Unknown branch cannot trigger a broad query");
      var localOnly=await Read("只查本地分支的 Git 提交记录");
      var remoteOnly=await Read("只查已同步的远端分支最近的提交记录");
      var combined=await Read("查本地所有分支和已同步的远端分支的提交记录");
      Assert(localOnly.Contains("feature-only")&&!localOnly.Contains("tracking-only")&&remoteOnly.Contains("tracking-only")&&
        !remoteOnly.Contains("feature-only")&&combined.Contains("tracking-only")&&combined.Contains("feature-only"),
        "Local, remote and combined natural-language scopes respect branch type");
      Assert((await Read("查 "+sha+" 在哪些分支")).Contains("tracking-only")&&
        (await Read("查 RemoteTester 提交到了哪个分支")).Contains("origin/dev/dev"),
        "Hash-only branch lookup and author branch question");
      var request=GitBranches.Parse("查他在 dev/dev 分支最近的提交记录，上图的内容他提交了吗",new[]{"dev/dev"});
      Assert(!request.Verify&&request.Named.SetEquals(new[]{"dev/dev"}),"Screenshot comparison keeps the selected branch");
      var labeled=await Read("查 RemoteTester 最近的提交记录，附上命中分支名");
      Assert(labeled.Contains("远端跟踪 origin/dev/dev")&&!labeled.Contains("demo-subject")&&
        (await Read("查提交 "+sha+" 是否已经在当前分支")).Contains("\"当前分支包含\":false"),
        "A request to label branches is not a title filter and explicit containment checks can report absence");
      var scoped=await Read("查 RemoteTester 在 origin/dev/dev 分支上的提交");
      Assert(scoped.Contains("tracking-only")&&!scoped.Contains("demo-subject"),"Author filtering preserves an explicitly selected branch");
    }
    static void CheckFileEvidence(){
      const string sample="{\"author\":\"DemoAuthor\",\"files\":[\"Demo_Pop\",\"Demo_TopL\",\"Demo_TopS\"]}";
      var targets=GitFileEvidence.Read(sample,out var person);
      Assert(HistoryQuery.Requested(fileQuery)&&HistoryQuery.CompareImage(fileQuery)&&GitFileEvidence.Requested("截图里的这三个文件分别是何时提交的")&&
        targets.Length==3&&person=="DemoAuthor","Recognize multi-file references and preserve distinct L/S identifiers");
      Assert(new[]{"","{}","bad response","{\"files\":[]}",sample.Replace("Demo_Pop","../unwanted"),sample.Replace("Demo_Pop","--all"),
        sample.Replace("Demo_Pop","api_key.txt")}.All(text=>GitFileEvidence.Read(text,out _)==null),
        "A malformed or unsafe extraction never enables a broader lookup");
      string Item(char c,string author,string title,string files)=>"\0\u0001"+new string(c,40)+"\0"+author+"\02026-01-02 2026-01-02 14:15:16 +0800\0"+title+"\0\n"+files+"\0";
      var many=string.Join("\0",Enumerable.Range(0,430).Select(i=>"assets/unrelated"+i+".ts"));
      var grouped=ProjectGit.Parse(Item('a',"DemoAuthor","group A",many+"\0Demo_Pop.bin\0Demo_TopL.bin\0Demo_TopS.bin.meta")+
        Item('b',"DemoAuthor","group B","Demo_TopS.bin")+Item('c',"DemoAuthor","unrelated","other.bin")+
        Item('d',"OtherUser","wrong person","Demo_TopS.bin"),"demo/client",targets);
      var split=Enumerable.Repeat(grouped[2],300).Concat(grouped).ToList();
      int batches=0;
      var found=HistoryQuery.Select(split,fileQuery,person,1,1,selected=>{batches++;return selected;},targets:targets);
      Assert(batches==2&&found.Data!=null&&new[]{"Demo_Pop.bin","Demo_TopL.bin","Demo_TopS.bin","group A","group B","14:15:16 +0800"}.All(found.Data.Contains)&&
        !new[]{"wrong person","unrelated",".meta"}.Any(found.Data.Contains),
        "Batched lookup finds different commits past 300 and prioritizes requested files beyond the normal filename cap");
      const string followup="帮我核实一下截图中这几个文件他到底交齐了吗，告诉我每次提交时间和 SHA 就行";
      Assert(new[]{followup,"这些文件他何时提交的","告诉我上图文件的提交时间","核对截图里的文件是否已经提交"}.All(HistoryQuery.Requested)&&
        !new[]{"别查他何时提交的","告诉我如何提交文件","请回复他何时提交","帮我提交这些文件"}.Any(HistoryQuery.Requested),
        "Complex file questions enter the Git route before selection, unlike opt-outs and drafting");
      var natural=HistoryQuery.Select(grouped,followup,person,1,1,targets:targets);
      Assert(natural.Data!=null&&natural.Data.Contains("Demo_TopS.bin")&&
        HistoryQuery.Select(grouped,"查他提交的这些文件，标题包含特定内容",person,1,1,targets:targets).Data==null,
        "Free-form output preferences are not search terms, explicit title filters still apply");
      var partial=HistoryQuery.Select(grouped.Where(e=>e!=grouped[1]).ToList(),fileQuery,person,1,1,targets:targets);
      Assert(partial.Data.Contains("\"本次未匹配\":[\"Demo_TopS\"]")&&!partial.Data.Contains("OtherUser")&&!partial.Data.Contains("Demo_TopS.bin"),
        "Sidecars, similar names and a different author's commits cannot fill a missing file");
      Assert(HistoryQuery.Select(grouped,fileQuery,person,1,1).Data==null&&
        HistoryQuery.Select(grouped,"查他 2045-01-01 在截图里的文件提交了什么",person,1,1,targets:targets).Data==null&&
        HistoryQuery.Select(grouped,fileQuery,person,1,1,targets:new[]{"MissingFile"}).Data==null,
        "Missing evidence and date constraints never fall back to unrelated history");
    }
    static async Task CheckHistory(ModelService client){
      CheckFileEvidence();
      Assert(new[]{"看看他最近提交了什么","查一下林夏昨天的 Git 提交记录","最近 5 条提交","查 Git log","谁提交了Shop.ts","查提交 abcdef7"}.All(HistoryQuery.Requested),
        "Only typed history requests route to Git");
      Assert(!new[]{"生成一条 Git 提交记录","帮我提交代码","帮我写提交说明","不要查看提交记录","如何提交代码","提交表单出错","请回复他最近提交了什么","比较两边的配表","我今天提交了代码","分析 Git 提交规范","不要查 abcdef7 在哪些分支","开发分支 abcdef7"}.Any(HistoryQuery.Requested),
        "Drafting, general questions, statements and opt-outs cannot request history");
      string raw="\0\u0001"+new string('a',40)+"\0林夏\02026-01-02\0补充活动兑换\0\nassets/Shop.ts\0.env\0secrets.json\0private/.hidden/key.cs\0"+
        "\0\u0001"+new string('b',40)+"\0北辰\02026-01-03\0不相关的记录\0\nOther.ts\0"+
        "\0\u0001"+new string('c',40)+"\0a@example.invalid\02026-01-04\0api_key=hidden\0\naccounts/password.json\0";
      var entries=ProjectGit.Parse(raw,"demo/client");
      Assert(entries.Count==3&&entries[0].Names.SequenceEqual(new[]{"Shop.ts"})&&entries[2].Title==""&&entries[2].Author==""&&entries[2].Names.Length==0,
        "Git parser excludes emails, sensitive metadata, hidden paths and directory names");
      var timed=new System.Collections.Generic.List<ProjectGit.Entry>{
        new ProjectGit.Entry{Id=new string('a',40),Source="demo/client",Date="2026-01-01",Authored=100,Author="Anna",Names=new string[0],Title="oldest"},
        new ProjectGit.Entry{Id=new string('b',40),Source="demo/config",Date="2026-01-01",Authored=200,Author="Bob",Names=new string[0],Title="newest"}};
      var latest=HistoryQuery.Select(timed,"查最近 1 条提交记录",null,2,2).Data;
      Assert(latest.Contains("newest")&&!latest.Contains("oldest")&&!latest.Contains("Authored"),"Same-day history across repositories uses precise times only for local sorting");
      string Pick(string q)=>HistoryQuery.Select(entries,q,null,1,1).Data??"";
      foreach(var q in new[]{"查看林夏的提交记录","查提交 aaaaaaa","查看 2026-01-02 的提交记录","查 Shop.ts 的提交记录"}){
        var r=Pick(q);Assert(r.Contains("补充活动兑换")&&!r.Contains("北辰")&&!r.Contains("api_key")&&!r.Contains("assets/"),
          "Filter Git metadata for "+q);
      }
      Assert(Pick("查不存在的名字提交了什么")==""&&Pick("看看他提交了什么")==""&&Pick("查 2026-01-07 的提交记录")=="",
        "Never substitute an unrelated history for a missing person or date");
      const string who="查一下他的提交记录";
      var aliases=ProjectGit.Parse(raw.Replace("林夏","lin.xia"),"demo/client");
      var target=HistoryQuery.Select(aliases,who,"林夏（开发组）",1,1);
      Assert(target.Data!=null&&target.Data.Contains("lin.xia")&&target.Data.Contains(GitIdentity.Spelling)&&!target.Data.Contains("北辰"),
        "Complete spoken name selects only a unique whole pinyin account");
      var other=aliases.First(e=>e.Author=="北辰");
      var past=Enumerable.Repeat(other,1650).Concat(aliases.Where(e=>e.Author=="lin.xia")).ToList();
      int requested=0;
      var older=HistoryQuery.Select(past,"看一下他最近的git提交记录","林夏",1,1,selected=>{
        requested=selected.Count;
        return selected;
      });
      Assert(requested==1&&older.Data.Contains("Shop.ts")&&!older.Data.Contains("Other.ts"),
        "Resolve screenshot author before applying the limit, including after 1650 other commits");
      var typed=HistoryQuery.Select(past,"看一下林夏最近的git提交记录",null,1,1);
      Assert(typed.Data==older.Data,"Typed full Chinese name and screenshot can select the same older pinyin account");
      var byDate=HistoryQuery.Select(past,"查 2026-01-02 的提交记录",null,1,1);
      Assert(byDate.Data.Contains("lin.xia")&&!byDate.Data.Contains("Other.ts"),
        "Query a historical date before loading commit titles");
      var byFiles=HistoryQuery.Select(past,"查 Shop.ts 的提交记录",null,1,1,selected=>{
        requested=selected.Count;return selected;
      });
      Assert(requested==300&&byFiles.Data==null&&byFiles.Note.Contains("300"),
        "Keyword search bounds detail reads and describes truncation");
      const string visualQuery="看一下他最近的git提交记录上图的内容他提交了吗";
      var visualResult=HistoryQuery.Select(past,visualQuery,"林夏",1,1);
      Assert(HistoryQuery.CompareImage(visualQuery)&&visualResult.Data==older.Data&&HistoryQuery.Requested("上图的内容他提交了吗"),
        "Screenshot comparison does not require the word screenshot in a Git title");
      Assert(!HistoryQuery.CompareImage("谁提交了截图.png")&&HistoryQuery.Select(aliases,"查他最近的提交，对照截图里 Shop.ts 的内容","林夏",1,1).Data!=null,
        "Keep real file names when comparing screenshot evidence");
      var missing=HistoryQuery.Select(aliases,who,"海星",1,1);
      Assert(missing.Data==null&&missing.Note.Contains("海星")&&GitIdentity.Name("?")==null&&GitIdentity.Name("林夏\n北辰")==null,
        "Separate no visible identity from no author in the current log");
      var same=ProjectGit.Parse(raw.Replace("林夏","lin.xia").Replace("北辰","linxia"),"demo/client");
      Assert(HistoryQuery.Select(same,who,"林夏",1,1).Note==GitIdentity.Ambiguous&&HistoryQuery.Select(same,who,"lx",1,1).Data==null,
        "No Git data on ambiguous transliteration or initials");
      Assert(HistoryQuery.Select(same,who,"lin.xia",1,1).Data.Contains("Shop.ts"),
        "An exact visible Git account takes precedence over spelling");
      var spellingError=HistoryQuery.Select(aliases,who,"林霞霞",1,1);
      Assert(spellingError.Data==null&&spellingError.Choices[0].Author=="lin.xia",
        "Name recognition typo ranks possible author locally without sharing history");
      var typedError=HistoryQuery.Select(aliases,"查 lni.xia 最近的提交记录",null,1,1);
      Assert(typedError.Data==null&&typedError.Choices[0].Author=="lin.xia"&&
        HistoryQuery.Select(aliases,typedError.RetryQuery,"lin.xia",1,1).Data.Contains("Shop.ts"),
        "A transposed name can be corrected before querying the selected account");
      var abbreviation=HistoryQuery.Select(aliases,"查看 lx 的提交记录",null,1,1);
      Assert(abbreviation.Data==null&&abbreviation.Choices[0].Author=="lin.xia",
        "Pinyin initials propose an account locally only");
      var similarFile=HistoryQuery.Select(aliases,"查他提交的 Shpo.ts 文件","林夏",1,1);
      Assert(similarFile.Approximate&&similarFile.Data.Contains("Shop.ts")&&!similarFile.Data.Contains("Other.ts")&&
        !HistoryQuery.Select(aliases,"查他提交的 Shop.ts 文件","林夏",1,1).Approximate,
        "Fuzzy file matching is labeled and never widens the author scope or replaces exact hits");
      Assert(GitSimilarity.Keyword("活动八期","活动八其")>0&&GitSimilarity.Keyword("活动820","活动821")==0&&
        GitSimilarity.Keyword("Shop.ts","Other.ts")==0,"Never fuzzy-match identifiers or unrelated filenames");
      await CheckPicker();
      await CheckTaskReadDialog();
      var git=ProjectGit.Executable();if(git==null)return;
      var root=Directory.CreateDirectory(Path.Combine(folder,"history-demo")).FullName;
      void Run(string args){
        var options=new ProcessStartInfo(git,"-c core.hooksPath=NUL -c commit.gpgsign=false -c user.name=DemoAuthor -c user.email=example@example.invalid "+args){
          WorkingDirectory=root,UseShellExecute=false,CreateNoWindow=true};
        foreach(string key in options.EnvironmentVariables.Keys.Cast<string>().Where(k=>k.StartsWith("GIT_",StringComparison.OrdinalIgnoreCase)).ToArray())options.EnvironmentVariables.Remove(key);
        options.EnvironmentVariables["GIT_CONFIG_GLOBAL"]="NUL";options.EnvironmentVariables["GIT_CONFIG_NOSYSTEM"]="1";
        using(var p=Process.Start(options)){if(!p.WaitForExit(8000)||p.ExitCode!=0)throw new Exception("Synthetic Git fixture failed");}
      }
      Run("init -q");
      File.WriteAllText(Path.Combine(root,"Shop.ts"),"// file-content-must-not-be-sent");
      Run("add -- Shop.ts");Run("commit -q -m demo-subject -m body-must-not-be-sent");
      // Simulate a divergent tracking branch, a local branch and a tag in the
      // disposable test repo. There is no configured server and no fetch.
      Run("branch -M dev/dev");
      Run("switch -q --detach");
      Run("-c user.name=RemoteTester commit -q --allow-empty -m tracking-only");
      Run("update-ref refs/remotes/origin/dev/dev HEAD");
      Run("symbolic-ref refs/remotes/origin/HEAD refs/remotes/origin/dev/dev");
      Run("-c user.name=TagTester commit -q --allow-empty -m tag-only");
      Run("tag synthetic-tag");
      Run("switch -q -c feature/demo dev/dev");
      Run("-c user.name=FeatureTester commit -q --allow-empty -m feature-only");
      Run("switch -q dev/dev");
      Run("-c user.name=CurrentTester commit -q --allow-empty -m current-only");
      await CheckGitBranches(root);
      var old=panel.taskBook;var mock=client.TestCodex;var toggle=panel.Get<CheckBox>("ModelWritingShot");
      var initial=toggle.IsChecked;
      using(var book=new TaskBook(Path.Combine(folder,"history-book"),null)){
        try{
          panel.taskBook=book;book.Enable(true);book.Create("新商店");
          var id=book.Snapshot().Active;
          Assert(LinkSample(book,id,new[]{root},true),"Synthetic repository explicitly bound");
          int calls=0,captures=0;
          byte[] frameBytes=new byte[]{2,3,4};
          client.TestCodex=(sys,input,frame,ct,progress)=>{
            calls++;
            var agent=client.TestAgent;
            Assert(agent!=null&&sys.Contains(ProjectContext.Agent.Instructions)&&!input.Contains("demo-subject"),
              "Bound command provides tools and does not preselect Git records");
            if(frame!=null)Assert(frame==frameBytes&&input.Contains(fileQuery),"One screenshot and the original multi-part request reach the tool-enabled turn");
            string text=Invoke(agent,"git_log","author","DemoAuthor","file","Shop");
            Assert(new[]{"DemoAuthor","demo-subject","Shop.ts","命中分支","当前分支包含","本地 dev/dev","远端跟踪 origin/dev/dev"}.All(text.Contains)&&
              !new[]{"file-content-must-not-be-sent","body-must-not-be-sent","example.invalid",root,".git/","tracking-only"}.Any(text.Contains),
              "Agent history returns filtered metadata, branch membership and no unrequested patches");
            var record=Invoke(agent,"git_commit","commit","c1","branch","origin/dev/dev");
            Assert(record.Contains("\"branchContains\":true")&&record.Contains("committed"),"Independent branch membership and timestamp check");
            return Task.FromResult("已核对");
          };
          var response=await panel.TestWrite("帮我查 DemoAuthor 最近的 Git 提交记录");
          Assert(response=="+\t已核对"&&calls==1,"Single planning turn for Git inspection");
          var facts=book.Dialogues.Read(book.ProjectsForCommand("code.exe").Single(),"","","查一下刚才的改动");
          Assert(facts.Contains("Shop.ts")&&facts.Contains("已核对")&&!facts.Contains("demo-subject")&&
            !facts.Contains(root)&&!facts.Contains("file-content-must-not-be-sent"),"dialogue reuses Git pointers without copying raw tool responses");
          toggle.IsChecked=true;toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
          var compared=await panel.TestWrite(fileQuery,WindowShot.ForTest("dingtalk.exe",()=>true,()=>{captures++;return frameBytes;}));
          Assert(compared.Contains("已核对")&&calls==2&&captures==1,"File inspection uses a single captured frame");
          book.Select(null);
          await panel.TestWrite("查最近的 Git 提交记录");
          Assert(calls==3,"Project Git history is still available after unpinning");
          book.EnableProjectAccess(false);
          await panel.TestWrite("查最近的 Git 提交记录");
          Assert(calls==3,"Library pause blocks repository requests");
        }finally{
          toggle.IsChecked=initial;toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
          panel.taskBook=old;client.TestCodex=mock;
        }
      }
    }
  }
}
#endif
