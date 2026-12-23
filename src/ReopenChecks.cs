#if CHECK
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckReopen(ModelService client){
      var original=panel.taskBook;
      var old=client.TestCodex;
      const string app="msedge.exe",keep="[[EEVEE_CONTINUE]]",fresh="[[EEVEE_NEW]]";
      var t=new Native.Target{Window=new IntPtr(11),Focus=new IntPtr(12),Process=20,App=app};
      string Key(int id)=>CommandField.FieldKey(t,FieldKind.Chat,new[]{42,17,id},false);
      string one=Key(1),two=Key(2);
      Assert(one!=null&&one==Key(1)&&one!=two&&CommandField.FieldKey(t,FieldKind.Text,null,false)==null&&
        CommandField.FieldKey(t,FieldKind.Protected,new[]{1},true)==null,"Reopen: distinct editors, protected and unknown controls");
      string edit=CommandField.FieldKey(t,FieldKind.Text,null,true);
      t.Focus=new IntPtr(13);
      Assert(edit!=null&&edit!=CommandField.FieldKey(t,FieldKind.Text,null,true)&&Key(1)!=one,"Reopen: separate native focus handles");
      t.Focus=t.Window;
      string url=CommandField.FieldKey(t,FieldKind.Address,null,false);
      Assert(url!=null&&CommandField.FieldKey(t,FieldKind.Chat,null,false)==null,"Reopen: identified address bar only");
      using(var book=new TaskBook(Path.Combine(folder,"reopen"),null,(r,d,c)=>Task.FromResult("1|示例|摘要"))){
        try{
          panel.taskBook=book;
          var log=book.Dialogues;
          var now=DateTime.UtcNow;
          log.FieldClock=()=>now;
          int calls=0;
          string seen="",role="",reply="书的目录";
          client.TestCodex=(r,input,image,ct,p)=>{calls++;role=r;seen=input;return Task.FromResult(reply);};
          Task<string> Ask(string question,string key,string parent="")=>panel.TestFollow(app,question,parent,field:FieldKind.Chat,fieldKey:key);
          var first=await Ask("数据库索引是什么",one);
          Assert(first.Contains("本输入框")&&!role.Contains(DialogueBook.ReopenRules),"Reopen: initial answer");
          reply=keep+"用目录快速定位";
          var detail=await Ask("能不能更清晰一点",one);
          Assert(calls==2&&detail.Contains("同框续问")&&!detail.Contains("[[EEVEE_")&&role.Contains(DialogueBook.ReopenRules)&&
            seen.Contains("同输入框上次问答")&&seen.Contains("数据库索引是什么")&&seen.Contains("书的目录"),"Reopen: one request with earlier question and answer");
          reply="其他框的答复";
          await Ask("新输入框",two);
          Assert(!seen.Contains("目录")&&!role.Contains(DialogueBook.ReopenRules),"Reopen: sibling field does not inherit");
          reply=fresh+"六十分钟";
          var changed=await Ask("一小时多长",one);
          Assert(seen.Contains("快速定位")&&!seen.Contains("其他框")&&changed.Contains("新话题")&&!changed.Contains("参考"),"Reopen: model picks fresh topic");
          reply=keep+"三千六百秒";
          await Ask("换算成秒",one);
          Assert(seen.Contains("六十分钟")&&!seen.Contains("目录"),"Reopen: fresh conversation excludes old chain");
          reply="指定回答的补充";
          await Ask("承接指定回答",one,first.Split('\t')[1]);
          Assert(seen.Contains("直接上文")&&seen.Contains("书的目录")&&!seen.Contains("六十分钟")&&!role.Contains(DialogueBook.ReopenRules),"Reopen: manual selection wins");
          reply=CommandField.AskTag+"希望看图文还是视频？";
          await panel.TestFollow(app,"帮我找陶艺教程",field:FieldKind.Address,fieldKey:url);
          reply=keep+CommandField.AskTag+"要哪种语言？";
          var clarify=await panel.TestFollow(app,"视频",field:FieldKind.Address,fieldKey:url);
          Assert(clarify.StartsWith("?@\t")&&clarify.Contains("\t网址 · 同框续问")&&!clarify.Contains("[[EEVEE_")&&
            seen.Contains("希望看图文还是视频")&&panel.LastLookup!=null&&panel.LastLookup.NavigationQuery==null&&
            panel.LastLookup.Accept("陶艺")&&!panel.LastLookup.Accept("图文"),"Reopen: clarification and guarded address search");
          reply=keep;
          Assert((await Ask("生成失败",one)).StartsWith("!"),"Reopen: reject empty tagged output");
          reply=keep+"继续";
          await Ask("然后呢",one);
          Assert(!seen.Contains("生成失败")&&seen.Contains("指定回答的补充"),"Reopen: failed generation leaves previous answer");
          now=now.AddMinutes(15);
          reply="重新开始";
          var after=await Ask("过期后",one);
          Assert(!seen.Contains("书的目录")&&!after.Contains("参考")&&!role.Contains(DialogueBook.ReopenRules),"Reopen: 15 minute expiry");
          DialogueBook.FieldVisit Start()=>log.BeginField(null,"101",one);
          string Add(DialogueBook.FieldVisit v,string q)=>log.Complete(null,app,"101",v.Parent??"",q,"测试","",CancellationToken.None,visit:v);
          var older=Start();
          var newer=Start();
          var latest=Add(newer,"先完成");
          Add(older,"晚到");
          Assert(Start().Parent==latest&&log.BeginField(null,"102",one).Parent==null&&
            log.BeginField(new TaskHint("任务","",()=>true,id:Guid.NewGuid().ToString("N")),"101",one).Parent==null,"Reopen: order, owner and task isolation");
          for(int i=0;i<8;i++)Add(Start(),"序列"+i);
          string prior=log.Read(null,"101",Start().Parent,"",automatic:true);
          Assert(prior.Contains("序列7")&&prior.Contains("序列2")&&!prior.Contains("序列1"),"Reopen: six recent turns");
          var pending=Start();
          log.ClearFields();
          Assert(Start().Parent==null&&!log.FieldValid(pending)&&(await Ask("之前的结果",one,latest)).StartsWith("!"),"Reopen: clear removes answers and invalidates pending requests");
        }finally{panel.taskBook=original;client.TestCodex=old;}
      }
    }
    static async Task<string[]> EditorIds(){
      // Exercise two actual UI Automation peers under a single HWND. Do not
      // activate the window, run a global focus search or inspect other apps.
      var first=new TextBox();
      var content=new StackPanel();
      content.Children.Add(first);content.Children.Add(new TextBox());
      var fixture=new Window{Content=content,ShowInTaskbar=false,ShowActivated=false,Opacity=0,Width=220,Height=120};
      fixture.Show();
      try{
        var handle=new WindowInteropHelper(fixture).Handle;
        var target=new Native.Target{Window=handle,Focus=handle,Process=(uint)Process.GetCurrentProcess().Id};
        Task<string[]> Inspect()=>Task.Run(()=>{
          var root=AutomationElement.FromHandle(handle);
          var edits=root.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Edit));
          if(edits.Count!=2)throw new InvalidOperationException("Unexpected accessibility tree");
          string Read(int index)=>CommandField.FieldKey(target,FieldKind.Chat,edits[index].GetRuntimeId(),false);
          return new[]{Read(0),Read(1)};
        });
        var before=await Inspect();
        first.Text="已修改";fixture.UpdateLayout();
        var after=await Inspect();
        Assert(before[0]!=null&&before[1]!=null&&before[0]!=before[1]&&before[0]==after[0]&&before[1]==after[1],
          "Windows UIA: two real editors isolated and stable after text changes");
        return after;
      }finally{fixture.Close();}
    }
    static int ReopenDemo(Application app){
      ModelProfile.Preset(4).Save(folder);
      panel=new PanelApp(folder,false);
      app.Dispatcher.BeginInvoke(new Action(async ()=>{
        int code=1;
        try{
          var controls=await EditorIds();
          async Task<string> Run(string question,FieldKind kind,string field){
            var watch=Stopwatch.StartNew();
            // Each call is a newly opened command, never an explicit follow-up.
            var raw=await panel.TestFollow("msedge.exe",question,field:kind,fieldKey:field);
            Console.WriteLine(kind+" "+watch.ElapsedMilliseconds+"ms "+question+" -> "+raw);
            var values=raw.Split('\t');
            Assert(values.Length==4&&!raw.Contains("[[EEVEE_"),"Reopened command preview");
            if(kind==FieldKind.Address&&values[0]=="+@")Assert(PublicSearch.PublicUrl(values[3])&&values[2].Contains("已联网"),"Verified address");
            return raw;
          }
          await Run("用一句话解释什么是数据库索引",FieldKind.Chat,controls[0]);
          var detail=await Run("能不能更清晰一点",FieldKind.Chat,controls[0]);
          var change=await Run("一小时是多少分钟",FieldKind.Chat,controls[0]);
          var another=await Run("一加一是多少",FieldKind.Chat,controls[1]);
          Assert(detail.Contains("同框续问")&&change.Contains("新话题")&&!another.Contains("参考"),"Same field continues, switches and isolates");
          if(Environment.GetEnvironmentVariable("EEVEE_NAV")=="1"){
            await Run("帮我找一个学习 Python 编程的中文教程",FieldKind.Address,"url");
            var simpler=await Run("能不能更基础一点",FieldKind.Address,"url");
            var unrelated=await Run("去宜家中国官网",FieldKind.Address,"url");
            Assert(simpler.Contains("同框续问")&&unrelated.Contains("新话题"),"Address continuity and topic switch");
          }
          code=0;
        }catch(Exception e){Console.WriteLine(e);}
        finally{panel.Window.Close();app.Shutdown(code);}
      }));
      return app.Run();
    }
  }
}
#endif
