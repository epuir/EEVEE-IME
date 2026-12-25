using System;
using System.IO.MemoryMappedFiles;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EeveeIme {
  // Only the originating process's random, bounded, pixel-only mappings
  // are accepted. No clipboard calls, file names or external URLs on the wire.
  internal static class DraftPictures {
    const string Prefix="@pics:";
    internal static AttachedPicture[] Read(uint caller,string field,CancellationToken ct){
      const string unavailable="图片已失效，请重新添加后再生成";
      if(caller==0||field==null||!field.StartsWith(Prefix,StringComparison.Ordinal))
        throw new InvalidOperationException(unavailable);
      var ids=field.Substring(Prefix.Length);
      if(ids.Length<32||ids.Length%32!=0||ids.Length>32*AttachedPicture.MaxCount)
        throw new InvalidOperationException(unavailable);
      var batch=new AttachedPicture[ids.Length/32];
      try{
        for(int i=0;i<batch.Length;i++){
          ct.ThrowIfCancellationRequested();
          if(!Guid.TryParseExact(ids.Substring(32*i,32),"N",out var id))throw new FormatException();
          string key=@"Local\EEVEE.Draft."+caller+"."+id.ToString("N");
          using(var map=MemoryMappedFile.OpenExisting(key,MemoryMappedFileRights.Read))
          using(var header=map.CreateViewAccessor(0,8,MemoryMappedFileAccess.Read)){
            int w=header.ReadInt32(0),h=header.ReadInt32(4);
            if(w<1||h<1||w>1920||h>1920)throw new FormatException();
            var data=new byte[w*h*4];
            using(var pixels=map.CreateViewAccessor(8,data.Length,MemoryMappedFileAccess.Read)){
              if(pixels.ReadArray(0,data,0,data.Length)!=data.Length)throw new FormatException();
            }
            var image=BitmapSource.Create(w,h,96,96,PixelFormats.Bgr32,null,data,w*4);
            batch[i]=AttachedPicture.FromBitmap(image);
          }
        }
        return batch;
      }catch(OperationCanceledException){throw;}
       catch(Exception){throw new InvalidOperationException(unavailable);}
    }
  }
}
