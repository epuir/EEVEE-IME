using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Collections.Generic;
namespace EeveeIme {
  class ThemeCompiler {
    static byte[] Raster(ImageSource art,int n){
      var visual=new DrawingVisual();
      using(var draw=visual.RenderOpen())draw.DrawImage(art,new Rect(0,0,n,n));
      var frame=new RenderTargetBitmap(n,n,96,96,PixelFormats.Pbgra32);
      frame.Render(visual);
      var png=new PngBitmapEncoder();
      png.Frames.Add(BitmapFrame.Create(frame));
      using(var bytes=new MemoryStream()){png.Save(bytes);return bytes.ToArray();}
    }
    static void Pack(string name,DrawingImage art,params int[] sizes){
      var small=name=="Face"?EeveeArt.Make("Badge"):art;
      var images=new List<byte[]>();
      using(var file=new BinaryWriter(File.Create(name+".ico"))){
        file.Write((short)0);file.Write((short)1);file.Write((short)sizes.Length);
        int offset=6+16*sizes.Length;
        foreach(var n in sizes){
          var png=Raster(n<=32?small:art,n);images.Add(png);
          file.Write((byte)n);file.Write((byte)n);file.Write((short)0);
          file.Write((short)1);file.Write((short)32);file.Write(png.Length);file.Write(offset);offset+=png.Length;
        }
        foreach(var png in images)file.Write(png);
      }
      if(!name.StartsWith("Frame"))File.WriteAllBytes(name+".png",Raster(art,name.StartsWith("Skin")?384:128));
    }
    static void WriteSkins(StreamWriter rc){
      using(var header=new StreamWriter("Skins.inc",false,System.Text.Encoding.ASCII)){
        // PopupSkin indexes the day palettes first, followed by the same ids at night.
        foreach(bool dark in new[]{false,true})for(int i=0;i<SkinCatalog.Count;i++){
          var skin=SkinCatalog.Get(i,dark);
          if(skin.Id!=i||skin.Dark!=dark)throw new InvalidDataException("Skin id and mode must match the resource index");
          var colors=new[]{skin.Ink,skin.Accent,skin.Paper,skin.Wash,skin.Soft,skin.Border,skin.Selected,skin.Highlight};
          header.WriteLine("{"+string.Join(",",Array.ConvertAll(colors,c=>$"0x{c.R:X2}{c.G:X2}{c.B:X2}"))+"},");
          // Both modes share portraits and the default mascot's animated layers.
          if(!dark){
            if(i==0)continue;
            Pack("Skin"+i,skin.Buddy,32,48,64,80,96,116,128,145,160,174,192,203,232,256);
            rc.WriteLine((200+i)+" ICON \"../tmp/theme/Skin"+i+".ico\"");
          }
          var paw=(dark?"DarkPaw":"Paw")+i;
          Pack(paw,EeveeArt.PawFor(skin.Accent),12,14,16,18,20,22,24,28,32,36,40,48);
          rc.WriteLine(((dark?220:210)+i)+" ICON \"../tmp/theme/"+paw+".ico\"");
        }
      }
    }
    // Use the same monochrome glyph for all scales. TSF applies the
    // taskbar's foreground colour through TF_LBI_STYLE_TEXTCOLORICON.
    static DrawingImage Indicator(char symbol){
      var family=new FontFamily("Microsoft YaHei UI");
      var face=new Typeface(family,FontStyles.Normal,FontWeights.Normal,FontStretches.Normal);
      if(!face.TryGetGlyphTypeface(out var font)||!font.CharacterToGlyphMap.TryGetValue(symbol,out var glyph))
        throw new InvalidDataException("Missing IME mode font");
      var shape=font.GetGlyphOutline(glyph,64,64);
      var box=shape.Bounds;
      double scale=56/Math.Max(box.Width,box.Height);
      var art=new DrawingGroup();
      using(var dc=art.Open()){
        dc.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,64,64));
        dc.PushTransform(new MatrixTransform(scale,0,0,scale,32-scale*(box.X+box.Width/2),32-scale*(box.Y+box.Height/2)));
        dc.DrawGeometry(Brushes.Black,null,shape);
        dc.Pop();
      }
      return new DrawingImage(art);
    }
    [STAThread] static void Main(){
      Pack("ModeHan",Indicator('中'),16,20,24,28,32,36,40,48,64);
      Pack("ModeLatin",Indicator('英'),16,20,24,28,32,36,40,48,64);
      Pack("Face",EeveeArt.Face,16,20,24,32,40,48,64,96,128,256);
      File.WriteAllBytes("Buddy.png",Raster(EeveeArt.Buddy,384));
      Pack("Coat",EeveeArt.Make("Coat"),32,48,64,80,96,116,128,145,160,174,192,203,232,256);
      // Render each moving part once, independently of the other poses.
      using(var rc=new StreamWriter("Frames.rc",false,System.Text.Encoding.ASCII)){
        WriteSkins(rc);
        Action<int,DrawingImage> frame=(id,image)=>{
          string name="Frame"+id;
          Pack(name,image,64,96,116,145,174,232,256);
          rc.WriteLine(id+" ICON \"../tmp/theme/"+name+".ico\"");
        };
        for(int i=0;i<=EeveeArt.Steps;i++)frame(110+i,EeveeArt.Make("Sweep",i));
        for(int i=0;i<=3;i++)frame(130+i,EeveeArt.Make("Gaze",0,i));
        frame(134,EeveeArt.Make("Head"));
        for(int i=-EeveeArt.EarSteps;i<=EeveeArt.EarSteps;i++)frame(145+i,EeveeArt.Make("Ears",i));
        for(int i=0;i<=4;i++)frame(151+i,EeveeArt.Make("Glints",i));
      }
      Pack("Ball",EeveeArt.PokeBall,16,18,20,22,24,27,30,32,36,40,48,60);
      Pack("Paw",EeveeArt.PawPrint,12,14,16,18,20,22,24,28,32,36,40,48);
    }
  }
}
