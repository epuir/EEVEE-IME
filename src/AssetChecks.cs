#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Diagnostics;
using System.Web.Script.Serialization;

namespace EeveeIme {
  internal static partial class Checks {
    static ProjectContext CheckCocosAssets(){
      string parent=Path.Combine(folder,Guid.NewGuid().ToString("N"));
      string root=Directory.CreateDirectory(Path.Combine(parent,"demo","client")).FullName;
      string other=Directory.CreateDirectory(Path.Combine(parent,"other","client")).FullName;
      string art=Directory.CreateDirectory(Path.Combine(root,"art")).FullName;
      var serializer=new JavaScriptSerializer();
      void Save(string path,object value)=>File.WriteAllText(path,serializer.Serialize(value));
      const string id="c0243df5-9e1e-406f-8e8a-f68c6209a7f9",texture="2325db20-b4ee-453d-bde3-a28cac092944";
      string path=Path.Combine(root,"Lantern.prefab");
      // Deliberately place the link past the normal excerpt limit.
      Save(path,new object[]{
        new{__type__="cc.Prefab",filler=new string('x',220000)},
        new{__type__="cc.Node",_name="Lantern",_parent=(object)null},
        new{__type__="cc.Node",_name="Sparkle@",_parent=new{__id__=1}},
        new{__type__="sp.Skeleton",node=new{__id__=2},_skeletonData=new{__uuid__=id,__expectedType__="sp.SkeletonData"}},
        new{__type__="cc.Node",_name="Lamp",_parent=new{__id__=2}},
        new{__type__="cc.Sprite",node=new{__id__=4},_spriteFrame=new{__uuid__=texture+"@f9941",__expectedType__="cc.SpriteFrame"}}
      });
      void Meta(string file,string uuid){
        Save(file+".meta",new{uuid,importer="spine-data",userData="private-marker"});
      }
      string skeleton=Path.Combine(art,"Festival.json");
      Save(skeleton,new{skeleton=new{spine="3.8"},animations=new{Open=new{},Close=new{}},bones=new[]{"NotAnAnimation"}});
      Meta(skeleton,id);
      File.WriteAllText(Path.Combine(art,"Festival.atlas"),"LanternPage.png\nsize: 64,64\n\n../other.png\n");
      string image=Path.Combine(art,"LanternPage.png");
      File.WriteAllText(image,"not-public-content");
      Save(image+".meta",new{uuid=texture,subMetas=new{sprite=new{uuid=texture+"@f9941"}}});
      string broken=Path.Combine(art,"Broken.skel");
      File.WriteAllBytes(broken,new byte[]{1,7,51,46,56,46,57,57,4,101,110,100});
      string duplicate=Path.Combine(other,"Unrelated.skel");
      File.WriteAllText(duplicate,"not-public-content");Meta(duplicate,id);
      File.Copy(path,Path.Combine(other,"Lantern.prefab"));
      var project=new ProjectContext(new[]{new ProjectLink{Path=root,Folder=true},new ProjectLink{Path=other,Folder=true}});
      var agent=new ProjectContext.Agent(project);
      var ambiguous=Invoke(agent,"cocos_assets","name","Lantern.prefab");
      Assert(ambiguous.Contains("demo/client")&&ambiguous.Contains("other/client")&&!ambiguous.Contains("dependencies"),
        "Cocos: same filename across bindings needs disambiguation");
      var trace=Invoke(agent,"cocos_assets","source","r1","name","Lantern","node","Sparkle");
      Assert(trace.Contains("Lantern/Sparkle@")&&trace.Contains("art/Festival.json")&&trace.Contains("art/Festival.atlas")&&
        trace.Contains("art/LanternPage.png")&&trace.Contains("Open")&&trace.Contains("Close")&&trace.Contains("\"total\":1")&&
        !trace.Contains("NotAnAnimation")&&!trace.Contains("Unrelated")&&!trace.Contains("private-marker")&&!trace.Contains(parent)&&
        !trace.Contains("other.png"),"Cocos: node to skeleton, distinct animation names and atlas pages within the binding");
      var sprite=Invoke(agent,"cocos_assets","name","Lantern.prefab","source","r1","component","Sprite");
      Assert(sprite.Contains(texture+"@f9941")&&sprite.Contains("art/LanternPage.png")&&!sprite.Contains("not-public-content"),
        "Cocos: exact sub-asset UUID resolves an image without exposing its bytes");
      var files=Invoke(agent,"find_files","name","LanternPage.png");
      Assert(files.Contains("art/LanternPage.png")&&files.Contains("\"asset\":\"a1\"")&&!files.Contains("not-public-content")&&
        !agent.Call("read_file",new Dictionary<string,object>{{"file","a1"}},CancellationToken.None).Ok,
        "Cocos: a binary asset handle cannot read raw text");
      var compact=Invoke(agent,"cocos_assets","uuid","c0JD31nh5Ab46K9oxiCaf5","source","r1");
      Assert(compact.Contains(id)&&compact.Contains("Festival.json"),"Cocos: compact UUID and canonical metadata");
      var lookup=Invoke(agent,"cocos_assets","uuid",id,"source","r2");
      Assert(lookup.Contains("Unrelated.skel")&&!lookup.Contains("Festival")&&!lookup.Contains("not-public-content"),
        "Cocos: UUID lookups respect the source");
      Assert(!agent.Call("cocos_assets",new Dictionary<string,object>{{"file","../../Lantern.prefab"}},CancellationToken.None).Ok&&
        !agent.Call("cocos_assets",new Dictionary<string,object>{{"uuid","../art/Festival.json"}},CancellationToken.None).Ok&&
        !Invoke(agent,"find_files","name",".meta").Contains("private-marker"),"Cocos: reject raw paths and exclude metadata from document access");
      var reverse=Invoke(agent,"spine_animations","animation","close","source","r1");
      Assert(reverse.Contains("Festival.json")&&reverse.Contains("Close")&&!reverse.Contains("Broken.skel"),
        "Cocos: search by actual animation with original case");
      Assert(Invoke(agent,"cocos_assets","name","Broken.skel","source","r1").Contains("\"animations\":null"),
        "Cocos: truncated binary yields no guessed animation");
      var single=new ProjectContext.Agent(new ProjectContext(new[]{new ProjectLink{Path=path}}));
      var unbound=Invoke(single,"cocos_assets","name","Lantern.prefab","node","Sparkle");
      Assert(unbound.Contains("\"matchCount\":0")&&!unbound.Contains("Festival.json"),
        "Cocos: binding a single prefab grants no sibling access");
      var data=new List<byte>{1,7,51,46,56,46,57,57};
      data.AddRange(new byte[16+1+9]); // bounds, nonessential flag and empty tables
      data.Add(2);
      foreach(var clip in new[]{"Fade","End"}){
        data.Add((byte)(clip.Length+1));data.AddRange(System.Text.Encoding.UTF8.GetBytes(clip));data.AddRange(new byte[8]);
      }
      Assert(new SpineNames(data.ToArray(),CancellationToken.None).Read().SequenceEqual(new[]{"Fade","End"}),
        "Cocos: binary timeline sections decoded to exact EOF");
      var cancellation=new CancellationTokenSource();cancellation.Cancel();
      try{new SpineNames(data.ToArray(),cancellation.Token).Read();throw new Exception("Cancellation ignored");}
      catch(OperationCanceledException){Assert(true,"Cocos: cancelled animation scan stops");}
      return project;
    }

    // Opt-in end-to-end Codex test with synthetic data only.
    static async System.Threading.Tasks.Task<int> AssetDemo(){
      var agent=new ProjectContext.Agent(CheckCocosAssets());
      using(var worker=new CodexText()){
        var timer=Stopwatch.StartNew();
        try{
          var reply=await worker.Generate(ProjectContext.Agent.Instructions,
            "上轮答复：demo/client 的 Lantern.prefab 中，Sparkle@ 节点负责收尾动画，没找到同名美术文件。\n用户追问：能直接查到美术资源吗？给我骨骼文件、图集实际引用的贴图和动画名。",
            null,CancellationToken.None,agent:agent).ConfigureAwait(false);
          Console.WriteLine(reply);
          return agent.Trace.Contains("cocos_assets")&&new[]{"Festival.json","LanternPage.png","Open","Close"}.All(reply.Contains)?0:3;
        }finally{Console.WriteLine(timer.ElapsedMilliseconds+" ms "+string.Join(" ",agent.Trace));}
      }
    }
    static int ProbeAssets(){
      var paths=Environment.GetEnvironmentVariable("EEVEE_ASSET_ROOTS").Split('|');
      var project=new ProjectContext(paths.Select(path=>new ProjectLink{Path=Path.GetFullPath(path),Folder=true}));
      var agent=new ProjectContext.Agent(project);
      var t=Stopwatch.StartNew();
      string Query(string tool,params string[] args){
        var result=Invoke(agent,tool,args);
        Console.WriteLine(t.ElapsedMilliseconds+"ms "+tool+" "+result);t.Restart();
        return result;
      }
      string name=Environment.GetEnvironmentVariable("EEVEE_ASSET_FILE");
      string node=Environment.GetEnvironmentVariable("EEVEE_ASSET_NODE")??"";
      Query("find_files","name",name);
      var data=Query("cocos_assets","source","r1","name",name,"node",node);
      agent=new ProjectContext.Agent(project);
      Query("cocos_assets","name",name,"source","r1","node",node);
      string uuid=Environment.GetEnvironmentVariable("EEVEE_ASSET_UUID");
      if(!string.IsNullOrEmpty(uuid))Query("cocos_assets","source","r1","uuid",uuid);
      string clip=Environment.GetEnvironmentVariable("EEVEE_ASSET_ANIMATION");
      if(!string.IsNullOrEmpty(clip))Query("spine_animations","source","r1","animation",clip,"name",Environment.GetEnvironmentVariable("EEVEE_ASSET_FOLDER")??"");
      return data.Contains("\"matchCount\":1")?0:1;
    }
  }
}
#endif
