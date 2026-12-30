#if CHECK
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal partial class PanelApp {
    internal Task<string> ProbeVisual(string prompt,WindowShot shot,Discussion card,TerminalSubmission submission,
        string parent="",string host="windowsterminal.exe",bool desktop=false)=>
      WriteFromPrompt("i\t"+prompt+"\t\ts",CancellationToken.None,shot,appName:host,owner:"4230",parent:parent,
        field:FieldKind.Text,fieldKey:"test-visual",chat:card,nativeText:!desktop,terminalClient:!desktop,
        directText:desktop?prompt:null,submission:submission,terminalMode:false,expectedProvider:profile);
    internal bool VisualPairs(string host,TerminalSubmission submission,Discussion card)=>
      submission.Launchers.Length==card.Options.Length&&card.Options.Select((option,i)=>
        taskTickets.Any(t=>t.Program!=null&&t.Program.Command==option.Value&&
          TaskLauncher(host,t.Text)==submission.Launchers[i])).All(ok=>ok);
  }

  internal static partial class Checks {
    static void CheckEffectScripts(string good,string missing,string opaque){
      const string prompt="屏幕上出现十秒倒计时";
      string Check(string code,string request=prompt,bool batch=true)=>TerminalValidation.Check("Windows PowerShell",
        code,CancellationToken.None,out _,EffectReview.For(request,batch))??"";
      Assert(Check(good)==""&&Check(opaque).Contains("透明")&&Check(missing).Contains("控件"),"Visual PS transparent, black and unattached label");
      Assert(Check(opaque,"倒计时用黑色背景")==""&&Check(opaque,"只显示数字，用黑色背景")==""&&
        Check(opaque,"倒计时不要透明背景")==""&&Check(opaque,"倒计时不要黑底").Contains("透明")&&
        Check(missing,"用黑色背景倒计时").Contains("控件"),"Visual PS background opt-in never excuses an empty window");
      Assert(Check(opaque,"只给我一个屏幕倒计时脚本",false).Contains("透明")&&
        Check("Write-Host 10","只在终端显示10秒倒计时")==""&&Check("Write-Host 10").Contains("窗口")&&
        Check("Add-Type -AssemblyName System.Windows.Forms;$f=New-Object Windows.Forms.Form;$f.ShowDialog()","打开一个普通窗体",false)=="",
        "Visual PS single script, explicit console and ordinary window scope");
      Assert(Check(good.Replace("$f.BackColor=[Drawing.Color]::Magenta;$f.TransparencyKey=$f.BackColor;",
        "$f.TransparencyKey=$f.BackColor;$f.BackColor=[Drawing.Color]::Black;")).Contains("透明")&&
        Check(good.Replace("$l.BackColor=$f.BackColor","$l.BackColor=[Drawing.Color]::Black")).Contains("不透明")&&
        Check(good.Replace("::Cyan","::Magenta")).Contains("文字"),"Visual PS stale transparency key and masked text");
      Assert(Check("$x=[Windows.Forms.Screen]::PrimaryScreen::Bounds;"+good).Contains("坐标")&&
        Check("$x=[Windows.Forms.Screen]::PrimaryScreen.WorkingArea;"+good)=="","Visual PS reject incorrect bounds operator");
      var reset=good.Replace("$sw=[Diagnostics.Stopwatch]::StartNew()","$n=10").Replace("$n=[Math]::Ceiling(10-$sw.Elapsed.TotalSeconds)","$n--");
      Assert(Check(reset).Contains("重置")&&Check(reset.Replace("$n","$script:n"))==""&&
        Check(good.Replace("$t.Start();","$l.Enabled=$true;")).Contains("未启动")&&
        Check(good.Replace("$t.Start();","$t.Enabled=$true;"))==""&&Check(good.Replace("$f.Close()","$f.Hide()")).Contains("关闭"),
        "Visual PS local state, timer start and exit");
      var wpf="Add-Type -AssemblyName PresentationFramework;$w=[Windows.Window]::new();$w.AllowsTransparency=$true;"+
        "$w.WindowStyle='None';$w.Background=[Windows.Media.Brushes]::Transparent;$w.Content='hello';$w.ShowDialog()";
      Assert(Check(wpf,"屏幕上显示文字")==""&&Check(wpf.Replace("[Windows.Media.Brushes]::Transparent","'Transparent'"),"桌面文字")==""&&Check(wpf.Replace("$w.AllowsTransparency=$true;",""),"屏幕上显示文字").Contains("允许透明"),
        "Visual PS WPF transparent settings");
      Assert(Check(missing+";# $f.Controls.Add($l)").Contains("控件")&&
        Check(opaque+";Write-Output '$f.TransparencyKey=$f.BackColor'").Contains("透明"),
        "Visual PS comments and literal text do not satisfy visibility checks");
    }

    static async Task CheckTerminalEffects(){
      CheckChoiceEnvelopes();
      CheckEffectCSharp();
      foreach(var input in new[]{"屏幕上出现十秒倒计时","屏幕上出现10秒倒计时","拍幕上出现10秒倒计时","我想要屏幕上下雨","让桌面飘雪",
          "屏幕上飘一群星星","烟花特效","做一个跟随鼠标的拖尾","显示十秒的倒计时","10 second countdown","desktop rain effect","屏幕上显示10秒倒计时，结束自动关闭","给我来个彩色数字雨"})
        Assert(TerminalVisual.From(input) is TerminalVisual request&&request.Missing==null,"Visual request "+input);
      foreach(var other in new[]{"为什么飘雪特效失败","倒计时怎么实现","请关闭下雨效果","暂停烟花","把飘雪调慢","恢复下雨",
          "下雨天气预报","给下雨写文案","只给我一个脚本在屏幕上下雨","给我查找文件","解释倒计时原理","不要飘雪","屏幕上有几个星星","窗口里有几颗星星","终端显示文件夹内容","明天下雨吗","今天会下雨吗？"})
        Assert(TerminalVisual.From(other)==null,"Keep other intent "+other);
      foreach(char c in "FGXYVW"){
        string request="i~"+c+"\ttext";
        Assert(PanelApp.UnwrapTerminal(ref request,out var programs,out var large,out var team,out var effects)&&
          programs&&large&&team==("FGXY".Contains(c))&&effects==("FG".Contains(c))&&
          request==("FXV".Contains(c)?"i~k\ttext":"i~m\ttext"),"Visual wire "+c);
      }
      string unscoped="iF\ttext";
      Assert(!PanelApp.UnwrapTerminal(ref unscoped),"Visual wire requires an interactive stream");
      const string first="Add-Type -AssemblyName System.Windows.Forms,System.Drawing;$f=New-Object Windows.Forms.Form;"+
        "$f.FormBorderStyle='None';$f.StartPosition='CenterScreen';$f.TopMost=$true;"+
        "$f.BackColor=[Drawing.Color]::Magenta;$f.TransparencyKey=$f.BackColor;"+
        "$l=New-Object Windows.Forms.Label;$l.Dock='Fill';$l.ForeColor=[Drawing.Color]::Cyan;"+
        "$l.BackColor=$f.BackColor;$l.Text='10';$f.Controls.Add($l);"+
        "$t=New-Object Windows.Forms.Timer;$t.Interval=100;$sw=[Diagnostics.Stopwatch]::StartNew();"+
        "$t.Add_Tick({$n=[Math]::Ceiling(10-$sw.Elapsed.TotalSeconds);$l.Text=[string]$n;"+
        "if($n -le 0){$t.Stop();$f.Close()}});$t.Start();[void]$f.ShowDialog()";
      string second=first.Replace("::Cyan","::Yellow").Replace("$t.Start();","$f.Tag='"+new string('■',1600)+"';$t.Start();");
      string missing=first.Replace("$f.Controls.Add($l);","");
      string opaque=first.Replace("$f.TransparencyKey=$f.BackColor;","").Replace("::Magenta","::Black");
      CheckEffectScripts(first,missing,opaque);
      const string vague="这个需求不够明确。你是想要一个在 PowerShell 窗口里显示的 10 秒倒计时脚本，还是想问别的？";
      const string requestText="屏幕上出现10秒倒计时";
      const string header="[[SHELL:ps]]\n";
      string options=header+CommandChoice.Tag+"\n"+first+CommandChoice.InfoTag+"青色数字\n"+
        second+"\n"+first+CommandChoice.InfoTag+"重复项\n普通说明不能执行"+CommandChoice.InfoTag+"无效";
      foreach(int id in ModelProfile.Providers){
        var p=ModelProfile.Preset(id);
        if(!p.Codex())p.Secret="offline-only";
        if(id==1)p.Model="deepseek-v4-pro";
        if(id==2){p.Model="offline-visual";p.Base="https://test.example.org/v1";p.ShareContext=true;}
        if(p.UsesApiScreenshot)p.WritingScreenshot=true;
        if(p.Aioa)p.AioaModelId="offline-selected";
        var transport=new SimulatedAPI();
        using(var client=new ModelService(transport))
        using(var book=new TaskBook(Path.Combine(folder,"visual"+id),p)){
          await panel.WithWritingModel(p,client,book,async ()=>{
            p.WritingScreenshot=true;
            if(p.Codex()){
              var box=panel.Get<System.Windows.Controls.CheckBox>("ModelWritingShot");
              box.IsChecked=true;
              box.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            }
            var original=panel.TestHub.Snapshot().Select(item=>item.Id).ToArray();
            string name=p.Name(),prefix="[[TERMINAL]]\n";
            int calls=0,frames=0,flash=0;
            bool current=true,valid=true;
            Discussion card=null;TerminalSubmission submission=null;
            Func<int,string> respond=null;
            var exchanges=new List<(string Rules,string Content,bool Image)>();
            string Answer(string role,bool image,string content=null){
              current=false;
              if(id==1&&image){flash++;return "当前为 Windows Terminal 中的 Windows PowerShell 5.1。";}
              calls++;
              exchanges.Add((role,content??role,image));
              bool repair=role.Contains(TerminalValidation.Patch);
              valid&=(repair?calls>1:role.Contains(CommandChoice.InfoTag)&&role.Contains("透明"))&&
                !role.Contains(TerminalTeamPlan.Tag)&&(!image||calls==1);
              return respond(calls);
            }
            transport.onBody=body=>{
              bool image=body.Contains("\"image_url\"");
              string model=id==1&&image?"deepseek-flash":p.DisplayModel;
              valid&=!p.Codex()&&transport.url==p.Endpoint()&&body.Contains("\"model\":\""+model+"\"");
              if(id==1&&!image)valid&=body.Contains("\"reasoning_effort\":\"max\"")&&body.Contains("\"enabled\"");
              transport.forced=Answer(body,image);
            };
            client.TestCodex=(role,text,image,token,progress)=>{
              valid&=p.Codex();return Task.FromResult(Answer(role,image!=null,text));
            };
            void Reset(Func<int,string> response){
              exchanges.Clear();
              calls=frames=flash=0;valid=current=true;respond=response;
            }
            async Task<string> Request(string prompt,Func<int,string> response,bool image=false,string parent="",bool desktop=false){
              Reset(response);
              card=new Discussion{CanChoose=true,CanDescribe=true,PagedChoices=true,ScriptChoices=true,StreamChoices=true,InteractiveApi=!p.Codex()};
              submission=new TerminalSubmission{Interactive=true,LargePreview=true,EffectChoices=true};
              var shot=!image?null:WindowShot.ForTest("windowsterminal.exe",()=>current,()=>{frames++;return new byte[]{255,216,255,217};});
              return await panel.ProbeVisual(prompt,shot,card,submission,parent,desktop?"cmd.exe":"windowsterminal.exe",desktop);
            }
            // Exercise the real tab generator. The existing desktop:true probe
            // above is an input panel targeting CMD, not a task-center tab.
            async Task<(TerminalOption[] Items,string Question)> Center(string prompt,Func<int,string> response,CancellationToken ct=default){
              Reset(response);
              var result=await panel.GenerateDesktop(prompt,ct);
              Assert(valid&&flash==0&&exchanges.All(e=>!e.Image),"Parity "+name+" center uses only selected text route");
              return result;
            }
            // Build the complete frame as sent by the terminal card, including
            // both capability wrappers. A direct ProbeVisual skips this parser.
            string sender=p.Codex()?"i~E0\t":"i~A\t"+p.Name()+"\t"+p.Session+"\t";
            string shotType=p.Codex()?"i4+":id==1?"iD4+":"iA4+";
            foreach(bool editing in new[]{false,true}){
              string op=editing?"G":"F";
              string packet=sender+"i~Q\ti~"+op+"\t"+shotType+"\t屏幕上出现十秒倒计时\t\ts\t\td\t0\t0\t1,2,3,4"+
                (editing?"\tS原文":p.Codex()?"":"\t@term:0");
              Reset(n=>prefix+options);
              var refused=await panel.CheckPipe(packet);
              Assert(refused.StartsWith("!\t提交前未能核对原窗口")&&calls==0&&frames==0&&flash==0,
                "Visual pipe "+name+" "+op+" preserves window check "+refused);
              var source=WindowShot.ForTest("windowsterminal.exe",()=>current,()=>{frames++;return new byte[]{255,216,255,217};});
              source.EditorTarget.DialogueField="test-terminal-"+op;
              string response;
              panel.TestPipeOrigin=source;
              try{response=await panel.CheckPipe(packet);}
              finally{panel.TestPipeOrigin=null;}
              int split=response.IndexOf("\t\n~V\t",StringComparison.Ordinal);
              Assert(valid&&calls==1&&flash==(id==1?1:0)&&frames==1&&!current&&
                response.StartsWith("~T\t")&&split>0&&response.Substring(0,split).Split('\t').Length==3&&
                response.Contains("\t"+first+"\t")&&response.EndsWith("\t"+second),
                "Visual pipe "+name+" "+op+" delivers two paired scripts after focus change"+
                (response.StartsWith("!\t")?" "+response:"")+" calls="+calls+" images="+frames);
            }
            var badRows=header+CommandChoice.Tag+"\n"+missing+CommandChoice.InfoTag+"空窗\n"+opaque+CommandChoice.InfoTag+"黑底";
            // Replay each exchange through both entry points. Compare the
            // checked bodies, not just how many choices appeared in each UI.
            async Task Compare(string prompt,Func<int,string> answer,Action check,string expected,params string[] more){
              var bodies=new[]{expected}.Concat(more).ToArray();
              string wire=await Request(prompt,answer,true);
              Assert(valid&&frames==1&&flash==(id==1?1:0)&&!card.Open&&submission.Launchers?.Length==bodies.Length&&
                (more.Length==0?wire.EndsWith("\t"+expected,StringComparison.Ordinal):
                wire.StartsWith(TerminalSubmission.EffectWire)&&card.Options.Select(c=>c.Value).SequenceEqual(bodies)&&
                panel.VisualPairs("终端",submission,card)),"Parity "+name+" checked floating preview "+answer.Method.Name);
              check();
              var result=await Center(prompt,answer);
              Assert(result.Question==null&&result.Items.All(o=>DesktopCommands.CanRun(o,panel.CommandLimit))&&
                result.Items.Select(o=>o.Text).SequenceEqual(bodies),"Parity "+name+" same desktop scripts "+answer.Method.Name);
              check();
            }
            const string snow="让桌面飘雪，可以调节雪花的速度和密度";
            string adjustable="<#EeveePanel:range|速度|10|1000|10|100#>"+ReadControls+
              first.Replace("$t.Interval=100","$t.Interval=$v.ReadDouble(0)");
            string Refill(int n)=>prefix+(n==1?badRows+"\n"+adjustable+CommandChoice.InfoTag+"第一种":
              header+CommandChoice.Tag+"\n"+second+CommandChoice.InfoTag+"第二种\n"+adjustable+CommandChoice.InfoTag+"重复项");
            await Compare(snow,Refill,()=>{
              Assert(calls==2&&exchanges.All(e=>e.Rules.Contains("每个候选都必须包含自己的完整声明和绑定")&&
                e.Rules.Contains("EEVEE_PANEL")&&e.Rules.Contains("ReadDouble(0)")),"Parity "+name+" adjustable rules in both rounds");
              var retry=exchanges[1];
              Assert(!retry.Image&&retry.Content.Contains(snow)&&!retry.Content.Contains("$f.ShowDialog")&&
                !retry.Content.Contains("当前为 Windows Terminal")&&retry.Rules.Contains(EffectReview.Prefix),
                "Parity "+name+" targeted refill without scripts, screenshot or vision summary");
            },adjustable,second);
            string brokenSecret="$password='synthetic';"+first.Replace("$f.ShowDialog()","$f.ShowDialog(");
            string PrivateRow(int n)=>prefix+header+CommandChoice.Tag+"\n"+brokenSecret+CommandChoice.InfoTag+"不可转发\n"+
              first+CommandChoice.InfoTag+"可用一\n"+second+CommandChoice.InfoTag+"可用二";
            await Compare(snow,PrivateRow,()=>Assert(calls==1,"Parity "+name+" do not forward credentials for syntax repairs"),first,second);
            string Failure(int n)=>n==1?prefix+header+first:throw new InvalidOperationException("模拟补充失败");
            await Compare(requestText,Failure,()=>Assert(calls==2&&!exchanges[1].Image,
              "Parity "+name+" retain original after one failed refill"),first);
            string broken=first.Replace("$f.ShowDialog()","$f.ShowDialog(");
            string Repair(int n)=>n==1?prefix+header+CommandChoice.Tag+"\n"+broken+CommandChoice.InfoTag+"待修复\n"+
              second+CommandChoice.InfoTag+"保留":TerminalValidation.Patch+"\n$f.ShowDialog(\n$f.ShowDialog()";
            await Compare(requestText,Repair,()=>Assert(calls==2&&!exchanges[1].Image&&
              exchanges[1].Rules.Contains(TerminalValidation.Patch)&&exchanges[1].Content.Contains("$f.ShowDialog(")&&
              !exchanges[1].Content.Contains("::Yellow"),"Parity "+name+" only the broken row is sent for repair"),first,second);
            var duration=await Center("屏幕上出现倒计时",n=>throw new Exception("unexpected model call"));
            Assert(calls==0&&duration.Items.Length==0&&duration.Question.Contains("多久"),"Parity "+name+" local duration question");
            var color=await Center("下雨特效需要用我指定的颜色",n=>CommandField.AskTag+"请指定雨滴颜色？");
            Assert(calls==1&&color.Items.Length==0&&color.Question.Contains("雨滴颜色"),"Parity "+name+" model asks in tab");
            using(var stop=new CancellationTokenSource()){
              bool cancelled=false;
              try{await Center(requestText,n=>{stop.Cancel();return prefix+badRows;},stop.Token);}
              catch(OperationCanceledException){cancelled=true;}
              Assert(valid&&calls==1&&cancelled,"Parity "+name+" cancelled tab never refills");
            }
            var mixed=await Request(requestText,n=>prefix+badRows+"\n"+first+CommandChoice.InfoTag+"有效\n"+second+CommandChoice.InfoTag+"有效二");
            Assert(calls==1&&valid&&mixed.StartsWith("~V\t")&&card.Options.Length==2&&card.Options[0].Value==first&&
              card.Options[1].Value==second&&panel.VisualPairs("终端",submission,card),
              "Visual "+name+" drops invisible rows before ticket registration without extra requests");
            var recovered=await Request(requestText,n=>prefix+(n==1?badRows:options),true);
            Assert(valid&&calls==2&&frames==1&&recovered.StartsWith("~V\t")&&card.Options.Length==2&&
              panel.VisualPairs("终端",submission,card),"Visual "+name+" repairs a bad batch with current provider and one capture");
            var invisible=await Request(requestText,n=>prefix+badRows);
            Assert(valid&&calls==2&&invisible.StartsWith("!\t")&&invisible.Contains("控件")&&!card.Open&&submission.Launchers==null,
              "Visual "+name+" no tickets for empty windows and a local diagnostic "+invisible);
            bool blocked;
            try{
              var failed=await Center(requestText,n=>prefix+badRows);
              blocked=failed.Items.Length>0&&failed.Items.All(o=>!o.Ready&&o.Record==null);
            }catch(InvalidOperationException ex){blocked=ex.Message.Contains("控件")||ex.Message.Contains("透明");}
            Assert(valid&&calls==2&&blocked,"Parity "+name+" no runnable desktop version after two invalid batches");
            foreach(var lead in new[]{"",Discussion.Tag,CommandField.AskTag}){
              string wire=await Request(requestText,n=>n==1?lead+vague:prefix+options,true);
              Assert(valid&&calls==2&&flash==(id==1?1:0)&&frames==1&&!current&&card.Recipient==p&&!card.Open&&
                wire.StartsWith(TerminalSubmission.EffectWire)&&submission.EffectPacket&&card.Options?.Length==2&&
                card.Options[0].Value==first&&card.Options[1].Value==second&&card.Options[1].Label.Length>0&&
                panel.VisualPairs("终端",submission,card),"Visual "+name+" recovers "+lead+" in background, one image, checked pairs "+
                wire.Substring(0,Math.Min(50,wire.Length))+" calls="+calls+" valid="+valid);
              Assert(PanelApp.FitReply(wire,true,false,true,true,true,true)==wire&&
                PanelApp.FitReply(wire,true,false,true,true,true).StartsWith("!\t")&&
                submission.Frame(wire).StartsWith("~T\t")&&submission.Frame(wire+"\tbad").StartsWith("!\t")&&
                new TerminalSubmission().Frame(wire).StartsWith("!\t"),"Visual "+name+" negotiated paired reply only");
            }
            string single=await Request(requestText,n=>prefix+(n==1?header+first:header+CommandChoice.Tag+"\n"+second),desktop:true);
            Assert(calls==2&&single.StartsWith("~V\t")&&panel.VisualPairs("CMD",submission,card)&&card.Options.Length==2,
              "Visual "+name+" desktop keeps first single and fills a missing option");
            string ask=await Request("给我一个屏幕特效",n=>throw new Exception("unexpected model call"));
            Assert(ask.StartsWith("?@\t")&&calls==0&&!card.Open&&submission.Launchers==null,"Visual "+name+" missing effect stays in card "+ask);
            string time=await Request("倒计时",n=>throw new Exception("unexpected model call"),parent:ask.Split('\t')[1]);
            Assert(time.StartsWith("?@\t")&&calls==0&&!card.Open&&time.Contains("多久"),"Visual "+name+" asks only duration "+time);
            string after=await Request("10秒",n=>prefix+options,parent:time.Split('\t')[1]);
            Assert(calls==1&&valid&&!card.Open&&after.StartsWith("~V\t")&&panel.VisualPairs("终端",submission,card),
              "Visual "+name+" completes pending card without task-context requirement "+after.Substring(0,Math.Min(48,after.Length)));
            foreach(string tag in new[]{"",CommandField.AskTag,Discussion.Tag}){
              var question=await Request("下雨特效需要用我指定的颜色",n=>tag+"请指定雨滴颜色？");
              Assert(question.StartsWith("?@\t")&&!card.Open&&submission.Launchers==null&&calls==1,
                "Visual "+name+" parameter question in card "+tag);
            }
            var generic=await Request("生成一条命令",n=>Discussion.Tag+"你要处理哪个文件？");
            Assert(generic.StartsWith("?@\t")&&!card.Open&&submission.Launchers==null,"Visual "+name+" other clarifications remain in card");
            var fallback=await Request(requestText,n=>Discussion.Tag+vague);
            Assert(fallback.StartsWith("?@\t")&&calls==2&&!card.Open&&submission.Launchers==null,"Visual "+name+" bounded clarification recovery");
            var unmarked=await Request(requestText,n=>options);
            Assert(unmarked.StartsWith(TerminalSubmission.EffectWire)&&calls==1&&!card.Open&&panel.VisualPairs("终端",submission,card),
              "Visual "+name+" accepts a complete shell + choices packet only after validating its rows");
            var prose=await Request(requestText,n=>"我会为你制作倒计时。");
            Assert(prose.StartsWith("!\t")&&prose.Contains("缺少终端命令标记")&&calls==2&&!card.Open&&submission.Launchers==null,
              "Visual "+name+" refuses plain text as a script without registering tasks");
            var wrongHost=await Request(requestText,n=>prefix+"[[SHELL:cmd]]\necho 10");
            Assert(wrongHost.StartsWith("!\t")&&wrongHost.Contains("解释器")&&!card.Open&&submission.Launchers==null,
              "Visual "+name+" reports shell mismatch in card");
            if(!p.Codex()){
              transport.code=System.Net.HttpStatusCode.Unauthorized;
              var auth=await Request(requestText,n=>options,true);
              Assert(auth.StartsWith("!\t")&&auth.Contains("HTTP 401")&&auth.Contains("认证")&&
                (id!=1||auth.Contains("Flash"))&&!card.Open&&submission.Launchers==null,
                "Visual "+name+" reports provider failure without switching "+auth);
              transport.code=System.Net.HttpStatusCode.OK;
            }
            Assert(panel.TestHub.Snapshot().Select(item=>item.Id).SequenceEqual(original),"Visual "+name+" preview never runs a script");
          });
        }
      }
    }
  }
}
#endif
