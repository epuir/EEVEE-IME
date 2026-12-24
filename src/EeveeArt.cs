using System;
using System.Windows;
using System.Windows.Media;

namespace EeveeIme {
  // The WPF panel and the native icon compiler share these vector paths.
  internal static partial class EeveeArt {
    const string Cocoa="#512F25",Honey="#F1A64E";
    static Color ColorOf(string s)=>(Color)ColorConverter.ConvertFromString(s);
    static Brush Paint(string s){
      if(s==null)return null;
      var t=s.Split('/');
      return t.Length==1?(Brush)new SolidColorBrush(ColorOf(s)):
        new LinearGradientBrush(ColorOf(t[0]),ColorOf(t[1]),90);
    }
    static Pen Stroke(string s,double weight)=>s==null?null:new Pen(Paint(s),weight){
      StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round};
    static void Path(DrawingContext d,string data,string fill,string line=null,double weight=4.5){
      d.DrawGeometry(Paint(fill),Stroke(line,weight),Geometry.Parse(data));
    }
    static void Oval(DrawingContext d,double x,double y,double rx,double ry,string fill,string line=null,double weight=4.5){
      d.DrawEllipse(Paint(fill),Stroke(line,weight),new Point(x,y),rx,ry);
    }
    static void Star(DrawingContext d,double x,double y,double size,string fill){
      d.PushTransform(new MatrixTransform(size,0,0,size,x,y));
      Path(d,"M0,-1 Q.13,-.15 .78,0 Q.13,.15 0,1 Q-.13,.15 -.78,0 Q-.13,-.15 0,-1 Z",fill);
      d.Pop();
    }
    static void Eye(DrawingContext d,double x,double y,double scale,int lid){
      d.PushTransform(new MatrixTransform(scale,0,0,1,x,y));
      if(lid==3){
        Path(d,"M-12,4 Q-1,-8 12,3",null,"#43241E",5.2);
        d.Pop();return;
      }
      // Keep the pupil and highlights fixed behind the closing eyelid.
      if(lid>0)d.PushClip(Geometry.Parse(lid==1?
        "M-16,-5 Q0,-17 16,-5 L16,16 Q0,20 -16,16 Z":
        "M-16,2 Q0,-9 16,2 L16,10 Q0,13 -16,10 Z"));
      Oval(d,0,0,12.4,18.1,"#321F22/#994A2F","#3F2521",2.8);
      Oval(d,0,-3,10.9,13.3,"#342224");
      Path(d,"M-8,9 Q0,16 8,8 C5,18 -5,18 -8,9Z","#EDAB59");
      Oval(d,-4,-8,5.2,5.9,"#FFFDF2");
      Oval(d,4,4,2.6,2.7,"#FFFCF2");
      if(lid>0){
        d.Pop();
        Path(d,lid==1?"M-11,-7 Q0,-14 11,-7":"M-12,1 Q0,-7 12,1",null,"#43241E",3.6);
        Path(d,lid==1?"M-8,16 Q0,19 8,16":"M-11,10 Q0,13 11,10",null,"#512F25",2.4);
      }
      d.Pop();
    }
    static void Eyes(DrawingContext d,int lid){
      Eye(d,68,118,.89,lid);Eye(d,133,115,1.04,lid);
    }
    internal const int Steps=16;
    static void Glints(DrawingContext d,int flash){
      Oval(d,138,241,91,11,"#F3D7AB");
      Star(d,30,182-flash,13+flash*2,Honey);
      Star(d,13,160-flash*2,6+flash,"#F5BE60");
      Star(d,217,83,13+flash,"#F9B343");
      Star(d,236,61-flash*2,7+flash*1.6,"#FBD380");
      if(flash>0){
        Star(d,21,134-flash*2,flash*2.1,"#FFAD39");
        Star(d,245,78,flash*1.5,Honey);
      }
    }
    static void Sweep(DrawingContext d,int step){
      // Pivot under the haunch. The entire root stays behind the forebody.
      d.PushTransform(new RotateTransform(-18.5*step/Steps,167,210));
      // Swept tail, with a broken cream tip.
      Path(d,"M152,203 C162,167 175,132 208,121 Q237,111 243,88 C254,124 256,178 228,211 Q205,236 165,230 Z",
        "#EDAB61/#B65B34",Cocoa,5);
      Path(d,"M161,193 Q179,221 211,209 Q232,202 244,172 C236,205 218,225 178,227 L161,222Z","#A55332");
      Path(d,"M184,138 Q192,127 208,121 Q237,111 243,88 Q252,117 249,145 L237,162 236,145 219,163 218,144 198,159 202,141 184,151 Z",
        "#FFFBE6/#FFE2AB");
      Path(d,"M206,125 Q232,118 243,88 Q249,108 249,135",null,Cocoa,4.8);
      Path(d,"M191,171 Q196,157 205,153 Q202,168 191,171Z","#FFCD86");
      d.Pop();
    }
    static void Body(DrawingContext d){
      // Haunch and forepaws.
      Path(d,"M77,171 Q56,200 62,226 Q39,248 79,246 L160,247 Q192,246 193,214 Q192,192 161,174 Z",
        "#B96232/#DF8E48",Cocoa,5);
      Path(d,"M161,204 C190,193 200,225 182,238 Q164,246 153,231 Q150,219 161,204Z","#DF9046");
      Path(d,"M169,203 Q189,193 192,217 M172,234 Q172,240 166,244",null,"#784028",3.5);
      Path(d,"M73,190 Q70,208 75,223 C55,235 65,252 91,247 Q102,245 105,235 L109,205 117,207 119,231 C110,251 145,253 155,244 Q161,238 155,230 L152,191",
        "#CA7335/#F4B962",Cocoa,4.5);
      Path(d,"M78,238 L77,245 M90,239 L90,246 M130,240 L130,247 M142,239 L142,246",null,"#9A5030",2.8);
      Path(d,"M82,214 Q84,210 89,214 Q90,220 84,221 Q81,219 82,214 M135,214 Q138,210 142,214 Q142,221 136,221Z","#FFCA7D");
    }
    static void Ruff(DrawingContext d){
      Path(d,"M48,130 Q34,148 41,166 L50,161 Q44,179 63,189 L63,180 Q70,197 95,203 L90,193 Q100,206 120,213 L117,204 Q140,205 154,189 L152,199 Q174,192 178,170 L184,175 Q193,146 169,131 L142,124Z",
        "#FFF9DA/#FFE4A6",Cocoa,4.5);
      Path(d,"M49,139 Q42,151 43,157 L54,151 Q55,169 75,176 L71,166 Q89,181 111,181 L106,175 Q129,182 149,168 L147,177 Q165,166 174,145 Q166,143 153,138 Z","#E7AE6F");
      Path(d,"M65,158 Q88,169 126,164 Q154,159 164,147 Q156,170 141,173 L144,165 Q122,184 100,173 L104,179 Q85,177 65,158Z","#FFF8DB");
      Path(d,"M78,184 Q87,190 94,190 M132,192 Q140,190 145,184",null,"#E3AE6D",2.6);
    }
    internal const int EarSteps=5;
    // Each ear rotates about its own root, including the inner fur and highlight.
    static void Ears(DrawingContext d,int ear){
      if(ear<0)d.PushTransform(new RotateTransform(-ear*2.8,69,88));
      Path(d,"M63,107 C34,104 10,61 6,20 C44,21 79,48 91,80Z","#F6B461/#D07D40",Cocoa,5);
      Path(d,"M57,95 C36,85 22,55 18,32 Q61,47 74,79 L59,75 66,94Z","#4B302C/#875239","#653724",2.8);
      Path(d,"M12,25 Q44,29 61,49 Q28,31 12,25","#FFD793");
      if(ear<0)d.Pop();
      if(ear>0)d.PushTransform(new RotateTransform(ear*2.8,151,83));
      Path(d,"M128,75 Q141,25 219,5 C216,54 193,93 160,103Z","#FFBE70/#D6823B",Cocoa,5);
      Path(d,"M145,76 Q160,39 207,19 Q199,70 163,88 L164,75 156,79 157,67Z","#4C2F2E/#825038","#683721",2.8);
      Path(d,"M159,41 Q181,20 211,12 Q177,31 159,41","#FFD793");
      if(ear>0)d.Pop();
    }
    static void Head(DrawingContext d,int lid){
      // Tufted cheeks, mane and forehead.
      const string face="M44,113 Q44,85 72,72 L63,67 Q74,60 91,63 Q83,56 81,50 Q101,50 111,59 Q112,51 126,44 Q130,59 127,63 C161,65 175,92 175,119 L181,115 Q182,129 174,136 L180,137 Q171,156 145,161 Q110,177 75,163 Q46,159 35,143 L42,141 Q34,132 36,122 L44,125Z";
      Path(d,face,"#F7B867/#DC8A45",Cocoa,5);
      Path(d,"M43,136 Q51,153 79,154 Q112,165 143,149 Q164,140 172,114 L177,122 169,137 176,137 Q163,155 144,157 Q108,173 77,160 Q50,156 43,144 L49,144 Z","#CA7139");
      Path(d,"M53,99 Q58,81 82,74 L71,67 100,68 90,55 110,64 122,53 117,73 Q100,80 89,77 Q65,80 53,99Z","#FFCA7A");
      Path(d,"M98,65 Q109,65 111,71 Q100,69 96,70 M74,80 Q83,76 89,79 Q82,84 74,80","#FFDC98");
      Oval(d,57,138,11,5.4,"#F18E66");
      Oval(d,146,136,12.6,5.4,"#F18E66");
      Path(d,"M50,139 l2,-4 M56,140 l2,-4 M142,138 l2,-4 M148,138 l2,-4",null,"#FFB58A",2.1);
      if(lid>=0)Eyes(d,lid);
      Path(d,"M91,139 Q93,156 102,155 Q111,155 113,138 L101,137Z","#74352E",Cocoa,3);
      Path(d,"M96,148 Q101,143 108,147 Q103,158 96,148Z","#FF978D");
      Path(d,"M85,136 Q92,145 101,136 Q109,144 118,134",null,Cocoa,3.2);
      Path(d,"M96,127 Q101,125 106,127 C107,129 104,132 101,132 Q96,131 96,127Z","#43241E");
      Path(d,"M55,94 Q61,89 67,91 M127,88 Q136,84 142,90",null,"#9F552E",2.5);
    }
    // Small Windows icons need a heavier outline and less detail at 16–32 px.
    static void Badge(DrawingContext d){
      const string shape="M58,114 Q16,89 10,18 Q56,18 93,69 Q108,61 129,65 L149,51 149,64 Q161,63 167,67 Q195,27 245,11 Q245,82 205,111 Q217,130 216,165 L225,167 Q215,192 187,201 L195,225 162,220 129,246 97,222 66,228 69,203 Q43,196 30,170 L39,169 Q37,138 58,114Z";
      Path(d,shape,"#FFF2CF","#FFF2CF",19);
      Path(d,shape,"#FFCD74/#EA8C3C",Cocoa,13);
      Path(d,"M30,39 Q44,84 65,101 L80,83 Q54,51 30,39 M226,33 Q217,78 194,99 L179,81 Q196,52 226,33","#5D3426");
      Path(d,"M70,199 Q124,214 185,195 L190,216 159,211 129,237 99,215 72,222Z","#FFF1C6");
      Path(d,"M70,199 Q125,217 186,195",null,Cocoa,9);
      Oval(d,83,136,16,23,"#352124");Oval(d,172,136,16,23,"#352124");
      Oval(d,78,127,6,7,"#FFFCEC");Oval(d,167,127,6,7,"#FFFCEC");
      Oval(d,62,166,14,8,"#F37C57");Oval(d,192,166,14,8,"#F37C57");
      Path(d,"M116,155 Q127,150 139,155 Q136,166 127,167 Q117,165 116,155Z","#44271F");
      Path(d,"M107,173 Q118,181 127,172 Q138,181 149,172",null,Cocoa,7);
    }
    static void Ball(DrawingContext d){
      Oval(d,128,128,110,110,"#FFFEF1","#603426",17);
      Path(d,"M18,128 A110,110 0 0,1 238,128Z","#FC9261/#DA532F","#603426",17);
      Path(d,"M65,76 Q85,50 117,48",null,"#FFE0A8",13);
      Oval(d,128,128,36,36,"#FFF9E8","#603426",16);
      Oval(d,128,128,16,16,"#F9D7A0");
    }
    static void Paw(DrawingContext d,string color="#AD602D"){
      Path(d,"M39,167 Q41,153 69,133 C85,122 91,95 128,95 C165,95 170,122 186,133 Q218,157 218,183 C218,229 176,226 151,216 Q128,207 103,216 C62,234 22,214 39,167Z",color);
      Oval(d,42,97,23,32,color);
      Oval(d,98,56,23,34,color);
      Oval(d,161,56,23,34,color);
      Oval(d,215,97,23,32,color);
    }
    internal static DrawingImage PawFor(Color color){
      var group=new DrawingGroup();
      using(var d=group.Open()){
        d.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,256,256));
        Paw(d,color.ToString());
      }
      var image=new DrawingImage(group);image.Freeze();return image;
    }
    public static DrawingImage Make(string art,int step=0,int lid=0){
      var group=new DrawingGroup();
      using(var d=group.Open()){
        d.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,256,256));
        if(art=="Ball")Ball(d);
        else if(art=="Paw")Paw(d);
        else if(art=="Badge")Badge(d);
        else if(art=="Face"){
          d.PushTransform(new MatrixTransform(1.12,0,0,1.12,2,6));
          Ruff(d);Ears(d,step);Head(d,lid);d.Pop();
        }else if(art=="Gaze")Eyes(d,lid);
        else if(art=="Sweep")Sweep(d,step);
        else if(art=="Ears")Ears(d,step);
        else if(art=="Glints")Glints(d,step);
        else if(art=="Head")Head(d,-1);
        else if(art=="Coat"){Body(d);Ruff(d);}
        else{
          Glints(d,0);Sweep(d,step);Body(d);Ruff(d);Ears(d,0);Head(d,lid);
        }
      }
      var image=new DrawingImage(group);image.Freeze();return image;
    }
    public static readonly DrawingImage Face=Make("Face"),Buddy=Make("Buddy"),PokeBall=Make("Ball"),PawPrint=Make("Paw");
  }
}
