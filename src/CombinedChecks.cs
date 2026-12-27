#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace EeveeIme {
  internal partial class PanelApp {
    internal async Task<string> CombinedProbe(Discussion request,string app,string prompt,FieldKind field,byte[] image,CancellationToken ct){
      var shot=image==null?null:WindowShot.ForTest(app,()=>true,()=>image);
      if(shot!=null){
        writingShot=true;
        var rect=Environment.GetEnvironmentVariable("EEVEE_SAMPLE_RECT");
        if(rect!=null)shot.SetSelection(rect);
      }
      return await WriteFromPrompt("i\t"+prompt+"\t\ts",ct,shot,appName:app,owner:"512",field:field,fieldKey:"demo-field",chat:request);
    }
    internal DiscussionWindow CurrentDemoWindow()=>discussions.LastOrDefault();
  }

  internal static partial class Checks {
    static async Task CheckCombined(ModelService model){
      var original=panel.taskBook;
      var fake=model.TestCodex;
      using(var book=new TaskBook(Path.Combine(folder,"combined"),null)){
        try{
          panel.taskBook=book;
          int calls=0;
          string raw="",system="";
          model.TestCodex=(r,t,img,c,p)=>{calls++;system=r;return Task.FromResult(raw);};
          foreach(string label in new[]{"查找内容(N):","查找内容（&N）：","Find what:"})
            Assert(CommandField.Identify("other.exe",FieldKind.Text,"","Edit",label,false,false)==FieldKind.Search,
              "Combined: generic accessible search caption "+label);
          Assert(CommandField.Identify("excel.exe",FieldKind.Text,"","Edit","替换为(P):",false,false)==FieldKind.Text,
            "Combined: the adjacent replacement field is not search");
          const string field="[[EEVEE_FIELD:文档查找]]\n";
          const string list=CommandChoice.Tag+"\n";
          const string why="\n"+Discussion.ExplainTag+"\n";
          const string note="记录在库存工作表第七行。\n核对后再操作。";
          var c=new Discussion{CanChoose=true,CanDescribe=true};
          raw=field+list+"Alpine-B"+CommandChoice.InfoTag+"精确型号\n7532"+CommandChoice.InfoTag+"唯一编号\n单车库"+CommandChoice.InfoTag+"仓库名"+why+note;
          string wire=await panel.RouteTest(c,"我在哪里能查到山地车",FieldKind.Search,"field-x");
          Assert(calls==1&&system.Contains(Discussion.CombinedRules)&&wire.StartsWith("~#\t")&&c.Options.Length==3&&
            c.Options[0].Value=="Alpine-B"&&c.Options[1].Value=="7532"&&c.Options[1].Intro=="唯一编号"&&
            !wire.Contains("库存")&&!wire.Contains("[["),"Combined: one generation, only clean candidate values on the native channel");
          var side=c.Explanation;
          Assert(side!=null&&side.Answer==note&&!c.Open&&side.Open&&side.Alongside&&side.Options==null&&side.Id==wire.Split('\t')[1]&&side.Id.Length==32,
            "Combined: independent explanation without draft replies, same turn ID");
          var entry=book.Dialogues.Transfer(null,"354","cocoscreator.exe",side.Id);
          Assert(entry.Answer.Contains(note)&&entry.Answer.Contains("7532")&&entry.Answer.Contains("Alpine-B")&&!entry.Answer.Contains("[["),
            "Combined: reopen and follow-up reference the same clean record");
          using(var stop=new CancellationTokenSource()){
            stop.Cancel();bool aborted=false;
            try{await panel.DeliverChat(c,wire,stop.Token);}catch(OperationCanceledException){aborted=true;}
            Assert(aborted&&!panel.InDiscussion,"Combined: cancelled request opens no window");
          }
          var foreground=Native.GetForegroundWindow();
          var delivered=await panel.DeliverChat(c,wire,CancellationToken.None);
          var room=panel.CurrentDemoWindow();
          Assert(delivered==wire&&room!=null&&room.View.IsVisible&&!room.View.IsActive&&Native.GetForegroundWindow()==foreground&&
             ((TextBlock)room.View.FindName("Notice")).Text.Contains("原输入框"),"Combined: chat presentation preserves the original preview and focus");
          room.View.Close();
          Assert(c.Options[1].Value=="7532"&&!panel.InDiscussion,"Combined: closing chat leaves candidate selection intact");
          var area=new Rect(-1600,0,1600,900);
          Assert(DiscussionWindow.SideLeft(area,474,-50,0)<-1100&&DiscussionWindow.SideLeft(area,474,-1520,0)>-510,
            "Combined: prefer opposite edge of the working monitor");
          raw=field+list+"712\n720px\n712"+why+"原比例对应 712。";
          var number=new Discussion{CanChoose=true};
          wire=await panel.RouteTest(number,"折算宽度并解释",FieldKind.Number);
          Assert(wire.StartsWith("+@\t")&&wire.EndsWith("\t712")&&number.Options==null&&number.Explanation.Answer=="原比例对应 712。",
            "Combined: one valid numeric choice becomes a scalar preview");
          raw=list+"不要自动更改"+why+"需要先确认单位。";
          var invalid=new Discussion{CanChoose=true};
          Assert(await panel.RouteTest(invalid,"估算宽度",FieldKind.Number)==Discussion.Opened&&invalid.Answer=="需要先确认单位。"&&invalid.Explanation==null,
            "Combined: never offer invalid field values for insertion");
          raw=Discussion.Tag+"目前不用改。"+list+"保持原样\n重新评估";
          var chat=new Discussion{CanChoose=true};
          Assert(await panel.RouteTest(chat,"怎么看",FieldKind.Number)==Discussion.Opened&&chat.Options.Length==2&&chat.Explanation==null,
            "Combined: ordinary replies remain in chat");
          raw="只讨论，不填写。";
          var manual=new Discussion{CanChoose=true,Force=true};
          Assert(await panel.RouteTest(manual,"说说看",FieldKind.Search)==Discussion.Opened&&!system.Contains(Discussion.CombinedRules)&&manual.Explanation==null,
            "Combined: explicit chat stays exclusive");
          raw=list+"A\nB"+why+"这是说明。";
          var plain=new Discussion{CanChoose=true};
          Assert((await panel.RouteTest(plain,"列出搜索词",FieldKind.Search)).StartsWith("~@\t")&&plain.Explanation!=null,
            "Combined: text-only mode supports choices without a field marker");
          foreach(var bad in new[]{list+"A"+why,field+"A"+why+note,list+"B"+why+note+why+"C",Discussion.Tag+list+"C"+why+note}){
            raw=bad;
            var reject=new Discussion{CanChoose=true};
            Assert((await panel.RouteTest(reject,"测试",FieldKind.Search)).StartsWith("!")&&reject.Explanation==null,
              "Combined: malformed tags never become text");
          }
        }finally{panel.taskBook=original;model.TestCodex=fake;}
      }
    }

    // Isolated profile, no previous questions, no live app capture or insertion.
    static int CombinedDemo(Application app){
      ModelProfile.Preset(4).Save(folder);
      panel=new PanelApp(folder,false);
      app.Dispatcher.BeginInvoke(new Action(async ()=>{
        int exit=1;
        try{
          var book=panel.taskBook;
          const string source="excel.exe";
          book.Enable(true);book.UseCodex(true);book.Apps(new[]{source});
          Assert(book.Create(Environment.GetEnvironmentVariable("EEVEE_SAMPLE_TASK")),"Combined demo: isolated task");
          var roots=Environment.GetEnvironmentVariable("EEVEE_SAMPLE_ROOTS").Split(';');
          Assert(LinkSample(book,book.Snapshot().Active,roots,true),"Combined demo: bound test folders");
          var question=Environment.GetEnvironmentVariable("EEVEE_SAMPLE_TEXT");
          var caption=Environment.GetEnvironmentVariable("EEVEE_SAMPLE_LABEL");
          var role=CommandField.Identify(source,FieldKind.Text,"","Edit",caption,false,false);
          byte[] jpg=null;
          var image=Environment.GetEnvironmentVariable("EEVEE_SAMPLE_IMAGE");
          if(image=="sample"){
            // A blank search dialog for vision testing. No existing assistant
            // answer, target name, workbook contents or inferred identifiers.
            using(var form=new System.Windows.Forms.Form{Text="查找和替换",ClientSize=new System.Drawing.Size(484,200),
                Font=new System.Drawing.Font("Microsoft YaHei UI",11)}){
              var box=new System.Windows.Forms.TextBox{Left=124,Top=72,Width=302,BorderStyle=System.Windows.Forms.BorderStyle.FixedSingle};
              form.Controls.Add(new System.Windows.Forms.Label{Text="查找(D)       替换(P)",Left=22,Top=18,Width=345});
              form.Controls.Add(new System.Windows.Forms.Label{Text="查找内容(N):",Left=20,Top=74,Width=104});
              form.Controls.Add(box);
              form.Controls.Add(new System.Windows.Forms.Label{Text="范围    工作簿        搜索    按行",Left=20,Top=112,Width=380});
              form.Controls.Add(new System.Windows.Forms.Button{Text="查找全部",Left=180,Top=147,Width=109,Height=37});
              form.Controls.Add(new System.Windows.Forms.Button{Text="查找下一个",Left=305,Top=147,Width=122,Height=37});
              using(var bitmap=new System.Drawing.Bitmap(form.Width,form.Height)){
                form.DrawToBitmap(bitmap,new System.Drawing.Rectangle(0,0,bitmap.Width,bitmap.Height));
                jpg=WindowShot.Encode(bitmap);
              }
            }
          }else if(!string.IsNullOrEmpty(image)){
            using(var pixels=new System.Drawing.Bitmap(image))jpg=WindowShot.Encode(pixels);
          }
          Console.WriteLine("Role "+role+" image="+(jpg!=null)+" prompt="+question);
          var request=new Discussion{CanChoose=true,CanDescribe=true};
          var watch=System.Diagnostics.Stopwatch.StartNew();
          using(var limit=new CancellationTokenSource(104000)){
            string result=await panel.CombinedProbe(request,source,question,role,jpg,limit.Token);
            Console.WriteLine("Model elapsed ms "+watch.ElapsedMilliseconds);
            Console.WriteLine("Response "+result);
            Console.WriteLine("Chat "+(request.Explanation??request).Answer);
            Assert(request.Explanation!=null&&request.Explanation.Answer.Length>0&&
              (result.StartsWith("~#\t")||result.StartsWith("~@\t")||result.StartsWith("+@\t")),"Combined demo: insertable result and explanation");
            var before=Native.GetForegroundWindow();
            var wire=await panel.DeliverChat(request,result,limit.Token);
            var room=panel.CurrentDemoWindow();
            Assert(room!=null&&room.View.IsVisible&&!room.View.IsActive&&before==Native.GetForegroundWindow()&&wire==result,
              "Combined demo: explanation window keeps focus and original response");
            room.View.UpdateLayout();
            ChatSnap(room.View,"Combined");
            File.WriteAllText(Path.Combine(where,"combined-wire.txt"),wire,System.Text.Encoding.Unicode);
            room.View.Close();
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
