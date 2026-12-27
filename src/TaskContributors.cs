using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal sealed partial class ProjectContext {
    internal sealed partial class Agent {
      const string ContributorRules=
        "\n查询子任务相关人员、对接人或旧版开发者时，除非明确只查任务单、当前人员或单上特定角色，读过子任务摘要或正文后还必须用 task_contributors 核查同项目历史。"+
        "先传 title，用具体功能名，去掉版本号、问题和操作描述。返回路径后用最相关的 file 编号再追溯，旧版可能只写过其他名称。"+
        "空结果可换用较短但仍明确的名称，或从父项目 find_files 定位业务文件后按编号追溯。"+
        "结合提交标题和改动文件选择确有关系的作者，排除机器人、搬库、批量格式化、通用改造和不相关同名模块，不要列出所有碰过文件的人。"+
        "区分历史开发和当前分工，不因历史提交就称此人是本单负责人。不擅自把账号当作某个中文姓名。";
      sealed partial class ProjectState {
        internal bool MaterialRead;
      }
      bool CanSearchContributors=>choices!=null&&choices.Any(c=>c.MaterialTask!=null&&
        choices.Any(p=>p.MaterialTask==null&&p.Id==c.MaterialParent&&p.Files.links.Any(l=>l.Folder)));

      // Issued handles and author evidence are private to this command and
      // the one authorized task/parent pair. Never share a Git name directory.
      TaskHint historyParent;
      sealed class AuthorEvidence {
        internal string Value;
        internal ProjectGit.Entry Entry;
      }
      readonly List<AuthorEvidence> contributorEvidence=new List<AuthorEvidence>();
      readonly Dictionary<string,Tuple<ProjectLink,string>> historyFiles=new Dictionary<string,Tuple<ProjectLink,string>>();
      readonly Dictionary<string,List<ProjectGit.Entry>> contributorCache=new Dictionary<string,List<ProjectGit.Entry>>();
      object TaskContributors(Args a,CancellationToken ct,out Action accept){
        accept=null;
        var child=visited.FirstOrDefault(pair=>pair.Key.MaterialTask!=null&&pair.Value.SourcesIssued&&pair.Value.MaterialRead).Key;
        var parent=child==null?null:choices?.FirstOrDefault(h=>h.MaterialTask==null&&h.Id==child.MaterialParent);
        if(parent==null||SelectedProject!=child&&SelectedProject!=parent||!parent.Current()||!child.Current())
          throw new BadInput("请先选择并读取获准的子任务摘要或正文。只能查该子任务所属项目的已绑定仓库。");
        string title=a.Get("title"),file=a.Get("file");
        int offset=a.Number("offset");
        if((title=="")==(file=="")||title!=""&&(title.Length<2||!CommandChoice.Clean(title,80)||ProjectDocuments.Sensitive(title)))
          throw new BadInput("传具体功能名 title，或已返回的 file 编号，二者选一。");
        ProjectLink source=null;
        string path="";
        if(file!=""){
          if(historyFiles.TryGetValue(file,out var pair)){source=pair.Item1;path=pair.Item2;}
          else if(visited.TryGetValue(parent,out var state)&&state.SourcesIssued&&
            (state.Files.TryGetValue(file,out var item)||state.Artwork.TryGetValue(file,out item))){
            source=item.Root;path=RelativeName(item);
          }
          if(source==null||string.IsNullOrEmpty(path)||!parent.Files.links.Contains(source))
            throw new BadInput("仅支持本轮同一父项目签发的完整文件编号。");
        }
        var roots=parent.Files.links.Where(l=>l.Folder&&(source==null||source==l)).ToArray();
        var git=ProjectGit.Executable();
        if(git==null||roots.Length==0)throw new BadInput("此项目没有可查的本地仓库。");
        string key=title==""?"file:"+file:"title:"+title;
        if(!contributorCache.TryGetValue(key,out var matches)){
          var lists=new List<ProjectGit.Entry>[roots.Length];
          Parallel.For(0,roots.Length,new ParallelOptions{CancellationToken=ct,MaxDegreeOfParallelism=3},i=>{
            try{lists[i]=ProjectGit.ContributorMatches(git,roots[i],title,path,ct);}
            catch(Exception e)when(Expected(e)||e is System.ComponentModel.Win32Exception){}
          });
          if(lists.All(l=>l==null))throw new BadInput("仓库历史不可读或超出查询预算，不能据此认定没有历史参与人。");
          matches=lists.Where(l=>l!=null).SelectMany(l=>l)
            .Where(e=>HistoryQuery.ValidAuthor(e.Author)&&CommandChoice.Clean(e.Author,48))
            .OrderByDescending(e=>e.Authored).ToList();
          // Store only a few small queries to make paging cheap.
          if(matches.Count<=2000)contributorCache[key]=matches;
        }
        ct.ThrowIfCancellationRequested();
        var issued=new Dictionary<string,Tuple<ProjectLink,string>>();
        var evidence=new List<AuthorEvidence>();
        object FileRef(ProjectLink root,string name){
          var id=historyFiles.Concat(issued).FirstOrDefault(kv=>kv.Value.Item1==root&&kv.Value.Item2==name).Key;
          if(id==null){
            id="h"+(historyFiles.Count+issued.Count+1);
            issued.Add(id,Tuple.Create(root,name));
          }
          return new{file=id,name=Path.GetFileName(name)};
        }
        var groups=matches.GroupBy(e=>e.Author,StringComparer.OrdinalIgnoreCase)
          .OrderByDescending(g=>g.Count()).ThenByDescending(g=>g.First().Authored).ToList();
        var authors=groups.Skip(offset).Take(6).Select(group=>{
          var account=group.Key;
          string value=bindingStore?.ContributorName(parent,account)??account;
          var rows=new[]{group.First(),group.Last()}.Distinct().Select(e=>{
            evidence.Add(new AuthorEvidence{Value=value,Entry=e});
            return new{source=e.Source,sha=ShortCommit(e.Id),date=e.Date,title=e.Title,
              files=e.Names.Where(n=>CommandChoice.Clean(n,512)).Take(3).Select(n=>FileRef(e.Root,n)).ToArray()};
          }).ToArray();
          return new{value,account,commits=rows};
        }).ToArray();
        // A rejected/over-budget response must never validate a suggestion.
        accept=()=>{
          historyParent=parent;
          foreach(var item in issued)historyFiles.Add(item.Key,item.Value);
          contributorEvidence.AddRange(evidence);
          if(evidence.Count>0)Note(parent.Title,"历史参与记录 "+ShortCommit(evidence[0].Entry.Id));
        };
        return new{authors,next=offset+authors.Length<groups.Count?(int?)(offset+authors.Length):null,
          scope="本地及已同步远端分支，可读仓库中按作者列最近和最早的匹配提交。文件命中本身不代表负责此功能。"};
      }

      AuthorEvidence Contributor(string name)=>contributorEvidence.Where(e=>
        e.Value.Equals(name,StringComparison.OrdinalIgnoreCase)||e.Entry.Author.Equals(name,StringComparison.OrdinalIgnoreCase))
        .OrderBy(e=>e.Entry.Authored).FirstOrDefault();
      static string GitIntro(AuthorEvidence evidence){
        var e=evidence.Entry;
        var subject=e.Title;
        if(!CommandChoice.Clean(subject,160)||subject.Contains("[[")||subject.Contains("<"))
          subject=Path.GetFileName(e.Names.FirstOrDefault()??"");
        string note="历史提交 "+e.Date+" · "+e.Id.Substring(0,8);
        if(CommandChoice.Clean(subject,160)&&!subject.Contains("[[")&&!subject.Contains("<"))note+=" · "+subject;
        return note.Length<=48?note:note.Substring(0,char.IsHighSurrogate(note[46])?46:47).TrimEnd()+"…";
      }
    }
  }
}
