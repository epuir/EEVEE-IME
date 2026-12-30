#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EeveeIme {
  internal static class StickerImageChecks {
    static void Check(bool ok,string reason){
      if(!ok)throw new Exception("Sticker image: "+reason);
    }
    static byte[] Encode(BitmapEncoder encoder,int width,int count=1){
      var pixels=Enumerable.Repeat((byte)205,width*4*8).ToArray();
      var bitmap=BitmapSource.Create(width,8,96,96,PixelFormats.Bgra32,null,pixels,width*4);
      for(int i=0;i<count;i++)encoder.Frames.Add(BitmapFrame.Create(bitmap));
      using(var output=new MemoryStream()){encoder.Save(output);return output.ToArray();}
    }
    static void Reject(byte[] bytes){
      try{StickerImage.Decode(bytes);}
      catch(InvalidDataException){return;}
      throw new Exception("Sticker image: invalid bytes accepted");
    }
    internal static void Run(){
      Reject(null);
      Reject(new byte[StickerImage.MaxBytes+1]);
      Reject(Encode(new BmpBitmapEncoder(),2));
      Reject(Encode(new PngBitmapEncoder(),2049));
      var bad=Encode(new GifBitmapEncoder(),4);
      bad[7]=100;
      Reject(bad);
      var malformed=Encode(new PngBitmapEncoder(),4);
      Array.Clear(malformed,8,malformed.Length-16);
      Reject(malformed);
      var gif=Encode(new GifBitmapEncoder(),8,2);
      Reject(gif.Take(gif.Length-1).ToArray());
      var animated=Task.Run(()=>StickerImage.Decode(gif)).GetAwaiter().GetResult();
      Check(animated.Animated&&animated.Preview.IsFrozen&&animated.Preview.PixelWidth==8,"worker GIF first frame");
      var picture=StickerImage.Decode(Encode(new JpegBitmapEncoder(),640));
      Check(picture.Preview.PixelWidth==320&&!picture.Animated&&picture.Extension==".jpg","JPEG thumbnail");
      string root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"EEVEE-sticker-"+Guid.NewGuid().ToString("N"))).FullName;
      try{
        var favorites=new StickerFavorites(root);
        Check(favorites.Count==0&&!favorites.Contains("../")&&!favorites.Contains(null),"empty favorites and invalid ID");
        var rows=Enumerable.Range(1,8).Select(i=>StickerImage.Decode(Encode(new PngBitmapEncoder(),i))).ToArray();
        foreach(var item in rows)Check(favorites.Toggle(item)&&favorites.Contains(item.Id),"favorite added");
        favorites=new StickerFavorites(root);
        Check(favorites.Count==8&&favorites.Page(1).Select(p=>p.Id).SequenceEqual(rows.Reverse().Take(6).Select(p=>p.Id))&&
          favorites.Page(2).Length==2&&favorites.Page(int.MaxValue).Length==0,"newest first, page and restart");
        var corrupt=Path.Combine(root,"StickerFavorites",rows[7].Id+".png");
        File.WriteAllBytes(corrupt,rows[2].Bytes);
        Check(favorites.Page(1).Length==6&&favorites.Count==7&&!favorites.Contains(rows[7].Id),"bad favorite isolated");
        Check(favorites.Toggle(rows[7])&&favorites.Page(1)[0].Id==rows[7].Id,"repair");
        Check(favorites.Toggle(animated),"save GIF");
        var file=Task.Run(()=>animated.ForClipboard(root)).GetAwaiter().GetResult();
        Check(!favorites.Toggle(animated)&&!favorites.Contains(animated.Id)&&file.ContainsImage()&&file.ContainsFileDropList()&&
          File.ReadAllBytes(file.GetFileDropList()[0]).SequenceEqual(gif),"GIF transfer survives removal");
        var png=rows[0].ForClipboard(root);
        Check(png.GetData("PNG") is Stream&&png.GetImage().IsFrozen,"PNG stream and bitmap");
        Check(picture.ForClipboard(root).GetImage().PixelWidth==640,"clipboard uses full image");
        var temporary=Path.Combine(root,"StickerTransfer");
        string other=Path.Combine(temporary,"keep.gif");
        File.WriteAllText(other,"other");
        for(int i=0;i<12;i++)rows[1].ForClipboard(root);
        Check(Directory.GetFiles(temporary).Length==13&&File.Exists(other),"bounded transfer cache");
        Parallel.For(0,8,i=>favorites.Toggle(picture));
        Check(favorites.Count==8&&!favorites.Contains(picture.Id),"concurrent toggles");
      }finally{Directory.Delete(root,true);}
      Console.WriteLine("OK Sticker images: bounded decoding, offline favorites, image and file transfer");
    }
  }
}
#endif
