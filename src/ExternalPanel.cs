using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

namespace EeveeIme {
  internal partial class PanelApp {
    internal ExternalProfiles ExternalStore {get;private set;}
    void InitExternalConnections(string folder){
      ExternalStore=new ExternalProfiles(folder);
      new ExternalPanel(this,ExternalStore);
    }
#if CHECK
    internal Func<ExternalMcp> TestExternalClient;
#endif
  }

  // Kept separate from project materials. Closing the page drops the data
  // and cancels any requests, including a delayed response from an old tab.
  internal sealed class ExternalPanel {
    readonly PanelApp panel;
    readonly ExternalProfiles store;
    readonly StackPanel pane;
    readonly ComboBox picker,kind;
    readonly CheckBox ai;
    string shownRecipient="";
    readonly PasswordBox secret;
    readonly ListBox results;
    readonly ScrollViewer scroll;
    readonly string[] roles={"User","List","Detail"};
    List<ExternalProfile> profiles;
    ExternalProfile editing;
    ExternalProfile automatic;
    int availableTools;
    string ActiveList=>kind.SelectedIndex>=0&&kind.SelectedIndex<(Current?.AutoLists.Length??0)?
      Current.AutoLists[kind.SelectedIndex]:Current?.ListTool??"";
    string TypeName=>Current?.AutoLists.Length>0?ExternalCatalog.Label(ActiveList):"任务";
    ExternalTasks fetched;
    bool drawing,confirmRemove;
    CancellationTokenSource request;
    ExternalProfile Current=>picker.SelectedIndex>=0&&picker.SelectedIndex<(profiles?.Count??0)?profiles[picker.SelectedIndex]:null;
    ExternalRow Selected=>(results.SelectedItem as ExternalListItem)?.Row;
    T Get<T>(string name) where T:FrameworkElement=>panel.Get<T>("External"+name);
    TextBox Field(string name)=>Get<TextBox>(name);
    void Label(string name,string text)=>Get<TextBlock>(name).Text=text;
    void Show(string name,bool visible)=>Get<FrameworkElement>(name).Visibility=visible?Visibility.Visible:Visibility.Collapsed;
    void On(string name,Action click)=>Get<Button>(name).Click+=(s,e)=>{
      if(request!=null)return;
      try{click();}catch(Exception error){Error(error);}
    };
    void Status(string message)=>Label("Status",message);
    void Error(Exception error){
      if(error is OperationCanceledException)Status("已取消请求。");
      else if(error is InvalidOperationException||error is ArgumentException)Status(error.Message);
      else Status("外部连接暂时不可用，请检查设置后重试。");
    }
    internal ExternalPanel(PanelApp owner,ExternalProfiles profilesStore){
      panel=owner;store=profilesStore;
      pane=owner.Get<StackPanel>("WorkspaceExternalPane");
      scroll=owner.Get<ScrollViewer>("WorkspaceBody");
      picker=Get<ComboBox>("Picker");kind=Get<ComboBox>("Kind");secret=Get<PasswordBox>("Secret");results=Get<ListBox>("Results");
      ai=Get<CheckBox>("Ai");
      ai.Click+=(s,e)=>ChangeAi(ai.IsChecked==true);
      On("AiRevoke",()=>ChangeAi(false));
      var handle=IntPtr.Zero;
      pane.IsVisibleChanged+=(s,e)=>{
        if(pane.IsVisible){
          handle=new WindowInteropHelper(owner.Window).Handle;
          WindowShot.PrivateScreen(handle,true);
          Load();
        }else{
          Leave();
          WindowShot.PrivateScreen(handle,false);
        }
      };
      owner.Window.Closed+=(s,e)=>{Leave();WindowShot.ForgetScreen(handle);handle=IntPtr.Zero;};
      picker.SelectionChanged+=(s,e)=>{if(!drawing&&Current!=null)Browse();};
      kind.SelectionChanged+=(s,e)=>{if(!drawing&&Current!=null&&kind.SelectedIndex>=0)SelectKind();};
      On("Add",()=>Edit(null));On("Edit",()=>Edit(Current));
      On("Back",()=>Load(Current?.Id));
      On("Remove",Remove);
      Field("Endpoint").TextChanged+=(s,e)=>{if(!drawing)Invalidate(true);};
      secret.PasswordChanged+=(s,e)=>{if(!drawing)Invalidate(false);};
      Get<CheckBox>("Readonly").Unchecked+=(s,e)=>{if(!drawing)Show("Bindings",false);};
      foreach(var role in roles)Get<ComboBox>(role+"Tool").SelectionChanged+=(s,e)=>{if(!drawing)Suggest(role);};
      On("Test",Test);On("Save",Save);
      On("Toggle",()=>ToolMode(Get<StackPanel>("Manual").IsVisible));
      On("Fetch",Fetch);On("ReadDetail",ReadDetail);
      Field("Query").KeyDown+=(s,e)=>{
        if(e.Key==Key.Return&&!e.IsRepeat){e.Handled=true;if(request==null)Fetch();}
      };
      Get<CheckBox>("Mine").Click+=(s,e)=>Filter();
      Get<ComboBox>("Due").SelectionChanged+=(s,e)=>{if(!drawing)Filter();};
      results.SelectionChanged+=(s,e)=>Detail(Selected);
      Get<Button>("Stop").Click+=(s,e)=>{request?.Cancel();};
    }

    void Busy(bool value){
      pane.IsEnabled=!value;Show("Stop",value);
    }
    async Task Run(string note,ExternalProfile profile,Func<ExternalMcp,CancellationToken,Task<Action>> action){
      if(request!=null||!pane.IsVisible)return;
      using(var source=new CancellationTokenSource()){
        request=source;Busy(true);Status(note);
        try{
          var ct=source.Token;
          using(var client=
#if CHECK
            panel.TestExternalClient?.Invoke()??
#endif
            new ExternalMcp(profile.Endpoint,profile.Secret)){
            var apply=await Task.Run(()=>action(client,ct),ct);
            ct.ThrowIfCancellationRequested();
            if(request==source&&pane.IsVisible)apply();
          }
        }catch(Exception error){if(request==source)Error(error);}
        finally{if(request==source){request=null;Busy(false);}}
      }
    }
    void ClearResults(){
      fetched=null;results.ItemsSource=null;Detail(null);
      Label("Identity","");Show("Empty",true);Label("EmptyText","点击「查询任务」读取列表");
      Get<CheckBox>("Mine").IsChecked=false;Get<CheckBox>("Mine").IsEnabled=false;
      Get<ComboBox>("Due").SelectedIndex=0;
    }
    void ClearEditor(){
      editing=automatic=null;confirmRemove=false;kind.ItemsSource=null;
      shownRecipient="";ai.IsChecked=false;ai.IsEnabled=false;
      Show("AiRevoke",false);Label("AiTarget","");Get<TextBlock>("AiTarget").ToolTip=null;Label("AiHint","");
      Show("Bindings",false);Label("Discovery","");
      secret.Clear();Get<CheckBox>("Readonly").IsChecked=false;
      Field("Name").Clear();Field("Endpoint").Clear();Field("Mapping").Clear();
      foreach(string role in roles){
        var menu=Get<ComboBox>(role+"Tool");
        menu.ItemsSource=null;menu.ToolTip=null;Field(role+"Args").Clear();
      }
    }
    void Leave(){
      var active=request;request=null;active?.Cancel();Busy(false);
      drawing=true;
      try{
        ClearEditor();ClearResults();profiles=null;picker.ItemsSource=null;Field("Query").Clear();Status("");
      }finally{drawing=false;}
    }
    void Load(string id=null){
      try{
        drawing=true;
        profiles=store.All();
        picker.ItemsSource=profiles.Select(p=>p.Name).ToList();
        if(profiles.Count>0)picker.SelectedIndex=Math.Max(0,profiles.FindIndex(p=>p.Id==id));
      }catch(Exception error){Leave();pane.IsEnabled=false;Error(error);return;}
      finally{drawing=false;}
      if(Current==null)Edit(null);else Browse();
    }
    void Mode(bool edit){
      drawing=true;
      try{
        ClearResults();Field("Query").Clear();ClearEditor();
        Show("Reader",!edit);Show("Picker",!edit);Show("Actions",!edit);
        Show("Heading",edit);Show("Editor",edit);
        scroll.ScrollToTop();
      }finally{drawing=false;}
    }
    void Edit(ExternalProfile original){
      Mode(true);drawing=true;
      try{
        editing=original?.Copy()??new ExternalProfile();
        Label("Heading",original==null?"添加任务系统":"连接设置");
        Field("Name").Text=editing.Name;Field("Endpoint").Text=editing.Endpoint;
        secret.Password=editing.Secret;Get<CheckBox>("Readonly").IsChecked=original!=null;
        Show("Remove",original!=null);Show("Back",Current!=null);
        Get<Button>("Remove").Content="删除本机连接";
        Status("测试只获取工具清单。请使用可信服务，勿填写网页 Cookie 或账号密码。");
      }finally{drawing=false;}
    }
    void Invalidate(bool changedEndpoint){
      if(editing==null)return;
      automatic=null;
      drawing=true;
      try{
        if(changedEndpoint){
          secret.Clear();
          editing=new ExternalProfile{Id=editing.Id};
        }
        Get<CheckBox>("Readonly").IsChecked=false;
        Show("Bindings",false);confirmRemove=false;Get<Button>("Remove").Content="删除本机连接";
        Status(changedEndpoint?"变更地址会清除旧令牌和映射，请核对服务地址。":"请确认令牌为只读，然后测试连接。");
      }finally{drawing=false;}
    }
    void Remove(){
      if(editing==null||editing.Id=="")return;
      if(!confirmRemove){
        confirmRemove=true;Get<Button>("Remove").Content="确认删除";
        Status("再次点击确认删除本机配置。服务端的令牌和任务会保留。");return;
      }
      store.Remove(editing.Id);Load();Status("已删除本机连接。如需撤销令牌，请前往原服务。");
    }
    ExternalProfile Draft(){
      var p=editing.Copy();
      p.Name=Field("Name").Text.Trim();p.Endpoint=Field("Endpoint").Text.Trim();p.Secret=secret.Password.Trim();
      ExternalMcp.Validate(p.Endpoint,p.Secret);
      if(Get<CheckBox>("Readonly").IsChecked!=true)throw new InvalidOperationException("请先确认令牌在服务端仅具有只读权限。");
      return p;
    }
    void Test(){
      var p=Draft();
      confirmRemove=false;Get<Button>("Remove").Content="删除本机连接";
      if(Get<Border>("Bindings").IsVisible&&Get<StackPanel>("Manual").IsVisible)CopyTools(p);
      Show("Bindings",false);
      _=Run("正在测试连接并查找只读工具…",p,async(client,token)=>{
        var all=await client.Discover(token).ConfigureAwait(false);
        var tools=all.Where(t=>t.ReadOnly).OrderBy(t=>t.Name,StringComparer.Ordinal).ToList();
        return ()=>{
          if(tools.Count==0){Status("连接成功，但没有可识别的只读任务工具。请检查服务和权限。");return;}
          editing=p;availableTools=tools.Count;
          var lists=ExternalCatalog.Lists(tools);
          var preferred=lists.Contains(p.ListTool)?p.ListTool:lists.FirstOrDefault();
          automatic=preferred==null?null:ExternalCatalog.Resolve(p,tools,preferred);
          bool useAuto=automatic!=null&&!p.ManualTools&&
            (p.ListTool==""||lists.Contains(p.ListTool)||p.AutoLists.Length>0);
          var defaults=useAuto?automatic:p;
          Bind("User",tools,defaults.UserTool,defaults.UserArgs);
          Bind("List",tools,defaults.ListTool,defaults.ListArgs);
          Bind("Detail",tools,defaults.DetailTool,defaults.DetailArgs);
          Field("Mapping").Text=p.Mapping;
          ToolMode(useAuto);
          Show("Bindings",true);
          scroll.ScrollToBottom();
        };
      });
    }
    void ToolMode(bool useAuto){
      useAuto&=automatic!=null;
      Show("Toggle",automatic!=null);Show("Manual",!useAuto);
      Get<Button>("Toggle").Content=useAuto?"手动设置":"自动识别";
      Label("BindingTitle",useAuto?"已自动识别查询工具":"选择查询工具");
      var text=useAuto?"保存后可切换查询"+string.Join("、",automatic.AutoLists.Select(ExternalCatalog.Label))+"。":
        "请核对建议选项和参数。只需指定列表工具，其余可留空。";
      Label("Discovery",$"发现 {availableTools} 个可用工具。"+text);
      Status(useAuto?"连接成功。工具和参数已自动匹配，直接保存即可。":"连接成功。请检查工具和字段映射，然后保存连接。");
    }
    void Bind(string role,List<ExternalTool> tools,string saved,string args){
      var box=Get<ComboBox>(role+"Tool");
      var selected=saved==""&&editing.Id==""?ExternalTasks.Suggest(tools,role):tools.Find(t=>t.Name==saved);
      drawing=true;
      try{
        box.ItemsSource=new object[]{role=="List"?"请选择工具":"不启用"}.Concat(tools).ToArray();
        box.SelectedIndex=selected==null?0:tools.IndexOf(selected)+1;
      }finally{drawing=false;}
      Suggest(role);
      if(selected!=null&&saved==selected.Name)Field(role+"Args").Text=args;
    }
    void Suggest(string role){
      var box=Get<ComboBox>(role+"Tool");
      var tool=box.SelectedItem as ExternalTool;
      var input=Field(role+"Args");
      input.IsEnabled=tool!=null;
      input.Text=ExternalMapping.Suggest(role.ToLowerInvariant(),tool?.Schema);
      box.ToolTip=tool==null?null:tool.Name+"\n"+tool.Description.Substring(0,Math.Min(300,tool.Description.Length));
    }
    void CopyTools(ExternalProfile p){
      p.AutoLists=Array.Empty<string>();p.ManualTools=true;
      string Name(string role)=>(Get<ComboBox>(role+"Tool").SelectedItem as ExternalTool)?.Name??"";
      p.UserTool=Name("User");p.ListTool=Name("List");p.DetailTool=Name("Detail");
      p.UserArgs=Field("UserArgs").Text.Trim();p.ListArgs=Field("ListArgs").Text.Trim();
      p.DetailArgs=Field("DetailArgs").Text.Trim();p.Mapping=Field("Mapping").Text.Trim();
    }
    void Save(){
      if(!Get<Border>("Bindings").IsVisible)return;
      var p=Draft();
      if(automatic!=null&&!Get<StackPanel>("Manual").IsVisible){
        if(p.Endpoint!=automatic.Endpoint||p.Secret!=automatic.Secret)
          throw new InvalidOperationException("连接信息已变化，请重新测试连接。");
        automatic.Name=p.Name==""?"工作任务":p.Name;p=automatic;
      }else CopyTools(p);
      ExternalTasks.Validate(p);
      bool hadGrant=Current?.Id==p.Id&&Current.AiRecipient!="";
      var saved=store.Save(p);
      Load(saved.Id);
      if(hadGrant&&saved.AiRecipient=="")Status("连接设置已变更，原 AI 查询授权已取消。");
    }

    void RefreshAi(){
      var p=Current;
      var model=panel.ExternalModel;
      shownRecipient=ExternalProfiles.Recipient(model);
      bool eligible=ExternalProfiles.CanAsk(p);
      bool previous=p.AiRecipient!=""&&p.AiRecipient!=shownRecipient;
      bool assigned=shownRecipient!=""&&profiles.Any(x=>x.Id!=p.Id&&x.AiRecipient==shownRecipient);
      ai.IsChecked=shownRecipient!=""&&shownRecipient==p.AiRecipient;
      ai.IsEnabled=eligible&&shownRecipient!=""&&!assigned;
      Show("AiRevoke",previous);
      var target=Get<TextBlock>("AiTarget");
      target.Text=model?.Index()>=0?model.Name()+" · "+model.DisplayModel:"未选择模型";
      target.ToolTip=null;
      if(shownRecipient!=""&&model.Has(ModelFeatures.CustomUrl)){
        string endpoint=model.Endpoint();
        target.Text+=" · "+new Uri(endpoint).Authority;
        target.ToolTip=endpoint;
      }
      Label("AiHint",!eligible&&p.AutoLists.Length>0?"此连接没有支持 AI 查询的需求或 Bug 列表，仍可手动查询。":
        !eligible?"请在「设置」中重新测试连接，并使用自动识别的需求或 Bug 列表保存。":
        shownRecipient==""?"请在「AI 能力」配置并启用模型，允许当前模型使用任务、项目及应用上下文。":
        assigned?"当前模型服务已获准查询其他连接。请先在原连接取消授权。":
        (previous?"开启将替换旧授权。":"")+"发送匹配项的编号、标题、状态、优先级和日期。开启指令截图后，问「他还有什么任务」会先发送聊天窗口顶部截图识别单聊对象。结果不写入 EEVEE 记忆。");
    }
    void ChangeAi(bool allow){
      if(drawing||editing!=null||request!=null||Current==null)return;
      try{
        var model=panel.ExternalModel;
        if(shownRecipient!=ExternalProfiles.Recipient(model))
          throw new InvalidOperationException("模型服务已切换，请核对当前服务后重试。");
        profiles[picker.SelectedIndex]=store.SetAi(Current,model,allow);
        Status(allow?"已允许当前 AI 在你提问时查询此连接。":"已撤销此连接的 AI 查询授权，仍可手动查询。");
      }catch(Exception error){Error(error);}
      RefreshAi();
    }

    void Browse(){
      Mode(false);
      drawing=true;
      try{
        var lists=Current.AutoLists;
        kind.ItemsSource=lists.Select(ExternalCatalog.Label).ToArray();
        kind.SelectedIndex=lists.Length==0?-1:Math.Max(0,Array.IndexOf(lists,Current.ListTool));
        Show("Kind",lists.Length>1);
      }finally{drawing=false;}
      RefreshAi();SelectKind();
    }
    void SelectKind(){
      ClearResults();Field("Query").Clear();
      var name=TypeName;
      Get<Button>("Fetch").Content="查询"+(name=="Bug"?" Bug":name);
      Show("Mine",name!="迭代");
      Label("EmptyText","点击「"+Get<Button>("Fetch").Content+"」读取列表");
      if(Current.AutoLists.Length!=0){
        Label("Hint",name=="迭代"?"留空查询迭代列表。支持搜索时，关键词会发给所选服务。":
          "可查「我的"+name+"」。普通关键词在服务支持搜索时会发给该服务。");
      }else Label("Hint",ExternalMapping.Parameters(Current.ListArgs).Contains("query")?"可查「我的任务」「今天到期的任务」。其他关键词会发给所选服务。":"可查「我的任务」「今天到期的任务」，或输入关键词筛选返回的列表。");
      Status("此页的手动查询结果只在本机显示，离开即清除。");
    }
    void Fetch(){
      var p=Current?.Copy();
      if(p==null||editing!=null)return;
      p.ListTool=ActiveList;
      var query=Field("Query").Text.Trim();
      var filter=ExternalTasks.Filters(query);
      if(filter.Mine||filter.Due>0)query="";
      ClearResults();
      _=Run("正在查询"+TypeName+"…",p,async(client,token)=>{
        var batch=await ExternalTasks.Fetch(client,p,query,token).ConfigureAwait(false);
        return ()=>{
          fetched=batch;
          Label("Identity",TypeName=="迭代"?"按迭代结束日期筛选":batch.User!=""?"当前用户  "+batch.User:batch.Binding.UserTool!=""?"未读取到用户名":"未配置当前用户工具");
          var mine=Get<CheckBox>("Mine");mine.IsEnabled=batch.CanFilterMine;
          mine.ToolTip=mine.IsEnabled?"按负责人编号匹配，缺少编号时按姓名匹配。":"需要当前用户和任务中的负责人信息。";
          if(filter.Mine&&TypeName!="迭代"&&!batch.CanFilterMine&&!ExternalTasks.MyList(p.ListTool)&&batch.Rows.Count>0){
            ClearResults();Status("无法确认任务归属。请检查当前用户工具和负责人字段映射。");return;
          }
          mine.IsChecked=TypeName!="迭代"&&filter.Mine&&batch.CanFilterMine;
          drawing=true;
          try{Get<ComboBox>("Due").SelectedIndex=filter.Due;}finally{drawing=false;}
          Filter();
        };
      });
    }
    void Filter(){
      if(fetched==null)return;
      bool mine=Get<CheckBox>("Mine").IsChecked==true;
      int due=Get<ComboBox>("Due").SelectedIndex;
      var today=DateTime.Today;
      var rows=fetched.Rows.Where(row=>(!mine||fetched.Mine(row))&&ExternalTasks.MatchesDue(row.Due,due,today))
        .Select(r=>new ExternalListItem(r)).ToList();
      results.ItemsSource=rows;
      Show("Empty",rows.Count==0);
      Label("EmptyText",(fetched.Rows.Count==0?"没有匹配的":"当前筛选条件下没有")+TypeName);
      if(rows.Count>0){results.SelectedIndex=0;results.ScrollIntoView(rows[0]);}
      Status($"本次结果 {fetched.Rows.Count} 条，显示 {rows.Count} 条。只筛选本次返回的数据，离开此页即清除。");
    }
    void Detail(ExternalRow row,ExternalRow extra=null){
      string Pick(string value,string fallback)=>string.IsNullOrEmpty(value)?fallback??"":value;
      Label("Title",Pick(extra?.Title,row?.Title));
      string due=Pick(extra?.Due,row?.Due),start=Pick(extra?.Start,row?.Start);
      Label("Info",ExternalListItem.Join(row?.Number,Pick(extra?.Status,row?.Status),Pick(extra?.Priority,row?.Priority),
        Pick(extra?.Assignee,row?.Assignee),start.Length==0?"":"开始 "+start,due.Length==0?"":"截止 "+due));
      Label("Body",Pick(extra?.Body,row?.Body));
      Show("ReadDetail",row!=null&&row.Id!=""&&fetched?.WithDetails==true);
      Get<ScrollViewer>("DetailScroll").ScrollToTop();
    }
    void ReadDetail(){
      var row=Selected;var batch=fetched;var p=batch?.Binding;
      if(row==null||p==null||batch==null)return;
      _=Run("正在读取选中任务的详情…",p,async(client,token)=>{
        var data=await batch.Detail(client,row,token).ConfigureAwait(false);
        return ()=>{
          if(row==Selected)Detail(row,data);
          Status("已读取详情。任务内容只在本机显示。");
        };
      });
    }
  }
}
