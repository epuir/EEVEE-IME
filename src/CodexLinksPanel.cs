using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace EeveeIme {
  internal partial class PanelApp {
    sealed class LinkThreadRow {
      public LinkedThreadItem Item;
      public string FullId=>Item.Id;
      public string ShortId=>ShortThreadId(FullId);
      public string Title=>Item.Title;
      public string Folder=>ThreadFolder(Item.Folder);
      public string When=>Item.Updated>0&&Item.Updated<253402214400?
        DateTimeOffset.FromUnixTimeSeconds(Item.Updated).ToLocalTime().ToString("yyyy-MM-dd HH:mm"):"";
    }
    static string ShortThreadId(string id)=>"ID  ·  "+id.Substring(Math.Max(0,id.Length-8));
    static string ThreadFolder(string folder)=>string.IsNullOrWhiteSpace(folder)?"未指定文件夹":folder;
    readonly List<LinkThreadRow> linkThreads=new List<LinkThreadRow>();
    CancellationTokenSource linkRequest;
    CodexBinding sendLink;
    string linkCursor;
    bool LinksActive=>!closing&&currentPage=="CodexLinksPage"&&ConversationLinks.For(profile)!=null&&Get<Grid>("CodexLinksPage").IsVisible;
    ComboBox LinkTask=>Get<ComboBox>("CodexLinkTask");
    ListBox ThreadList=>Get<ListBox>("CodexThreadList");
    TextBox LinkBody=>Get<TextBox>("CodexSendBody");
    void InitCodexLinks(){
      On("OpenCodexLinks",()=>{
        if(ConversationLinks.For(profile)==null||currentPage!="SettingsPage")return;
        if(!EditingCurrent()){
          Label("CodexLinksHint").Text="模型或连接已更改，请先保存再关联对话。";
          return;
        }
        Page("CodexLinksPage");
      });
      On("CodexLinksBack",Settings);
      On("CodexGoTasks",OpenTasks);
      On("AddCodexLink",StartLinkPicker);
      On("MoreCodexThreads",LoadLinkThreads);
      On("ConfirmCodexLink",ConfirmLink);
      On("ConfirmCodexSend",SendLinkBody);
      On("CancelCodexLink",()=>ShowLinkCards());
      On("CancelCodexSend",()=>{if(linkRequest==null)ShowLinkCards();});
      Get<ItemsControl>("CodexLinkCards").AddHandler(Button.ClickEvent,new RoutedEventHandler(LinkCardAction));
      LinkTask.SelectionChanged+=(s,e)=>LinkSelection();
      ThreadList.SelectionChanged+=(s,e)=>LinkSelection();
      Get<TextBox>("CodexThreadFilter").TextChanged+=(s,e)=>FilterLinkThreads();
      LinkBody.TextChanged+=(s,e)=>RefreshLinkSend();
      var page=Get<Grid>("CodexLinksPage");
      page.IsVisibleChanged+=(s,e)=>{
        if(LinksActive)ShowLinkCards();else ResetLinks();
      };
      Window.PreviewKeyDown+=(s,e)=>{
        if(!LinksActive||!Shortcuts.Match("PanelCancel",e))return;
        e.Handled=true;
        if(e.IsRepeat)return;
        if(LinkTask.IsDropDownOpen)LinkTask.IsDropDownOpen=false;
        else if(Visible("CodexLinksHome"))Settings();
        else if(sendLink==null||linkRequest==null)ShowLinkCards();
      };
    }
    void LinkStatus(string text){
      Label("CodexLinkStatus").Text=text;
      Show("CodexLinkStatus",!string.IsNullOrEmpty(text));
    }
    void ResetLinks(){
      var pending=linkRequest;linkRequest=null;pending?.Cancel();
      sendLink=null;linkCursor=null;
      linkThreads.Clear();ThreadList.ItemsSource=null;LinkTask.ItemsSource=null;
      Get<TextBox>("CodexThreadFilter").Clear();
      // Undo in another thread must never restore the previous draft.
      LinkBody.IsUndoEnabled=false;LinkBody.Clear();LinkBody.IsUndoEnabled=true;
      foreach(var id in new[]{"CodexSendTitle","CodexSendFolder","CodexSendId","CodexSendTask"}){
        Label(id).Text="";Label(id).ToolTip=null;
      }
      Get<ItemsControl>("CodexLinkCards").ItemsSource=null;
      LinkStatus("");
    }
    void LinkView(string name){
      foreach(var id in new[]{"CodexLinksHome","CodexLinkPicker","CodexSendPanel"})Show(id,id==name);
      Show("AddCodexLink",name=="CodexLinksHome");
      LinkStatus("");
    }
    static CodexTarget TargetOf(CodexBinding link,CodexTarget[] tasks)=>
      tasks.FirstOrDefault(t=>t.TaskId==link.TaskId&&t.ProjectId==link.ProjectId);
    void ShowLinkCards(string notice=""){
      if(!LinksActive)return;
      ResetLinks();LinkView("CodexLinksHome");
      Label("LinkedSource").Text=profile.Name()+"  →  EEVEE";
      Label("LinkedDestination").Text="EEVEE  →  "+profile.Name();
      Label("LinkedPrivacy").Text="开启任务记忆后，仅在获准的软件中为当前任务提交 AI 指令时，才会向 "+profile.Name()+" 发送对话标题和按需读取的近期文字。项目任务还需允许该软件查询项目。";
      var tasks=taskBook.CodexTargets();
      var links=taskBook.CodexBindings();
      B("AddCodexLink").IsEnabled=tasks.Length>0;
      Show("CodexLinksEmpty",links.Length==0||tasks.Length==0);
      Show("CodexGoTasks",tasks.Length==0);
      Label("CodexEmptyTitle").Text=tasks.Length==0?"先在工作空间创建或恢复任务":"还没有关联的对话";
      Label("CodexEmptyHelp").Text="点击「添加联通」才会加载本机对话列表。每个任务可关联多个对话。";
      Get<ItemsControl>("CodexLinkCards").ItemsSource=links.Select(link=>{
        var task=TargetOf(link,tasks);
        return new{Link=link,TaskTitle=task?.Title??"任务不可用",State=link.Paused?"已暂停":task==null?"不可用":task.Current?"当前任务":"已关联",
          link.Title,Folder=ThreadFolder(link.Folder),ShortId=ShortThreadId(link.ThreadId),FullId=link.ThreadId,
          CanSend=!link.Paused&&task!=null,PauseText=link.Paused?"恢复":"暂停"};
      }).ToArray();
      Get<ScrollViewer>("CodexLinksHome").ScrollToTop();
      LinkStatus(notice);
    }
    void LinkCardAction(object sender,RoutedEventArgs e){
      if(!LinksActive||!Visible("CodexLinksHome")||!(e.OriginalSource is Button button)||!button.IsEnabled)return;
      if(!(button.Tag is CodexBinding link))return;
      switch(button.Name){
        case "PauseCodexLink":
          ShowLinkCards(taskBook.PauseCodex(link.Id,!link.Paused)?"":"无法更改联通状态，请重试。");break;
        case "RemoveCodexLink":
          ShowLinkCards(taskBook.UnbindCodex(link.Id)?"已解除联通，已发送的内容不会撤回。":"无法解除联通，请重试。");break;
        case "PreviewCodexLink":
          var task=TargetOf(link,taskBook.CodexTargets());
          if(task==null||link.Paused){ShowLinkCards("任务或关联已更改。");return;}
          sendLink=link;LinkView("CodexSendPanel");
          void Set(string id,string value){Label(id).Text=value;Label(id).ToolTip=value;}
          Set("CodexSendTitle",link.Title);Set("CodexSendFolder",ThreadFolder(link.Folder));
          Set("CodexSendId","ID  ·  "+link.ThreadId);Set("CodexSendTask","任务摘要  ·  "+task.Title);
          LinkBody.Text=task.Summary??"";RefreshLinkSend();LinkBody.Focus();break;
      }
    }
    void StartLinkPicker(){
      if(!LinksActive||!Visible("CodexLinksHome"))return;
      var tasks=taskBook.CodexTargets();
      if(tasks.Length==0){ShowLinkCards();return;}
      LinkView("CodexLinkPicker");
      LinkTask.ItemsSource=tasks;
      LinkTask.SelectedItem=tasks.FirstOrDefault(t=>t.Current);
      LinkSelection();LoadLinkThreads();
    }
    void LinkSelection(){
      Show("CodexChooseTask",LinkTask.SelectedItem==null);
      var thread=ThreadList.SelectedItem as LinkThreadRow;
      Label("CodexSelectedTitle").Text=thread==null?"请选择一个对话":"已选  ·  "+thread.Title;
      Label("CodexSelectedId").Text=thread?.ShortId??"";
      B("ConfirmCodexLink").IsEnabled=LinkTask.SelectedItem!=null&&thread!=null;
    }
    void FilterLinkThreads(){
      var filter=Get<TextBox>("CodexThreadFilter").Text;
      Show("CodexFilterHint",filter.Length==0);
      string query=filter.Trim();
      bool Matches(string text)=>text.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0;
      var rows=linkThreads.Where(r=>Matches(r.Title)||Matches(r.Folder)||Matches(r.FullId)).ToArray();
      ThreadList.ItemsSource=rows;
      Label("CodexThreadCount").Text=linkRequest!=null?"正在加载…":rows.Length>0?rows.Length+" 条":
        query.Length>0?"未找到匹配的对话":"暂无可用对话";
    }
    async void LoadLinkThreads(){
      if(!LinksActive||!Visible("CodexLinkPicker")||linkRequest!=null)return;
      var profileAtStart=profile;
      var request=linkRequest=new CancellationTokenSource();
      var more=B("MoreCodexThreads");
      LinkStatus("");more.IsEnabled=false;more.Content="加载中…";
      Label("CodexThreadCount").Text="正在加载…";
      bool Current()=>request==linkRequest&&profileAtStart==profile&&LinksActive;
      try{
        var page=await CodexLinkIO.List(profileAtStart,linkCursor,request.Token);
        if(!Current())return;
        var known=new HashSet<string>(linkThreads.Select(t=>t.FullId));
        foreach(var item in page.Items)if(ConversationLinks.ValidId(item?.Id)&&ConversationLinks.Require(profileAtStart).ValidThread(item.Id)&&!string.IsNullOrWhiteSpace(item.Title)&&known.Add(item.Id))linkThreads.Add(new LinkThreadRow{Item=item});
        linkCursor=page.Next;
        more.IsEnabled=!string.IsNullOrEmpty(linkCursor);more.Content=more.IsEnabled?"加载更多":"已全部加载";
      }catch(Exception){
        if(!Current())return;
        LinkStatus("无法加载对话，请核对 "+profileAtStart.Name()+" 登录与对话权限后重试。");
        more.IsEnabled=true;more.Content="重试";
      }finally{
        if(request==linkRequest){
          linkRequest=null;
          if(profileAtStart==profile&&LinksActive)FilterLinkThreads();
        }
        request.Dispose();
      }
    }
    void ConfirmLink(){
      if(!LinksActive||!Visible("CodexLinkPicker")||!(LinkTask.SelectedItem is CodexTarget task)||
        !(ThreadList.SelectedItem is LinkThreadRow thread))return;
      if(taskBook.BindCodex(task,thread.Item))ShowLinkCards("已关联「"+task.Title+"」。");
      else LinkStatus("无法联通，请检查任务是否可用或已关联该对话。");
    }
    void RefreshLinkSend(){
      var text=LinkBody.Text;
      Label("CodexSendCount").Text=text.Length+" / 3000";
      Show("CodexSendHint",text.Length==0);
      bool busy=linkRequest!=null;
      LinkBody.IsReadOnly=busy;
      B("CancelCodexSend").IsEnabled=!busy;
      B("ConfirmCodexSend").Content=busy?"发送中…":"确认发送";
      B("ConfirmCodexSend").IsEnabled=!busy&&sendLink!=null&&text.Length<=3000&&!string.IsNullOrWhiteSpace(text);
    }
    async void SendLinkBody(){
      if(!LinksActive||sendLink==null||!Visible("CodexSendPanel")||!B("ConfirmCodexSend").IsEnabled)return;
      var selected=profile;
      var request=linkRequest=new CancellationTokenSource();
      var ct=request.Token;
      bool Current()=>!ct.IsCancellationRequested&&!closing&&profile==selected;
      LinkStatus("");RefreshLinkSend();
      try{
        await taskBook.SendCodex(sendLink,LinkBody.Text,Current,ct);
        if(Current()){linkRequest=null;ShowLinkCards("已添加到指定对话的隐藏上下文。必要时请重新打开该对话。");}
      }catch(Exception ex){
        if(Current())LinkStatus(ex is InvalidOperationException?ex.Message:"未能确认发送结果，请先在 "+selected.Name()+" 检查该对话。");
      }finally{
        if(linkRequest==request){linkRequest=null;RefreshLinkSend();}
        request.Dispose();
      }
    }
  }
}
