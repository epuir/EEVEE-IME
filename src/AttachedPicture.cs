using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EeveeIme {
  // Immutable per-draft snapshot. No paths, clipboard handles, original bytes,
  // color profiles or camera metadata are retained after conversion.
  internal sealed class AttachedPicture {
    internal const int MaxCount=4,MaxBytes=1024*1024;
    const int FileLimit=20*1024*1024,PixelLimit=32000000,Edge=2304;
    internal const string Filter="图片文件 (*.png;*.jpg;*.jpeg;*.bmp;*.gif)|*.png;*.jpg;*.jpeg;*.bmp;*.gif";
    static readonly string[] extensions={".png",".jpg",".jpeg",".bmp",".gif"};
    static readonly string[] pngFormats={"PNG","image/png"};
    internal readonly byte[] Jpeg;
    internal readonly BitmapSource Thumbnail;
    internal readonly bool SnapshotOnly;
    // These JPEGs have already been normalized by the snapshot editor.
    // They go directly to a private summary turn, never into a composer.
    internal static AttachedPicture ForSnapshot(byte[] jpeg)=>new AttachedPicture(jpeg);
    AttachedPicture(byte[] jpeg){
      if(jpeg==null||jpeg.Length<4||jpeg.Length>MaxBytes||jpeg[0]!=255||jpeg[1]!=216||
        jpeg[jpeg.Length-2]!=255||jpeg[jpeg.Length-1]!=217)throw new BadPicture("保存的图片已损坏");
      SnapshotOnly=true;Jpeg=jpeg;
    }

    AttachedPicture(byte[] jpeg,int w,int h){
      Jpeg=jpeg;
      var small=new BitmapImage();
      using(var stream=new MemoryStream(jpeg,false)){
        small.BeginInit();small.CacheOption=BitmapCacheOption.OnLoad;small.StreamSource=stream;
        if(w>=h)small.DecodePixelWidth=Math.Min(w,144);
        else small.DecodePixelHeight=Math.Min(h,144);
        small.EndInit();small.Freeze();
      }
      Thumbnail=small;
    }
    sealed class BadPicture:InvalidOperationException {
      internal BadPicture(string reason):base(reason){}
    }
    static void Capacity(int count,int remaining){
      if(count>MaxCount||count>remaining)throw new BadPicture("每轮最多添加 "+MaxCount+" 张图片，请先移除部分图片。");
    }
    internal static bool IsImagePath(string path)=>path!=null&&extensions.Any(ext=>path.EndsWith(ext,StringComparison.OrdinalIgnoreCase));
    static string[] Paths(IDataObject data)=>data.GetDataPresent(DataFormats.FileDrop,false)?
      (data.GetData(DataFormats.FileDrop,false) as string[]):null;
    internal static bool CanPaste(IDataObject data){
      if(data==null)return false;
      try{
        return pngFormats.Any(key=>data.GetDataPresent(key,false))||data.GetDataPresent(DataFormats.Bitmap)||
               Paths(data)?.Any(IsImagePath)==true;
      }catch(Exception){return false;}
    }
    internal static AttachedPicture[] Paste(IDataObject data,int remaining){
      try{
        Capacity(1,remaining);
        var paths=Paths(data)?.Where(IsImagePath).ToArray();
        if(paths?.Length>0)return Read(paths,remaining);
        // PNG preserves alpha, unlike the bitmap fallback exposed by many
        // screenshot tools. Never change the owner's stream position.
        foreach(var key in pngFormats){
          if(!data.GetDataPresent(key,false))continue;
          try{
            var item=data.GetData(key,false);
            if(item is byte[] bytes)using(var copy=new MemoryStream(bytes,false))return new[]{Decode(copy)};
            if(item is Stream stream&&stream.CanSeek){
              long start=stream.Position;
              try{stream.Position=0;return new[]{Decode(stream)};}
              finally{stream.Position=start;}
            }
          }catch(BadPicture){throw;}
           catch(Exception){continue;} // Some apps advertise an empty PNG alongside CF_BITMAP.
        }
        if(data.GetData(DataFormats.Bitmap) is BitmapSource bitmap)return new[]{FromBitmap(bitmap)};
      }catch(BadPicture){throw;}
       catch(Exception){}
      throw new BadPicture("无法读取剪贴板图片，请重新复制或选择图片文件。");
    }
    internal static AttachedPicture[] Read(string[] paths,int remaining){
      if(paths==null||!paths.All(IsImagePath))throw new BadPicture("请选择 PNG、JPG、BMP 或 GIF 图片。");
      Capacity(paths.Length,remaining);
      var result=new AttachedPicture[paths.Length];
      for(int i=0;i<paths.Length;i++){
        try{
          using(var input=new FileStream(paths[i],FileMode.Open,FileAccess.Read,FileShare.Read))
            result[i]=Decode(input);
        }catch(BadPicture){throw;}
         catch(Exception){throw new BadPicture("第 "+(i+1)+" 张图片无法读取，请检查文件格式和访问权限。");}
      }
      return result;
    }
    static AttachedPicture Decode(Stream stream){
      if(stream.Length>FileLimit)throw new BadPicture("单张图片不能超过 20 MiB，请先压缩。");
      // Check dimensions before caching or converting pixels. GIF uses only its first frame.
      var decoder=BitmapDecoder.Create(stream,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.None);
      var frame=decoder.Frames[0];
      Dimensions(frame);
      if(decoder is JpegBitmapDecoder){
        // Rotate the pixels themselves before discarding EXIF.
        try{
          var meta=frame.Metadata as BitmapMetadata;
          if(meta?.GetQuery("/app1/ifd/{ushort=274}") is ushort direction&&direction>=2&&direction<=8){
            var m=Matrix.Identity;
            if(direction==3)m.Rotate(180);
            if(direction>=5)m.Rotate(direction==8?270:90);
            if(direction==2||direction==5)m.Scale(-1,1);
            if(direction==4||direction==7)m.Scale(1,-1);
            return FromBitmap(new TransformedBitmap(frame,new MatrixTransform(m)));
          }
        }catch(NotSupportedException){}
      }
      return FromBitmap(frame);
    }
    static void Dimensions(BitmapSource source){
      int w=source.PixelWidth,h=source.PixelHeight;
      if(w<1||h<1||w>16384||h>16384||(long)w*h>PixelLimit)
        throw new BadPicture("图片尺寸过大，请将最长边缩至 16384 像素以内，总像素不超过 3200 万。");
    }
    static BitmapSource Fit(BitmapSource source,int edge){
      int w=source.PixelWidth,h=source.PixelHeight;
      double scale=(double)edge/Math.Max(w,h);
      if(scale>=1)return source;
      return new TransformedBitmap(source,new ScaleTransform(Math.Max(1,Math.Round(w*scale))/w,Math.Max(1,Math.Round(h*scale))/h));
    }
    internal static AttachedPicture FromBitmap(BitmapSource source){
      try{
        Dimensions(source);
        var scaled=Fit(source,Edge);
        int w=scaled.PixelWidth,h=scaled.PixelHeight;
        var pixels=new byte[w*h*4];
        new FormatConvertedBitmap(scaled,PixelFormats.Pbgra32,null,0).CopyPixels(pixels,w*4,0);
        // Premultiplied alpha over white. Create a new frame from pixels only.
        for(int i=0;i<pixels.Length;i+=4){
          int white=255-pixels[i+3];
          if(white==0)continue;
          for(int c=i;c<i+3;c++)pixels[c]=(byte)Math.Min(255,pixels[c]+white);
          pixels[i+3]=255;
        }
        var rgb=BitmapSource.Create(w,h,96,96,PixelFormats.Bgr32,null,pixels,w*4);
        int edge=Edge;
        for(int pass=0;pass<4;pass++){
          var image=Fit(rgb,edge);
          var encoder=new JpegBitmapEncoder{QualityLevel=pass==0?90:83};
          encoder.Frames.Add(BitmapFrame.Create(image));
          using(var output=new MemoryStream()){
            encoder.Save(output);
            if(output.Length<=MaxBytes)return new AttachedPicture(output.ToArray(),image.PixelWidth,image.PixelHeight);
            edge=(int)(edge*Math.Min(.9,Math.Sqrt((double)MaxBytes/output.Length)*.94));
          }
        }
      }catch(BadPicture){throw;}
       catch(Exception){}
      throw new BadPicture("无法处理图片，请缩小尺寸或转换为 PNG、JPG 后重试。");
    }
  }
}
