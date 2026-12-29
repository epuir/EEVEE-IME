#if CHECK
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Map=System.Collections.Generic.Dictionary<string,object>;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckExternal(){
      ExternalProfilesChecks.Run(folder);
      ExternalMappingChecks.Run();
      ExternalQuestionChecks.Run();
      await ExternalReportChecks.Run();
      await ExternalMcpChecks.Run();
      Assert(true,"External: protected profiles, mappings, MCP transport and read-only policy");
      var handlers=new List<ExternalMcpChecks.Handler>();
      var arguments=new List<Map>();
      TaskCompletionSource<bool> stall=null;
      bool wrongId=false;
      panel.TestExternalClient=()=>{
        var fake=new ExternalMcpChecks.Handler{waiting=stall};
        handlers.Add(fake);
        fake.respond=(method,p,id)=>{
          if(method=="tools/list")return new{tools=new[]{
            ExternalMcpChecks.Tool("current_user"),
            ExternalMcpChecks.Tool("list_tasks",null,new{query=new{type="string"}}),
            ExternalMcpChecks.Tool("get_task",null,new{taskId=new{type="integer"}}),
            ExternalMcpChecks.Tool("close_task",new{readOnlyHint=true}),
            ExternalMcpChecks.Tool("list_issues",new{readOnlyHint=false})}};
          if(method!="tools/call")throw new Exception("unexpected method");
          arguments.Add((Map)p["arguments"]);
          switch((string)p["name"]){
            case "current_user":return new{structuredContent=new{id=7,displayName="小林"}};
            case "list_tasks":return new{structuredContent=new{items=new[]{
              new{id=18,caption="检查示例项目的布局",assignee=new{id=7,name="小林"},status="进行中",priority="高",dueDate=DateTime.Today.ToString("yyyy-MM-dd")},
              new{id=19,caption="补充自动化用例",assignee=new{id=8,name="小林"},status="待办",priority="普通",dueDate=DateTime.Today.AddDays(-1).ToString("yyyy-MM-dd")}
            }}};
            case "get_task":return new{structuredContent=new{task=new{id=wrongId?19:18,caption="检查示例项目的布局",description=wrongId?"另一条记录":"核对侧栏和搜索框在不同主题下的排版。"}}};
            default:throw new Exception("unexpected tool");
          }
        };
        return ExternalMcpChecks.Client(fake);
      };
      var w=panel.Window;
      var page=panel.Get<StackPanel>("WorkspaceExternalPane");
      var secret=panel.Get<PasswordBox>("ExternalSecret");
      var confirm=panel.Get<CheckBox>("ExternalReadonly");
      var mine=panel.Get<CheckBox>("ExternalMine");
      var choices=panel.Get<ComboBox>("ExternalListTool");
      var due=panel.Get<ComboBox>("ExternalDue");
      var rows=panel.Get<ListBox>("ExternalResults");
      var body=panel.Get<TextBlock>("ExternalBody");
      var status=panel.Get<TextBlock>("ExternalStatus");
      var store=new ExternalProfiles(folder);
      async Task Wait(){
        for(int i=0;i<300&&!page.IsEnabled;i++)await Task.Delay(10);
        w.UpdateLayout();
        Assert(page.IsEnabled,"External: page responsive");
      }
      void Mine(bool selected){
        mine.IsChecked=selected;
        mine.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      }
      try{
        Click("NavTasks");
        var handle=new System.Windows.Interop.WindowInteropHelper(w).Handle;
        WindowShot Shot()=>WindowShot.ForTest("panel",()=>true,()=>new byte[]{1},window:handle);
        var pending=Shot();
        Assert(handle!=IntPtr.Zero&&pending.Current(),"External: ordinary panel starts eligible for a synthetic capture");
        Click("WorkspaceExternal");w.UpdateLayout();
        Assert(!pending.Current()&&!pending.OriginAlive()&&!Shot().Current()&&WindowShot.Render(handle)==null,
          "External: entering a private page blocks old and new window captures");
        Assert(page.IsVisible&&Box("ExternalName").IsVisible&&!confirm.IsChecked.Value&&
          !InternalIme.Eligible(w,Box("ExternalName"))&&!InternalIme.Eligible(w,Box("ExternalQuery"))&&
          !InternalIme.Eligible(w,Box("ExternalEndpoint"))&&handlers.Count==0,"External: empty offline page, no composition or lookup");
        Snap("external-start");
        Box("ExternalName").Text="演示项目";
        Box("ExternalEndpoint").Text="https://tasks.example.invalid/mcp";
        secret.Password="fake-readonly-token";
        Click("ExternalTest");
        Assert(handlers.Count==0&&status.Text.Contains("只读"),"External: user must confirm a server-side read-only grant");
        confirm.IsChecked=true;
        Click("ExternalTest");await Wait();
        Assert(choices.IsVisible&&choices.Items.Count==4&&(choices.SelectedItem as ExternalTool)?.Name=="list_tasks"&&
          !choices.Items.OfType<ExternalTool>().Any(t=>!t.ReadOnly)&&arguments.Count==0&&
          Box("ExternalDetailArgs").Text.Contains("{id:int}")&&Box("ExternalListArgs").Text.Contains("{query}"),
          "External: discovery only lists safe candidates and suggests field types");
        Snap("external-tools");
        Box("ExternalMapping").Text="bad-local-config";
        Click("ExternalSave");
        Assert(!status.Text.Contains("bad-local")&&store.All().Count==0,"External: malformed private configuration not saved or echoed");
        Box("ExternalMapping").Text="{\"title\":\"caption\"}";
        Click("ExternalSave");w.UpdateLayout();
        Assert(store.All().Single().Name=="演示项目"&&secret.Password==""&&rows.Items.Count==0&&
          handlers.Count==1&&Box("ExternalQuery").IsVisible&&!InternalIme.Eligible(w,Box("ExternalQuery")),
          "External: saved profile does not automatically query, chat or remember titles");
        Box("ExternalQuery").Text="a\"b";
        Click("ExternalFetch");await Wait();
        Assert(rows.Items.Count==2&&mine.IsEnabled&&arguments.Count==2&&(string)arguments[1]["query"]=="a\"b"&&
          panel.Get<TextBlock>("ExternalTitle").Text=="检查示例项目的布局","External: parameter binding, account and field mapping");
        Click("ExternalReadDetail");await Wait();
        Assert(body.Text.Contains("侧栏")&&(int)arguments.Last()["taskId"]==18,"External: fetch selected read-only detail by integer id");
        Snap("external-list");
        wrongId=true;Click("ExternalReadDetail");await Wait();
        Assert(status.Text.Contains("唯一")&&!body.Text.Contains("另一条"),"External: mismatching detail cannot replace the selection");
        Mine(true);Assert(rows.Items.Count==1,"External: equal names use different user ids");
        due.SelectedIndex=3;Assert(rows.Items.Count==0,"External: due filter combines with mine");
        Mine(false);Assert(rows.Items.Count==1&&handlers.Count==4,"External: local filters perform no requests");
        Click("ExternalEdit");w.UpdateLayout();
        Assert(rows.Items.Count==0&&body.Text==""&&secret.Password.Length>0,"External: editing clears results");
        Box("ExternalEndpoint").Text="https://other.example.invalid/mcp";
        Click("ExternalTest");
        Assert(secret.Password.Length==0&&confirm.IsChecked==false&&handlers.Count==4,"External: endpoint changes never reuse a credential");
        Click("ExternalBack");Click("ExternalAdd");w.UpdateLayout();
        Assert(secret.Password.Length==0&&Box("ExternalEndpoint").Text==""&&Box("ExternalMapping").Text=="","External: new connection starts empty");
        Click("ExternalBack");
        stall=new TaskCompletionSource<bool>();
        Click("ExternalFetch");
        Assert(await Task.WhenAny(stall.Task,Task.Delay(3000))==stall.Task,"External: test request pending");
        Click("ExternalStop");await Wait();
        Assert(status.Text.Contains("取消")&&rows.Items.Count==0,"External: explicit cancellation");
        stall=new TaskCompletionSource<bool>();Click("ExternalFetch");
        Assert(await Task.WhenAny(stall.Task,Task.Delay(3000))==stall.Task,"External: tab cancellation pending");
        Click("WorkspaceProjects");w.UpdateLayout();await Task.Delay(50);
        Assert(!pending.Current()&&Shot().Current(),"External: leaving cannot revive an earlier capture");
        Assert(!page.IsVisible&&page.IsEnabled&&secret.Password==""&&body.Text==""&&rows.Items.Count==0&&
          Box("ExternalQuery").Text==""&&panel.Get<ComboBox>("ExternalPicker").Items.Count==0&&status.Text=="",
          "External: leaving clears fields, invalidates requests and drops private results");
        stall=null;Click("WorkspaceExternal");w.UpdateLayout();
        Assert(rows.Items.Count==0&&handlers.Count==6&&handlers.All(h=>h.valid),"External: reopen restores settings only");
        Box("ExternalQuery").Text="我今天有哪些任务？";
        Click("ExternalFetch");await Wait();
        Assert(mine.IsChecked==true&&due.SelectedIndex==1&&rows.Items.Count==1&&
          (string)arguments.Last()["query"]=="","External: common questions use local filters, not remote search text");
        Click("ExternalEdit");Click("ExternalTest");await Wait();
        Box("ExternalListArgs").Text="";
        Click("ExternalSave");
        Box("ExternalQuery").Text="自动化";
        Click("ExternalFetch");await Wait();
        Assert(rows.Items.Count==1&&arguments.Last().Count==0&&panel.Get<TextBlock>("ExternalTitle").Text=="补充自动化用例",
          "External: without a query parameter, keywords only filter locally");
        int beforeRemove=handlers.Count;
        Click("ExternalEdit");Click("ExternalRemove");
        Assert(store.All().Count==1,"External: delete requires second click");
        Click("ExternalRemove");w.UpdateLayout();
        Assert(store.All().Count==0&&handlers.Count==beforeRemove&&Box("ExternalName").IsVisible,"External: deletion local only");
        await CheckAutoTools(Wait,store);
      }finally{
        Click("WorkspaceProjects");panel.TestExternalClient=null;Click("QuickCompose");
      }
    }
    static async Task CheckAutoTools(Func<Task> wait,ExternalProfiles store){
      var invoked=new List<string>();
      bool disableBugs=false,valid=true;
      panel.TestExternalClient=()=>{
        var mock=new ExternalMcpChecks.Handler();
        mock.respond=(method,p,id)=>{
          if(method=="tools/list")return new{tools=new[]{
            ExternalMcpChecks.Tool("iteration_list"),
            ExternalMcpChecks.Tool("defect_get",null,new{displayId=new{type="integer"}}),
            ExternalMcpChecks.Tool("requirement_list",null,new{keyword=new{type="string",minLength=1}}),
            ExternalMcpChecks.Tool("current_user"),
            ExternalMcpChecks.Tool("defect_list",new{readOnlyHint=!disableBugs},new{q=new{type="string"}}),
            ExternalMcpChecks.Tool("requirement_get",null,new{requirementId=new{type="string"}})
          }};
          if(method!="tools/call")throw new Exception("Unexpected request.");
          var args=(Map)p["arguments"];
          var tool=(string)p["name"];
          invoked.Add(tool);
          switch(tool){
            case "current_user":return new{structuredContent=new{user=new{userId="7",displayName="小林"}}};
            case "requirement_list":
              valid&=args.Count==0;
              return new{structuredContent=new{requirements=new[]{new{id="r-1",title="示例需求",assigneeId="7",displayId=12}}}};
            case "requirement_get":
              valid&=args.Count==1&&(string)args["requirementId"]=="r-1";
              return new{structuredContent=new{requirement=new{id="r-1",title="示例需求",noteHtml="<p>验收标准</p>"}}};
            case "defect_list":
              valid&=args.Count==1&&(string)args["q"]=="图标";
              return new{structuredContent=new{data=new{items=new[]{new{id="d-1",displayId=12,title="图标显示异常",assignee=new{id="7",name="小林"}}}}}};
            case "defect_get":
              valid&=args.Count==1&&(int)args["displayId"]==12;
              return new{structuredContent=new{defect=new{id="d-1",title="图标显示异常",description="复现步骤"}}};
            case "iteration_list":
              valid&=args.Count==0;
              return new{structuredContent=new{iterations=new[]{new{iterationId="s-1",name="第一轮测试",startAt="2030-06-01",endAt="2030-06-14",goal="完成联调"}}}};
            default:throw new Exception("Unexpected tool");
          }
        };
        return ExternalMcpChecks.Client(mock);
      };
      bool Shown(string id)=>panel.Get<FrameworkElement>("External"+id).IsVisible;
      string Text(string id)=>panel.Get<TextBlock>("External"+id).Text;
      var kind=panel.Get<ComboBox>("ExternalKind");
      var results=panel.Get<ListBox>("ExternalResults");
      Box("ExternalName").Text="示例工作台";
      Box("ExternalEndpoint").Text="https://tasks.example.invalid/mcp";
      panel.Get<PasswordBox>("ExternalSecret").Password="fake-readonly-token";
      panel.Get<CheckBox>("ExternalReadonly").IsChecked=true;
      Click("ExternalTest");await wait();
      Assert(!Shown("Manual")&&Shown("Save")&&Text("Discovery").Contains("6")&&Text("Discovery").Contains("需求、Bug、迭代")&&invoked.Count==0,
        "External: automatically pair six tools regardless of discovery order, no queries during setup");
      Snap("external-auto");
      Click("ExternalToggle");Assert(Shown("Manual"),"External: optional manual overrides stay available");
      Click("ExternalToggle");Click("ExternalSave");panel.Window.UpdateLayout();
      Assert(store.All().Single().AutoLists.SequenceEqual(new[]{"requirement_list","defect_list","iteration_list"})&&
        kind.IsVisible&&kind.Items.Cast<string>().SequenceEqual(new[]{"需求","Bug","迭代"})&&invoked.Count==0,
        "External: one encrypted profile for all three categories without entering JSON");
      Click("WorkspaceProjects");Click("WorkspaceExternal");panel.Window.UpdateLayout();
      Assert(kind.Items.Count==3&&kind.SelectedIndex==0&&invoked.Count==0,"External: reopen category picker without network");
      Box("ExternalQuery").Text="我的需求";Click("ExternalFetch");await wait();
      Assert(results.Items.Count==1&&Text("Title")=="示例需求"&&Shown("ReadDetail")&&
        panel.Get<CheckBox>("ExternalMine").IsChecked==true,"External: automatic requirement list with current user");
      Click("ExternalReadDetail");await wait();
      Assert(Text("Body")=="验收标准"&&valid,"External: requirement detail by resource id, optional empty search omitted");
      kind.SelectedIndex=1;
      Assert(results.Items.Count==0&&!Shown("ReadDetail")&&Text("Body")==""&&Box("ExternalQuery").Text=="",
        "External: changing category resets selection, search and details");
      Box("ExternalQuery").Text="图标";Click("ExternalFetch");await wait();Click("ExternalReadDetail");await wait();
      Assert(valid&&Text("Body")=="复现步骤"&&Text("Title")=="图标显示异常","External: Bug list and detail use independent query and display id");
      Snap("external-bugs");
      kind.SelectedIndex=2;Click("ExternalFetch");await wait();
      Assert(Text("Title")=="第一轮测试"&&Text("Info").Contains("2030-06-01")&&Text("Info").Contains("2030-06-14")&&
        Text("Body")=="完成联调"&&!Shown("ReadDetail")&&!Shown("Mine")&&valid&&
        invoked.SequenceEqual(new[]{"current_user","requirement_list","requirement_get","current_user","defect_list","defect_get","iteration_list"}),
        "External: iteration dates and goal, no unrelated calls or detail button");
      Snap("external-iterations");
      await CheckExternalAi(store);
      await CheckExternalContact(store);
      disableBugs=true;kind.SelectedIndex=1;Click("ExternalFetch");await wait();
      Assert(results.Items.Count==0&&invoked.Count==7&&Text("Status").Contains("不可用"),"External: revoked tool never falls back to another list");
      Click("ExternalEdit");Click("ExternalTest");await wait();Click("ExternalSave");
      Assert(kind.Items.Count==2&&kind.Items.Cast<string>().SequenceEqual(new[]{"需求","迭代"}),"External: retest updates the available categories");
      Click("ExternalEdit");Click("ExternalRemove");Click("ExternalRemove");
    }
  }
}
#endif
