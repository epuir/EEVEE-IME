using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace EeveeIme {
  // The address book stores a name and an HTTPS root only. All candidate
  // receipts are short-lived, per-process and kept solely in memory.
  internal sealed class SiteMemory {
    const int Limit=128;
    readonly string path;
    readonly object sync=new object();
    readonly List<KeyValuePair<string,string>> entries=new List<KeyValuePair<string,string>>();
    readonly Dictionary<string,Visit> pending=new Dictionary<string,Visit>();
    int epoch;
    bool enabled=true;
    string problem;
    internal sealed class Visit {
      internal string Owner,Name,Recall;
      internal int Epoch;
      internal DateTime Started;
      internal string[] Options;
      internal bool Done;
    }
    internal SiteMemory(string folder){
      path=Path.Combine(folder,"sites.v1");
      try{
        if(!File.Exists(path))return;
        if(new FileInfo(path).Length>128*1024)throw new InvalidDataException();
        var bytes=ProtectedData.Unprotect(File.ReadAllBytes(path),null,DataProtectionScope.CurrentUser);
        var lines=Encoding.UTF8.GetString(bytes).Split('\n');
        if(lines.Length>Limit+1||lines[0]!="1"&&lines[0]!="0")throw new InvalidDataException();
        enabled=lines[0]=="1";
        foreach(string line in lines.Skip(1)){
          var pair=line.Split('\t');
          if(pair.Length!=2||pair[0]!=SiteNavigation.SiteName(pair[0])||!Allowed(pair[1],""))throw new InvalidDataException();
          entries.Add(new KeyValuePair<string,string>(pair[0],pair[1]));
        }
      }catch{
        enabled=false;entries.Clear();
        problem="官网记忆无法读取，已暂停。可清空后重新开启。";
      }
    }
    static bool Allowed(string url,string exclude)=>SiteNavigation.IsHome(url)&&RecentPagePolicy.PublicUrl(url,exclude)!=null;
    internal string Problem{get{lock(sync)return problem;}}
    internal bool Enabled{
      get{lock(sync)return enabled;}
      set{lock(sync){
        if(value==enabled)return;
        if(problem!=null)throw new InvalidOperationException(problem);
        Save(value,entries.ToArray());Invalidate();
      }}
    }
    internal KeyValuePair<string,string>[] Snapshot(){lock(sync)return entries.ToArray();}
    void Invalidate(){epoch++;pending.Clear();}
    void Save(bool active,KeyValuePair<string,string>[] rows){
      string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
      try{
        var text=string.Join("\n",new[]{active?"1":"0"}.Concat(rows.Select(p=>p.Key+"\t"+p.Value)));
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllBytes(tmp,ProtectedData.Protect(Encoding.UTF8.GetBytes(text),null,DataProtectionScope.CurrentUser));
        if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
        enabled=active;entries.Clear();entries.AddRange(rows);problem=null;
      }catch{throw new InvalidOperationException("官网记忆未能保存，请重试。");}
      finally{try{File.Delete(tmp);}catch{}}
    }
    internal void Forget(string name){
      lock(sync){
        if(problem!=null)throw new InvalidOperationException(problem);
        Save(enabled,entries.Where(p=>!Same(p.Key,name)).ToArray());Invalidate();
      }
    }
    internal void Clear(){lock(sync){Save(enabled,Array.Empty<KeyValuePair<string,string>>());Invalidate();}}
    static bool Same(string x,string y)=>string.Equals(x,y,StringComparison.OrdinalIgnoreCase);

    internal Visit Begin(string prompt,string owner){
      if(string.IsNullOrEmpty(owner))return null;
      string name=SiteNavigation.SiteName(prompt);
      if(name==null||SiteNavigation.SiteName(name)!=name||DialogueBook.IsSensitive(prompt))return null;
      var known=SiteNavigation.Direct(name);
      lock(sync){
        if(!enabled||problem!=null)return null;
        var url=entries.FirstOrDefault(p=>known!=null?p.Value==known.Value:Same(p.Key,name)).Value;
        return new Visit{Owner=owner,Name=name,Epoch=epoch,Started=DateTime.UtcNow,
          Recall=Allowed(url,RecentPages.ExcludedHosts)?url:null};
      }
    }

    // Called before each visible packet, including the very first one. The
    // native receipt can arrive before the optional web search completes.
    internal void Offer(Visit visit,string turn,PublicSearch search,CommandChoice[] rows){
      if(visit==null||visit.Recall!=null||search==null||string.IsNullOrEmpty(turn))return;
      var options=rows.Take(CommandChoice.MaxRows).Select(c=>Allowed(c.Value,RecentPages.ExcludedHosts)&&
        search.SiteMatch(visit.Name,c.Value)?c.Value:null).ToArray();
      if(!options.Any(u=>u!=null))return;
      lock(sync){
        if(!enabled||visit.Done||visit.Epoch!=epoch)return;
        if(pending.Count>=64&&!pending.ContainsKey(turn))pending.Remove(pending.OrderBy(x=>x.Value.Started).First().Key);
        visit.Options=options;pending[turn]=visit;
      }
    }
    internal bool Receipt(string owner,string message){
      if(message==null||message.Length<37||message.Length>40||!message.StartsWith("ic\t",StringComparison.Ordinal)||
        message[35]!='\t'||message.Length>37&&message[36]=='0')return false;
      int index=0;
      for(int i=36;i<message.Length;i++){
        int digit=message[i]-'0';
        if(digit<0||digit>9)return false;
        index=index*10+digit;
      }
      return index<CommandChoice.MaxRows&&Confirm(owner,message.Substring(3,32),index);
    }
    internal bool Confirm(string owner,string turn,int index,string inserted=null){
      lock(sync){
        if(!enabled||string.IsNullOrEmpty(turn)||!pending.TryGetValue(turn,out var visit)||visit.Owner!=owner)return false;
        pending.Remove(turn);visit.Done=true;
        if(index<0||index>=visit.Options.Length||visit.Started<DateTime.UtcNow.AddMinutes(-15))return false;
        var url=visit.Options[index];
        if(!Allowed(url,RecentPages.ExcludedHosts)||inserted!=null&&inserted!=url)return false;
        var pair=new KeyValuePair<string,string>(visit.Name,url);
        var next=new[]{pair}.Concat(entries.Where(p=>!Same(p.Key,pair.Key)&&p.Value!=url)).Take(Limit).ToArray();
        try{Save(enabled,next);return true;}
        catch(InvalidOperationException e){problem=e.Message;enabled=false;Invalidate();return false;}
      }
    }
  }
}
