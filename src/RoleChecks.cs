#if CHECK
using System;
using System.IO;
using System.Net;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal partial class PanelApp {
    internal bool RoleUiRoundTrip(int id,int helper){
      void Press(string name)=>Get<System.Windows.Controls.Button>(name).RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
      Press("NavAI");
      providers.SelectedIndex=Array.IndexOf(ModelProfile.Providers,id);
      var row=partnerRows.Single(r=>r.Role==ModelRole.Review);
      var dev=partnerRows.Single(r=>r.Role==ModelRole.Team);
      if(row.Choice.Id!=helper||row.Model.Text!="judge"||row.Allow.IsChecked!=true||
        dev.Choice.Id!=id||dev.Model.Text!="developer"||dev.Allow.IsChecked!=true||
        ReaderSelection.Id!=id||visionVariant.Text!="eyes"||ReaderApproval.IsChecked!=true)return false;
      row.Model.Text="judge-2";
      if(row.Allow.IsChecked==true)return false;
      Press("SaveModel");
      if(!Label("ProfileStatus").Text.Contains("授权"))return false;
      row.Allow.IsChecked=true;
      Press("SaveModel");
      var saved=ProviderSettings.Load(settingsFolder,id);
      if(ProviderSettings.Resolve(saved,ModelRole.Review)?.Model!="judge-2"||
        ProviderSettings.Resolve(saved,ModelRole.Team)?.Model!="developer"||
        ProviderSettings.ResolveVision(saved)?.Model!="eyes")return false;
      Press("NavAI");
      if(row.Choice.Id!=helper||row.Allow.IsChecked!=true||row.Model.Text!="judge-2")return false;
      Get<System.Windows.Controls.PasswordBox>("ApiKey").Password="new-fixture-key";
      return row.Choice.Id==-1&&dev.Choice.Id==-1&&ReaderSelection.Id==-1&&
        row.Allow.IsChecked!=true&&ReaderApproval.IsChecked!=true&&Get<System.Windows.Controls.CheckBox>("ModelContext").IsChecked!=true;
    }
  }
  internal static partial class Checks {
    static async Task CheckRoles(){
      string root=Path.Combine(folder,"roles");
#if PROVIDER_PROBE
      var writer=ModelProfile.Preset(91);
#else
      var writer=ModelProfile.Preset(0);
#endif
      writer.Secret="fixture-first";writer.ShareContext=true;
      ProviderSettings.Save(root,writer);
      var other=ModelProfile.Preset(2);
      other.Model="reader";other.Secret="fixture-second";
      ProviderSettings.Save(root,other);
      void Choose(ModelRole role,int id,string variant=null){
        var choice=ProviderSettings.Choices(writer,role).Single(c=>c.Id==id);
        ProviderSettings.SetRole(writer,role,ProviderSettings.Authorize(writer,choice,role,variant),variant);
      }
      Choose(ModelRole.Vision,writer.Provider,"eyes");
      Choose(ModelRole.Review,other.Provider,"judge");
      Choose(ModelRole.Team,writer.Provider,"developer");
      ProviderSettings.Save(root,writer);
      writer=ProviderSettings.Load(root,writer.Provider);
      var reader=ProviderSettings.ResolveVision(writer);
      Assert(reader.Provider==writer.Provider&&reader.Model=="eyes"&&reader.Secret==writer.Secret&&!reader.ShareContext&&
        !reader.ExplicitReader&&reader.TeamRoute==null&&reader.ReviewRoute==null&&
        ProviderSettings.Resolve(writer,ModelRole.Team).Model=="developer"&&
        ProviderSettings.Resolve(writer,ModelRole.Review).Model=="judge",
        "Roles: same service, independent model IDs and explicit multi-service roles survive reload");
      var view=new PanelApp(root,false);
      try{Assert(view.RoleUiRoundTrip(writer.Provider,other.Provider),"Roles: settings verify consent, persist individual submodels and reset on account changes");}
      finally{view.Window.Close();}
      string original=writer.Model;
      var team=new SimulatedAPI();
      using(var service=new ModelService(team)){
        int work=0,reviewed=0;
        team.onBody=body=>{
          if(body.Contains("独立集成审查员")){
            Assert(team.key==other.Secret&&body.Contains("judge"),"Roles: only the approved reviewer receives the team snapshot");
            Interlocked.Increment(ref reviewed);team.forced="OK";
          }else{
            Assert(team.key==writer.Secret&&body.Contains("developer"),"Roles: assigned developer receives isolated module work");
            Interlocked.Increment(ref work);
            team.forced=body.Contains("写代码前")?"使用 CountValue":body.Contains("你的模块是 Render")?TeamEntry:
              "function CountItems { param([hashtable]$State) $State.CountValue=2 }";
          }
        };
        var result=await TerminalTeam.Generate(writer,TeamSample,"生成统计脚本",32000,1,()=>true,_=>{},CancellationToken.None,service,true);
        Assert(result.Parts==2&&work==4&&reviewed==1&&result.Command.Contains("CountItems"),"Roles: real team routing, local assembly and independent model review");
      }
      var api=new SimulatedAPI();
      var ct=CancellationToken.None;
      using(var svc=new ModelService(api)){
        var messages=new List<string>();
        var image=SnapshotTestJpeg(64);
        api.onBody=s=>{
          messages.Add(s);
          api.forced=api.key==other.Secret?"fix the typo":messages.Count==1?"draft reply":"corrected";
        };
        Task<string> Generate(string q)=>svc.Chat(writer,"private-contract","private-expanded",512,ct,canSend:()=>true,review:true,reviewPrompt:q);
        var answer=await Generate("suggest a name");
        Assert(messages.Count==3&&messages[0].Contains(original)&&messages[1].Contains("judge")&&
          messages[1].Contains("draft reply")&&!messages[1].Contains("private-")&&messages[2].Contains(original)&&
          messages[2].Contains("fix the typo")&&answer=="corrected","Roles: scoped review, original writer revises the answer");
        messages.Clear();
        await Generate("password=fixture_secret_123");
        Assert(messages.Count==1&&messages[0].Contains(original),"Roles: sensitive questions stay with the selected writer");
        messages.Clear();
        await svc.Chat(writer,"private-contract","private-expanded",512,ct,image,canSend:()=>true,visionPrompt:"find blue",review:true,reviewPrompt:"find blue");
        Assert(messages.Count==2&&messages[0].Contains("eyes")&&messages[1].Contains(original)&&!messages[1].Contains("image_url"),
          "Roles: visual assistance does not extend review permission to a screenshot");
        messages.Clear();
        writer.ReviewImageDrafts=true;
        bool expected=false;
        try{ProviderSettings.Resolve(writer,ModelRole.Review);}catch(InvalidOperationException){expected=true;}
        Assert(expected,"Roles: expanding review to image-derived drafts requires separate authorization");
        Choose(ModelRole.Review,other.Provider,"judge");
        api.onBody=s=>{
          messages.Add(s);
          api.forced=messages.Count==1?"private-scene":messages.Count==2?"visible-draft":messages.Count==3?"correct this":"revision";
        };
        var reviewed=await svc.Chat(writer,"private-contract","private-expanded",512,ct,image,canSend:()=>true,visionPrompt:"find blue",review:true,reviewPrompt:"find blue");
        Assert(reviewed=="revision"&&messages.Count==4&&messages[0].Contains("eyes")&&messages[1].Contains(original)&&
          messages[2].Contains("judge")&&messages[2].Contains("visible-draft")&&!messages[2].Contains("private-")&&
          !messages[2].Contains("image_url")&&messages[3].Contains(original)&&messages[3].Contains("private-scene"),
          "Roles: vision to writer to reviewer to writer, without forwarding the scene or screenshot");
        messages.Clear();
        writer.VisionRoute=null;writer.VisionModel=null;writer.PictureInput=false;
        await svc.Chat(writer,"role","message",500,ct,image,canSend:()=>true,automaticScreenshot:true);
        Assert(messages.Count==1&&!messages[0].Contains("image_url")&&messages[0].Contains(original),"Roles: text-only submodel handles automatic capture as text");
        messages.Clear();
        writer.PictureInput=null;
        api.onBody=s=>{
          messages.Add(s);
          api.code=s.Contains("image_url")?HttpStatusCode.BadRequest:HttpStatusCode.OK;
          api.forced="text reply";
        };
        await svc.Chat(writer,"role","message",500,ct,image,canSend:()=>true,automaticScreenshot:true);
        Assert(messages.Count==2&&!messages[1].Contains("image_url")&&messages.All(m=>m.Contains(original)),
          "Roles: a rejected optional image retries as text on the original model");
        bool failed=false;messages.Clear();
        try{await svc.Chat(writer,"role","message",500,ct,image,canSend:()=>true);}
        catch(ModelImageRejected){failed=true;}
        Assert(failed&&messages.Count==1,"Roles: manual image refusal does not trigger a second send");
        other.Secret="changed-credential";ProviderSettings.Save(root,other);
        bool stale=false;
        try{ProviderSettings.Resolve(writer,ModelRole.Review);}catch(InvalidOperationException){stale=true;}
        Assert(stale,"Roles: changed helper credentials revoke the old review permission");
      }
      var bookRoot=ModelScope.Workspace(root,writer);
      var grant=ExternalProfiles.Recipient(writer);
      writer.Model="new-submodel";ProviderSettings.Save(root,writer);
      Assert(ModelScope.Workspace(root,writer)!=bookRoot&&ExternalProfiles.Recipient(writer)!=grant,
        "Scope: changing submodel isolates workspace and external permissions");
      writer.Model=original;ProviderSettings.Save(root,writer);
      Assert(ModelScope.Workspace(root,writer)==bookRoot,"Scope: original model keeps original tasks");
      writer.Secret="new-credential";ProviderSettings.Save(root,writer);
      Assert(ModelScope.Workspace(root,writer)!=bookRoot&&ExternalProfiles.Recipient(writer)!=grant,
        "Scope: changing account at unchanged endpoint isolates data and approvals");
      var desktop=ProviderSettings.Load(root,ModelProfile.CodexId);
      Assert(ModelScope.BindAccount(desktop,"accountA")&&ModelScope.BindAccount(desktop,"accountA")&&
        !ModelScope.BindAccount(desktop,"accountB")&&!ModelScope.BindAccount(desktop,null),
        "Scope: expired or different desktop identity cannot use a bound account");
      desktop.NewAccount=true;ProviderSettings.Save(root,desktop);
      Assert(ModelScope.BindAccount(desktop,"accountB")&&ModelScope.Workspace(root,desktop)!=root,
        "Scope: new desktop login starts its own workspace");
    }
  }
}
#endif
