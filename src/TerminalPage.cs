using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace EeveeIme {
  internal partial class PanelApp {
    TerminalDesk terminalDesk;
    TerminalCenterView deskView;
    EmbeddedDiscussions terminalTalk;
    string terminalOrigin="HomePage";
    void OpenCommandHub(){
      // Resume a draft or discussion. A first visit with nothing running
      // goes straight to the editor. Ctrl+Alt+T still opens the task list.
      if(terminalTalk?.Active==true||deskView!=null&&!deskView.Composing||deskView==null&&effects.RunningCount>0)
        GoHub("TerminalPage");
      else OpenDesktopCommand();
    }
    void ToggleCommandFocus(){
      if(currentPage!="TerminalPage"||closing)return;
      CommandFocus=!CommandFocus;
      Show("HubSidebar",!CommandFocus);
      TerminalTitle();
      desktopCommand?.RefreshLayoutMode();
#if !CHECK
      if(system)try{
        using(var options=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(ImeOptions))
          options.SetValue("CommandFocus",CommandFocus?1:0);
      }catch(Exception e)when(e is UnauthorizedAccessException||e is System.IO.IOException||e is System.Security.SecurityException){
        B("CommandFocusToggle").ToolTip="无法保存布局，本次切换仍然有效。";
      }
#endif
    }
    void OpenTerminalPage(){
      GoHub("TerminalPage");
      if(deskView?.Composing==true&&!terminalTalk.Active)deskView.ShowCurrent(desktopCommand?.RunningTask);
    }
    // External entry points always reveal the list. Leave keeps unfinished
    // discussions accessible via Resume, including pending model requests.
    internal void RevealTerminal(){
      if(closing||transferring)return;
      terminalTalk?.Leave();
      OpenCenter("TerminalPage");
      if(deskView.Composing)deskView.ShowCurrent(desktopCommand?.RunningTask);
    }
    void InitTerminalPage(){
      MacScriptConversion.Attach(Window,service,()=>closing?null:profile);
      var page=Get<Grid>("TerminalPage");
      page.IsVisibleChanged+=(s,e)=>WatchTerminalPage();
      Window.StateChanged+=(s,e)=>WatchTerminalPage();
    }
    void CreateTerminalPage(){
      if(terminalDesk!=null)return;
      terminalDesk=new TerminalDesk(effects);
      terminalDesk.CreateNamer=()=>{
        var writer=profile;
        if(!writer.Configured)return null;
        return new FavoriteNaming(writer.Name(),async (role,input,ct)=>{
          bool Current()=>!closing&&profile==writer&&writer.Configured;
          using(var model=new ModelService()){
            var result=await model.Chat(writer,role,input,64,ct,canSend:Current);
            if(!Current())throw new InvalidOperationException(ModelFailure.Changed);
            return result;
          }
        });
      };
      RevisionClient Create(){
#if CHECK
        return effects.CreateRevisionClient?.Invoke();
#else
        var writer=profile;
        int limit=commandLimit;
        bool Current()=>!closing&&writer==profile&&writer.Configured&&limit==CommandLimit;
        return Current()?new RevisionClient(new ModelService(),writer,Current,limit,ReasoningPolicy.DefaultLevel(writer,0)):null;
#endif
      }
      string Save(EffectRecord item,string originalId){
        string error=terminalDesk.Save(item,originalId);
        if(error==null)deskView.SelectRevision(item.Id);
        return error;
      }
      terminalTalk=new EmbeddedDiscussions(Window,DisplayDiscussion,()=>DisplayDiscussion(null),Create,Save);
      terminalDesk.Conversations=terminalTalk;
      var resume=terminalTalk.ResumeButton;
      resume.Margin=new Thickness(0,0,8,0);
      Window.RegisterName(resume.Name,resume);
      Get<StackPanel>("DeskActions").Children.Insert(0,resume);
      deskView=new TerminalCenterView(terminalDesk,Window);
      deskView.ConnectCommands(OpenDesktopCommand,WatchTerminalPage);
      deskView.SetCommandShortcut(GlobalHint("DesktopCommand"));
      deskView.CommandTask=()=>desktopCommand?.RunningTask;
      deskView.HasOutput=id=>OutputCard(id)!=null;
      deskView.OpenOutput=OpenDesktopOutput;
      deskView.ReturnRequested+=()=>GoHub(terminalOrigin);
      terminalDesk.Notice=message=>deskView.Notice(message);
      terminalDesk.ParametersChanged=deskView.RefreshValues;
      Get<ContentControl>("DeskContent").Content=deskView.EmbeddedView;
      terminalDesk.Availability=deskView.Availability;
      terminalDesk.Availability(terminalDesk.Ready?null:"");
    }
    void DisplayDiscussion(Grid view){
      var content=Get<ContentControl>("DeskConversation");
      content.Content=view;
      Show("DeskConversation",view!=null);Show("TerminalList",view==null);
      if(currentPage=="TerminalPage")TerminalTitle();
      if(view!=null&&content.IsVisible)(view.FindName("Prompt") as TextBox)?.Focus();
    }
    void TerminalTitle(){
      bool talk=terminalTalk.Active;
      Label("HubTitle").Text=talk?"任务讨论":"指令中心";
      Label("FocusCaption").Text=CommandFocus?"显示侧栏":"专注";
      Label("FocusGlyph").Text=CommandFocus?"\uE700":"\uE8A7";
      string name=CommandFocus?"退出专注模式，显示侧栏":"专注模式，隐藏侧栏";
      B("CommandFocusToggle").ToolTip=name;
      AutomationProperties.SetName(B("CommandFocusToggle"),name);
      AutomationProperties.SetItemStatus(B("CommandFocusToggle"),CommandFocus?"已开启":"已关闭");
      CommandHeader(!talk);
    }
    void CommandHeader(bool shared){
      // Leave the left part of the title row to the existing task tabs.
      // The remaining strip can still drag the window in either layout.
      var page=Get<Grid>("TerminalPage");
      Grid.SetRow(page,shared?0:1);Grid.SetRowSpan(page,shared?2:1);
      page.Margin=new Thickness(24,shared?16:0,24,18);
      Get<Grid>("TitleArea").Margin=new Thickness(shared?294:24,0,16,0);
      Show("HubTitle",!shared);Show("ComposeCaption",!shared);
      Label("ComposeGlyph").Margin=new Thickness(0,0,shared?0:7,0);
      B("QuickCompose").Padding=new Thickness(shared?8:12,6,shared?8:12,6);
      AutomationProperties.SetName(B("QuickCompose"),"输入面板");
    }
    void WatchTerminalPage(){
      if(closing||terminalDesk==null)return;
      terminalDesk.Watch(Get<Grid>("TerminalPage").IsVisible&&Window.WindowState!=WindowState.Minimized);
    }
    void UpdateTerminalPage(string from,string to){
      bool active=to=="TerminalPage";
      if(active){
        if(from!=to&&from!="HelpPage")terminalOrigin=from=="SettingsPage"||from=="Compose"?from:"HomePage";
        CreateTerminalPage();TerminalTitle();
      }else if(from=="TerminalPage")CommandHeader(false);
      var nav=B("NavTerminal");
      if(active)nav.SetResourceReference(Control.BackgroundProperty,"Selected");
      else nav.Background=Brushes.Transparent;
      nav.SetResourceReference(Control.ForegroundProperty,active?"Ink":"Muted");
      nav.FontWeight=active?FontWeights.Bold:FontWeights.Normal;
      Show("DeskActions",active);Show("TerminalPage",active);
      if(active)AutomationProperties.SetItemStatus(nav,"当前页面");
      else if(from=="TerminalPage")refreshTerminalHints?.Invoke();
    }
    void CloseTerminalPage(){
      terminalTalk?.Dispose();deskView?.Close();terminalDesk?.Dispose();
    }
  }
}
