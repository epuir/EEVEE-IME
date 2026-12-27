using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace EeveeIme {
  internal sealed partial class ProjectContext {
    internal sealed partial class Agent {
      const string HistoryLabel="Git 历史";
      // Legacy popups cannot page. Keep both kinds of evidence visible
      // even when one category appears first in the model's ordering.
      internal static CommandChoice[] PersonPopup(CommandChoice[] people){
        var rows=people.Take(5).ToArray();
        if(people.Length<=5)return rows;
        bool allCurrent=rows.All(p=>p.Label=="");
        if(allCurrent||rows.All(p=>p.Label==HistoryLabel)){
          var extra=people.Skip(5).FirstOrDefault(p=>allCurrent?p.Label.Length>0:p.Label!=HistoryLabel);
          if(extra!=null)rows[4]=extra;
        }
        return rows;
      }
      // Only names in the returned task evidence and exact authors / verified
      // project bindings from successful contributor calls are insertable.
      internal CommandChoice[] PersonChoices(string[] lines){
        if(!Available||MaterialDeclined)return Array.Empty<CommandChoice>();
        var found=new List<CommandChoice>();
        foreach(string raw in lines){
          string name=CommandChoice.TakeIntro(raw,out string intro).Trim();
          if(!CommandChoice.Clean(name,48))continue;
          var git=Contributor(name);
          string value=git?.Value??name;
          if(!CommandChoice.Clean(value,48)||found.Any(row=>row.Value.Equals(value,StringComparison.OrdinalIgnoreCase)))continue;
          bool onTask=Regex.IsMatch(value,@"^[\p{L}][\p{L}\p{M} .·'’-]*$")&&
            visited.Any(entry=>entry.Key.MaterialTask!=null&&(entry.Value.BriefNames.Contains(value)||
              entry.Value.ChoiceEvidence.Any(t=>t.Contains(value))));
          if(git==null&&!onTask)continue;
          if(git!=null)found.Add(new CommandChoice(value,onTask?"本单及历史":HistoryLabel,GitIntro(git)));
          else found.Add(new CommandChoice(value,"",intro.Length==0?"本轮查阅的子任务资料中提到了此人。":intro));
        }
        return found.ToArray();
      }
      internal static bool IsLookup(FieldKind field,string purpose)=>
        field==FieldKind.Search||field==FieldKind.Text&&purpose!=null&&
          Regex.IsMatch(purpose,"搜索|检索|查找|筛选|过滤|search|filter",RegexOptions.IgnoreCase);

      // Existing single-value responses can identify the field but omit the
      // tool call. Verify them only against one unambiguous linked project.
      internal void PrepareLookup(FieldKind field,string raw){
        if(SelectedProject!=null||choices?.Length!=1||choices[0].MaterialTask!=null||!choices[0].ProjectPreferred||!Available)return;
        var label=Regex.Match(raw??"", @"^\s*\[\[EEVEE_FIELD[:：]([\p{L}\p{Nd}]{2,12})\]\]");
        if(label.Success&&IsLookup(field,label.Groups[1].Value))ActivateProject(choices[0]);
      }

      // Verify against this project's catalog, never resolve a model-supplied path.
      // A bare keyword with no matching file can still be an ordinary search.
      internal CommandChoice[] LookupChoices(string[] lines,string purpose,string prompt,bool exact,CancellationToken ct,bool includeRelated=true){
        bool prefab=Regex.IsMatch(purpose??"","预制体|prefab",RegexOptions.IgnoreCase);
        bool labelled=lines.Any(line=>CommandChoice.TakeIntro(line,out _).Contains("|"));
        if(!Available||MaterialDeclined||project==null)return Array.Empty<CommandChoice>();
        RestoreLookupCatalog();
        if(!labelled&&!prefab&&scope.Catalog==null)return null;
        var requested=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        var intros=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        var order=new List<string>();
        bool prioritize=!exact&&includeRelated&&HasLookupFocus();
        string preferred=null;
        foreach(string raw in lines){
          string line=CommandChoice.TakeIntro(raw,out string intro);
          int bar=line.IndexOf('|');
          string name=line.Substring(bar+1).Trim().Trim('"','“','”','\u0060');
          string label=bar<0?"":line.Substring(0,bar).Trim();
          if(!CommandChoice.Clean(name,180)||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0)continue;
          if(label.StartsWith("★",StringComparison.Ordinal)){
            label=label.Substring(1).TrimStart();
            if(prioritize&&preferred==null)preferred=name;
          }
          if(requested.ContainsKey(name))continue;
          requested.Add(name,CommandChoice.Clean(label,24)?label:"");
          order.Add(name);
          intros[name]=intro;
        }
        var hits=new Dictionary<string,List<Item>>(StringComparer.OrdinalIgnoreCase);
        IEnumerable<Item> catalogFiles=Catalog(ct);
        if(!prefab)catalogFiles=catalogFiles.Concat(scope.Assets);
        foreach(var item in catalogFiles){
          ct.ThrowIfCancellationRequested();
          if(prefab&&!item.Path.EndsWith(".prefab",StringComparison.OrdinalIgnoreCase))continue;
          string file=Path.GetFileName(item.Path),stem=Path.GetFileNameWithoutExtension(file);
          if(!requested.ContainsKey(stem)&&!requested.ContainsKey(file))continue;
          if(!ProjectDocuments.LocalEntry(item.Path,false))continue;
          foreach(string key in new[]{stem,file}){
            if(!requested.ContainsKey(key))continue;
            if(!hits.TryGetValue(key,out var group))hits[key]=group=new List<Item>();
            group.Add(item);
          }
        }
        if(hits.Count==0&&!labelled&&!prefab)return null;
        // Locally recovered siblings have no model caption. Only show
        // verifiable file information, never infer behavior from a suffix.
        string FileInfo(string path){
          var folder=Path.GetFileName(Path.GetDirectoryName(path));
          string ext=Path.GetExtension(path);
          return (CommandChoice.Clean(folder,25)&&!ProjectDocuments.Sensitive(folder)?folder+" 目录中的 ":"项目中的 ")+
            (CommandChoice.Clean(ext,10)?ext+" ":"")+"文件";
        }
        var rows=new List<CommandChoice>();
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        List<Item> origin=null;
        bool includeExtension=false;
        foreach(string key in order.OrderByDescending(n=>n.Equals(preferred,StringComparison.OrdinalIgnoreCase))){
          if(!hits.TryGetValue(key,out var group))continue;
          var path=group[0].Path;
          string stem=Path.GetFileNameWithoutExtension(path);
          if(!seen.Add(stem))continue;
          bool withExt=!prefab&&key.Equals(Path.GetFileName(path),StringComparison.OrdinalIgnoreCase);
          var intro=intros[key];
          rows.Add(new CommandChoice(withExt?Path.GetFileName(path):stem,requested[key],
            intro.Length>0?intro:group.Count>1?"项目中有 "+group.Count+" 个同名文件，选择后可进一步筛选。":FileInfo(path)));
          if(origin==null){origin=group;includeExtension=withExt;}
          if(exact)break;
        }
        // Recover a collapsed answer only for an unambiguous family.
        // Do not mix sources, directories, file types, or unrelated siblings.
        if(!includeRelated||rows.Count!=1||exact||origin.Count!=1||prompt.IndexOf(rows[0].Value,StringComparison.OrdinalIgnoreCase)>=0||
           Regex.IsMatch(prompt,@"(?:只|仅)(?:要|找|给我?|返回|显示|看|搜)?(?:一|1)[项个条份]|only\s+one",RegexOptions.IgnoreCase))
          return rows.ToArray();
        var root=origin[0];
        string parent=Path.GetDirectoryName(root.Path),extension=Path.GetExtension(root.Path);
        string original=Path.GetFileNameWithoutExtension(root.Path);
        var siblings=new List<string>();
        foreach(var item in catalogFiles){
          ct.ThrowIfCancellationRequested();
          if(item.Root!=root.Root||item==root||!item.Path.EndsWith(extension,StringComparison.OrdinalIgnoreCase)||
             !string.Equals(Path.GetDirectoryName(item.Path),parent,StringComparison.OrdinalIgnoreCase))continue;
          string name=Path.GetFileNameWithoutExtension(item.Path);
          if(!Related(original,name)||!seen.Add(name)||!ProjectDocuments.LocalEntry(item.Path,false))continue;
          string value=includeExtension?Path.GetFileName(item.Path):name;
          if(!CommandChoice.Clean(value,180))continue;
          siblings.Add(value);
          if(siblings.Count>=CommandChoice.MaxRows-1)break;
        }
        foreach(string value in siblings.OrderBy(v=>v,StringComparer.Ordinal))rows.Add(new CommandChoice(value,"",FileInfo(root.Path)));
        return rows.ToArray();
      }

      static bool Related(string a,string b){
        int n=Math.Min(a.Length,b.Length),left=0,right=0;
        while(left<n&&a[left]==b[left])left++;
        while(right<n-left&&a[a.Length-1-right]==b[b.Length-1-right])right++;
        // Require a shared module and a common role or version suffix.
        return left>=3&&right>=3&&left+right>=n/2&&left+right<n;
      }
    }
  }
}
