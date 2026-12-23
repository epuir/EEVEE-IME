using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace EeveeIme {
  internal sealed class GitBranches {
    internal sealed class Tip {
      internal string Id,Name;
      internal bool Remote,Current,Selected;
    }
    internal sealed class Scope {
      internal string Query,Label;
      internal bool CurrentOnly,RemoteOnly,LocalOnly,Outside,AllNames,Verify;
      internal readonly HashSet<string> Named=new HashSet<string>(StringComparer.Ordinal);
      internal bool Includes(Tip tip){
        if(Verify)return true;
        if(Named.Count>0)return Named.Contains(tip.Name);
        if(CurrentOnly)return tip.Current;
        if(RemoteOnly)return tip.Remote;
        return !LocalOnly||!tip.Remote;
      }
    }
    // Resolve branch names against local refs only. The query is never passed
    // to git, including when a branch contains punctuation or looks like a flag.
    internal static Scope Parse(string query,IEnumerable<string> known){
      string s=Regex.Replace(query,@"分支(?:上|里|中)(?=的|最近|最新|提交|有|查|吗|了没|$)","分支");
      var scope=new Scope();
      // A question ending in "提交了吗" can still be scoped to one branch.
      // Search beyond that branch only for an explicit containment check.
      bool check=!Regex.IsMatch(s,@"只查|仅查|只看|仅看")&&Regex.IsMatch(s,
        @"(?:是否|有没有|有没|可否|是不是)(?:已|已经)?(?:合入|合并到|进了|进入|合到|包含在)|"+
        @"(?:是否|有没有|是不是)(?:已|已经)?在\s*(?:当前分支|本分支|[a-zA-Z0-9_./-]+(?:\s*分支)?)\s*[？?]?$|"+
        @"(?:合入|合并到|合到|进入|在)\s*(?:当前分支|本分支|[a-zA-Z0-9_./-]+(?:\s*分支)?)\s*(?:了吗|了没|了嘛|吗|么)[？?]?$");
      bool Take(string pattern){
        string before=s;
        s=Regex.Replace(s,pattern," ",RegexOptions.IgnoreCase);
        return s!=before;
      }
      scope.AllNames=Take(@"(?:在|到了?|属于|包含在|出现于|来自|位于|都在|涉及)?哪(?:些|个|条|几个)分支(?:里|中|上)?|分支归属");
      Take(@"(?:请|并|顺便|同时)?(?:列出|带上|附上|显示|注明|标明|给出|写出)\s*(?:每条(?:提交)?的?)?(?:命中|匹配|所在|对应|相关)?的?分支(?:名称|名)?(?=[，。！？、,\s]|$)");
      scope.Outside=!check&&Take(@"(?:尚未|还没|未|没有|没)(?:有)?(?:合并到|合入|进|进入|合到|在)当前分支|当前分支(?:之外|以外)|其他分支独有");
      scope.CurrentOnly=Take(@"(?:仅查|只查|只看|仅看)?(?:当前(?:所在)?|本)分支|(?<![A-Za-z0-9_/])HEAD(?![A-Za-z0-9_/])");
      s=Regex.Replace(s,@"(本地|远端|远程)(?:所有|全部)分支","$1分支");
      bool all=Take(@"(?:所有|全部|各个|各|全|跨)分支(?:查询)?");
      scope.RemoteOnly=Take(@"(?:所有|全部)?(?:已同步的?)?(?:远端|远程)(?:跟踪)?分支");
      scope.LocalOnly=Take(@"(?:所有|全部)?本地分支");
      if(scope.RemoteOnly&&scope.LocalOnly||all||scope.Outside){
        scope.RemoteOnly=false;scope.LocalOnly=false;scope.CurrentOnly=false;
      }
      var refs=new HashSet<string>(known,StringComparer.Ordinal);
      // Prefer exact path-like refs even when the word 分支 is omitted.
      const string path=@"(?<![a-zA-Z0-9_./-])[a-zA-Z0-9_.-]+(?:/[a-zA-Z0-9_.-]+)+(?![a-zA-Z0-9_./-])";
      s=Regex.Replace(s,@"(?:分支(?:名)?\s*[:：=]?\s*)?(?<path>"+path+@")(?:\s*分支)?",m=>{
        var key=m.Groups["path"].Value;
        if(!refs.Contains(key)&&!Regex.IsMatch(key,@"^(?:origin|dev|release|feature|fix|hotfix|bugfix)/",RegexOptions.IgnoreCase))return m.Value;
        scope.Named.Add(key);return " ";
      });
      // Short branch names require an explicit branch marker. Match a single
      // whole name so a typo cannot silently widen the query to all branches.
      const string token=@"[a-zA-Z0-9_][a-zA-Z0-9_./-]*";
      s=Regex.Replace(s,@"(?<![a-zA-Z0-9_./-])(?<before>"+token+@")\s*分支|分支(?:名)?\s*[:：=]?\s*(?<after>"+token+@")",m=>{
        var key=m.Groups["before"].Success?m.Groups["before"].Value:m.Groups["after"].Value;
        if(Regex.IsMatch(key,@"^(git|commit|log)$",RegexOptions.IgnoreCase))return m.Value;
        scope.Named.Add(key);return " ";
      });
      foreach(var name in refs.Where(n=>n.Any(c=>c>=128)).OrderByDescending(n=>n.Length)){
        if(!s.Contains(name+"分支")&&!s.Contains("分支"+name))continue;
        scope.Named.Add(name);s=s.Replace(name+"分支"," ").Replace("分支"+name," ");
      }
      scope.Verify=check&&(scope.Named.Count>0||scope.CurrentOnly);
      scope.Query=Regex.Replace(s,@"(?:已经|是否|有没有|有没|是不是|还没|尚未)?(?:已|已经)?(?:合入|合并到|合到|进了|进入|包含在|落在)|(?:是否|有没有|是不是)(?:已|已经)?在|分支(?:上|里|中)?|了没|了嘛|(?:只|仅)(?=查|看)|(?<=提交)到(?=\s)"," ");
      scope.Label=scope.Verify?"跨分支核对":scope.Named.Count>0?"指定分支":scope.Outside?"当前分支以外":scope.CurrentOnly?"当前分支":
        scope.RemoteOnly?"远端跟踪分支":scope.LocalOnly?"本地分支":"全部本地与远端跟踪分支";
      return scope;
    }

    readonly Tip[] tips;
    readonly int current;
    readonly int displayLimit;
    readonly bool outside;
    readonly HashSet<string> targets;
    readonly Dictionary<string,ulong[]> pending=new Dictionary<string,ulong[]>(StringComparer.Ordinal);
    internal GitBranches(Tip[] refs,Scope scope){
      tips=refs.Where(t=>t.Current||scope.Includes(t)).OrderByDescending(t=>t.Current).ThenBy(t=>t.Remote).ToArray();
      current=Array.FindIndex(tips,t=>t.Current);
      targets=scope.Verify?scope.Named:null;
      outside=scope.Outside;displayLimit=scope.AllNames?20:4;
      for(int i=0;i<tips.Length;i++){
        var tip=tips[i];tip.Selected=scope.Includes(tip);
        if(!pending.TryGetValue(tip.Id,out var mask))pending[tip.Id]=mask=new ulong[(tips.Length+63)/64];
        mask[i/64]|=1UL<<(i%64);
      }
    }
    internal string[] Heads()=>pending.Keys.ToArray();
    static bool Contains(ulong[] mask,int index)=>index>=0&&(mask[index/64]&(1UL<<(index%64)))!=0;
    internal sealed class Membership {
      internal GitBranches Graph;
      internal ulong[] Mask;
      internal bool? Includes(string name){
        if(name=="HEAD")return Graph.current<0?(bool?)null:Contains(Mask,Graph.current);
        int index=Array.FindIndex(Graph.tips,t=>t.Name==name);
        return index<0?(bool?)null:Contains(Mask,index);
      }
      internal object Summary(){
        var names=new List<string>();
        int count=0;
        for(int i=0;i<Graph.tips.Length;i++){
          var tip=Graph.tips[i];
          if(!tip.Selected||!Contains(Mask,i))continue;
          count++;
          if(names.Count<Graph.displayLimit&&!ProjectDocuments.Sensitive(tip.Name)&&tip.Name.Length<=120&&!tip.Name.Contains("@"))
            names.Add((tip.Remote?"远端跟踪 ":"本地 ")+tip.Name);
        }
        var target=Graph.targets==null?null:Graph.tips.Select((t,i)=>new{t.Name,Included=Contains(Mask,i)})
          .Where(t=>Graph.targets.Contains(t.Name)&&!ProjectDocuments.Sensitive(t.Name)&&!t.Name.Contains("@"))
          .Select(t=>new{指定分支=t.Name,包含此提交=t.Included}).ToArray();
        return new{指定分支核对=target,命中分支=names.ToArray(),包含分支数=count,分支名已省略=count>names.Count,
          当前分支包含=Graph.current<0?(bool?)null:Contains(Mask,Graph.current)};
      }
    }
    // log --topo-order visits all children before their parents. Share one
    // immutable membership mask along a linear chain, copying only at joins.
    internal Membership Visit(string commit,string parents){
      if(!pending.TryGetValue(commit,out var mask))return null;
      pending.Remove(commit);
      foreach(string parent in parents.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries)){
        if(!pending.TryGetValue(parent,out var existing)){pending[parent]=mask;continue;}
        if(ReferenceEquals(existing,mask))continue;
        var merged=new ulong[mask.Length];
        for(int i=0;i<mask.Length;i++)merged[i]=existing[i]|mask[i];
        pending[parent]=merged;
      }
      if(outside&&Contains(mask,current))return null;
      if(current>=0&&!tips[current].Selected&&Contains(mask,current)){
        bool found=false;
        for(int i=0;i<mask.Length;i++){
          ulong bits=mask[i];
          if(i==current/64)bits&=~(1UL<<(current%64));
          if(bits!=0){found=true;break;}
        }
        if(!found)return null;
      }
      return new Membership{Graph=this,Mask=mask};
    }
  }
}
