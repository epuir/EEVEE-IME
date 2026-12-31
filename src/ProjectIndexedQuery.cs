using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal sealed partial class ProjectContext {
    sealed class TextMatch {
      internal int Line=-1;
      internal string Location,Excerpt;
    }
    static int FindText(string raw,int from,string key,bool sheet,CancellationToken ct){
      var comparison=key.All(c=>c>=0x3400&&c<=0x9fff)?StringComparison.Ordinal:StringComparison.OrdinalIgnoreCase;
      for(;;){
        ct.ThrowIfCancellationRequested();
        int at=raw.IndexOf(key,from,comparison);
        if(at<0)return -1;
        int start=at==0?0:raw.LastIndexOf('\n',at-1)+1;
        if(sheet)return start; // privacy checks already applied per cell
        int end=raw.IndexOf('\n',at);
        if(end<0)end=raw.Length;
        if(end-start<=8192&&!ProjectDocuments.Sensitive(raw.Substring(start,end-start)))return start;
        if(end==raw.Length)return -1;
        from=end+1;
      }
    }
    static int CountLines(string raw,int from,int end){
      int count=0;
      for(int i=from;i<end;i++)if(raw[i]=='\n')count++;
      return count;
    }
    TextMatch MatchText(Item item,string key,CancellationToken ct){
      try{
        var text=index.Read(item.Path,key,ct);
        bool sheet=ProjectSpreadsheet.Supports(item.Path);
        var hit=new TextMatch();
        int pos=FindText(text,0,key,sheet,ct);
        if(pos<0)return hit;
        hit.Line=CountLines(text,0,pos);
        int end=text.IndexOf('\n',pos);
        if(end<0)end=text.Length;
        string line=text.Substring(pos,end-pos);
        if(!sheet){
          hit.Location="L"+(hit.Line+1);
          hit.Excerpt=Agent.Clip(line,key,240);
        }else{
          hit.Location=line.Split('\t')[0];
          hit.Excerpt=Agent.CellExcerpt(line,key,240);
          // Retain nearby values on the same row for ordinary read-only tools.
          string row=Row(hit.Location);
          while(end<text.Length&&hit.Excerpt.Length<200){
            pos=end+1;end=text.IndexOf('\n',pos);
            if(end<0)end=text.Length;
            var next=text.Substring(pos,end-pos);
            if(Row(next.Split('\t')[0])!=row)break;
            hit.Excerpt+=" | "+Agent.CellExcerpt(next,"",236-hit.Excerpt.Length);
          }
        }
        return hit;
      }catch(Exception e)when(Expected(e)){return null;}
    }
    static string Row(string address){
      int i=address.Length;
      while(i>0&&char.IsDigit(address[i-1]))i--;
      return address.Substring(0,address.LastIndexOf('!')+1)+address.Substring(i);
    }
    internal sealed partial class Agent {
      internal static string CellExcerpt(string line,string key,int limit){
        int tab=line.IndexOf('\t');
        if(tab<0)return Clip(line,key,limit);
        return line.Substring(0,tab)+" "+Clip(line.Substring(tab+1),key,Math.Max(1,limit-tab-1));
      }
      sealed partial class ProjectState {
        internal readonly Dictionary<Item,string> TableCells=new Dictionary<Item,string>();
        internal string TableKey;
      }
      // A literal table lookup is local and deterministic. Give every provider
      // the same evidence without uploading rows or spending a tool round trip.
      internal string IndexTables(string key,CancellationToken ct){
        if(string.IsNullOrEmpty(key)||!Available||MaterialDeclined||SelectedProject?.MaterialTask!=null)return null;
        if(project==null){
          if(choices==null)return null;
          var sources=choices.Where(t=>t.MaterialTask==null).ToArray();
          if(sources.Length!=1)return null;
          ActivateProject(sources[0]);
        }
        var tables=Catalog(ct).Where(t=>IsTable(Path.GetExtension(t.Path).ToLowerInvariant())).ToArray();
        var hits=new TextMatch[tables.Length];
        Parallel.For(0,tables.Length,new ParallelOptions{MaxDegreeOfParallelism=3,CancellationToken=ct},i=>{
          if(!Available)throw new InvalidOperationException(ModelFailure.Changed);
          hits[i]=project.MatchText(tables[i],key,ct);
        });
        ct.ThrowIfCancellationRequested();
        if(!Available)throw new InvalidOperationException(ModelFailure.Changed);
        var matches=new List<object>();
        int skipped=0;
        for(int i=0;i<hits.Length;i++){
          var match=hits[i];
          if(match==null){skipped++;continue;}
          if(match.Line<0)continue;
          var item=tables[i];
          if(!ProjectDocuments.Local(item.Path,false)||!CommandChoice.Clean(Path.GetFileName(item.Path),180))continue;
          scope.TableCells[item]=match.Location;
          scope.FoundFiles.Add(item);
          if(matches.Count<40)matches.Add(new{name=Path.GetFileName(item.Path),cell=match.Location});
        }
        scope.TableKey=key;
        usedProject=true;
        if(skipped>0&&skipped==tables.Length)failed=true;
        else VerifiedNames(matches.Count>0);
        project.Report="本次指令 · "+ProjectRequest.Label(ReadStatus);
        return json.Serialize(new{keyword=key,scanned=tables.Length,skipped,total=scope.TableCells.Count,matches});
      }
    }
  }
}
