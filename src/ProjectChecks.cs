#if CHECK
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
namespace EeveeIme {
  internal static partial class Checks {
    static void Member(ZipArchive zip,string name,string content){
      using(var w=new StreamWriter(zip.CreateEntry(name).Open(),new UTF8Encoding(false)))w.Write(content);
    }
    static void SampleTable(string path,string count){
      using(var stream=File.Create(path))
      using(var zip=new ZipArchive(stream,ZipArchiveMode.Create)){
        Member(zip,"xl/workbook.xml","<workbook xmlns:r='urn:id'><sheets><sheet name='活动商店' r:id='t1'/><sheet name='内部表' r:id='t2' state='hidden'/></sheets></workbook>");
        Member(zip,"xl/_rels/workbook.xml.rels","<Relationships><Relationship Id='t1' Target='worksheets/sheet1.xml'/><Relationship Id='t2' Target='worksheets/sheet2.xml'/></Relationships>");
        Member(zip,"xl/sharedStrings.xml","<sst><si><t>紫藤徽章</t></si></sst>");
        Member(zip,"xl/worksheets/sheet1.xml","<worksheet><sheetData><row><c r='A1' t='inlineStr'><is><t>兑换道具</t></is></c><c r='B1' t='inlineStr'><is><t>每周限购次数</t></is></c></row><row><c r='A2' t='s'><v>0</v></c><c r='B2'><v>"+count+"</v></c></row><row hidden='1'><c t='inlineStr'><is><t>不可见行</t></is></c></row></sheetData></worksheet>");
        Member(zip,"xl/worksheets/sheet2.xml","<worksheet><sheetData><row><c t='inlineStr'><is><t>隐藏内容</t></is></c></row></sheetData></worksheet>");
      }
    }
    const string Comparison="对比 north 和 south 的紫藤徽章，活动 ID 731。代码和表格里的限购次数分别是多少？只写结论和依据。";
    static TaskHint ComparisonTask(){
      var roots=new System.Collections.Generic.List<ProjectLink>();
      foreach(string side in new[]{"north","south"}){
        var dir=Path.Combine(folder,"compare",side);
        string code=Directory.CreateDirectory(Path.Combine(dir,"client")).FullName;
        string data=Directory.CreateDirectory(Path.Combine(dir,"config")).FullName;
        string limit=side=="north"?"17":"23";
        File.WriteAllText(Path.Combine(code,"EventStore.ts"),"// 紫藤徽章 活动 731\nexport const weeklyLimit = "+limit+";");
        SampleTable(Path.Combine(data,"event_store.xlsx"),side=="north"?"17":"29");
        roots.Add(new ProjectLink{Path=code,Folder=true});
        roots.Add(new ProjectLink{Path=data,Folder=true});
      }
      return new TaskHint("商店检查","",()=>true,new ProjectContext(roots));
    }
    static async Task<int> RealProjectTest(){
      string sample=Path.Combine(folder,"fabricated");
      Directory.CreateDirectory(sample);
      string table=Path.Combine(sample,"活动商店.xlsx");
      SampleTable(table,"17");
      using(var cloud=new CodexText())
      using(var book=new TaskBook(folder,ModelProfile.Preset(4),(a,b,c)=>cloud.Generate(a,b,null,c))){
        book.Enable(true);book.UseCodex(true);
        book.Record("codex.exe","想确认一下新活动商店道具的限购规则");
        book.Record("dingtalk.exe","麻烦问下策划新活动商店的兑换表更新好了吗");
        await book.Update(true);
        var id=book.Snapshot().Active;
        if(id==null||!LinkSample(book,id,new[]{table},false)){Console.WriteLine(book.Status);return 1;}
        var hint=book.TypingHint("excel.exe","");
        Console.WriteLine("Codex task "+hint.Title+" "+hint.Summary);
        string prompt="根据项目表格，紫藤徽章每周限购多少次？只输出数字。",rules=Writing.AnalysisInstruction;
        var extra=await hint.Reference(prompt,null,null,true,CancellationToken.None);
        if(extra.Length==0)return 2;
        hint.Attach(ref rules,ref prompt,extra);
        string answer=await cloud.Generate(rules,prompt,null,CancellationToken.None,canSend:hint.Current);
        Console.WriteLine("Excel answer "+answer);
        if(answer.Trim()!="17")return 3;
        var compare=ComparisonTask();
        string reason=Writing.AnalysisInstruction,request="应用名（仅作参考）：钉钉\n用户指令："+Comparison;
        compare.Attach(ref reason,ref request,await compare.Reference(Comparison,null,null,true,CancellationToken.None));
        var output=Writing.Format(await cloud.Generate(reason,request,null,CancellationToken.None),Comparison);
        Console.WriteLine("Synthetic comparison "+output);
        return new[]{"north","south","17","23","29","EventStore.ts","event_store.xlsx"}.All(output.Contains)?0:4;
      }
    }
    static async Task CheckProjects(ModelService client){
      await CheckHistory(client);
      Assert(Writing.Analyze(Comparison)&&Writing.Analyze("帮我对比消息通知模块的两个版本")&&
        !Writing.Analyze("帮我回复他，差异有哪些？")&&!Writing.Analyze("帮我写一条消息让策划检查配置"),
        "Answer comparisons directly while honoring explicit chat drafts");
      var compare=ComparisonTask();
      string evidence=await compare.Reference(Comparison,null,null,true,CancellationToken.None);
      Assert(new[]{"north/client","north/config","south/client","south/config","weeklyLimit = 23","B2 29","weeklyLimit = 17","B2 17"}.All(evidence.Contains)
        &&!evidence.Contains("不可见行")&&!evidence.Contains("隐藏内容")&&compare.Files.Report.Contains("4 / 4"),
        "Cross-repository search distinguishes same file names, retrieves all sources and only visible cells");
      Assert(Writing.Format("一、代码\n二、配表",Comparison)=="一、代码\n二、配表","Keep numbered findings in analysis previews");
      string taskDir=Path.Combine(folder,"demo-tasks"),root=Path.Combine(folder,"demo-work"),nested=Path.Combine(root,"assets");
      Directory.CreateDirectory(nested);
      string file=Path.Combine(nested,"商城.ts"),word=Path.Combine(root,"策划.docx"),table=Path.Combine(folder,"商店配置.xlsx");
      File.WriteAllText(file,"// 奖励表显示限购次数\nexport const badgeLimit = 17;\nconst api_key = 'doNotInclude';");
      File.WriteAllText(Path.Combine(root,"secrets.json"),"excluded-credential");
      File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(root,"node_modules")).FullName,"temp.ts"),"dependency-noise");
      File.WriteAllText(Path.Combine(folder,"unbound.md"),"outside-the-project");
      using(var stream=File.Create(word))using(var zip=new ZipArchive(stream,ZipArchiveMode.Create))
        Member(zip,"word/document.xml","<w:document xmlns:w='urn:word'><w:p><w:r><w:t>周一重置</w:t></w:r><w:r><w:t>兑换次数</w:t></w:r></w:p></w:document>");
      SampleTable(table,"17");
      var old=panel.taskBook;
      string data="",sent=null,rules=null,answer="0|活动商店|核对活动商店的奖励表与刷新规则。";
      int cloud=0;
      using(var book=new TaskBook(taskDir,ModelProfile.Preset(4),
        (a,b,c)=>{data=b;cloud++;return Task.FromResult(answer);})){
        panel.taskBook=book;
        client.TestCodex=(sys,text,frame,ct,progress)=>{sent=text;rules=sys;return Task.FromResult("奖励表");};
        try{
          book.Enable(true);
          book.Record("code.exe","切换整理方式前的数据");
          book.UseCodex(true);
          book.Record("excel.exe","整理活动商店的奖励表");
          await book.Update(true);
          string id=book.Snapshot().Active;
          Assert(cloud==1&&!data.Contains("切换整理")&&data.Contains("活动商店")&&id!=null,
            "Codex summary consumes only eligible post-opt-in text");
          string pid=book.CreateProject("活动商店");
          Assert(pid!=null&&book.Select(id)&&book.SetCommandProject(id,pid,true)&&
            !book.Bind(pid,new[]{Path.Combine(root,"secrets.json")},false)&&book.Bind(pid,new[]{root},true)&&book.Bind(pid,new[]{table,table},false),
            "Task binds a project root and Excel, rejects credential files");
          var state=book.Snapshot();
          Assert(state.Pinned&&state.Projects[0].Files.Count==2&&state.Items[0].Files.Count==0,"Bindings are deduplicated and stored only in the library");
          Click("TaskButton");await Task.Delay(80);Snap("project-binding");
          Click("WorkBack");
          using(var loaded=new TaskBook(taskDir,null)){
            Assert(loaded.Snapshot().CodexSummary&&loaded.Snapshot().Projects[0].Files.Count==2&&loaded.TypingHint("code.exe","").Files!=null,
              "Encrypted bindings survive reopening");
          }
          await panel.TestWrite("结合资料解释活动商店、奖励表与周一重置兑换次数");
          Assert(rules.StartsWith(ProjectContext.Agent.Instructions)&&client.TestAgent!=null&&!sent.Contains("badgeLimit"),
            "Agent selects relevant sources on demand without upfront excerpts");
          string Query(string term)=>Invoke(client.TestAgent,"search_text","text",term);
          sent=Query("badgeLimit")+Query("紫藤徽章")+Query("周一重置");
          Assert(sent.Contains("周一重置兑换次数")&&sent.Contains("紫藤徽章")&&sent.Contains("B2 17")&&sent.Contains("badgeLimit"),
            "Word, Excel shared strings, cell values and code reach the writing prompt");
          Assert(!new[]{"doNotInclude","excluded-credential","dependency-noise","outside-the-project","不可见行","隐藏内容",root,table}.Any(sent.Contains),
            "Omit hidden sheets, private lines, ignored directories, outside files and absolute paths");
          SampleTable(table,"23");
          await panel.TestWrite("紫藤徽章限购次数");
          sent=Query("紫藤徽章");
          Assert(sent.Contains("B2 23")&&!sent.Contains("B2 17"),"Reads latest saved version without rebinding");
          await panel.TestIme('a',"jlb",app:"code.exe");
          Assert(client.TestAgent==null&&sent.Contains("奖励表显示限购次数"),"Ordinary Codex completion receives a matching project excerpt");
          await panel.TestIme('g',"jlb",app:"unknown.exe");
          Assert(book.ProjectsForCommand("unknown.exe").Single().Id==pid&&book.TypingHint("unknown.exe","")==null&&
            !sent.Contains("项目文件节选")&&!sent.Contains("badgeLimit"),"Permission to query from an app never enables implicit typing reads");
          var first=book.Hint("code.exe");
          book.Create("界面音效");
          await panel.TestWrite("写一句话");
          Assert(client.TestAgent!=null&&client.TestAgent.Trace.Count==0&&!first.Current()&&!sent.Contains("badgeLimit")&&!sent.Contains("紫藤徽章"),"Switch invalidates queued files, no cross-task file access");
          book.Select(id);
          answer="1|活动商店|正在核对新道具";
          book.Record("dingtalk.exe","再检查兑换表的内容");
          await book.Update(true);
          Assert(!data.Contains("B2 23")&&!data.Contains("badgeLimit")&&!data.Contains(root),"Background summary omits bound paths and file contents");
          book.Select(null);await book.Update(true);
          book.Record("code.exe","确认新的奖励规则");answer="2|活动商店|核对活动奖励";await book.Update(true);
          Assert(book.TypingHint("excel.exe","")?.Files==null&&book.ProjectsForCommand("excel.exe").Length==1,"Auto task selection permits commands but never implicit typing reads");
          book.Select(id);
          Assert(book.Unbind(pid,root)&&book.Unbind(pid,table)&&File.Exists(table)&&File.Exists(file)&&book.TypingHint("code.exe","").Files==null,
            "Unbinding leaves source documents intact");
        }finally{panel.taskBook=old;}
      }
    }
  }
}
#endif
