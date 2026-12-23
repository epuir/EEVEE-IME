#if CHECK
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace EeveeIme {
  internal partial class PanelApp {
    internal OwnerMemory OwnerForTest=>owner;
  }
  internal static partial class Checks {
    static async Task CheckOwnerMemory(ModelService client,Action<bool> toggle){
      string test=Path.Combine(folder,"owner-test");
      string file=Path.Combine(test,OwnerMemory.FileName);
      var memory=new OwnerMemory(test);
      Assert(!memory.View().Enabled&&memory.Greeting()==null&&memory.Begin("帮我写一句",FieldKind.Text)==null,
        "Owner: no profile or passive collection before setup");
      memory.Configure(true,true,"主人",0,0);
      Assert(memory.Greeting().StartsWith("主人，")&&memory.View().EffectiveTone==1&&memory.View().Count==0,
        "Owner: warm default and user-selected nickname");
      const string cue="帮我回复，活泼一点，简短一点";
      var turn=memory.Begin(cue,FieldKind.Chat);
      turn.Complete();turn.Complete();
      Assert(memory.View().EffectiveTone==1&&memory.View().EffectiveDetail==0&&memory.View().Count==1,
        "Owner: one request is neither a pattern nor counted twice");
      memory.Begin(cue,FieldKind.Text).Complete();
      Assert(memory.View().EffectiveTone==2&&memory.View().EffectiveDetail==1,
        "Owner: repeated style signals change the default");
      var next=memory.Begin("帮我回复朋友",FieldKind.Chat);
      Assert(next.Hint.Contains("活泼")&&next.Hint.Contains("简短")&&!next.Hint.Contains("主人")&&
        memory.Begin("正式一点，请详细说明",FieldKind.Chat).Hint=="",
        "Owner: explicit instructions override preferences, no nickname in model hint");
      next.Complete();
      Assert(memory.View().Favorite==1,"Owner: infer only a broad task category");
      var neutral=new OwnerMemory(Path.Combine(test,"neutral"));
      neutral.Configure(true,true,"主人",0,0);
      for(int i=0;i<3;i++)neutral.Begin("帮我介绍一下正式上线的新产品",FieldKind.Text).Complete();
      Assert(neutral.View().EffectiveTone==1,"Owner: descriptive words do not become personal style requests");
      foreach(var kind in new[]{FieldKind.Protected,FieldKind.Number,FieldKind.Search,FieldKind.Address,FieldKind.Subject})
        Assert(memory.Begin(cue,kind)==null,"Owner: exclude "+kind);
      Assert(memory.Begin("这是密码，简短些",FieldKind.Text)==null&&
        memory.Begin("帮我看看 https://example.org/",FieldKind.Chat)==null&&
        memory.Begin("给我一个倒计时",FieldKind.Text,true).Hint==""&&memory.Begin("翻译成英语",FieldKind.Text).Hint=="",
        "Owner: suppress sensitive requests and exact-format hints");
      memory.Begin("帮我回复「严谨一点，详细一些」",FieldKind.Chat).Complete();
      memory.Begin("不要正式，不要详细",FieldKind.Text).Complete();
      Assert(memory.View().Level==1&&memory.View().EffectiveTone==2&&memory.View().EffectiveDetail==1,
        "Owner: quoted text and negative cues are not votes");
      var bytes=File.ReadAllBytes(file);
      var plain=Encoding.UTF8.GetString(ProtectedData.Unprotect(bytes,null,DataProtectionScope.CurrentUser));
      Assert(!Encoding.UTF8.GetString(bytes).Contains("主人")&&!plain.Contains("帮我")&&!plain.Contains("活泼")&&!plain.Contains("回复"),
        "Owner: encrypted file contains numbers and settings, never requests");
      var reopened=new OwnerMemory(test);
      Assert(reopened.View().Count==5&&reopened.View().EffectiveTone==2&&reopened.View().Nickname=="主人",
        "Owner: profile survives restart");
      reopened.Configure(true,false,"小林",3,2);
      reopened.Begin(cue,FieldKind.Text).Complete();
      Assert(reopened.View().Count==5&&reopened.View().EffectiveTone==3&&reopened.View().EffectiveDetail==2,
        "Owner: pause learning and pin personal preferences");
      bool invalid=false;
      try{reopened.Configure(true,true,"a|b",0,0);}catch(ArgumentException){invalid=true;}
      Assert(invalid&&reopened.View().Nickname=="小林","Owner: reject invalid display names without clobbering profile");
      reopened.Configure(true,true,"小林",0,0);
      for(int i=0;i<15;i++)reopened.Begin("解释一下，正式一点，详细一点",FieldKind.Text).Complete();
      Assert(reopened.View().Level==2&&reopened.View().Favorite==3&&reopened.View().EffectiveTone==3&&reopened.View().EffectiveDetail==2,
        "Owner: recent repeated preferences supersede old ones");
      var stale=reopened.Begin(cue,FieldKind.Text);
      reopened.ForgetLearned();stale.Complete();
      Assert(!stale.Current&&reopened.View().Count==0&&reopened.View().Nickname=="小林"&&reopened.View().Enabled,
        "Owner: forget learned data without losing settings or accepting stale responses");
      reopened.Clear();
      Assert(!File.Exists(file)&&!reopened.View().Enabled,"Owner: clear removes local profile");
      File.WriteAllText(file,"bad file");
      var damaged=new OwnerMemory(test);
      Assert(!damaged.View().Enabled&&damaged.View().Problem.Length>0&&File.ReadAllText(file)=="bad file",
        "Owner: unreadable data fails closed");
      damaged.Clear();
      var actual=panel.OwnerForTest;
      var prior=client.TestCodex;
      try{
        panel.ShowOwnerDetails();
        panel.Get<CheckBox>("OwnerEnabled").IsChecked=true;
        Box("OwnerNickname").Text="小桔";
        Click("ManageOwner");Click("ManageOwner");
        Assert(!actual.View().Enabled&&Box("OwnerNickname").Text=="小桔","Owner: editing and reopening preserves unsaved preference");
        Click("SaveOwner");
        Assert(actual.View().Enabled&&actual.View().Nickname=="小桔","Owner: save from WPF owner settings");
        int calls=0;string role="",sent="";
        client.TestCodex=(rules,input,img,ct,progress)=>{
          calls++;role=rules;sent=input;return Task.FromResult("周末一起去散步吧。");
        };
        var request=new Discussion{CanChoose=true};
        var response=await panel.CombinedProbe(request,"weixin.exe","伊布，你记得我什么？",FieldKind.Chat,new byte[]{1,2},CancellationToken.None);
        Assert(response==Discussion.Opened&&request.LocalProfile&&request.Answer.Contains("小桔")&&calls==0&&actual.View().Count==0,
          "Owner: local inquiry bypasses model, history and insertion");
        for(int n=0;n<2;n++)await panel.TestFollow("weixin.exe",cue,field:FieldKind.Chat);
        var preview=await panel.TestFollow("weixin.exe","帮我回复朋友",field:FieldKind.Chat);
        Assert(calls==3&&actual.View().Count==3&&role.Contains("轻松活泼")&&role.Contains("尽量简短")&&
          !(role+sent+preview).Contains("小桔")&&preview.EndsWith("周末一起去散步吧。"),
          "Owner: personalized model response keeps private name out of outgoing text");
        actual.Configure(false,true,"小桔",0,0);
        Assert(!client.TestSendGuard()&&actual.Greeting()==null,"Owner: disable revokes pending hints");
        await panel.TestFollow("weixin.exe","帮我写一句问候");
        Assert(!role.Contains("表达偏好")&&actual.View().Count==3,"Owner: disabled profile supplies no hint or learning");
      }finally{
        actual.Clear();Click("RevertOwner");Click("ManageOwner");client.TestCodex=prior;toggle(false);
      }
    }
  }
}
#endif
