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
          appName:app,owner:"nested-owner",field:field,fieldKey:"nested-field",chat:room,nativeText:true,nested:nested);
      }finally{taskBook=oldBook;profile=oldProfile;service=oldModel;writingShot=oldShots;}
    }
  }

  internal static partial class Checks {
    static async Task CheckNested(){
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
          book.Bind(book.Snapshot().Active,new[]{root},true),"Nested: private project fixture");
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
      }
    }
  }
}
#endif
