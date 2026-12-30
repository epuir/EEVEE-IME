using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace EeveeIme {
  internal static class TaskExportDialog {
#if CHECK
    internal static Action<Window,EffectRecord,double[]> TestShow;
    internal static Func<string,bool> TestMacConsent;
#endif
    static bool ConfirmMac(Window window,string model){
#if CHECK
      if(TestMacConsent!=null)return TestMacConsent(model);
#endif
      return MessageBox.Show(window,"将完整的 Windows 脚本发送给 "+model+" 转成 Mac 脚本？\n\n"+
        "请先检查脚本中的账号、密钥和本机路径。不会附加屏幕截图、聊天记录或运行输出。转换可能消耗模型额度。"+
        "\n\n结果仅供预览，核对后才可导出。","确认 AI 转换",MessageBoxButton.YesNo,MessageBoxImage.Question,
        MessageBoxResult.No)==MessageBoxResult.Yes;
    }
    internal static void Show(Window owner,EffectRecord record,double[] values=null){
#if CHECK
      if(TestShow!=null){TestShow(owner,record,values);return;}
#endif
      try{Create(owner,new TaskExport(record,values)).ShowDialog();}
      catch(Exception ex)when(ex is ArgumentException||ex is InvalidOperationException||ex is TimeoutException){
        MessageBox.Show(owner,ex.Message,"无法导出任务",MessageBoxButton.OK,MessageBoxImage.Information);
      }
    }
    internal static Window Create(Window owner,TaskExport task){
      var work=SystemParameters.WorkArea;
      var window=new Window{Owner=owner,Title="EEVEE · 导出任务",WindowStartupLocation=WindowStartupLocation.CenterOwner,
        Width=Math.Min(work.Width-16,632),Height=Math.Min(work.Height-16,596),
        MinWidth=Math.Min(work.Width-16,488),MinHeight=Math.Min(work.Height-16,540),
        ShowInTaskbar=false,UseLayoutRounding=true,Background=SkinUI.Paper,Foreground=SkinUI.Ink,
        FontFamily=owner.FontFamily,FontSize=14};
      var root=new DockPanel{Margin=new Thickness(22,12,22,20)};
      DesktopWindowFrame.Mount(window,root,"导出任务");
      TextBlock Text(string value,Brush brush,double size=13)=>new TextBlock{
        Text=value,FontSize=size,Foreground=brush,TextWrapping=TextWrapping.Wrap,LineHeight=Math.Ceiling(size*1.55)};
      Button Button(string name,string title,bool primary=false){
        var button=new Button{Name=name,Content=title,MinHeight=36,Padding=new Thickness(14,6,14,6),
          Style=owner.TryFindResource(primary?(object)"primary":typeof(Button)) as Style};
        if(!primary){button.Background=SkinUI.Soft;button.Foreground=SkinUI.Ink;}
        AutomationProperties.SetName(button,title);
        return button;
      }
      var top=new StackPanel();
      DockPanel.SetDock(top,Dock.Top);root.Children.Add(top);
      var header=new DockPanel();
      var theme=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(8,0,0,0),
        ToolTip="独立应用内置 9 款伊布主题，支持切换日夜模式。"};
      DockPanel.SetDock(theme,Dock.Right);
      var themeLabel=Text(task.ThemeName,SkinUI.Muted,12);
      themeLabel.VerticalAlignment=VerticalAlignment.Center;
      theme.Children.Add(themeLabel);
      theme.Children.Add(new Image{Source=task.Portrait,Width=44,Height=44,Margin=new Thickness(8,0,0,0)});
      header.Children.Add(theme);
      var details=new StackPanel();header.Children.Add(details);top.Children.Add(header);
      var heading=Text(task.Title,SkinUI.Ink,18);
      heading.TextWrapping=TextWrapping.NoWrap;heading.TextTrimming=TextTrimming.CharacterEllipsis;
      heading.ToolTip=task.Title;heading.FontWeight=FontWeights.SemiBold;
      details.Children.Add(heading);
      var subtitle=Text(task.Shell+"   ·   "+task.Code.Length.ToString("N0")+" 字符"+(task.Saved?"   ·   已保存的脚本正文":""),SkinUI.Muted);
      details.Children.Add(subtitle);
      string originalSubtitle=subtitle.Text;
      var platforms=new UniformGrid{Rows=1,Columns=2,Margin=new Thickness(-3,14,-3,8)};
      var windows=Button("TargetWindows","Windows");
      var mac=Button("TargetMac","macOS");
      foreach(var button in new[]{windows,mac}){
        button.Margin=new Thickness(3,0,3,0);
        platforms.Children.Add(button);
      }
      top.Children.Add(platforms);
      var formats=new UniformGrid{Rows=1,Columns=3,Margin=new Thickness(-3,0,-3,8)};
      var buttons=new[]{Button("SaveScript","PS1 脚本"),Button("SaveApplication","独立 EXE"),Button("SavePanel","带调节面板的 EXE")};
      var note=Text("",SkinUI.Muted);
      note.Margin=new Thickness(0,0,0,12);
      var views=new UniformGrid{Rows=1,Columns=2,Margin=new Thickness(-3,0,-3,8)};
      var original=Button("ReviewOriginal","原始脚本");
      var result=Button("ReviewMac","Mac 脚本");
      foreach(var button in new[]{original,result}){
        button.Margin=new Thickness(3,0,3,0);
        views.Children.Add(button);
      }
      top.Children.Add(formats);top.Children.Add(views);top.Children.Add(note);
      var bottom=new StackPanel{Margin=new Thickness(0,10,0,0)};
      DockPanel.SetDock(bottom,Dock.Bottom);root.Children.Add(bottom);
      bool sensitive=TerminalRequestPrivacy.IsSensitive(task.Code)||TerminalRequestPrivacy.IsSensitive(task.Title);
      var warning=Text((sensitive?"检测到可能的敏感信息。":"")+TaskExport.Warning,sensitive?SkinUI.Danger:SkinUI.Muted);
      string windowsWarning=warning.Text;
      bottom.Children.Add(warning);
      var reviewed=new CheckBox{Name="MacReviewed",Content="我已核对上方的 Mac 脚本",Foreground=SkinUI.Ink,
        Margin=new Thickness(0,6,0,0),Style=owner.TryFindResource(typeof(CheckBox)) as Style};
      bottom.Children.Add(reviewed);
      var status=Text("",SkinUI.Danger);status.Name="ExportStatus";
      var error=new ScrollViewer{Content=status,MaxHeight=62,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
      bottom.Children.Add(error);
      var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,12,0,0)};
      var cancel=Button("CancelExport","取消");
      var save=Button("Export","选择保存位置…",true);
      save.Margin=new Thickness(10,0,0,0);
      actions.Children.Add(cancel);actions.Children.Add(save);bottom.Children.Add(actions);
      var script=new TextBox{Name="ExportSource",Text=task.Code,IsReadOnly=true,FontFamily=new FontFamily("Consolas, Microsoft YaHei UI"),
        FontSize=13.5,Background=SkinUI.Card,Foreground=SkinUI.Ink,BorderBrush=SkinUI.Border,
        VerticalContentAlignment=VerticalAlignment.Top,TextWrapping=TextWrapping.Wrap,Style=owner.TryFindResource("field") as Style,
        VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(10)};
      AutomationProperties.SetName(script,"即将导出的脚本正文");
      InputMethod.SetIsInputMethodEnabled(script,false);
      var preview=new Grid();
      preview.Children.Add(script);root.Children.Add(preview);
      var eye=MacTaskPackage.IsEye(task);
      bool scene=task.Scene!=null;
      if(scene){
        original.Content=task.Scene.JavaScript!=null?"参数预览":"画面预览";result.Content="脚本正文";
        AutomationProperties.SetName(original,(string)original.Content);
        AutomationProperties.SetName(result,(string)result.Content);
      }
      var eyePanel=eye?EyePreview(task):null;
      if(eye)preview.Children.Add(eyePanel);
      var scenePanel=scene?ScenePreview(task):null;
      if(scene)preview.Children.Add(scenePanel);
      MacScriptConversion converter=null;
      string converted=null;
      bool isMac=false,showResult=false,busy=false;
      var selected=task.Controls>0?ExportFormat.Panel:ExportFormat.Application;
      void Mark(Button b,bool active){
        b.Background=active?SkinUI.Selected:SkinUI.Soft;
        b.Foreground=active?SkinUI.Ink:SkinUI.Muted;
        b.BorderBrush=active?SkinUI.Accent:Brushes.Transparent;b.BorderThickness=new Thickness(1);
        b.FontWeight=active?FontWeights.SemiBold:FontWeights.Normal;
        AutomationProperties.SetItemStatus(b,active?"已选择":"");
      }
      void Enable(){
        views.IsEnabled=platforms.IsEnabled=formats.IsEnabled=reviewed.IsEnabled=!busy;
        save.IsEnabled=!busy&&(!isMac||eye||scene||(showResult?converted!=null&&reviewed.IsChecked==true:
          converter?.Available==true&&ModelService.ShareableText(task.Code,TerminalCommand.Limit)));
      }
      void Render(){
        bool local=isMac&&(eye||scene),ai=isMac&&!local,review=ai&&showResult;
        Visibility When(bool visible)=>visible?Visibility.Visible:Visibility.Collapsed;
        Mark(windows,!isMac);Mark(mac,isMac);
        for(int i=0;i<buttons.Length;i++)Mark(buttons[i],i==(int)selected);
        formats.Visibility=When(!isMac&&!scene);
        theme.Visibility=When(isMac?local:selected!=ExportFormat.Script);
        views.Visibility=When(scene||ai&&converted!=null);
        Mark(original,!showResult);Mark(result,showResult);
        reviewed.Visibility=When(review);
        script.Visibility=When(scene?showResult:!local);
        if(scene)scenePanel.Visibility=When(!showResult);
        if(eye)eyePanel.Visibility=When(local);
        script.Text=review?converted:task.Code;
        script.ScrollToHome();
        AutomationProperties.SetName(script,scene?"跨平台脚本正文":review?"待导出的 Mac 脚本":"Windows 脚本正文");
        subtitle.Text=scene?"EEVEE 跨平台   ·   本机打包，无需再次请求模型":local?"Mac 原生应用   ·   Apple 芯片和 Intel":ai?"AI 转换   ·   "+(converter?.ModelName??"未配置模型"):originalSubtitle;
        subtitle.TextWrapping=TextWrapping.NoWrap;subtitle.TextTrimming=TextTrimming.CharacterEllipsis;subtitle.ToolTip=subtitle.Text;
        note.Text=scene?task.Description(isMac?ExportFormat.MacScene:ExportFormat.Panel):
          local?"在本机生成护眼应用，包含 9 款伊布主题和分屏调节。无需安装 EEVEE。":
          review?"以下是将写入 .command 的完整内容。请检查命令、依赖和文件路径。":
          ai?"将下方 "+task.Shell+" 脚本转换成 macOS 13+ 的 zsh 脚本。仅在你确认后发送正文。":
          task.Description(selected);
        warning.Foreground=SkinUI.Muted;
        warning.Text=local?"适用于 macOS 13 及以上。应用未经 Apple 公证，系统可能阻止打开。":
          scene?"适用于 Windows 10 / 11。内置伊布主题和调节面板，无需安装 EEVEE。":
          review?"转换结果未在 Mac 上运行过。请只分享你理解并信任的代码。":
          ai?"转换可能消耗模型额度。请先检查脚本中的私人信息。":windowsWarning;
        if(ai&&!review&&!ModelService.ShareableText(task.Code,TerminalCommand.Limit)){
          warning.Text="脚本可能含有敏感信息或超出长度限制，未发送。请检查正文后再试。";
          warning.Foreground=SkinUI.Danger;
        }else if(ai&&!review&&converter?.Available!=true)
          warning.Text="请先在「AI 能力」中选择并配置模型，再重新打开导出窗口。";
        else if(scene&&sensitive){warning.Text="内容可能包含个人信息，分享前请核对脚本和标题。";warning.Foreground=SkinUI.Danger;}
        else if(!isMac&&sensitive)warning.Foreground=SkinUI.Danger;
        status.Text="";status.ToolTip=null;
        status.Visibility=Visibility.Collapsed;
        cancel.Content="取消";
        save.Content=local?"导出应用 ZIP…":scene?"导出独立 EXE…":review?"导出脚本 ZIP…":
          ai?(converted==null?"AI 转成 Mac 版…":"重新转换…"):"选择保存位置…";
        AutomationProperties.SetName(save,(string)save.Content);
        Enable();
      }
      reviewed.Checked+=(s,e)=>Enable();reviewed.Unchecked+=(s,e)=>Enable();
      windows.Click+=(s,e)=>{if(!busy){isMac=false;Render();}};
      mac.Click+=(s,e)=>{
        if(busy)return;
        isMac=true;
        if(!eye&&!scene&&converter==null)converter=MacScriptConversion.For(owner);
        Render();
      };
      original.Click+=(s,e)=>{if(!busy){showResult=false;Render();}};
      result.Click+=(s,e)=>{if(!busy&&(scene||converted!=null)){showResult=true;Render();}};
      foreach(var b in buttons){
        var format=(ExportFormat)formats.Children.Count;
        b.Margin=new Thickness(3,0,3,0);b.Padding=new Thickness(3,6,3,6);b.FontSize=13;
        b.Click+=(s,e)=>{if(!busy){selected=format;Render();}};
        formats.Children.Add(b);
      }
      Render();
      var cancelWork=new CancellationTokenSource();
      window.Closed+=(s,e)=>{cancelWork.Cancel();if(!busy)cancelWork.Dispose();};
      cancel.IsCancel=true;
      cancel.Click+=(s,e)=>window.Close();
      save.Click+=async(s,e)=>{
        if(busy||!save.IsEnabled)return;
        var format=!isMac?selected:scene?ExportFormat.MacScene:eye?ExportFormat.MacEye:ExportFormat.MacScript;
        var token=cancelWork.Token;
        bool convert=format==ExportFormat.MacScript&&!showResult;
        if(convert&&(converter==null||!ConfirmMac(window,converter.ModelName)))return;
        if(!convert&&format==ExportFormat.MacScript&&(converted==null||reviewed.IsChecked!=true))return;
        busy=true;Enable();
        status.Foreground=SkinUI.Muted;status.Visibility=Visibility.Visible;
        status.Text="请选择文件保存位置…";
        try{
          if(convert){
            status.Text="正在转换，关闭窗口可取消…";
            string code=await converter.ConvertAsync(task.Shell,task.Code,token);
            token.ThrowIfCancellationRequested();
            if(!converter.Available)throw new InvalidOperationException("当前模型已更换，请重新打开导出窗口。");
            converted=code;showResult=true;reviewed.IsChecked=false;Render();
            return;
          }
          var picker=new SaveFileDialog{
            Title="导出任务",Filter=isMac?"Mac 压缩包 (*.zip)|*.zip":format==ExportFormat.Script?"PowerShell 脚本 (*.ps1)|*.ps1":"Windows 应用程序 (*.exe)|*.exe",
            DefaultExt=TaskExport.Extension(format),AddExtension=true,FileName=task.FileName(format),
            OverwritePrompt=true,CheckPathExists=true,RestoreDirectory=true};
          if(picker.ShowDialog(window)!=true){status.Visibility=Visibility.Collapsed;return;}
          string path=picker.FileName;
          bool replace=File.Exists(path);
          bool privateContent=isMac&&!scene?TerminalRequestPrivacy.IsSensitive(task.Title)||
            (format==ExportFormat.MacScript&&TerminalRequestPrivacy.IsSensitive(converted)):sensitive;
          if(privateContent&&MessageBox.Show(window,"脚本或标题可能含有私人信息，接收者可以读取全部内容。已核对并继续保存？",
              "核对导出内容",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes){
            status.Visibility=Visibility.Collapsed;return;
          }
          status.Text=isMac?"正在本机打包 Mac 版…":format==ExportFormat.Script?"正在检查并导出脚本…":"正在本机检查并生成独立应用…";
          await Task.Run(()=>{
            var bytes=format==ExportFormat.MacScript?MacTaskPackage.Script(task,converted,token):task.Build(format,token);
            TaskExport.Save(path,format,bytes,replace,token);
          },token);
          if(!window.IsVisible)return;
          status.Foreground=SkinUI.Success;
          status.Text="已保存到 "+path;
          status.ToolTip=path;
          cancel.Content="完成";
          save.Content="另存为…";
        }catch(OperationCanceledException){ }
        catch(Exception ex){
          if(!window.IsVisible)return;
          status.Foreground=SkinUI.Danger;
          status.Text=(convert?"转换失败。":"导出失败。")+ex.Message;
          status.ToolTip=status.Text;
        }finally{
          busy=false;
          if(window.IsVisible)Enable();
          else cancelWork.Dispose();
        }
      };
      return window;
    }
    static FrameworkElement ScenePreview(TaskExport task){
      if(task.Scene.JavaScript!=null){
        var stack=new StackPanel();
        stack.Children.Add(new TextBlock{Text="运行后可实时调节",FontSize=17,FontWeight=FontWeights.SemiBold,Foreground=SkinUI.Ink});
        stack.Children.Add(new TextBlock{Text="请核对脚本。预览和导出不会运行程序。",Foreground=SkinUI.Muted,FontSize=13,
          Margin=new Thickness(0,5,0,14)});
        var grid=new UniformGrid{Columns=2};
        var values=task.ExportValues;
        using(var panel=ScriptPanel.Parse(task.Code)){
          for(int i=0;i<panel.Items.Length;i++){
            var item=panel.Items[i];
            double v=values[i];
            var row=new DockPanel();
            if(item.Kind=="color"){
              row.Children.Add(new Border{Background=new SolidColorBrush(Color.FromRgb((byte)((int)v>>16),(byte)((int)v>>8),(byte)(int)v)),
                CornerRadius=new CornerRadius(6),Width=12,Height=12,Margin=new Thickness(0,0,7,0)});
            }
            string label=item.Kind=="choice"?item.Options[(int)v]:item.Kind=="toggle"?(v==1?"开":"关"):
              item.Kind=="color"?"#"+((int)v).ToString("X6"):v.ToString("0.######");
            var value=new TextBlock{Text=label,Foreground=SkinUI.Accent,TextTrimming=TextTrimming.CharacterEllipsis,
              MaxWidth=110,ToolTip=label,Margin=new Thickness(8,0,0,0)};
            DockPanel.SetDock(value,Dock.Right);
            row.Children.Add(value);
            row.Children.Add(new TextBlock{Text=item.Label,ToolTip=item.Label,Foreground=SkinUI.Ink,TextTrimming=TextTrimming.CharacterEllipsis});
            grid.Children.Add(new Border{Child=row,CornerRadius=new CornerRadius(7),Background=SkinUI.Soft,
              Padding=new Thickness(12,9,12,9),Margin=new Thickness(0,0,7,7)});
          }
        }
        stack.Children.Add(grid);
        return new Border{Name="ScenePreview",Background=SkinUI.Card,CornerRadius=new CornerRadius(9),
          BorderThickness=new Thickness(1),BorderBrush=SkinUI.Border,Padding=new Thickness(18,16,12,12),
          Child=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=stack}};
      }
      // Draw the same first frame as the player, without capturing the desktop
      // or starting a process. The gradient belongs to the example background.
      var frame=SceneRenderer.Draw(task.Scene,task.ExportValues,0,1280,720);
      var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap(1280,720,96,96,PixelFormats.Pbgra32);
      bitmap.Render(frame);bitmap.Freeze();
      var preview=new Grid();
      preview.Children.Add(new Image{Source=bitmap,Stretch=Stretch.Uniform});
      preview.Children.Add(new Border{Background=new SolidColorBrush(Color.FromArgb(170,18,22,32)),CornerRadius=new CornerRadius(5),
        Padding=new Thickness(8,4,8,4),Margin=new Thickness(10),HorizontalAlignment=HorizontalAlignment.Left,
        VerticalAlignment=VerticalAlignment.Bottom,IsHitTestVisible=false,
        Child=new TextBlock{Text="首帧示意 · 背景不随应用导出",Foreground=Brushes.White,FontSize=12}});
      return new Border{Name="ScenePreview",CornerRadius=new CornerRadius(9),Child=preview,
        Background=new LinearGradientBrush(Color.FromRgb(33,50,76),Color.FromRgb(91,99,146),32)};
    }
    static FrameworkElement EyePreview(TaskExport task){
      var values=task.ExportValues;
      var stack=new StackPanel();
      void Caption(string text)=>stack.Children.Add(new TextBlock{Text=text,Foreground=SkinUI.Muted,FontSize=13,
        Margin=new Thickness(0,0,0,8)});
      void Row(params string[] labels){
        var row=new UniformGrid{Rows=1,Columns=3};
        foreach(string label in labels)
          row.Children.Add(new Border{Background=SkinUI.Soft,CornerRadius=new CornerRadius(7),Padding=new Thickness(8,9,8,9),
            Margin=new Thickness(0,0,6,6),Child=new TextBlock{Text=label,Foreground=SkinUI.Ink,FontSize=13,
              HorizontalAlignment=HorizontalAlignment.Center}});
        stack.Children.Add(row);
      }
      Caption((task.Live?"当前设置":"默认设置")+"    ·    "+(values[0]>0?"启动时开启护眼":"启动时关闭护眼"));
      Row($"亮度降低  {values[1]}%",$"暖色强度  {values[2]}%",$"护眼色  #{(int)values[3]:X6}");
      stack.Children.Add(new Border{Height=12});
      Caption("分屏强度    ·    屏幕顺序以 Mac 为准");
      string Screen(int i)=>"屏幕 "+(i+1)+"    "+(values[i+4]>0?values[i+10]+"%":"已关闭");
      Row(Screen(0),Screen(1),Screen(2));Row(Screen(3),Screen(4),Screen(5));
      return new Border{Name="MacEyePreview",Background=SkinUI.Card,CornerRadius=new CornerRadius(9),
        BorderThickness=new Thickness(1),BorderBrush=SkinUI.Border,Padding=new Thickness(18,16,12,12),
        Child=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=stack}};
    }
  }
}
