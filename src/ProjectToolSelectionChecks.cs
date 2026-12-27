#if CHECK
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace EeveeIme {
  internal static partial class Checks {
    static void CheckProjectToolSelection(){
      bool valid=true;
      TaskHint Sample(string title,bool other){
        string root=null;
        DemoAgent(false,(client,config)=>root=client,secondAuthor:other);
        if(other)File.WriteAllText(Path.Combine(root,"BadgeShop.ts"),"export const weeklyLimit = 47;");
        var context=new ProjectContext(new[]{new ProjectLink{Path=root,Folder=true}});
        return new TaskHint(title,"",()=>!other||valid,context,title){
          ProjectPreferred=!other,Work=full=>"PRIVATE_WORK"
        };
      }
      var first=Sample("第一套",false);
      var second=Sample("第二套",true);
      int picks=0;
      string Pick(string name,GitIdentity.Choice[] authors,CancellationToken ct){
        var expected=++picks==1?"ExampleTester":"SecondTester";
        return authors.Single(row=>row.Author==expected).Author;
      }
      var agent=new ProjectContext.Agent(new[]{first,second},Pick){IncludeSelectedWork=true};
      bool Denied(string tool,params string[] args){
        var request=new Dictionary<string,object>();
        for(int i=0;i<args.Length;i+=2)request.Add(args[i],args[i+1]);
        return !agent.Call(tool,request,CancellationToken.None).Ok;
      }
      string role="",input="检查这两套的区别";
      agent.AttachProjects(ref role,ref input);
      Assert(input.Contains(first.Title)&&input.Contains(second.Title)&&input.Contains("\"关联\":true")&&
        !input.Contains(folder)&&!input.Contains("PRIVATE_WORK")&&agent.SelectedProjects.Length==0,
        "Library exposes names, optional preferences and labels only");
      string left=Invoke(agent,"project_sources","project","p1","mode","compare");
      Assert(left.Contains("r1p1")&&!left.Contains("PRIVATE_WORK")&&
        Invoke(agent,"find_files","name","BadgeShop").Contains("f1p1")&&
        Invoke(agent,"read_file","file","f1p1").Contains("23;")&&
        Invoke(agent,"find_files","name","Test_Sprite").Contains("a1p1")&&
        Invoke(agent,"git_log","author","?").Contains("c1p1")&&picks==1,
        "First project issues its own source, text, art and Git handles without including private work");
      Assert(Denied("find_files","project","p2","mode","compare","name","BadgeShop")&&
        Denied("project_sources","project","p3","mode","compare")&&agent.SelectedProject==first,
        "Only project_sources may switch to an offered project");
      Assert(Invoke(agent,"project_sources","project","p2","mode","compare").Contains("r1p2")&&
        Denied("find_files","source","r1p1","name","BadgeShop")&&
        Invoke(agent,"find_files","name","BadgeShop").Contains("f1p2")&&
        Denied("read_file","file","f1p1")&&Denied("cocos_assets","file","a1p1")&&
        Invoke(agent,"read_file","file","f1p2").Contains("47;")&&
        !agent.ChoiceEvidence(new[]{"weeklyLimit"}).Contains("23;"),
        "Same names in separate repositories cannot collide or import candidates across projects");
      Assert(Invoke(agent,"git_log","author","?").Contains("SecondTester")&&picks==2&&
        Denied("git_commit","commit","c1p1")&&
        Invoke(agent,"project_sources","project","p1","mode","compare").Contains("r1p1")&&
        Invoke(agent,"git_log","author","?").Contains("ExampleTester")&&picks==2&&
        Invoke(agent,"read_file","file","f1p1").Contains("23;")&&
        agent.SelectedProject==first&&agent.SelectedProjects.SequenceEqual(new[]{first,second}),
        "Revisiting a project restores only its own handles and Git account resolution");
      valid=false;
      bool expired=false;
      try{Invoke(agent,"read_file","file","f1p1");}
      catch(InvalidOperationException e){expired=e.Message==CodexText.Changed;}
      Assert(!agent.Available&&expired,"Revoking any project invalidates the comparison without returning more evidence");
    }
  }
}
#endif
