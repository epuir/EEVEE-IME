using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal sealed partial class ProjectContext {
    internal sealed partial class Agent {
      sealed partial class ProjectState {
        internal readonly Dictionary<string,ProjectGit.Entry> Commits=new Dictionary<string,ProjectGit.Entry>();
        internal readonly Dictionary<string,HashSet<string>> Exposed=new Dictionary<string,HashSet<string>>();
        internal readonly Dictionary<string,string> Resolutions=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        internal List<ProjectGit.Entry> History;
        internal string[] Unavailable;
      }
      string exe;
      void Index(CancellationToken ct){
        if(scope.History!=null)return;
        exe=ProjectGit.Executable();
        if(exe==null)throw new BadInput("本机未找到 Git");
        var roots=project.links.Where(l=>l.Folder).ToArray();
        var groups=new List<ProjectGit.Entry>[roots.Length];
        Parallel.For(0,roots.Length,new ParallelOptions{CancellationToken=ct,MaxDegreeOfParallelism=4},i=>{
          try{
            var tips=ProjectGit.Tips(exe,roots[i],ct);
            if(tips!=null)groups[i]=ProjectGit.Index(exe,roots[i],tips,new GitBranches.Scope(),ct);
          }catch(Exception e)when(Expected(e)||e is System.ComponentModel.Win32Exception){}
        });
        scope.Unavailable=roots.Where((r,i)=>groups[i]==null).Select(r=>Source(r)).ToArray();
        if(!groups.Any(g=>g!=null))throw new BadInput("没有可读的已绑定 Git 仓库根目录");
        scope.History=groups.Where(g=>g!=null).SelectMany(g=>g).OrderByDescending(e=>e.Authored).ToList();
      }
      string Author(string input,List<ProjectGit.Entry> entries,CancellationToken ct){
        if(input=="")return "";
        string key=BindingKey(input);
        string cacheKey=key??input;
        if(scope.Resolutions.TryGetValue(cacheKey,out var resolved))return resolved;
        var task=SelectedProject??fixedTask;
        bool canRemember=false;
        var binding=key==null?null:bindingStore.FindBinding(task,key,out canRemember);
        var people=entries.Select(e=>e.Author).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        string resolvedName=GitIdentity.Resolve(input,people,out var method,out var reason);
        // A source filter may exclude this author. Never silently switch to a
        // namesake or overwrite a project-wide binding on a partial lookup.
        string account=binding?.Account??contact?.Reuse(input,people)??resolvedName;
        bool picked=false;
        if(binding!=null&&!scope.History.Any(e=>e.Author.Equals(binding.Account,StringComparison.OrdinalIgnoreCase)))
          throw new BadInput("项目中绑定的 Git 账号在本次可读历史里没有记录。请检查仓库范围或在项目资料中改绑，不得改查他人。");
        if(account==null&&choose!=null){
          var choices=GitIdentity.Choices(input,entries);
          if(choices.Length>0){
            bool persist=canRemember&&GitBinding.From(key,choices[0].Author).Valid();
            BindingNotice=persist?task.Title+" · "+GitBinding.From(key,"").Display:null;
            try{account=choose(input,choices,ct);}finally{BindingNotice=null;}
            picked=true;
            ct.ThrowIfCancellationRequested();
            if(account==null||!people.Contains(account))throw new OperationCanceledException("已取消选择");
            if(persist&&!bindingStore.EditBinding(task.Id,null,GitBinding.From(key,account),task))
              throw new BadInput("未保存作者绑定，请在项目资料中检查同名记录或重新打开指令。");
          }
        }
        if(account==null)throw new BadInput(reason+"。不要自行更换或去掉指定作者。");
        contact?.Bind(input,account,picked||binding!=null);
        return scope.Resolutions[cacheKey]=account;
      }
      static string Date(Args a,string field){
        string value=a.Get(field);
        if(value!=""&&!DateTime.TryParseExact(value,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var unused))
          throw new BadInput("日期请用 yyyy-MM-dd");
        return value;
      }
      string Register(ProjectGit.Entry e){
        var id=scope.Commits.FirstOrDefault(p=>p.Value.Root==e.Root&&p.Value.Id==e.Id).Key;
        if(id==null){id=Handle("c",scope.Commits.Count+1);scope.Commits[id]=e;scope.Exposed[id]=new HashSet<string>(StringComparer.Ordinal);}
        return id;
      }
      // Some Git prefixes are all digits and would suppress the whole turn
      // as a possible phone/account number. Only abbreviate verified Git IDs.
      internal static string ShortCommit(string id){
        string prefix=id.Substring(0,12);
        return DialogueBook.IsSensitive(prefix)?prefix.Substring(0,10):prefix;
      }
      object Describe(ProjectGit.Entry e,string file,string branch,int start,int size){
        var id=Register(e);
        var names=e.Names.Where(n=>Has(n,file)).OrderByDescending(n=>GitFileEvidence.Has(n,file)).ToList();
        var listed=names.Skip(start).Take(size).ToArray();
        scope.Exposed[id].UnionWith(listed);
        string sha=ShortCommit(e.Id);
        Note(e.Source,sha+" "+string.Join(", ",listed.Take(2).Select(n=>System.IO.Path.GetFileName(n))));
        return new{source=Source(e.Root),label=e.Source,commit=id,sha,author=e.Author,
          authorDate=e.Date,committed=e.Committed,title=e.Title,branches=e.Branches.Summary(),
          branchContains=branch.Length==0?null:e.Branches.Includes(branch),files=listed,
          filesNext=start+listed.Length<names.Count?(int?)(start+listed.Length):null,filesMayBeLimited=e.Names.Length>=400};
      }
      object Log(Args a,CancellationToken ct){
        var source=Source(a);
        string author=a.Get("author"),file=a.Get("file"),title=a.Get("title"),sha=a.Get("sha"),branch=a.Get("branch");
        string since=Date(a,"since"),until=Date(a,"until");
        if(sha.Length>0&&!Regex.IsMatch(sha,@"\A[a-fA-F0-9]{7,64}\z"))throw new BadInput("提交号无效");
        Index(ct);
        var entries=scope.History.Where(e=>source==null||e.Root==source).ToList();
        if(entries.Count==0)throw new BadInput("该来源没有可读的 Git 历史");
        if(contact!=null&&!contact.Explicit&&author.Length>0){
          string visible=a.Get("contact");
          if(visible.Length>0||!contact.Restored)contact.Identify(visible);
        }
        var user=Author(author,entries,ct);
        var selected=entries.Where(e=>(user==""||e.Author.Equals(user,StringComparison.OrdinalIgnoreCase))&&
          (since==""||string.CompareOrdinal(e.Date,since)>=0)&&(until==""||string.CompareOrdinal(e.Date,until)<=0)&&
          (sha==""||e.Id.StartsWith(sha,StringComparison.OrdinalIgnoreCase))&&
          (branch==""||e.Branches.Includes(branch)==true)).ToList();
        int start=a.Number("offset"),index=start;
        bool detail=file!=""||title!="";
        var hits=new List<object>();
        for(int round=0;round<3&&index<selected.Count&&hits.Count==0;round++){
          ct.ThrowIfCancellationRequested();
          var page=selected.Skip(index).Take(detail?300:6).ToList();
          var rows=ProjectGit.Details(exe,page,ct,file==""?null:new[]{file});
          if(rows==null)throw new BadInput("提交明细读取不完整，请限定作者、日期、仓库或提交号再试。");
          var byId=rows.ToDictionary(e=>Source(e.Root)+"/"+e.Id);
          foreach(var indexEntry in page){
            var row=byId[Source(indexEntry.Root)+"/"+indexEntry.Id];
            index++;
            if(!Has(row.Title,title)||file!=""&&!row.Names.Any(n=>Has(n,file)))continue;
            hits.Add(Describe(row,file,branch,0,6));
            if(hits.Count==6)break;
          }
        }
        return new{matches=hits,checkedCount=index-start,next=index<selected.Count?(int?)index:null,
          skippedSources=scope.Unavailable,scope="本地分支及已同步远端快照，文件和标题按片段匹配。核对精确名称及同一提交的其他文件请用 git_commit，空结果不能证明没有提交。"};
      }
      ProjectGit.Entry Entry(Args a){
        if(!scope.Commits.TryGetValue(a.Get("commit",true),out var entry))throw new BadInput("请先用 git_log 获取本轮 commit 编号");
        return entry;
      }
      object Commit(Args a,CancellationToken ct){
        var row=Entry(a);
        return Describe(row,a.Get("file"),a.Get("branch"),a.Number("offset"),24);
      }
      object Diff(Args a,CancellationToken ct){
        var entry=Entry(a);var name=a.Get("file",true);
        if(!scope.Exposed[a.Get("commit")].Contains(name))throw new BadInput("请先在该提交的已列出文件中选择确切名称");
        string patch=ProjectGit.Patch(exe,entry,name,ct);
        if(string.IsNullOrWhiteSpace(patch))throw new BadInput("无可读取的单一文本补丁，可能是二进制、同名、合并、受限或过大。");
        var lines=patch.Replace("\r\n","\n").Split('\n');
        int offset=a.Number("offset");string key=a.Get("text");
        if(key!=""){
          int hit=Array.FindIndex(lines,Math.Min(offset,lines.Length),s=>Has(s,key));
          if(hit<0)throw new BadInput("补丁中未找到该关键词");
          offset=Math.Max(offset,hit-4);
        }
        var body=new StringBuilder();
        int i=offset;
        while(i<lines.Length&&body.Length<4100)body.AppendLine(lines[i++]);
        return new{source=Source(entry.Root),sha=ShortCommit(entry.Id),file=name,patch=body.ToString(),next=i<lines.Length?(int?)i:null};
      }
    }
  }
}
