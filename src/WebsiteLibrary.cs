using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace EeveeIme {
  // Detached snapshots for the list, detail view and transfer history.
  internal sealed class WebsiteEntry {
    internal string Id,Title,Url,Name,Hash;
    internal bool Stitched,Favorite;
    internal DateTime CreatedUtc,LastUtc;
    internal PageCandidate[] Sources;
  }
  internal sealed class WebsiteShare {
    internal WebsiteEntry Entry;
    internal DateTime WhenUtc;
    internal bool Pdf;
  }

  // The library owns only its encrypted index. The renderer owns the HTML.
  // A removed file name remains suppressed across subsequent directory scans.
  internal sealed class WebsiteLibrary {
    const int MaxBytes=16*1024*1024;
    internal const int ShareLimit=200;
    static readonly byte[] salt=Encoding.UTF8.GetBytes("EEVEE.Websites.v1");
    static readonly StringComparer Names=StringComparer.OrdinalIgnoreCase;
    readonly string root,pages,path,mutexName;

    sealed class Source {
      public string Label,Url;
    }
    sealed class Row {
      public string Id,Title,Url="",Name="",Hash="";
      public bool Stitched,Favorite;
      public long Created,Last;
      public Source[] Sources=Array.Empty<Source>();
      internal WebsiteEntry Snapshot()=>new WebsiteEntry{
        Id=Id,Title=Title,Name=Name,Url=Url,Hash=Hash,Favorite=Favorite,Stitched=Stitched,
        CreatedUtc=new DateTime(Created,DateTimeKind.Utc),LastUtc=new DateTime(Last,DateTimeKind.Utc),
        Sources=Sources.Select(s=>new PageCandidate(s.Label,s.Url)).ToArray()
      };
    }
    sealed class Transfer {
      public string Id;
      public long Ticks;
      public bool Pdf;
    }
    sealed class Index {
      public List<Row> Sites=new List<Row>();
      public List<Transfer> Shares=new List<Transfer>();
      public List<string> Hidden=new List<string>();
      internal bool Dirty;
      internal Row Find(WebsiteEntry entry){
        var row=Sites.Find(r=>r.Id==entry?.Id);
        if(row==null||row.Url!=entry.Url||row.Name!=entry.Name||row.Hash!=entry.Hash)
          throw new InvalidOperationException("这条网站记录已变化，请刷新后重试。");
        return row;
      }
      internal Row Import(WebArchive page){
        var row=new Row{
          Id=Guid.NewGuid().ToString("N"),Name=page.Name,Title=page.Title,Hash=page.Hash,
          Created=page.CreatedUtc.Ticks,Last=Math.Min(page.CreatedUtc.Ticks,DateTime.UtcNow.Ticks),Stitched=page.Stitched,
          Sources=page.Sources.Select(s=>new Source{Label=s.Label,Url=s.Url}).ToArray()
        };
        Sites.Add(row);Dirty=true;
        return row;
      }
      internal void Touch(Row row){
        // Preserve recency order when several actions share one clock tick.
        row.Last=Math.Max(DateTime.UtcNow.Ticks,Sites.Max(r=>r.Last)+1);
        Dirty=true;
      }
    }

    internal WebsiteLibrary(string folder){
      root=Path.GetFullPath(folder);
      pages=Path.Combine(root,"WebPages");
      path=Path.Combine(root,"websites-v1.dat");
      using(var sha=SHA256.Create())
        mutexName=@"Local\EEVEE.Websites."+BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(path.ToUpperInvariant())));
    }

    static bool Plain(string item)=>(File.GetAttributes(item)&FileAttributes.ReparsePoint)==0;
    static JavaScriptSerializer Json()=>new JavaScriptSerializer{MaxJsonLength=MaxBytes,RecursionLimit=12};
    Index Read(){
      try{
        if(!File.Exists(path))return new Index();
        if(!Plain(path)||new FileInfo(path).Length>MaxBytes)throw new InvalidDataException();
        byte[] plain=ProtectedData.Unprotect(File.ReadAllBytes(path),salt,DataProtectionScope.CurrentUser);
        var data=Json().Deserialize<Index>(Encoding.UTF8.GetString(plain));
        var ids=new HashSet<string>();
        var used=new HashSet<string>(data.Hidden,Names);
        foreach(var row in data.Sites){
          if(!Guid.TryParseExact(row.Id,"N",out _)||!ids.Add(row.Id)||string.IsNullOrEmpty(row.Title)||
             row.Sources==null||row.Created<=0||row.Last<=0||row.Last>DateTime.MaxValue.Ticks||row.Created>DateTime.MaxValue.Ticks||
             (row.Name==""?row.Hash!=""||!PageCandidate.Allowed(row.Url):
              row.Url!=""||!WebArchive.ValidName(row.Name)||!used.Add(row.Name)||row.Hash.Length!=64))
            throw new InvalidDataException();
        }
        if(data.Shares.Count>ShareLimit||data.Shares.Any(x=>!ids.Contains(x.Id)||x.Ticks<=0||x.Ticks>DateTime.MaxValue.Ticks))
          throw new InvalidDataException();
        return data;
      }catch{throw new InvalidOperationException("网站记录无法读取，已保留原文件。请检查本机账户和目录权限。");}
    }
    void Save(Index data){
      string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
      try{
        byte[] bytes=ProtectedData.Protect(Encoding.UTF8.GetBytes(Json().Serialize(data)),salt,DataProtectionScope.CurrentUser);
        if(bytes.Length>MaxBytes)throw new InvalidDataException();
        Directory.CreateDirectory(root);
        if(!WebArchive.LocalDirectory(root))throw new IOException();
        using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
          output.Write(bytes,0,bytes.Length);
          output.Flush(true);
        }
        if(!File.Exists(path))File.Move(temp,path);
        else{
          // A reader outside the library can briefly block the atomic rename.
          for(int attempt=0;;attempt++){
            if(!Plain(path)||!Plain(temp))throw new IOException();
            try{File.Replace(temp,path,null);break;}
            catch(IOException error)when(attempt<5){
              int code=error.HResult&0xffff;
              if(code!=32&&code!=33&&code!=1175)throw;
              Thread.Sleep(10<<attempt);
            }
          }
        }
      }catch(Exception ex){throw new InvalidOperationException("网站记录未能保存，请检查磁盘空间和目录权限。",ex);}
      finally{try{File.Delete(temp);}catch{}}
    }

    // An input panel and a background producer can both publish a page.
    // Re-read under the same lock to avoid losing a concurrent favorite.
    T Access<T>(Func<Index,T> work){
      try{
        using(var gate=new Mutex(false,mutexName)){
          try{if(!gate.WaitOne(3000))throw new InvalidOperationException("网站管理器正忙，请稍后重试。");}
          catch(AbandonedMutexException){}
          try{
            if(!WebArchive.LocalDirectory(root,allowMissing:true))throw new IOException();
            var index=Read();
            var result=work(index);
            if(index.Dirty)Save(index);
            return result;
          }finally{gate.ReleaseMutex();}
        }
      }catch(InvalidOperationException){throw;}
      catch{throw new InvalidOperationException("网站目录暂不可用，请检查本机访问权限。");}
    }
    internal WebsiteEntry[] Load()=>Access(data=>{
      if(WebArchive.LocalFolder(root)){
        var known=new HashSet<string>(data.Sites.Select(r=>r.Name).Concat(data.Hidden),Names);
        foreach(string file in Directory.EnumerateFiles(pages,"*.html",SearchOption.TopDirectoryOnly)){
          string name=Path.GetFileName(file);
          if(!known.Add(name))continue;
          var page=WebArchive.Read(root,name);
          if(page!=null)data.Import(page);
        }
      }
      return data.Sites.OrderByDescending(r=>r.Last).ThenBy(r=>r.Id).Select(r=>r.Snapshot()).ToArray();
    });
    internal WebsiteShare[] Shares()=>Access(data=>{
      var rows=data.Sites.ToDictionary(r=>r.Id);
      return data.Shares.Select(t=>new WebsiteShare{
        Entry=rows[t.Id].Snapshot(),WhenUtc=new DateTime(t.Ticks,DateTimeKind.Utc),Pdf=t.Pdf
      }).ToArray();
    });
    static string Title(string value){
      var title=(value??"").Trim();
      if(title.Length==0||title.Length>100||title.Any(char.IsControl))
        throw new InvalidOperationException("请填写 1 至 100 个字的单行网站名称。");
      return title;
    }
    internal WebsiteEntry Add(string url,string title){
      url=(url??"").Trim();
      if(!PageCandidate.Allowed(url))throw new InvalidOperationException("请输入完整的公开 http 或 https 网址，不能含登录凭据。");
      var uri=new Uri(url);
      return Access(data=>{
        var row=data.Sites.Find(r=>r.Name==""&&new Uri(r.Url).AbsoluteUri==uri.AbsoluteUri);
        if(row==null){
          row=new Row{Id=Guid.NewGuid().ToString("N"),Created=DateTime.UtcNow.Ticks,Url=url,Title=uri.IdnHost};
          data.Sites.Add(row);
        }
        if(!string.IsNullOrWhiteSpace(title))row.Title=Title(title);
        row.Favorite=true;
        data.Touch(row);
        return row.Snapshot();
      });
    }
    static InvalidOperationException Unavailable()=>new InvalidOperationException("网页文件已移动、修改或无法读取，请检查原文件。");
    internal void Track(string fileName)=>Access(data=>{
      var name=Path.GetFileName(fileName);
      if(!WebArchive.ValidName(name)||!Names.Equals(Path.Combine(pages,name),fileName))throw Unavailable();
      if(data.Hidden.Contains(name,Names))return false;
      var page=WebArchive.Read(root,name)??throw Unavailable();
      var row=data.Sites.Find(r=>Names.Equals(r.Name,name))??data.Import(page);
      if(row.Hash!=page.Hash)throw Unavailable();
      data.Touch(row);
      return true;
    });
    internal WebArchive Verify(WebsiteEntry entry)=>Access(data=>{
      var row=data.Find(entry);
      if(row.Name=="")return null; // Public URL checked when loading the index.
      var page=WebArchive.Read(root,row.Name);
      if(page==null||page.Hash!=row.Hash)throw Unavailable();
      return page;
    });
    void Update(WebsiteEntry entry,Action<Index,Row> change)=>Access(data=>{
      change(data,data.Find(entry));
      data.Dirty=true;
      return true;
    });
    internal void Favorite(WebsiteEntry entry,bool value)=>Update(entry,(data,row)=>row.Favorite=value);
    internal void Rename(WebsiteEntry entry,string title)=>Update(entry,(data,row)=>row.Title=Title(title));
    internal void Opened(WebsiteEntry entry)=>Update(entry,(data,row)=>data.Touch(row));
    internal void Shared(WebsiteEntry entry,bool pdf=false)=>Update(entry,(data,row)=>{
      data.Shares.Insert(0,new Transfer{Id=row.Id,Ticks=DateTime.UtcNow.Ticks,Pdf=pdf});
      if(data.Shares.Count>ShareLimit)data.Shares.RemoveAt(ShareLimit);
    });
    internal void ClearShares()=>Access(data=>{
      data.Shares.Clear();data.Dirty=true;
      return true;
    });
    internal void Forget(WebsiteEntry entry)=>Update(entry,(data,row)=>{
      if(row.Name!="")data.Hidden.Add(row.Name);
      data.Shares.RemoveAll(t=>t.Id==row.Id);
      data.Sites.Remove(row);
    });
  }
}
