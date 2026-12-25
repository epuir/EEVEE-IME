#if CHECK
using System;
using System.IO.MemoryMappedFiles;
using System.Threading;

namespace EeveeIme {
  internal static partial class Checks {
    static void CheckDraftPictures(){
      uint caller=(uint)System.Diagnostics.Process.GetCurrentProcess().Id;
      string id=Guid.NewGuid().ToString("N"),field="@pics:"+id;
      bool Rejected(uint pid,string text){
        try{DraftPictures.Read(pid,text,CancellationToken.None);return false;}
        catch(InvalidOperationException){return true;}
      }
      using(var mapping=MemoryMappedFile.CreateNew(@"Local\EEVEE.Draft."+caller+"."+id,8+8*4*4))
      using(var view=mapping.CreateViewAccessor()){
        view.Write(0,8);view.Write(4,4);
        for(int i=0;i<32;i++)view.Write(8+i*4,0xff22dd44u);
        var pics=DraftPictures.Read(caller,field,CancellationToken.None);
        Assert(pics.Length==1&&pics[0].Thumbnail.PixelWidth==8&&pics[0].Thumbnail.PixelHeight==4&&
          pics[0].Jpeg[0]==255&&pics[0].Jpeg[1]==216,"Pictures: process-bound pixel snapshot becomes JPEG");
        Assert(Rejected(caller+1,field)&&Rejected(caller,field+"1")&&Rejected(caller,field+id+id+id+id)&&
          Rejected(caller,"@pics:..\\sample"),"Pictures: reject mismatched caller, paths, malformed or excess images");
        view.Write(0,int.MaxValue);
        Assert(Rejected(caller,field),"Pictures: reject bad dimensions before allocating");
      }
      Assert(Rejected(caller,field),"Pictures: closed draft no longer readable");
    }
  }
}
#endif
