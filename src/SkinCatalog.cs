using System;
using System.Windows.Media;

namespace EeveeIme {
  // Stable ids are stored per user. Pack.cs exports exactly these same RGB
  // values and images into the native input service, without a runtime file.
  internal sealed class SkinCatalog {
    public readonly int Id;
    public readonly bool Dark;
    public readonly string Name,Element;
    public readonly Color Ink,Accent,Paper,Wash,Soft,Border,Selected,Highlight;
    readonly Lazy<DrawingImage> buddy;
    public DrawingImage Buddy=>buddy.Value;
    public static int Count=>items.Length;
    public static SkinCatalog Get(int id,bool dark=false)=>(dark?nights:items)[id>=0&&id<Count?id:0];

    static Color Rgb(int rgb)=>Color.FromRgb((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb);
    SkinCatalog(int id,string name,string element,int ink,int accent,int paper,int wash,int soft,int border,int selected,int highlight){
      Id=id;Name=name;Element=element;
      Ink=Rgb(ink);Accent=Rgb(accent);Paper=Rgb(paper);Wash=Rgb(wash);
      Soft=Rgb(soft);Border=Rgb(border);Selected=Rgb(selected);Highlight=Rgb(highlight);
      buddy=new Lazy<DrawingImage>(()=>id==0?EeveeArt.Buddy:EeveeArt.Evolution(id));
    }
    //                      name      type     text     accent   paper    wash     surface  border   selected highlight
    static readonly SkinCatalog[] items={
      new SkinCatalog(0,"伊布",    "一般",  0x472B20,0xA24B20,0xFFFAF2,0xFFF7E9,0xF8EAD5,0xDCA76E,0xFFE6B3,0xFFDB91),
      new SkinCatalog(1,"水伊布",  "水",    0x153B54,0x086A91,0xF7FDFF,0xEAF8FF,0xD5F1FE,0x86C7E1,0xBDEFFF,0x93DFFF),
      new SkinCatalog(2,"雷伊布",  "电",    0x453312,0x875500,0xFFFDF4,0xFFF9DE,0xFFF0BB,0xE3B554,0xFFEB92,0xFFDB56),
      new SkinCatalog(3,"火伊布",  "火",    0x542319,0xB3391D,0xFFF9F5,0xFFF0E5,0xFFE1CC,0xEF9671,0xFFD5A4,0xFFB38F),
      new SkinCatalog(4,"太阳伊布","超能力",0x402852,0x804394,0xFEF9FF,0xF8EFFF,0xF0E1FA,0xC9A1E2,0xEFD7FF,0xDBBEFA),
      new SkinCatalog(5,"月亮伊布","恶",    0x202C4C,0x414E85,0xF9FAFF,0xECEFFD,0xDFE5FA,0x99A6D3,0xFFF0AD,0xFFDB70),
      new SkinCatalog(6,"叶伊布",  "草",    0x233F30,0x276B43,0xFBFFF4,0xF0F9E5,0xE1F2D6,0x99C687,0xD7F8B4,0xB8E698),
      new SkinCatalog(7,"冰伊布",  "冰",    0x203756,0x295B9A,0xF7FAFF,0xEBF4FF,0xDCEAFF,0x97B9EA,0xC8F4FF,0xAFD2FF),
      new SkinCatalog(8,"仙子伊布","妖精",  0x532440,0xA9366B,0xFFFAFC,0xFFF0F5,0xFCE0EE,0xEC9CBB,0xFFD7E9,0xFCB7D5),
    };
    // Keep the same identity and illustration when switching the lighting.
    SkinCatalog(int id,int ink,int accent,int paper,int wash,int soft,int border,int selected,int highlight)
      :this(id,items[id].Name,items[id].Element,ink,accent,paper,wash,soft,border,selected,highlight){
      Dark=true;
      buddy=items[id].buddy;
    }
    //                  text     accent   paper    wash     surface  border   selected highlight
    static readonly SkinCatalog[] nights={
      new SkinCatalog(0,0xFFF1DF,0xFFBD80,0x1E1918,0x28201E,0x372B26,0x89654C,0x513722,0x68452D),
      new SkinCatalog(1,0xE1F7FF,0x73DFFF,0x0D1922,0x142430,0x1B3344,0x416F86,0x16465B,0x20596D),
      new SkinCatalog(2,0xFFF6DC,0xFFDE62,0x1A1914,0x25231B,0x323024,0x84723C,0x4B3E1A,0x605024),
      new SkinCatalog(3,0xFFEDE4,0xFFA583,0x201818,0x2B1F1E,0x3C2926,0x94604F,0x562F27,0x703D2D),
      new SkinCatalog(4,0xF7EBFF,0xDCA7FF,0x191524,0x241D32,0x332840,0x755888,0x462F5C,0x5D3D76),
      new SkinCatalog(5,0xEAF0FF,0xFFDC78,0x101422,0x181E30,0x242E46,0x52648A,0x343E60,0x43507A),
      new SkinCatalog(6,0xE7F8DF,0xA8E68D,0x121B17,0x1A261F,0x25372C,0x547958,0x304B34,0x3C5C3C),
      new SkinCatalog(7,0xE6F3FF,0x99D0FF,0x101924,0x192434,0x23334B,0x4D7099,0x263F61,0x32557A),
      new SkinCatalog(8,0xFFEBF4,0xFFA9D4,0x201621,0x2C1E2C,0x3A283B,0x8A5476,0x522D46,0x6B3958),
    };
  }
}
