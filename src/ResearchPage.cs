using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal sealed partial class DialogueBook {
    // Only user-authored, public address-bar questions in this exact chain.
    // Never supply an answer, a visited URL, a field value or a task snippet.
    internal string PageQuestion(string id,string app,string owner){
      if(!Guid.TryParseExact(id,"N",out _)||!CommandField.Browser(app)||string.IsNullOrEmpty(owner))return null;
      lock(io){
        var parts=new List<string>();
        // Replacing the candidate batch can repeat a question many times.
        // Count distinct adjacent questions, walking only towards older turns.
        for(int i=isolated.Count-1;i>=0&&!string.IsNullOrEmpty(id)&&parts.Count<3;i--){
          var row=isolated[i];
          if(row.Id!=id)continue;
          if(row.PageApp!=app||row.App!=owner||PublicSearch.For(row.Question,guarded:true)==null)break;
          if(parts.Count==0||parts[parts.Count-1]!=row.Question)parts.Add(row.Question);
          id=row.PageParent;
        }
        if(parts.Count==0)return null;
        parts.Reverse();
        return string.Join("\n后续要求：",parts);
      }
    }
  }

  // A generated page never enters the HTTP(S) choice protocol or site memory.
  // Only the local renderer supplies markup. The title never supplies a path.
  internal class LocalWebFile {
    internal readonly string FileName;
    readonly string html;
    readonly WebArchive saved;
    internal LocalWebFile(WebArchive archive){
      saved=archive;
      FileName=archive.FileName;
    }
    internal LocalWebFile(string folder,string content){
      html=content??throw new InvalidOperationException("没有可保存的网页");
      FileName=Path.Combine(Path.GetFullPath(folder),"WebPages",
        DateTime.Now.ToString("yyyyMMdd-HHmmss-")+Guid.NewGuid().ToString("N")+".html");
    }
    static bool Plain(string name)=>(File.GetAttributes(name)&FileAttributes.ReparsePoint)==0;
    bool LocalFolder(){
      var dir=Path.GetDirectoryName(FileName);
      return !new Uri(FileName).IsUnc&&Plain(Path.GetDirectoryName(dir))&&Plain(dir);
    }
    internal void Write(Func<bool> current,CancellationToken ct){
      void Check(){
        ct.ThrowIfCancellationRequested();
        if(!current())throw new InvalidOperationException(ModelFailure.Changed);
      }
      Check();
      var directory=Path.GetDirectoryName(FileName);
      if(new Uri(FileName).IsUnc||!Plain(Path.GetDirectoryName(directory)))throw new IOException();
      Directory.CreateDirectory(directory);
      if(!LocalFolder())throw new IOException();
      bool created=false;
      try{
        using(var file=new FileStream(FileName,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
          created=true;
          using(var writer=new StreamWriter(file,new UTF8Encoding(false,true)))writer.Write(html);
        }
        Check();
      }catch{
        if(created)try{File.Delete(FileName);}catch(IOException){}catch(UnauthorizedAccessException){}
        throw;
      }
    }
    internal bool Intact(){
      if(!LocalFolder()||!File.Exists(FileName)||!Plain(FileName))return false;
      if(saved!=null)return WebArchive.Read(Path.GetDirectoryName(Path.GetDirectoryName(FileName)),saved.Name)?.Hash==saved.Hash;
      var bytes=Encoding.UTF8.GetBytes(html);
      return new FileInfo(FileName).Length==bytes.Length&&File.ReadAllBytes(FileName).SequenceEqual(bytes);
    }
    internal void Open(){
      if(!Intact())throw new IOException();
      Process.Start(new ProcessStartInfo(FileName){UseShellExecute=true})?.Dispose();
    }
  }

  internal sealed class ResearchPage:LocalWebFile {
    internal readonly ResearchDocument Document;
    ResearchPage(string folder,ResearchDocument document):base(folder,document.Html){Document=document;}
    internal static ResearchPage Save(string folder,ResearchDocument document,Func<bool> current,CancellationToken ct){
      var page=new ResearchPage(folder,document);
      page.Write(current,ct);
      return page;
    }
  }

  internal sealed partial class ModelService {
    internal async Task<ResearchDocument> BuildResearchPage(ModelProfile writer,string topic,PageCandidate[] selected,
        Func<bool> current,CancellationToken ct){
      // A failed lookup can retry once within the original three minutes.
      // Never re-read a selection or re-submit a completed but invalid draft.
      bool open=selected.Length==0;
      using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct)){
        deadline.CancelAfter(TimeSpan.FromMinutes(3));
        for(int attempt=0;;attempt++){
          deadline.Token.ThrowIfCancellationRequested();
          if(!current())throw new InvalidOperationException(ModelFailure.Changed);
          var search=PublicSearch.ForPage(topic,selected);
          if(search==null)throw new InvalidOperationException("请先用公开的主题重新查询");
          var summaries=new HashSet<string>(StringComparer.Ordinal);
          using(var turn=CancellationTokenSource.CreateLinkedTokenSource(deadline.Token)){
            bool retry=open&&attempt==0;
            if(retry)turn.CancelAfter(TimeSpan.FromMinutes(2));
            string raw;
            try{
              raw=await SearchAttempt(writer,current,turn.Token,
                ()=>Research(writer,search,topic,selected,current,turn.Token,summaries)).ConfigureAwait(false);
            }catch(Exception ex)when(retry&&!deadline.IsCancellationRequested&&
                (ModelFailure.SearchUnavailable(ex)||ex is OperationCanceledException&&turn.IsCancellationRequested)){
              // Create fresh evidence on the next attempt. A citation from
              // the aborted search must never authenticate a later answer.
              continue;
            }
            var document=ResearchDocument.Parse(raw,search.PageSource,DateTime.Now,open?null:selected,summaries);
            deadline.Token.ThrowIfCancellationRequested();
            if(!current())throw new InvalidOperationException(ModelFailure.Changed);
            if(document==null&&!open)
              throw new InvalidOperationException("没有核对到所选网页的可用内容，未生成文件。请重新选择，或按原问题搜索。");
            if(document==null||document.SourceCount==0)
              throw new InvalidOperationException("没找到能核对来源的内容，未保存网页。可以缩小范围后再试。");
            return document;
          }
        }
      }
    }
  }

  internal partial class PanelApp {
    readonly Dictionary<string,ResearchWindow> pageWindows=new Dictionary<string,ResearchWindow>();
    static string PageWindowKey(string id,string selection)=>selection==null?id:id+"\t"+selection;
#if CHECK
    internal Action<string,Action<string>> PageTestTransport {get=>service.TestResearchTransport;set=>service.TestResearchTransport=value;}
    internal ResearchWindow TestPageWindow(string id,string selection=null)=>pageWindows.TryGetValue(PageWindowKey(id,selection),out var view)?view:null;
#endif
    internal bool CanBuildPage(string id,string appName,string owner)=>
      !closing&&profile.Configured&&taskBook.Dialogues.PageQuestion(id,appName,owner)!=null;
    internal string StartPage(string id,string appName,string owner,string selection=null){
      var writer=profile;
      var log=taskBook.Dialogues;
      string topic=log.PageQuestion(id,appName,owner);
      if(closing||!writer.Configured||topic==null)return "!\t请在普通浏览器地址栏重新发起公开查询";
      // Freeze the displayed list. A later batch cannot broaden a selection.
      PageCandidate[] Options()=>selection==null?log.PageOptions(id,appName,owner):log.ChosenPages(id,appName,owner,selection);
      var options=Options();
      if(options==null)return InvalidPageSelection;
      var key=PageWindowKey(id,selection);
      if(pageWindows.TryGetValue(key,out var active)){
        active.WindowState=System.Windows.WindowState.Normal;
        active.Activate();
        return "ok";
      }
      var folder=settingsFolder;
      async Task<ResearchPage> Build(PageCandidate[] choices,CancellationToken ct){
        var selected=choices.ToArray();
        bool Current(){
          if(closing||profile!=writer||taskBook.Dialogues!=log||log.PageQuestion(id,appName,owner)!=topic)return false;
          var current=Options();
          return current!=null&&selected.All(c=>options.Contains(c)&&current.Any(o=>o.Url==c.Url));
        }
        var document=await service.BuildResearchPage(writer,topic,selected,Current,ct).ConfigureAwait(false);
        return ResearchPage.Save(folder,document,Current,ct);
      }
      try{
        var window=new ResearchWindow(topic,options,Build,TrackWebsite,OpenWebsites);
        window.Closed+=(s,e)=>{
          pageWindows.Remove(key);
          if(!InDiscussion)LastDiscussionClosed?.Invoke();
        };
        pageWindows.Add(key,window);
        window.Show();
        window.Begin();
        return "ok";
      }catch{
        if(pageWindows.TryGetValue(key,out var view))view.Close();
        pageWindows.Remove(key);
        return "!\t未能打开网页制作窗口，请重试";
      }
    }
  }
}
