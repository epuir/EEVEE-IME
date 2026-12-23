using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace EeveeIme {
  internal sealed class ProjectLink {
    public string Path;
    public bool Folder;
    internal string Source {
      get{
        string leaf=System.IO.Path.GetFileName(Path);
        if(!Folder)return leaf;
        string parent=System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(Path));
        if(string.IsNullOrEmpty(parent)||parent.Length>24||parent.Equals(Environment.UserName,StringComparison.OrdinalIgnoreCase)||ProjectDocuments.Sensitive(parent))return leaf;
        return parent+"/"+leaf;
      }
    }
    public override string ToString()=>(Folder?"文件夹  ":"文件  ")+Source;
  }

  // Cache paths only. Read bounded excerpts on a worker at request time.
  // The Codex worker has no tools or permission to browse arbitrary files.
  internal sealed partial class ProjectContext {
    readonly ProjectLink[] links;
    // A repository scan must not stall typing or hand a large catalog to fast completion.
    sealed class Catalog {
      internal readonly SemaphoreSlim Gate=new SemaphoreSlim(1,1);
      internal DateTime Next;
      internal Item[] Files,Assets;
      internal Dictionary<string,ArtMeta> Meta;
    }
    readonly Catalog quick=new Catalog(),analysis=new Catalog();
    sealed class Item {
      internal string Path,Name,Source;
      internal ProjectLink Root;
      internal bool Explicit,NameOnly;
      internal DateTime Updated;
    }
    sealed class Excerpt {
      internal int Rank;
      internal string Text,Name,Source;
      internal ProjectLink Root;
    }
    internal ProjectContext(IEnumerable<ProjectLink> files){links=files.ToArray();}
    internal string[] SourceLabels=>links.Select(l=>l.Source).ToArray();
    static string[] Terms(string value){
      var terms=new List<string>();
      foreach(Match m in Regex.Matches(value??"",@"[a-zA-Z][a-zA-Z0-9_]{2,}|[\u3400-\u9fff]{2,}")){
        string s=m.Value;
        if(s[0]<128)terms.Add(s);
        else for(int n=3;n>=2;n--)for(int i=0;i+n<=s.Length;i++)terms.Add(s.Substring(i,n));
      }
      return terms.Distinct(StringComparer.OrdinalIgnoreCase).Take(32).ToArray();
    }
    static int Relevance(string value,string[] terms){
      int total=0;
      foreach(string token in terms)if(value.IndexOf(token,StringComparison.OrdinalIgnoreCase)>=0)total+=Math.Min(8,token.Length);
      return total;
    }
    // Binary assets are useful for verifying presence and commit evidence.
    // Their bytes are never read, and text search and typing ignore them.
    static readonly HashSet<string> assetKinds=new HashSet<string>(
      ".bin .dbbin .skel .atlas .png .jpg .jpeg .webp .gif .plist .mp4 .mp3 .wav .ogg .ttf .fnt .pac .anim .mtl .material .effect .spriteatlas .asset .tga .psd .bmp .fbx .gltf .glb .pvr .webm .otf .tex".Split(' '),
      StringComparer.OrdinalIgnoreCase);
    Item[] Find(CancellationToken ct,bool deep){
      var catalog=deep?analysis:quick;
      if(catalog.Files!=null&&DateTime.UtcNow<catalog.Next)return catalog.Files;
      var found=new Dictionary<string,Item>(StringComparer.OrdinalIgnoreCase);
      var assets=new List<Item>();
      var metadata=deep?new Dictionary<string,ArtMeta>(StringComparer.OrdinalIgnoreCase):null;
      // A large first repository must never consume the other roots' budgets.
      foreach(var link in links.OrderBy(l=>l.Folder)){
        string label=link.Source;
        if(!ProjectDocuments.Local(link.Path,link.Folder))continue;
        int before=found.Count,assetStart=assets.Count;
        void Add(FileInfo f,string name,bool direct){
          if(deep&&link.Folder&&f.Extension.Equals(".meta",StringComparison.OrdinalIgnoreCase)){
            // Remember only the file stamp. Sidecars stay out of document search.
            string asset=f.FullName.Substring(0,f.FullName.Length-5);
            if(catalog.Meta!=null&&catalog.Meta.TryGetValue(asset,out var saved)&&saved.Unchanged(f))metadata[asset]=saved;
            else metadata[asset]=new ArtMeta(f);
            return;
          }
          if(!ProjectDocuments.Supported(f.Name)){
            if(deep&&link.Folder&&assets.Count-assetStart<120000&&assetKinds.Contains(f.Extension)&&!ProjectDocuments.Sensitive(f.Name))
              assets.Add(new Item{Path=f.FullName,Name=name,NameOnly=true,Updated=f.LastWriteTimeUtc,Root=link,Source=label});
            return;
          }
          if(found.ContainsKey(f.FullName)||ProjectDocuments.Sensitive(f.Name))return;
          found[f.FullName]=new Item{Path=f.FullName,Name=name,Explicit=direct,Updated=f.LastWriteTimeUtc,Root=link,Source=label};
        }
        if(!link.Folder){
          try{var file=new FileInfo(link.Path);Add(file,file.Name,true);}
          catch(IOException){}catch(UnauthorizedAccessException){}
          continue;
        }
        var dirs=new Queue<Tuple<DirectoryInfo,int>>();
        dirs.Enqueue(Tuple.Create(new DirectoryInfo(link.Path),0));
        int inspected=0,limit=deep?60000:2200,visits=deep?320000:14000;
        while(dirs.Count>0&&found.Count-before<limit&&inspected<visits){
          ct.ThrowIfCancellationRequested();
          var info=dirs.Dequeue();
          try{
            info.Item1.Refresh();
            if(!info.Item1.Exists||(info.Item1.Attributes&FileAttributes.ReparsePoint)!=0)continue;
            foreach(var entry in info.Item1.EnumerateFileSystemInfos()){
              if(++inspected>visits||found.Count-before>=limit)break;
              ct.ThrowIfCancellationRequested();
              if(entry.FullName.Length>255||ProjectDocuments.Skip(entry.Name)||
                 (entry.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline|FileAttributes.Hidden|FileAttributes.System))!=0)continue;
              if(entry is DirectoryInfo sub){
                if(info.Item2<24)dirs.Enqueue(Tuple.Create(sub,info.Item2+1));
              }else if(entry is FileInfo file)Add(file,file.FullName.Substring(link.Path.Length+1),false);
            }
          }catch(IOException){}catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}
        }
      }
      catalog.Meta=metadata;
      catalog.Assets=assets.ToArray();
      catalog.Files=found.Values.ToArray();
      catalog.Next=DateTime.UtcNow.AddSeconds(35);
      return catalog.Files;
    }
    static Excerpt Pick(Item file,string[] question,string[] task,string query,string code,Language engine,bool writing,CancellationToken ct,int analysisLength=0){
      var text=ProjectDocuments.Read(file.Path,ct);
      if(string.IsNullOrWhiteSpace(text))return null;
      int width=analysisLength>0?320:writing?560:200,score=-1,at=0;
      var lines=new List<string>();
      using(var r=new StringReader(text)){
        string s;
        while((s=r.ReadLine())!=null&&lines.Count<2500){
          ct.ThrowIfCancellationRequested();
          if(ProjectDocuments.Sensitive(s))continue;
          s=Regex.Replace(s,@"\s+"," ").Trim();if(s.Length<2)continue;
          for(int i=0;i<s.Length;i+=width){
            var line=s.Substring(i,Math.Min(width,s.Length-i));
            int n=Relevance(line,question)*5+Relevance(line,task);
            if(analysisLength>0)n+=KeyScore(line,question);
            if(engine!=null&&code.Length>=3&&engine.ContextPath(code,line)!=code)n+=45;
            if(n>score){score=n;at=lines.Count;}
            lines.Add(line);
          }
        }
      }
      if(lines.Count==0)return null;
      int limit=analysisLength>0?analysisLength:writing?3400:480;
      int first=at,last=at,used=lines[at].Length;
      for(int step=1;used<limit&&step<120;step++){
        if(at-step<0&&at+step>=lines.Count)break;
        if(at-step>=0&&used+lines[at-step].Length<limit&&first==at-step+1){
          first--;used+=lines[first].Length+1;
        }
        if(at+step<lines.Count&&used+lines[at+step].Length<limit&&last==at+step-1){
          last++;used+=lines[last].Length+1;
        }
      }
      int rank=score+Relevance(file.Name,question)*6+Relevance(file.Name,task)*2+(file.Explicit?5:0);
      if(query.IndexOf(Path.GetFileName(file.Path),StringComparison.OrdinalIgnoreCase)>=0)rank+=1000;
      // Never attach an arbitrary directory entry to unrelated ordinary typing.
      if(!writing&&rank<=(file.Explicit?5:0)&&query.Length>0)return null;
      if(rank==0&&!writing)return null;
      return new Excerpt{Source=file.Source,Root=file.Root,Name=Path.GetFileName(file.Path),Rank=rank,Text=string.Join("\n",lines.Skip(first).Take(last-first+1))};
    }
    internal Task<string> Read(string query,string title,string raw,Language engine,bool writing,CancellationToken token){
      return Task.Run(async ()=>{
        bool deep=writing&&Writing.Analyze(query);
        var gate=(deep?analysis:quick).Gate;
        await gate.WaitAsync(token).ConfigureAwait(false);
        try{
          if(deep){
            try{return AnalyzeFiles(query,title,token);}
            catch{Report=null;throw;}
          }
          var question=Terms(query);var topic=Terms(title);
          var files=Find(token,false).OrderByDescending(f=>query.IndexOf(Path.GetFileName(f.Path),StringComparison.OrdinalIgnoreCase)>=0)
            .ThenByDescending(f=>Relevance(f.Name,question)*4+Relevance(f.Name,topic)+(f.Explicit?20:0))
            .ThenByDescending(f=>f.Updated).Take(writing?18:8);
          var best=new List<Excerpt>();
          foreach(var file in files){
            token.ThrowIfCancellationRequested();
            try{
              var item=Pick(file,question,topic,query,raw??"",engine,writing,token);
              if(item!=null)best.Add(item);
            }catch(OperationCanceledException){throw;}
             catch(Exception e)when(e is IOException||e is UnauthorizedAccessException||e is InvalidDataException||
               e is System.Xml.XmlException||e is ArgumentException||e is NotSupportedException){}
          }
          var chosen=best.OrderByDescending(f=>f.Rank).Take(writing?5:2).ToArray();
          if(chosen.Length==0)return "";
          int budget=writing?9000:850;
          var excerpts=new List<object>();
          foreach(var item in chosen){
            if(budget<50)break;
            var count=Math.Min(budget,item.Text.Length);
            excerpts.Add(new{来源=item.Source,文件=item.Name,节选=item.Text.Substring(0,count)});budget-=count;
          }
          return new JavaScriptSerializer().Serialize(excerpts);
        }finally{gate.Release();}
      },token);
    }
  }

  internal sealed partial class TaskBook {
    internal const int MaxLinks=16;
    ProjectContext project;
    internal string ProjectReport{get{lock(sync)return project?.Report;}}
    internal bool Bind(string id,IEnumerable<string> paths,bool directory){
      var add=paths.Select(p=>Path.GetFullPath(p).TrimEnd('\\')).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
      if(add.Length==0||add.Any(p=>!ProjectDocuments.Local(p,directory)))return false;
      lock(sync){
        if(id==null||state.Active!=id||unreadable||closed)return false;
        var active=state.Items.Find(t=>t.Id==id);
        if(active==null)return false;
        var list=active.Files.ToList();
        foreach(string path in add)if(!list.Any(f=>string.Equals(f.Path,path,StringComparison.OrdinalIgnoreCase)))
          list.Add(new ProjectLink{Path=path,Folder=directory});
        if(list.Count>MaxLinks)return false;
        return Change(s=>{s.Items.Find(t=>t.Id==id).Files=list;s.Pinned=true;s.Latest=null;});
      }
    }
    internal bool Unbind(string id,string path){
      lock(sync){
        if(state.Active!=id||id==null)return false;
        if(!state.Items.Any(t=>t.Id==id&&t.Files.Any(f=>f.Path==path)))return false;
        if(!Change(s=>{
          var row=s.Items.Find(t=>t.Id==id);
          row.Files.RemoveAll(f=>f.Path==path);
          if(row.Files.Count==0){
            row.CommandProjects=Array.Empty<string>();
            row.GitNames.Clear();
            foreach(var item in s.Items)item.CommandProjects=item.CommandProjects.Where(x=>x!=id).ToArray();
          }
        }))return false;
      }
      Dialogues.Unbind(id);
      return true;
    }
    internal void RefreshFiles(){lock(sync){project=null;revision++;}}
  }
}
