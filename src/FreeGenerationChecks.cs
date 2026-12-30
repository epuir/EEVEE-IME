#if CHECK
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckFreeGeneration(){
      const string stars=FreeGeneration.Example;
      const string clock="<#EeveePanel:range|时长|1|60|1|10;color|颜色|#FFEEDD#>EeveeJS/1;duration|@1;"+
        "function draw(g,t,dt,w,h,p,s,mouse){g.text(w/2,h/2,128,p[1],1,String(Math.ceil(p[0]-t)));}";
      string broken=stars.Substring(0,stars.Length-1);
      string reply="缺少右括号\t"+broken+"\n"+stars+"\r\n倒计时\t"+clock+"\n重复\t"+clock;
      await CheckSceneProviders(true,reply,stars,"自由编程方案","倒计时");
      int limit=SceneProgram.FreeLimit;
      Assert(!SceneGeneration.Inspect(SceneGeneration.Example,null,limit,true).Ready&&
        !SceneGeneration.Inspect(stars,null,limit,false).Ready,
        "Free: model replies cannot silently change the selected engine");
      string longCode=stars.Replace("const x=",new string(' ',SceneProgram.Limit)+"const x=");
      var option=SceneGeneration.Inspect(longCode,null,limit,true);
      Assert(DesktopCommands.CanRun(option,limit)&&!DesktopCommands.CanRun(option,SceneProgram.Limit)&&
        DesktopCommands.RepairRequest("调速",option,"星光转得有点快",limit,true).Contains(longCode),
        "Free: reviewed scripts and repairs use the larger engine cap, respecting custom limits");
      await panel.CheckFreeComposer(Assert,reply,longCode);
    }
  }

  internal partial class PanelApp {
    internal async Task CheckFreeComposer(Action<bool,string> check,string reply,string longCode){
      var saved=profile;
      var previous=service.TestCodex;
      try{
        profile=ModelProfile.Preset(ModelProfile.CodexId);
        await OpenTestDesktop().CheckFree(check,reply,longCode);
      }finally{
        profile=saved;
        service.TestCodex=previous;
        CloseDesktopCommand();
      }
    }

    sealed partial class DesktopCommandView {
      internal async Task CheckFree(Action<bool,string> check,string reply,string longCode){
        async Task Done(){
          for(int i=0;Busy&&i<200;i++)await Task.Delay(20);
          if(Busy)throw new Exception("Free tab timed out");
          owner.Window.UpdateLayout();
        }
        bool Paste(string code){
          var e=new DataObjectPastingEventArgs(new DataObject(DataFormats.UnicodeText,code),false,DataFormats.UnicodeText);
          input.SelectAll();
          input.RaiseEvent(e);
          if(e.CommandCancelled)return false;
          if(input.MaxLength<code.Length)throw new Exception("Pasted source would be truncated");
          input.Text=code;
          return true;
        }
        int calls=0;
        string sent=null,language=null;
        owner.service.TestCodex=(rules,content,image,token,lines)=>{
          calls++;language=rules;sent=content;
          return Task.FromResult(calls==1?reply:calls==2?FreeGeneration.Example:"UNSUPPORTED");
        };
        check(Mode==Engine.Auto&&!engine.IsVisible&&engine.IsEnabled&&!legacyLabel.IsVisible&&editMore.IsVisible&&
          hint.Text.Contains("自动选择")&&input.MaxLength==SceneProgram.FreeLimit&&examples.Children.OfType<Button>().Count()==3,
          "Free: auto is the default, manual choices are in More even with a blank draft");
        await Snapshot("free-compose");
        examples.Children.OfType<Button>().First().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        check(input.Text.Contains("鼠标")&&calls==0&&!Busy,"Free: examples only fill the draft");
        generate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));await Done();
        check(calls==1&&sent==input.Text&&Free&&Mode==Engine.Auto&&language.Contains(FreeGeneration.Language)&&!engine.IsVisible&&
          choices.Items.Count==3&&Current?.Option.Text==FreeGeneration.Example&&Current.Result==null&&run.IsVisible&&
          debug.Visibility==Visibility.Collapsed&&export.Visibility==Visibility.Visible,
          "Free: checked variants wait for confirmation, with export available and no shell action");
        var capture=Checks.CaptureTaskExport(owner.Window,()=>export.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
        check(capture.Record.Origin==SceneProgram.Host&&capture.Record.Command==FreeGeneration.Example&&calls==1,
          "Free: export preserves the program without a conversion turn");
        bool asked=false;
        TestConfirm=item=>{asked=true;return false;};
        Launch();
        check(asked&&!running&&Current.Result==null,"Free: declining launch runs nothing");
        await Snapshot("free-options");
        choices.SelectedIndex=2;
        check(!run.IsVisible&&fix.IsVisible&&notice.IsVisible&&!star.IsVisible&&export.Visibility==Visibility.Collapsed,
          "Free: broken variants show diagnostics and cannot be launched, saved or exported");
        string reviewed=null;
        TestReview=source=>{reviewed=source;return true;};
        Repair(false);await Done();
        check(calls==2&&sent==reviewed&&sent.Contains("自由编程 EeveeJS/1")&&language.Contains(FreeGeneration.Language)&&
          choices.Items.Count==4&&Current.Option.Text==FreeGeneration.Example&&Current.Result==null,
          "Free: reviewed repairs keep the original engine and versions");
        Clear();
        Mode=Engine.Free;
        input.Text="列出系统文件";
        Generate();await Done();
        check(Current==null&&Free&&engine.IsEnabled&&notice.Text.Contains("PowerShell")&&calls==3,
          "Free: unsupported tasks leave the draft available without automatic fallback");
        Mode=Engine.PowerShell;
        check(input.Text=="列出系统文件"&&input.MaxLength==DesktopCommands.PromptLimit&&calls==3,
          "Free: manual mode changes retain the draft and make no request");
        owner.profile=ModelProfile.Unconfigured();
        check(!Paste(longCode+new string(' ',SceneProgram.FreeLimit))&&Mode==Engine.PowerShell&&input.Text=="列出系统文件",
          "Free: excessive pasted code never replaces an existing draft");
        check(Paste(longCode)&&Free&&generate.Content.ToString()=="检查脚本",
          "Free: pasting a complete program in PowerShell mode changes the limit before insertion");
        Generate();await Done();
        check(Current?.Option.Text==longCode&&body.Text==longCode&&body.IsVisible&&Current.Result==null&&
          run.IsVisible&&export.Visibility==Visibility.Visible&&calls==3,
          "Free: full local inspection and preview need no provider or model, with no automatic run");
        Clear();
        Paste(FreeGeneration.Example+"{");
        Generate();await Done();
        check(Current==null&&input.Text.EndsWith("{")&&notice.IsVisible&&calls==3,
          "Free: invalid local code remains editable with its diagnostic and never goes to a provider");
      }
    }
  }
}
#endif
