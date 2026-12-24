using System;
using System.Windows;
using System.Windows.Media;

namespace EeveeIme {
  internal static partial class EeveeArt {
    // Single, static portraits. Keep the same 256-unit square, tilted gaze,
    // line weights and baseline as the original illustration in EeveeArt.cs.
    internal static DrawingImage Evolution(int id){
      var art=new DrawingGroup();
      using(var d=art.Open()){
        d.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,256,256));
        switch(id){
          case 1:Water(d);break;
          case 2:Volt(d);break;
          case 3:Flame(d);break;
          case 4:Sun(d);break;
          case 5:Moon(d);break;
          case 6:Leaf(d);break;
          case 7:Ice(d);break;
          case 8:Fairy(d);break;
          default:throw new ArgumentOutOfRangeException(nameof(id));
        }
      }
      var image=new DrawingImage(art);image.Freeze();return image;
    }

    static void Sparkles(DrawingContext d,string light,string dark){
      Oval(d,129,241,94,10,light);
      Star(d,23,189,13,dark);Star(d,10,171,6,light);
      Star(d,229,72,13,dark);Star(d,244,55,6,light);
    }
    static void Paws(DrawingContext d,string edge,string coat,string shade,string feet=null){
      // Folded hindquarters, bib and two front paws.
      Path(d,"M78,145 Q55,182 63,222 C36,244 62,248 88,244 L156,246 Q206,244 192,201 Q180,166 152,146Z",shade+"/"+coat,edge,4.6);
      Path(d,"M158,200 C196,179 212,242 168,242 L144,236Z",coat);
      Path(d,"M158,202 Q183,186 192,212 M175,233 Q175,241 165,244",null,edge,3);
      Path(d,"M77,175 Q68,203 76,222 C54,241 66,250 91,247 Q102,245 105,235 L110,203 117,208 119,232 C109,251 145,253 155,244 Q162,238 155,228 L152,181",shade+"/"+coat,edge,4.5);
      if(feet!=null)Path(d,"M76,225 L75,214 Q92,220 105,214 L102,235 Q99,248 77,245 Q57,244 76,225 M121,233 L120,216 Q138,222 152,214 L153,229 Q170,248 131,247 Q113,247 121,233",feet);
      Path(d,"M78,238 L77,245 M90,239 L90,246 M130,240 L130,247 M142,239 L142,246",null,edge,2.5);
      Path(d,"M82,207 Q89,204 90,211 Q86,218 82,212Z M133,208 Q142,204 142,211 Q137,218 133,212Z","#77FFFFFF");
    }
    const string RoundFace="M42,119 C39,76 74,58 106,58 C151,56 175,77 176,114 Q193,159 124,168 Q71,177 44,149 Q34,137 42,119Z";
    static void Mask(DrawingContext d,string edge,string top,string chin,string shade,string shape=RoundFace){
      Path(d,shape,top+"/"+chin,edge,5);
      d.PushClip(Geometry.Parse(shape));
      Path(d,"M24,110 Q52,161 101,158 Q166,155 176,102 L205,184 20,186Z",shade);
      Path(d,"M53,100 Q68,64 111,67 Q76,71 53,100", "#72FFFFFF");
      d.Pop();
      Path(d,shape,null,edge,4.4);
    }
    static void Iris(DrawingContext d,double x,double y,double w,string iris,string rim){
      Oval(d,x,y,w,18.2,"#251D34/"+iris,rim,2.7);
      Oval(d,x,y-4,w-.7,13.8,rim);
      Oval(d,x,y+1,5.8,11,"#241E32");
      Oval(d,x-3.6,y-8,5.2,6,"#FFFFFA");
      Oval(d,x+4.3,y+4,2.6,2.6,"#FFFCF8");
      Oval(d,x,y+13,4.2,1.7,"#B8FFFFFF");
    }
    static void Smile(DrawingContext d,string edge,string iris,string rim="#302238",bool happy=true){
      Iris(d,69,118,11,iris,rim);Iris(d,134,115,13,iris,rim);
      Oval(d,55,138,10.7,5.2,"#89FF8C89");Oval(d,149,136,11.7,5.2,"#89FF8C89");
      Path(d,"M50,139 l2,-4 M56,140 l2,-4 M145,138 l2,-4 M151,138 l2,-4",null,"#ADFFF9DC",2);
      if(happy){
        Path(d,"M91,139 Q94,156 102,155 Q111,155 113,138 L101,136Z","#843447",edge,3.2);
        Path(d,"M96,148 Q101,143 108,147 Q103,158 96,148Z","#FF9992");
      }
      Path(d,"M85,136 Q92,145 101,136 Q109,144 118,134",null,edge,3.2);
      Path(d,"M96,127 Q101,125 106,127 C107,129 104,132 101,132 Q96,131 96,127Z",edge);
    }
    static void TallEars(DrawingContext d,string edge,string outer,string inner,string shine){
      Path(d,"M64,109 C31,99 10,54 8,15 Q70,25 90,81Z M124,78 Q139,27 216,6 Q211,89 157,104Z",outer,edge,5);
      Path(d,"M60,96 Q31,75 21,30 Q64,51 76,81 L59,75 65,88 56,84Z M143,79 Q157,44 203,21 Q194,73 158,91 L164,78 151,84 157,65Z",inner,edge,3);
      Path(d,"M15,20 Q47,26 63,52 Q40,30 15,20 M152,44 Q174,20 209,12 Q181,25 152,44",shine);
    }

    static void Water(DrawingContext d){
      const string line="#224768",blue="#5FC6E6",deep="#3487BE",cream="#FFEBB3";
      Sparkles(d,"#A6E5F5","#3AABD8");
      // Two-lobed fin and the ridge running down the curled tail.
      Path(d,"M141,239 Q177,208 190,168 Q210,139 210,120 Q190,100 194,72 Q222,84 223,114 Q234,102 251,104 Q250,129 232,138 Q247,224 172,242Z",blue+"/#3184C2",line,4.8);
      Path(d,"M185,218 Q227,195 230,145 Q233,217 178,233Z","#99EEFA");
      Path(d,"M182,200 L169,192 182,183 173,168 193,160 185,146 207,142 203,128 218,131Z","#3365A2",line,3.8);
      Paws(d,line,blue,deep);
      Path(d,"M39,123 L16,151 Q53,151 44,183 Q71,175 74,202 Q91,186 107,216 Q128,190 145,201 Q140,172 177,181 Q164,154 198,142 L165,118Z","#FFFFFF/#C6EBF7",line);
      Path(d,"M45,151 L54,169 M74,159 L81,184 M108,166 L108,197 M139,154 L136,181 M155,149 L166,166",null,"#7EBBDA",3.2);
      Path(d,"M76,95 Q38,45 8,38 Q23,65 7,77 Q30,86 18,106 Q37,101 44,121 L71,119Z M142,89 Q169,42 216,29 Q193,56 213,68 Q184,76 198,97 Q175,87 167,114Z",cream,line);
      Path(d,"M10,42 L64,94 M12,76 L61,99 M20,103 L58,105 M212,33 L149,93 M208,67 L160,94 M196,94 L160,102",null,line,3);
      Path(d,"M87,70 Q85,25 133,5 Q126,34 146,67Z",cream,line);
      Path(d,"M89,72 Q84,27 133,5 Q108,32 110,64Z",blue,line,3.5);
      Mask(d,line,"#7DDCF2",blue,deep);
      Path(d,"M40,115 C31,67 85,42 130,56 Q169,62 178,110 Q137,65 101,101 Q74,72 40,115Z","#335B9C/#2B75AA",line,4);
      Path(d,"M55,82 Q79,53 126,64 Q84,61 55,82","#5A9FDF");
      Smile(d,line,"#4767AC");
    }

    static void Volt(DrawingContext d){
      const string line="#603E23",fur="#FFDC52",gold="#EBA633";
      Sparkles(d,"#FFE488","#FFB016");
      Path(d,"M143,188 L202,117 197,146 234,116 218,165 248,153 223,194 244,201 200,221 216,234 156,237Z",fur+"/"+gold,line,4.8);
      Paws(d,line,fur,gold);
      Path(d,"M49,110 L13,130 37,140 9,158 44,161 31,188 64,181 60,203 87,192 106,219 118,194 146,210 143,189 179,198 172,173 210,185 189,152 211,148 169,119Z","#FFFDF5/#FFF4D5",line,4.8);
      Path(d,"M46,154 L64,171 61,165 83,178 83,172 105,189 113,177 133,184 132,175 159,177 154,166 179,169 148,137Z","#EFC788");
      TallEars(d,line,"#FFF576/"+gold,"#33273B/#634036","#FFFDAB");
      Mask(d,line,"#FFF069",fur,gold,
        "M42,110 L26,98 50,97 28,76 69,81 57,57 88,66 91,43 111,61 129,37 134,66 157,54 151,77 188,70 169,96 194,92 177,117 194,124 175,136 188,148 157,149 Q111,181 63,157 L29,157 40,143 18,128 40,125Z");
      Path(d,"M69,85 L94,77 92,86 117,74 114,83 142,82 117,94 103,89 79,95 86,86Z","#FFF795");
      Smile(d,line,"#9D653C");
    }

    static void Flame(DrawingContext d){
      const string line="#6B3024",orange="#FF8345",red="#DA4931";
      Sparkles(d,"#FFD492","#FC7846");
      Path(d,"M134,231 C131,184 177,127 205,116 L201,133 Q227,114 225,87 Q253,122 238,158 L250,148 Q250,203 219,215 L230,216 Q198,245 134,231Z","#FFF1AD/#F9BC59",line,5);
      Path(d,"M184,219 Q223,206 231,178 L217,192 Q233,161 227,137 Q221,163 201,169 L207,151 Q173,180 184,219Z","#FFE998");
      Paws(d,line,orange,red);
      Path(d,"M53,125 Q22,142 25,165 L41,157 Q27,183 53,197 L53,184 Q59,203 87,209 L80,196 Q98,218 126,219 L123,208 Q158,216 177,190 L169,188 Q198,179 193,147 L182,151 Q175,131 160,124Z","#FFF5BB/#FFC86A",line);
      Path(d,"M45,137 Q51,180 94,182 L83,172 Q117,189 143,172 L136,181 Q167,179 180,151Z","#EF9848");
      Path(d,"M52,175 Q61,188 76,190 M128,201 Q149,201 158,188",null,"#F2A34E",3.4);
      TallEars(d,line,"#FF9A50/"+red,"#40243A/#6C3D3D","#FFD392");
      Mask(d,line,"#FFAC59",orange,red);
      Path(d,"M70,79 Q51,60 78,36 L76,50 Q88,42 92,15 Q114,23 116,43 Q126,40 131,24 Q154,55 126,77 L129,66 Q114,84 87,87 L93,77 Q84,82 70,79Z","#FFF9C8/#FFD173",line,4.2);
      Path(d,"M95,63 Q109,49 100,30 Q122,54 95,63","#FFFFFF");
      Smile(d,line,"#AC5734");
    }

    static void Sun(DrawingContext d){
      const string line="#553562",lilac="#DFB6F2",shade="#B585D3";
      Sparkles(d,"#E7C9F5","#B674DE");
      // Forked tail, cheek whiskers and the central jewel.
      const string fork="M147,226 Q232,248 225,175 Q218,126 242,112 M224,169 Q220,144 198,131";
      Path(d,fork,null,line,17);Path(d,fork,null,lilac,9);
      Paws(d,line,lilac,shade);
      Path(d,"M84,157 Q101,181 148,161 Q138,185 110,188Z",shade);
      Path(d,"M62,107 Q21,80 5,20 Q58,26 94,70Z M126,75 Q160,24 225,10 Q204,78 159,103Z",lilac,line,5);
      Path(d,"M61,92 Q27,62 18,32 Q64,47 81,82 L70,76 75,89 59,77Z M144,74 Q163,40 212,23 Q199,60 156,93 L164,75 152,82 159,64Z","#3D2C58/#725188",line,3.2);
      Mask(d,line,"#F3D4FF",lilac,shade,
        "M42,116 C35,43 169,28 175,111 Q196,119 204,132 L183,127 Q198,143 190,161 L170,142 176,154 161,149 Q137,170 103,169 Q66,171 43,147 L24,158 32,144 12,157 Q15,132 34,124 L19,125Z");
      Oval(d,101,84,9,12,"#FD7858/#CE1655",line,3.4);
      Oval(d,99,80,3.4,4,"#FFFBD3");
      Smile(d,line,"#9659CF","#442664",false);
    }

    static void Moon(DrawingContext d){
      const string line="#1F2034",dark="#39405A",night="#22283F",sun="#FFDE58";
      Sparkles(d,"#CED5FA","#F8BE31");
      Path(d,"M158,231 C176,159 224,169 234,102 Q266,177 223,213 Q203,233 158,231Z","#4C536A/"+night,line,5);
      Path(d,"M201,166 L214,152 Q237,153 246,171 L241,189 Q228,171 201,166Z",sun);
      Paws(d,line,dark,night);
      Oval(d,175,217,15,12,sun);Oval(d,176,217,9,6,night);
      Path(d,"M80,104 Q26,115 19,23 Q71,22 90,80Z M126,72 Q141,15 202,5 C220,49 179,97 155,100Z","#515975/"+night,line,5);
      Path(d,"M26,56 Q40,47 60,43 L73,58 Q48,61 33,73Z M155,30 Q184,39 197,58 L189,73 Q176,51 143,46Z",sun);
      Path(d,"M25,29 Q39,27 50,39 Q39,33 29,35Z M171,22 Q183,14 198,11 Q194,19 171,22Z","#7A83A1");
      Mask(d,line,"#4A526C",dark,night);
      Oval(d,101,84,13,18,sun);Oval(d,101,84,7,12,dark);
      Path(d,"M91,72 Q99,62 110,71",null,"#FFF99D",2.6);
      Smile(d,"#17172D","#FFB03A","#CE3141",false);
      Path(d,"M88,137 Q95,141 101,136 Q107,141 115,135",null,"#FFF5C9",2);
      Path(d,"M97,127 Q101,126 105,127",null,"#DFE0F4",1.75);
    }

    static void Leaf(DrawingContext d){
      const string line="#4E4429",leaf="#5FB96A",tint="#BCE875",fur="#FFE7AB",toes="#99582F";
      Sparkles(d,"#D2EBAC","#7AB94D");
      Path(d,"M155,212 Q158,174 183,146 L186,155 Q197,120 239,103 Q253,124 245,156 L236,153 246,165 Q244,203 208,217 L208,208 Q195,235 159,233Z",tint+"/#43A66F",line,4.7);
      Path(d,"M180,219 Q223,173 236,118 Q225,185 180,219Z","#38855C");
      Paws(d,line,fur,"#EDBF7F",toes);
      Path(d,"M87,160 L78,184 92,182 107,203 Q121,199 119,181 L137,184 129,160Z",leaf,line,3.7);
      Path(d,"M68,104 Q28,94 28,66 L39,67 21,55 Q14,25 28,10 Q40,25 61,36 L62,51 68,42 Q88,53 88,80Z M124,77 Q140,36 167,34 L162,48 176,31 Q199,27 211,8 Q221,50 198,68 L188,67 191,74 Q169,98 149,104Z",tint+"/#42AA6E",line,4.6);
      Path(d,"M69,91 Q46,67 32,24 Q44,52 80,73Z M143,81 Q185,55 206,24 Q192,57 156,87Z","#4B804B");
      Mask(d,line,"#FFF4D0",fur,"#EEBD7D");
      Path(d,"M79,78 Q78,49 111,34 Q129,27 128,8 Q149,48 114,69 L116,55 Q95,64 90,86Z",tint+"/"+leaf,line,3.9);
      Path(d,"M43,110 Q19,100 21,121 L29,117 Q24,134 46,143 L39,128 48,129Z M173,105 Q202,91 196,115 L183,111 Q200,124 172,137 L180,120 170,124Z",leaf,line,3.6);
      Smile(d,line,"#AC5C32","#592E23");
    }

    static void Ice(DrawingContext d){
      const string edge="#203F68",fur="#ADE5F7",shade="#75B9E4",cap="#3989BF",tip="#285283";
      Sparkles(d,"#C1E4FF","#64B0F5");
      Path(d,"M137,211 Q208,187 211,135 L240,108 248,157 Q234,223 155,237Z",fur+"/"+shade,edge);
      Path(d,"M211,135 L240,108 248,157 219,178Z",tip,edge,3.4);
      Paws(d,edge,fur,shade,tip);
      Path(d,"M71,110 L31,74 22,10 71,34 92,72Z M126,70 L163,24 202,6 199,63 158,101Z",fur+"/"+cap,edge,5);
      Path(d,"M68,92 L44,67 32,27 64,44 85,81Z M141,77 L170,35 194,22 187,56 156,84Z","#153D6B/#4588B4",edge,3);
      Mask(d,edge,"#D0F8FF",fur,shade);
      Path(d,"M42,126 Q15,162 42,207 L57,172 45,147 M171,122 Q173,151 191,169 L184,202 Q156,177 162,132Z","#91DBFA",edge,4.2);
      Path(d,"M32,182 L47,165 57,172 42,207Z M169,184 L176,159 191,169 184,202Z",tip,edge,3.5);
      Path(d,"M39,135 Q28,104 48,79 Q70,50 106,53 Q165,45 180,110 L173,134 149,88 101,96 60,90Z","#7ECAF9/"+cap,edge,4.2);
      Path(d,"M46,91 L78,64 102,87 135,60 166,80 149,92 102,97 64,92Z",tip);
      Path(d,"M54,78 Q71,59 106,58 L87,64Z","#F2FFFF");
      Smile(d,edge,"#6199D8","#214979",false);
    }

    static void Bow(DrawingContext d,double x,double y,double angle,double scale){
      const string edge="#863B5B";
      d.PushTransform(new TranslateTransform(x,y));
      d.PushTransform(new RotateTransform(angle));
      d.PushTransform(new ScaleTransform(scale,scale));
      Path(d,"M0,0 C-30,-24 -37,-22 -35,-4 Q-41,26 -20,15 L0,5 21,16 Q37,22 34,0 Q39,-25 18,-13Z","#FFFAF1",edge,4);
      Path(d,"M-5,0 Q-32,-22 -33,-11 L-33,-4 -24,-6 -30,0Z M6,0 Q33,-21 32,-10 L31,-3 21,-7 28,0Z","#F58AAF");
      Oval(d,0,1,10.5,10,"#FFABC4/#E5548D",edge,3.8);
      Oval(d,-3,-2,3,2,"#FFF8FD");
      d.Pop();d.Pop();d.Pop();
    }
    static void Fairy(DrawingContext d){
      const string edge="#723551",white="#FFFBF4",pink="#F79DBC",berry="#E16698";
      Sparkles(d,"#FFD5EA","#F377AA");
      Path(d,"M148,234 Q187,186 193,146 L205,159 Q227,147 232,129 C264,179 217,230 148,234Z",pink+"/"+berry,edge,4.8);
      const string ribbon="M128,162 C223,213 209,49 237,82 Q257,113 219,129";
      Path(d,ribbon,null,edge,19);Path(d,ribbon,null,white,12);
      Path(d,"M239,87 Q250,109 219,129",null,pink,12);
      Path(d,"M238,112 L226,124",null,"#81D9EC",12);Path(d,"M229,121 L218,129",null,"#367CAE",12);
      Paws(d,edge,white,"#F5CDD8",pink);
      Path(d,"M128,182 C193,168 169,232 237,220 M101,168 Q47,161 45,221",null,edge,19);
      Path(d,"M128,182 C193,168 169,232 237,220 M101,168 Q47,161 45,221",null,white,12);
      Path(d,"M47,200 L45,221 M202,215 Q215,223 237,220",null,pink,12);
      Path(d,"M46,206 L45,222 M215,219 L237,220",null,"#77DEFA",12);
      Path(d,"M45,214 L45,222 M226,220 L237,220",null,"#4385BF",12);
      TallEars(d,edge,"#FFBDD0/"+berry,"#315688/#60CADB","#FFEBEF");
      Mask(d,edge,white,"#FFF9F7","#F5D2D8");
      Path(d,"M40,117 C34,46 168,25 176,110 Q146,80 133,93 Q118,100 102,79 Q89,103 70,94 Q56,91 40,117Z",pink+"/"+berry,edge,3.6);
      Path(d,"M83,70 Q108,56 139,69 Q106,65 83,70","#FFDCEC");
      Smile(d,edge,"#71E4F8","#265880");
      Path(d,"M56,112 L51,108 M147,106 L154,101",null,edge,3);
      Bow(d,56,75,-24,.92);Bow(d,110,179,6,1.07);
    }
  }
}
