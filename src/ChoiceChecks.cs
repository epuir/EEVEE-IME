#if CHECK
using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task<int> IntroDemo(){
      using(var model=new CodexText()){
        string prompt="在编辑器的搜索框找世界地图相关实现。按顺序给我这几个可选搜索词：SampleMap.ts、Demo/Maps/、SampleMapController、SampleMapObjects、SampleViewport。";
        var raw=await model.Generate(CommandField.Planner+CommandField.Rules(FieldKind.Search,"code.exe",false)+CommandChoice.Fill+CommandChoice.Replies+CommandChoice.InfoRules,prompt,null,System.Threading.CancellationToken.None);
        var items=CommandChoice.Parse(CommandChoice.Split(ref raw),FieldKind.Search,prompt,null);
        if(items==null||items.Length!=5){Console.WriteLine("Expected five choices, got "+items?.Length);return 1;}
        foreach(var row in items)Console.WriteLine(row.Value+"  "+row.Intro);
        File.WriteAllText(Path.Combine(where,"intro-wire.txt"),CommandChoice.Encode(new string('a',32),"代码搜索",items,true),System.Text.Encoding.Unicode);
        return items.Any(r=>string.IsNullOrEmpty(r.Intro)||r.Value.Contains("[["))?2:0;
      }
    }
    // Replay a supplied resource-search screenshot with an isolated test
    // profile. Only the specified sample directories are available to Codex.
    static int AssetPickDemo(Application app){
      ModelProfile.Preset(4).Save(folder);
      panel=new PanelApp(folder,false);
      app.Dispatcher.BeginInvoke(new Action(async ()=>{
        int exit=1;
        try{
          var book=panel.taskBook;
          book.Enable(true);book.UseCodex(true);book.Apps(new[]{"cocoscreator.exe"});
          Assert(book.Create(Environment.GetEnvironmentVariable("EEVEE_SAMPLE_TASK")),"Asset demo task");
          var id=book.Snapshot().Active;
          var roots=Environment.GetEnvironmentVariable("EEVEE_SAMPLE_ROOTS").Split(';');
          Assert(LinkSample(book,id,roots,true),"Asset demo binding");
          string single=Environment.GetEnvironmentVariable("EEVEE_SAMPLE_SINGLE");
          if(!string.IsNullOrEmpty(single)){
            var agent=new ProjectContext.Agent(book.TypingHint("cocoscreator.exe","").Files);
            var clock=System.Diagnostics.Stopwatch.StartNew();
            var items=await Task.Run(()=>agent.LookupChoices(new[]{single},"预制体搜索",
              Environment.GetEnvironmentVariable("EEVEE_SAMPLE_TEXT"),false,System.Threading.CancellationToken.None));
            Console.WriteLine(clock.ElapsedMilliseconds+" ms "+CommandChoice.Describe(items));
            if(items.Length>=2)exit=0;
            return;
          }
          byte[] jpg;
          using(var pixels=new System.Drawing.Bitmap(Environment.GetEnvironmentVariable("EEVEE_SAMPLE_IMAGE")))
            jpg=WindowShot.Encode(pixels);
          var attempt=new Discussion{CanChoose=true};
          var watch=System.Diagnostics.Stopwatch.StartNew();
          string wire=await panel.RouteTest(attempt,Environment.GetEnvironmentVariable("EEVEE_SAMPLE_TEXT"),FieldKind.Text,"asset-search",jpg);
          Console.WriteLine(watch.ElapsedMilliseconds+" ms "+wire);
          if(attempt.Options!=null)Console.WriteLine(CommandChoice.Describe(attempt.Options));
          if(wire.StartsWith("~@\t")&&attempt.Options?.Length>=2||
             wire.StartsWith("+@\t")&&attempt.Options==null&&Environment.GetEnvironmentVariable("EEVEE_EXPECT_ONE")=="1")exit=0;
        }catch(Exception e){Console.WriteLine(e.Message);}
        finally{panel.Window.Close();app.Shutdown(exit);}
      }));
      return app.Run();
    }
    static async Task CheckProjectChoices(ModelService client){
      await CheckExplorerQueries(client);
      await CheckResourceFocus(client);
      var saved=panel.taskBook;
      var previous=client.TestCodex;
      string dir=Path.Combine(folder,"page-samples");
      Directory.CreateDirectory(Path.Combine(dir,"Parts"));
      const string main="EventShopHomePanel_Blue",notice="EventShopNoticePanel_Blue",preview="EventShopPreviewPanel_Blue";
      foreach(string stem in new[]{main,notice,preview,"EventShopHomePanel_Green","Unrelated"})
        File.WriteAllText(Path.Combine(dir,stem+".prefab"),"{}");
      File.WriteAllText(Path.Combine(dir,"Parts","EventShopItemPanel_Blue.prefab"),"{}");
      File.WriteAllText(Path.Combine(dir,"EventShopCodePanel_Blue.ts"),"");
      File.WriteAllText(Path.Combine(dir,"ShopIcon.png"),"");
      using(var book=new TaskBook(Path.Combine(folder,"pick-test"),null)){
        try{
          panel.taskBook=book;
          book.Enable(true);book.UseCodex(true);book.Apps(new[]{"cocoscreator.exe"});
          Assert(book.Create("商店蓝色版")&&LinkSample(book,book.Snapshot().Active,new[]{dir},true),"Resource choices: bound sample");
          int calls=0;
          const string field="[[EEVEE_FIELD:预制体搜索]]";
          string result=field+main;
          client.TestCodex=(role,body,img,ct,update)=>{
            calls++;
            Assert(role.Contains(CommandChoice.ProjectLookup)&&img!=null,"Resource choices: search rules included");
            return Task.FromResult(result);
          };
          var frame=new byte[]{1,2,3};
          var menu=new Discussion{CanChoose=true};
          var wire=await panel.RouteTest(menu,"商店蓝色版",image:frame);
          Assert(wire.StartsWith("~@\t")&&calls==1&&menu.Options.Select(x=>x.Value).SequenceEqual(new[]{main,notice,preview}),
            "Resource choices: recover one collapsed result in the same folder, type and family without a second model call");
          Assert(menu.Options.All(x=>x.Intro.Contains(".prefab")),"Intro: recovered siblings have a local file hint");
          result=field+"\n"+CommandChoice.Tag+"\n主界面 | "+main+".prefab\n无效 | NotSaved\n预览 | "+
            preview.ToLowerInvariant()+CommandChoice.InfoTag+"在这里预览商品外观。\n重复 | "+preview+"\n公告 | "+notice;
          menu=new Discussion{CanChoose=true};
          wire=await panel.RouteTest(menu,"商店蓝色版",image:frame);
          Assert(menu.Options.Length==3&&menu.Options[1].Label=="预览"&&menu.Options[1].Intro=="在这里预览商品外观。"&&menu.Options[1].Value==preview&&
            wire.Contains("\t预览\t"+preview+"\t")&&!wire.Contains("NotSaved")&&!wire.Contains("|"),
            "Resource choices: use saved spelling, filter unsupported names and keep labels out of insertion");
          result=field+"\n"+CommandChoice.Exact+notice;
          menu=new Discussion{CanChoose=true};
          wire=await panel.RouteTest(menu,"蓝色商店的公告页",image:frame);
          Assert(menu.Options==null&&wire.StartsWith("+@\t")&&wire.EndsWith("\t"+notice)&&!wire.Contains("[["),
            "Resource choices: a specific target remains one clean value");
          result="[[EEVEE_FIELD:预制体命名]]NewEventPanel";
          Assert((await panel.RouteTest(new Discussion{CanChoose=true},"帮我起名",image:frame)).EndsWith("\tNewEventPanel"),
            "Resource choices: new names need no file on disk");
          result="[[EEVEE_FIELD:资源搜索]]"+CommandChoice.Tag+"\n图标 | ShopIcon.png\n公告 | "+notice;
          menu=new Discussion{CanChoose=true};
          await panel.RouteTest(menu,"商店资源",image:frame);
          Assert(menu.Options?.Length==2&&menu.Options[0].Value=="ShopIcon.png"&&
            !ProjectDocuments.Local(Path.Combine(dir,"ShopIcon.png"),false),"Resource choices: verify binary names without enabling content reads");
          result=field+CommandChoice.Tag+"\n伪造 | NotSaved\n脚本 | EventShopCodePanel_Blue";
          menu=new Discussion{CanChoose=true};
          Assert((await panel.RouteTest(menu,"商店预制体",image:frame))==Discussion.Opened&&menu.Options==null,
            "Resource choices: unresolved file names prompt clarification instead of insertion");
        }finally{panel.taskBook=saved;client.TestCodex=previous;}
      }
    }

    static void CheckChoiceEnvelopes(){
      foreach(var header in new[]{"i~k\t","i~m\t","i~y\t","i~z\t","i~n\t"}){
        var body=header+"i3\t示例";
        var packet="i~E2\t"+LongReply.PagedPrefix+body;
        bool cocos=header=="i~z\t"||header=="i~y\t";
        Assert(LongReply.HasPrefix(packet,5)&&ReasoningPolicy.Unwrap(ref packet,out var level)&&level==2&&
          LongReply.Unwrap(ref packet,out var segmented,out var multi)&&multi&&segmented!=cocos&&packet==body&&
          PanelApp.UnwrapConsole(ref packet)==cocos,"Paged: capability preserves command type "+header.Trim());
      }
      string invalid=LongReply.PagedPrefix+"i~V\ti3\tinvalid";
      Assert(!LongReply.Unwrap(ref invalid,out _,out _),"Paged: wrapper does not authorize terminal commands");
      foreach(char op in "zyVWXYFG"){
        bool console=op=='z'||op=='y',edit=op=='y'||op=='W'||op=='Y'||op=='G';
        string packet="i~E2\t"+LongReply.ScriptPrefix+"i~"+op+"\ti3\t示例"+(edit?"\tS原文":"");
        Assert(LongReply.HasPrefix(packet,5)&&ReasoningPolicy.Unwrap(ref packet,out var level)&&level==2&&
          LongReply.Unwrap(ref packet,out var segmented,out var multi,out var scripts)&&multi&&scripts&&!segmented&&
          PanelApp.UnwrapTerminal(ref packet,out var managed,out var large,out var team,out var effects)==!console&&managed==!console&&large==!console&&
          team==("XYFG".Contains(op))&&effects==("FG".Contains(op))&&PanelApp.UnwrapConsole(ref packet)==console&&FieldEdit.Unwrap(ref packet,out var old)&&
          old==(edit?"S原文":null)&&packet=="i~k\ti3\t示例","Paged: script envelope preserves field and terminal capabilities "+op);
      }
      foreach(string type in new[]{"i~k","i~n","i~P","i~Q","i~u","i3","iz","i~Vextra","iF","iG","i~Fextra","i~Gextra"}){
        string bad=LongReply.ScriptPrefix+type+"\tinvalid";
        Assert(!LongReply.Unwrap(ref bad,out _,out _,out _),"Paged: no script wrapper on "+type);
      }
    }
    static async Task CheckPagedChoices(ModelService client){
      var id=Guid.NewGuid().ToString("N");
      CheckChoiceEnvelopes();
      var jsRequest=new Discussion{CanChoose=true,PagedChoices=true,ScriptChoices=true};
      var selected=id+"#2731";
      Assert(Discussion.ReadParent(ref selected,jsRequest)&&selected==id&&jsRequest.ParentChoice==2731,
        "Paged: JS follow-ups can exceed the ordinary text packet");
      var request=new Discussion{CanChoose=true,CanDescribe=true,StreamChoices=true,PagedChoices=true};
      bool Read(string suffix){
        string parent=id+"#"+suffix;
        return Discussion.ReadParent(ref parent,request)&&parent==id;
      }
      Assert(Read("6")&&request.ParentChoice==6&&Read("17")&&request.ParentChoice==17&&Read("0")&&request.ParentChoice==-1&&
        !Read("01")&&!Read("-1")&&!Read("+2")&&!Read("0a")&&!Read("9999")&&!Read("99999"),
        "Paged: global follow-up index and reject stay distinct from local number keys");
      request.ParentChoice=0;
      var raw=Enumerable.Range(1,17).Select(i=>"Page"+i+new string('x',125)+CommandChoice.InfoTag+"第"+i+"个入口的用途").ToArray();
      string output=CommandChoice.Tag+"\n"+string.Join("\n",raw)+"\n"+raw[0];
      var saved=client.TestCodex;
      try{
        int sent=0;
        client.TestCodex=(role,body,img,ct,progress)=>{sent++;return Task.FromResult(output);};
        var wire=await panel.RouteTest(request,"给我一组测试用的名字",FieldKind.Text,"paged");
        Assert(sent==1&&request.Options?.Length==17&&request.Options[5].Value.StartsWith("Page6x")&&
          request.Options[16].Intro=="第17个入口的用途"&&wire.StartsWith("~#\t")&&wire.Length>2048&&
          wire.Length<=CommandChoice.PacketUnits&&wire.Split('\t').Length==3+17*3&&request.Refill==null,
          "Paged: transfer more than twelve distinct rows and all descriptions in a single reply");
        var nested=NestedCommand.Reply(output,"给我几个名字",null,true);
        Assert(nested.StartsWith("~#\t\t子指令\t")&&nested.EndsWith("第17个入口的用途")&&
          !NestedCommand.Reply(output,"给我几个名字",null).Contains("Page6x"),
          "Paged: nested command honors client capability");
        var more=ChoiceRefill.Merge(request.Options.Take(2).ToArray(),request.Options,false,true);
        Assert(more.SequenceEqual(request.Options),"Paged: background refill may append beyond page one without renumbering");
        var history=new DialogueBook(folder);
        string turnId=history.Complete(null,"cocoscreator.exe","172","","推荐名字","候选答案\n"+CommandChoice.Describe(more),
          null,System.Threading.CancellationToken.None);
        string follow=history.Read(null,"172",turnId,"展开这个",selectedChoice:10);
        Assert(turnId.Length==32&&follow.Contains("10. "+more[9].Value),"Paged: follow-up retains the selected middle row beyond the history excerpt");
        var longList=Enumerable.Range(0,70).Select(i=>new CommandChoice("Entry"+i+new string('a',160),"入口",new string('说',48))).ToArray();
        var fitted=CommandChoice.Fit(longList,true);
        var sentWire=CommandChoice.Encode(id,new string('X',64),fitted,true,true);
        Assert(fitted.Length>12&&fitted.Length<longList.Length&&sentWire.Length<=CommandChoice.PacketUnits&&
          sentWire.EndsWith(fitted.Last().Intro)&&!sentWire.Contains(longList[fitted.Length].Value),
          "Paged: packet byte budget never splits a row or a caption");
      }finally{client.TestCodex=saved;}
    }
    static async Task CheckChoices(ModelService client){
      await CheckProjectChoices(client);
      await CheckPagedChoices(client);
      string old="ia\ti3\tbody",modern="ib\ti3\tbody",force="id\ti4+\tbody";
      Assert(Discussion.Unwrap(ref modern,out var c)&&c.CanChoose&&!c.Force&&Discussion.Unwrap(ref force,out var d)&&d.Force&&d.CanChoose&&
        Discussion.Unwrap(ref old,out var a)&&!a.CanChoose,"Options: negotiate native capabilities without exposing metadata to older clients");
      string rich="ie\ti4+\tbody",richChat="if\ti3\tbody";
      Assert(Discussion.Unwrap(ref rich,out var richMode)&&richMode.CanDescribe&&richMode.CanChoose&&!richMode.Force&&
        Discussion.Unwrap(ref richChat,out var rc)&&rc.Force&&rc.CanDescribe&&!c.CanDescribe,"Intro: extended candidate protocol is opt-in");
      string plain="一、准备\n二、运行";
      Assert(CommandChoice.Split(ref plain)==null&&CommandChoice.Index(Key.D2)==1&&CommandChoice.Index(Key.NumPad5)==4&&CommandChoice.Index(Key.D6)==-1,
        "Options: ordinary numbered instructions remain one answer and digit selection is bounded");
      var previous=client.TestCodex;
      const string tag=CommandChoice.Tag+"\n";
      const string chat=Discussion.Tag+"你更想玩哪类游戏？\n"+tag+"益智解谜\n动作冒险"+CommandChoice.InfoTag+"注重操作和探索。\n模拟经营";
      const string name="建议一个适合武器展示的预制体名字";
      const string values=tag+"WeaponPreview\nWeaponShowcase\nWeaponPreview\nWeaponDisplay\nWeaponGallery\nWeaponView\nWeaponSelect";
      const string url1="https://example.com/a",url2="https://example.com/b";
      object Page(string url)=>new Dictionary<string,object>{{"type","text_result"},{"url",url}};
      try{
        string output=values;
        int sent=0;
        client.TestCodex=(role,body,img,token,update)=>{sent++;return Task.FromResult(output);};
        var pick=new Discussion{CanChoose=true};
        var result=await panel.RouteTest(pick,name);
        Assert(sent==1&&result.StartsWith("~@\t")&&result.Length<=2048&&pick.Options.Length==5&&pick.Options[1].Value=="WeaponShowcase"&&
          !result.Contains(CommandChoice.Tag)&&!result.Contains("WeaponSelect"),"Options: one generation, five unique answers and clean wire");
        string parent=result.Split('\t')[1]+"#2",bad=result.Split('\t')[1]+"#8";
        Assert(Discussion.ReadParent(ref parent,c)&&c.ParentChoice==2&&parent.Length==32&&!Discussion.ReadParent(ref bad,c),
          "Options: follow-up carries only a checked choice number and the original handle");
        int beforeIntro=sent;
        output=tag+"SampleMapController"+CommandChoice.InfoTag+"负责地图调度。\nSampleViewport"+CommandChoice.InfoTag+"保存视口数据。\nSampleObject"+CommandChoice.InfoTag+"地图实体。";
        var richWire=await panel.RouteTest(richMode,"列出地图实现",FieldKind.Search);
        Assert(richWire.StartsWith("~#\t")&&richWire.Contains("\tSampleViewport\t保存视口数据。")&&sent==beforeIntro+1&&
          richMode.Options[0].Value=="SampleMapController"&&!richWire.Contains("[["),"Intro: one call for all descriptions and exact insertable values");
        var legacy=CommandChoice.Encode("","",richMode.Options);
        Assert(legacy.StartsWith("~@\t")&&!legacy.Contains("视口数据"),"Intro: old engines get only supported fields");
        var longRows=Enumerable.Range(0,5).Select(i=>new CommandChoice(new string('A',366),"",new string('介',48))).ToArray();
        Assert(CommandChoice.Encode(new string('a',32),new string('X',64),longRows,true).Length<=2048,"Intro: captions yield to long values within the pipe limit");
        output=tag+"320"+CommandChoice.InfoTag+"适合窄屏。\n640 px"+CommandChoice.InfoTag+"数值不合规。\n640"+CommandChoice.InfoTag+"验证码不能保留";
        var clean=new Discussion{CanChoose=true,CanDescribe=true};
        await panel.RouteTest(clean,"推荐宽度",FieldKind.Number);
        Assert(clean.Options.Length==2&&clean.Options[1].Intro==""&&clean.Options[1].Value=="640"&&clean.Options[0].Intro=="适合窄屏。","Intro: numeric validation and sensitive captions remain separate");
        output=tag+"320\n640 px\n640\n320\njavascript:fake()";
        var numbers=new Discussion{CanChoose=true};
        await panel.RouteTest(numbers,"推荐宽度",FieldKind.Number);
        Assert(numbers.Options.Length==2&&numbers.Options[1].Value=="640","Options: filter each numeric answer");
        output="100";
        var single=new Discussion{CanChoose=true};
        Assert((await panel.RouteTest(single,"42加58",FieldKind.Number)).EndsWith("\t100")&&single.Options==null,"Options: one result needs no picker");
        output=chat;
        var room=new Discussion{CanChoose=true};
        Assert(await panel.RouteTest(room,"我想玩游戏了")==Discussion.Opened&&room.Options.Length==3&&room.Answer=="你更想玩哪类游戏？","Options: separate visible answer and quick replies");
        var view=panel.Present(room,false).View;
        try{
          var history=(StackPanel)view.FindName("Turns");
          var options=(StackPanel)((StackPanel)((Border)history.Children[1]).Child).Children[2];
          var box=(TextBox)view.FindName("Input");
          void Choose(int index)=>((Button)options.Children[index]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
          int before=sent;
          box.Text="保留自己的草稿";Choose(0);
          Assert(box.Text=="保留自己的草稿","Options: keep existing chat draft");
          Choose(room.Options.Length);
          Assert(options.Children.Count==4&&room.RejectNext&&room.Next().ParentChoice<0&&box.Text=="保留自己的草稿"&&sent==before,
            "Direct: chat rejection keeps a custom draft and sends nothing");
          box.Clear();Choose(0);Choose(room.Options.Length);
          Assert(box.Text==""&&room.RejectNext&&sent==before,"Direct: reject removes only a generated reply");
          Choose(1);
          Assert(!room.RejectNext,"Direct: picking a value cancels the pending rejection");
          Assert(box.Text=="动作冒险"&&sent==before,"Options: selection can be changed before sending");
          Assert(((Border)((StackPanel)options.Parent).Children[3]).Visibility==Visibility.Visible,"Intro: selected chat reply displays a description");
          ChatSnap(view,"Choices");
          string details=null;
          client.TestCodex=(role,body,img,token,update)=>{details=body;return Task.FromResult("可以试试节奏闯关。");};
          ((Button)view.FindName("Send")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
          await WaitFor(()=>!box.IsReadOnly);
          Assert(history.Children.Count==4&&!options.IsEnabled&&details.Contains("我想玩游戏了")&&details.Contains("动作冒险")&&
            !details.Contains(CommandChoice.Tag),"Options: submit preserves the turn and deactivates old controls");
        }finally{view.Close();}
        client.TestCodex=(role,body,img,token,update)=>{
          var search=client.TestSearch;
          search.NavigationSources(null,new[]{Page(url1),Page(url2)});
          return Task.FromResult(tag+"甲 | "+url1+CommandChoice.InfoTag+"可以在浏览器里直接玩。\n伪造 | "+url1+"x\n乙 | "+url2+"\n丙 | "+url1+"\n本地 | file:///fake");
        };
        var sites=new Discussion{CanChoose=true};
        result=await panel.TestAddress("我想玩游戏了",null,sites);
        Assert(sites.Options.Length==2&&sites.Options[0].Intro=="可以在浏览器里直接玩。"&&sites.Options[1].Value==url2&&sites.ChoosingLink&&!result.Contains("伪造")&&!result.Contains("file:"),
          "Options: links require exact fresh evidence independently");
        client.TestCodex=(role,body,img,token,update)=>{
          var search=client.TestSearch;
          search.NavigationSources(null,new[]{Page(url1)});
          return Task.FromResult(search.Retrying?url1:CommandField.AskTag+"哪种类型？\n"+tag+"益智\n动作");
        };
        var retried=new Discussion{CanChoose=true};
        result=await panel.TestAddress("我想玩游戏了",null,retried);
        Assert(retried.Options==null&&result.EndsWith("\t"+url1),"Options: earlier suggestions cannot become URLs on single-link retry");
        int lookups=0;
        client.TestCodex=(role,body,img,token,update)=>{
          lookups++;
          var search=client.TestSearch;
          if(!search.Retrying)return Task.FromResult(CommandField.AskTag+"你更想去哪类地方？\n"+tag+"户外\n室内");
          search.NavigationSources(null,new[]{Page(url1),Page(url2)});
          return Task.FromResult(tag+"室外 | "+url1+"\n室内 | "+url2);
        };
        var direct=new Discussion{CanChoose=true,CanDescribe=true,StreamChoices=true};
        var page=await panel.TestAddress("找个有趣的活动",null,direct);
        Assert(lookups==2&&!direct.Open&&direct.ChoosingLink&&direct.Options.Length==2&&page.Contains(url2)&&!page.Contains("你更想"),
          "Direct: a premature category question without a lookup retries to usable verified links");
        string turn=page.Split('\t')[1]+"#0";
        var adjust=new Discussion{CanChoose=true,StreamChoices=true};
        Assert(Discussion.ReadParent(ref turn,adjust)&&adjust.ParentChoice<0&&turn.Length==32,
          "Direct: explicit reject has a distinct handle from a normal follow-up");
        bool related=false;
        string nextUrl="https://example.com/different";
        client.TestCodex=(role,body,img,token,update)=>{
          var search=client.TestSearch;
          related=role.Contains(CommandChoice.Different)&&body.Contains("找个有趣的活动")&&body.Contains("只看音乐会")&&body.Contains(url2)&&
             !body.Contains("上一轮当前选中第")&&img==null&&search.NavigationQuery==null;
          search.NavigationSources(null,new[]{Page(nextUrl)});
          return Task.FromResult(nextUrl);
        };
        page=await panel.TestAddress("只看音乐会",null,adjust,parent:turn);
        Assert(related&&page.EndsWith("\t"+nextUrl)&&!adjust.Open,"Direct: refinement references the rejected turn and returns to the same field");
        client.TestCodex=(role,body,img,token,update)=>Task.FromResult(values.Replace("WeaponShowcase","WeaponShowcase"+CommandChoice.InfoTag+"适合展示整套武器。"));
        Box("Keys").Text="<"+name+">";
        Assert(await Result()=="WeaponPreview"&&List.Items.Count==6,"Options: desktop panel shows all answers");
        List.SelectedIndex=1;
        await Task.Delay(60);Snap("intro-panel");
        Assert(panel.Get<Border>("ChoiceIntro").IsVisible&&((Candidate)List.SelectedItem).Intro=="适合展示整套武器。","Intro: selected panel option shows its own bubble");
        Assert(((Candidate)List.SelectedItem).Text=="WeaponShowcase","Options: alternate panel choice is clean");
        Assert(panel.Get<Button>("RejectOptions").IsVisible&&List.Items.Count==6,"Direct: reject is separate from the six insertable choices");
        Click("RejectOptions");
        Assert(Box("Keys").Text=="<"&&List.Items.Count==0&&!panel.Get<Button>("RejectOptions").IsVisible&&
          !panel.Get<Button>("Confirm").IsEnabled,"Direct: panel rejection starts refinement without committing");
        bool changed=false;
        client.TestCodex=(role,body,img,token,update)=>{
          changed=role.Contains(CommandChoice.Different)&&body.Contains("WeaponShowcase")&&!body.Contains("上一轮当前选中第");
          return Task.FromResult(CommandChoice.Enough+"Armory");
        };
        Box("Keys").Text="<需要更简短的名字>";
        Assert(await Result()=="Armory"&&changed&&panel.Get<Button>("RejectOptions").IsVisible,
          "Direct: panel sends rejection with the next explicit submission, even a scalar can be rejected");
      }finally{Box("Keys").Clear();client.TestCodex=previous;}
    }
  }
}
#endif
