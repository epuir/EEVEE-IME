using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace EeveeIme {
  // The command body is always separate from optional window context.
  internal static partial class Writing {
    internal const int Limit=200000,PacketLimit=Limit+4096,DraftLimit=720;
    // Legacy previews and short candidate fields retain the old result budget.
    internal const int ResultLimit=1850;
    internal static bool TryParse(string wire,out string prompt,out string spelling,out bool full,bool multiline=false,bool nativeText=false)=>
      TryParse(wire,out prompt,out spelling,out full,out _,multiline,nativeText);
    internal static bool TryParse(string wire,out string prompt,out string spelling,out bool full,out int insertion,bool multiline,bool nativeText){
      prompt=spelling="";full=false;insertion=0;
      var fields=wire.Split('\t');
      if(fields.Length!=4||fields[0]!="i"||fields[3]!="s"&&fields[3]!="f")return false;
      // In native commands only, one form feed marks unresolved pinyin
      // inside the draft. Strip it before decoding, history or model calls.
      int slot=fields[1].IndexOf('\f');
      if(slot>=0){
        if(!nativeText||fields[2].Length==0||slot==fields[1].Length-1)return false;
        fields[1]=fields[1].Remove(slot,1);
        if(slot>0&&(char.IsSurrogatePair(fields[1],slot-1)||fields[1][slot-1]=='\r'&&fields[1][slot]=='\n'))return false;
      }
      if(fields[1].Length+fields[2].Length>Limit||fields[1].Any(c=>char.IsControl(c)&&!(multiline&&c=='\n')&&!(nativeText&&(c=='\v'||c=='\r'||c=='\n')))||fields[2].Length>76||
          fields[2].Any(c=>(c<'a'||c>'z')&&c!='\''))return false;
      prompt=nativeText?fields[1].Replace('\v','\t'):fields[1].Trim();spelling=fields[2];full=fields[3]=="f";
      insertion=slot<0?prompt.Length:slot;
      return !string.IsNullOrWhiteSpace(prompt)||spelling.Length>0;
    }
    internal static string Format(string text,string prompt="",bool longText=false){
      text=(text??"").Replace("\r\n","\n").Replace('\r','\n').Replace('\t',' ').Trim();
      if(!Analyze(prompt))text=PlainBody(text,prompt);
      else if(IsQuestionEcho(prompt,text))throw new InvalidOperationException("模型只复述了问题，未返回答案，请重试");
      if(text.Length==0||text.Any(c=>char.IsControl(c)&&c!='\n'))
        throw new InvalidOperationException("没有生成可用内容，请修改指令后再试。");
      if(text.Length>(longText?Limit:ResultLimit))throw new InvalidOperationException("结果太长，请在指令中指定更短的篇幅。");
      return text;
    }
  }

  internal partial class PanelApp {
    static string NavigationQuestion(string answer,string prompt){
      try{
        var question=CommandField.Clarification(FieldKind.Address,answer);
        if(question==null||question.Equals("NONE",StringComparison.OrdinalIgnoreCase)||question.Contains("://")||
          DialogueBook.IsSensitive(question)||Writing.IsQuestionEcho(prompt,question))return null;
        return question;
      }catch(InvalidOperationException){return null;}
    }

    volatile bool terminalTeams;
#if CHECK
    internal TerminalTeam.Ask TestTeamAsk;
#endif
    async Task<string> GenerateCommand(WritingRequest request,CancellationToken ct){
      using var activity=Commands.Enter();
      if(activity==null)return "!\t输入法正在更新，请重新打开指令";
      var writer=profile;
      var invalid=request.Validate(writer);
      if(invalid!=null)return invalid;
      var turn=new CommandTurn(this,request,writer,ct);
      var result=await turn.Run().ConfigureAwait(false);
      return result==CommandToolSession.Selected&&request.ToolSession!=null?
        await request.ToolSession.Execute(ct).ConfigureAwait(false):result;
    }
#if CHECK
    internal Func<string,string,CancellationToken,bool> TestTaskRead;
    internal Func<string,GitIdentity.Choice[],CancellationToken,string> TestAuthor;
    internal Func<string,string,CancellationToken,Task<string>> TestWriter;
    internal PublicSearch LastLookup=>service.TestSearch;
    internal PublicSearch LastNavigation=>service.TestNavigation;
#endif

    static ScrollViewer FindScroll(DependencyObject parent){
      if(parent is ScrollViewer scroller)return scroller;
      for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){
        var found=FindScroll(VisualTreeHelper.GetChild(parent,i));
        if(found!=null)return found;
      }
      return null;
    }
    string panelParent="",panelTurn="",panelQuestion="";
    bool panelAsking;
    int panelParentChoice;
    PageActions panelPages;
    void SetPanelTurn(string id="",string app=null,string owner=null,bool asking=false){
      panelTurn=id;panelAsking=asking;
      bool available=id.Length>0&&!asking;
      Show("Follow",available);Show("RejectOptions",available);
      panelPages=available?ActionsForPage(id,app,owner):null;
      Show("BuildPage",panelPages!=null);Show("StitchPages",panelPages!=null);
    }
    void RunPanelPage(Func<string> action){
      if(closing||transferring||busy||!WritingMode||action==null||!Window.IsVisible||currentPage!="Compose")return;
      var result=action();
      if(result!="ok")Label("ModelTip").Text=result.Substring(2);
    }
    void ContinuePanel(bool reject=false){
      if(panelTurn.Length==0||!WritingMode||busy)return;
      panelParent=panelTurn;
      panelParentChoice=reject?-1:choices.Items.Count>1?choices.SelectedIndex+1:0;
      panelQuestion=reject?"你更想要什么样的？补充一句，换个方向。":panelAsking?(Selected()??""):"";
      keys.Text="<";keys.CaretIndex=1;FocusKeys();
    }
    bool WritingMode=>(panelCommand||Shortcuts.Code("Command")==0x4bc)&&keys.Text.TrimStart().StartsWith("<",StringComparison.Ordinal);
    // A launch ticket is only for explicit insertion into a terminal.
    // The displayed and copied value is always Candidate.Text.
    internal static string PanelInsertion(Native.Target origin,Candidate item){
      if(origin==null||item==null)return null;
      if(item.TaskLaunch!=null&&TerminalCommand.Host(origin.App,origin.Field)==null)return null;
      var text=item.TaskLaunch??item.Text;
      return Native.CanInsert(origin,text,item.ConsoleCode)?text:null;
    }
    string WritingAction(Candidate item){
      if(embeddedDraft)return "填入指令";
      if(panelAsking)return "回答问题";
      bool task=item.TaskLaunch!=null;
      if(PanelInsertion(target,item)==null)return task?"复制原命令":"复制结果";
      return task?"填入启动命令":"填入原窗口";
    }
    const string TaskInsertHint="复制保留原命令。确认只填入启动命令，回到终端后按回车运行。";
    Candidate WritingCandidate(CommandChoice option,int i)=>new Candidate{
      Number=(i+1).ToString(),Text=option.Value,Intro=option.Intro,Kind=option.Label.Length>0?option.Label:profile.Name()};
    string WritingOptionsHint(int count,string scope)=>
      (ClickList?(target==null?"单击复制，":"单击填入，"):"")+"按 "+ChoiceKeys.Labels("Pick",Math.Min(count,CommandChoice.PageSize))+" 选择"+(count>CommandChoice.PageSize?"，↑↓ 浏览 "+count+" 项":"")+"，"+KeyHint("DraftEnter")+" 确认 · "+scope;
    async Task AppendWritingChoices(Discussion chat,string scope,CancellationToken ct){
      if(chat?.Refill==null)return;
      var list=(ObservableCollection<Candidate>)choices.ItemsSource;
      var tip=Label("ModelTip");
      string previous=tip.Text;
      busy=false;
      tip.Text="可直接选择，正在补充候选…";
      var update=await Task.Run(()=>chat.MoreChoices(ct),ct);
      if(ct.IsCancellationRequested||closing||transferring||currentPage!="Compose"||!WritingMode||
         !ReferenceEquals(choices.ItemsSource,list))return;
      tip.Text=previous;
      var rows=chat.Options;
      if(update==null||rows==null||rows.Length<=list.Count||
         !list.Select(x=>x.Text).SequenceEqual(rows.Take(list.Count).Select(x=>x.Value)))return;
      // Keep the selected item, keyboard focus and scroll position intact.
      for(int i=list.Count;i<rows.Length;i++)list.Add(WritingCandidate(rows[i],i));
      EnablePanelChoiceClick(verifiedLinks:chat.ChoosingLink);
      Label("Caption").Text=chat.ChoosingLink?"选择网址":"选择答案";
      tip.Text=WritingOptionsHint(list.Count,scope);
    }
    async Task RefreshWriting(string raw,CancellationToken ct,bool submitted){
      choices.ItemsSource=null;busy=false;choices.IsHitTestVisible=false;
      Show("Pager",false);Show("Edit",false);Show("Expand",false);
      Show("PanelEffortRun",false);Show("PanelEffortPicker",profile.HasCommandPicker);
      if(target?.Embedded!=null){
        Show("PanelEffortPicker",false);ClearPanelPictures();
        if(!submitted&&await EmbeddedSpelling(raw,ct))return;
        await RefreshEmbeddedWriting(raw,ct,submitted);return;
      }
      Label("Caption").Text=(panelQuestion.Length>0?"回答问题":panelParent.Length>0?"继续追问":"AI 指令")+" · "+profile.Name();
      var origin=target;
      var selectedProvider=profile;
      UpdatePanelPictures();
      bool attach=PanelWithShot;
      bool terminalAware=terminalContext&&!terminalPreview&&profile.ContextEnabled&&origin!=null&&TerminalCommand.Host(origin.App,origin.Field)!=null;
      string generate="按 "+KeyHint("Generate")+" ";
      Label("ModelTip").Text=origin?.Field==FieldKind.Address?
        (profile.Has(ModelFeatures.NativeSearch)?"网址模式 · 不截图，单击填入后按回车访问。":"网址模式 · "+profile.Name()+" 提取搜索词，必应检索，再由所选模型筛选。不截图。"):attach?
        profile.ExplicitReader?generate+"整窗截图由 "+ProviderSettings.VisionLabel(profile)+" 识别，交给 "+profile.Name()+" 回答。":
        profile.UsesDefaultReader?generate+"发送整窗截图，"+profile.ReaderTitle+" 识图后由 "+profile.DisplayModel+" 回答，分两次计费。"+KeyHint("Cancel")+" 取消。":
        generate+"向 "+profile.Name()+" 发送指令、原应用的完整窗口截图和应用名。"+KeyHint("Cancel")+" 取消。":
        generate+"开始纯文字创作，"+KeyHint("Cancel")+" 清空，"+KeyHint("Literal")+" 保留原文。";
      if(terminalAware)Label("ModelTip").Text="问报错时向 "+profile.Name()+" 发送当前终端文本，最多 100 行。"+
        (attach?"读不到时附整窗截图。":"不附截图。");
      if(panelQuestion.Length>0)Label("ModelTip").Text=generate+(attach?"附新截图继续 · ":"继续 · ")+panelQuestion;
      if(panelPictures.Count>0)Label("ModelTip").Text=generate+"向 "+(profile.ExplicitReader?ProviderSettings.VisionLabel(profile)+" → "+profile.Name():profile.UsesDefaultReader?profile.Name()+"（"+profile.ReaderTitle+" 识图 → "+profile.DisplayModel+" 回答）":profile.Name())+" 发送 "+panelPictures.Count+" 张图片"+
        (attach?"和原窗口截图。":"，不附整窗截图。")+panelQuestion;
      bool toolField=panelPictures.Count==0&&panelParent.Length==0&&panelQuestion.Length==0&&
        CommandToolSession.Allowed(origin?.App,origin?.Field??FieldKind.Text);
      if(!raw.EndsWith(">",StringComparison.Ordinal)){
        if(toolField&&raw.Length>1&&raw.Length<=97&&StickerCommand.TryParse(raw.Substring(1),out var topic)){
          Label("ModelTip").Text=topic==null?
            (attach?generate+"用 "+(profile.ExplicitReader?ProviderSettings.VisionLabel(profile):profile.UsesDefaultReader?profile.ReaderTitle:profile.Name())+
              " 识别整窗截图，表情服务只收到通用词。":generate+"推荐常用表情，不截图。"):
            topic.Length==0?generate+"查看本机收藏。":generate+"仅搜索表情关键词，不截图。";
        }
        return;
      }
      if(readingPictures){Label("ModelTip").Text="图片读取完成后，请再次生成。";return;}
      if(!submitted){Label("ModelTip").Text=generate+"才会再次生成。";return;}
      string prompt=raw.Substring(1,raw.Length-2).Trim();
      if(prompt.Length==0&&panelPictures.Count==0){Label("ModelTip").Text="请在 < > 中输入一条指令。";return;}
      if(toolField&&StickerCommand.TryParse(prompt,out var keyword)){
        if(keyword?.Length>0&&!StickerCommand.Safe(keyword)){Label("ModelTip").Text=StickerCommand.Hint;return;}
        var source=keyword==null&&attach&&commandTarget==origin?WindowShot.ForPanel(origin,hwnd):null;
        panelStickers=OpenStickers(keyword);
        await PanelStickerAction("find",ct,source,source!=null?selectedProvider:null);
        return;
      }
      busy=true;
      UpdatePanelPictures();
      Label("Caption").Text=origin?.Field==FieldKind.Address?profile.Name()+" 正在查证网址…":attach&&profile.UsesDefaultReader?profile.Name()+" · "+profile.ReaderTitle+" 识图 → "+profile.DisplayModel+" 回答…":profile.Name()+(attach?" 正在结合窗口截图处理…":" 正在处理指令…");
      var chat=new Discussion{CanChoose=true,CanDescribe=true,PagedChoices=true,StreamChoices=true,
        ScriptChoices=true,InteractiveApi=true,ParentChoice=panelParentChoice};
      if(profile.Configured&&panelPictures.Count>0)chat.Pictures=panelPictures.ToArray();
      if(manualPictures)PictureShot.IsChecked=false;
      var timer=profile.HasCommandPicker?StartPanelEffort(chat,ct):null;
      try{
        await Task.Delay(180,ct);
        if(profile!=selectedProvider){
          Label("ModelTip").Text="模型已变化，请重新发送指令。";return;
        }
        if(engine!=null&&prompt.Length>0&&prompt.Length<=76&&prompt.All(c=>c>='a'&&c<='z')){
          var command=engine.CommandReading(prompt,"",full,ct);
          if(command!=null)prompt=command.Text;
        }
        bool readTerminal=terminalAware&&TerminalContext.Requested(prompt,null,panelPictures.Count>0,out _);
        bool tabular=profile.ContextEnabled&&origin!=null&&SheetCommand.Intent(origin.App,origin.Field,prompt)!=null&&
          (!string.Equals(origin.App,"wps.exe",StringComparison.OrdinalIgnoreCase)||SheetTarget.IsSheetHost(origin));
        bool editor=profile.ContextEnabled&&origin?.Field==FieldKind.Text;
        bool blender=editor&&BlenderCommand.Host(origin.App);
        var frame=(attach||readTerminal||tabular||editor)&&commandTarget==origin?WindowShot.ForPanel(origin,hwnd,tabular,blender):null;
        if(blender&&frame==null){
          Label("ModelTip").Text="原 Blender 窗口已变化，请从文本编辑器重新唤起面板。";return;
        }
        if(tabular&&frame==null){
          Label("Caption").Text="AI 指令";
          Label("ModelTip").Text="原表格已切换，请选中目标单元格后重新唤起面板。";return;
        }
        var shot=attach?frame:null;
        if(readTerminal){
          if(frame==null){
            Label("Caption").Text="AI 指令";
            Label("ModelTip").Text="原终端已切换，请从目标终端重新唤起面板。";return;
          }
          Label("Caption").Text="正在读取当前终端…";
        }
        if(attach&&shot==null){
          Label("Caption").Text="AI 指令";
          Label("ModelTip").Text="无法核对原窗口，未发送。请从目标应用重新唤起面板。";return;
        }
        string app=origin==null?AppScope.Panel:origin.App;
        string owner=profile.Configured?(origin?.DialogueField!=null?origin.Process.ToString():"panel"):null;
        ObservableCollection<Candidate> live=null;
        bool receiving=true;
        if(origin?.Field==FieldKind.Address)chat.Progress=(packet,rows)=>{
          Window.Dispatcher.Invoke(()=>{
            if(!receiving||ct.IsCancellationRequested||closing||transferring||currentPage!="Compose"||
               !WritingMode||target!=origin)return;
            if(live==null){
              SetPanelTurn(packet.Split(new[]{'\t'},4)[1],app,owner);
              choices.ItemsSource=live=new ObservableCollection<Candidate>();
              Label("Caption").Text="选择网址";
              Label("ModelTip").Text="可直接选择，正在补充网址…";
            }
            if(!ReferenceEquals(choices.ItemsSource,live))return;
            for(int i=live.Count;i<rows.Length;i++)live.Add(WritingCandidate(rows[i],i));
            if(choices.SelectedIndex<0)choices.SelectedIndex=0;
            choices.IsHitTestVisible=true;busy=false;
            B("Confirm").IsEnabled=B("Copy").IsEnabled=true;
            EnablePanelChoiceClick(verifiedLinks:true);
          });
        };
        if(profile.Configured&&Window.IsVisible){
          var point=Window.PointToScreen(new Point(Window.ActualWidth/2,Window.ActualHeight/2));
          chat.Anchor=new System.Drawing.Point((int)point.X,(int)point.Y);
        }
        var submission=new TerminalSubmission{Interactive=true,EffectChoices=true,TeamProgress=status=>Window.Dispatcher.BeginInvoke(new Action(()=>{
          if(receiving&&!ct.IsCancellationRequested&&!closing&&currentPage=="Compose"&&target==origin&&WritingMode)
            Label("Caption").Text=status;
        }))};
        var toolSession=toolField?CreateToolSession(()=>!closing&&!transferring&&!ct.IsCancellationRequested&&
          currentPage=="Compose"&&target==origin&&profile==selectedProvider):null;
        var result=await GenerateCommand(new WritingRequest{
          ToolSession=toolSession,
          Shot=shot,PanelOrigin=attach||readTerminal?origin:null,AppName=app,Parent=panelParent,Owner=owner,
          Field=origin?.Field??FieldKind.Text,FieldKey=origin==null?AppScope.Panel:origin.DialogueField,Chat=chat,
          AllowSites=origin?.Field==FieldKind.Address&&Native.SiteWindow(origin),JsClient=true,ConsoleFocus=origin?.CocosConsole,
          DirectText=prompt,Submission=submission,TerminalOrigin=readTerminal?frame:null,SheetOrigin=tabular?frame:null,
          EditorOrigin=editor?frame:null,ExpectedProvider=selectedProvider
        },ct);
        receiving=false;
        if(ct.IsCancellationRequested||closing||!WritingMode||currentPage!="Compose")return;
        if(result==CommandToolSession.ImagesReady&&toolSession?.Images!=null){
          if(!toolSession.Current())return;
          timer?.Stop();
          panelStickers=toolSession.Images;
          await PanelStickerAction("find",ct,toolCurrent:toolSession.Current);
          return;
        }
        if(live!=null){
          if(!ReferenceEquals(choices.ItemsSource,live)||transferring||target!=origin)return;
          string status=result.Split(new[]{'\t'},4).ElementAtOrDefault(2)??"网址";
          Label("ModelTip").Text=WritingOptionsHint(live.Count,status);
          await AppendWritingChoices(chat,status,ct);
          return;
        }
        result=await DeliverChat(chat,result,ct);
        if(ct.IsCancellationRequested||closing||!WritingMode||currentPage!="Compose")return;
        if(result==Discussion.Opened){keys.Clear();return;}
        bool script=result.StartsWith(CocosConsole.Wire,StringComparison.Ordinal);
        bool visual=submission.EffectPacket&&result.StartsWith(TerminalSubmission.EffectWire,StringComparison.Ordinal);
        if((visual||script||CommandChoice.IsPacket(result))&&chat.Options!=null){
          var header=result.Split(new[]{'\t'},4);
          SetPanelTurn(header[1],app,owner);
          var candidates=new ObservableCollection<Candidate>(chat.Options.Select(WritingCandidate));
          if(submission.Launchers!=null){
            if(candidates.Count!=submission.Launchers.Length){
              Label("ModelTip").Text="终端任务与候选数量不符，请重新生成";return;
            }
            for(int i=0;i<candidates.Count;i++)candidates[i].TaskLaunch=submission.Launchers[i];
            B("Copy").Content="复制原命令";
          }
          if(script)foreach(var candidate in candidates)candidate.ConsoleCode=true;
          choices.ItemsSource=candidates;
          choices.SelectedIndex=0;choices.IsHitTestVisible=true;
          B("Confirm").IsEnabled=B("Copy").IsEnabled=true;
          if(submission.Launchers!=null){
            if(visual)EnablePanelChoiceClick(effectChoices:true);
            Label("Caption").Text=visual?"选择特效脚本":"选择终端任务";
            Label("ModelTip").Text=visual?"单击填入启动命令，回到终端后按回车运行。复制保留原脚本。":TaskInsertHint;
            return;
          }
          if(!script)EnablePanelChoiceClick(verifiedLinks:chat.ChoosingLink);
          Label("Caption").Text=script?"选择 JS 命令":chat.ChoosingLink?"选择网址":"选择答案";
          Label("ModelTip").Text=WritingOptionsHint(chat.Options.Length,header[2]);
          await AppendWritingChoices(chat,header[2],ct);
          return;
        }
        string text=result.Substring(2);
        bool asking=result.StartsWith("?@\t",StringComparison.Ordinal);
        if(!asking&&result[0]!='+'){
          Label("Caption").Text="AI 指令";
          Label("ModelTip").Text=text;return;
        }
        string shared="";
        if(asking||result.StartsWith("+@\t",StringComparison.Ordinal)){
          var values=result.Split(new[]{'\t'},4);
          if(values.Length!=4||!Guid.TryParseExact(values[1],"N",out _)||values[3].Length==0){
            Label("ModelTip").Text="指令响应无效，请重试";return;
          }
          SetPanelTurn(values[1],app,owner,asking);shared=values[2];text=values[3];
        }
        if(submission.Launchers!=null&&(submission.Launchers.Length!=1||asking)){
          Label("ModelTip").Text="终端任务与候选不符，请重新生成";return;
        }
        var item=new Candidate{Number="1",Kind=submission.Launchers!=null?"终端任务":profile.Name()+" 创作",Text=text,TaskLaunch=submission.Launchers?.Single()};
        choices.ItemsSource=new ObservableCollection<Candidate>{item};choices.SelectedIndex=0;choices.IsHitTestVisible=true;
        B("Confirm").IsEnabled=B("Copy").IsEnabled=true;
        if(asking){
          B("Confirm").Content="回答问题";
          Label("Caption").Text="请补充";
          Label("ModelTip").Text=shared+" · "+KeyHint("DraftEnter")+" 回答";
          return;
        }
        if(item.TaskLaunch!=null){
          B("Copy").Content="复制原命令";
          Label("Caption").Text="终端任务预览"+(chat.Image?" · 已附整窗截图":"");
          Label("ModelTip").Text=TaskInsertHint;
          return;
        }
        if(origin?.Field==FieldKind.Address&&PublicSearch.PublicUrl(text)){
          EnablePanelChoiceClick(verifiedLinks:true);
          Label("Caption").Text="选择网址";
          Label("ModelTip").Text="单击填入原地址栏，回到浏览器后按回车访问。";return;
        }
        Label("Caption").Text=(origin?.Field==FieldKind.Address?"网址预览":"结果预览")+(chat.Image?" · 已附整窗截图":"");
        Label("ModelTip").Text=shared.Length>0?shared+" · 可继续追问":
          KeyHint("DraftEnter")+(PanelInsertion(target,item)!=null?" 填入原窗口，":" 复制结果并保留换行，")+KeyHint("Cancel")+" 取消。";
        await AppendWritingChoices(chat,shared,ct);
      }catch(OperationCanceledException){}
       finally{
         timer?.Stop();
         if(!ct.IsCancellationRequested){
           busy=false;
           UpdatePanelPictures();
           Show("PanelEffortRun",false);
           Show("PanelEffortPicker",panelStickers==null&&profile.HasCommandPicker&&chat!=null&&choices.Items.Count==0&&WritingMode);
         }
       }
    }
  }
}
