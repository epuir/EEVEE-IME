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
    void OpenTerminalPage()=>GoHub("TerminalPage");
    // External entry points always reveal the list. Leave keeps unfinished
    // discussions accessible via Resume, including pending model requests.
    internal void RevealTerminal(){
      if(closing||transferring)return;
      terminalTalk?.Leave();
      OpenCenter("TerminalPage");
    }
    void InitTerminalPage(){
      var page=Get<Grid>("TerminalPage");
      page.IsVisibleChanged+=(s,e)=>WatchTerminalPage();
      Window.StateChanged+=(s,e)=>WatchTerminalPage();
      On("DeskRetry",WatchTerminalPage);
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
      deskView.ReturnRequested+=()=>GoHub(terminalOrigin);
      terminalDesk.Notice=message=>deskView.Notice(message);
      terminalDesk.ParametersChanged=deskView.RefreshValues;
      Get<ContentControl>("DeskContent").Content=deskView.EmbeddedView;
      terminalDesk.Availability=message=>{
        Show("DeskWaiting",message!=null);Show("DeskContent",message==null);
        Label("DeskWaitTitle").Text=message==""?"正在连接任务中心":"等待任务后台连接";
        Label("DeskWaitMessage").Text=message??"";
        Show("DeskRetry",!string.IsNullOrEmpty(message));
      };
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
      Label("HubTitle").Text=talk?"任务讨论":"终端任务中心";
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
      }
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
