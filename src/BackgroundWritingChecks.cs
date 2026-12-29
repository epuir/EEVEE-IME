#if CHECK
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EeveeIme {
  internal partial class PanelApp {
    internal Task<string> TestBackgroundTerminal(string host,WindowShot source){
      var card=new Discussion{CanChoose=true,CanDescribe=true,PagedChoices=true,ScriptChoices=true,StreamChoices=true,InteractiveApi=true};
      return WriteFromPrompt("i\t我想要屏幕上下雨\t\ts",CancellationToken.None,source,appName:host,owner:"4123",
        field:FieldKind.Text,fieldKey:"test-terminal",chat:card,nativeText:true,terminalClient:true,
        submission:new TerminalSubmission{Interactive=true,LargePreview=true},terminalMode:false,expectedProvider:profile);
    }

    internal async Task<string> TestBackgroundPanel(WindowShot shot,Discussion card,Action<Action> onSubmit,bool reopen){
      var saved=target;var prior=commandTarget;
      try{
        var original=new Native.Target{App="CocosCreator.exe",Field=FieldKind.Text};
        target=commandTarget=original;
        onSubmit(()=>{
          commandTarget=null; // Window.Deactivated
          if(reopen)target=new Native.Target{App="other.exe",Field=FieldKind.Text};
        });
        return await WriteFromPrompt("",CancellationToken.None,shot,original,original.App,field:original.Field,
          chat:card,directText:"三个咖啡色值",expectedProvider:profile);
      }finally{target=saved;commandTarget=prior;}
    }
  }

  internal static partial class Checks {
    enum MissingFrame { Disabled, DisplayAffinity, Empty, Revoked }
    static async Task CheckBackgroundWriting(){
      foreach(int id in ModelProfile.Providers){
        var p=ModelProfile.Preset(id);
        if(!p.Codex())p.Secret="offline-only";
        if(id==1)p.Model="deepseek-v4-pro";
        if(id==2){p.Model="my-model";p.Base="https://test.example.org/v1";}
        if(p.UsesApiScreenshot)p.WritingScreenshot=true;
        if(p.Aioa)p.AioaModelId="offline-background";
        var api=new SimulatedAPI();
        using(var client=new ModelService(api))
        using(var book=new TaskBook(Path.Combine(folder,"background"+id),p)){
          await panel.WithWritingModel(p,client,book,async ()=>{
            void SetCapture(bool enabled){
              if(p.Codex()){
                var box=panel.Get<System.Windows.Controls.CheckBox>("ModelWritingShot");
                box.IsChecked=enabled;
                box.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
              }else if(id==1)panel.TestDeepSeekShot=enabled;
              else p.WritingScreenshot=enabled;
            }
            SetCapture(true);
            int stages=id==1?2:1;
            async Task Run(string host,int switchAt,bool reopen=false){
              int calls=0,frames=0;
              bool active=true,valid=true;
              Action deactivate=null;
              bool standalone=host=="CocosCreator.exe";
              string response=standalone?CommandChoice.Tag+"\n6F4E37\n8B5A2B\n5C4033":Discussion.Tag+"这是模拟回复，只预览。";
              var shot=WindowShot.ForTest(host,()=>active,()=>{frames++;return new byte[]{255,216,255,217};});
              if(switchAt==0)shot.TestAfterPixels=()=>{active=false;deactivate?.Invoke();};
              string Respond(bool image){
                calls++;valid&=image==(calls==1);
                if(calls==switchAt){active=false;deactivate?.Invoke();}
                return id==1&&image?"可见原窗口，等待输入。":response;
              }
              api.onBody=body=>{
                string expected=id==1&&calls==0?"deepseek-flash":p.DisplayModel;
                valid&=!p.Codex()&&api.url==p.Endpoint()&&body.Contains("\"model\":\""+expected+"\"");
                api.forced=Respond(body.Contains("\"image_url\""));
              };
              client.TestCodex=(a,b,image,ct,lines)=>{
                valid&=p.Codex();return Task.FromResult(Respond(image!=null));
              };
              var card=new Discussion{CanChoose=true,CanDescribe=true,PagedChoices=true,InteractiveApi=true};
              string result=standalone?await panel.TestBackgroundPanel(shot,card,a=>deactivate=a,reopen)
                :await panel.TestBackgroundTerminal(host,shot);
              bool expectedResult=reopen?result.StartsWith("!\t")&&calls==1:calls==stages&&
                (standalone?CommandChoice.IsPacket(result)&&card.Options?.Length==3:result==Discussion.Opened);
              Assert(!active&&frames==1&&valid&&expectedResult,"Background "+p.Name()+" "+host+" switch at call "+switchAt+
                (reopen?" rejects rebound target":" retains original request")+" calls="+calls+" result="+result.Substring(0,Math.Min(55,result.Length)));
            }
            foreach(string host in new[]{"windowsterminal.exe","powershell.exe","CocosCreator.exe"})
              for(int phase=0;phase<=stages;phase++)await Run(host,phase);
            await Run("CocosCreator.exe",1,true);
            const string prompt="想吃饭了",answer="可以吃碗热面。";
            var photo=AttachedPicture.FromBitmap(BitmapSource.Create(40,30,96,96,PixelFormats.Bgr32,null,new byte[40*30*4],160));
            async Task NoFrame(MissingFrame reason,bool manual=false){
              SetCapture(reason!=MissingFrame.Disabled);
              int attempts=0,calls=0;
              bool valid=true;
              var empty=WindowShot.ForTest("CocosCreator.exe",()=>true,()=>{attempts++;return reason==MissingFrame.Empty?null:SnapshotTestJpeg(88);});
              empty.TestCaptureBlocked=reason==MissingFrame.DisplayAffinity;
              if(reason==MissingFrame.Revoked)empty.TestAfterPixels=()=>panel.Window.Dispatcher.Invoke(()=>SetCapture(false));
              var card=new Discussion{InteractiveApi=true,Force=true,Pictures=manual?new[]{photo}:null};
              api.onBody=body=>{
                bool photoStage=manual&&calls==0;
                string selected=id==1&&photoStage?"deepseek-flash":p.DisplayModel;
                calls++;
                valid&=!p.Codex()&&api.url==p.Endpoint()&&body.Contains("\"model\":\""+selected+"\"")&&
                  body.Contains("\"image_url\"")==photoStage&&body.Contains(Convert.ToBase64String(photo.Jpeg))==photoStage&&
                  body.Contains(prompt);
                api.forced=id==1&&photoStage?"图片里是一碗面。":answer;
              };
              client.TestCodex=(rules,text,image,token,progress)=>{
                calls++;valid&=p.Codex()&&image==null&&text.Contains(prompt)&&!rules.Contains(Writing.VisualInstruction)&&
                  (manual?client.TestPictures?.Length==1&&client.TestPictures[0]==photo:client.TestPictures==null);
                return Task.FromResult(answer);
              };
              var result=await panel.TestCard(card,prompt,shot:empty);
              int expectedCaptures=reason==MissingFrame.Empty||reason==MissingFrame.Revoked?1:0;
              Assert(result==Discussion.Opened&&card.Answer==answer&&!card.Image&&valid&&
                attempts==expectedCaptures&&calls==(manual?stages:1),
                "Capture fallback "+p.Name()+" "+reason+
                (manual?" keeps only user attachment":" sends text once"));
            }
            await NoFrame(MissingFrame.Disabled);
            await NoFrame(MissingFrame.DisplayAffinity);
            await NoFrame(MissingFrame.Empty);
            await NoFrame(MissingFrame.Revoked);
            await NoFrame(MissingFrame.Empty,manual:true);
            int sent=api.calls;
            bool unexpectedCodex=false;
            client.TestCodex=(rules,text,image,token,progress)=>{unexpectedCodex=true;return Task.FromResult(answer);};
            var closed=WindowShot.ForTest("code.exe",()=>true,()=>null,alive:()=>false);
            bool focused=true;
            var changed=WindowShot.ForTest("code.exe",()=>focused,()=>{focused=false;return null;});
            var rebound=WindowShot.ForTest("code.exe",()=>true,()=>{panel.SwapTestProfile(ModelProfile.Preset(id));return null;});
            Assert((await panel.TestWrite(prompt,closed)).StartsWith("!\t")&&
              (await panel.TestWrite(prompt,changed)).StartsWith("!\t")&&
              (await panel.TestWrite(prompt,rebound)).StartsWith("!\t")&&!unexpectedCodex&&sent==api.calls,
              "No fallback after window closure, focus loss during capture, or a provider session change "+p.Name());
          });
        }
      }
    }
  }
}
#endif
