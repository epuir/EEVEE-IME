#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace EeveeIme {
  internal partial class PanelApp {
    internal async Task<string> ConsoleProbe(Discussion request,string prompt,bool? focus,byte[] image,CancellationToken ct,
        string app="cocoscreator.exe",FieldKind field=FieldKind.Text,bool capable=true,string snapshot=null){
      var shot=image==null?null:WindowShot.ForTest(app,()=>true,()=>image,focus);
      if(shot!=null)writingShot=true;
      return await WriteFromPrompt("i\t"+prompt+"\t\ts",ct,shot,appName:app,owner:"512",field:field,fieldKey:"js-demo",
        chat:request,jsClient:capable,consoleFocus:focus,edit:FieldEdit.For(snapshot,field,true));
    }
  }
  internal static partial class Checks {
    static async Task CheckCocosConsole(ModelService model,Action<bool> toggle){
      var saved=model.TestCodex;
      var original=panel.taskBook;
      var ct=CancellationToken.None;
      var frame=new byte[]{2,5,7};
      string packet="i~y\tfoo",plain="iz\tfoo",legacy="ik\tfoo";
      Assert(PanelApp.UnwrapConsole(ref packet)&&packet=="i~m\tfoo"&&PanelApp.UnwrapConsole(ref plain)&&plain=="ik\tfoo"&&
        !PanelApp.UnwrapConsole(ref legacy)&&legacy=="ik\tfoo","JS: negotiate script capability separately from edit snapshots");
      string Line(int length,char pad)=>"console.log('"+new string(pad,length-16)+"');";
      string Block(string code,string title="查看所选节点")=>CocosConsole.Tag+"\n"+title+"\n只查看当前选区\n"+code;
      const string source="cocoscreator.exe",ok="Editor.Selection.getSelected('node')",note="请先核对选中节点，再执行需要的操作。";
      var five=Enumerable.Range(0,5).Select(i=>Line(32000,(char)('a'+i))).ToArray();
      var many=await CocosConsole.Read(string.Join("\n",five.Select(s=>Block(s))),"查看",32000,()=>true,
        (r,t,c)=>throw new InvalidOperationException("unexpected repair"),24000,ct);
      var packed=CocosConsole.Encode(new string('d',32),many.Status,many.Rows);
      Assert(many.Rows.Select(r=>r.Value).SequenceEqual(five)&&five[0].Length==32000&&
        PanelApp.FitReply(packed,true,true)==packed&&PanelApp.FitReply(packed,true).StartsWith("!\t")&&
        PanelApp.FitReply(packed+new string('x',2200),true,true).StartsWith("!\t"),"JS: five full 32000-unit options, no truncation or fallback on old clients");
      Assert(!CocosConsole.Eligible(source,FieldKind.Search,true,true,"console")&&
        !CocosConsole.Eligible("notepad.exe",FieldKind.Text,true,true,"console")&&
        !CocosConsole.Eligible(source,FieldKind.Text,false,true,"console")&&
        !CocosConsole.Eligible(source,FieldKind.Text,null,false,"命名")&&
        CocosConsole.Eligible(source,FieldKind.Text,null,false,"请给 Console 命令"),"JS: require a compatible field and process");
      Assert(!CocosConsole.SingleLine("x()\ny()",512)&&CocosConsole.Diagnostic("请选择",ct)!=null&&
        CocosConsole.Diagnostic("(async()=>{await foo?.bar()})()",ct)==null,"JS: parse modern syntax and reject bare captions");
      using(var book=new TaskBook(Path.Combine(folder,"cocos-checks"),null)){
        try{
          panel.taskBook=book;toggle(true);
          int calls=0,repairs=0;
          string raw="",rules="",fix="NONE";
          bool isolates=true;
          model.TestCodex=(role,text,image,c,p)=>{
            if(role.Contains(TerminalValidation.Patch)){
              repairs++;isolates&=image==null&&text.Contains("静态诊断")&&!text.Contains("只查看当前选区");
              return Task.FromResult(fix);
            }
            rules=role;calls++;return Task.FromResult(raw);
          };
          Discussion Next()=>new Discussion{CanChoose=true,CanDescribe=true,StreamChoices=true};
          var req=Next();
          raw=Block(Line(32000,'a'))+"\n"+Block(ok)+"\n"+Discussion.ExplainTag+"\n"+note;
          string wire=await panel.ConsoleProbe(req,"核对卡片",true,frame,ct);
          Assert(wire.StartsWith(CocosConsole.Wire)&&wire.Split('\t')[4]==Line(32000,'a')&&req.Options.Length==2&&req.Refill==null&&
            req.Explanation?.Answer==note&&req.Explanation.Alongside&&calls==1&&repairs==0&&rules.Contains(CocosConsole.Tag)&&
            !rules.Contains(CommandField.FocusRules)&&!rules.Contains(CommandChoice.Fill),"JS: candidates and chat stay separate, no refill or competing output tags");
          raw="[[EEVEE_FIELD:控制台]]\n"+Block("console.log(1 + )");
          fix=TerminalValidation.Patch+"\n1 + )\n1 + 2)";
          req=Next();
          wire=await panel.ConsoleProbe(req,"调整卡片",null,frame,ct);
          Assert(wire.StartsWith(CocosConsole.Wire)&&req.Options?.Length==1&&req.Options[0].Value=="console.log(1 + 2)"&&
            wire.Contains("修复")&&repairs==1&&isolates&&req.Explanation.Alongside,"JS: ambiguous focus, explicit JS block, text-only repair and recheck");
          raw=Block("console.log(1 + )")+"\n"+Block(ok)+"\n"+Block(Line(32001,'a'))+"\n"+Discussion.ExplainTag+"\n"+note;
          fix="NONE";req=Next();
          wire=await panel.ConsoleProbe(req,"查看节点",true,null,ct);
          Assert(wire.StartsWith(CocosConsole.Wire)&&req.Options?.Length==1&&req.Options[0].Value==ok&&repairs==2&&
            req.Explanation.Answer.Contains("2 项")&&!req.Explanation.Answer.Contains(note),"JS: invalid or oversized neighbors cannot remove valid options or leave stale instructions");
          raw=Block(Line(32001,'a'));
          Assert((await panel.ConsoleProbe(Next(),"查看节点",true,null,ct)).StartsWith("!\t命令超过")&&repairs==2,
            "JS: local cap blocks overlong code without sending it for repair");
          raw=Block(ok);
          Assert((await panel.ConsoleProbe(Next(),"查看节点",false,frame,ct)).StartsWith("!\t")&&
            (await panel.ConsoleProbe(Next(),"查看节点",true,frame,ct,capable:false)).StartsWith("!\t"),"JS: no packet for a different editor or legacy client");
          raw="[[EEVEE_FIELD:节点名称]]\nChestCardView";
          wire=await panel.ConsoleProbe(Next(),"给节点起名",false,frame,ct);
          Assert(wire.EndsWith("\tChestCardView")&&!rules.Contains(CocosConsole.Tag),"JS: Cocos inspector keeps normal naming");
          raw=FieldEdit.Replace+"\nold\nconsole.log(1 + )";
          fix=TerminalValidation.Patch+"\n1 + )\n1 + 2)";
          Assert(await panel.ConsoleProbe(Next(),"修复选中代码",true,null,ct,snapshot:"Sold")=="!E\tR\told\tconsole.log(1 + 2)"&&repairs==3,
            "JS: an explicit replacement also requires validation before confirmation");
          Assert((await panel.ConsoleProbe(Next(),"修复选中代码",null,frame,ct,snapshot:"Sold")).StartsWith("!\t"),
            "JS: cannot bypass validation using untyped replacement and ambiguous focus");
          raw=CocosConsole.TextEdit+"\n"+FieldEdit.Replace+"\nold\nnew";
          Assert(await panel.ConsoleProbe(Next(),"替换节点名",null,frame,ct,snapshot:"Sold")=="!E\tR\told\tnew",
            "JS: an ordinary text field can still propose a confirmed edit");
          raw=Discussion.Tag+"\n这里显示当前的节点选择。";
          Assert(await panel.ConsoleProbe(Next(),"这个方法有何作用",true,null,ct)==Discussion.Opened,"JS: explanation-only question remains chat");
        }finally{model.TestCodex=saved;panel.taskBook=original;toggle(false);}
      }
    }

    static int CocosConsoleDemo(Application app){
      ModelProfile.Preset(4).Save(folder);
      panel=new PanelApp(folder,false);
      app.Dispatcher.BeginInvoke(new Action(async ()=>{
        int exit=1;
        try{
          var book=panel.taskBook;
          const string source="cocoscreator.exe";
          book.Enable(true);book.UseCodex(true);book.Apps(new[]{source});
          Assert(book.Create(Environment.GetEnvironmentVariable("EEVEE_SAMPLE_TASK")),"Console replay: isolated task");
          var roots=Environment.GetEnvironmentVariable("EEVEE_SAMPLE_ROOTS").Split(';');
          Assert(book.Bind(book.Snapshot().Active,roots,Directory.Exists(roots[0])),"Console replay: isolated project");
          var question=Environment.GetEnvironmentVariable("EEVEE_SAMPLE_TEXT");
          byte[] jpg;
          using(var pixels=new System.Drawing.Bitmap(Environment.GetEnvironmentVariable("EEVEE_SAMPLE_IMAGE")))jpg=WindowShot.Encode(pixels);
          var request=new Discussion{CanChoose=true,CanDescribe=true,StreamChoices=true};
          using(var token=new CancellationTokenSource(104000)){
            var timer=System.Diagnostics.Stopwatch.StartNew();
            bool? focus=Environment.GetEnvironmentVariable("EEVEE_SAMPLE_FOCUS")=="unknown"?(bool?)null:true;
            var result=await panel.ConsoleProbe(request,question,focus,jpg,token.Token);
            Console.WriteLine("Codex ms "+timer.ElapsedMilliseconds+" header "+result.Substring(0,Math.Min(96,result.Length)));
            Assert(result.StartsWith(CocosConsole.Wire)&&request.Options?.Length>=1&&request.Explanation?.Alongside==true,
              "Console replay: verified JS options and a separate chat answer");
            Console.WriteLine("JS units "+string.Join(", ",request.Options.Select(r=>r.Value.Length)));
            var before=Native.GetForegroundWindow();
            var wire=await panel.DeliverChat(request,result,token.Token);
            var room=panel.CurrentDemoWindow();
            Assert(room!=null&&room.View.IsVisible&&!room.View.IsActive&&before==Native.GetForegroundWindow()&&wire==result,
              "Console replay: chat preserves focus and the original candidates");
            room.View.UpdateLayout();
            ChatSnap(room.View,"CocosConsole");
            File.WriteAllText(Path.Combine(where,"cocos-js-wire.txt"),wire,System.Text.Encoding.Unicode);
            File.WriteAllText(Path.Combine(where,"cocos-js-note.txt"),request.Explanation.Answer,System.Text.Encoding.UTF8);
            room.View.Close();
            if(Environment.GetEnvironmentVariable("EEVEE_SAMPLE_REPAIR")=="1"){
              using(var worker=new CodexText()){
                const string damaged="Editor.Selection.getSelected('node'";
                int calls=0;
                var restored=await TerminalValidation.Preview(CocosConsole.Host,damaged,()=>true,
                  (role,text,cancel)=>{calls++;return worker.Generate(role,text,null,cancel);},
                  status=>Console.WriteLine("JS repair: "+status),32000,token.Token);
                Assert(calls>0&&restored.TrimEnd(';')==damaged+")","Console replay: Codex restored only the missing parenthesis");
              }
            }
            exit=0;
          }
        }catch(Exception ex){Console.WriteLine(ex.GetBaseException().Message);}
        finally{panel.Window.Close();app.Shutdown(exit);}
      }));
      return app.Run();
    }
  }
}
#endif
