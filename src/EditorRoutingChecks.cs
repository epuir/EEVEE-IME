#if CHECK
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Draft=EeveeIme.BlenderPreview.Draft;

namespace EeveeIme {
  internal partial class PanelApp {
    internal async Task<string> EditorProbe(string app,string request,uint pid=0,bool capture=false,FieldKind field=FieldKind.Text,
        bool valid=true,bool chatOnly=false,bool independent=false,string hint=null,int window=42){
      var was=writingShot;
      try{
        writingShot=capture;
        var target=new Native.Target{App=app,Process=pid,Window=(IntPtr)window,Focus=(IntPtr)window,Field=field,EditorHint=hint};
        var origin=WindowShot.TestSheetSource(target,()=>valid,false);
        var turn=new Discussion{CanChoose=true,Force=chatOnly};
        var result=await WriteFromPrompt("i\t"+request.Replace('\t','\v')+"\t\ts",CancellationToken.None,
          capture?origin:null,appName:app,field:field,chat:turn,nativeText:!independent,longText:!independent,
          directText:independent?request:null,editorOrigin:origin);
        if(result==Discussion.Opened)return "chat:"+turn.Answer;
        return await DeliverChat(turn,result,CancellationToken.None);
      }finally{writingShot=was;}
    }
  }
  internal static partial class Checks {
    static async Task CheckEditorRouting(ModelService model){
      const string app="blender.exe",tag="[[EEVEE_INPUT:BLENDER]]\n",unknown="sample-editor.exe";
      const string task="帮我做一个有屋顶的小屋",cube="import bpy\nbpy.ops.mesh.primitive_cube_add(size=2)";
      Assert(InputPlan.EditorHint("private.file","Scintilla",false)=="代码编辑器"&&
        InputPlan.EditorHint("formulaBar","",false)=="公式栏"&&InputPlan.EditorHint("personal","",false)==null,
        "Editor: only descriptive control hints, no arbitrary element names");
      Assert(InputPlan.Read("一个名称")==null&&InputPlan.Read("[[EEVEE_FIELD:物体名]]\n山顶小屋")==null&&
        InputPlan.Read("[[EEVEE_FIELD:代码]]\nimport bpy\npass").Kind=="PREVIEW",
        "Editor: single fields unchanged, old multiline field protocol recovered");
      Assert(InputPlan.Read("[[EEVEE_INPUT:CODE]]\r\n```python\r\n  print('hi')\r\n```").Body=="  print('hi')",
        "Editor: strip only the outer fence, preserve leading spaces");
      Assert(!BlenderCommand.Modeling("请解释如何建模")&&!BlenderCommand.Modeling("帮我给这个模型起名")&&
        !BlenderCommand.Repair("这个脚本报错了，为什么")&&BlenderCommand.Modeling(task)&&BlenderCommand.Repair("帮我修复脚本"),
        "Blender: names and questions stay separate from modeling and repairs");
      const string old="小屋玩具\n在 Blender 文本编辑器中按 Alt + P 运行\n自动生成模型、材质和灯光";
      Assert(BlenderCommand.WantsScript(null,old,"小屋图片",false)&&
        !BlenderCommand.WantsScript(null,old,"解释这个建模教程",false),
        "Blender: recover prose about Alt-P for a short request without turning a tutorial into code");
      Assert(BlenderCommand.Body("说明\n```python\n"+cube+"\n```\n步骤")==cube&&
        BlenderCommand.Body("```python\nx\n```\n```python\ny\n```").Contains("```"),
        "Blender: a single fenced script is recoverable, multiple fragments are not silently merged");
      string role=null,input=null,response=null,second=null,kept=null;
      byte[] image=null;
      int calls=0;
      Draft preview=null;
      Func<Draft,string,CancellationToken,Task<Draft>> retry=null;
      var previous=panel.TestLongResult;
      try{
        panel.TestLongResult=(body,notice)=>kept=body;
        panel.TestBlenderResult=(draft,fix)=>{preview=draft;retry=fix;};
        model.TestCodex=(r,t,frame,token,progress)=>{
          role=r;input=t;image=frame;calls++;
          if(second=="throw"&&calls>1)throw new TimeoutException();
          return Task.FromResult(calls>1&&second!=null?second:response);
        };
        response="[[EEVEE_INPUT:CODE]]\nfunction build() {\n    return 4;\n}";
        var result=await panel.EditorProbe(unknown,"把这里补上",capture:true);
        Assert(result=="+\tfunction build() {\n    return 4;\n}"&&role.Contains(InputPlan.Rules)&&!role.Contains(BlenderCommand.Rules)&&image!=null,
          "Editor: unknown application supports AI-chosen code, with preserved line breaks "+result);
        response="[[EEVEE_INPUT:FORMULA]]\n=SUM(A1:A5)";
        Assert(await panel.EditorProbe(unknown,"算一下总数",hint:"公式栏")=="+\t=SUM(A1:A5)"&&role.Contains("类型提示为公式栏"),
          "Editor: infer formula in an unknown app, no hard-coded host");
        response="[[EEVEE_INPUT:TABLE]]\n甲\t乙\n1\t2";
        await panel.EditorProbe(unknown,"两列数据",independent:true);
        Assert(kept=="甲\t乙\n1\t2","Editor: preview TSV without misinterpreting tabs as protocol data");
        response="[[EEVEE_INPUT:PREVIEW]]\n我还不能确定位置";
        await panel.EditorProbe(unknown,"这里需要什么");
        Assert(kept=="我还不能确定位置","Editor: no write when the model is unsure");
        response="[[EEVEE_INPUT:CODE]]\n"+cube;
        await panel.EditorProbe(unknown,"给我代码");
        Assert(kept==cube&&preview==null,"Editor: no confirmed editor, preserve script without implicit Blender rights");
        response="[[EEVEE_INPUT:CODE]]\n"+new string('x',24000);
        var longWire=await panel.EditorProbe(unknown,"把文件写完",hint:"代码编辑器");
        Assert(longWire.Length==24002&&LongReply.BodyStart(longWire,false)==2,
          "Editor: code reaches normal long reply instead of short candidate parser");
        response="42";
        Assert((await panel.EditorProbe(app,"给我数值",field:FieldKind.Number)).EndsWith("42")&&!role.Contains(InputPlan.Rules),
          "Editor: number field wins over Blender");
        calls=0;
        Assert((await panel.EditorProbe(app,task,field:FieldKind.Protected)).StartsWith("!\t")&&
          (await panel.EditorProbe(app,task,valid:false)).StartsWith("!\t")&&calls==0,"Editor: no submission from protected or stale targets");
        response="说明它的结构。";
        Assert((await panel.EditorProbe(app,task,chatOnly:true)).StartsWith("chat:")&&!role.Contains(InputPlan.Rules)&&preview==null,
          "Editor: explicit chat is never transformed into a script");
        response="[[EEVEE_FIELD:物体名称]]\n山顶小屋";
        Assert((await panel.EditorProbe(app,"帮我给模型起个名称",capture:true)).EndsWith("山顶小屋")&&preview==null,
          "Blender: a naming field in the same app still uses scalar processing");
        response=tag+cube;
        Assert(await panel.EditorProbe(app,task)==Discussion.Opened&&preview?.Code==cube&&preview.Error!=null,
          "Blender: missing interpreter preserves the entire source without granting paste");
        uint pid=0;
        foreach(var host in Process.GetProcessesByName("blender"))
          using(host)if(BlenderPython.Find((uint)host.Id)!=null)pid=(uint)host.Id;
        if(pid==0){Console.WriteLine("SKIP Blender routing with installed Python");return;}
        var large="import bpy\n# "+new string('中',50000)+"\ndef run():\n\tbpy.ops.mesh.primitive_cube_add()\nrun()";
        response=tag+large;calls=0;
        Assert(await panel.EditorProbe(app,"照着这个来一份",pid,true)==Discussion.Opened&&preview?.Code==large&&preview.Error==null&&
          calls==1&&image!=null&&role.Contains(BlenderCommand.Rules)&&role.Contains(BlenderCommand.Version(BlenderPython.Find(pid))),
          "Blender: screenshot, version, semantic routing and 50k Python preview preserving tabs");
        const string traceback="Traceback (most recent call last)\nAttributeError: missing slot";
        response=cube;
        var fixedDraft=await retry(preview,traceback,CancellationToken.None);
        Assert(fixedDraft.Error==null&&fixedDraft.Code==cube&&input.Contains(traceback)&&input.Contains("run()")&&image==null&&
          model.TestDocuments!=null,"Blender: preview repair sends complete script as long material, no new screenshot");
        response=tag+cube;
        await panel.EditorProbe(app,"帮我修复脚本\n"+traceback,pid,capture:true);
        Assert(input.Contains(traceback)&&input.Contains("run()")&&preview.Code==cube&&image!=null,
          "Blender: same-window explicit repair recalls the last script");
        response=CommandField.AskTag+"请提供脚本和错误？";
        await panel.EditorProbe(app,"帮我修复脚本",pid,window:43);
        Assert(!input.Contains("primitive_cube")&&!input.Contains("同窗口最近脚本"),
          "Blender: a different window never sees the previous draft");
        response="建模实例\n在 Blender 文本编辑器按 Alt + P 运行\n自动生成模型";
        calls=0;second=cube;
        Assert(await panel.EditorProbe(app,task,pid,true)==Discussion.Opened&&preview.Error==null&&calls==2&&
          input.Contains("建模实例")&&input.Contains(task),"Blender: prose-only response retried once, never pasted");
        response=tag+"import bpy\nbpy.ops.mesh.primitive_cube_add(";calls=0;second="throw";
        Assert(await panel.EditorProbe(app,task,pid,independent:true)==Discussion.Opened&&preview.Error.Contains("第 2 行")&&
          preview.Code.EndsWith("(")&&calls==2,"Blender: failed repair preserves original and line number");
        response=tag+cube;calls=0;second=null;
        Assert(await panel.EditorProbe(app,task,pid,independent:true)==Discussion.Opened&&preview.Error==null&&calls==1,
          "Blender: independent panel and native card share the same syntax gate");
      }finally{model.TestCodex=null;panel.TestBlenderResult=null;panel.TestLongResult=previous;}
    }
  }
}
#endif
