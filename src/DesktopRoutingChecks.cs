#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckDesktopRouting(){
      void Expect(DesktopRouting.Route route,params string[] prompts){
        foreach(var text in prompts)Assert(DesktopRouting.Resolve(text)==route,"Desktop route "+route+" · "+text);
      }
      Expect(DesktopRouting.Route.Free,"让桌面飘雪，可以调节雪花的速度和密度","屏幕上下雨","做一个可调节的护眼工具",
        "让一只猫在屏幕上跑","在桌面上显示 10 秒倒计时","创建星球粒子动画","用鼠标控制流星轨迹",
        "做一个 Windows 和 Mac 都能用的时钟","macOS 上的倒计时","跨平台画烟花","制作三维投影，导出 .app",
        "让屏幕出现星光，不需要 PowerShell","不用读写文件，画一个旋转的星球","打开护眼模式","给鼠标加拖尾",
        "Create a cross-platform clock","Make a desktop snow animation","Windows 上做一只桌面宠物",
        "桌面弹出倒计时，10秒后自动关闭窗口","做一个 Windows 和 Mac 都能运行的动画，导出exe文件");
      Expect(DesktopRouting.Route.PowerShell,"查看这台电脑的磁盘可用空间","检查窗口状态","批量重命名桌面图片",
        "整理桌面上的所有文件","把下载目录里的雪花图片移到桌面","倒计时十秒后关机","读取并显示剪贴板内容",
        "获取 MAC 地址","打开记事本","显示 CPU 使用率","结束占用端口的进程","清理系统垃圾","显示网卡速度",
        "帮我自动点击鼠标","开机自动打开浏览器","查看剩余内存","下载一个飘雪壁纸到桌面","用 PowerShell 做一个倒计时",
        "只在终端中显示飘雪效果","不要跨平台，帮我整理桌面文件","check disk space","list files on desktop","get MAC address",
        "做一个图片压缩工具","看看电脑开机多久了","把音量调低一点","查看电脑硬件配置","定时打开 Chrome");
      Expect(DesktopRouting.Route.Unsupported,"跨平台整理文件夹","Windows 和 macOS 都能用的自动备份工具",
        "帮我写一个苹果电脑的剪贴板管理器","做个 Mac 系统监控，显示 GPU 温度","rename files on Mac",
        "跨平台显示实时 CPU 使用率","做一个同时支持 Windows 和 Mac 的关机倒计时");
      foreach(int id in ModelProfile.Providers){
        var writer=ModelProfile.Preset(id);
        if(!writer.Codex())writer.Secret="synthetic-route-only";
        if(id==1)writer.Model="deepseek-v4-pro";
        if(id==2){writer.Model="offline-auto";writer.Base="https://example.invalid/v1";}
        if(writer.Aioa)writer.AioaModelId="auto-aioa";
        var api=new SimulatedAPI();
        using(var client=new ModelService(api))
        using(var book=new TaskBook(Path.Combine(folder,"desktop-auto-"+id),writer)){
          int calls=0;
          string sent=null;
          api.onBody=text=>{
            if(writer.Codex()||text.Contains("image_url"))throw new Exception("Unexpected API or picture");
            sent=text;calls++;
          };
          client.TestCodex=(rules,text,image,token,lines)=>{
            if(!writer.Codex()||image!=null)throw new Exception("Unexpected Codex route or picture");
            sent=rules+"\n"+text;calls++;
            return Task.FromResult(api.forced);
          };
          await panel.WithWritingModel(writer,client,book,async ()=>{
            await panel.TestAutomaticModes(Assert,answer=>api.forced=answer,()=>calls,()=>sent);
            if(!writer.Codex())Assert(api.key==writer.Secret&&api.url==writer.Endpoint()&&api.body.Contains(writer.Adapter.ModelId(writer)),
              "Auto: original model and endpoint used · "+writer.Name());
          });
        }
      }
    }
  }

  internal partial class PanelApp {
    internal async Task TestAutomaticModes(Action<bool,string> check,Action<string> answer,Func<int> calls,Func<string> sent){
      try{await OpenTestDesktop().CheckAutomaticModes(check,answer,calls,sent);}
      finally{CloseDesktopCommand();}
    }
    sealed partial class DesktopCommandView {
      internal async Task CheckAutomaticModes(Action<bool,string> check,Action<string> answer,Func<int> calls,Func<string> sent){
        string who=" · "+owner.profile.Name();
        string ps="[[TERMINAL]]\n[[SHELL:ps]]\n"+CommandChoice.Tag+"\nWrite-Output 42"+CommandChoice.InfoTag+"数值\n"+
          "Write-Output '42'"+CommandChoice.InfoTag+"文本";
        void Click(Button b){
          if(!b.IsVisible||!b.IsEnabled)throw new Exception("Missing button "+b.Content);
          b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
          owner.Window.UpdateLayout();
        }
        async Task Submit(string text){
          input.Text=text;Click(generate);
          for(int i=0;Busy&&i<300;i++)await Task.Delay(20);
          if(Busy)throw new Exception("Desktop auto timeout");
          owner.Window.UpdateLayout();
        }
        async Task Choose(Engine choice,bool snapshot=false){
          var original=input.Text;int count=calls();
          Click(editMore);await Task.Delay(70);
          var menu=(FrameworkElement)extra.Child;
          menu.UpdateLayout();
          var buttons=engine.Children.OfType<Button>().ToArray();
          check(extra.IsOpen&&engine.IsVisible&&buttons.Length==3&&
            buttons.Select(b=>AutomationProperties.GetName(b)).SequenceEqual(new[]{"自动选择","自由编程","PowerShell"})&&
            buttons.Single(b=>AutomationProperties.GetItemStatus(b)=="已选择").Tag.Equals(Mode),"Auto: checked More action"+who);
          if(snapshot){
            var frame=new RenderTargetBitmap((int)Math.Ceiling(menu.ActualWidth),(int)Math.Ceiling(menu.ActualHeight),96,96,PixelFormats.Pbgra32);
            frame.Render(menu);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(frame));
            using(var output=File.Create(Path.Combine(Environment.GetEnvironmentVariable("EEVEE_DESKTOP_PREVIEW")??Path.GetTempPath(),"auto-menu.png")))encoder.Save(output);
          }
          Click(buttons.Single(b=>b.Tag.Equals(choice)));
          check(!extra.IsOpen&&Mode==choice&&calls()==count&&input.Text==original,"Auto: select "+choice+" without altering draft or sending"+who);
        }
        check(Mode==Engine.Auto&&editMore.IsVisible&&!engine.IsVisible,"Auto: no mode picker in composer"+who);
        answer(FreeGeneration.Example);
        await Submit("做一个桌面飘雪特效");
        check(calls()==1&&sent().Contains("EeveeJS/1")&&Free&&Current?.Option.Host==SceneProgram.Host&&Current.Result==null&&
          Current.Option.Ready&&hint.Text.Contains("自由编程"),"Auto: effect preview only"+who+" "+notice.Text);
        var kept=Current;
        Click(more);
        await Task.Delay(60);
        check(engine.IsVisible&&engineTitle.Text.Contains("新建标签"),"Auto: explains how to keep the existing result"+who);
        Click(engine.Children.OfType<Button>().Single(b=>(Engine)b.Tag==Engine.PowerShell));
        var second=owner.desktopCommand;
        check(second!=this&&second.Mode==Engine.PowerShell&&second.input.Text==input.Text&&!second.Busy&&
          second.Current==null&&Current==kept&&Mode==Engine.Auto&&Free&&calls()==1,
          "Auto: switching after generation preserves original results and makes a separate unsent draft"+who);
        owner.RemoveDesktopCard(second);
        owner.Window.UpdateLayout();
        Clear();
        answer(ps);
        await Submit("查看磁盘可用空间");
        check(calls()==2&&!sent().Contains("EeveeJS/1")&&ActiveEngine==Engine.PowerShell&&Current?.Option.Host==DesktopCommands.Host&&
          Current.Result==null&&Current.Option.Ready&&hint.Text.Contains("PowerShell"),"Auto: system preview only"+who+" "+notice.Text);
        Clear();
        answer(FreeGeneration.Example);
        await Submit("给 Windows 和 Mac 做一个旋转的星球");
        check(calls()==3&&Free&&sent().Contains("EeveeJS/1")&&Current?.Option.Ready==true&&Current.Result==null,
          "Auto: portable choice"+who);
        Clear();
        await Submit("在 Mac 和 Windows 上批量重命名文件");
        check(calls()==3&&Current==null&&notice.Text.Contains("PowerShell")&&notice.Text.Contains("未发送")
          &&editMore.IsVisible&&engine.IsEnabled,"Auto: portable system operations do not fall back to Windows"+who);
        if(!owner.profile.Codex())return;
        await Choose(Engine.PowerShell,true);
        answer(ps);
        await Submit(input.Text);
        check(calls()==4&&Current?.Option.Host==DesktopCommands.Host&&Current.Result==null,"Auto: explicit Windows override");
        Clear();input.Text="列出磁盘空间";
        await Choose(Engine.Free);
        answer("UNSUPPORTED");
        await Submit(input.Text);
        check(calls()==5&&Current==null&&sent().Contains("EeveeJS/1")&&notice.Text.Contains("PowerShell"),
          "Auto: manual free override, no silent fallback");
        await Choose(Engine.Auto);
        await Submit("在屏幕上显示倒计时");
        check(question!=null&&notice.Text.Contains("多久")&&Free&&input.Text==""&&calls()==5,"Auto: local inline question");
        answer(FreeGeneration.Example);
        await Submit("10");
        check(calls()==6&&sent().Contains("10 秒")&&Free&&Current?.Option.Ready==true&&Current.Result==null,"Auto: answer keeps scene engine");
        Clear();
        await Submit(SceneGeneration.Example);
        check(Mode==Engine.Auto&&LegacySource&&calls()==6&&Current?.Option.Ready==true,"Auto: local legacy paste");
        Clear();
        await Submit(FreeGeneration.Example);
        check(Mode==Engine.Auto&&Free&&calls()==6&&Current?.Option.Ready==true,"Auto: local free paste");
        Clear();
        await Submit("Bearer synthetic_test_secret");
        check(calls()==6&&Current==null&&notice.Text.Contains("未发送"),"Auto: sensitive draft stays local");
      }
    }
  }
}
#endif
