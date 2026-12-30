using System;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EeveeIme {
  // Keep the original file for GIF-aware editors. The candidate window only
  // gets a small, detached first frame, never a URI or a live decoder.
  internal sealed class StickerImage {
    internal const int MaxBytes=4*1024*1024;
    const int MaxEdge=2048,PreviewEdge=320;
    internal readonly string Id,Extension;
    internal readonly byte[] Bytes;
    internal readonly BitmapSource Preview;
    internal readonly bool Animated;

    StickerImage(byte[] bytes,string extension,bool animated){
      Bytes=bytes;Extension=extension;Animated=animated;
      using(var sha=SHA256.Create())Id=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
      Preview=Bitmap(PreviewEdge);
    }
    static InvalidDataException Bad()=>new InvalidDataException("表情图片已损坏、格式不支持或尺寸过大。");
    static void Size(int w,int h){
      if(w<1||w>MaxEdge||h<1||h>MaxEdge)throw Bad();
    }

    // Bound GIFs before WIC enumerates every frame. The logical canvas can
    // be much larger than the first frame, and delays may use sub-blocks.
    static bool AnimatedGif(byte[] b){
      int offset=13,frames=0;
      int Word(int i)=>b[i]|(b[i+1]<<8);
      int Palette(int packed)=>(packed&128)==0?0:3<<(1+(packed&7));
      Size(Word(6),Word(8));
      offset+=Palette(b[10]);
      while(offset<b.Length){
        int tag=b[offset++];
        if(tag==0x3b&&offset==b.Length&&frames>0)return frames>1;
        if(tag==0x21)offset++; // extension label
        else if(tag==0x2c&&offset+10<=b.Length){
          if(++frames>256)throw Bad();
          int w=Word(offset+4),h=Word(offset+6);
          Size(w,h);
          if(Word(offset)+w>Word(6)||Word(offset+2)+h>Word(8))throw Bad();
          offset+=10+Palette(b[offset+8]); // descriptor, local palette, LZW size
        }else throw Bad();
        while(offset<b.Length&&b[offset]!=0)offset+=1+b[offset];
        offset++;
      }
      throw Bad();
    }
    internal static StickerImage Decode(byte[] bytes){
      if(bytes==null||bytes.Length<14||bytes.Length>MaxBytes)throw Bad();
      int end=bytes.Length;
      try{
        if(bytes[0]==255&&bytes[1]==216&&bytes[2]==255&&bytes[end-2]==255&&bytes[end-1]==217)
          return new StickerImage(bytes,".jpg",false);
        if(BitConverter.ToUInt64(bytes,0)==0x0a1a0a0d474e5089UL&&BitConverter.ToUInt64(bytes,end-8)==0x826042ae444e4549UL)
          return new StickerImage(bytes,".png",false);
        var magic=System.Text.Encoding.ASCII.GetString(bytes,0,6);
        if(magic=="GIF87a"||magic=="GIF89a")return new StickerImage(bytes,".gif",AnimatedGif(bytes));
      }catch(InvalidDataException){throw;}
       catch(Exception error) when(error is ArgumentException||error is FormatException||error is NotSupportedException||
         error is IOException||error is InvalidOperationException||error is System.Runtime.InteropServices.COMException){
        throw Bad();
      }
      throw Bad();
    }
    BitmapSource Bitmap(int edge){
      using(var input=new MemoryStream(Bytes,false)){
        var decoder=BitmapDecoder.Create(input,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.None);
        if(!(Extension==".png"&&decoder is PngBitmapDecoder||Extension==".jpg"&&decoder is JpegBitmapDecoder||
             Extension==".gif"&&decoder is GifBitmapDecoder)||decoder.Frames.Count==0)throw Bad();
        BitmapSource frame=decoder.Frames[0];
        int w=frame.PixelWidth,h=frame.PixelHeight;
        Size(w,h);
        double scale=(double)edge/Math.Max(w,h);
        if(scale<1){
          frame=new TransformedBitmap(frame,new ScaleTransform(Math.Max(1,Math.Round(w*scale))/w,Math.Max(1,Math.Round(h*scale))/h));
          w=frame.PixelWidth;h=frame.PixelHeight;
        }
        var pixels=new byte[w*h*4];
        new FormatConvertedBitmap(frame,PixelFormats.Pbgra32,null,0).CopyPixels(pixels,w*4,0);
        var result=BitmapSource.Create(w,h,96,96,PixelFormats.Pbgra32,null,pixels,w*4);
        result.Freeze();
        return result;
      }
    }

    // Only explicit copy/drag needs a file. Never lend out the actual
    // favorite: deleting it later must not invalidate an outstanding paste.
    internal DataObject ForClipboard(string root){
      var data=new DataObject();
      lock(StickerFiles.Sync){
        var dir=StickerFiles.DirectoryFor(root,"StickerTransfer",true);
        string file=Path.Combine(dir.FullName,Guid.NewGuid().ToString("N")+Extension);
        StickerFiles.WriteNew(file,Bytes);
        data.SetFileDropList(new StringCollection{file});
        try{
          var prior=dir.EnumerateFiles().Where(f=>f.FullName!=file&&StickerFiles.Regular(f)&&
            Guid.TryParseExact(Path.GetFileNameWithoutExtension(f.Name),"N",out _)).OrderByDescending(f=>f.LastWriteTimeUtc);
          int kept=1;
          foreach(var item in prior){
            if(++kept<=12&&item.LastWriteTimeUtc>DateTime.UtcNow.AddDays(-1))continue;
            try{item.Delete();}catch(IOException){}catch(UnauthorizedAccessException){}
          }
        }catch(IOException){}catch(UnauthorizedAccessException){}
      }
      if(Extension==".gif")data.SetData("GIF",new MemoryStream(Bytes,false));
      if(Extension==".png")data.SetData("PNG",new MemoryStream(Bytes,false));
      data.SetImage(Bitmap(MaxEdge));
      return data;
    }
  }
}
