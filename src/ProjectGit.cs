using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  // Only Git's structured log output crosses this boundary. Never enumerate .git
  // as project content, parse the config, or put user text on a command line.
  internal static partial class ProjectGit {
    internal sealed class Entry {
      internal string Source,Id,Author,Date,Title,Committed;
      internal long Authored;
      internal ProjectLink Root;
      internal GitBranches.Membership Branches;
      internal string[] Names;
    }
    internal static string Executable(){
      foreach(var root in new[]{Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs")}){
        if(string.IsNullOrEmpty(root))continue;
        var path=Path.Combine(root,"Git","cmd","git.exe");
        if(File.Exists(path))return path;
      }
      return null;
    }
    static string Safe(string text,int length){
      if(string.IsNullOrWhiteSpace(text)||text.Any(char.IsControl)||ProjectDocuments.Sensitive(text)||
        Regex.IsMatch(text,@"https?://|://|(?i:mailto:)|[^\s@]+@[^\s@]+"))return "";
      return text.Substring(0,Math.Min(length,text.Length)).Trim();
    }
    static string FileLabel(string path){
      path=path.TrimStart('\n');
      if(path.Length>512||path.Contains("\\")||path.Contains(":")||path.Any(char.IsControl)||
         path.Split('/').Any(ProjectDocuments.Skip))return "";
      return Safe(Path.GetFileName(path),110);
    }
    internal static List<Entry> Parse(string data,string source,string[] targets=null){
      var rows=new List<Entry>();
      foreach(var record in data.Split(new[]{"\0\u0001"},StringSplitOptions.RemoveEmptyEntries)){
        var fields=record.Split('\0');
        if(fields.Length<4||!objectId.IsMatch(fields[0])||
           !Regex.IsMatch(fields[2],@"\A\d{4}-\d{2}-\d{2}(?: \d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2} [+-]\d{4})?\z"))continue;
        var files=fields.Skip(4).Where(f=>f.Length>0).Select(FileLabel).Where(n=>n.Length>0);
        if(targets!=null)files=files.OrderByDescending(f=>targets.Any(t=>GitFileEvidence.Has(f,t)));
        rows.Add(new Entry{Source=source,Id=fields[0],Author=Safe(fields[1],64),Date=fields[2].Substring(0,10),
          Committed=fields[2].Length>10?fields[2].Substring(11):null,Title=Safe(fields[3],160),
          Names=files.Distinct(StringComparer.OrdinalIgnoreCase).Take(400).ToArray()});
      }
      return rows;
    }
    static readonly Regex objectId=new Regex(@"\A(?:[a-f0-9]{40}|[a-f0-9]{64})\z",RegexOptions.Compiled);
    const string Log="log --encoding=UTF-8 --no-color --no-notes --no-decorate --no-renames --no-ext-diff --no-textconv --stdin ";
    internal static GitBranches.Tip[] Tips(string exe,ProjectLink root,CancellationToken ct){
      string text=Run(exe,root,"for-each-ref --format=%(objectname)%00%(refname)%00%(symref)%00%(HEAD) refs/heads/ refs/remotes/",null,ct);
      if(text==null)return null;
      var tips=new List<GitBranches.Tip>();
      foreach(string line in text.Split('\n')){
        var p=line.TrimEnd('\r').Split('\0');
        if(p.Length!=4||!objectId.IsMatch(p[0])||p[2].Length!=0)continue;
        bool remote=p[1].StartsWith("refs/remotes/",StringComparison.Ordinal);
        if(!remote&&!p[1].StartsWith("refs/heads/",StringComparison.Ordinal))continue;
        tips.Add(new GitBranches.Tip{Id=p[0],Name=p[1].Substring(remote?13:11),Remote=remote,Current=p[3]=="*"});
      }
      if(!tips.Any(t=>t.Current)){
        string id=Run(exe,root,"rev-parse --verify HEAD",null,ct)?.Trim();
        if(id!=null&&objectId.IsMatch(id))tips.Add(new GitBranches.Tip{Id=id,Name="HEAD",Current=true});
      }
      return tips.ToArray();
    }
    internal static List<Entry> Index(string exe,ProjectLink root,GitBranches.Tip[] tips,GitBranches.Scope scope,CancellationToken ct){
      if(!tips.Any(scope.Includes))return new List<Entry>();
      var branches=new GitBranches(tips,scope);
      var raw=Run(exe,root,Log+"--topo-order --format=%H%x00%an%x00%as%x20%at%x00%P -z --",branches.Heads(),ct,true);
      if(raw==null)return null;
      var names=new Dictionary<string,string>(StringComparer.Ordinal);
      var dates=new Dictionary<string,string>(StringComparer.Ordinal);
      var entries=new List<Entry>();
      var source=root.Source;
      int start=0;
      while(start<raw.Length){
        ct.ThrowIfCancellationRequested();
        int a=raw.IndexOf('\0',start),b=a<0?-1:raw.IndexOf('\0',a+1),c=b<0?-1:raw.IndexOf('\0',b+1);
        int d=c<0?-1:raw.IndexOf('\0',c+1);
        if(d<0)return null;
        string id=raw.Substring(start,a-start),author=raw.Substring(a+1,b-a-1),date=raw.Substring(b+1,c-b-1);
        var membership=branches.Visit(id,raw.Substring(c+1,d-c-1));
        start=d+1;
        if(membership==null||!objectId.IsMatch(id)||date.Length<12||date[10]!=' '||
           !long.TryParse(date.Substring(11),out var authored))continue;
        date=date.Substring(0,10);
        if(!names.TryGetValue(author,out var safe))names[author]=safe=Safe(author,64);
        if(!dates.TryGetValue(date,out var day))dates[date]=day=date;
        entries.Add(new Entry{Root=root,Source=source,Id=id,Author=safe,Date=day,Authored=authored,Branches=membership});
      }
      return entries;
    }
    // Git receives only full object IDs from the bound repository via stdin.
    // A lookup never runs a revision expression supplied by a user or model.
    internal static List<Entry> Details(string exe,List<Entry> selected,CancellationToken ct,string[] targets=null){
      var groups=selected.GroupBy(e=>e.Root).ToArray();
      var output=new List<Entry>[groups.Length];
      var options=new ParallelOptions{MaxDegreeOfParallelism=4,CancellationToken=ct};
      Parallel.For(0,groups.Length,options,i=>{
        var group=groups[i];
        var ids=group.Select(e=>e.Id).ToArray();
        if(ids.Length>300||ids.Any(id=>!objectId.IsMatch(id)))return;
        string raw;
        try{raw=Run(exe,group.Key,Log+"--no-walk=unsorted --format=%x00%x01%H%x00%an%x00%as%x20%ci%x00%s --name-only -z --",ids,ct);}
        catch(Exception e)when(e is IOException||e is UnauthorizedAccessException||e is System.ComponentModel.Win32Exception){
          ct.ThrowIfCancellationRequested();return;
        }
        if(raw==null)return;
        var entries=Parse(raw,group.Key.Source,targets);
        if(entries.Count!=ids.Length||!entries.Select(e=>e.Id).SequenceEqual(ids))return;
        int at=0;
        foreach(var source in group){
          entries[at].Root=source.Root;
          entries[at].Authored=source.Authored;
          entries[at++].Branches=source.Branches;
        }
        output[i]=entries;
      });
      return output.Any(g=>g==null)?null:output.SelectMany(g=>g).ToList();
    }
    // Only the full ID from this turn's local history is given to Git. Select
    // a previously returned file in process, outside the command line.
    internal static string Patch(string exe,Entry entry,string name,CancellationToken ct){
      if(!entry.Names.Contains(name)||!ProjectDocuments.Supported(name))return "";
      var raw=Run(exe,entry.Root,Log+"--no-walk=unsorted --format= --patch --root --unified=3 --",new[]{entry.Id},ct);
      if(raw==null)return "";
      var text=new StringBuilder();
      bool active=false,hunk=false,oldValid=false;
      int count=0;
      foreach(string row in raw.Split('\n')){
        ct.ThrowIfCancellationRequested();
        var line=row.TrimEnd('\r');
        if(line.StartsWith("diff --git ",StringComparison.Ordinal)){
          active=hunk=oldValid=false;continue;
        }
        bool Matches(string path)=>path.Length>2&&path[1]=='/'&&FileLabel(path.Substring(2).TrimEnd('\t'))==name;
        if(!hunk&&line.StartsWith("--- ",StringComparison.Ordinal)){
          oldValid=line=="--- /dev/null"||Matches(line.Substring(4));continue;
        }
        if(!hunk&&line.StartsWith("+++ ",StringComparison.Ordinal)){
          active=oldValid&&(line=="+++ /dev/null"||Matches(line.Substring(4)));
          if(active&&++count>1)return "";
          continue;
        }
        if(!active)continue;
        if(line.StartsWith("@@ ",StringComparison.Ordinal))hunk=true;
        if(!hunk||line.Length==0)continue;
        if(line.Length>1400||ProjectDocuments.Sensitive(line)||line.Contains("PRIVATE KEY-----"))text.AppendLine("[已过滤]");
        else text.AppendLine(line);
      }
      return text.ToString();
    }
    static string Run(string exe,ProjectLink root,string command,string[] ids,CancellationToken ct,bool index=false)=>
      RunInput(exe,root,command,ids,ct,index,null);
    static string RunInput(string exe,ProjectLink root,string command,string[] ids,CancellationToken ct,bool index,string literalFile){
      ct.ThrowIfCancellationRequested();
      if(ids!=null&&(ids.Length==0||ids.Any(id=>!objectId.IsMatch(id))))return null;
      if(literalFile!=null){
        if(ids==null||!command.StartsWith(Log,StringComparison.Ordinal)||!ContributorPath(literalFile))return null;
        command="--literal-pathspecs "+command;
      }
      if(!root.Folder||!ProjectDocuments.Local(root.Path,true))return null;
      string dir=Path.Combine(root.Path,".git");
      // Require the exact bound root. No traversal to a parent or linked gitdir.
      if(!Directory.Exists(dir)||(File.GetAttributes(dir)&FileAttributes.ReparsePoint)!=0)return null;
      string args="--no-pager --no-replace-objects --no-optional-locks -c core.quotePath=false "+
        "-c log.showSignature=false -c core.fsmonitor=false -c core.hooksPath=NUL "+command;
      var start=new ProcessStartInfo(exe,args){WorkingDirectory=Path.GetDirectoryName(exe),UseShellExecute=false,
        CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
        StandardOutputEncoding=new UTF8Encoding(false)};
      var env=start.EnvironmentVariables;
      foreach(string key in env.Keys.Cast<string>().Where(k=>k.StartsWith("GIT_",StringComparison.OrdinalIgnoreCase)).ToArray())env.Remove(key);
      env["GIT_DIR"]=dir;env["GIT_WORK_TREE"]=root.Path;
      env["GIT_CONFIG_GLOBAL"]="NUL";env["GIT_CONFIG_NOSYSTEM"]="1";env["GIT_TERMINAL_PROMPT"]="0";
      env["GIT_NO_LAZY_FETCH"]="1";env["GIT_ALLOW_PROTOCOL"]="none";
      using(var p=Process.Start(start))
      using(var deadline=CancellationTokenSource.CreateLinkedTokenSource(ct)){
        void Stop(){try{if(!p.HasExited)p.Kill();}catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){}}
        using(deadline.Token.Register(Stop)){
          deadline.CancelAfter(index?12000:5500);
          try{
            p.BeginErrorReadLine();
            if(ids!=null){
              // Only verified object IDs in the revision list. A path, if
              // present, follows the stdin separator in literal-path mode.
              var bytes=Encoding.UTF8.GetBytes(string.Join("\n",ids)+"\n"+(literalFile==null?"":"--\n"+literalFile+"\n"));
              p.StandardInput.BaseStream.Write(bytes,0,bytes.Length);
            }
            p.StandardInput.Close();
            var output=new StringBuilder();
            var buf=new char[8192];int n;
            while((n=p.StandardOutput.Read(buf,0,buf.Length))>0){
              if(output.Length+n>(index?32:4)*1024*1024)return null;
              output.Append(buf,0,n);
            }
            ct.ThrowIfCancellationRequested();
            if(!p.WaitForExit(1000)||p.ExitCode!=0||deadline.IsCancellationRequested)return null;
            return output.ToString();
          }finally{Stop();}
        }
      }
    }
  }
}
