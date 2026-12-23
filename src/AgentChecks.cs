#if CHECK
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace EeveeIme {
  internal static partial class Checks {
    static string Invoke(ProjectContext.Agent agent,string tool,params string[] fields){
      var args=new Dictionary<string,object>();
      for(int i=0;i<fields.Length;i+=2)args[fields[i]]=fields[i+1];
      var result=agent.Call(tool,args,CancellationToken.None);
      if(!result.Ok)throw new Exception("Tool failed "+tool+" "+result.Text);
      return result.Text;
    }
    static ProjectContext.Agent DemoAgent(bool media=false,Action<string,string> roots=null,bool secondAuthor=false){
      var folder=Path.Combine(Checks.folder,Guid.NewGuid().ToString("N"));
      string root=Directory.CreateDirectory(Path.Combine(folder,"example","client")).FullName;
      string cfg=Directory.CreateDirectory(Path.Combine(folder,"example","config")).FullName;
      void Git(string args){
        var info=new ProcessStartInfo(ProjectGit.Executable(),"-c user.name=ExampleTester -c user.email=demo@example.invalid -c core.hooksPath=NUL -c commit.gpgsign=false "+args){
          WorkingDirectory=root,UseShellExecute=false,CreateNoWindow=true};
        foreach(string key in info.EnvironmentVariables.Keys.Cast<string>().Where(k=>k.StartsWith("GIT_",StringComparison.OrdinalIgnoreCase)).ToArray())info.EnvironmentVariables.Remove(key);
        info.EnvironmentVariables["GIT_CONFIG_GLOBAL"]="NUL";info.EnvironmentVariables["GIT_CONFIG_NOSYSTEM"]="1";
        using(var p=Process.Start(info))if(!p.WaitForExit(8000)||p.ExitCode!=0)throw new Exception("Cannot create demo history");
      }
      string src=Path.Combine(root,"BadgeShop.ts");
      void Save(int n)=>File.WriteAllText(src,"// 紫藤徽章\nexport const weeklyLimit = "+n+";\n// password = OMIT-ME\n");
      Git("init -q");
      Save(11);Git("add BadgeShop.ts");Git("commit -q -m initial");
      Save(17);Git("commit -qam update");
      if(secondAuthor){
        File.WriteAllText(Path.Combine(root,"Island.ts"),"export const trees = 41;");
        Git("add Island.ts");Git("-c user.name=SecondTester -c user.email=two@example.invalid commit -qm orchard");
      }
      if(media){
        foreach(var label in new[]{"Promo_Pop","Promo_PageL","Promo_PageS"}){
          foreach(var suffix in new[]{".bin",".bin.meta","_70pc.dbbin","_70pc.dbbin.meta","_100pc.dbbin","_100pc.dbbin.meta"})
            File.WriteAllText(Path.Combine(root,label+suffix),"test");
        }
        Git("add -- .");Git("commit -qm spring-banners");
      }
      File.WriteAllText(Path.Combine(root,"Test_Sprite.bin"),"not-text-evidence");
      Save(23);SampleTable(Path.Combine(Directory.CreateDirectory(Path.Combine(cfg,"tables")).FullName,"BadgePrices.xlsx"),"29");
      roots?.Invoke(root,cfg);
      return new ProjectContext.Agent(new ProjectContext(new[]{new ProjectLink{Path=root,Folder=true},new ProjectLink{Path=cfg,Folder=true}}));
    }
    static async Task<int> AgentImageDemo(){
      var agent=DemoAgent(true);
      byte[] image;
      using(var doc=new SyntheticDocument()){
        doc.Text="ExampleTester - 单聊（模拟聊天）";
        doc.Controls[0].Text="ExampleTester    15:26\r\n\r\nPromo_Pop\r\n\r\nPromo_PageL\r\nPromo_PageS\r\n上面这几个，L 是长版，S 是短版。\r\n\r\n请输入消息…";
        doc.Show();doc.Refresh();image=WindowShot.Render(doc.Handle);
      }
      if(image==null)return 1;
      using(var worker=new CodexText()){
        var timer=Stopwatch.StartNew();
        try{
          string response=await worker.Generate(ProjectContext.Agent.Instructions,"用户指令："+fileQuery,image,CancellationToken.None,agent:agent).ConfigureAwait(false);
          Console.WriteLine(response);
          return response.Contains("spring-banners")&&agent.Trace.Contains("git_log")?0:4;
        }catch(Exception e){Console.WriteLine(e.Message);return 3;}
        finally{Console.WriteLine(timer.ElapsedMilliseconds+" ms "+string.Join(" ",agent.Trace));}
      }
    }
    static async Task AgentChecks(){
      CheckCocosAssets();
      string numericPrefix="123456789012";
      Assert(DialogueBook.IsSensitive(numericPrefix)&&
        ProjectContext.Agent.ShortCommit(numericPrefix+new string('a',28))=="1234567890"&&
        ProjectContext.Agent.ShortCommit("abc12345abcdef")=="abc12345abcd",
        "Numeric Git prefixes stay usable for follow-up without relaxing text privacy");
      var agent=DemoAgent();
      bool Denied(string operation,params string[] args){
        var dict=new Dictionary<string,object>();
        for(int i=0;i<args.Length;i+=2)dict[args[i]]=args[i+1];
        return !agent.Call(operation,dict,CancellationToken.None).Ok;
      }
      Assert(Denied("read_file","file","../unbound.md")&&Denied("powershell")&&
        Denied("git_diff","commit","HEAD","file","BadgeShop.ts")&&Denied("git_log","sha","--all")&&
        Denied("find_files","source","..","name","x"),"Tools reject unissued file and commit handles, raw commands, unknown sources and revision expressions");
      var asset=Invoke(agent,"find_files","name","Test_Sprite");
      Assert(asset.Contains("Test_Sprite.bin")&&asset.Contains("\"file\":null")&&!asset.Contains("not-text-evidence"),
        "Binary project assets expose names for verification but never issue a read handle");
      var f=Invoke(agent,"find_files","name","BadgeShop");
      var raw=Invoke(agent,"read_file","file","f1","text","weeklyLimit");
      var sheet=Invoke(agent,"search_text","text","紫藤徽章","name",".xlsx");
      Assert(sheet.Contains("tables/BadgePrices.xlsx")&&!sheet.Contains(folder)&&!sheet.Contains(Environment.UserName+"\\"),
        "Combined: actual relative sheet location without local user path");
      Assert(f.Contains("BadgeShop.ts")&&raw.Contains("23")&&!raw.Contains("OMIT-ME")&&!raw.Contains(folder)&&
        sheet.Contains("B2 29")&&!sheet.Contains("隐藏内容"),"Search and cross-read code and workbook without hidden rows or private lines");
      var hits=Invoke(agent,"git_log","file","BadgeShop","author","ExampleTester","branch","HEAD");
      Assert(hits.Contains("c1")&&hits.Contains("ExampleTester")&&hits.Contains("update")&&!hits.Contains("example.invalid")&&
        !hits.Contains("weeklyLimit"),"Local branch search returns metadata and opaque commit handles");
      Assert(Denied("git_diff","commit","c1","file","../BadgeShop.ts")&&Denied("git_diff","commit","c1","file","other.ts"),
        "Diff tool only permits changed filenames already listed in this command");
      var diff=Invoke(agent,"git_diff","commit","c1","file","BadgeShop.ts");
      Assert(diff.Contains("11;")&&diff.Contains("17;")&&!diff.Contains("23;")&&!diff.Contains("OMIT-ME"),
        "Read real patch separately from the current file and remove sensitive lines");
      Assert(Invoke(agent,"git_log","file","missing.ts").Contains("\"matches\":[]"),"No fallback to unrelated commits after a missed tool query");
      var json=new JavaScriptSerializer();
      foreach(bool stale in new[]{false,true}){
        int responses=0;
        bool current=true,cancelled=false,registered=false,interrupted=false;
        using(var worker=new CodexText()){
          worker.TestTransport=(wire,notify)=>{
            var row=json.Deserialize<Dictionary<string,object>>(wire);
            if(!row.ContainsKey("method")){
              responses++;
              if(!wire.Contains("BadgeShop.ts"))throw new Exception("missing tool evidence");
              notify(json.Serialize(new{method="item/completed",@params=new{threadId="agent",turnId="answer",
                item=new{type="agentMessage",phase="final_answer",text="已核对"}}}));
              notify(json.Serialize(new{method="turn/completed",@params=new{threadId="agent",turn=new{id="answer",status="completed"}}}));
              return;
            }
            if((string)row["method"]=="initialized")return;
            object id=row["id"];
            Action<object> reply=result=>notify(json.Serialize(new{id,result}));
            switch((string)row["method"]){
              case "initialize":reply(new{});break;
              case "account/read":reply(new{account=new{type="chatgpt"}});break;
              case "thread/start":
                registered=wire.Contains("cocos_assets")&&wire.Contains("spine_animations")&&wire.Contains("git_diff")&&wire.Contains("read_file")&&!wire.Contains("BadgeShop.ts");
                reply(new{thread=new{id="agent",ephemeral=true},model=CodexText.Model,modelProvider="openai",
                  isolatedDynamicTools=true,sandbox=new{type="readOnly"},approvalPolicy="never"});break;
              case "turn/start":
                reply(new{turn=new{id="answer"}});
                current=!stale;
                notify(json.Serialize(new{method="item/tool/call",id="tool-1",@params=new{threadId="agent",turnId="answer",
                  callId="call-1",tool="find_files",arguments=new{name="BadgeShop"}}}));
                break;
              case "turn/interrupt":interrupted=true;reply(new{});break;
              case "thread/unsubscribe":reply(new{status="unsubscribed"});break;
              default:throw new Exception("Unexpected agent transport");
            }
          };
          try{await worker.Generate(ProjectContext.Agent.Instructions,"本地模拟查证",null,CancellationToken.None,canSend:()=>current,agent:agent);}
          catch(InvalidOperationException e){cancelled=e.Message==CodexText.Changed;}
          Assert(registered&&(stale?cancelled&&interrupted&&responses==0:!cancelled&&responses==1),
            stale?"Stale command stops before returning data to Codex":"Dynamic request round trip uses the current tool-enabled thread only");
        }
      }
    }
    static async Task<int> AgentDemo(){
      var agent=DemoAgent();
      var direct=DemoAgent();
      var log=direct.Call("git_log",new Dictionary<string,object>{{"file","BadgeShop.ts"}},CancellationToken.None);
      Console.WriteLine(log.Text.Substring(0,Math.Min(220,log.Text.Length)));
      var diff=direct.Call("git_diff",new Dictionary<string,object>{{"commit","c1"},{"file","BadgeShop.ts"}},CancellationToken.None);
      Console.WriteLine(diff.Text);
      using(var worker=new CodexText()){
        var timer=Stopwatch.StartNew();
        try{
          string response=await worker.Generate(ProjectContext.Agent.Instructions,
            "用户指令：紫藤徽章的每周限购是不是对不上？核实当前客户端和配表里的值，再看最近那次提交到底从几改成了几，给我依据。",
            null,CancellationToken.None,agent:agent).ConfigureAwait(false);
          Console.WriteLine(response);
          return new[]{"11","17","23","29"}.All(response.Contains)&&agent.Trace.Contains("git_diff")?0:4;
        }catch(Exception e){Console.WriteLine(e.Message);return 3;}
        finally{Console.WriteLine(timer.ElapsedMilliseconds+" ms "+string.Join(" ",agent.Trace));}
      }
    }
  }
}
#endif
