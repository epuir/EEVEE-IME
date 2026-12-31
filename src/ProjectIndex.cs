using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace EeveeIme {
  // A cache is never an authority. The caller supplies a file from this turn's
  // grants; every lookup rechecks the path, including parents and reparse points.
  internal sealed class ProjectIndex {
    static readonly ConcurrentDictionary<string,ProjectIndex> stores=new ConcurrentDictionary<string,ProjectIndex>(StringComparer.OrdinalIgnoreCase);
    internal static ProjectIndex Open(string root)=>root==null?new ProjectIndex(null):stores.GetOrAdd(root,r=>new ProjectIndex(r));
    readonly string directory,grants;
    readonly long accessStamp;
    ProjectIndex(string root){
      if(root==null)return;
      directory=Path.Combine(root,"project-index-v1");
      grants=Path.Combine(root,TaskBook.WorkspaceFile);
      accessStamp=File.GetLastWriteTimeUtc(grants).Ticks;
    }
    readonly object gate=new object();
    readonly Dictionary<string,Entry> files=new Dictionary<string,Entry>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,FileSystemWatcher> watchers=new Dictionary<string,FileSystemWatcher>(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> changes=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly CancellationTokenSource lifetime=new CancellationTokenSource();
    internal bool Has(string path){lock(gate)return files.ContainsKey(path);}
    Timer timer;
    long memory;
    const int Budget=48*1024*1024;
    sealed class Entry {
      internal readonly SemaphoreSlim Lock=new SemaphoreSlim(1,1);
      internal long Used;
      internal volatile byte[] Packed;
      internal string Version;
    }
#if CHECK
    internal int Built,Reused;
#endif
    static bool Recoverable(Exception ex)=>ex is IOException||ex is UnauthorizedAccessException||ex is InvalidDataException||
      ex is CryptographicException||ex is System.Security.SecurityException||ex is NotSupportedException||ex is ArgumentException||
      ex is System.Xml.XmlException;
    static string Id(string path){
      using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(path.ToUpperInvariant()))).Replace("-","");
    }
    string Target(string path)=>Path.Combine(directory,Id(path)+".idx");
    static void Delete(string path){
      try{File.Delete(path);}catch(Exception e)when(Recoverable(e)){}
    }
    internal static void Invalidate(string root,bool clearFiles=true){
      if(root==null)return;
      if(!clearFiles&&stores.TryGetValue(root,out var open)&&File.GetLastWriteTimeUtc(open.grants).Ticks==open.accessStamp)return;
      if(stores.TryRemove(root,out var index)){
        index.lifetime.Cancel();
        lock(index.gate){
          index.timer?.Dispose();
          foreach(var w in index.watchers.Values)w.Dispose();
          index.watchers.Clear();index.files.Clear();index.changes.Clear();index.memory=0;
        }
      }
      if(!clearFiles)return;
      // Only remove our own disposable encrypted records, never source files.
      try{
        string dir=Path.Combine(root,"project-index-v1");
        if(Directory.Exists(dir)&&(File.GetAttributes(dir)&FileAttributes.ReparsePoint)==0)
          foreach(var f in Directory.EnumerateFiles(dir,"*.idx"))if(Path.GetFileNameWithoutExtension(f).Length==64)Delete(f);
      }catch(Exception e)when(Recoverable(e)){}
    }
#if CHECK
    internal void DropMemory(){
      lock(gate){foreach(var e in files.Values)e.Packed=null;memory=0;}
    }
#endif
    void Watch(string path){
      if(directory==null||watchers.Count>=64)return;
      var dir=Path.GetDirectoryName(path);
      if(watchers.ContainsKey(dir))return;
      try{
        var watcher=new FileSystemWatcher(dir){
          NotifyFilter=NotifyFilters.LastWrite|NotifyFilters.FileName|NotifyFilters.Size|NotifyFilters.Attributes
        };
        watcher.Changed+=(_,e)=>Changed(e.FullPath);
        watcher.Created+=(_,e)=>Changed(e.FullPath);
        watcher.Deleted+=(_,e)=>Changed(e.FullPath);
        watcher.Renamed+=(_,e)=>{Changed(e.OldFullPath);Changed(e.FullPath);};
        watcher.EnableRaisingEvents=true;
        watchers[dir]=watcher;
      }catch(Exception e)when(Recoverable(e)||e is System.ComponentModel.Win32Exception){}
    }
    void Changed(string path){
      lock(gate){
        if(lifetime.IsCancellationRequested||!files.ContainsKey(path))return;
        changes.Add(path);
        if(timer==null)timer=new Timer(Update,null,Timeout.Infinite,Timeout.Infinite);
        timer.Change(650,Timeout.Infinite);
      }
    }
    void Update(object unused){
      string[] pending;
      lock(gate){pending=changes.ToArray();changes.Clear();}
      foreach(var path in pending){
        if(lifetime.IsCancellationRequested)return;
        try{
          // A different process may have revoked the grant since the last
          // request. Wait for the next authorized catalog before touching files.
          if(File.GetLastWriteTimeUtc(grants).Ticks!=accessStamp)return;
          // Excel often saves by renaming a temporary file over the original.
          if(!ProjectDocuments.Local(path,false)){
            lock(gate){
              if(files.TryGetValue(path,out var old)){memory-=old.Packed?.Length??0;files.Remove(path);}
              Delete(Target(path));
            }
          }else Read(path,null,lifetime.Token);
        }catch(OperationCanceledException){return;}
        catch(Exception e)when(Recoverable(e)){/* Locked during save. Retry on next lookup. */}
      }
    }

    // A stamp detects ordinary saves. Also hash the compressed workbook so
    // copies preserving mtime and size cannot serve stale visible cells.
    static string Stamp(string path,bool table){
      var file=new FileInfo(path);
      string stamp=file.Length+"-"+file.LastWriteTimeUtc.Ticks+"-"+file.CreationTimeUtc.Ticks;
      if(!table||file.Length>128L*1024*1024)return stamp;
      using(var hash=SHA256.Create())
      using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
        return stamp+"-"+Convert.ToBase64String(hash.ComputeHash(stream));
    }
    // A compact per-file bigram filter can rule out absent Chinese terms
    // without inflating the workbook. All positives still need an exact match.
    const int Filter=8192;
    static int Pair(char a,char b)=>a>=0x3400&&a<=0x9fff&&b>=0x3400&&b<=0x9fff?(a*397^b)&65535:-1;
    static byte[] Pack(string stamp,string text,CancellationToken token){
      var filter=new byte[Filter];
      for(int i=1;i<text.Length;i++){
        if((i&65535)==0)token.ThrowIfCancellationRequested();
        int k=Pair(text[i-1],text[i]);
        if(k>=0)filter[k>>3]|=(byte)(1<<(k&7));
      }
      using(var block=new MemoryStream()){
        var writer=new BinaryWriter(block);
        writer.Write(stamp);writer.Write(text.Length);writer.Write(filter);writer.Flush();
        using(var zip=new DeflateStream(block,CompressionLevel.Fastest,true))
        using(var output=new StreamWriter(zip,new UTF8Encoding(false)))output.Write(text);
        return block.ToArray();
      }
    }
    static string Unpack(byte[] data,string stamp,string key,CancellationToken token){
      if(data==null)return null;
      using(var raw=new MemoryStream(data,false))
      using(var reader=new BinaryReader(raw)){
        if(reader.ReadString()!=stamp)return null;
        int size=reader.ReadInt32();
        var bits=reader.ReadBytes(Filter);
        if(size<0||size>256*1024*1024||bits.Length!=Filter)return null;
        if(!string.IsNullOrEmpty(key))for(int i=1;i<key.Length;i++){
          int k=Pair(key[i-1],key[i]);
          if(k>=0&&(bits[k>>3]&(1<<(k&7)))==0)return "";
        }
        using(var zip=new DeflateStream(raw,CompressionMode.Decompress))
        using(var input=new StreamReader(zip,Encoding.UTF8)){
          var buffer=new char[16384];
          var result=new StringBuilder(Math.Min(size,65536));
          int n;
          while((n=input.Read(buffer,0,buffer.Length))>0){
            token.ThrowIfCancellationRequested();
            if(result.Length+n>size)return null;
            result.Append(buffer,0,n);
          }
          return result.Length==size?result.ToString():null;
        }
      }
    }
    byte[] Load(string path){
      try{
        var file=new FileInfo(Target(path));
        if(file.Exists&&file.Length<=Budget)
          return ProtectedData.Unprotect(File.ReadAllBytes(file.FullName),Encoding.UTF8.GetBytes(file.Name),DataProtectionScope.CurrentUser);
      }catch(Exception e)when(Recoverable(e)){}
      return null;
    }
    void Save(string path,Entry entry,byte[] data){
      if(data.Length>Budget)return;
      string dest=Target(path),temp=dest+"."+Guid.NewGuid().ToString("N");
      try{
        var cipher=ProtectedData.Protect(data,Encoding.UTF8.GetBytes(Path.GetFileName(dest)),DataProtectionScope.CurrentUser);
        Directory.CreateDirectory(directory);
        if((File.GetAttributes(directory)&FileAttributes.ReparsePoint)!=0)return;
        File.WriteAllBytes(temp,cipher);
        lock(gate){
          if(lifetime.IsCancellationRequested||File.GetLastWriteTimeUtc(grants).Ticks!=accessStamp||
             !files.TryGetValue(path,out var slot)||slot!=entry)return;
          if(File.Exists(dest))File.Replace(temp,dest,null);
          else File.Move(temp,dest);
        }
      }catch(Exception e)when(Recoverable(e)){}
      finally{Delete(temp);}
    }
    void Remember(string path,Entry entry,byte[] data){
      lock(gate){
        if(!files.TryGetValue(path,out var slot)||slot!=entry||entry.Packed==data)return;
        memory-=entry.Packed?.Length??0;
        entry.Packed=data.Length<=Budget?data:null;
        memory+=entry.Packed?.Length??0;
        if(memory>Budget)foreach(var old in files.Values.Where(f=>f.Packed!=null).OrderBy(f=>f.Used)){
          memory-=old.Packed.Length;old.Packed=null;
          if(memory<=Budget*3/4)break;
        }
      }
    }
    internal string Read(string path,string key,CancellationToken token){
      token.ThrowIfCancellationRequested();
      if(lifetime.IsCancellationRequested||!ProjectDocuments.Local(path,false))return "";
      bool excel=ProjectSpreadsheet.Supports(path);
      string ext=Path.GetExtension(path).ToLowerInvariant();
      bool table=excel||ext==".csv"||ext==".tsv";
      Entry entry;
      lock(gate){
        if(lifetime.IsCancellationRequested)return "";
        if(!files.TryGetValue(path,out entry)){
          files[path]=entry=new Entry();
          // Prefer table folders for notifications in large source trees.
          // A fresh stamp check on every read covers missed/overflowed events.
          if(table||watchers.Count<24)Watch(path);
        }
        entry.Used=DateTime.UtcNow.Ticks;
      }
      entry.Lock.Wait(token);
      try{
        for(int attempt=0;attempt<2;attempt++){
          token.ThrowIfCancellationRequested();
          if(lifetime.IsCancellationRequested||!ProjectDocuments.Local(path,false))return "";
          string stamp=Stamp(path,table);
          var packed=entry.Packed??(!excel||directory==null?null:Load(path));
          // Only filtered, visible worksheet values reach disk. Code and
          // ordinary documents use the same index with a bounded RAM cache.
          if(!excel){
            if(packed!=null&&entry.Version==stamp)return Encoding.UTF8.GetString(packed);
            string raw=ProjectDocuments.Read(path,token).Replace("\r\n","\n").Replace('\r','\n');
            if(Stamp(path,table)!=stamp)continue;
            entry.Version=stamp;
            Remember(path,entry,Encoding.UTF8.GetBytes(raw));
            return raw;
          }
          string text=null;
          try{text=Unpack(packed,stamp,key,token);}catch(Exception e)when(Recoverable(e)){}
          if(text!=null){
#if CHECK
            Interlocked.Increment(ref Reused);
#endif
            Remember(path,entry,packed);
            return text;
          }
          text=string.Join("\n",ProjectSpreadsheet.Lines(path,token));
          token.ThrowIfCancellationRequested();
          if(lifetime.IsCancellationRequested||!ProjectDocuments.Local(path,false))return "";
          if(Stamp(path,table)!=stamp)continue;
          packed=Pack(stamp,text,token);
          if(directory!=null)Save(path,entry,packed);
          Remember(path,entry,packed);
#if CHECK
          Interlocked.Increment(ref Built);
#endif
          return text;
        }
        throw new IOException("工作簿正在保存，请稍后再查");
      }finally{entry.Lock.Release();}
    }
  }
}
