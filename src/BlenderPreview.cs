using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace EeveeIme {
  // The checked string is the only source for saving, copying and insertion.
  // WPF's TextBox can normalize newlines, so never read the script back from it.
  internal static class BlenderPreview {
    internal sealed class Draft {
      internal string Code,Error;
    }

    // Paint only visible line numbers. Selection and Ctrl+C stay pure Python.
    sealed class Lines : FrameworkElement {
      readonly TextBox code;
      readonly Typeface face=new Typeface("Consolas");
      internal int ErrorLine;
      internal Lines(TextBox code){
        this.code=code;Width=56;ClipToBounds=true;IsHitTestVisible=false;
        code.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((s,e)=>InvalidateVisual()));
        code.TextChanged+=(s,e)=>InvalidateVisual();
      }
      protected override void OnRender(DrawingContext dc){
        if(!code.IsLoaded||!code.IsArrangeValid)return;
        int start=code.GetFirstVisibleLineIndex(),end=code.GetLastVisibleLineIndex();
        if(start<0)return;
        double dpi=VisualTreeHelper.GetDpi(this).PixelsPerDip;
        for(int i=start;i<=end;i++){
          int index=code.GetCharacterIndexFromLineIndex(i);
          if(index<0)break;
          Rect rect=code.GetRectFromCharacterIndex(index);
          if(rect.IsEmpty)continue;
          bool error=i+1==ErrorLine;
          if(error)dc.DrawRectangle(SkinUI.Selected,null,new Rect(0,rect.Y,ActualWidth,rect.Height));
          var text=new FormattedText((i+1).ToString(),CultureInfo.InvariantCulture,FlowDirection.LeftToRight,
            face,13,error?SkinUI.Accent:SkinUI.Muted,dpi);
          dc.DrawText(text,new Point(ActualWidth-text.Width-9,rect.Y+(rect.Height-text.Height)/2));
        }
      }
    }

    internal static Window Create(Draft draft,Func<string,Task<string>> insert,
      Func<Draft,string,CancellationToken,Task<Draft>> fix,Action<Draft> changed=null,Action<string> copyText=null,
      Draft initial=null,string provider="当前模型"){
      if(string.IsNullOrWhiteSpace(draft?.Code))throw new ArgumentException(nameof(draft));
      if(copyText==null)copyText=Clipboard.SetText;
      var work=SystemParameters.WorkArea;
      double width=Math.Min(860,work.Width-20),height=Math.Min(680,work.Height-20);
      var window=new Window{
        Title="EEVEE · Blender 脚本预览",WindowStartupLocation=WindowStartupLocation.CenterScreen,
        Width=width,Height=height,MinWidth=Math.Min(590,width),MinHeight=Math.Min(480,height),
        ShowActivated=false,UseLayoutRounding=true,Background=SkinUI.Paper,Foreground=SkinUI.Ink,
        FontFamily=new FontFamily("Microsoft YaHei UI"),FontSize=14
      };
      window.SetResourceReference(Window.IconProperty,"SkinIcon");
      NameScope.SetNameScope(window,new NameScope());
      T Name<T>(string name,T control) where T:FrameworkElement{
        control.Name=name;window.RegisterName(name,control);return control;
      }
      TextBlock Label(string text,int size,Brush color)=>new TextBlock{
        Text=text,FontSize=size,Foreground=color,VerticalAlignment=VerticalAlignment.Center,
        TextTrimming=TextTrimming.CharacterEllipsis
      };
      Button ActionButton(string name,string text,bool primary=false){
        var button=Name(name,new Button{
          Content=text,Padding=new Thickness(13,8,13,8),Margin=new Thickness(7,0,0,0),Cursor=Cursors.Hand,
          Style=Application.Current?.MainWindow?.TryFindResource(primary?(object)"primary":typeof(Button)) as Style
        });
        if(!primary)button.Background=SkinUI.Soft;
        return button;
      }
      var main=new DockPanel{Margin=new Thickness(18,14,18,15)};
      window.Content=main;
      void Place(UIElement element,Dock dock){
        DockPanel.SetDock(element,dock);main.Children.Add(element);
      }
      var head=new DockPanel{Margin=new Thickness(0,0,0,12)};
      Place(head,Dock.Top);
      head.Children.Add(SkinUI.Mascot(46,11));
      var check=Name("BlenderCheck",Label("",13,SkinUI.Accent));
      var badge=new Border{Background=SkinUI.Soft,CornerRadius=new CornerRadius(9),
        VerticalAlignment=VerticalAlignment.Center,Padding=new Thickness(12,7,12,7),Child=check};
      DockPanel.SetDock(badge,Dock.Right);head.Children.Add(badge);
      var versions=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,
        Margin=new Thickness(0,0,10,0)};
      DockPanel.SetDock(versions,Dock.Right);head.Children.Add(versions);
      var previous=ActionButton("PreviousDraft","上一版");
      var next=ActionButton("NextDraft","下一版");
      previous.Padding=next.Padding=new Thickness(8,7,8,7);
      versions.Children.Add(previous);versions.Children.Add(next);
      var heading=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
      head.Children.Add(heading);
      var title=Label("Blender Python 脚本",19,SkinUI.Ink);
      title.FontWeight=FontWeights.SemiBold;heading.Children.Add(title);
      var summary=Name("BlenderSummary",Label("",13,SkinUI.Muted));
      heading.Children.Add(summary);

      var warning=new DockPanel{Margin=new Thickness(0,0,0,10)};
      Place(warning,Dock.Top);
      var locate=ActionButton("LocateError","");
      DockPanel.SetDock(locate,Dock.Right);warning.Children.Add(locate);
      var error=Name("BlenderError",Label("",13,SkinUI.Accent));
      error.TextWrapping=TextWrapping.Wrap;error.MaxHeight=48;
      warning.Children.Add(error);

      var footer=new StackPanel{Margin=new Thickness(0,10,0,0)};
      Place(footer,Dock.Bottom);
      var repair=new StackPanel{Visibility=Visibility.Collapsed};
      footer.Children.Add(repair);
      var disclosure=Label("粘贴 Blender 报错或补充要求。修复会将当前脚本、校验信息和补充内容发送给 "+provider+"。",13,SkinUI.Ink);
      disclosure.TextWrapping=TextWrapping.Wrap;repair.Children.Add(disclosure);
      var row=new DockPanel{Margin=new Thickness(0,7,0,8)};
      repair.Children.Add(row);
      var send=ActionButton("SendRepair","发送修复",true);
      send.VerticalAlignment=VerticalAlignment.Center;
      DockPanel.SetDock(send,Dock.Right);row.Children.Add(send);
      var feedback=Name("BlenderFeedback",new TextBox{
        AcceptsReturn=true,Height=78,Padding=new Thickness(8,5,8,5),TextWrapping=TextWrapping.Wrap,
        Background=SkinUI.Card,Foreground=SkinUI.Ink,CaretBrush=SkinUI.Accent,BorderBrush=SkinUI.Border,BorderThickness=new Thickness(1),
        VerticalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalContentAlignment=VerticalAlignment.Top
      });
      AutomationProperties.SetName(feedback,"Blender 报错或补充要求");row.Children.Add(feedback);
      var status=Name("BlenderStatus",Label("",13,SkinUI.Muted));
      status.MaxHeight=44;status.TextWrapping=TextWrapping.Wrap;status.Margin=new Thickness(0,0,0,9);
      AutomationProperties.SetLiveSetting(status,AutomationLiveSetting.Polite);footer.Children.Add(status);
      var instruction=Label("先定位光标或选中要替换的代码。上屏时按鼠标位置粘贴，不会全选或运行。\n"+
        "点击上屏后，3 秒内移动鼠标到原 Blender 文本编辑区并停稳，勿停在控制台。按 Esc 可取消。",13,SkinUI.Muted);
      instruction.TextWrapping=TextWrapping.Wrap;instruction.Margin=new Thickness(0,0,0,9);footer.Children.Add(instruction);
      var actions=new DockPanel();
      footer.Children.Add(actions);
      var toggle=ActionButton("RepairScript","修复报错");
      toggle.Margin=new Thickness(0);actions.Children.Add(toggle);
      var right=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};
      actions.Children.Add(right);
      var copy=ActionButton("CopyScript","复制全部");
      var save=ActionButton("SaveScript","另存 .py");
      var write=ActionButton("InsertScript","上屏到 Blender",true);
      right.Children.Add(copy);right.Children.Add(save);right.Children.Add(write);

      var code=Name("BlenderCode",new TextBox{
        IsReadOnly=true,IsReadOnlyCaretVisible=true,IsUndoEnabled=false,IsInactiveSelectionHighlightEnabled=true,
        FontFamily=new FontFamily("Consolas, Microsoft YaHei UI"),FontSize=15,TextWrapping=TextWrapping.NoWrap,
        HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
        BorderThickness=new Thickness(0),Background=Brushes.Transparent,Foreground=SkinUI.Ink,
        Padding=new Thickness(7,0,0,0)
      });
      InputMethod.SetIsInputMethodEnabled(code,false);
      AutomationProperties.SetName(code,"完整 Python 脚本");
      var editor=new DockPanel();
      var lines=new Lines(code);
      editor.Children.Add(new Border{Background=SkinUI.Wash,Child=lines});editor.Children.Add(code);
      main.Children.Add(new Border{CornerRadius=new CornerRadius(8),BorderThickness=new Thickness(1),
        BorderBrush=SkinUI.Border,Background=SkinUI.Card,Padding=new Thickness(1,8,6,8),Child=editor});

      var history=new List<Draft>();
      if(initial!=draft&&!string.IsNullOrWhiteSpace(initial?.Code))history.Add(initial);
      history.Add(draft);
      int version=0;
      bool closed=false,writing=false;
      CancellationTokenSource pending=null;
      bool Busy()=>closed||writing||pending!=null;
      bool CanWrite()=>!Busy()&&insert!=null&&draft.Error==null&&repair.Visibility!=Visibility.Visible;
      bool CanRepair()=>!Busy()&&fix!=null&&repair.Visibility==Visibility.Visible&&
        (!string.IsNullOrWhiteSpace(draft.Error)||!string.IsNullOrWhiteSpace(feedback.Text));
      void Status(string text){
        status.Text=text??"";status.ToolTip=text;
        status.Visibility=string.IsNullOrEmpty(text)?Visibility.Collapsed:Visibility.Visible;
      }
      void Update(){
        previous.IsEnabled=!Busy()&&version>0;next.IsEnabled=!Busy()&&version<history.Count-1;
        copy.IsEnabled=save.IsEnabled=!writing&&!closed;
        toggle.Visibility=fix==null?Visibility.Collapsed:Visibility.Visible;
        toggle.Content=pending!=null?"停止修复":repair.Visibility==Visibility.Visible?"收起修复":"修复报错";
        toggle.IsEnabled=!writing&&!closed&&pending?.IsCancellationRequested!=true;
        send.IsEnabled=CanRepair();feedback.IsReadOnly=pending!=null;
        write.IsEnabled=CanWrite();
        instruction.Visibility=CanWrite()?Visibility.Visible:Visibility.Collapsed;
      }
      void Hint(){
        if(repair.Visibility==Visibility.Visible)
          Status(draft.Error==null?"请粘贴 Traceback 或说明要修改的地方。":"可直接发送当前校验错误，修复后能切回上一版。");
        else if(draft.Error!=null)Status("未通过校验，暂不能上屏。可复制、另存或修复脚本。");
        else if(insert==null)Status("复制后在 Blender 文本编辑器中粘贴，或打开另存的 .py 文件。");
        else Status(null);
      }
      void Display(int index,bool notify=true){
        if(Busy()||index<0||index>=history.Count)return;
        version=index;draft=history[index];
        versions.Visibility=history.Count>1?Visibility.Visible:Visibility.Collapsed;
        int count=1;
        foreach(char c in draft.Code)if(c=='\n')count++;
        summary.Text=(history.Count>1?(index+1)+"/"+history.Count+" 版 · ":"")+
          count.ToString("N0")+" 行 · "+draft.Code.Length.ToString("N0")+" 字符";
        summary.ToolTip=summary.Text;
        check.Text=draft.Error==null?"语法通过 · 未执行":"校验未通过";
        warning.Visibility=draft.Error==null?Visibility.Collapsed:Visibility.Visible;
        error.Text=draft.Error??"";error.ToolTip=draft.Error;
        var match=Regex.Match(error.Text,@"(?:第\s*(\d+)\s*行|\bline\s+(\d+))",RegexOptions.IgnoreCase);
        int.TryParse(match.Groups[1].Success?match.Groups[1].Value:match.Groups[2].Value,out int line);
        lines.ErrorLine=line;
        locate.Visibility=line>0&&line<=count?Visibility.Visible:Visibility.Collapsed;
        locate.Content="定位第 "+line+" 行";
        code.Text=draft.Code;code.Select(0,0);code.ScrollToHome();lines.InvalidateVisual();
        repair.Visibility=Visibility.Collapsed;
        Hint();Update();
        if(notify)changed?.Invoke(draft);
      }
      void LocateError(){
        int i=lines.ErrorLine-1;
        if(i<0||i>=code.LineCount)return;
        code.Select(code.GetCharacterIndexFromLineIndex(i),code.GetLineLength(i));
        code.ScrollToLine(i);code.ScrollToHorizontalOffset(0);
      }
      locate.Click+=(s,e)=>LocateError();
      previous.Click+=(s,e)=>Display(version-1);
      next.Click+=(s,e)=>Display(version+1);
      feedback.TextChanged+=(s,e)=>Update();
      toggle.Click+=(s,e)=>{
        if(pending!=null){
          pending.Cancel();Update();return;
        }
        if(Busy()||fix==null)return;
        bool open=repair.Visibility!=Visibility.Visible;
        repair.Visibility=open?Visibility.Visible:Visibility.Collapsed;
        Hint();Update();
        if(open){
          if(window.IsActive)feedback.Focus();
          if(lines.ErrorLine>0){window.UpdateLayout();LocateError();}
        }
      };
      send.Click+=async (s,e)=>{
        if(!CanRepair())return;
        using(var cancel=new CancellationTokenSource()){
          pending=cancel;Update();Status("正在修复并重新检查语法，当前脚本已保留。");
          Draft result=null;
          try{
            result=await fix(draft,feedback.Text,cancel.Token);
            cancel.Token.ThrowIfCancellationRequested();
            if(string.IsNullOrWhiteSpace(result?.Code)){Status("未获得修复脚本，已保留当前版本。");return;}
          }catch(OperationCanceledException){Status("已取消修复，当前代码未变。");return;}
          catch(Exception ex){Status("修复失败，已保留当前版本。"+ex.Message);return;}
          finally{pending=null;Update();}
          if(closed)return;
          history.Add(result);feedback.Clear();Display(history.Count-1);
        }
      };
      copy.Click+=(s,e)=>{
        if(writing||closed)return;
        try{copyText(draft.Code);Status("已复制整份脚本，共 "+draft.Code.Length.ToString("N0")+" 个字符。");}
        catch(Exception ex){Status("复制失败，请重试。"+ex.Message);}
      };
      save.Click+=(s,e)=>{
        if(writing||closed)return;
        var dialog=new SaveFileDialog{FileName="blender_script.py",DefaultExt=".py",Filter="Python 脚本 (*.py)|*.py"};
        try{
          if(dialog.ShowDialog(window)!=true)return;
          File.WriteAllText(dialog.FileName,draft.Code,new UTF8Encoding(false));
          Status("已保存到 "+dialog.FileName);
        }catch(Exception ex){Status("保存失败。"+ex.Message);}
      };
      write.Click+=async (s,e)=>{
        if(!CanWrite())return;
        writing=true;Update();window.Hide();
        string failure;
        try{failure=await insert(draft.Code);}
        catch(Exception ex){failure="上屏失败。"+ex.Message;}
        finally{writing=false;}
        if(closed)return;
        if(failure==null){window.Close();return;}
        Status(failure);Update();window.Show();
      };
      window.Closed+=(s,e)=>{closed=true;pending?.Cancel();};
      Display(history.Count-1,false);
      return window;
    }
  }
}
