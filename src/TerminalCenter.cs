using System;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace EeveeIme {
#if CHECK
  // Isolated tests use their own HWND to exercise the page with a test hub.
  internal sealed class TerminalCenter : Window {
    readonly TerminalCenterView view;
    internal void SetShortcut(string binding)=>view.SetShortcut(binding);
    internal TerminalCenter(EffectHub hub){
      new InternalIme(this);
      Title="EEVEE · 终端任务中心";
      WindowStartupLocation=WindowStartupLocation.CenterScreen;
      var work=SystemParameters.WorkArea;
      Width=Math.Min(688,work.Width-16);MinWidth=Math.Min(628,Width);
      Height=Math.Min(522,work.Height-16);MinHeight=Math.Min(356,Height);
      Background=SkinUI.Paper;Foreground=SkinUI.Ink;UseLayoutRounding=true;
      FontFamily=new FontFamily("Microsoft YaHei UI");FontSize=14;
      SetResourceReference(IconProperty,"SkinIcon");
      // Main.xaml owns the controls' skins. Share only styles, never its visual tree.
      foreach(var key in new object[]{typeof(Button),"primary",typeof(ListBox),typeof(CheckBox),
                                      typeof(ComboBox),typeof(ComboBoxItem),typeof(ScrollBar)}){
        if(Application.Current?.MainWindow?.TryFindResource(key) is Style style)Resources[key]=style;
      }
      var desk=new TerminalDesk(hub);
      view=new TerminalCenterView(desk,this);
      desk.ParametersChanged=view.RefreshValues;
      // Some fixtures deliver synthetic strokes to their window directly.
      KeyDown+=(s,e)=>{if(e.OriginalSource==this)view.HandleKey(s,e);};
      Closed+=(s,e)=>desk.Dispose();
      view.ReturnRequested+=Close;
      NameScope.SetNameScope(this,NameScope.GetNameScope(view.EmbeddedView));
      Content=view.EmbeddedView;
    }
  }
#endif

  internal sealed partial class TerminalCenterView : Forms.IWin32Window {
    enum Page { Current, Recent, Favorites, Command }
    readonly TerminalDesk hub;
    readonly Window parent;
    internal Grid EmbeddedView{get;}
    internal event Action ReturnRequested;
    readonly ListBox tasks,records;
    readonly ComboBox audio;
    readonly CheckBox pile;
    readonly DispatcherTimer meter=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(250)};
    readonly DataTemplate row,recordRow;
    EffectState selected;
    EffectRecord record;
    Page page;
    internal bool Composing=>page==Page.Command;
    internal bool CanNavigate=>!closed&&loginTarget==null&&renaming==null;
    internal Func<string> CommandTask;
    string commandCount;
    internal void SetCommandCount(string count){
      commandCount=count;
      if(Composing)Label("Count").Text=count;
      UpdateTabHints();
    }
    internal Func<string,bool> HasOutput;
    internal Action<string> OpenOutput;
    string waiting,pendingTask,commandShortcut,taskShortcut;
    string activeCount,activeScripts;
    Slider dragging;
    bool updating,examples,closed,loadingRecords,libraryBusy,confirmClear,embedded;
    bool Visible=>EmbeddedView.IsVisible&&parent.WindowState!=WindowState.Minimized;
    IntPtr Forms.IWin32Window.Handle=>new WindowInteropHelper(parent).Handle;
    T Get<T>(string name) where T:FrameworkElement=>(T)EmbeddedView.FindName(name);
    TextBlock Label(string name)=>Get<TextBlock>(name);

    internal void SetShortcut(string binding){
      taskShortcut=binding;
      UpdateTabHints();
      if(Composing)return;
      var hint=Label("CenterShortcut");
      hint.Text=binding;
      hint.ToolTip="打开指令中心  ·  "+binding+"\n在「设置 → 输入设置 → 快捷键」中修改";
    }
    void UpdateTabHints(){
      var current=Get<Button>("CurrentTab");
      current.ToolTip="当前任务  ·  "+taskShortcut+(activeCount==null?"":"\n"+activeCount)+
        (activeScripts==null?"":"\n"+activeScripts);
      Get<Button>("CommandTab").ToolTip="桌面 AI 指令  ·  "+commandShortcut+
        (string.IsNullOrEmpty(commandCount)?"":"\n"+commandCount);
    }
    internal void SetCommandShortcut(string binding){
      commandShortcut=binding;
      var button=Get<Button>("CommandTab");
      button.Visibility=Visibility.Visible;
      UpdateTabHints();
      if(!Composing)return;
      var hint=Label("CenterShortcut");
      hint.Text=binding;
      hint.ToolTip=button.ToolTip;
    }
    internal void ConnectCommands(Action compose,Action retry){
      embedded=true;
      Get<DockPanel>("StandaloneSummary").Visibility=Visibility.Collapsed;
      Get<Button>("CommandTab").Click+=(s,e)=>compose();
      Get<Button>("GoCommand").Click+=(s,e)=>compose();
      Get<Button>("SeeSamples").Click+=(s,e)=>OpenSamples();
      Get<Button>("SamplesBack").Click+=(s,e)=>ShowCurrent();
      Get<Button>("SamplesBack").Visibility=Visibility.Visible;
      Get<Button>("DeskRetry").Click+=(s,e)=>retry();
      Get<Button>("TaskOutput").Click+=(s,e)=>{
        if(CanCloseTasks()&&HasOutput?.Invoke(selected.Id)==true)OpenOutput?.Invoke(selected.Id);
      };
      ShowPage();
    }
    void ExpandCommand(string prefix,bool expand){
      bool live=prefix=="Current";
      Get<StackPanel>(prefix+"Script").Visibility=expand?Visibility.Visible:Visibility.Collapsed;
      Get<Button>(live?"ToggleCommand":"ToggleRecordCommand").Content=expand?"收起原命令":"查看原命令";
      if(expand)Get<ScrollViewer>(live?"Detail":"RecordDetail").ScrollToTop();
      if(!live&&Get<StackPanel>("ReviewActions").IsVisible)
        Get<TextBlock>("ReviewLocation").Visibility=expand?Visibility.Collapsed:Visibility.Visible;
      UpdatePlainScript(live);
    }
    void UpdatePlainScript(bool live){
      if(live){
        bool plain=selected?.Script==true&&currentPanel==null&&Get<StackPanel>("CurrentScript").Visibility!=Visibility.Visible;
        Get<StackPanel>("CurrentPlain").Visibility=plain?Visibility.Visible:Visibility.Collapsed;
        if(plain)Label("CurrentPlainHint").Text=selected.Running?"此脚本没有可调参数。":"任务已结束，可在「最近」中再次运行。";
      }else{
        bool plain=record?.Script==true&&recordPanel==null&&illustration==null&&Get<StackPanel>("RecordScript").Visibility!=Visibility.Visible;
        Get<Image>("RecordPlain").Visibility=plain?Visibility.Visible:Visibility.Collapsed;
        Label("RecordHint").TextAlignment=plain?TextAlignment.Center:TextAlignment.Left;
      }
    }
    internal void OpenSamples(){
      if(!CanNavigate)return;
      SwitchTo(Page.Current);
      examples=true;
      ShowPage();
      Get<ScrollViewer>("Guide").ScrollToTop();
    }
    internal void ShowCommand(FrameworkElement view){
      if(!CanNavigate)return;
      Get<ContentControl>("CommandPane").Content=view;
      SwitchTo(Page.Command);
      // Attach the new editor before focus or output is routed to it.
      EmbeddedView.UpdateLayout();
    }
    internal void ShowCurrent(string taskId=null){
      if(!CanNavigate)return;
      SwitchTo(Page.Current);
      // The host can return a receipt before the next task list poll. Only
      // select its public ID, never a similarly named or replayed script.
      pendingTask=taskId;
      RefreshTasks();
    }
    internal void CommandFinished(){
      if(closed)return;
      bool missed=pendingTask!=null&&pendingTask!=CommandTask?.Invoke();
      if(missed)pendingTask=null;
      RefreshTasks();
      if(missed)Notice("本次任务已结束，可在「AI 指令」中查看运行结果。");
    }
    internal void Availability(string message){
      if(closed||waiting==message)return;
      waiting=message;
      ShowPage();
    }
    internal TerminalCenterView(TerminalDesk hub,Window parent){
      this.hub=hub;
      this.parent=parent;
      using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("TerminalCenter.xaml")){
        EmbeddedView=(Grid)XamlReader.Load(stream);
        row=(DataTemplate)EmbeddedView.Resources["TaskRow"];
        recordRow=(DataTemplate)EmbeddedView.Resources["RecordRow"];
      }
      InputMethod.SetIsInputMethodEnabled(EmbeddedView,false);
      InternalIme.Allow(Get<TextBox>("FavoriteName"));
      SetShortcut(hub.CenterShortcut);
      tasks=Get<ListBox>("Tasks");audio=Get<ComboBox>("Audio");pile=Get<CheckBox>("Pile");
      tasks.SelectionChanged+=(s,e)=>{if(!updating){pendingTask=null;RefreshTasks();}};
      records=Get<ListBox>("Records");
      InitRename();
      InitLogin();
      InitSamples();
      records.SelectionChanged+=(s,e)=>{if(!loadingRecords)ShowRecord();};
      records.AddHandler(Button.ClickEvent,new RoutedEventHandler((s,e)=>{
        if(page==Page.Favorites&&e.OriginalSource is Button button&&button.Name=="QuickReplay"&&
           button.IsVisible&&button.Tag is EffectRecord item&&item.IsFavorite){
          e.Handled=true;
          Replay(item);
        }
      }));
      Get<Button>("CurrentTab").Click+=(s,e)=>ShowCurrent(Composing?CommandTask?.Invoke():null);
      Get<Button>("RecentTab").Click+=(s,e)=>SwitchTo(Page.Recent);
      Get<Button>("FavoritesTab").Click+=(s,e)=>SwitchTo(Page.Favorites);
      Get<Button>("Star").Click+=(s,e)=>{
        if(selected!=null)LibraryAction(()=>hub.ToggleStar(selected));
      };
      Get<Button>("RecordStar").Click+=(s,e)=>{
        if(record!=null)LibraryAction(()=>hub.ToggleStar(record));
      };
      Get<Button>("Replay").Click+=(s,e)=>{
        if(record?.Script==true)ReviewReplay(true);
        else Replay(record);
      };
      Get<Button>("CancelReplay").Click+=(s,e)=>ReviewReplay(false);
      Get<Button>("ConfirmReplay").Click+=(s,e)=>{
        if(!Get<StackPanel>("ReviewActions").IsVisible)return;
        ReviewReplay(false);
        Replay(record);
      };
      Get<StackPanel>("ReviewActions").IsVisibleChanged+=(s,e)=>{
        if(!(bool)e.NewValue)ReviewReplay(false);
      };
      Get<ScrollViewer>("RecordDetail").SizeChanged+=(s,e)=>FitIllustration();
      Get<Button>("DiscussRecord").Click+=(s,e)=>{
        if(record!=null&&page!=Page.Current)LibraryAction(()=>hub.Discuss(record));
      };
      Get<Button>("DiscussCurrent").Click+=(s,e)=>{
        if(selected!=null&&page==Page.Current&&!examples&&!updating)LibraryAction(()=>hub.Discuss(selected));
      };
      Get<Button>("CopyRecord").Click+=(s,e)=>CopyCommand(record?.Command);
      Get<Button>("CopyCurrent").Click+=(s,e)=>CopyCommand(selected?.Command);
      Get<Button>("ExportCurrent").Click+=(s,e)=>{
        if(!CanNavigate||!CanCloseTasks()||selected.Program?.Script!=true)return;
        var panel=hub.PanelFor(selected);
        var values=panel==null||panel.Closed?null:Enumerable.Range(0,panel.Items.Length).Select(panel.Value).ToArray();
        TaskExportDialog.Show(parent,selected.Program.Copy(),values);
      };
      Get<Button>("ExportRecord").Click+=(s,e)=>{
        if(!CanNavigate||!Visible||loadingRecords||libraryBusy||!records.IsVisible||record?.Script!=true||
           (page!=Page.Favorites&&page!=Page.Recent)||record.IsFavorite!=(page==Page.Favorites))return;
        // Export the reviewed snapshot, including any saved PS1 body, never
        // the text control or an external file that may since have changed.
        TaskExportDialog.Show(parent,record.Copy(),RecordValues(record));
      };
      Get<Button>("ResetParameters").Click+=(s,e)=>ResetParameters(currentPanel);
      Get<Button>("ResetRecordParameters").Click+=(s,e)=>ResetParameters(recordPanel);
      Get<Button>("ToggleCommand").Click+=(s,e)=>ExpandCommand("Current",!Get<StackPanel>("CurrentScript").IsVisible);
      Get<Button>("ToggleRecordCommand").Click+=(s,e)=>ExpandCommand("Record",!Get<StackPanel>("RecordScript").IsVisible);
      Get<Button>("Forget").Click+=(s,e)=>{
        if(page==Page.Recent&&record!=null)LibraryAction(()=>hub.Forget(record));
      };
      var clear=Get<Button>("ClearRecent");
      clear.Click+=(s,e)=>{
        if(page!=Page.Recent||record==null)return;
        if(confirmClear){CancelClear();LibraryAction(hub.ClearRecent);}
        else{
          confirmClear=true;clear.Content="确认清空";
          Notice("再次点击清空最近记录，收藏会保留。按 Esc 取消。");
        }
      };
      clear.LostKeyboardFocus+=(s,e)=>CancelClear();
      // A second click must not launch another copy or operate on the next row.
      EmbeddedView.PreviewMouseLeftButtonDown+=(s,e)=>{
        if(Composing||renaming!=null||loginTarget!=null)return;
        if(e.ClickCount==2&&e.OriginalSource is TextBlock title&&
           (title.Name=="RowTitle"||title.Name=="TaskTitle"||title.Name=="RecordTitle")){
          e.Handled=true;
          BeginRename();
          return;
        }
        if(e.ClickCount>1&&!Get<TextBox>("CurrentCommand").IsMouseOver&&!Get<TextBox>("RecordCommand").IsMouseOver)
          e.Handled=true;
      };
      EmbeddedView.PreviewKeyDown+=(s,e)=>{
        if(e.IsRepeat&&(e.Key==Key.Enter||e.Key==Key.Space)&&Keyboard.Modifiers==ModifierKeys.None&&
           Keyboard.FocusedElement is Button)e.Handled=true;
      };
      Get<Button>("Examples").Click+=(s,e)=>{examples=!examples;ShowPage();};
      Get<Button>("Pause").Click+=(s,e)=>Run(selected,selected?.Paused==true?"resume":"pause");
      // These two buttons cannot take keyboard focus. A deliberate click (or
      // accessibility Invoke) is independent of the terminal command protocol.
      Get<Button>("Stop").Click+=(s,e)=>{if(CanCloseTasks())hub.CloseTask(selected.Id);};
      Get<Button>("StopAll").Click+=(s,e)=>{if(CanCloseTasks())hub.CloseAllTasks();};
      Get<Button>("Tint").Click+=(s,e)=>PickColor(selected);
      Get<Button>("AutoColor").Click+=(s,e)=>Run(selected,"set color=auto");
      pile.Click+=(s,e)=>Run(selected,"set pile="+(pile.IsChecked==true?"on":"off"));
      audio.SelectionChanged+=(s,e)=>{
        if(updating||selected==null||!(audio.SelectedValue is string id)||selected.Source==id)return;
        Run(selected,id==""?"unlink":"link "+id);
      };
      // Scrolling past a focused picker should not enable audio capture.
      audio.PreviewMouseWheel+=ScrollPastChoice;
      foreach(string key in new[]{"Speed","Density","Wind","Sensitivity"})WireSlider(key);
      EmbeddedView.KeyDown+=HandleKey;
      meter.Tick+=(s,e)=>UpdateStatus();
      EmbeddedView.IsVisibleChanged+=(s,e)=>UpdateMeter();
      parent.StateChanged+=OnStateChanged;
      parent.Closed+=OnClosed;
      RefreshTasks();
      SwitchTo(Page.Current);
      hub.Changed+=RefreshTasks;
      hub.LibraryChanged+=RefreshLibrary;
    }

    void OnStateChanged(object sender,EventArgs e)=>UpdateMeter();
    void OnClosed(object sender,EventArgs e)=>Close();
    internal void Close(){
      if(closed)return;
      closed=true;
      parent.Closed-=OnClosed;
      parent.StateChanged-=OnStateChanged;
      EmbeddedView.KeyDown-=HandleKey;
      hub.Changed-=RefreshTasks;
      hub.LibraryChanged-=RefreshLibrary;
      recordPanel?.Dispose();
      meter.Stop();
      sampleCheck?.Cancel();
      sampleWindow?.Close();
      EndLogin();
      EndRename();
    }
    internal void HandleKey(object sender,KeyEventArgs e){
      if(closed||Composing||Keyboard.Modifiers!=ModifierKeys.None)return;
      if(e.Key==Key.F2&&loginTarget==null&&renaming==null&&!examples){
        e.Handled=true;BeginRename();return;
      }
      if(e.Key!=Key.Escape||audio.IsDropDownOpen)return;
      e.Handled=true;
      if(!e.IsRepeat)Back();
    }
    internal void Back(){
      if(closed)return;
      if(loginTarget!=null)EndLogin();
      else if(renaming!=null)EndRename();
      else if(Composing)ShowCurrent(CommandTask?.Invoke());
      else if(Get<StackPanel>("ReviewActions").IsVisible)ReviewReplay(false);
      else if(confirmClear)CancelClear();
      else if(audio.IsDropDownOpen)audio.IsDropDownOpen=false;
      else if(examples){examples=false;ShowPage();}
      else ReturnRequested?.Invoke();
    }
    bool CanCloseTasks()=>!closed&&!updating&&waiting==null&&pendingTask==null&&page==Page.Current&&!examples&&selected!=null&&Visible;

    void Run(EffectState target,string action){
      if(closed||updating||target==null||target.Script)return;
      string error=hub.Control(target,action);
      if(error==null)return; // Successful operations raise Changed synchronously.
      RefreshTasks();
      Notice(error);
    }

    // A drag uses one revision, even if a terminal updates a task mid-gesture.
    // Keyboard steps and direct track clicks are single edits.
    void WireSlider(string key){
      var slider=Get<Slider>(key);
      EffectState target=null;
      double initial=0;
      void Commit(EffectState state){
        string value=slider.Value.ToString("0.##",CultureInfo.InvariantCulture);
        Run(state,"set "+key.ToLowerInvariant()+"="+value);
      }
      slider.AddHandler(Thumb.DragStartedEvent,new DragStartedEventHandler((s,e)=>{
        target=selected;initial=slider.Value;dragging=slider;
      }),true);
      slider.AddHandler(Thumb.DragCompletedEvent,new DragCompletedEventHandler((s,e)=>{
        dragging=null;
        if(!e.Canceled&&slider.Value!=initial&&target?.Id==selected?.Id)Commit(target);
        else RefreshTasks();
        target=null;
      }),true);
      slider.ValueChanged+=(s,e)=>{
        Describe(slider);
        if(!updating&&dragging!=slider&&slider.IsVisible&&slider.IsEnabled)Commit(selected);
      };
    }
    void Describe(Slider slider){
      double v=slider.Value;
      string value=v.ToString("0.0#",CultureInfo.InvariantCulture)+"×";
      if(slider.Name=="Wind")value=v==0?"无风":(v<0?"← ":"→ ")+Math.Abs(v).ToString("0.0#",CultureInfo.InvariantCulture);
      Label(slider.Name+"Value").Text=value;
    }
    void ReadSlider(string key,double value){
      var slider=Get<Slider>(key);
      if(slider==dragging)return;
      slider.Value=value;
      Describe(slider);
    }
    string ChooseColor(string initial){
      using(var picker=new Forms.ColorDialog{FullOpen=true,AnyColor=true}){
        picker.Color=initial=="auto"?System.Drawing.Color.White:System.Drawing.ColorTranslator.FromHtml(initial);
        return picker.ShowDialog(this)==Forms.DialogResult.OK?"#"+(picker.Color.ToArgb()&0xFFFFFF).ToString("X6"):null;
      }
    }
    void PickColor(EffectState target){
      if(target==null||target.Music||target.Script)return;
      string color=ChooseColor(target.Color);
      if(color!=null&&color!=target.Color)Run(target,"set color="+color);
    }

    static string Glyph(string kind){
      switch(kind){
        case "script":return "M2,2 H18 Q20,2 20,4 V16 Q20,18 18,18 H2 Q0,18 0,16 V4 Q0,2 2,2 Z M4,7 L8,10 4,13 M11,13 H16";
        case "snow":return "M10,0 V20 M1.34,5 L18.66,15 M1.34,15 L18.66,5 M7,2 L10,5 13,2 M7,18 L10,15 13,18 M2,9 L5.7,7.5 5,3.5 M15,16.5 L14.3,12.5 18,11 M2,11 L5.7,12.5 5,16.5 M15,3.5 L14.3,7.5 18,9";
        case "rain":return "M3,11 C-1,10 0,4 4,4 C6,-1 14,0 15,5 C21,4 22,11 17,11 M7,10 L4,16 M12,10 L8,19 M16,12 L13,18";
        case "stars":return "M8,3 Q9,10 16,11 Q9,12 8,19 Q7,12 0,11 Q7,10 8,3 Z M17,0 V6 M14,3 H20 M17,16 V20 M15,18 H19";
        case "confetti":return "M6,6 L0,20 14,14 Z M4,11 L9,16 M3,15 L5,18 M10,7 Q15,4 12,0 M13,9 L18,4 M15,12 Q19,10 20,13 M6,1 V2 M18,17 V18";
        default:return "M6,15 V4 L19,1 V12 M6,8 L19,5 M6,15 A3,2.6 0 1 0 6,16 Z M19,12 A3,2.6 0 1 0 19,13 Z";
      }
    }
    void RefreshTasks(){
      if(closed||updating)return;
      updating=true;
      try{
        var live=hub.Snapshot();
        // Do not close a task that appeared while the user held the button.
        var stopAll=Get<Button>("StopAll");
        if(stopAll.IsMouseCaptured&&live.Length!=tasks.Items.Count)stopAll.ReleaseMouseCapture();
        int index=Math.Max(0,tasks.SelectedIndex);
        // Keep each item in place. Refreshing the list wholesale would drop
        // keyboard focus, scroll position and the selected task after each edit.
        foreach(var item in tasks.Items.Cast<ListBoxItem>().ToArray())
          if(!live.Any(t=>t.Id==((EffectState)item.Tag).Id))tasks.Items.Remove(item);
        foreach(var state in live){
          var item=tasks.Items.Cast<ListBoxItem>().FirstOrDefault(i=>((EffectState)i.Tag).Id==state.Id);
          if(item==null){
            item=new ListBoxItem{ContentTemplate=row,Tag=state};
            tasks.Items.Add(item);
          }
          string status=!string.IsNullOrEmpty(state.PlaybackStatus)?state.PlaybackStatus:state.Paused?"已暂停":"运行中";
          var content=new{Title=DisplayTitle(state),state.Id,Glyph=Glyph(state.Kind),
            State=status+"  ·  "+state.Started.ToString("HH:mm:ss")};
          if(!content.Equals(item.Content)){
            item.Content=content;
            item.ToolTip=content.Title+"\n"+status+"  ·  "+state.Id;
            System.Windows.Automation.AutomationProperties.SetName(item,content.Title+" "+state.Id+" "+status);
          }
          item.Tag=state;
        }
        if(pendingTask!=null){
          var match=tasks.Items.Cast<ListBoxItem>().FirstOrDefault(i=>((EffectState)i.Tag).Id==pendingTask);
          if(match!=null){
            pendingTask=null;
            tasks.SelectedItem=match;
            tasks.ScrollIntoView(match);
          }else if(CommandTask?.Invoke()!=pendingTask)pendingTask=null;
        }
        if(tasks.SelectedIndex<0&&live.Length>0)tasks.SelectedIndex=Math.Min(index,live.Length-1);
        var next=(tasks.SelectedItem as ListBoxItem)?.Tag as EffectState;
        bool changed=next?.Id!=selected?.Id;
        if(changed){
          // Do not let a pending mouse release act on an automatic replacement.
          if(Get<Grid>("CurrentCard").IsMouseCaptureWithin)Mouse.Capture(null);
          audio.IsDropDownOpen=false;
          ExpandCommand("Current",false);
          Get<ScrollViewer>("Detail").ScrollToTop();
          if(next!=null)tasks.ScrollIntoView(tasks.SelectedItem);
        }
        selected=next;
        int scripts=live.Count(t=>t.Script&&t.Running);
        int running=hub.RunningCount;
        activeCount=live.Length==0?"暂无活动任务":"共 "+live.Length+" 项  ·  运行中 "+running+" 项";
        activeScripts=scripts>0?"运行中的任务含 "+scripts+" 个脚本":null;
        UpdateTabHints();
        Get<Ellipse>("CurrentDot").Visibility=running>0?Visibility.Visible:Visibility.Collapsed;
        System.Windows.Automation.AutomationProperties.SetItemStatus(Get<Button>("CurrentTab"),activeCount);
        if(selected!=null)ShowDetails(selected,live);
        else ShowScript("Current",null,null);
        ShowParameters(hub.PanelFor(selected));
        UpdatePlainScript(true);
        if(page==Page.Current||Composing)ShowPage();
      }finally{updating=false;}
    }
    void ShowDetails(EffectState state,EffectState[] live){
      Get<Button>("TaskOutput").Visibility=state.Script&&HasOutput?.Invoke(state.Id)==true?Visibility.Visible:Visibility.Collapsed;
      Label("TaskTitle").Text=DisplayTitle(state);
      Label("TaskTitle").ToolTip=Label("TaskTitle").Text+"\n任务 ID  "+state.Id;
      Label("Origin").Text=state.Origin;
      Label("Origin").ToolTip=state.Started.ToString("yyyy-MM-dd HH:mm:ss")+" 启动  ·  "+state.Id;
      Get<Button>("Stop").ToolTip=state.Script?"结束此脚本及其受管理的子进程":"只关闭选中的任务";
      Get<Button>("Pause").Visibility=state.Script?Visibility.Collapsed:Visibility.Visible;
      Get<Button>("Pause").Content=state.PlaybackStatus=="已播完"?"重播":
        state.PlaybackStatus=="播放失败"?"重试":state.Paused?"继续":"暂停";
      Get<Ellipse>("Dot").Opacity=state.Paused||!string.IsNullOrEmpty(state.PlaybackStatus) ? .4 : 1;
      Get<Grid>("Tuning").Visibility=state.Music||state.Script?Visibility.Collapsed:Visibility.Visible;
      Get<StackPanel>("Music").Visibility=state.Music?Visibility.Visible:Visibility.Collapsed;
      ShowScript("Current",state.Script?state.Command:null,state.DirectoryPath);
      if(state.Script)return;
      if(state.Music){
        var links=live.Where(t=>t.Source==state.Id).Select(t=>DisplayTitle(t)+"  ·  "+t.Id);
        Label("Links").Text=string.Join("\n",links.DefaultIfEmpty("还没有特效跟随这项音乐。"));
        return;
      }
      ReadSlider("Speed",state.Speed);ReadSlider("Density",state.Density);
      ReadSlider("Wind",state.Wind);ReadSlider("Sensitivity",state.Sensitivity);
      pile.IsChecked=state.Pile;
      bool auto=state.Color=="auto";
      Get<Button>("AutoColor").IsEnabled=!auto;
      Label("ColorText").Text=auto?"自动配色":state.Color;
      var swatch=Get<Rectangle>("Swatch");
      if(auto)swatch.SetResourceReference(Shape.FillProperty,"SkinHeader");
      else swatch.Fill=new SolidColorBrush((Color)ColorConverter.ConvertFromString(state.Color));
      var choices=new[]{new{Id="",Label="不联动"},new{Id="output",Label="系统播放的声音"}}
        .Concat(live.Where(t=>t.Music).Select(t=>new{t.Id,Label=DisplayTitle(t)+"  ·  "+t.Id})).ToArray();
      if(!audio.Items.Cast<object>().SequenceEqual(choices))audio.ItemsSource=choices;
      audio.SelectedValue=state.Source;
      Get<Slider>("Sensitivity").IsEnabled=state.Source!="";
      if(state.Source=="")Label("SensitivityValue").Text="—";
    }

    void ShowScript(string prefix,string command,string directory){
      var editor=Get<TextBox>(prefix+"Command");
      var location=Label(prefix+"Directory");
      bool visible=!string.IsNullOrEmpty(command);
      Get<Button>("Export"+prefix).Visibility=Get<Button>(prefix=="Current"?"ToggleCommand":"ToggleRecordCommand").Visibility=
        visible?Visibility.Visible:Visibility.Collapsed;
      if(!visible)ExpandCommand(prefix,false);
      location.Text=visible?"工作目录  "+(string.IsNullOrWhiteSpace(directory)?
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile):directory):"";
      location.ToolTip=location.Text;
      // A different task's status can refresh the list while the user is
      // selecting text here. Do not disturb the scroll position or selection.
      if(editor.Text!=(command??"")){
        editor.Text=command??"";
        editor.Select(0,0);
        editor.ScrollToHome();
      }
      if(visible)Label(prefix=="Current"?"CurrentCaption":"ScriptCaption").Text=
        "原命令  ·  "+command.Length.ToString("N0")+" 字符";
    }
    void CopyCommand(string command){
      if(string.IsNullOrEmpty(command))return;
      try{Clipboard.SetText(command);Notice("已复制原命令。");}
      catch(System.Runtime.InteropServices.ExternalException){Notice("剪贴板正忙，请稍后重试。");}
    }
    void ShowCurrentStar(){
      var saved=hub.FavoriteFor(selected);
      ShowLogin("LoginCurrent",saved,selected!=null);
      if(selected!=null)ShowStar("Star",saved!=null,selected.Music||selected.Source!=""&&selected.Source!="output",selected.Script);
    }
    void ShowStar(string key,bool starred,bool music,bool script){
      Get<Button>(key=="Star"?"RenameCurrent":"RenameRecord").Visibility=starred?Visibility.Visible:Visibility.Collapsed;
      var button=Get<Button>(key);
      button.Tag=starred;
      button.Content=starred?"已收藏":"收藏";
      button.SetResourceReference(Control.BackgroundProperty,starred?"Soft":"Wash");
      string hint=starred?"取消收藏":script?"收藏原命令和工作目录":"收藏当前配置";
      button.ToolTip=script&&!starred?hint+"，以后可一键执行。":music?hint+"。收藏音乐会在本机加密记住选曲。":hint;
      System.Windows.Automation.AutomationProperties.SetName(button,hint);
    }
    void SwitchTo(Page next){
      pendingTask=null;
      CancelClear();
      examples=false;
      if(page!=next){
        ExpandCommand("Current",false);
        if(record!=null)LoadRecordPanel(null);
        page=next;
        record=null;
        ShowScript("Record",null,null);
        loadingRecords=true;
        try{records.Items.Clear();}
        finally{loadingRecords=false;}
      }
      foreach(Page tab in Enum.GetValues(typeof(Page))){
        var button=Get<Button>(tab+"Tab");
        button.Background=Brushes.Transparent;
        button.SetResourceReference(Control.ForegroundProperty,tab==page?"Accent":"Muted");
        button.FontWeight=tab==page?FontWeights.SemiBold:FontWeights.Normal;
        Get<Border>(tab+"Line").Visibility=tab==page?Visibility.Visible:Visibility.Collapsed;
      }
      if(Composing)SetCommandShortcut(commandShortcut);
      else SetShortcut(hub.CenterShortcut);
      if(page==Page.Current||Composing)ShowPage();
      else RefreshLibrary();
    }
    internal void SelectRevision(string id){
      if(closed||loginTarget!=null||renaming!=null)return;
      SwitchTo(Page.Recent);
      var revision=records.Items.Cast<ListBoxItem>().FirstOrDefault(i=>((EffectRecord)i.Tag).Id==id);
      if(revision==null)return;
      records.SelectedItem=revision;
      records.ScrollIntoView(revision);
      Notice("新版已另存，原任务保持不变。可在这里运行或收藏新版。");
    }
    void CancelClear(){
      if(!confirmClear)return;
      confirmClear=false;
      Get<Button>("ClearRecent").Content="清空最近";
      Notice();
    }
    void LibraryAction(Func<string> action){
      if(closed||libraryBusy)return;
      CancelClear();
      libraryBusy=true;
      try{Notice(action());}
      finally{libraryBusy=false;}
    }
    void Replay(EffectRecord item){
      if(renaming!=null||loginTarget!=null||item==null||page==Page.Current||loadingRecords||!Visible||
         item.IsFavorite!=(page==Page.Favorites)||!records.IsVisible)return;
      LibraryAction(()=>{
        var before=hub.Snapshot();
        string error=hub.Replay(item,RecordValues(item));
        if(error!=null||closed)return error;
        // A music-linked scene may start both a player and a visual. Prefer
        // the requested kind, including a player reused by the hub.
        var matches=tasks.Items.Cast<ListBoxItem>().Where(i=>((EffectState)i.Tag).Kind==item.Kind);
        var target=matches.LastOrDefault(i=>!before.Any(t=>t.Id==((EffectState)i.Tag).Id))??matches.LastOrDefault();
        SwitchTo(Page.Current);
        if(target!=null)tasks.SelectedItem=target;
        return null;
      });
    }
    // Keep the favorite list's one-click action. In the detail pane the
    // source is initially hidden, so let the user review it before starting.
    void ReviewReplay(bool review){
      Get<StackPanel>("ReviewActions").Visibility=review?Visibility.Visible:Visibility.Collapsed;
      Get<TextBlock>("ReviewLocation").Visibility=review&&!Get<StackPanel>("RecordScript").IsVisible?
        Visibility.Visible:Visibility.Collapsed;
      if(review)Get<ScrollViewer>("RecordDetail").ScrollToTop();
      Get<Button>("Replay").Visibility=Get<Button>("DiscussRecord").Visibility=
        review?Visibility.Collapsed:Visibility.Visible;
    }
    void RefreshLibrary(){
      if(closed)return;
      CancelClear();
      RefreshTasks();
      if(page==Page.Current||Composing)return;
      bool favorites=page==Page.Favorites;
      var rows=favorites?hub.Favorites():hub.Recent();
      // Library updates are independent of live tasks. Keep the same selected
      // record and list item even if a new terminal preview arrives above it.
      if(records.IsMouseCaptureWithin&&Mouse.Captured is Button)Mouse.Capture(null);
      loadingRecords=true;
      try{
        int index=Math.Max(0,records.SelectedIndex);
        var existing=records.Items.Cast<ListBoxItem>().ToDictionary(it=>((EffectRecord)it.Tag).Id);
        var incoming=rows.ToDictionary(r=>r.Id);
        foreach(var old in existing)
          if(!incoming.ContainsKey(old.Key))records.Items.Remove(old.Value);
        for(int i=0;i<rows.Length;i++){
          var entry=rows[i];
          bool add=!existing.TryGetValue(entry.Id,out var item);
          if(add)item=new ListBoxItem{ContentTemplate=recordRow};
          else if(records.Items[i]!=item){records.Items.Remove(item);add=true;}
          item.Tag=entry;
          item.Content=new{
            Record=entry,entry.Title,Glyph=Glyph(entry.Kind),
            Summary=entry.ListSummary,
            Time=entry.Created.ToString("MM-dd HH:mm")+"  ·  "+entry.Status,
            Quick=favorites?Visibility.Visible:Visibility.Collapsed,
            Mark=entry.Starred&&!favorites?Visibility.Visible:Visibility.Collapsed,
            RunTip=(entry.Script?"立即执行原命令 · ":"一键运行 · ")+entry.Title
          };
          System.Windows.Automation.AutomationProperties.SetName(item,entry.Title+" "+entry.Status);
          if(add)records.Items.Insert(i,item);
        }
        if(rows.Length>0&&records.SelectedIndex<0)records.SelectedIndex=Math.Min(index,rows.Length-1);
      }finally{loadingRecords=false;}
      ShowRecord();
      ShowPage();
    }
    void ShowRecord(){
      CancelClear();
      var next=(records.SelectedItem as ListBoxItem)?.Tag as EffectRecord;
      if(next?.Id!=record?.Id||next!=null&&(record==null||!next.Same(record))){
        if(Get<Grid>("RecordCard").IsMouseCaptureWithin||Get<Button>("Forget").IsMouseCaptured)Mouse.Capture(null);
        ReviewReplay(false);
        ExpandCommand("Record",false);
        Get<ScrollViewer>("RecordDetail").ScrollToTop();
        LoadRecordPanel(next);
        if(next!=null)records.ScrollIntoView(records.SelectedItem);
      }
      record=next;
      bool favorites=page==Page.Favorites;
      ShowLogin("LoginRecord",favorites?record:null,favorites&&record!=null);
      ShowScript("Record",record?.Script==true?record.Command:null,record?.DirectoryPath);
      UpdatePlainScript(false);
      if(record==null){
        Get<Path>("EmptyGlyph").Data=Geometry.Parse(favorites?
          "M12,2 L15,8.5 22,9.5 17,14.5 18,22 12,18.5 6,22 7,14.5 2,9.5 9,8.5 Z":
          "M3,5 V10 H8 M3,10 A10,10 0 1 1 4,17 M12,6 V12 L16,15");
        Label("EmptyTitle").Text=favorites?"还没有收藏":"还没有最近记录";
        Label("EmptyHint").Text=favorites?"在「当前」或「最近」中点 ☆ 收藏，就能在这里一键运行。":"用 EEVEE 在终端生成命令、脚本、桌面特效或音乐任务后，这里会保留最近 20 条。";
        return;
      }
      Label("RecordTitle").Text=record.Title;
      Label("RecordTitle").ToolTip=record.Title;
      string origin=string.IsNullOrEmpty(record.Origin)?"":"  ·  "+record.Origin;
      Label("RecordTime").Text=record.Created.ToString("MM-dd HH:mm")+origin;
      Label("RecordTime").ToolTip=record.Created.ToString("yyyy-MM-dd HH:mm:ss")+origin;
      Label("RecordStatus").Text=record.Status;
      Get<Border>("RecordSettings").Visibility=record.Script?Visibility.Collapsed:Visibility.Visible;
      Label("RecordCaption").Text=record.Music?"音乐设置":"效果参数";
      Label("RecordSummary").Text=record.Script?"":record.Summary;
      var track=Label("TrackName");
      track.Visibility=string.IsNullOrEmpty(record.TrackName)?Visibility.Collapsed:Visibility.Visible;
      track.Text=record.TrackName;track.ToolTip=record.TrackName;
      Label("RecordHint").Text=record.Script?"运行前请核对原命令和工作目录。":
        record.NeedsFile?"选择本机音乐后即可运行。收藏音乐会在本机加密记住选曲。":
        record.Source=="output"?"特效会跟随系统正在播放的声音。":
        record.Music||record.Source=="player"?"若音乐文件不可用，运行时会提示重新选曲。":
        "";
      Label("RecordHint").Visibility=Label("RecordHint").Text.Length>0?Visibility.Visible:Visibility.Collapsed;
      ShowStar("RecordStar",record.Starred,record.Music||record.Source=="player",record.Script);
      Get<Button>("Replay").Content=record.NeedsFile?"选择文件":"运行";
      Get<Button>("Replay").ToolTip=record.Script?"按当前参数运行原命令":record.NeedsFile?"选择本机音乐后运行":"启动副本";
      Get<Button>("Forget").Visibility=Get<Button>("ClearRecent").Visibility=favorites?Visibility.Collapsed:Visibility.Visible;
      Notice();
    }
    internal void Notice(string message=null){
      if(closed)return;
      if(string.IsNullOrEmpty(message))message=hub.LibraryError;
      bool alert=!string.IsNullOrEmpty(message);
      var notice=Label("Notice");
      notice.SetResourceReference(TextBlock.ForegroundProperty,alert?"Accent":"Muted");
      notice.Text=alert?message:
        page==Page.Favorites&&record?.AtLogin==true?"登录 Windows 后自动运行。取消勾选或取消收藏可关闭自启。":
        page==Page.Current&&!examples&&selected?.Running==true?"关闭窗口后任务仍会运行。":"";
      notice.Visibility=!Composing&&waiting==null&&pendingTask==null&&notice.Text.Length>0?Visibility.Visible:Visibility.Collapsed;
    }
    void ShowPage(){
      bool loading=waiting!=null||pendingTask!=null;
      bool ready=!Composing&&!loading;
      Get<ContentControl>("CommandPane").Visibility=Composing?Visibility.Visible:Visibility.Collapsed;
      Get<Border>("DeskWaiting").Visibility=!Composing&&loading?Visibility.Visible:Visibility.Collapsed;
      if(loading){
        Label("DeskWaitTitle").Text=waiting==null?"正在定位本次任务":waiting==""?"正在连接任务中心":"等待任务后台连接";
        Label("DeskWaitMessage").Text=waiting??"";
        Get<Button>("DeskRetry").Visibility=string.IsNullOrEmpty(waiting)?Visibility.Collapsed:Visibility.Visible;
      }
      Get<Border>("TaskPane").Visibility=ready?Visibility.Visible:Visibility.Collapsed;
      Label("Notice").Visibility=ready?Visibility.Visible:Visibility.Collapsed;
      if(!ready){
        Label("Count").Text=Composing&&commandCount!=null?commandCount:waiting!=null?"正在连接任务后台":activeCount;
        Label("Count").ToolTip=Composing?"桌面指令的生成进度。运行的脚本可在「当前」中查看。":waiting==null?activeScripts:null;
        Get<Button>("Examples").Visibility=Visibility.Collapsed;
        meter.Stop();
        return;
      }
      if(!embedded&&selected==null)examples=false;
      bool current=page==Page.Current,guide=examples||!embedded&&selected==null;
      if(current)ShowCurrentStar();
      int automatic=page==Page.Favorites?records.Items.Cast<ListBoxItem>().Count(i=>((EffectRecord)i.Tag).AtLogin):0;
      Label("Count").Text=current?activeCount:page==Page.Favorites?"已收藏 "+records.Items.Count+" 项"+
        (automatic>0?"  ·  "+automatic+" 项自启":""):"最近生成  "+records.Items.Count+" / 20";
      if(!current)Get<Button>(page+"Tab").ToolTip=Label("Count").Text;
      Get<Grid>("Workspace").Visibility=current&&!guide&&selected!=null?Visibility.Visible:Visibility.Collapsed;
      Get<StackPanel>("EmptyCurrent").Visibility=current&&!guide&&selected==null?Visibility.Visible:Visibility.Collapsed;
      Get<ScrollViewer>("Guide").Visibility=current&&guide?Visibility.Visible:Visibility.Collapsed;
      Get<Grid>("Library").Visibility=!current&&record!=null?Visibility.Visible:Visibility.Collapsed;
      Get<StackPanel>("RecordEmpty").Visibility=!current&&record==null?Visibility.Visible:Visibility.Collapsed;
      var button=Get<Button>("Examples");
      Label("Count").ToolTip=current?activeScripts:null;
      button.Visibility=!embedded&&current&&selected!=null?Visibility.Visible:Visibility.Collapsed;
      button.Content=examples?"返回任务":"使用示例";
      Notice();
      UpdateMeter();
    }
    void UpdateMeter(){
      if(closed||waiting!=null||page!=Page.Current||!Visible||selected==null||examples){meter.Stop();return;}
      UpdateStatus();
      if(selected.Source!=""&&!selected.Paused)meter.Start();else meter.Stop();
    }
    void UpdateStatus(){
      if(selected!=null)Label("Status").Text=hub.Status(selected);
    }
  }
}
