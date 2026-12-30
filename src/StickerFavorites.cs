using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace EeveeIme {
  internal static class StickerFiles {
    internal static readonly object Sync=new object();
    internal static DirectoryInfo DirectoryFor(string root,string name,bool create){
      if(string.IsNullOrWhiteSpace(root))throw new ArgumentException(nameof(root));
      var dir=new DirectoryInfo(Path.Combine(Path.GetFullPath(root),name));
      if(create)dir.Create();
      if(dir.Exists&&(dir.Attributes&FileAttributes.ReparsePoint)!=0)
        throw new IOException("表情目录不能是链接。");
      return dir;
    }
    internal static bool Regular(FileInfo file)=>file.Exists&&(file.Attributes&FileAttributes.ReparsePoint)==0&&
      (file.Extension==".png"||file.Extension==".jpg"||file.Extension==".gif");
    internal static void WriteNew(string path,byte[] bytes){
      var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
      try{using(output)output.Write(bytes,0,bytes.Length);}
      catch{File.Delete(path);throw;}
    }
  }

  // One file per content hash. No search terms, download URLs or remote
  // identifiers are needed to reopen favorites without a network connection.
  internal sealed class StickerFavorites {
    const int PageSize=6;
    readonly string root;
    readonly Dictionary<string,DateTime> broken=new Dictionary<string,DateTime>();
    internal StickerFavorites(string root){this.root=root;}
    static string Key(FileInfo file)=>Path.GetFileNameWithoutExtension(file.Name);
    static bool IsId(string id)=>id?.Length==64&&id.All(c=>c>='0'&&c<='9'||c>='a'&&c<='f');
    DirectoryInfo Folder(bool create=false)=>StickerFiles.DirectoryFor(root,"StickerFavorites",create);
    bool Available(FileInfo file)=>StickerFiles.Regular(file)&&file.Length>0&&file.Length<=StickerImage.MaxBytes&&
      (!broken.TryGetValue(file.Name,out var stamp)||stamp!=file.LastWriteTimeUtc);
    IEnumerable<FileInfo> Entries(){
      var folder=Folder();
      if(!folder.Exists)yield break;
      foreach(var file in folder.EnumerateFiles())if(IsId(Key(file))&&Available(file))yield return file;
    }
    internal int Count {get{lock(StickerFiles.Sync)return Entries().Count();}}
    internal bool Contains(string id){
      if(!IsId(id))return false;
      lock(StickerFiles.Sync){
        var dir=Folder();
        return dir.Exists&&dir.EnumerateFiles(id+".*").Any(f=>Key(f)==id&&Available(f));
      }
    }
    internal bool Toggle(StickerImage image){
      lock(StickerFiles.Sync){
        var folder=Folder(true);
        var file=new FileInfo(Path.Combine(folder.FullName,image.Id+image.Extension));
        if(file.Exists&&!StickerFiles.Regular(file))throw new IOException("收藏文件不能是链接。");
        if(Available(file)){
          file.Delete();
          return false;
        }
        // Preserve recency even when several saves share the same clock tick.
        var latest=Entries().Select(item=>item.LastWriteTimeUtc).DefaultIfEmpty().Max();
        var stamp=DateTime.UtcNow;
        if(latest>=stamp&&latest<DateTime.MaxValue)stamp=latest.AddTicks(1);
        string temp=Path.Combine(folder.FullName,Guid.NewGuid().ToString("N")+".tmp");
        StickerFiles.WriteNew(temp,image.Bytes);
        try{
          File.SetLastWriteTimeUtc(temp,stamp);
          if(file.Exists)File.Replace(temp,file.FullName,null);
          else File.Move(temp,file.FullName);
          broken.Remove(file.Name);
          return true;
        }finally{File.Delete(temp);}
      }
    }
    internal StickerImage[] Page(int page){
      if(page<1||page>int.MaxValue/PageSize)return Array.Empty<StickerImage>();
      lock(StickerFiles.Sync){
        var result=new List<StickerImage>(PageSize);
        var files=Entries().OrderByDescending(f=>f.LastWriteTimeUtc).ThenBy(f=>f.Name,StringComparer.Ordinal);
        foreach(var file in files.Skip((page-1)*PageSize)){
          try{
            using(var input=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.Read))
            using(var reader=new BinaryReader(input)){
              if(input.Length>StickerImage.MaxBytes)throw new InvalidDataException();
              var image=StickerImage.Decode(reader.ReadBytes((int)input.Length));
              if(image.Id!=Key(file)||image.Extension!=file.Extension)throw new InvalidDataException();
              result.Add(image);
              if(result.Count==PageSize)break;
            }
          }catch(InvalidDataException){broken[file.Name]=file.LastWriteTimeUtc;}
           catch(IOException){}catch(UnauthorizedAccessException){}
        }
        return result.ToArray();
      }
    }
  }
}
