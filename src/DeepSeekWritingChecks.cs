#if CHECK
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal partial class PanelApp {
    internal bool TestDeepSeekShot {get=>deepSeekWritingShot;set=>deepSeekWritingShot=value;}
    internal bool TestCodexShot=>writingShot;
    internal async Task<bool> TestDeepSeekPanel(){
      Settings();
      bool separate=Visible("DeepSeekShotOptions")&&Visible("TerminalContextOptions")&&!Visible("WritingShot");
      providers.SelectedIndex=ModelProfile.Preset(ModelProfile.CodexId).Index();
      separate&=!Visible("DeepSeekShotOptions")&&Visible("TerminalContextOptions");
      providers.SelectedIndex=profile.Index();
      Page("Compose");
      var saved=target;var prior=commandTarget;
      try{
        target=commandTarget=new Native.Target{Field=FieldKind.Text,App="code.exe"};
        keys.Text="<窗口中有几颗星星";
        bool hint=PanelWithShot&&CanAttachPictures&&Label("ModelTip").Text.Contains("Flash")&&Label("ModelTip").Text.Contains("Pro");
        await RefreshWriting(keys.Text+">",System.Threading.CancellationToken.None,true);
        bool refused=Label("ModelTip").Text.Contains("未发送");
        target.Field=FieldKind.Address;bool address=!PanelWithShot;
        target.Field=FieldKind.Protected;bool password=!PanelWithShot;
        target=null;
        return separate&&hint&&refused&&address&&password&&!PanelWithShot;
      }finally{keys.Clear();target=saved;commandTarget=prior;}
    }
    internal async Task WithWritingModel(ModelProfile selected,ModelService client,TaskBook book,Func<Task> verify){
      var prior=profile;var api=service;var memory=taskBook;var mock=TestWriter;
      bool codex=writingShot,deep=deepSeekWritingShot;
      var shot=Get<CheckBox>("DeepSeekWritingShot");
      var codexShot=Get<CheckBox>("WritingShot");
      var oldShot=shot.IsChecked;var oldCodexShot=codexShot.IsChecked;
      var status=Label("ProfileStatus").Text;
      try{
        profile=selected;service=client;taskBook=book;TestWriter=null;
        await verify();
      }finally{
        profile=prior;service=api;taskBook=memory;TestWriter=mock;
        writingShot=codex;deepSeekWritingShot=deep;
        shot.IsChecked=oldShot;codexShot.IsChecked=oldCodexShot;
        Label("ProfileStatus").Text=status;
      }
    }
  }
  internal static partial class Checks {
    static async Task CheckDeepSeekWriting(){
      const string prompt="窗口里有几颗星星",scene="蓝色画布中央有两颗黄色五角星",reply="画面里共有两颗星星。";
      const string privateTitle="不得上传的任务资料",key="deepseek-writing-mock";
      var pro=ModelProfile.Preset(1);pro.Secret=key;pro.Model="deepseek-v4-pro";
      var flash=ModelProfile.Preset(1);flash.Secret=key;flash.Model="deepseek-flash";
      var other=ModelProfile.Preset(0);other.Secret="other-provider-mock";
      var codex=ModelProfile.Preset(ModelProfile.CodexId);
      Assert(Writing.ShotRecipient(pro,true)&&Writing.ShotRecipient(codex,false)&&
        !Writing.ShotRecipient(codex,true)&&!Writing.ShotRecipient(pro,false)&&
        !Writing.ShotRecipient(other,true)&&!Writing.ShotRecipient(other,false),
        "DeepSeek writing: screenshot packets cannot change recipients");
      const string packet="iD+\t窗口里有几颗星星\t\ts\t\td\t1\t2";
      foreach(var prefix in new[]{"",LongReply.Prefix,LongReply.PagedPrefix}){
        var wire=prefix+packet;
        Assert(LongReply.Unwrap(ref wire,out var enabled)&&enabled==(prefix!="")&&wire==packet&&
          !Discussion.Unwrap(ref wire,out var chat)&&chat!=null&&!chat.Force&&Writing.ScopedCommand(wire)&&
          wire.StartsWith(Writing.DeepSeekShotHeader,StringComparison.Ordinal),
          "DeepSeek writing: scoped screenshot packet "+(prefix==""?"plain":prefix.Trim()));
      }
      var child=LongReply.PagedPrefix+"i~n\tS上层\t"+packet;
      Assert(LongReply.Unwrap(ref child,out _)&&NestedCommand.Unwrap(ref child,out var layer)&&layer!=null&&child==packet,
        "DeepSeek writing: nested packet retains typed selection and screenshot destination");
      var shell="iV\t"+packet;
      Assert(PanelApp.UnwrapTerminal(ref shell)&&shell=="ik\t"+packet,
        "DeepSeek writing: terminal wrapper preserves screenshot destination");
      var endpoint=new SimulatedAPI();
      using(var client=new ModelService(endpoint))
      using(var book=new TaskBook(Path.Combine(folder,"deepseek-writing"),pro)){
        Assert(book.Enable(true)&&book.Create(privateTitle)&&book.Snapshot().Items.Any(item=>item.Title==privateTitle)&&book.Hint(AppScope.Panel)==null,
          "DeepSeek writing: isolated task memory fixture");
        int codexCalls=0,captures=0;
        client.TestCodex=(rules,text,picture,token,progress)=>{codexCalls++;return Task.FromResult("意外调用");};
        byte[] jpeg;
        // Exercise the real single-window capture path with a dedicated,
        // non-activating test document. Only the mock transport sees the JPEG.
        using(var doc=new SyntheticDocument()){
          doc.StartPosition=System.Windows.Forms.FormStartPosition.Manual;
          doc.Location=new System.Drawing.Point(-5000,-2500);
          doc.Controls[0].Text="★     ★";
          doc.Controls[0].BackColor=System.Drawing.Color.Navy;
          doc.Controls[0].ForeColor=System.Drawing.Color.Gold;
          doc.Show();doc.Refresh();
          // Allow the first DWM paint and any pending DPI change to complete.
          await Task.Delay(150);doc.Refresh();
          var handle=doc.Handle;
          jpeg=await Task.Run(()=>WindowShot.Render(handle));
          Assert(jpeg!=null&&jpeg.Length>2&&jpeg[0]==255&&jpeg[1]==216,
            "DeepSeek writing: PrintWindow captured the synthetic two-star window");
          using(var bytes=new MemoryStream(jpeg))
          using(var frame=new System.Drawing.Bitmap(bytes))
            Assert(frame.Size==doc.Size&&frame.GetPixel(frame.Width/2,frame.Height/2).B>90,
              "DeepSeek writing: complete window dimensions with original content "+frame.Size+" / "+doc.Size+" / "+frame.GetPixel(frame.Width/2,frame.Height/2));
          var header=await Task.Run(()=>WindowShot.Render(handle,chatHeader:true));
          using(var bytes=new MemoryStream(header))
          using(var crop=new System.Drawing.Bitmap(bytes))
            Assert(crop.Width==doc.Width&&crop.Height>=48&&crop.Height<=doc.Height/4,
              "Contact query: real PrintWindow path encodes only the upper band of the synthetic window");
        }
        var encoded=Convert.ToBase64String(jpeg);
        bool active=true,alive=true;
        var shot=WindowShot.ForTest("code.exe",()=>active,()=>{captures++;return jpeg;},alive:()=>alive);
        var bodies=new List<string>();
        bool privateData=false,unexpectedEndpoint=false;
        string description=scene;
        Action afterFlash=null;
        bool IsModel(string body,string name)=>body.Contains("\"model\":\""+name+"\"");
        endpoint.onBody=body=>{
          bodies.Add(body);
          unexpectedEndpoint|=endpoint.url!="https://api.deepseek.com/chat/completions"||endpoint.key!=key;
          privateData|=body.Contains(privateTitle);
          bool picture=body.Contains("\"image_url\"");
          endpoint.forced=picture?description:reply;
          if(picture)afterFlash?.Invoke();
        };
        void Toggle(string name,bool value){
          var option=panel.Get<CheckBox>(name);
          option.IsChecked=value;option.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        async Task Refuse(WindowShot frame,int calls,string reason){
          bodies.Clear();
          var result=await panel.TestWrite(prompt,frame);
          Assert(result.StartsWith("!\t")&&bodies.Count==calls&&
            bodies.All(b=>IsModel(b,"deepseek-flash")&&b.Contains(encoded)),"DeepSeek writing: "+reason);
        }
        await panel.WithWritingModel(pro,client,book,async ()=>{
          Toggle("DeepSeekWritingShot",false);Toggle("WritingShot",true);
          await Refuse(shot,0,"Codex screenshot permission cannot authorize DeepSeek");
          Assert(captures==0&&panel.TestCodexShot&&!panel.TestDeepSeekShot,"DeepSeek writing: disabled permission prevents capture");
          foreach(var model in new[]{pro,flash}){
            panel.SwapTestProfile(model);bodies.Clear();
            var result=await panel.TestWrite(prompt);
            Assert(result.Contains(reply)&&bodies.Count==1&&IsModel(bodies[0],model.Model)&&bodies[0].Contains(prompt)&&
              !bodies[0].Contains("image_url")&&captures==0,"DeepSeek writing: text uses the selected "+model.Model);
          }
          Toggle("WritingShot",false);Toggle("DeepSeekWritingShot",true);
          Assert(panel.TestDeepSeekShot&&!panel.TestCodexShot,"DeepSeek writing: independent screenshot setting");
          if(Environment.GetEnvironmentVariable("EEVEE_UI")=="deepseek-writing"){
            bodies.Clear();
            Assert(await panel.TestDeepSeekPanel()&&bodies.Count==0,
              "DeepSeek writing: panel shows both stages, fails closed on lost target and excludes tray and protected fields");
          }
          foreach(var model in new[]{pro,flash}){
            panel.SwapTestProfile(model);bodies.Clear();
            string selected=model.Model;
            int before=captures;
            var result=await panel.TestWrite(prompt,shot);
            Assert(result.Contains(reply)&&model.Model==selected&&captures==before+1&&bodies.Count==2&&
              IsModel(bodies[0],"deepseek-flash")&&bodies[0].Contains(prompt)&&bodies[0].Contains("image_url")&&bodies[0].Contains(encoded)&&
              IsModel(bodies[1],"deepseek-v4-pro")&&bodies[1].Contains(prompt)&&bodies[1].Contains(scene)&&
              !bodies[1].Contains("image_url")&&!bodies[1].Contains("base64")&&!bodies[1].Contains(encoded),
              "DeepSeek writing: one capture, Flash sees image and prompt, Pro receives only text with "+model.Model+" selected");
          }
          panel.SwapTestProfile(pro);
          var profileFolder=Path.Combine(folder,"pro-thinking");
          foreach(int level in new[]{0,1,2,3}){
            pro.ProCommandThinking=level;
            pro.Save(profileFolder);
            var restored=ModelProfile.Load(profileFolder);
            Assert((int)restored.CommandThinking==level&&restored.DeepSeekVisionStage(false).CommandThinking==restored.CommandThinking&&
              restored.DeepSeekVisionStage(true).CommandThinking==Thinking.Off,"DeepSeek writing: saved effort survives the Flash/Pro split "+level);
            bodies.Clear();
            var answer=await panel.TestWrite(prompt,shot);
            Assert(answer.Contains(reply)&&bodies.Count==2&&bodies[0].Contains("disabled")&&!bodies[0].Contains("reasoning_effort")&&
              (level==0?bodies[1].Contains("disabled")&&!bodies[1].Contains("reasoning_effort"):
                bodies[1].Contains("\"type\":\"enabled\"")&&bodies[1].Contains("\"reasoning_effort\":\""+(level==1?"low":level==2?"high":"max")+"\"")),
              "DeepSeek writing: Flash only describes, Pro answers at selected effort "+level);
          }
          bodies.Clear();
          await client.Chat(pro,"脚本检查","测试",1152,System.Threading.CancellationToken.None,effort:pro.CommandThinking,longCommand:true);
          Assert(bodies.Count==1&&bodies[0].Contains("\"reasoning_effort\":\"max\"")&&bodies[0].Contains("\"max_tokens\":32768"),
            "DeepSeek writing: long scripts reserve room for reasoning and answer");
          await Refuse(WindowShot.ForTest("code.exe",()=>true,()=>null),0,"blank capture sends nothing");
          await Refuse(WindowShot.ForTest("code.exe",()=>active,()=>{active=false;return jpeg;}),0,"lost focus during capture sends nothing");
          active=true;
          description="无可用语境";
          await Refuse(shot,1,"unreadable scene skips Pro");
          description=scene;endpoint.code=HttpStatusCode.Unauthorized;
          await Refuse(shot,1,"Flash errors do not fall back to a second provider");
          endpoint.code=HttpStatusCode.OK;
          afterFlash=()=>active=false;
          bodies.Clear();int initialCaptures=captures;
          var background=await panel.TestWrite(prompt,shot);
          Assert(background.Contains(reply)&&!active&&captures==initialCaptures+1&&bodies.Count==2&&
            IsModel(bodies[0],"deepseek-flash")&&bodies[0].Contains(encoded)&&IsModel(bodies[1],"deepseek-v4-pro")&&
            bodies[1].Contains(scene)&&!bodies[1].Contains("image_url"),
            "DeepSeek writing: losing focus after Flash continues to Pro with the frozen scene only");
          active=true;afterFlash=()=>alive=false;
          await Refuse(shot,1,"closing the source after Flash skips Pro");
          alive=true;afterFlash=()=>panel.TestDeepSeekShot=false;
          await Refuse(shot,1,"revoking permission after Flash skips Pro");
          panel.TestDeepSeekShot=true;afterFlash=()=>panel.SwapTestProfile(other);
          await Refuse(shot,1,"switching providers after Flash skips Pro");
          Assert(!privateData&&!unexpectedEndpoint&&codexCalls==0,
            "DeepSeek writing: only the selected account is used, without task memory or Codex");
        });
      }
    }
  }
}
#endif
