using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace EeveeIme {
  // Only allow the resources shipped in this assembly. A sample has no user
  // profile, receipt, saved command path or reference to the author's library.
  internal sealed class TerminalSample {
    internal readonly string Id,Title,Hint,Details;
    TerminalSample(string id,string title,string hint,string details){
      Id=id;Title=title;Hint=hint;Details=details;
    }
    internal static readonly TerminalSample[] All={
      new TerminalSample("Rain","窗沿接雨","接住雨滴，调风力和积水","雨水沿窗口上边缘积起。可实时调节雨速、风力和水花大小。"),
      new TerminalSample("Light","鼠标光影","移动光源，看投影变化","根据鼠标位置、窗口和桌面图标的边界绘制光影。可调亮度、颜色和投影。"),
      new TerminalSample("Dust","彩虹粒子","关闭窗口时散成彩色粒子","运行后先预演一次。窗口消失时触发粒子，可调数量、方向和消散时间。"),
      new TerminalSample("Pixel","像素滤镜","实时读取本机屏幕像素","需要 Windows 10 2004 或更高版本。实时在本机内存处理桌面像素，可能增加负载。录屏或共享时可能看到原画面，请勿用于遮挡隐私。"),
      new TerminalSample("Dance","猩猩双人舞","让两只猩猩在主屏上跳舞","在主显示器绘制双人舞，鼠标可穿透动画。"),
      new TerminalSample("Snow","鼠标扫雪","扫开屏幕底部的积雪","雪会落在各个屏幕底部，把鼠标移过积雪即可扫开。")
    };
    internal async Task<TerminalOption> Inspect(CancellationToken token){
      using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Samples."+Id+".txt")){
        if(stream==null)throw new InvalidOperationException("示例资源缺失，请重新安装。");
        string script;
        using(var reader=new StreamReader(stream,new UTF8Encoding(false,true)))
          script=reader.ReadToEnd().TrimEnd('\r','\n');
        return await TerminalOption.Inspect("Windows PowerShell",script,Title,TerminalCommand.Limit,token).ConfigureAwait(false);
      }
    }
  }

  internal sealed partial class TerminalCenter {
    CancellationTokenSource sampleCheck;
    Window sampleWindow;
    void InitSamples(){
      var grid=Get<UniformGrid>("SampleList");
      foreach(var sample in TerminalSample.All){
        var text=new StackPanel();
        text.Children.Add(new TextBlock{Text=sample.Title,FontWeight=FontWeights.SemiBold,FontSize=15});
        text.Children.Add(new TextBlock{Text=sample.Hint,FontSize=12,Margin=new Thickness(0,3,0,0),
          Foreground=SkinUI.Muted,TextWrapping=TextWrapping.Wrap});
        var button=new Button{Content=text,Margin=new Thickness(4),Padding=new Thickness(12,8,12,8),
          HorizontalContentAlignment=HorizontalAlignment.Left,Background=SkinUI.Soft,ToolTip=sample.Details};
        AutomationProperties.SetName(button,"预览"+sample.Title+"，"+sample.Hint);
        button.Click+=async(s,e)=>await PreviewSample(sample);
        grid.Children.Add(button);
      }
      Closed+=(s,e)=>sampleCheck?.Cancel();
    }
    async Task PreviewSample(TerminalSample sample){
      var list=Get<UniformGrid>("SampleList");
      if(closed||!list.IsVisible||sampleCheck!=null)return;
      if(sampleWindow!=null){sampleWindow.Close();sampleWindow=null;}
      using(var check=sampleCheck=new CancellationTokenSource()){
        list.IsEnabled=false;
        Notice("正在本机检查「"+sample.Title+"」…");
        try{
          var item=await sample.Inspect(check.Token);
          if(closed||!list.IsVisible||check.IsCancellationRequested)return;
          Notice();
          Window review=null;
          string Use(TerminalOption option,bool run){
            if(closed||review!=sampleWindow||option!=item||!item.Ready||item.Record==null||
               item.Record.Origin!=item.Host||item.Record.Command!=item.Text)return "请重新选择示例。";
            if(run&&hub.Snapshot().Any(t=>t.Script&&t.Running&&t.Program.Command==item.Text))
              return "该效果正在运行，请先在「当前」中关闭。";
            var error=hub.UsePreview(item.Record,run);
            if(run&&error==null&&!closed){
              SwitchTo(Page.Current);
              tasks.SelectedIndex=tasks.Items.Count-1;
              review.Close();
            }
            return error;
          }
          review=TerminalPreviewWindow.Create(new[]{item},null,o=>Use(o,true),o=>Use(o,false),
            o=>hub.PreviewStarred(o.Record),()=>review.Close(),
            sample.Details+" 停止时请到「当前」点「关闭任务」。");
          review.Title="EEVEE · 示例预览 · "+sample.Title;
          review.Owner=this;
          review.ShowInTaskbar=false;
#if CHECK
          review.WindowStartupLocation=WindowStartupLocation.Manual;
          review.Left=-6000;review.Top=-3000;
#else
          review.WindowStartupLocation=WindowStartupLocation.CenterOwner;
          review.ShowActivated=true;
#endif
          review.Closed+=(s,e)=>{if(sampleWindow==review)sampleWindow=null;};
          review.Show();
          sampleWindow=review;
        }catch(OperationCanceledException)when(check.IsCancellationRequested){}
        catch(Exception ex)when(ex is IOException||ex is InvalidOperationException||ex is ArgumentException){
          Notice("无法预览示例，未执行。"+ex.Message);
        }finally{sampleCheck=null;list.IsEnabled=true;}
      }
    }
  }
}
