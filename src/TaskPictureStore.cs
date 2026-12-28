using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace EeveeIme {
  internal sealed partial class TaskBook {
    static IEnumerable<string> PictureIds(State s)=>s.Items.SelectMany(t=>t.Materials).SelectMany(m=>m.Pictures);
    static bool ValidPictureId(string id)=>Guid.TryParseExact(id,"N",out var guid)&&guid.ToString("N")==id;
    // Only the already re-encoded bytes from AttachedPicture are accepted.
    static bool ValidTaskJpeg(byte[] jpeg)=>jpeg!=null&&jpeg.Length>=4&&jpeg.Length<=AttachedPicture.MaxBytes&&
      jpeg[0]==255&&jpeg[1]==216&&jpeg[jpeg.Length-2]==255&&jpeg[jpeg.Length-1]==217;
    static byte[] PictureEntropy(string projectId,string taskId,string materialId,string pictureId)=>
      Encoding.UTF8.GetBytes("EEVEE.TaskPicture.v1/"+projectId+"/"+taskId+"/"+materialId+"/"+pictureId);
    string PicturePath(string pictureId){
      if(!ValidPictureId(pictureId))throw new InvalidDataException();
      return Path.Combine(Path.GetDirectoryName(path),"task-picture-"+pictureId+".dat");
    }
    readonly HashSet<string> pendingPictureDeletes=new HashSet<string>();
    void DeleteTaskPicture(string pictureId)=>DeletePictureFile(PicturePath(pictureId));
    void DeletePictureFile(string file){
      // A failed cleanup must never roll back a committed index or delete
      // any of the newly referenced files. Retry locked blobs on the next
      // commit and on close, always under their original workspace.
      try{File.Delete(file);pendingPictureDeletes.Remove(file);}
      catch{pendingPictureDeletes.Add(file);}
    }
    void RetryPictureDeletes(){
      if(pendingPictureDeletes.Count!=0)
        foreach(string file in pendingPictureDeletes.ToArray())DeletePictureFile(file);
    }
    string WriteTaskPicture(string projectId,string taskId,string materialId,byte[] jpeg){
      string id=Guid.NewGuid().ToString("N");
      var bytes=ProtectedData.Protect(jpeg,PictureEntropy(projectId,taskId,materialId,id),DataProtectionScope.CurrentUser);
      var output=new FileStream(PicturePath(id),FileMode.CreateNew,FileAccess.Write,FileShare.None);
      try{
        using(output){
          output.Write(bytes,0,bytes.Length);
          output.Flush(true);
        }
        return id;
      }catch{DeleteTaskPicture(id);throw;}
    }
    internal byte[] LoadTaskPicture(string projectId,string taskId,string materialId,string pictureId){
      lock(sync){
        if(unreadable||closed||!ValidPictureId(pictureId))return null;
        var task=LinkedTask(state,projectId,taskId);
        if(task==null||!task.Materials.Any(m=>m.Website&&m.ProjectId==projectId&&m.Id==materialId&&m.Pictures.Contains(pictureId)))return null;
        try{
          string file=PicturePath(pictureId);
          if((File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)return null;
          using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read))
          using(var reader=new BinaryReader(stream)){
            if(stream.Length<1||stream.Length>AttachedPicture.MaxBytes+65536)return null;
            var bytes=reader.ReadBytes((int)stream.Length);
            var jpeg=ProtectedData.Unprotect(bytes,PictureEntropy(projectId,taskId,materialId,pictureId),DataProtectionScope.CurrentUser);
            return ValidTaskJpeg(jpeg)?jpeg:null;
          }
        }catch{return null;}
      }
    }
  }
}
