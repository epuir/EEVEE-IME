using System;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Shell;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace EeveeIme {
  internal static class Player {
    [STAThread] static void Main(string[] args){
      try{
        if(args.Length==1&&args[0]==SceneProgram.Argument){
          var task=PortableTask.Load();
          Environment.ExitCode=task.Shell==SceneProgram.Host?SceneProgram.Worker(task.Code):2;
          return;
        }
        var app=new Application{ShutdownMode=ShutdownMode.OnMainWindowClose};
        // The template is a fixed embedded resource. Script, title and output
        // are only assigned to text properties and are never parsed as XAML.
        using(var source=Assembly.GetExecutingAssembly().GetManifestResourceStream("Player.xaml")){
          var window=(Window)XamlReader.Load(source);
          var player=new PlayerWindow(window,PortableTask.Load());
          app.Run(window);
          GC.KeepAlive(player);
        }
      }catch(Exception ex){
        MessageBox.Show(ex.GetBaseException().Message,"无法打开独立任务",MessageBoxButton.OK,MessageBoxImage.Error);
        Environment.ExitCode=1;
      }
    }
  }

  internal sealed class PlayerWindow:Forms.IWin32Window {
    const string Project="https://github.com/epuir/EEVEE-IME";
    readonly Window window;
    readonly PortableTask task;
    readonly TextBox script,output;
    readonly ScrollViewer tune;
    readonly StackPanel tuning;
    readonly UniformGrid gallery;
    readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(180)};
    readonly DispatcherTimer copyTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
    TerminalJob job;
    string previous;
    int draining,skinId;
    bool updating,dark;
    Action refresh;
    IntPtr Forms.IWin32Window.Handle=>new WindowInteropHelper(window).Handle;
    T Get<T>(string name) where T:FrameworkElement=>(T)window.FindName(name);
    Button B(string name)=>Get<Button>(name);
    TextBlock Label(string name)=>Get<TextBlock>(name);
    void On(string name,Action click)=>B(name).Click+=(s,e)=>click();
    static void Show(UIElement control,bool visible)=>control.Visibility=visible?Visibility.Visible:Visibility.Collapsed;
    static void Tint(FrameworkElement element,DependencyProperty property,string key)=>element.SetResourceReference(property,key);

    internal PlayerWindow(Window host,PortableTask data){
      window=host;task=data;
      var area=SystemParameters.WorkArea;
      window.Width=Math.Min(718,area.Width-12);window.Height=Math.Min(580,area.Height-12);
      window.MinWidth=Math.Min(530,window.Width);window.MinHeight=Math.Min(455,window.Height);
      window.Title=task.Title+" · EEVEE 独立任务";
      WindowChrome.SetWindowChrome(window,new WindowChrome{GlassFrameThickness=new Thickness(0),
        CaptionHeight=42,ResizeBorderThickness=new Thickness(6),CornerRadius=new CornerRadius(12),UseAeroCaptionButtons=false});
      On("Minimize",()=>window.WindowState=WindowState.Minimized);
      On("Maximize",()=>window.WindowState=window.WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized);
      window.StateChanged+=(s,e)=>{
        bool large=window.WindowState==WindowState.Maximized;
        B("Maximize").Content=large?"\uE923":"\uE922";
        AutomationProperties.SetName(B("Maximize"),large?"还原":"最大化");
        ((Border)window.Content).Padding=new Thickness(large?7:0);
      };
      On("Close",window.Close);
      Label("TitleLabel").Text=task.Title;Label("TitleLabel").ToolTip=task.Title;
      Label("Shell").Text=task.Shell==SceneProgram.Host?"EEVEE 跨平台":task.Shell;
      Label("Directory").Text=AppDomain.CurrentDomain.BaseDirectory;
      Label("Directory").ToolTip="工作目录  "+AppDomain.CurrentDomain.BaseDirectory;
      script=Get<TextBox>("Script");output=Get<TextBox>("Output");
      tune=Get<ScrollViewer>("Tune");tuning=Get<StackPanel>("Tuning");
      script.Text=task.Code;
      gallery=Get<UniformGrid>("Gallery");
      BuildGallery();
      On("ThemeMenu",()=>Show(gallery,gallery.Visibility!=Visibility.Visible));
      On("Night",()=>SetTheme(skinId,!dark));
      window.PreviewKeyDown+=(s,e)=>{
        if(e.Key==Key.Escape&&gallery.IsVisible){Show(gallery,false);B("ThemeMenu").Focus();e.Handled=true;}
      };
      SetTheme(task.SkinId,task.Dark);
      B("GitHub").ToolTip="访问项目主页  "+Project;
      AutomationProperties.SetHelpText(B("GitHub"),Project);
      On("GitHub",()=>{
        // No script content, parameters, working directory or tracking tags.
        try{Process.Start(new ProcessStartInfo(Project){UseShellExecute=true})?.Dispose();}
        catch(Exception ex)when(ex is System.ComponentModel.Win32Exception||ex is InvalidOperationException||ex is System.Security.SecurityException){
          MessageBox.Show(window,"未能打开默认浏览器。项目主页为\n"+Project,"GitHub",MessageBoxButton.OK,MessageBoxImage.Information);
        }
      });
      On("ShowScript",()=>ShowPage(script));On("ShowOutput",()=>ShowPage(output));
      On("Adjust",()=>ShowPage(tune));
      On("Reset",()=>{if(job?.Panel!=null){job.Panel.Reset();RefreshValues();}});
      On("Copy",()=>{
        copyTimer.Stop();
        try{
          string value=script.IsVisible?task.Code:output.Text;
          if(value.Length==0)return;
          Clipboard.SetText(value);
          Label("CopyCaption").Text="已复制";
        }catch(System.Runtime.InteropServices.ExternalException){Label("CopyCaption").Text="请重试";}
        copyTimer.Start();
      });
      copyTimer.Tick+=(s,e)=>{copyTimer.Stop();Label("CopyCaption").Text="复制";};
      On("Run",Launch);On("Stop",()=>Finish("已停止",true));
      timer.Tick+=(s,e)=>Poll();
      window.Closed+=(s,e)=>{timer.Stop();copyTimer.Stop();job?.Dispose();job=null;};
      ShowPage(script);
      State(task.Shell==SceneProgram.Host?"点击运行后可实时调节。关闭窗口会移除屏幕效果。":
        task.WithPanel&&!ScriptPanel.Marked(task.Code)?"脚本未声明可调参数。请核对内容后再运行。":"请核对脚本和工作目录，只运行可信代码。");
    }

    static Color Mix(Color a,Color b,int weight){
      byte Channel(byte x,byte y)=>(byte)((x*(100-weight)+y*weight)/100);
      return Color.FromRgb(Channel(a.R,b.R),Channel(a.G,b.G),Channel(a.B,b.B));
    }
    void SetTheme(int id,bool night){
      skinId=id;dark=night;
      var skin=SkinCatalog.Get(id,night);
      bool high=SystemParameters.HighContrast;
      Color paper=high?SystemColors.WindowColor:skin.Paper;
      Color ink=high?SystemColors.WindowTextColor:skin.Ink;
      Color card=high?paper:night?skin.Wash:Colors.White;
      Color accent=high?SystemColors.HighlightColor:skin.Accent;
      Color soft=high?paper:skin.Soft;
      Color line=high?ink:skin.Border;
      var resources=Application.Current.Resources;
      void Paint(string key,Color color)=>resources[key]=new SolidColorBrush(color);
      Paint("Paper",paper);Paint("Ink",ink);Paint("Card",card);Paint("Accent",accent);
      Paint("Muted",high?ink:Mix(ink,paper,22));
      Paint("Line",line);Paint("Soft",soft);
      Paint("Edge",high?line:Mix(card,ink,night?15:12));
      Paint("Rail",high?line:Mix(card,ink,night?23:18));
      Paint("OnAccent",high?SystemColors.HighlightTextColor:night?paper:Colors.White);
      Paint("Selected",high?paper:skin.Selected);Paint("Highlight",high?paper:skin.Highlight);
      Paint("Spark",night?accent:Mix(accent,skin.Highlight,54));
      Paint("Cloud",high?paper:night?Mix(line,paper,28):Colors.White);
      resources["Sky"]=new LinearGradientBrush(high?paper:night?card:Mix(Colors.White,soft,68),
        high?paper:night?skin.Selected:Mix(Colors.White,line,49),-10);
      resources["Paw"]=EeveeArt.PawFor(accent);resources["Mascot"]=skin.Buddy;
      window.Icon=id==0?EeveeArt.Face:skin.Buddy;
      var mode=night?"夜间":"日间";
      B("ThemeMenu").ToolTip=skin.Name+" · "+mode+"   切换主题";
      B("Night").ToolTip=night?"切换到日间":"切换到夜间";
      AutomationProperties.SetItemStatus(B("ThemeMenu"),skin.Name);
      AutomationProperties.SetItemStatus(B("Night"),mode);
      Get<Path>("LightGlyph").Data=Geometry.Parse(night?
        "M9 5 A4 4 0 1 1 8.999 5 M9 0 V2 M9 16 V18 M0 9 H2 M16 9 H18 M2.6 2.6 L4 4 M14 14 L15.4 15.4 M2.6 15.4 L4 14 M14 4 L15.4 2.6":
        "M7 1 A8 8 0 1 0 16 10 A7 7 0 0 1 7 1 Z");
      for(int i=0;i<gallery.Children.Count;i++){
        var button=(Button)gallery.Children[i];
        Tint(button,Control.BackgroundProperty,id==i?"Selected":"Card");
        Tint(button,Control.BorderBrushProperty,id==i?"Accent":"Edge");
        AutomationProperties.SetItemStatus(button,id==i?"已选择":"");
      }
    }
    void BuildGallery(){
      for(int i=0;i<SkinCatalog.Count;i++){
        int id=i;
        var skin=SkinCatalog.Get(id);
        var face=new StackPanel();
        face.Children.Add(new Image{Source=skin.Buddy,Width=38,Height=38});
        face.Children.Add(new TextBlock{Text=skin.Name,TextAlignment=TextAlignment.Center,FontSize=11,Margin=new Thickness(0,3,0,0)});
        var button=new Button{Content=face,Margin=new Thickness(2,0,2,0),Padding=new Thickness(0,6,0,6),ToolTip=skin.Name};
        AutomationProperties.SetAutomationId(button,"Theme"+i);
        AutomationProperties.SetName(button,skin.Name);
        button.Click+=(s,e)=>SetTheme(id,dark);
        gallery.Children.Add(button);
      }
    }
    void ShowPage(FrameworkElement page){
      bool running=job!=null;
      Show(B("Run"),!running);Show(B("Stop"),running);
      Show(B("Adjust"),task.WithPanel&&job?.Panel!=null);
      Show(B("Reset"),running&&page==tune);Show(B("Copy"),page!=tune);
      Show(script,page==script);Show(output,page==output);Show(tune,page==tune);
      B("ShowScript").Tag=page==script?"active":null;
      B("ShowOutput").Tag=page==output?"active":null;
      B("Adjust").Tag=page==tune?"active":null;
      copyTimer.Stop();Label("CopyCaption").Text="复制";
    }
    void State(string text){Label("Status").Text=text;Label("Status").ToolTip=text;}
    void Launch(){
      if(job!=null)return;
      previous=null;draining=0;output.Clear();
      try{
        job=task.Start();
        bool controls=task.WithPanel&&job.Panel!=null;
        if(controls)Bind(job.Panel);
        State("运行中，关闭窗口会停止本次任务。");
        ShowPage(controls?(FrameworkElement)tune:output);
        timer.Start();
      }catch(Exception e){
        output.Text=e.Message;
        Finish("启动失败，请查看运行输出",false);
      }
    }
    void UpdateOutput(){
      string text=job.OutputText,errors=job.ErrorText;
      if(errors.Length!=0)text+=(text.Length==0?"":"\r\n\r\n")+"错误输出\r\n"+errors;
      if(previous==text)return;
      previous=text;
      int start=output.SelectionStart,count=output.SelectionLength;
      bool tail=count==0&&start==output.Text.Length;
      output.Text=text;
      if(tail){output.CaretIndex=text.Length;output.ScrollToEnd();}
      else output.Select(Math.Min(start,text.Length),Math.Min(count,Math.Max(0,text.Length-start)));
    }
    void Poll(){
      if(job==null)return;
      bool done=!job.Running&&(job.OutputComplete||++draining>=12);
      UpdateOutput();
      if(!done)return;
      int? exit=job.ExitCode;
      bool errors=job.ErrorText.Length>0;
      string result=exit==0?(errors?"已结束，有错误输出":"已完成"):exit==null?"已结束":"运行失败";
      Finish(result+(exit.HasValue?" · 退出码 "+exit:""),false);
    }
    void Finish(string message,bool stopping){
      timer.Stop();
      if(stopping&&job!=null)UpdateOutput();
      job?.Dispose();job=null;refresh=null;
      State(message);
      if(output.Text.Length==0)output.Text="本次任务没有输出。";
      ShowPage(output);
    }
    void RefreshValues(){
      updating=true;
      try{refresh?.Invoke();}finally{updating=false;}
    }
    void Bind(ScriptPanel panel){
      tuning.Children.Clear();refresh=null;
      for(int i=0;i<panel.Items.Length;i++){
        var item=panel.Items[i];
        var row=new Grid{MinHeight=49};
        row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
        row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(2,GridUnitType.Star)});
        var label=new TextBlock{Text=item.Label,TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=item.Label,
          Margin=new Thickness(0,0,12,0),VerticalAlignment=VerticalAlignment.Center};
        row.Children.Add(label);
        var control=Editor(panel,item,i);Grid.SetColumn(control,1);row.Children.Add(control);
        tuning.Children.Add(row);
        if(i+1<panel.Items.Length){
          var divider=new Border{Height=1};Tint(divider,Border.BackgroundProperty,"Edge");
          tuning.Children.Add(divider);
        }
      }
      RefreshValues();tune.ScrollToTop();
    }
    FrameworkElement Editor(ScriptPanel panel,ScriptPanel.Item item,int index){
      void Write(double value){if(!updating&&job?.Panel==panel)panel.Set(index,value);}
      void Identify(FrameworkElement control){
        AutomationProperties.SetAutomationId(control,"Parameter"+index);
        AutomationProperties.SetName(control,item.Label);
        control.VerticalAlignment=VerticalAlignment.Center;
      }
      if(item.Kind=="toggle"){
        var box=new CheckBox{HorizontalAlignment=HorizontalAlignment.Right};
        Identify(box);
        box.Checked+=(s,e)=>Write(1);box.Unchecked+=(s,e)=>Write(0);
        refresh+=()=>box.IsChecked=panel.Value(index)==1;
        return box;
      }
      if(item.Kind=="choice"){
        var list=new ComboBox{MinWidth=140,MinHeight=32,HorizontalAlignment=HorizontalAlignment.Right,ItemsSource=item.Options};
        Identify(list);
        list.SelectionChanged+=(s,e)=>{if(list.SelectedIndex>=0)Write(list.SelectedIndex);};
        refresh+=()=>list.SelectedIndex=(int)panel.Value(index);
        return list;
      }
      if(item.Kind=="color"){
        var content=new StackPanel{Orientation=Orientation.Horizontal};
        var chip=new Border{Width=17,Height=17,CornerRadius=new CornerRadius(5),Margin=new Thickness(0,0,8,0),BorderThickness=new Thickness(1)};
        Tint(chip,Border.BorderBrushProperty,"Edge");
        var hex=new TextBlock{FontFamily=new FontFamily("Consolas"),FontSize=14,VerticalAlignment=VerticalAlignment.Center};
        content.Children.Add(chip);content.Children.Add(hex);
        var picker=new Button{Content=content,Padding=new Thickness(11,6,11,6),HorizontalAlignment=HorizontalAlignment.Right};
        Identify(picker);Tint(picker,Control.BackgroundProperty,"Soft");
        picker.Click+=(s,e)=>{
          using(var dialog=new Forms.ColorDialog{FullOpen=true,AnyColor=true,Color=System.Drawing.Color.FromArgb((int)panel.Value(index)|unchecked((int)0xff000000))}){
            if(dialog.ShowDialog(this)!=Forms.DialogResult.OK||job?.Panel!=panel)return;
            Write(dialog.Color.ToArgb()&0xffffff);RefreshValues();
          }
        };
        refresh+=()=>{
          int rgb=(int)panel.Value(index);
          hex.Text="#"+rgb.ToString("X6");
          chip.Background=new SolidColorBrush(Color.FromRgb((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb));
        };
        return picker;
      }
      decimal min=(decimal)item.Min,max=(decimal)item.Max,step=(decimal)item.Step;
      int ticks=(int)decimal.Ceiling((max-min)/step);
      var slider=new Slider{Minimum=0,Maximum=ticks,SmallChange=1,LargeChange=Math.Max(1,ticks/10),
        TickFrequency=1,IsSnapToTickEnabled=true,IsMoveToPointEnabled=true};
      Identify(slider);
      var number=new TextBlock{FontSize=14,FontWeight=FontWeights.SemiBold,TextAlignment=TextAlignment.Center};
      Tint(number,TextBlock.ForegroundProperty,"Accent");
      var value=new Border{CornerRadius=new CornerRadius(7),Padding=new Thickness(8,4,8,4),MinWidth=55,
        VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(15,0,0,0),Child=number};
      Tint(value,Border.BackgroundProperty,"Soft");
      void Render()=>number.Text=panel.Value(index).ToString("0.######",CultureInfo.InvariantCulture);
      slider.ValueChanged+=(s,e)=>{
        Write((double)Math.Min(max,min+step*(decimal)Math.Round(slider.Value)));Render();
      };
      refresh+=()=>{
        decimal current=(decimal)panel.Value(index);
        slider.Value=current==max?ticks:(int)((current-min)/step);Render();
      };
      var row=new DockPanel();DockPanel.SetDock(value,Dock.Right);
      row.Children.Add(value);row.Children.Add(slider);
      return row;
    }
  }
}
