using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace EeveeIme {
  internal partial class PanelApp {
    // Changing tabs never cancels generation or releases a private run receipt.
    sealed partial class DesktopCommandView:Border {
      sealed class Version {
        internal TerminalOption Option;
        internal DesktopRunStatus Result;
        // Retain attribution, never the credentials or the profile object.
        internal string Title,Service,Model,Session;
        public override string ToString()=>Title;
      }
      readonly PanelApp owner;
      readonly TextBlock provider,mode,notice,caption,hint;
      readonly TextBox input,body;
      enum Engine { Auto,Free,PowerShell }
      readonly StackPanel engine;
      readonly Action configureEditor;
      readonly TextBlock legacyLabel,engineTitle;
      // A tab's preference and the engine that owns the current turn are
      // distinct. Keep the latter through queueing, clarifications and repairs.
      Engine preference,resolved;
      Engine Mode {
        get=>preference;
        set{
          if(value==preference||Busy||Current!=null||question!=null)return;
          preference=value;
          resolved=Engine.Auto;
          configureEditor();
          Render();
        }
      }
      Engine ActiveEngine=>LocalSource?Engine.Free:Mode==Engine.Auto?resolved:Mode;
      bool Free=>ActiveEngine==Engine.Free;
      static string EngineTitle(Engine type)=>type==Engine.Auto?"自动选择":type==Engine.Free?"自由编程":"PowerShell";
      // A legacy format belongs to the pasted document, never to the tab.
      // A malformed model reply must not change the format of a repair.
      bool LegacySource=>SceneProgram.IsLegacy(input.Text);
      static int EditorLimit(Engine type)=>type==Engine.PowerShell?DesktopCommands.PromptLimit:SceneProgram.FreeLimit;
      bool LocalSource=>Mode!=Engine.PowerShell&&ScriptPanel.Marked(input.Text)||SceneGeneration.LooksLikeScene(input.Text);
      readonly ComboBox choices;
      readonly ListBox versions;
      readonly Button generate,cancel,reset,run,stop,fix,feedback,debug,output,inspect,star,locate,model,more,editMore,repairMore,export;
      readonly Popup extra;
      readonly StackPanel review,examples;
      readonly CancellationTokenSource lifetime=new CancellationTokenSource();
      CancellationTokenSource operation;
      string prompt,question,tabTitle;
      bool running,stopRequested,quitting,showOutput,showScript,closeAfterStop,repairing,cancelRequested;
      int queuePosition;
      string requestError,requestSource,requestService;
      Version Current=>choices.SelectedItem as Version;
      internal bool Busy=>operation!=null||running;
      internal bool Generating=>operation!=null;
      internal bool Waiting=>Generating&&queuePosition>0;
      internal bool Choosing=>choices.IsDropDownOpen||extra.IsOpen;
      internal bool Empty=>!Busy&&Current==null&&prompt==null&&input.Text.Length==0;
      internal string RunningTask=>running?Current?.Result?.TaskId:null;
      Version OutputVersion(string id)=>string.IsNullOrEmpty(id)?null:Busy?
        (Current?.Result?.TaskId==id?Current:null):choices.Items.Cast<Version>().FirstOrDefault(v=>v.Result?.TaskId==id);
      internal bool HasOutput(string id)=>OutputVersion(id)!=null;
      internal void ShowOutput(string id){
        var version=OutputVersion(id);
        if(version==null)return;
        choices.SelectedItem=version;
        showOutput=true;showScript=false;Render();
      }
#if CHECK
      internal Func<TerminalOption,bool> TestConfirm;
      internal Func<string,bool> TestReview;
      internal Func<string,bool> TestClose;
#endif
      static TextBlock Label(string text,Brush color,double size=13)=>new TextBlock{
        Text=text,FontSize=size,Foreground=color,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap
      };
      static TextBox Box(string label,bool code=false){
        var text=new TextBox{FontSize=code?14:15,TextWrapping=TextWrapping.Wrap,Padding=new Thickness(10,8,10,8),
          VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Background=SkinUI.Card,Foreground=SkinUI.Ink,
          BorderBrush=SkinUI.Border,CaretBrush=SkinUI.Accent,IsReadOnly=code,AcceptsReturn=true,
          Style=Application.Current.MainWindow?.TryFindResource("field") as Style,VerticalContentAlignment=VerticalAlignment.Top,
          FontFamily=new FontFamily(code?"Consolas, Microsoft YaHei UI":"Microsoft YaHei UI")};
        AutomationProperties.SetName(text,label);
        if(code)InputMethod.SetIsInputMethodEnabled(text,false);
        else{InputMethod.SetIsInputMethodEnabled(text,true);InternalIme.Allow(text);}
        return text;
      }
      static Button ActionButton(Panel panel,string text,Action action,bool primary=false){
        var b=new Button{Content=text,Padding=new Thickness(12,7,12,7),Margin=new Thickness(0,3,7,3),
          Cursor=Cursors.Hand,Style=Application.Current.MainWindow?.TryFindResource(primary?(object)"primary":typeof(Button)) as Style};
        if(!primary)b.Background=SkinUI.Soft;
        b.Click+=(s,e)=>action();
        panel.Children.Add(b);
        return b;
      }
      static void Visible(UIElement control,bool show)=>control.Visibility=show?Visibility.Visible:Visibility.Collapsed;
      internal DesktopCommandView(PanelApp panel){
        owner=panel;
        SetResourceReference(BackgroundProperty,"HubCanvas");
        var root=new StackPanel{Margin=new Thickness(0,0,0,5)};
        Child=new ScrollViewer{Content=root,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
          HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false};
        var composer=new StackPanel();
        var field=new Border{Background=SkinUI.Card,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(13),
          Padding=new Thickness(5,4,1,5),Child=composer};
        field.SetResourceReference(BorderBrushProperty,"HubRule");
        root.Children.Add(field);
        input=Box("桌面任务需求");
        input.BorderThickness=new Thickness(0);
        input.MinHeight=58;input.MaxHeight=106;
        // MaxLength truncates pasted text silently. Never accept a prefix as
        // the complete scene, including when pasted into a PowerShell tab.
        DataObject.AddPastingHandler(input,(s,e)=>{
          if(input.IsReadOnly||!(e.DataObject.GetData(DataFormats.UnicodeText) is string clipboard))return;
          bool local=SceneGeneration.LooksLikeScene(clipboard);
          bool replace=local&&input.SelectionLength==input.Text.Length&&engine.IsEnabled;
          var target=replace&&Mode==Engine.PowerShell?Engine.Free:Mode;
          int limit=replace&&SceneProgram.IsLegacy(clipboard)?SceneProgram.Limit:EditorLimit(target);
          if(clipboard.Length>limit-input.Text.Length+input.SelectionLength){
            e.CancelCommand();Status("粘贴内容超过 "+limit+" 字符上限，未截取或发送。",true);
            return;
          }
          if(target!=Mode)Mode=target;
        });
        input.Margin=new Thickness(0,0,6,0);
        var editor=new Grid();
        editor.Children.Add(input);
        var placeholder=Label("输入想在电脑上完成的任务",SkinUI.Muted,14);
        placeholder.Margin=new Thickness(12,10,18,0);placeholder.VerticalAlignment=VerticalAlignment.Top;
        placeholder.IsHitTestVisible=false;placeholder.Opacity=.78;
        editor.Children.Add(placeholder);
        input.TextChanged+=(s,e)=>Visible(placeholder,input.Text.Length==0);
        composer.Children.Add(editor);
        input.PreviewKeyDown+=(s,e)=>{
          if(input.IsReadOnly||e.Key==Key.ImeProcessed||e.Key==Key.DeadCharProcessed)return;
          if(e.Key==Key.Return&&Keyboard.Modifiers==ModifierKeys.None||
             Shortcuts.Match("Generate",e)&&(Shortcuts.Code("Generate")!=0x4be||!LocalSource)&&
             input.SelectionLength==0&&input.CaretIndex==input.Text.Length){
            e.Handled=true;if(!Busy&&!e.IsRepeat)Generate();
          }
        };
        input.PreviewTextInput+=(s,e)=>{
          if(Shortcuts.Code("Generate")==0x4be&&(e.Text==">"||e.Text=="》")&&!input.IsReadOnly&&!LocalSource&&
             input.SelectionLength==0&&input.CaretIndex==input.Text.Length&&input.Text.Trim().Length>0){
            e.Handled=true;Generate();
          }
        };
        var bar=new DockPanel();
        composer.Children.Add(bar);
        var set=new StackPanel{Orientation=Orientation.Horizontal};
        DockPanel.SetDock(set,Dock.Right);bar.Children.Add(set);
        legacyLabel=Label("旧版脚本",SkinUI.Muted,13);
        legacyLabel.Margin=new Thickness(6,0,12,0);
        legacyLabel.VerticalAlignment=VerticalAlignment.Center;
        legacyLabel.ToolTip="已识别 EeveeScene/1，可继续运行、调节和导出。";
        set.Children.Add(legacyLabel);
        editMore=MoreButton(set);
        cancel=ActionButton(set,"取消生成",CancelRequest);
        generate=ActionButton(set,"生成方案",Generate,true);
        model=ActionButton(bar,"",owner.OpenSettings);
        model.Background=Brushes.Transparent;
        model.HorizontalAlignment=HorizontalAlignment.Left;
        model.MaxWidth=335;
        model.Padding=new Thickness(9,5,9,5);
        var badge=new DockPanel();
        var arrowDown=Label("  ▾",SkinUI.Accent,13);
        DockPanel.SetDock(arrowDown,Dock.Right);badge.Children.Add(arrowDown);
        mode=Label("",SkinUI.Accent,13);
        mode.FontWeight=FontWeights.SemiBold;
        mode.MaxWidth=128;
        mode.Margin=new Thickness(0,0,9,0);
        provider=Label("",SkinUI.Muted,12);
        foreach(var text in new[]{mode,provider}){
          text.TextTrimming=TextTrimming.CharacterEllipsis;text.TextWrapping=TextWrapping.NoWrap;
          badge.Children.Add(text);
        }
        model.Content=badge;
        hint=Label("",SkinUI.Muted,12);
        hint.Margin=new Thickness(3,7,6,0);
        root.Children.Add(hint);
        notice=Label("",SkinUI.Muted);
        notice.Margin=new Thickness(3,8,5,1);
        root.Children.Add(notice);
        examples=new StackPanel{Margin=new Thickness(0,20,0,0)};
        root.Children.Add(examples);
        var guide=Label("试试这些指令",SkinUI.Ink,14);
        guide.FontWeight=FontWeights.SemiBold;
        void AddExample(string sample){
          var example=ActionButton(examples,sample,()=>{
            if(Busy||input.Text.Length!=0)return;
            input.Text=sample;input.CaretIndex=input.Text.Length;input.Focus();
          });
          example.Margin=new Thickness(0,9,0,0);
          example.Padding=new Thickness(12,10,12,10);
          example.HorizontalContentAlignment=HorizontalAlignment.Stretch;
          example.Background=SkinUI.Soft;
          var line=new DockPanel();
          var arrow=Label("↗",SkinUI.Accent,16);
          DockPanel.SetDock(arrow,Dock.Right);
          line.Children.Add(arrow);
          line.Children.Add(Label(sample,SkinUI.Ink,14));
          example.Content=line;
          AutomationProperties.SetName(example,sample);
          example.ToolTip="仅填入指令，按 Enter 生成";
        }
        void Examples(){
          examples.Children.Clear();
          guide.Text=Mode==Engine.Free?"试试自由编程":"试试这些指令";
          examples.Children.Add(guide);
          if(Mode==Engine.Auto){
            AddExample("让一群萤火虫跟随鼠标，能调节数量、颜色和跟随速度");
            AddExample("查看这台电脑的磁盘可用空间");
            AddExample("做一个 Windows 和 Mac 都能用的 10 秒倒计时");
            return;
          }
          if(Mode==Engine.Free){
            AddExample("让一群萤火虫跟随鼠标，能调节数量、颜色和跟随速度");
            AddExample("做一个旋转的三维星球，星星连成线，转速可以调节");
            AddExample("让伊布绕着桌面上的时钟奔跑，可以切换形态");
            return;
          }
          AddExample("在屏幕中央显示 10 秒倒计时");
          AddExample("让桌面飘雪，可以调节雪花的速度和密度");
          AddExample("查看这台电脑的磁盘可用空间");
        }
        configureEditor=()=>{
          input.MaxLength=EditorLimit(Mode);
          placeholder.Text=Mode==Engine.Free?"描述想做的桌面效果，或粘贴完整跨平台脚本":"输入想在电脑上完成的任务";
          requestError=null;
          Examples();
        };
        configureEditor();
        input.TextChanged+=(s,e)=>{
          ShowExamples();
          Visible(editMore,Current==null);
          Visible(reset,!Busy&&!Empty);
          var draft=input.Text.Trim();
          tabTitle=LocalSource?"本地跨平台脚本":TerminalRequestPrivacy.IsSensitive(draft)?"私密草稿":draft;
          if(!Busy&&Current==null&&question==null){
            resolved=Engine.Auto;
            generate.Content=LocalSource?"检查脚本":"生成方案";
            Provider();
          }
          if(!Busy&&requestError!=null&&Current==null){requestError=null;Status("修改完成后可重新生成。");}
          owner.desktopTabs?.Refresh();
        };
        review=new StackPanel{Margin=new Thickness(0,10,0,0)};
        root.Children.Add(review);
        var tools=new DockPanel{Margin=new Thickness(2,0,0,4)};
        review.Children.Add(tools);
        var tabs=new WrapPanel();DockPanel.SetDock(tabs,Dock.Right);tools.Children.Add(tabs);
        inspect=ActionButton(tabs,"查看脚本",()=>{showOutput=false;showScript=!showScript;Render();});
        output=ActionButton(tabs,"运行输出",()=>{showScript=false;showOutput=!showOutput;Render();});
        foreach(var b in new[]{inspect,output}){
          b.Background=Brushes.Transparent;b.Foreground=SkinUI.Accent;b.FontSize=13;
          b.Padding=new Thickness(8,5,8,5);
        }
        caption=Label("",SkinUI.Ink,14);
        caption.FontWeight=FontWeights.SemiBold;
        tools.Children.Add(caption);
        choices=new ComboBox{MinHeight=38,MaxDropDownHeight=250};
        AutomationProperties.SetName(choices,"切换脚本方案或版本");
        review.Children.Add(choices);
        versions=new ListBox{ItemsSource=choices.Items,IsSynchronizedWithCurrentItem=false,FontSize=14,
          ItemContainerStyle=owner.Window.TryFindResource("listRow") as Style};
        AutomationProperties.SetName(versions,"脚本方案");
        versions.SelectionChanged+=(s,e)=>{
          if(!Busy&&versions.SelectedIndex>=0)choices.SelectedIndex=versions.SelectedIndex;
        };
        review.Children.Add(versions);
        body=Box("脚本和本机运行结果",true);
        body.Margin=new Thickness(0,7,0,0);
        review.Children.Add(body);
        var rule=new Border{Height=1,Margin=new Thickness(0,14,0,10)};
        rule.SetResourceReference(BackgroundProperty,"HubRule");
        review.Children.Add(rule);
        var actions=new DockPanel();
        review.Children.Add(actions);
        var primary=new WrapPanel();
        DockPanel.SetDock(primary,Dock.Right);actions.Children.Add(primary);
        locate=ActionButton(primary,"定位到当前任务",()=>owner.deskView.ShowCurrent(RunningTask));
        run=ActionButton(primary,"核对并运行",Launch,true);
        stop=ActionButton(primary,"停止任务",RequestStop,true);
        fix=ActionButton(primary,"AI 修复",()=>Repair(false),true);
        star=ActionButton(actions,"收藏",Favorite);
        star.Background=Brushes.Transparent;
        feedback=ActionButton(actions,"效果不对",()=>Repair(true));
        feedback.Background=Brushes.Transparent;
        more=MoreButton(actions);
        more.HorizontalAlignment=HorizontalAlignment.Left;
        extra=CreateMenu(out var menu);
        engine=new StackPanel{Name="DesktopEngine"};
        AutomationProperties.SetName(engine,"本页模式");
        menu.Children.Add(engine);
        engineTitle=Label("本页模式",SkinUI.Muted,12);
        engineTitle.Margin=new Thickness(12,6,12,3);
        engine.Children.Add(engineTitle);
        foreach(Engine choice in Enum.GetValues(typeof(Engine))){
          var button=MenuAction(engine,EngineTitle(choice),()=>ChooseEngine(choice));
          button.Tag=choice;
          button.HorizontalContentAlignment=HorizontalAlignment.Stretch;
          AutomationProperties.SetName(button,EngineTitle(choice));
          button.ToolTip=choice==Engine.Auto?"根据本次需求在本机判断，不额外请求模型。":
            choice==Engine.Free?"绘制桌面特效，可导出 Windows 和 Mac 应用。":"使用 Windows PowerShell 5.1 处理本机系统任务。";
        }
        engine.Children.Add(new Border{Height=1,Margin=new Thickness(8,5,8,5),Background=SkinUI.Border});
        repairMore=MenuAction(menu,"AI 修复",()=>Repair(false));
        export=MenuAction(menu,"导出…",()=>{
          var option=Current?.Option;
          if(!Busy&&DesktopCommands.CanRun(option,owner.CommandLimit))
            TaskExportDialog.Show(owner.Window,option.Record.Copy());
        });
        export.ToolTip="导出所选方案的脚本，不包含运行输出";
        debug=MenuAction(menu,"在 PowerShell 中打开",DebugShell);
        MenuAction(menu,"独立聊天",owner.NewDiscussion);
        reset=MenuAction(menu,"清空本页",()=>{if(!Busy&&ConfirmDiscard("清空本页的指令、方案和运行输出？"))Clear();});
        MenuAction(menu,"关闭标签",RequestClose);
        choices.SelectionChanged+=(s,e)=>{
          if(!Busy)requestError=null;
          showScript=false;
          showOutput=Current?.Result!=null;
          Render();
        };
        IsVisibleChanged+=(s,e)=>{if(IsVisible&&!quitting){Provider();RefreshLayoutMode();}else extra.IsOpen=false;};
        Clear();
      }
      Button MoreButton(Panel parent){
        var button=ActionButton(parent,"•••",()=>ToggleMenu(Current==null?editMore:more));
        button.ToolTip="更多操作";
        AutomationProperties.SetName(button,"更多操作");
        button.Background=Brushes.Transparent;
        button.Padding=new Thickness(10,7,10,7);
        return button;
      }
      Popup CreateMenu(out StackPanel items){
        items=new StackPanel{MinWidth=185};
        var popup=new Popup{StaysOpen=false,AllowsTransparency=true,Placement=PlacementMode.Bottom,
          Child=new Border{Background=SkinUI.Card,BorderBrush=SkinUI.Border,BorderThickness=new Thickness(1),
            CornerRadius=new CornerRadius(10),Padding=new Thickness(5),Child=items}};
        popup.PreviewKeyDown+=(s,e)=>{
          if(e.Key!=Key.Escape)return;
          e.Handled=true;popup.IsOpen=false;
          popup.PlacementTarget?.Focus();
        };
        return popup;
      }
      Button MenuAction(Panel menu,string text,Action action){
        var b=ActionButton(menu,text,()=>{
          extra.IsOpen=false;
          if(!quitting&&owner.desktopCommand==this)action();
        });
        b.Margin=new Thickness(0,1,0,1);
        b.Background=Brushes.Transparent;b.Foreground=SkinUI.Ink;
        b.HorizontalContentAlignment=HorizontalAlignment.Left;
        return b;
      }
      void ChooseEngine(Engine choice){
        if(Busy||question!=null||LocalSource)return;
        if(Current==null){
          Mode=choice;
          input.Focus();
        }else if(choice!=Mode){
          // A result owns its engine, versions and run receipts. Copy only
          // the reviewed request into a fresh draft, without submitting it.
          var original=input.Text;
          owner.NewDesktopCommand();
          var next=owner.desktopCommand;
          if(next==null||next==this||!next.Empty)return;
          next.Mode=choice;
          next.input.Text=original;
          next.Reveal();
        }
      }
      void ToggleMenu(Button button){
        if(quitting)return;
        engineTitle.Text=Current==null?"本页模式":"切换模式会新建标签";
        Visible(engine,engine.IsEnabled&&!LocalSource);
        foreach(var option in engine.Children.OfType<Button>()){
          var choice=(Engine)option.Tag;
          bool chosen=choice==Mode;
          option.Background=chosen?SkinUI.Selected:Brushes.Transparent;
          option.Foreground=chosen?SkinUI.Accent:SkinUI.Ink;
          var line=new DockPanel();
          var mark=Label(chosen?"✓":"",SkinUI.Accent);
          DockPanel.SetDock(mark,Dock.Right);
          line.Children.Add(mark);
          line.Children.Add(Label(EngineTitle(choice),chosen?SkinUI.Accent:SkinUI.Ink));
          option.Content=line;
          AutomationProperties.SetItemStatus(option,chosen?"已选择":"");
        }
        extra.PlacementTarget=button;
        extra.IsOpen=!extra.IsOpen;
        if(extra.IsOpen)extra.Child.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
      }
      // The two presenters share the same versions and selection. A focus
      // change must not rebuild the draft, restart generation or clear errors.
      internal void RefreshLayoutMode(){
        extra.IsOpen=false;
        PresentVersions();
      }
      void PresentVersions(){
        bool list=!owner.CommandFocus&&choices.Items.Count<=3;
        if(list)choices.IsDropDownOpen=false;
        Visible(versions,list);Visible(choices,!list);
        versions.SelectedIndex=choices.SelectedIndex;
      }
      void ShowExamples()=>Visible(examples,!Busy&&question==null&&Current==null&&input.Text.Length==0);
      internal void ShowLimit()=>Status("已打开 "+EffectLibrary.Keep+" 个标签，请先关闭不用的标签。",true);
      internal (string Caption,string Status,Brush Ink) TabInfo(){
        var title=question!=null?prompt:tabTitle;
        if(string.IsNullOrEmpty(title))title="新指令";
        if(title.Length>56)title=title.Substring(0,char.IsHighSurrogate(title[54])?54:55)+"…";
        title=title.Replace('\r',' ').Replace('\n',' ').Replace('\t',' ');
        if(running)return (title,stopRequested?"正在停止":"运行中",SkinUI.Success);
        if(Generating){
          if(cancelRequested)return (title,"取消中",SkinUI.Muted);
          if(Waiting)return (title,"排队第 "+queuePosition+" 位",SkinUI.Accent);
          return (title,repairing?"修复中":"生成中",SkinUI.Accent);
        }
        if(requestError!=null)return (title,requestError,requestError=="已取消"?SkinUI.Muted:SkinUI.Danger);
        if(question!=null)return (title,"待补充",SkinUI.Accent);
        if(Current==null)return (title,Empty?"待输入":"草稿",SkinUI.Muted);
        if(!Current.Option.Ready)return (title,"未通过检查",SkinUI.Danger);
        if(DesktopCommands.Issue(Current.Result))return (title,"运行异常",SkinUI.Danger);
        if(Current.Result?.Stopped==true)return (title,"已停止",SkinUI.Muted);
        return (title,Current.Result==null?"待确认":"已完成",SkinUI.Success);
      }
      bool ConfirmDiscard(string message){
#if CHECK
        if(TestClose!=null)return TestClose(message);
#endif
        return MessageBox.Show(owner.Window,message,"桌面 AI 指令",MessageBoxButton.OKCancel,
          MessageBoxImage.Question,MessageBoxResult.Cancel)==MessageBoxResult.OK;
      }
      internal void RequestClose(){
        if(quitting||closeAfterStop)return;
        if(!Empty){
          var active=operation;
          var run=running;
          string action=run?"停止这个标签正在运行的任务并关闭标签？":Waiting?"取消排队并关闭这个标签？":
            active!=null?"取消本次请求并关闭标签？":"关闭这个标签？";
          if(!ConfirmDiscard(action+"\n\n"+TabInfo().Caption+"\n本页未收藏的草稿、方案和运行输出将不再保留。其他标签不受影响。")||quitting)return;
          // The modal confirmation pumps messages. Re-check ownership before
          // cancelling work or discarding a result that just arrived.
          if(active!=operation||run!=running){Status("任务状态已变化，请核对后再关闭。");return;}
          if(run){closeAfterStop=true;RequestStop();return;}
        }
        owner.RemoveDesktopCard(this);
      }
      void CancelRequest(){
        if(operation==null||cancelRequested)return;
        cancelRequested=true;cancel.IsEnabled=false;
        Status(Waiting?"正在取消排队…":"正在取消请求…");
        owner.desktopTabs.Refresh();
        operation.Cancel();
      }
      void Provider(){
        var writer=owner.profile;
        var version=Current;
        mode.Text=requestService??version?.Service??writer.Name();
        var source=requestSource??version?.Model??DesktopCommands.Source(writer);
        provider.Text=source==mode.Text?"":source;
        string affiliation=Generating?"本次使用 ":version==null?"当前模型 ":version.Session==null?"":"本版由以下模型生成 · ";
        model.ToolTip=affiliation+mode.Text+(provider.Text.Length==0?"":" · "+provider.Text)+
          (LegacySource?"\nEEVEE 旧版脚本 · EeveeScene/1":Free?"\nEEVEE 自由编程 · JavaScript":
            ActiveEngine==Engine.PowerShell?"\nWindows PowerShell 5.1":"\n自动选择模式")+" · 点击管理模型";
        AutomationProperties.SetName(model,model.ToolTip.ToString());
        UpdateHint();
      }
      void UpdateHint(){
        var writer=owner.profile;
        bool legacy=LegacySource;
        Visible(legacyLabel,legacy);
        hint.Text=Busy?"":LocalSource&&Current==null?"Enter 本机检查 · 不发送给模型 · 不自动运行":
          Current!=null&&Current.Session!=null&&(Current.Session!=writer.Session||
          Current.Service!=writer.Name()||Current.Model!=DesktopCommands.Source(writer))?
          "重新生成和修复将使用 "+writer.Name()+" · "+DesktopCommands.Source(writer):
          ActiveEngine==Engine.Auto?"自动选择模式 · Enter 生成 · Shift + Enter 换行 · 「•••」手动切换":
          Free?(Current==null?"自由编程 · Enter 生成 · 可导出 Windows 和 Mac 应用":
            (legacy?"旧版脚本":"自由编程")+" · 在「••• → 导出」中选择 Windows 或 macOS"):
          Current==null?"PowerShell · Enter 或 "+Shortcuts.Label("Generate")+" 生成 · Shift + Enter 换行 · 不附截图":"PowerShell · Windows";
        Visible(hint,hint.Text.Length>0);
      }
      internal void Reveal(){
        Provider();
        if(!Busy){
          if(Current!=null){
            if(versions.IsVisible)versions.Focus();else choices.Focus();
          }
          else{input.Focus();input.CaretIndex=input.Text.Length;}
        }
      }
      internal void Shutdown(){
        quitting=true;
        extra.IsOpen=false;
        operation?.Cancel();
        lifetime.Cancel();
        if(Parent is ContentControl host)host.Content=null;
        lifetime.Dispose();
      }
      void Clear(){
        if(Busy)return;
        prompt=question=requestError=null;resolved=Engine.Auto;
        choices.Items.Clear();input.Text="";body.Clear();showOutput=showScript=false;
        Render();input.Focus();
      }
      void Status(string message,bool error=false){
        notice.Text=message;
        notice.Foreground=error?SkinUI.Danger:SkinUI.Muted;
        Visible(notice,!string.IsNullOrEmpty(message));
      }
      void Notify(string title,bool error=false){
        if(!quitting&&(!IsVisible||owner.Window.WindowState==WindowState.Minimized||!owner.Window.IsActive))
          owner.NotifyDesktop(this,"EEVEE · "+title,"点击返回桌面 AI 指令，查看本次任务。",error);
      }
      void Render(){
        Provider();
        ShowExamples();
        owner.desktopTabs?.Refresh();
        var v=Current;var item=v?.Option;var result=v?.Result;
        bool valid=DesktopCommands.CanRun(item,owner.CommandLimit);
        bool issue=DesktopCommands.Issue(result);
        engine.IsEnabled=!Busy&&question==null;
        generate.Content=LocalSource?(item==null?"检查脚本":"重新检查"):
          question!=null?"补充并生成":item==null?"生成方案":"重新生成";
        generate.Style=owner.Window.TryFindResource(item==null?(object)"primary":typeof(Button)) as Style;
        input.IsReadOnly=Busy||item!=null;
        Visible(generate,!Busy);Visible(cancel,operation!=null);
        cancel.Content=Waiting?"取消排队":repairing?"取消修复":"取消生成";
        cancel.IsEnabled=!cancelRequested;
        Visible(reset,!Busy&&!Empty);
        Visible(editMore,item==null);
        Visible(debug,!Busy&&valid&&item.Host==DesktopCommands.Host);Visible(export,!Busy&&valid);Visible(repairMore,!Busy&&valid&&!issue);
        Visible(review,item!=null);
        choices.IsEnabled=versions.IsEnabled=!Busy;
        if(extra.IsOpen&&extra.PlacementTarget?.IsVisible!=true)extra.IsOpen=false;
        PresentVersions();
        if(item==null){
          Status(question);
          return;
        }
        Visible(run,!Busy&&valid);
        bool needsFix=issue||!valid;
        run.Style=owner.Window.TryFindResource(needsFix?(object)typeof(Button):"primary") as Style;
        fix.Style=owner.Window.TryFindResource(needsFix?(object)"primary":typeof(Button)) as Style;
        if(needsFix){run.Background=SkinUI.Soft;fix.ClearValue(BackgroundProperty);}
        else{fix.Background=SkinUI.Soft;run.ClearValue(BackgroundProperty);}
        run.Content=result==null?"核对并运行":"再次运行…";
        Visible(stop,running);stop.IsEnabled=!stopRequested;
        Visible(locate,running&&result!=null);
        locate.Content=RunningTask==null?"查看当前任务":"定位到当前任务";
        body.Height=result==null?145:106;
        Visible(fix,!Busy&&needsFix);Visible(feedback,!Busy&&result!=null);Visible(star,!Busy&&valid);
        Visible(output,!Generating&&result!=null);Visible(inspect,!Generating);
        inspect.Content=showScript?"收起脚本":"查看脚本";
        output.Content=showOutput?"收起输出":issue?"查看报错":"运行输出";
        Visible(body,showScript||showOutput&&result!=null);
        if(showOutput&&result!=null){
          caption.Text=issue?"错误详情 · 仅本机":"运行输出 · 仅本机";
          var error=result.Stderr?.Trim();
          var content=(string.IsNullOrEmpty(error)?"":error+"\n\n")+(result.Output??"");
          if(!string.IsNullOrEmpty(result.Error))content=result.Error+"\n"+content;
          body.Text=string.IsNullOrWhiteSpace(content)?(running?"等待脚本输出…":"没有文字输出。若效果不符合预期，可点「效果不对」。"):content.Trim();
        }else if(showScript){
          caption.Text="完整脚本 · "+item.Text.Length.ToString("N0")+" 字符";
          body.Text=item.Text;
        }else{
          caption.Text=choices.Items.Count==1?"脚本方案":"选择方案  ·  "+choices.Items.Count+" 项";
          body.Clear();
        }
        body.ScrollToHome();
        if(result!=null){
          Status(DesktopCommands.Summary(result),issue);
          if(!issue&&!result.Stopped&&result.ExitCode==0)notice.Foreground=SkinUI.Success;
        }
        else if(!valid)Status(item.Error??"内容或长度上限已变化，请重新生成。",true);
        else Status("");
      }
      // Queue the complete request, including local validation and any review.
      // No provider contact or request timeout while waiting for admission.
      async Task<T> Schedule<T>(ModelProfile writer,int limit,bool repair,Func<CancellationToken,Task<T>> send){
        requestError=null;
        if(!writer.Configured)throw new InvalidOperationException("请先在「AI 能力」配置当前模型。");
        bool free=Free;
        bool teams=!free&&owner.terminalTeams&&writer.ContextEnabled;
        repairing=repair;
        requestSource=DesktopCommands.Source(writer);
        requestService=writer.Name();
        var active=operation=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var ct=active.Token;
        void Guard(){
          ct.ThrowIfCancellationRequested();
          if(owner.closing||writer!=owner.profile||limit!=owner.CommandLimit||!writer.Configured||
            !free&&!repair&&teams!=(owner.terminalTeams&&writer.ContextEnabled))
            throw new InvalidOperationException("模型或指令设置已更改，请核对后重新提交。");
        }
        void Position(int position){
          if(quitting||operation!=active||ct.IsCancellationRequested)return;
          queuePosition=position;
          cancel.Content="取消排队";
          Status("排队第 "+position+" 位 · 有空位后将自动"+(repair?"修复":"生成")+"，不会自动运行脚本。");
          owner.desktopTabs.Refresh();
        }
        Render();
        using(await owner.desktopQueue.EnterAsync(ct,Position)){
          Guard();
          queuePosition=0;
          if(!repair||free)active.CancelAfter(teams?ModelFailure.TerminalCapMs:5*60*1000);
          cancel.Content=repair?"取消修复":"取消生成";
          owner.desktopTabs.Refresh();
          Status(repair?"正在修复并检查脚本，原版本会保留。":EngineTitle(ActiveEngine)+" · 正在生成并检查方案，可以切换窗口。");
          var result=await send(ct);
          Guard();
          return result;
        }
      }
      async void Generate(){
        if(Busy||quitting)return;
        try{
          if(LocalSource){
            string code=input.Text.Trim();
            var local=SceneGeneration.Inspect(code,"本地跨平台脚本",owner.CommandLimit,SceneProgram.IsFree(code));
            if(!local.Ready)throw new InvalidOperationException(local.Error);
            if(Mode==Engine.PowerShell)Mode=Engine.Free;
            prompt="粘贴的跨平台脚本";question=requestError=null;
            choices.Items.Clear();Add(local,null);choices.SelectedIndex=0;
            showScript=true;Render();return;
          }
          string text=DesktopCommands.Request(input.Text);
          if(question!=null&&TerminalVisual.CountsDown(prompt)&&System.Text.RegularExpressions.Regex.IsMatch(text,@"^\d{1,6}$"))
            text+=" 秒";
          bool followUp=question!=null;
          prompt=DesktopCommands.Request(!followUp?text:prompt+"\n补充："+text);
          input.Text=prompt;
          question=null;
          if(Mode==Engine.Auto&&Current==null){
            var route=DesktopRouting.Resolve(prompt);
            if(route==DesktopRouting.Route.Unsupported)
              throw new InvalidOperationException("跨平台绘图暂不支持这项系统操作。仅需 Windows 版时，请在「•••」中选择 PowerShell。未发送请求。");
            if(!followUp)resolved=route==DesktopRouting.Route.PowerShell?Engine.PowerShell:Engine.Free;
            if(!followUp&&Free&&(question=TerminalVisual.From(prompt)?.Missing)!=null){
              input.Clear();Render();input.Focus();
              return;
            }
          }
          var writer=owner.profile;
          int limit=owner.CommandLimit;
          var sceneRequest=Free?SceneRequest(writer):null;
          var reply=await Schedule(writer,limit,false,async ct=>{
            if(sceneRequest!=null)
              return (Items:await SceneGeneration.Generate(sceneRequest,prompt,limit,ct),Question:(string)null);
            void Update(string message)=>Dispatcher.BeginInvoke(new Action(()=>{
              if(!quitting&&operation?.Token==ct&&!ct.IsCancellationRequested)Status(message);
            }));
            return await owner.GenerateDesktop(prompt,ct,Update);
          });
          choices.Items.Clear();
          question=reply.Question;
          if(question!=null){
            input.Clear();
            Notify("需要补充信息");
          }else{
            foreach(var item in reply.Items)Add(item,writer);
            choices.SelectedIndex=0;
            Notify(Current.Option.Ready?"方案已就绪":"脚本未通过检查",!Current.Option.Ready);
          }
          EndRequest();
          if(question!=null&&IsVisible&&owner.Window.IsActive)input.Focus();
        }catch(Exception ex){FailedRequest(ex);}
      }
      IndependentTextRequest SceneRequest(ModelProfile writer)=>
        new IndependentTextRequest(owner.service,()=>owner.closing?null:owner.profile,writer);
      void Add(TerminalOption item,ModelProfile writer,bool repaired=false){
        string source=writer==null?"本地脚本":DesktopCommands.Source(writer);
        choices.Items.Add(new Version{Option=item,Service=writer?.Name()??"未使用 AI",Model=source,Session=writer?.Session,
          Title=(choices.Items.Count+1)+"   "+(repaired?"修复版 · ":"")+item.Name+(item.Ready?"":"   ·   未通过检查")});
      }
      void EndRequest(){
        operation?.Dispose();operation=null;
        repairing=cancelRequested=false;
        queuePosition=0;
        requestService=requestSource=null;
        if(!quitting)Render();
      }
      void FailedRequest(Exception ex){
        bool cancelled=cancelRequested;
        bool waiting=Waiting;
        requestError=cancelled?"已取消":repairing?"修复失败":"生成失败";
        EndRequest();
        if(quitting)return;
        if(cancelled){
          Status(waiting?"已取消排队，未发送请求。":"已取消本次请求，未运行脚本。");
          return;
        }
        Status(ex is OperationCanceledException?"请求超时或服务已中断，未运行脚本。":
          ex is InvalidOperationException?BrokerFailure.Notice(ex.Message):BrokerFailure.Describe(BrokerFailure.Stage.Generate,ex),true);
        Notify(requestError,true);
      }
      void Favorite(){
        if(Busy||!DesktopCommands.CanRun(Current?.Option,owner.CommandLimit))return;
        var error=owner.effects.UsePreview(Current.Option.Record,false);
        Status(error??"已加入指令中心的收藏。",error!=null);
      }
      void DebugShell(){
        var v=Current;
        if(Busy||v?.Option.Host!=DesktopCommands.Host||!DesktopCommands.CanRun(v.Option,owner.CommandLimit))return;
        if(MessageBox.Show(owner.Window,"将覆盖剪贴板并打开 PowerShell。请自行粘贴、核对后再执行。","复制脚本并打开 PowerShell？",
           MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
        try{
          Clipboard.SetText(v.Option.Text);
          using(var shell=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"),"-NoProfile"){
            WorkingDirectory=EffectRecord.DefaultDirectory,UseShellExecute=true
          })){}
          Status("已复制脚本并打开 PowerShell，未自动执行。");
        }catch(Exception ex){Status(BrokerFailure.Describe(BrokerFailure.Stage.Preview,ex),true);}
      }
    }
  }
}
