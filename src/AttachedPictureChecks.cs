#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EeveeIme {
  internal static partial class Checks {
    static void CheckAttachedPictures(){
      bool Rejected(Action action){
        try{action();return false;}catch(InvalidOperationException){return true;}
      }
      BitmapSource Sample(int width,int height,bool noise=false){
        var bytes=new byte[width*height*4];
        if(noise)new Random(42).NextBytes(bytes);
        return BitmapSource.Create(width,height,96,96,noise?PixelFormats.Bgr32:PixelFormats.Bgra32,null,bytes,width*4);
      }
      var sample=Sample(60,32);
      var plain=new DataObject(DataFormats.UnicodeText,"保留文本");
      var data=new DataObject(DataFormats.Bitmap,sample);
      Assert(AttachedPicture.CanPaste(data)&&!AttachedPicture.CanPaste(plain)&&!AttachedPicture.CanPaste(null),
        "Pictures: bitmap paste recognized without intercepting ordinary text");
      var copy=AttachedPicture.Paste(data,1).Single();
      var pixels=new byte[60*32*4];
      new FormatConvertedBitmap(copy.Thumbnail,PixelFormats.Bgr32,null,0).CopyPixels(pixels,60*4,0);
      Assert(copy.Jpeg[0]==255&&copy.Jpeg[1]==216&&pixels[0]>=250&&pixels[1]>=250&&pixels[2]>=250,
        "Pictures: transparent background flattened to white JPEG");
      data.SetData("PNG",new byte[0]);
      Assert(AttachedPicture.Paste(data,1).Single().Thumbnail.PixelWidth==60,"Pictures: bitmap fallback for empty PNG clipboard data");
      var formats=new BitmapEncoder[]{new PngBitmapEncoder(),new JpegBitmapEncoder(),new BmpBitmapEncoder(),new GifBitmapEncoder()};
      var dir=Directory.CreateDirectory(Path.Combine(folder,"attached-pictures")).FullName;
      string[] paths=new[]{".PNG",".jpg",".bmp",".gif"}.Select(ext=>Path.Combine(dir,"sample"+ext)).ToArray();
      for(int i=0;i<paths.Length;i++){
        formats[i].Frames.Add(BitmapFrame.Create(sample));
        using(var stream=File.Create(paths[i]))formats[i].Save(stream);
      }
      using(var bytes=new MemoryStream(File.ReadAllBytes(paths[0]))){
        bytes.Position=5;
        var png=new DataObject("PNG",bytes);
        Assert(AttachedPicture.CanPaste(png)&&AttachedPicture.Paste(png,1).Single().Thumbnail.PixelWidth==60&&bytes.Position==5,
          "Pictures: screenshot PNG accepted without consuming the clipboard stream");
      }
      var files=new DataObject(DataFormats.FileDrop,paths);
      var pictures=Task.Run(()=>AttachedPicture.Read(paths,AttachedPicture.MaxCount)).GetAwaiter().GetResult();
      Assert(AttachedPicture.CanPaste(files)&&AttachedPicture.Paste(files,4).Length==4&&
             pictures.All(p=>p.Thumbnail.IsFrozen&&p.Thumbnail.PixelHeight==32),
        "Pictures: copied files and worker-thread decoding produce shareable thumbnails");
      var meta=new BitmapMetadata("jpg");
      meta.SetQuery("/app1/ifd/{ushort=274}",(ushort)6);
      meta.SetQuery("/app1/ifd/{ushort=270}","Private Photo");
      var camera=new JpegBitmapEncoder();
      camera.Frames.Add(BitmapFrame.Create(sample,null,meta,null));
      using(var output=File.Create(paths[1]))camera.Save(output);
      var rotated=AttachedPicture.Read(new[]{paths[1]},1).Single();
      Assert(rotated.Thumbnail.PixelWidth==32&&rotated.Thumbnail.PixelHeight==60&&
             !System.Text.Encoding.ASCII.GetString(rotated.Jpeg).Contains("Private Photo"),
        "Pictures: orient phone photos and remove camera metadata");
      Assert(Rejected(()=>AttachedPicture.Paste(data,0))&&Rejected(()=>AttachedPicture.Read(paths,3))&&
             Rejected(()=>AttachedPicture.Read(paths.Concat(paths).ToArray(),8)),
        "Pictures: single and batch limits enforced before reading");
      File.WriteAllText(paths[0],"invalid");
      Assert(Rejected(()=>AttachedPicture.Read(paths,4))&&Rejected(()=>AttachedPicture.Read(new[]{"invalid.txt"},1)),
        "Pictures: corrupt image cancels the batch without holding input files open");
      using(var big=File.Create(paths[0]))big.SetLength(21*1024*1024);
      Assert(Rejected(()=>AttachedPicture.Read(paths,4))&&Rejected(()=>AttachedPicture.FromBitmap(Sample(16385,1))),
        "Pictures: oversized files and edges refused");
      var noisy=AttachedPicture.FromBitmap(Sample(2400,1200,true));
      Assert(noisy.Jpeg.Length<=AttachedPicture.MaxBytes&&noisy.Thumbnail.PixelWidth==144&&
             Math.Abs(noisy.Thumbnail.PixelHeight-72)<=1,"Pictures: noisy images shrink to fit transport and keep aspect ratio");
      foreach(var path in paths)File.Delete(path);
    }
  }
}
#endif
