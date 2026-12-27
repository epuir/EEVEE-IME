using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace EeveeIme {
  internal static partial class ProjectGit {
    // Walk subjects locally, independent of the normal paged Git tool. File
    // history is a separate literal path walk, never a grep of file basenames.
    internal static List<Entry> ContributorMatches(string exe,ProjectLink root,string title,string file,CancellationToken ct){
      ct.ThrowIfCancellationRequested();
      title=(title??"").Trim();
      file=(file??"").Replace('\\','/');
      if(title.Length==0&&file.Length==0||title.Length>150||title.Any(char.IsControl)||
          file.Length>0&&!ContributorPath(file))return null;
      var tips=Tips(exe,root,ct);
      if(tips==null)return null;
      var heads=tips.Select(t=>t.Id).Distinct().ToArray();
      if(heads.Length==0)return new List<Entry>();
      var hits=new Dictionary<string,Entry>(StringComparer.Ordinal);
      string source=root.Source;
      bool Walk(string path){
        const string format=Log+"--no-merges --format=%H%x00%an%x00%as%x20%at%x00%s -z ";
        string raw=path==null?Run(exe,root,format+"--",heads,ct,true):
          RunInput(exe,root,format+"--full-history",heads,ct,true,path);
        if(raw==null)return false;
        int at=0;
        while(at<raw.Length){
          ct.ThrowIfCancellationRequested();
          int start=at,a=raw.IndexOf('\0',start),b=a<0?-1:raw.IndexOf('\0',a+1);
          int c=b<0?-1:raw.IndexOf('\0',b+1),d=c<0?-1:raw.IndexOf('\0',c+1);
          if(d<0)return false;
          at=d+1;
          if(path==null&&raw.IndexOf(title,c+1,d-c-1,StringComparison.OrdinalIgnoreCase)<0)continue;
          string subject=Safe(raw.Substring(c+1,d-c-1),8192);
          int match=path==null?subject.IndexOf(title,StringComparison.OrdinalIgnoreCase):0;
          if(match<0)continue;
          // Keep the evidence visible even when a prefix pushed the matched
          // subject fragment beyond the normal display limit.
          if(subject.Length>160)subject=match+title.Length<=160?subject.Substring(0,160):
            "…"+subject.Substring(Math.Min(match,subject.Length-159),159);
          string id=raw.Substring(start,a-start);
          if(!objectId.IsMatch(id)||c-b<13||raw[b+11]!=' '||
             !long.TryParse(raw.Substring(b+12,c-b-12),out long authored))return false;
          string author=Safe(raw.Substring(a+1,b-a-1),64);
          if(author.Length==0)continue;
          hits[id]=new Entry{Id=id,Root=root,Source=source,Author=author,Date=raw.Substring(b+1,10),
            Authored=authored,Title=subject,Names=path==null?Array.Empty<string>():new[]{path}};
        }
        return true;
      }
      if(title.Length!=0&&!Walk(null)||file.Length!=0&&!Walk(file))return null;
      var result=hits.Values.OrderByDescending(e=>e.Authored).ToList();
      var needFiles=result.Where(e=>e.Names.Length==0).Take(12).ToArray();
      if(needFiles.Length!=0)ContributorFiles(exe,root,needFiles,ct);
      return result;
    }

    static bool ContributorPath(string path){
      if(string.IsNullOrWhiteSpace(path)||path.Length>512||path.Contains("\\")||path.Contains(":")||
         path.Any(char.IsControl)||path.StartsWith("-",StringComparison.Ordinal))return false;
      var invalid=Path.GetInvalidFileNameChars();
      return path.Split('/').All(part=>part.Length>0&&part.Trim()==part&&!part.EndsWith(".",StringComparison.Ordinal)&&
        part.IndexOfAny(invalid)<0&&!ProjectDocuments.Skip(part)&&Safe(part,255)==part);
    }

    // One best-effort batch. Bound detail work even when the subject matched
    // an initial import. Never discard valid author evidence for a large diff.
    static void ContributorFiles(string exe,ProjectLink root,Entry[] rows,CancellationToken ct){
      string raw=Run(exe,root,Log+"--no-walk=unsorted --format=%x00%H --name-only -z --",
        rows.Select(e=>e.Id).ToArray(),ct);
      if(raw==null||raw.Length<2||raw[0]!='\0')return;
      var records=raw.Substring(1).Split(new[]{"\0\0"},StringSplitOptions.None);
      if(records.Length!=rows.Length)return;
      for(int i=0;i<rows.Length;i++){
        ct.ThrowIfCancellationRequested();
        var record=records[i];
        string id=rows[i].Id;
        if(!record.StartsWith(id+"\0\n",StringComparison.Ordinal))continue;
        var paths=record.Substring(id.Length+2).Split(new[]{'\0'},301);
        if(paths.Length>300)continue;
        rows[i].Names=paths.Where(ContributorPath).OrderByDescending(ProjectDocuments.Supported)
          .ThenBy(name=>name.EndsWith(".meta",StringComparison.OrdinalIgnoreCase)).Take(4).ToArray();
      }
    }
  }
}
