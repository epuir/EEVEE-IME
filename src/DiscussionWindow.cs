using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using System.Text;

namespace EeveeIme {
  // A draft holds immutable text snapshots. Only the display name and content
  // can reach the model, never the source path or a handle to a live file.
  internal sealed class ChatAttachment {
    internal readonly string Name,Text;
    internal readonly bool FromPaste;
    internal ChatAttachment(string name,string text){Name=name;Text=text;}
    internal ChatAttachment(string name,string text,bool paste):this(name,text){FromPaste=paste;}
    internal static string TooLarge=>"单次消息和附件合计最多 "+LongText.MaxChars.ToString("N0")+" 个字符，请分开发送。";
    internal static void Validate(string text,int remaining){
      if(text.Length>remaining)throw new InvalidOperationException(TooLarge);
      if(string.IsNullOrWhiteSpace(text))throw new InvalidOperationException("文件没有可用文字。");
      foreach(char c in text)if(char.IsControl(c)&&c!='\r'&&c!='\n'&&c!='\t')
        throw new InvalidOperationException("检测到二进制或控制字符，请添加纯文本文件。");
    }
    internal static ChatAttachment[] Read(string[] paths,int remaining){
      var docs=new List<ChatAttachment>();
      foreach(var path in paths){
        var name=Path.GetFileName(path);
        string error;
        try{
          byte[] bytes;
          using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read))
          using(var reader=new BinaryReader(file)){
            if(file.Length>remaining*3L+3)throw new InvalidOperationException(TooLarge);
            bytes=reader.ReadBytes((int)file.Length);
            if(bytes.Length!=file.Length)throw new IOException();
          }
          int skip=0;
          Encoding encoding=new UTF8Encoding(false,true);
          if(bytes.Length>=3&&bytes[0]==0xef&&bytes[1]==0xbb&&bytes[2]==0xbf)skip=3;
          else if(bytes.Length>=2&&(bytes[0]==0xfe&&bytes[1]==0xff||bytes[0]==0xff&&bytes[1]==0xfe)){
            encoding=new UnicodeEncoding(bytes[0]==0xfe,false,true);skip=2;
          }
          var text=encoding.GetString(bytes,skip,bytes.Length-skip);
          Validate(text,remaining);
          remaining-=text.Length;
          docs.Add(new ChatAttachment(name,text));
          continue;
        }catch(DecoderFallbackException){error="请使用 UTF-8 或带 BOM 的 UTF-16 文本文件。";}
         catch(InvalidOperationException ex){error=ex.Message;}
         catch(Exception){error="无法读取，请检查文件类型和访问权限。";}
        throw new InvalidOperationException("本次未添加文件。「"+name+"」"+error);
      }
      return docs.ToArray();
    }

    // Bound the WPF layout cost even for minified scripts. Keep mixed line
    // endings and UTF-16 surrogate pairs intact at page boundaries.
    internal const int PageSize=4800;
    internal static IEnumerable<string> Pages(string text){
      int start=0;
      foreach(int end in PageStarts(text)){
        if(end>start)yield return text.Substring(start,end-start);
        start=end;
      }
    }
    internal static IEnumerable<int> PageStarts(string text){
      yield return 0;
      for(int start=0;start<text.Length;){
        int end=Math.Min(start+PageSize,text.Length);
        if(end<text.Length){
          int line=text.LastIndexOf('\n',end-1,PageSize/3);
          if(line>=0)end=line+1;
          else if(char.IsHighSurrogate(text[end-1])||text[end-1]=='\r'&&text[end]=='\n')end--;
        }
        yield return end;
        start=end;
      }
    }
  }

  internal sealed partial class DiscussionWindow {
    readonly PanelMotion buddy;
    internal readonly Window View;
    readonly StackPanel turns;
    readonly ScrollViewer history;
    readonly TextBlock notice;
    readonly TextBox input;
    readonly Button send;
    readonly string serviceName,visionLabel;
    readonly Func<bool> recipientCurrent;
    readonly string pictureHint,pictureTip;
    readonly bool showEffort;
    readonly ModelProfile effortModel;
    bool textScale=>effortModel?.Has(ModelFeatures.TextThinking)==true&&!effortModel.SupportsEffortPicker;
    string[] scale=>ReasoningPolicy.Scale(effortModel);
    int defaultChoice=>effortModel==null?PanelApp.ReadDefaultEffort(ReasoningPolicy.Default):ReasoningPolicy.Selected(effortModel);
    readonly Button effort;
    readonly TextBlock effortTimer;
    int? effortOverride;
    readonly Func<Discussion,string,CancellationToken,Task<Discussion>> submit;
    Discussion last;
    StackPanel activeOptions;
    UniformGrid activePages;
    string selectedDraft;
    bool changingChoice;
    CancellationTokenSource pending;
    readonly List<ChatAttachment> files=new List<ChatAttachment>();
    readonly Button attach;
    readonly TextBlock usage,context;
    readonly Border editor;
    readonly TextBox fileText;
    readonly WrapPanel fileList;
    bool reading;
    int pasteNumber;
    bool closed;
    internal static double SideLeft(Rect area,double width,double focusX,int index){
      double pad=28+32*(index%6);
      return focusX>=area.Left+area.Width/2?Math.Min(area.Right-width-8,area.Left+pad):
        Math.Max(area.Left+8,area.Right-width-pad);
    }
    const string idle="仅聊天，不上屏   ·   追问不自动截图";
    static string VisionRecipient(ModelProfile model){
      if(model?.Configured!=true)return null;
      if(model.ExplicitReader)return ProviderSettings.VisionLabel(model);
      if(!string.IsNullOrEmpty(model.VisionRoute))return null;
      return model.Adapter.DefaultReader(model)?.DisplayModel;
    }
    T Find<T>(string name)where T:FrameworkElement=>(T)View.FindName(name);
    static TextBlock Caption(string text)=>new TextBlock{Text=text,FontSize=12,Foreground=SkinUI.Muted,VerticalAlignment=VerticalAlignment.Center};
    internal DiscussionWindow(Discussion first,Func<Discussion,string,CancellationToken,Task<Discussion>> sendTurn,bool activate,int index,OwnerMemory owner,
                             Func<bool> current=null){
      last=first;submit=sendTurn;scope=ScopeOf(first);
      recipientCurrent=current;
      using(var xml=Assembly.GetExecutingAssembly().GetManifestResourceStream("Discussion.xaml"))View=(Window)XamlReader.Load(xml);
      View.ShowActivated=activate;
      var area=SystemParameters.WorkArea;
      View.Height=Math.Min(View.Height+(first.Options?.Length>=4?75:0),area.Height-28);
      View.Width=Math.Min(View.Width,area.Width-24);
      View.Left=Math.Max(area.Left+8,area.Right-View.Width-28-(index%6)*32);
      View.Top=Math.Max(area.Top+8,area.Top+(area.Height-View.Height)/2-30+(index%5)*15);
      if(first.Alongside){
        var cursor=first.Anchor??System.Windows.Forms.Cursor.Position;
        var work=System.Windows.Forms.Screen.FromPoint(cursor).WorkingArea;
        // The native card remains on the original side of the workspace.
        // Never activate or move the application to make space.
        View.SourceInitialized+=(s,e)=>{
          var source=PresentationSource.FromVisual(View);
          var transform=source.CompositionTarget.TransformFromDevice;
          var screen=Rect.Transform(new Rect(work.X,work.Y,work.Width,work.Height),transform);
          View.Width=Math.Min(View.Width,screen.Width-24);View.Height=Math.Min(View.Height,screen.Height-28);
          View.Left=SideLeft(screen,View.Width,transform.Transform(new Point(cursor.X,cursor.Y)).X,index);
          View.Top=Math.Max(screen.Top+8,screen.Top+(screen.Height-View.Height)/2);
        };
      }
      View.SetResourceReference(Window.IconProperty,"SkinIcon");
      if(Application.Current?.MainWindow?.TryFindResource(typeof(ScrollBar)) is Style scrollStyle)
        View.Resources[typeof(ScrollBar)]=scrollStyle;
      SetOrigin(first);
      View.StateChanged+=(s,e)=>ReadOnRestore();
      turns=Find<StackPanel>("Turns");history=Find<ScrollViewer>("History");
      notice=Find<TextBlock>("Notice");input=Find<TextBox>("Input");send=Find<Button>("Send");
      effort=Find<Button>("ChatEffort");effortTimer=Find<TextBlock>("ChatEffortTimer");
      serviceName=first.Recipient?.Name()??"当前模型";
      visionLabel=VisionRecipient(first.Recipient);
      Find<TextBlock>("ChatService").Text=serviceName;
      effortModel=first.Recipient;
      showEffort=effortModel?.HasCommandPicker!=false;
      if(showEffort)InitEffort();else effort.Visibility=Visibility.Collapsed;
      usage=Find<TextBlock>("Usage");context=Find<TextBlock>("ContextInfo");attach=Find<Button>("Attach");
      fileList=Find<WrapPanel>("Files");editor=Find<Border>("DocumentEditor");fileText=Find<TextBox>("FileText");
      pictureHint=Find<TextBlock>("Hint").Text;
      pictureTip=string.IsNullOrEmpty(visionLabel)?attach.ToolTip.ToString():
        "添加图片、文本或代码文件，可多选。发送时由 "+visionLabel+" 识图，"+serviceName+" 回答。";
      InitializeAttachments();
      RefreshShortcutHints();
      buddy=new PanelMotion(View,input,Find<Image>("Avatar"),null,owner);
      var pin=Find<Button>("Pin");
      pin.Click+=(s,e)=>{
        View.Topmost=!View.Topmost;
        buddy.Say(View.Topmost?"钉好啦，我不乱跑":"松开爪子啦");
        pin.Content=View.Topmost?"\uE840":"\uE718";
        pin.Background=View.Topmost?SkinUI.Soft:Brushes.Transparent;
        pin.ToolTip=View.Topmost?"取消置顶":"置顶";
      };
      Find<Button>("Close").Click+=(s,e)=>View.Close();
      Find<Button>("Minimize").Click+=(s,e)=>View.WindowState=WindowState.Minimized;
      var hint=Find<TextBlock>("Hint");
      new InternalIme(View);
      InternalIme.Allow(input);
      View.Activated+=(s,e)=>{RefreshEffort();RefreshAttachmentHints();};
      View.Closing+=(s,e)=>closed=true;
      View.PreviewKeyDown+=(s,e)=>{
        if(ViewingPicture){
          if(e.Key==Key.Escape){e.Handled=true;ClosePicture();}
          return;
        }
        // Let the active system IME finish composing before interpreting chat keys.
        if(editor.Visibility==Visibility.Visible||e.Key==Key.ImeProcessed||e.Key==Key.DeadCharProcessed)return;
        if(Shortcuts.Match("ChatCancel",e)&&pending!=null){e.Handled=true;pending.Cancel();return;}
        if(pending!=null||activeOptions==null||!activeOptions.IsEnabled||e.IsRepeat)return;
        bool reject=Shortcuts.Match("ChatReject",e);
        int index=reject?last.Options.Length:ChoiceKeys.Index("ChatPick",Math.Min(CommandChoice.PageSize,last.Options.Length),e);
        if(index<0&&!input.IsKeyboardFocusWithin){
          reject=Shortcuts.Match("Reject",e);
          index=reject?last.Options.Length:ChoiceKeys.Index("Pick",Math.Min(CommandChoice.PageSize,last.Options.Length),e);
        }
        if(index<0||!reject&&index>=last.Options.Length||index>=activeOptions.Children.Count)return;
        e.Handled=true;
        ((Button)activeOptions.Children[index]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      };
      input.TextChanged+=(s,e)=>{if(!changingChoice)selectedDraft=null;hint.Visibility=input.Text.Length==0?Visibility.Visible:Visibility.Collapsed;ReleaseEmptyDraft();Update();};
      input.PreviewKeyDown+=async(s,e)=>{
        if(e.Key==Key.ImeProcessed||e.Key==Key.DeadCharProcessed)return;
        // A plain WPF TextBox never raises Pasting for bitmap-only data.
        if((e.Key==Key.V&&Keyboard.Modifiers==ModifierKeys.Control||
            e.Key==Key.Insert&&Keyboard.Modifiers==ModifierKeys.Shift)&&PasteClipboardPictures()){
          e.Handled=true;return;
        }
        if(Shortcuts.Match("ChatNewline",e)){
          e.Handled=true;
          if(!input.IsReadOnly){
            int start=input.SelectionStart;
            input.SelectedText=Environment.NewLine;
            input.CaretIndex=start+Environment.NewLine.Length;
          }
          return;
        }
        if(!Shortcuts.Match("ChatSend",e)){
          // AcceptsReturn would otherwise keep Shift+Enter as a second newline key.
          if(e.Key==Key.Enter&&Keyboard.Modifiers==ModifierKeys.Shift)e.Handled=true;
          return;
        }
        e.Handled=true;
        if(pending==null&&!e.IsRepeat)await Send();
      };
      send.Click+=async(s,e)=>{if(pending!=null)pending.Cancel();else await Send();};
      View.SourceInitialized+=(s,e)=>{if(first.ExternalQuery)ProtectReport();};
      View.Closed+=(s,e)=>{closed=true;pending?.Cancel();WindowShot.ForgetScreen(reportWindow);};
      View.Loaded+=(s,e)=>{if(turns.Children.Count<=2)history.ScrollToHome();if(activate)input.Focus();};
      if(first.Answer!=null){
        Message(first.Question,true,first.Image?"已附原窗口截图":null,images:first.Pictures);
        Message(first.Answer,false,first.Status);
      }else{
        var start=Caption("可以直接提问，也可以接着聊当前任务。");
        start.HorizontalAlignment=HorizontalAlignment.Center;start.Margin=new Thickness(0,35,0,10);
        turns.Children.Add(start);
      }
      Ready();
    }
    // A manual choice belongs to this chat, not to a task or an incoming
    // command. A window following settings takes a fresh snapshot on send.
    void InitEffort(){
      var menu=new ContextMenu{PlacementTarget=effort,Placement=PlacementMode.Top,
        Background=SkinUI.Paper,Foreground=SkinUI.Ink,BorderBrush=SkinUI.Border};
      void Add(int? value){
        var item=new MenuItem{Tag=value,Header=value.HasValue?scale[value.Value]:"跟随设置"};
        item.Click+=(s,e)=>{effortOverride=value;RefreshEffort();};
        menu.Items.Add(item);
      }
      Add(null);menu.Items.Add(new Separator());
      for(int i=0;i<scale.Length;i++)Add(i);
      menu.Opened+=(s,e)=>{
        foreach(var item in menu.Items.OfType<MenuItem>()){
          if(item.Tag==null)item.Header="跟随设置   ·   "+scale[defaultChoice];
          item.IsChecked=Equals(item.Tag,effortOverride);
        }
      };
      menu.Closed+=(s,e)=>{if(!closed&&View.IsActive&&input.IsEnabled&&!input.IsReadOnly)input.Focus();};
      effort.ContextMenu=menu;
      effort.Click+=(s,e)=>menu.IsOpen=true;
      RefreshEffort();
    }
    void RefreshEffort(){
      string label=scale[effortOverride??defaultChoice];
      Find<TextBlock>("ChatEffortLabel").Text="推理 · "+label;
      effort.ToolTip=(effortOverride.HasValue?"当前聊天":"跟随设置")+" · "+label+"。切换仅对本窗口后续消息生效。";
    }
    // An earlier report can remain in the scrollback after the next turn.
    IntPtr reportWindow;
    void ProtectReport(){
      reportWindow=new System.Windows.Interop.WindowInteropHelper(View).Handle;
      WindowShot.PrivateScreen(reportWindow,true);
    }
    // A storage id authorizes a historical lookup, not the text editor.
    // Only navigation needs a verified list before referring to its entries.
    bool CanRefer=>!last.Navigation||last.Answer==null||!string.IsNullOrEmpty(last.Id);
    string OptionHint()=>ChoiceKeys.Labels("ChatPick",Math.Min(CommandChoice.PageSize,last.Options.Length))+(last.ChoosingLink?
      " 复制网址   ·   不会自动打开":" 选择   ·   可修改，"+Shortcuts.Label("ChatSend")+" 发送");
    internal void RefreshShortcutHints(){
      var label=Find<TextBlock>("ChatKeyHint");
      label.Text=Shortcuts.Label("ChatSend")+" 发送    "+Shortcuts.Label("ChatNewline")+" 换行";
      if(activeOptions!=null&&CanRefer){
        if(pending==null&&draftParent==null&&!last.RejectNext&&last.MemoryNote.Length==0)notice.Text=OptionHint();
        if(activeOptions.Children.Count>last.Options.Length)
          LabelReject((Button)activeOptions.Children[last.Options.Length]);
      }
      Update();
    }
    static void LabelReject(Button reject){
      reject.Content=Shortcuts.Label("ChatReject")+"    都不是我想要的    ·    补充要求  ›";
      reject.ToolTip=Shortcuts.Label("ChatReject")+" 补充要求，不自动发送";
    }
    void Ready(){
      var model=last.Recipient?.DisplayModel;
      string ready=string.IsNullOrEmpty(model)?idle:idle+"   ·   "+model;
      notice.Text=CanRefer?(last.Navigation?"补充要求可继续找网址   ·   仅聊天，不上屏":ready):"网址列表未保存，可在这里重新查找。";
      if(last.Alongside&&CanRefer)notice.Text="在原输入框选词上屏   ·   在这里继续追问";
      if(activeOptions!=null&&CanRefer)notice.Text=OptionHint();
      if(last.MemoryNote.Length>0)notice.Text=last.MemoryNote;
      if(draftParent!=null)notice.Text=ReplyHint();
      RefreshAttachmentHints();
      Update();
    }
    void Update(){
      var total=input.Text.Length+files.Sum(f=>f.Text.Length);
      var over=total>LongText.MaxChars;
      if(pending==null)usage.Text=(pictures.Count>0?pictures.Count+" 张图片 · ":"")+total.ToString("N0")+" 字符"+(over?" · 超出单次上限":files.Count>0?
        " · "+files.Count+" 份附件":total>LongText.InlineChars?" · 长文按需读取":"");
      send.IsEnabled=pending!=null||!reading&&!over&&(HasFiles||!string.IsNullOrWhiteSpace(input.Text));
      if(activeOptions!=null)activeOptions.IsEnabled=pending==null&&draftParent==null;
      if(activePages!=null)activePages.IsEnabled=pending==null&&!reading;
      attach.IsEnabled=!last.Navigation&&!reading&&pending==null;
      fileList.IsEnabled=attach.IsEnabled;
      send.Content=pending==null?"发送":"停止";
      send.ToolTip=pending==null?over?ChatAttachment.TooLarge:Shortcuts.Label("ChatSend")+" 发送":Shortcuts.Label("ChatCancel")+" 停止";
    }
    void RefreshAttachmentHints(){
      var turn=draftParent??last;
      string issue=PictureIssue(turn,true);
      Find<TextBlock>("Hint").Text=turn.Navigation?"输入网址查找要求…":issue==null?pictureHint:"输入消息，粘贴或拖入文本和代码…";
      attach.ToolTip=turn.Navigation?"网址导航只接受文字":issue==null?pictureTip:"添加文本或代码文件。"+issue;
      if(issue!=null&&pictures.Count>0&&pending==null)notice.Text=issue;
    }
    void InitializeAttachments(){
      Find<Button>("ClosePicture").Click+=(s,e)=>ClosePicture();
      View.SizeChanged+=(s,e)=>input.MaxHeight=Math.Max(52,Math.Min(250,(e.NewSize.Height-260)*0.48));
      View.AllowDrop=true;
      View.PreviewDragOver+=(s,e)=>{
        if(!IsAttachment(e.Data))return;
        e.Effects=attach.IsEnabled&&(!AttachedPicture.CanPaste(e.Data)||PictureIssue(draftParent??last,false)==null)
          ?DragDropEffects.Copy:DragDropEffects.None;
        e.Handled=true;
      };
      View.PreviewDrop+=(s,e)=>{
        if(!IsAttachment(e.Data))return;
        e.Handled=true;e.Effects=DragDropEffects.None;
        if(!attach.IsEnabled)return;
        try{
          if(AttachedPicture.CanPaste(e.Data)&&!CheckPictures(draftParent??last))return;
          if(e.Data.GetDataPresent(DataFormats.FileDrop)&&e.Data.GetData(DataFormats.FileDrop) is string[] paths)_=AddFiles(paths);
          else if(!PastePictures(e.Data))return;
          e.Effects=DragDropEffects.Copy;
        }catch(Exception){notice.Text="无法读取拖入的附件，请使用回形针选择文件。";}
      };
      attach.Click+=async(s,e)=>{
        const string documents="文本和代码|*.txt;*.md;*.log;*.csv;*.ts;*.js;*.html;*.css;*.json;*.cs;*.py;*.xml;*.cpp;*.yml;*.sql";
        bool images=PictureIssue(draftParent??last,true)==null;
        var dialog=new Microsoft.Win32.OpenFileDialog{Title=images?"添加图片、文本或代码":"添加文本或代码",Multiselect=true,CheckFileExists=true,
          Filter=images?"所有文件|*.*|"+AttachedPicture.Filter+"|"+documents:documents+"|所有文件|*.*"};
        // A native command can arrive during the modal file picker's message loop.
        // Reserve the current reply target just as when decoding a dropped file.
        bool picked=false;
        reading=true;Update();
        try{picked=dialog.ShowDialog(View)==true;}
        finally{reading=false;if(!closed){if(!picked)ReleaseEmptyDraft();Update();}}
        if(picked&&!closed)await AddFiles(dialog.FileNames);
      };
      DataObject.AddPastingHandler(input,(s,e)=>{
        if(PastePictures(e.DataObject)){e.CancelCommand();return;}
        if(e.DataObject.GetData(DataFormats.UnicodeText) is string text&&HandlePaste(text))e.CancelCommand();
      });
      Find<Button>("PrevFile").Click+=(s,e)=>ShowPage(page-1);
      Find<Button>("NextFile").Click+=(s,e)=>ShowPage(page+1);
      Find<Button>("SaveFile").Click+=(s,e)=>CloseEditor(true);
      Find<Button>("CancelFile").Click+=(s,e)=>CloseEditor(false);
      DataObject.AddPastingHandler(fileText,(s,e)=>{
        if(!(e.DataObject.GetData(DataFormats.UnicodeText) is string text))return;
        int length=fileText.Text.Length-fileText.SelectionLength+text.Length;
        if(length<=ChatAttachment.PageSize)return;
        e.CancelCommand();
        var info=Find<TextBlock>("FileNotice");
        try{
          ChatAttachment.Validate(text,Remaining()+pages[page].Length-fileText.Text.Length+fileText.SelectionLength);
          var merged=fileText.Text.Remove(fileText.SelectionStart,fileText.SelectionLength).Insert(fileText.SelectionStart,text);
          pages.RemoveAt(page);pages.InsertRange(page,ChatAttachment.Pages(merged));
          ShowPage(page,false);
        }catch(InvalidOperationException ex){info.Text=ex.Message;}
      });
    }
    const int MaxFiles=64;
    bool CanAdd(int count){
      if(closed||!attach.IsEnabled)return false;
      if(files.Count+count<=MaxFiles)return true;
      notice.Text="一次最多添加 "+MaxFiles+" 份文件，请分开发送。";return false;
    }
    internal async Task AddFiles(string[] paths){
      if(closed||!attach.IsEnabled)return;
      var images=paths.Where(AttachedPicture.IsImagePath).ToArray();
      var documents=paths.Where(p=>!AttachedPicture.IsImagePath(p)).ToArray();
      if(!CanAdd(documents.Length)||!CanAddPictures(images.Length)){ReleaseEmptyDraft();return;}
      int remaining=LongText.MaxChars-input.Text.Length-files.Sum(f=>f.Text.Length);
      int slots=AttachedPicture.MaxCount-pictures.Count;
      reading=true;Update();notice.Text="正在本机读取文件…";
      try{
        // A mixed batch either succeeds in full or keeps the draft untouched.
        var batch=await Task.Run(()=>ChatAttachment.Read(documents,remaining));
        var added=images.Length==0?null:await Task.Run(()=>AttachedPicture.Read(images,slots));
        if(closed||added!=null&&!CheckPictures(draftParent??last))return;
        if(added!=null)pictures.AddRange(added);
        files.AddRange(batch);RenderFiles();
      }catch(InvalidOperationException ex){notice.Text=ex.Message;}
       catch(Exception){notice.Text="本次未添加文件，请检查文件类型和访问权限。";}
      finally{reading=false;if(!closed){ReleaseEmptyDraft();Update();if(View.IsActive)input.Focus();}}
    }
    internal bool HandlePaste(string text){
      if(input.IsReadOnly||text.Length==0)return false;
      if(text.Length<=LongText.InlineChars&&input.Text.Length-input.SelectionLength+text.Length<=LongText.InlineChars)return false;
      if(!CanAdd(1)){if(reading)notice.Text="正在读取文件，请稍后再粘贴长文。";return true;}
      try{
        int start=input.SelectionStart;
        bool inPlace=start!=input.Text.Length||input.Text.Length+text.Length>LongText.InlineChars&&text.Length<=LongText.InlineChars;
        int remaining=LongText.MaxChars-files.Sum(f=>f.Text.Length)-input.Text.Length+(inPlace?input.SelectionLength:0);
        ChatAttachment.Validate(text,remaining);
        // Pasting at the end keeps the short instruction in the composer.
        // For an insertion or a selection, preserve the exact surrounding text.
        if(inPlace)text=input.Text.Remove(start,input.SelectionLength).Insert(start,text);
        files.Add(new ChatAttachment("粘贴文本 "+(++pasteNumber)+".txt",text,true));
        if(inPlace)input.Clear();
        RenderFiles();
      }catch(InvalidOperationException ex){notice.Text=ex.Message;}
      return true;
    }
    void RenderFiles(){
      fileList.Children.Clear();
      foreach(var doc in files){
        var row=new StackPanel{Orientation=Orientation.Horizontal};
        var title=Caption(doc.Name+" · "+doc.Text.Length.ToString("N0")+" 字符");title.MaxWidth=214;title.TextTrimming=TextTrimming.CharacterEllipsis;
        var edit=new Button{Content=title,ToolTip="查看或编辑 "+doc.Name,Padding=new Thickness(9,5,4,5)};
        edit.Click+=(s,e)=>{
          editing=doc;pages=ChatAttachment.Pages(doc.Text).ToList();
          Find<TextBlock>("FileTitle").Text="编辑副本  ·  "+doc.Name;
          Find<FrameworkElement>("Composer").IsEnabled=history.IsEnabled=false;
          editor.Visibility=Visibility.Visible;
          ShowPage(0,false);
        };
        var remove=new Button{Content="×",ToolTip="移除 "+doc.Name,Padding=new Thickness(5,3,8,4),FontSize=15};
        remove.Click+=(s,e)=>{files.Remove(doc);RenderFiles();input.Focus();};
        row.Children.Add(edit);row.Children.Add(remove);
        fileList.Children.Add(new Border{Child=row,CornerRadius=new CornerRadius(7),Background=SkinUI.Soft,Margin=new Thickness(0,0,5,4)});
      }
      var scroll=Find<ScrollViewer>("Attachments");
      RenderPictures(fileList,pictures,true);
      scroll.Visibility=HasFiles?Visibility.Visible:Visibility.Collapsed;scroll.ScrollToEnd();
      if(pictures.Count>0&&!string.IsNullOrEmpty(visionLabel))
        notice.Text="发送时由 "+visionLabel+" 读取图片和本轮问题，"+serviceName+" 回答。";
      else if(HasFiles)notice.Text=draftParent!=null?ReplyHint():pictures.Count>0?
        "点击缩略图预览，发送时才将附件交给当前模型。":"点击附件编辑副本，发送时交给当前模型按需读取。";
      else{ReleaseEmptyDraft();Ready();}
      Update();
    }
    ChatAttachment editing;
    List<string> pages;
    int page;
    int Remaining()=>LongText.MaxChars-input.Text.Length-files.Where(f=>f!=editing).Sum(f=>f.Text.Length)-pages.Sum(p=>p.Length);
    void ShowPage(int index,bool flush=true){
      if(flush)pages[page]=fileText.Text;
      page=index;fileText.Text=pages[page];
      fileText.CaretIndex=0;fileText.ScrollToHome();fileText.Focus();
      Find<TextBlock>("FilePage").Text=(page+1)+" / "+pages.Count;
      Find<TextBlock>("FileNotice").Text="保存只更新本轮附件，不修改原文件。";
      Find<Button>("PrevFile").IsEnabled=page>0;Find<Button>("NextFile").IsEnabled=page<pages.Count-1;
    }
    void CloseEditor(bool save){
      if(save){
        pages[page]=fileText.Text;
        try{
          if(Remaining()<0)throw new InvalidOperationException(ChatAttachment.TooLarge);
          var text=string.Concat(pages);
          ChatAttachment.Validate(text,LongText.MaxChars);
          files[files.IndexOf(editing)]=new ChatAttachment(editing.Name,text,editing.FromPaste);
        }catch(InvalidOperationException ex){Find<TextBlock>("FileNotice").Text=ex.Message;return;}
      }
      editor.Visibility=Visibility.Collapsed;
      Find<FrameworkElement>("Composer").IsEnabled=history.IsEnabled=true;
      fileText.Clear();pages=null;editing=null;
      if(save)RenderFiles();
      input.Focus();
    }
    void OfferPage(StackPanel card,Discussion turn){
      if(activePages?.Parent is StackPanel previous)previous.Children.Remove(activePages);
      activePages=null;
      if(turn.Pages==null)return;
      var actions=activePages=new UniformGrid{Columns=2,Margin=new Thickness(-3,8,-3,0)};
      void Add(string name,string label,string hint,Func<string> run){
        var button=new Button{Name=name,Content=label,ToolTip=hint,Margin=new Thickness(3,0,3,0),
          Padding=new Thickness(8,7,8,7),FontSize=13,FontWeight=FontWeights.SemiBold,
          Background=SkinUI.Selected,Foreground=SkinUI.Accent};
        button.Click+=(s,e)=>{
          if(closed||pending!=null||reading||last!=turn)return;
          var result=run();
          if(result!="ok")notice.Text=result.Substring(2);
        };
        actions.Children.Add(button);
      }
      Add("BuildPage","AI 生成网页","由 AI 联网查证并整理资料，生成本地网页",turn.Pages.Build);
      Add("StitchPages","拼接原网页","选择或手动添加公开网址，拼接原网页内容",turn.Pages.Stitch);
      card.Children.Add(actions);
    }
    void OfferChoices(StackPanel card,Discussion turn){
      if(activeOptions!=null)activeOptions.IsEnabled=false;
      activeOptions=null;
      if(turn.Options==null||!CanRefer&&!turn.ChoosingLink)return;
      var list=activeOptions=new StackPanel{Margin=new Thickness(0,6,0,0)};
      card.Children.Add(list);
      var detail=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=13,Foreground=SkinUI.Ink};
      var bubble=new Border{Background=SkinUI.Paper,BorderBrush=SkinUI.Border,BorderThickness=new Thickness(1),
        CornerRadius=new CornerRadius(9),Padding=new Thickness(10,7,10,7),Margin=new Thickness(0,5,0,0),
        Visibility=Visibility.Collapsed,Child=detail};
      card.Children.Add(bubble);
      for(int i=0;i<turn.Options.Length;i++){
        var row=turn.Options[i];
        string number=(i+1).ToString();
        var content=new DockPanel{LastChildFill=true};
        var chip=new Border{CornerRadius=new CornerRadius(6),Background=SkinUI.Highlight,Width=23,Height=23,Margin=new Thickness(0,0,9,0),
          Child=new TextBlock{Text=number,FontSize=13,FontWeight=FontWeights.SemiBold,Foreground=SkinUI.Accent,
           HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}};
        DockPanel.SetDock(chip,Dock.Left);content.Children.Add(chip);
        var action=Caption(turn.ChoosingLink?"复制":"选用");
        action.Margin=new Thickness(8,0,0,0);DockPanel.SetDock(action,Dock.Right);content.Children.Add(action);
        var title=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=14,Foreground=SkinUI.Ink,VerticalAlignment=VerticalAlignment.Center};
        title.Text=turn.ChoosingLink&&row.Label.Length>0?row.Label+"\n"+row.Value:row.Value;
        content.Children.Add(title);
        var button=new Button{Content=content,HorizontalContentAlignment=HorizontalAlignment.Stretch,ToolTip=row.Intro.Length>0?row.Intro:row.Value,Margin=new Thickness(0,4,0,0),
          Background=SkinUI.Soft,Padding=new Thickness(9,7,9,7)};
        button.Click+=async(s,e)=>{
          if(closed||pending!=null||last!=turn)return;
          if(!turn.ChoosingLink&&input.Text.Length>0&&input.Text!=selectedDraft){
            notice.Text="已保留你的草稿，清空后可以选择回复。";input.Focus();return;
          }
          turn.RejectNext=false;
          Ready();
          foreach(Button item in list.Children)item.Background=SkinUI.Soft;
          button.Background=SkinUI.Selected;
          detail.Text=number+"  简介    "+row.Intro;
          bubble.Visibility=row.Intro.Length>0?Visibility.Visible:Visibility.Collapsed;
          if(turn.ChoosingLink){
            try{Clipboard.SetText(row.Value);action.Text="已复制";buddy.Say("网址收好啦","带走这一条！");}catch{action.Text="请重试";}
            await Task.Delay(1400);action.Text="复制";return;
          }
          buddy.Browse();
          changingChoice=true;
          try{input.Text=selectedDraft=row.Value;}finally{changingChoice=false;}
          input.CaretIndex=input.Text.Length;input.Focus();Ready();
        };
        list.Children.Add(button);
      }
      if(!CanRefer)return;
      var reject=new Button{Margin=new Thickness(0,5,0,0),
        HorizontalContentAlignment=HorizontalAlignment.Left,Background=SkinUI.Soft,Foreground=SkinUI.Accent,
        Padding=new Thickness(12,7,9,7)};
      LabelReject(reject);
      reject.Click+=(s,e)=>{
        if(closed||pending!=null||last!=turn)return;
        buddy.Say("再换个方向吧","这窝都不合适？");
        if(input.Text==selectedDraft)input.Clear();
        foreach(Button item in list.Children)item.Background=SkinUI.Soft;
        reject.Background=SkinUI.Selected;bubble.Visibility=Visibility.Collapsed;
        turn.RejectNext=true;
        notice.Text="你更想要什么样的？补充一句，我换个方向。";
        input.Focus();input.CaretIndex=input.Text.Length;Update();
      };
      list.Children.Add(reject);
    }
    void ShowFormulas(StackPanel card,Discussion turn){
      if(turn.FormulaChoices==null)return;
      int index=0;
      foreach(var item in turn.FormulaChoices){
        var panel=new StackPanel();
        var heading=new DockPanel{Margin=new Thickness(0,0,0,5)};
        var copy=new Button{Content="复制公式",FontSize=12,Padding=new Thickness(9,3,9,3),
          Background=SkinUI.Card,Margin=new Thickness(6,0,0,0)};
        DockPanel.SetDock(copy,Dock.Right);heading.Children.Add(copy);
        copy.Click+=async(s,e)=>{
          try{Clipboard.SetText(item.Value);copy.Content="已复制";}catch{copy.Content="请重试";}
          await Task.Delay(1400);copy.Content="复制公式";
        };
        string info=item.Label.Length>0?item.Label:item.Intro;
        var title=Caption("公式 "+(++index)+(info.Length>0?"  ·  "+info:""));
        title.Foreground=SkinUI.Accent;title.FontWeight=FontWeights.SemiBold;
        title.TextTrimming=TextTrimming.CharacterEllipsis;title.ToolTip=item.Label.Length==0?title.Text:item.Label+"  "+item.Intro;
        heading.Children.Add(title);panel.Children.Add(heading);
        var formula=new TextBox{IsReadOnly=true,IsUndoEnabled=false,IsTabStop=false,
          Text=item.Value,FontFamily=new FontFamily("Consolas, Microsoft YaHei UI"),FontSize=14,
          MaxHeight=104,Padding=new Thickness(0,2,0,2),Background=Brushes.Transparent,Foreground=SkinUI.Ink,
          BorderThickness=new Thickness(0),TextWrapping=TextWrapping.Wrap,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,
          VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        System.Windows.Automation.AutomationProperties.SetName(formula,title.Text);
        formula.PreviewMouseWheel+=(s,e)=>{
          if(e.Delta<0?formula.VerticalOffset+formula.ViewportHeight+1<formula.ExtentHeight:formula.VerticalOffset>0)return;
          history.ScrollToVerticalOffset(history.VerticalOffset-e.Delta*0.55);e.Handled=true;
        };
        panel.Children.Add(formula);
        card.Children.Add(new Border{Child=panel,Background=SkinUI.Soft,CornerRadius=new CornerRadius(9),
          Padding=new Thickness(10,8,10,8),Margin=new Thickness(0,7,0,0)});
      }
      if(turn.RejectedFormula){
        var note=Caption("有公式超出 8192 字符或未通过校验，已隐藏。");
        note.TextWrapping=TextWrapping.Wrap;note.Margin=new Thickness(0,6,0,0);
        card.Children.Add(note);
      }
    }
    // Keep the public summary separate from answer selection, copy and paging.
    internal sealed class SummaryPanel:Expander {
      readonly TextBlock summary;
      readonly ScrollViewer scroll;
      internal SummaryPanel(bool streaming){
        Header=Caption("思考摘要");Foreground=SkinUI.Muted;IsExpanded=streaming;
        Margin=new Thickness(0,1,0,8);
        HorizontalContentAlignment=HorizontalAlignment.Stretch;
        summary=new TextBlock{Foreground=SkinUI.Muted,FontSize=13,TextWrapping=TextWrapping.Wrap,LineHeight=21};
        scroll=new ScrollViewer{MaxHeight=152,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
          HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Content=summary};
        Content=new Border{Background=SkinUI.Soft,CornerRadius=new CornerRadius(8),Padding=new Thickness(10,7,10,7),
          Margin=new Thickness(0,4,0,0),Child=scroll};
      }
      internal void ShowText(string value,bool streaming){
        bool follow=scroll.ScrollableHeight-scroll.VerticalOffset<20;
        int start=streaming?Math.Max(0,value.Length-2400):0;
        if(start>0&&char.IsLowSurrogate(value[start]))start--;
        summary.Text=start==0?value:"…"+value.Substring(start);
        if(follow&&streaming&&IsExpanded)scroll.ScrollToEnd();
      }
    }
    static bool ShowsSummary(Discussion turn)=>turn.Recipient?.ShowSummary==true;
    Border Message(string text,bool mine,string meta,Border before=null,AttachedPicture[] images=null){
      text=text??"";
      bool longText=text.Length>ChatAttachment.PageSize;
      var body=new TextBox{IsReadOnly=true,IsReadOnlyCaretVisible=false,IsTabStop=false,
        Background=Brushes.Transparent,BorderThickness=new Thickness(0),Foreground=SkinUI.Ink,
        FontSize=15,TextWrapping=TextWrapping.Wrap,Padding=new Thickness(0),FocusVisualStyle=null,
        HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled};
      TextBlock.SetLineHeight(body,24);
      body.PreviewMouseWheel+=(s,e)=>{
        if(longText&&(e.Delta<0?body.VerticalOffset+body.ViewportHeight+1<body.ExtentHeight:body.VerticalOffset>0))return;
        history.ScrollToVerticalOffset(history.VerticalOffset-e.Delta*0.55);e.Handled=true;
      };
      var stack=new StackPanel();
      if(!mine||meta!=null||longText){
        var heading=new DockPanel{Margin=new Thickness(2,0,0,6)};
        var label=Caption((mine?meta??"我":serviceName+(meta==null?"":"  ·  "+meta))+(longText?" · "+text.Length.ToString("N0")+" 字符":""));
        label.FontWeight=FontWeights.SemiBold;
        label.TextTrimming=TextTrimming.CharacterEllipsis;label.ToolTip=label.Text;
        if(longText||!mine&&!last.ChoosingLink){
          string caption=longText?"复制全文":"复制";
          var copy=new Button{Content=caption,Background=SkinUI.Soft,Padding=new Thickness(10,3,10,3),FontSize=12};
          DockPanel.SetDock(copy,Dock.Right);heading.Children.Add(copy);
          copy.Click+=async(s,e)=>{
            try{Clipboard.SetText(text);copy.Content="已复制";buddy.Say("复制好啦","没沾上爪印！");}catch{copy.Content="请重试";}
            await Task.Delay(1500);copy.Content=caption;
          };
        }
        if(!mine&&!last.Navigation&&last.Pictures?.Length>0)OfferPictures(heading,last);
        heading.Children.Add(label);stack.Children.Add(heading);
      }
      if(!mine&&ShowsSummary(last)&&!string.IsNullOrWhiteSpace(last.Summary)){
        var summary=new SummaryPanel(false);
        summary.ShowText(last.Summary,false);stack.Children.Add(summary);
      }
      if(mine&&images?.Length>0){
        var strip=new WrapPanel();
        RenderPictures(strip,images,false);
        stack.Children.Add(strip);
      }
      bool showFirst=!mine&&last.Options!=null&&(text.Length>130||text.Count(c=>c=='\n')>=4);
      if(showFirst){
        OfferChoices(stack,last);body.Margin=new Thickness(0,10,0,0);
      }
      if(longText){
        // Keep only offsets plus the active page, not a second copy of the
        // whole message in the WPF text document or the undo buffer.
        var starts=ChatAttachment.PageStarts(text).ToArray();
        int pageIndex=0;
        var label=Caption("");label.Margin=new Thickness(12,0,12,0);
        var prev=new Button{Content="上一页",Background=SkinUI.Soft};
        var next=new Button{Content="下一页",Background=SkinUI.Soft};
        var bar=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,0,0,7)};
        bar.Children.Add(prev);bar.Children.Add(label);bar.Children.Add(next);stack.Children.Add(bar);
        void DisplayPage(int index){
          pageIndex=index;
          label.Text=(index+1)+" / "+(starts.Length-1);
          prev.IsEnabled=index>0;next.IsEnabled=index+2<starts.Length;
          body.Text=text.Substring(starts[index],starts[index+1]-starts[index]);
          body.ScrollToHome();
        }
        prev.Click+=(s,e)=>DisplayPage(pageIndex-1);
        next.Click+=(s,e)=>DisplayPage(pageIndex+1);
        body.IsUndoEnabled=false;
        body.MaxHeight=Math.Max(130,View.Height*0.42);body.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
        DisplayPage(0);
      }else body.Text=text;
      if(text.Length>0)stack.Children.Add(body);
      if(!mine)ShowFormulas(stack,last);
      if(!mine&&!showFirst)OfferChoices(stack,last);
      if(!mine)OfferPage(stack,last);
      var card=new Border{Background=mine?SkinUI.Selected:SkinUI.Card,BorderThickness=new Thickness(1),
        BorderBrush=SkinUI.Border,Padding=new Thickness(12,10,12,11),Child=stack,
        CornerRadius=mine?new CornerRadius(14,4,14,14):new CornerRadius(4,14,14,14),
        HorizontalAlignment=mine?HorizontalAlignment.Right:HorizontalAlignment.Stretch,
        Margin=new Thickness(mine?28:0,0,0,13)};
      if(!mine)card.Tag=last.Id;
      if(before==null)turns.Children.Add(card);
      else turns.Children.Insert(turns.Children.IndexOf(before),card);
      return card;
    }
    async Task Send(){
      if(closed||pending!=null||reading||editor.Visibility==Visibility.Visible||ViewingPicture)return;
      string draft=input.Text;
      if(string.IsNullOrWhiteSpace(draft)&&!HasFiles)return;
      if(draft.Length+files.Sum(f=>f.Text.Length)>LongText.MaxChars){notice.Text=ChatAttachment.TooLarge;return;}
      bool standalone=draft.Length==0&&files.Count==1&&files[0].FromPaste;
      string question=standalone?files[0].Text:draft;
      var docs=standalone||files.Count==0?null:files.ToArray();
      var parent=draftParent??last;
      if(pictures.Count>0&&!CheckPictures(parent))return;
      var previous=parent.ForSubmit();
      previous.Pictures=pictures.Count>0?pictures.ToArray():null;
      if(last.Answer==null)turns.Children.Clear();
      var bubble=Message(ChatRedaction.Mask(question),true,docs==null?null:"附件 · "+string.Join("、",docs.Select(f=>ChatRedaction.Mask(f.Name))),images:previous.Pictures);
      using(var request=new CancellationTokenSource()){
        pending=request;pendingQuestion=bubble;draftParent=null;
        input.Clear();input.IsReadOnly=true;Update();
        Find<ScrollViewer>("Attachments").Visibility=Visibility.Collapsed;
        buddy.Say("我帮你守着","等我抖抖耳朵","让我想想呀");
        notice.Text=previous.Pictures==null&&docs==null&&question.Length<=LongText.InlineChars&&OwnerMemory.IsQuery(question)?"正在查看本机偏好…":serviceName+" 正在思考…";
        context.Visibility=Visibility.Collapsed;
        history.ScrollToEnd();

        // Model callbacks may run outside the dispatcher. Keep one pending
        // cumulative snapshot and let the UI consume it at a bounded rate.
        string update=null,usageUpdate=null,summaryUpdate=null;
        int choice=effortOverride??defaultChoice;
        int actual=0;
        var elapsed=System.Diagnostics.Stopwatch.StartNew();
        if(textScale)previous.TextThinkingChoice=parent.TextThinkingChoice=(Thinking)ReasoningPolicy.Encode(effortModel,choice);
        else if(showEffort){
          previous.EffortChoice=parent.EffortChoice=ReasoningPolicy.Encode(effortModel,choice);
          previous.EffortStatus=level=>Interlocked.Exchange(ref actual,level);
        }
        effort.Visibility=Visibility.Collapsed;
        effortTimer.Visibility=Visibility.Visible;
        previous.Documents=docs;
        previous.StreamText=text=>Interlocked.Exchange(ref update,text);
        if(ShowsSummary(previous))previous.StreamSummary=text=>Interlocked.Exchange(ref summaryUpdate,text);
        previous.ContextStatus=text=>Interlocked.Exchange(ref usageUpdate,text);
        var liveBody=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=15,LineHeight=24,Foreground=SkinUI.Ink,Margin=new Thickness(12,0,12,12)};
        var liveGroup=previous.StreamSummary==null?null:new StackPanel();
        if(liveGroup!=null)liveGroup.Children.Add(liveBody);
        FrameworkElement live=(FrameworkElement)liveGroup??liveBody;
        SummaryPanel liveSummary=null;
        void Meter(){
          int level=Volatile.Read(ref actual);
          string caption=textScale?scale[choice]:level>0
            ?(choice==0?"自动 · ":"")+ReasoningPolicy.Display(effortModel,level):choice==0?"判断中":scale[choice];
          effortTimer.Text=(showEffort?caption:serviceName)+" · "+elapsed.Elapsed.TotalSeconds.ToString("0.0")+" 秒";
          string status=Interlocked.Exchange(ref usageUpdate,null);
          if(string.IsNullOrEmpty(status))return;
          context.Text=status;context.Visibility=Visibility.Visible;
        }
        var timer=new DispatcherTimer(DispatcherPriority.Background,View.Dispatcher){Interval=TimeSpan.FromMilliseconds(120)};
        timer.Tick+=(s,e)=>{
          if(closed||request.IsCancellationRequested){timer.Stop();return;}
          Meter();
          var text=Interlocked.Exchange(ref update,null);
          var summary=Interlocked.Exchange(ref summaryUpdate,null);
          if(string.IsNullOrEmpty(text)&&string.IsNullOrWhiteSpace(summary))return;
          bool follow=history.ScrollableHeight-history.VerticalOffset<28;
          if(live.Parent==null)turns.Children.Add(live);
          if(liveGroup!=null&&!string.IsNullOrWhiteSpace(summary)){
            if(liveSummary==null){
              liveSummary=new SummaryPanel(true);
              liveGroup.Children.Insert(0,liveSummary);
            }
            liveSummary.ShowText(summary,true);
          }
          if(!string.IsNullOrEmpty(text)){
            int start=Math.Max(0,text.Length-2400);
            if(start>0&&char.IsLowSurrogate(text[start]))start--;
            liveBody.Text=start==0?text:"…"+text.Substring(start);
            notice.Text="正在回答 · "+text.Length.ToString("N0")+" 字符";
          }
          if(follow)history.ScrollToEnd();
        };
        Meter();timer.Start();
        try{
          var next=await submit(previous,question,request.Token);
          request.Token.ThrowIfCancellationRequested();
          if(closed)return;
          if(string.IsNullOrEmpty(next?.Answer))throw new InvalidOperationException("未收到回答，请重试。");
          timer.Stop();elapsed.Stop();turns.Children.Remove(live);Meter();
          if(next.ExternalQuery)ProtectReport();
          last=next;SetOrigin(next);
          buddy.Say("有回音啦！","一起看看？","等到啦！");
          string meta=next.Status;
          if(Volatile.Read(ref actual)>0)meta=string.IsNullOrEmpty(meta)?effortTimer.Text:meta+"  ·  "+effortTimer.Text;
          var answer=Message(next.Answer,false,meta);
          TrimHistory();
          files.Clear();pictures.Clear();fileList.Children.Clear();Ready();ShowReply(answer);
        }catch(Exception e){
          if(closed)return;
          turns.Children.Remove(live);
          turns.Children.Remove(bubble);
          context.Visibility=Visibility.Collapsed;
          if(HasFiles)Find<ScrollViewer>("Attachments").Visibility=Visibility.Visible;
          if(parent!=last)draftParent=parent;
          input.Text=draft;input.CaretIndex=input.Text.Length;
          notice.Text=request.IsCancellationRequested?"已停止，消息已放回输入框":e is InvalidOperationException?e.Message:"发送失败，请重试";
        }finally{
          timer.Stop();
          previous.Documents=null;previous.StreamText=null;previous.StreamSummary=null;previous.ContextStatus=null;previous.EffortStatus=null;
          pending=null;pendingQuestion=null;
          if(!closed){
            effortTimer.Visibility=Visibility.Collapsed;if(showEffort){effort.Visibility=Visibility.Visible;RefreshEffort();}
            input.IsReadOnly=false;Update();if(View.IsActive)input.Focus();
          }
        }
      }
    }
  }
}
