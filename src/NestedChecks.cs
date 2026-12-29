#if CHECK
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal partial class PanelApp {
    // Supply a private task book and mock model even when the normal checks
    // run before the Codex settings tests. No user profile is saved.
    internal async Task<string> TestNested(ModelService model,TaskBook book,NestedCommand nested,string prompt,
        string app,FieldKind field,WindowShot frame,Discussion room,bool shots){
      var oldBook=taskBook;var oldProfile=profile;var oldModel=service;bool oldShots=writingShot;
      try{
        taskBook=book;profile=ModelProfile.Preset(4);service=model;writingShot=shots;
        return await WriteFromPrompt("i\t"+prompt+"\t\ts",CancellationToken.None,frame,
          appName:app,owner:"nested-owner",field:field,fieldKey:"nested-field",chat:room,nativeText:true,nested:nested,longText:true);
      }finally{taskBook=oldBook;profile=oldProfile;service=oldModel;writingShot=oldShots;}
    }
  }

  internal static partial class Checks {
    static async Task CheckNested(){
      CheckLongReplies();
      const string plain="i3\t改写这段话\t\ts\t\td\t1\t2";
      const string image="i3+\t补充中间的内容\t\ts\t\td\t1\t2";
      const string start="i~n\t";
      string wire=plain;
      Assert(NestedCommand.Unwrap(ref wire,out var none)&&none==null&&wire==plain,"Nested: legacy request remains unchanged");
      string focused=image.Replace("i3+","i4+")+"\t100,100,200,200";
      wire=start+"C\f\t"+focused;
      Assert(NestedCommand.Unwrap(ref wire,out var blank)&&blank!=null&&wire==focused,"Nested: empty parent and original focus coordinates");
      wire=start+"S原始选区\v第二列\t"+plain;
      Assert(NestedCommand.Unwrap(ref wire,out var selection)&&selection!=null&&wire==plain,"Nested: selection is separate from instruction and spelling");
      wire=start+"C左边文字\f右边文字\t"+image;
      Assert(NestedCommand.Unwrap(ref wire,out var context)&&context!=null&&wire==image,"Nested: surrounding text is separate from screenshot metadata");
      string edge=new string('字',240);
      wire=start+"C"+edge+"\f"+edge+"\t"+plain;
      Assert(NestedCommand.Unwrap(ref wire,out _)&&wire==plain,"Nested: allow exactly 240 units on each side");
      foreach(var invalid in new[]{start+"S正文\t"+plain.Replace("\ts\t\t","\ts\t"+Guid.NewGuid().ToString("N")+"\t"),
        start+"S正文\ti~m\t"+plain+"\tS宿主文本",start+"S正文\tif\t"+plain,start+"S正文\t"+start+"S正文\t"+plain,
        start+"S选中\f伪造\t"+plain,start+"S选中\u0001文字\t"+plain,start+"C缺少边界\t"+plain,
        start+"S\t"+plain,start+"C"+edge+"多\f\t"+plain,start+"C\f"+edge+"多\t"+plain,
        start+"C多个\f边界\f\t"+plain,start+"X未知\t"+plain}){
        wire=invalid;
        Assert(!NestedCommand.Unwrap(ref wire,out _),"Nested: reject invalid context or wrapped command");
      }

      const string app="code.exe",title="嵌套示例项目";
      string dir=Path.Combine(folder,"nested");
      string root=Directory.CreateDirectory(Path.Combine(dir,"client")).FullName;
      File.WriteAllText(Path.Combine(root,"DraftOrchard.ts"),"export const harvest = 42;");
      using(var model=new ModelService())
      using(var book=new TaskBook(dir,null)){
        Assert(book.ConfigureTopics(true,true,true)&&book.Apps(new[]{app,"msedge.exe"})&&book.Create(title)&&
          LinkSample(book,book.Snapshot().Active,new[]{root},true),"Nested: private project fixture");
        var task=book.Hint(app);
        int calls=0,captures=0;bool found=false;
        string sent="",answer="新写法";byte[] jpeg=null;
        var pixels=new byte[]{255,216,255,217};
        WindowShot Frame(string name,bool current=true)=>WindowShot.ForTest(name,()=>current,()=>{captures++;return pixels;});
        model.TestCodex=(role,input,photo,ct,progress)=>{
          ++calls;sent=input;jpeg=photo;
          if(calls==2&&model.TestAgent!=null)
            found=Invoke(model.TestAgent,"find_files","name","DraftOrchard").Contains("DraftOrchard.ts");
          return Task.FromResult(answer);
        };
        var room=new Discussion{CanChoose=true,CanDescribe=true};
        string result=await panel.TestNested(model,book,selection,"改写这段话",app,FieldKind.Number,null,room,false);
        Assert(result=="+\t新写法"&&calls==1&&sent.Contains("原始选区")&&sent.Contains("第二列")&&
          sent.Contains("改写这段话")&&jpeg==null&&!room.Open&&room.Explanation==null,
          "Nested: selected text is rewritten for the parent draft even in a numeric host");
        answer=CommandChoice.Tag+"\n山林"+CommandChoice.InfoTag+"适合写景\n花园"+CommandChoice.InfoTag+"适合日常\n果园"+CommandChoice.InfoTag+"适合秋天";
        result=await panel.TestNested(model,book,context,"补充中间的内容",app,FieldKind.Text,Frame(app),room,true);
        Assert(calls==2&&captures==1&&jpeg==pixels&&sent.Contains("左边文字")&&sent.Contains("右边文字")&&!sent.Contains("原始选区"),
          "Nested: one synthetic frame plus this draft's immediate context only");
        var cols=result.Split('\t');
        Assert(cols.Length==12&&cols[0]=="~#"&&cols[1]==""&&cols[4]=="山林"&&cols[5]=="适合写景"&&
          cols[7]=="花园"&&cols[10]=="果园"&&!room.Open&&room.Explanation==null,
          "Nested: separate candidate values and descriptions without a saved turn or a chat");
        Assert(found,"Nested: read-only search reaches the bound project");
        answer="英语练习";
        result=await panel.TestNested(model,book,context,"起一个标题","msedge.exe",FieldKind.Address,Frame("msedge.exe"),room,true);
        Assert(result=="+\t英语练习"&&calls==3&&captures==1&&jpeg==null&&sent.Contains("起一个标题")&&!sent.Contains("左边文字")&&
          !sent.Contains("右边文字")&&!sent.Contains(title)&&model.TestAgent==null,
          "Nested: address bar excludes the project, draft context and screenshot");
        result=await panel.TestNested(model,book,selection,"换一个标题","msedge.exe",FieldKind.Address,null,room,false);
        Assert(result=="+\t英语练习"&&calls==4&&sent.Contains("原始选区")&&!sent.Contains(title)&&model.TestAgent==null,
          "Nested: an explicitly selected parent draft fragment is still usable in the address bar");
        result=await panel.TestNested(model,book,context,"补充一句",app,FieldKind.Protected,Frame(app),room,true);
        Assert(result.StartsWith("!")&&calls==4&&captures==1,"Nested: protected fields never capture or send");
        result=await panel.TestNested(model,book,context,"补充一句",app,FieldKind.Text,Frame(app,false),room,true);
        Assert(result.StartsWith("!")&&calls==4&&captures==1,"Nested: invalid focus prevents capture and generation");
        foreach(var unexpected in new[]{FieldEdit.Delete+"\n原文",Discussion.Tag+"\n已分析"}){
          answer=unexpected;
          result=await panel.TestNested(model,book,selection,"写一句话",app,FieldKind.Text,null,room,false);
          Assert(result!=Discussion.Opened&&!result.StartsWith("!E\t")&&!result.Contains("[[EEVEE_")&&!room.Open&&room.Explanation==null,
            "Nested: unexpected model tags cannot trigger host edits or open chat");
        }
        Assert(!book.NeedsUpdate&&book.Snapshot().Active==task.Id&&book.Snapshot().Items.Count==1&&
          book.Dialogues.Read(task,"nested-owner","","内容")==""&&book.Dialogues.BeginField(task,"nested-owner","nested-field").Parent==null,
          "Nested: no automatic topic, conversation turn or stale field continuation");
        var oldViewer=panel.TestLongResult;
        string saved=null;
        panel.TestLongResult=(value,reason)=>saved=value;
        try{
          answer=new string('水',Writing.Limit-3)+"\n🌊";
          result=await panel.TestNested(model,book,context,"提供完整正文",app,FieldKind.Text,null,room,false);
          Assert(result=="+\t"+answer&&saved==null&&NestedLiveRoundTrip(result,out var count)&&count==26,
            "Nested: complete 200000-unit model reply survives the segmented transport");
          answer+="尾";
          result=await panel.TestNested(model,book,context,"提供完整正文",app,FieldKind.Text,null,room,false);
          Assert(result.StartsWith("!\t")&&saved==answer&&!room.Open,
            "Nested: 200001 units go to read-only recovery without returning a prefix or opening a chat");
          saved=null;
          model.TestCodex=(role,input,photo,ct,progress)=>Task.FromResult(IncompleteAnswer().Raw);
          result=await panel.TestNested(model,book,context,"提供完整正文",app,FieldKind.Text,null,room,false);
          Assert(result.StartsWith("!\t")&&saved=="未完成的正文"&&!room.Open,
            "Nested: only the final answer fragment is recoverable after a provider output cap");
          saved=null;
          answer=new string('甲',Writing.Limit-1)+"尾";
          model.TestCodex=(role,input,photo,ct,progress)=>Task.FromResult(answer);
          var rootRoom=new Discussion{CanChoose=true,CanDescribe=true};
          result=await panel.TestNested(model,book,null,"输出 Markdown 格式的正文",app,FieldKind.Text,null,rootRoom,false);
          int startAt=LongReply.BodyStart(result,false);
          Assert(startAt>0&&result.Substring(startAt)==answer&&saved==null&&!rootRoom.Open&&
            NestedLiveRoundTrip(result,out _),"Root text: model output reaches a negotiated long command card");
        }finally{panel.TestLongResult=oldViewer;}
      }
    }
    static CodexText.Answer IncompleteAnswer(){
      var reply=new CodexText.Answer("nested",keepFinal:true);
      void Feed(string method,CodexText.Notice data){
        data.threadId="nested";data.turnId="1";
        reply.Observe(new CodexText.Frame{method=method,@params=data});
      }
      Feed("item/started",new CodexText.Notice{item=new CodexText.Data{id="a",type="agentMessage",phase="final_answer"}});
      Feed("item/agentMessage/delta",new CodexText.Notice{itemId="other",delta="其他消息"});
      Feed("item/agentMessage/delta",new CodexText.Notice{itemId="a",delta="未完成的正文"});
      Feed("turn/completed",new CodexText.Notice{turn=new CodexText.Data{id="1",status="incomplete",finish_reason="max_output_tokens"}});
      return reply;
    }
    static void CheckLongReplies(){
      var large=new string('海',Writing.Limit);
      var wire="i~E3\t"+LongReply.Prefix+"i~n\tS"+large+"\ti3\t"+large+"\t\ts\t\td\t1\t2";
      Assert(wire.Length<=LongReply.MaxPacket&&ReasoningPolicy.Unwrap(ref wire,out var level)&&level==3&&
        LongReply.Unwrap(ref wire,out var support)&&support&&NestedCommand.Unwrap(ref wire,out var layer)&&layer!=null,
        "Nested: selected text and prompt each get 200000 independent units under the effort envelope");
      foreach(var outside in new[]{"i~V\t","it\t","i~z\t",LongReply.Prefix,"settings"}){
        wire=LongReply.Prefix+outside;
        Assert(!LongReply.Unwrap(ref wire,out _),"Long replies: reject unrelated envelope");
      }
      foreach(var n in new[]{8189,8190,8191,32000,199999,200000}){
        string body=new string('甲',7997)+"🐟\n"+new string('乙',n-8000);
        foreach(var header in new[]{"+\t","+@\t"+Guid.NewGuid().ToString("N")+"\t本输入框\t"}){
          wire=header+body;
          Assert(NestedLiveRoundTrip(wire,out int parts)&&(parts==1)==(wire.Length<=PanelApp.ReplyUnits),
            "Long replies: correct packet count and exact reassembly for "+n+" units");
          foreach(string part in LongReply.Frames(wire))new System.Text.UnicodeEncoding(false,false,true).GetBytes(part);
        }
      }
      int boundary=LongResultWindow.PageSize-1;
      foreach(var tail in new[]{"\r\n","🌊"}){
        string body=new string('字',boundary)+tail+large;
        int start=0;var joined=new System.Text.StringBuilder();
        while(start<body.Length){
          int end=LongResultWindow.PageEnd(body,start);
          if(end<=start||start==0&&end!=boundary)throw new Exception("invalid page boundary");
          joined.Append(body,start,end-start);start=end;
        }
        Assert(joined.ToString()==body,"Long replies: read-only pages retain line endings and Unicode");
      }
      Assert(Writing.Format(large,"保留 Markdown 格式",true)==large,"Root text: 200000-unit preview is valid");
    }
  }
}
#endif
