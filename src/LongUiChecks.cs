#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckLongUi(){
      var testText=new string('波',200000)+"🌊尾";
      var preview=LongResultWindow.Create(testText,"超长预览测试");
      preview.WindowStartupLocation=WindowStartupLocation.Manual;
      preview.Left=-5000;preview.Top=-2500;preview.ShowInTaskbar=false;
      try{
        preview.Show();preview.UpdateLayout();
        var editor=(TextBox)LogicalTreeHelper.FindLogicalNode(preview,"PreviewText");
        var next=(Button)LogicalTreeHelper.FindLogicalNode(preview,"NextPage");
        Assert(editor.IsReadOnly&&!preview.ShowActivated&&editor.ActualHeight>0&&next.IsEnabled,
          "Long result: viewer is non-activating, read-only and paginated");
        var full=new StringBuilder(editor.Text);
        for(int i=0;next.IsEnabled&&i<18;i++){
          next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
          full.Append(editor.Text);
        }
        Assert(!next.IsEnabled&&full.ToString()==testText,"Long result: all 200003 units visible through the last page");
      }finally{preview.Close();}
      int attempts=0;
      CancellationToken pending=default;
      var recovery=LongResultWindow.Create("Write-Output '","未完成",(token,report)=>{
        attempts++;pending=token;report(12);return Task.Delay(5000,token);
      });
      recovery.WindowStartupLocation=WindowStartupLocation.Manual;
      recovery.Left=-5000;recovery.Top=-2500;recovery.ShowInTaskbar=false;
      try{
        recovery.Show();recovery.UpdateLayout();
        var button=(Button)LogicalTreeHelper.FindLogicalNode(recovery,"ResumeScript");
        Assert(attempts==0&&button.IsVisible,"Long result: no replay before a click");
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(attempts==1&&(string)button.Content=="停止","Long result: continuation offers cancellation");
      }finally{recovery.Close();}
      Assert(pending.IsCancellationRequested,"Long result: closing cancels only the pending continuation");
      var dir=Path.Combine(folder,"long-ui");
      Directory.CreateDirectory(dir);
      string code="\t<div>\r\n"+new string('字',ChatAttachment.PageSize-9)+"😀\n"+new string('z',9000)+"\r\n\t</div>\n";
      string one=Path.Combine(dir,"示例.html"),two=Path.Combine(dir,"测试.cs"),bad=Path.Combine(dir,"binary.bin");
      File.WriteAllText(one,code,new UTF8Encoding(true));
      File.WriteAllText(two,"\treturn 1;\n",Encoding.BigEndianUnicode);
      File.WriteAllBytes(bad,new byte[]{65,0,66});
      var pages=ChatAttachment.Pages(code).ToList();
      Assert(string.Concat(pages)==code&&pages.All(x=>x.Length<=ChatAttachment.PageSize&&!char.IsLowSurrogate(x[0])&&
        !char.IsHighSurrogate(x.Last())),"Chat: code paging is lossless, including tabs, CRLF and supplementary characters");
      int sends=0;
      string submitted=null;
      ChatAttachment[] attached=null;
      var first=new Discussion{App="test.exe",Question="检查代码",Answer="请提供文件。",Id="test"};
      async Task<Discussion> Mock(Discussion turn,string message,CancellationToken ct){
        sends++;submitted=message;attached=turn.Documents;
        if(sends==2)throw new InvalidOperationException("模拟失败");
        await Task.Run(()=>{
          turn.ContextStatus("本轮 14,000 字符 · 原文 2 份");
          for(int i=0;i<300;i++)turn.StreamText("正在回答 "+i);
        });
        if(sends==1)await Task.Delay(10000,ct);
        return new Discussion{App="test.exe",Answer=code,Id="again"};
      }
      var room=new DiscussionWindow(first,Mock,false,0,new OwnerMemory(dir));
      var view=room.View;
      T Get<T>(string name)where T:FrameworkElement=>(T)view.FindName(name);
      void Press(Button button)=>button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      var input=Get<TextBox>("Input");
      var files=Get<WrapPanel>("Files");
      var history=Get<StackPanel>("Turns");
      var send=Get<Button>("Send");
      try{
        view.WindowStartupLocation=WindowStartupLocation.Manual;view.Left=-5000;view.Top=-2500;view.ShowActivated=false;
        view.ShowInTaskbar=false;view.PreviewGotKeyboardFocus+=(s,e)=>e.Handled=true;view.Show();
        string draft="\t"+new string('字',999)+"\r\n  请解释第二个文件。\r\n";
        input.Text=draft;input.CaretIndex=draft.Length;
        view.UpdateLayout();
        Assert(input.MaxLength==0&&input.AcceptsTab&&input.AcceptsReturn&&input.ActualHeight>input.MinHeight&&send.IsEnabled,
          "Chat: composer grows for multiline drafts beyond the previous 720 limit");
        await room.AddFiles(new[]{one,bad});
        Assert(files.Children.Count==0&&Get<TextBlock>("Notice").Text.Contains("二进制")&&input.Text==draft,
          "Chat: invalid batch reports binary data and does not partially attach");
        await room.AddFiles(new[]{one,two});
        Assert(files.Children.Count==2&&sends==0&&input.Text==draft,"Chat: multi-file drop stays local until explicit send");
        var paste=new DataObjectPastingEventArgs(new DataObject(DataFormats.UnicodeText,code),false,DataFormats.UnicodeText);
        input.RaiseEvent(paste);
        Assert(paste.CommandCancelled&&files.Children.Count==3&&input.Text==draft,"Chat: large Unicode paste remains editable alongside the draft");
        StackPanel Chip()=>(StackPanel)((Border)files.Children[2]).Child;
        Press((Button)Chip().Children[0]);
        Assert(Get<TextBox>("FileText").Text==pages[0],"Chat: big paste editor opens on the first intact page");
        Press(Get<Button>("NextFile"));
        Get<TextBox>("FileText").AppendText("修改");
        Press(Get<Button>("SaveFile"));
        Assert(files.Children.Count==3&&Get<Border>("DocumentEditor").Visibility==Visibility.Collapsed,"Chat: page edits return to composer");
        Press((Button)Chip().Children[1]);
        Assert(files.Children.Count==2&&sends==0&&File.ReadAllText(one)==code,"Chat: remove affects only the selected draft attachment");
        ChatSnap(view,"-files");
        Press(send);
        await WaitFor(()=>history.Children.OfType<TextBlock>().Any(x=>x.Text=="正在回答 299"));
        Assert(submitted==draft&&attached.Length==2&&attached[0].Text==code&&attached[0].Name=="示例.html"&&
          attached[1].Text=="\treturn 1;\n"&&Get<TextBlock>("ContextInfo").Text.Contains("14,000"),
          "Chat: coalesces background progress, preserves raw messages and BOM-decoded snapshots without paths");
        Press(send);await WaitFor(()=>!input.IsReadOnly);
        Assert(input.Text==draft&&files.Children.Count==2&&history.Children.Count==2&&first.StreamText==null&&
          first.ContextStatus==null&&first.Documents==null,"Chat: cancellation restores the composer and clears partial answer and callbacks");
        Press(send);await WaitFor(()=>!input.IsReadOnly);
        Assert(input.Text==draft&&files.Children.Count==2&&history.Children.Count==2&&Get<TextBlock>("Notice").Text=="模拟失败",
          "Chat: errors preserve text and attachments for retry");
        Press(send);await WaitFor(()=>!input.IsReadOnly);
        var card=(StackPanel)((Border)history.Children[3]).Child;
        var body=card.Children.OfType<TextBox>().Single();
        Assert(files.Children.Count==0&&input.Text==""&&body.Text==pages[0]&&Get<TextBlock>("ContextInfo").Text.Contains("14,000"),
          "Chat: success clears files, keeps context stats and lays out only the first answer page");
        Press(card.Children.OfType<StackPanel>().Single().Children.OfType<Button>().Last());
        Assert(body.Text==pages[1],"Chat: long answer is readable on subsequent pages");
        ChatSnap(view,"-pages");
        Assert(room.HandlePaste(code),"Chat: large standalone paste avoids costly WPF layout");
        Press(send);await WaitFor(()=>!input.IsReadOnly);
        Assert(submitted==code&&attached==null,"Chat: standalone long paste is the original question");
        Assert(room.HandlePaste(new string('a',LongText.MaxChars+1))&&files.Children.Count==0&&!send.IsEnabled&&
          Get<TextBlock>("Notice").Text.Contains("分开发送"),"Chat: oversized paste is explicitly rejected without trimming");
      }finally{view.Close();}
    }
  }
}
#endif
