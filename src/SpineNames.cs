using System;
using System.IO;
using System.Text;
using System.Threading;

namespace EeveeIme {
  // Read just the names from a Spine 3.8 binary. A printable byte sequence
  // might also be a bone, skin, attachment or event, so validate every section
  // and require exact EOF before returning anything. Never load game code.
  internal sealed class SpineNames {
    readonly byte[] bytes;
    readonly CancellationToken cancel;
    static readonly Encoding utf8=new UTF8Encoding(false,true);
    int at,steps;
    bool extras;
    bool[] audio;
    internal SpineNames(byte[] data,CancellationToken token){bytes=data;cancel=token;}
    void Skip(int n){
      if(n<0||n>bytes.Length-at)throw new InvalidDataException();
      at+=n;
    }
    int Byte(){
      if((steps++&4095)==0)cancel.ThrowIfCancellationRequested();
      if(at>=bytes.Length)throw new InvalidDataException();
      return bytes[at++];
    }
    bool Flag(){
      int v=Byte();if(v>1)throw new InvalidDataException();return v==1;
    }
    int Var(){
      int value=0;
      for(int shift=0;shift<=28;shift+=7){
        int b=Byte();
        if(shift==28&&b>15)throw new InvalidDataException();
        value|=(b&127)<<shift;
        if(b<128)return value;
      }
      throw new InvalidDataException();
    }
    int Count(int max=1000000){
      int n=Var();if(n<0||n>max)throw new InvalidDataException();return n;
    }
    int SkipText(){
      int n=Math.Max(0,Count()-1);Skip(n);return n;
    }
    string Name(){
      int n=Count(512)-1;
      if(n<=0)throw new InvalidDataException();
      Skip(n);return utf8.GetString(bytes,at-n,n);
    }
    void ListOfIndices(){for(int i=Count();i>0;i--)Var();}
    void Vertices(int n){
      if(!Flag()){Skip(8*n);return;}
      for(int i=0;i<n;i++)for(int j=Count();j>0;j--){Var();Skip(12);}
    }
    void Skin(bool first){
      if(!first){Var();for(int k=0;k<4;k++)ListOfIndices();}
      for(int slots=Count();slots>0;slots--){
        Var();
        for(int a=Count();a>0;a--){
          Var();Var();
          switch(Byte()){
            case 0: Var();Skip(32);break; // region
            case 1: Vertices(Count());if(extras)Skip(4);break;
            case 2: // mesh
              Var();Skip(4);int vertices=Count();
              Skip(8*vertices);Skip(2*Count());Vertices(vertices);Var();
              if(extras){Skip(2*Count());Skip(8);}break;
            case 3: Var();Skip(4);Var();Var();Flag();if(extras)Skip(8);break;
            case 4: Flag();Flag();int points=Count();Vertices(points);Skip(4*(points/3));if(extras)Skip(4);break;
            case 5: Skip(12);if(extras)Skip(4);break;
            case 6: Var();Vertices(Count());if(extras)Skip(4);break;
            default:throw new InvalidDataException();
          }
        }
      }
    }
    void Frames(int width){
      for(int i=Count();i>0;i--){
        if(width==0){Skip(4);Var();continue;} // slot attachment
        if(width<0){ // deform
          Skip(4);int n=Count();if(n>0){Var();Skip(4*n);}
        }else Skip(width);
        if(i>1){
          int curve=Byte();
          if(curve==2)Skip(16);else if(curve>2)throw new InvalidDataException();
        }
      }
    }
    void Timelines(params int[] widths){
      for(int i=Count();i>0;i--){
        Var();
        for(int j=Count();j>0;j--){
          int kind=Byte();if(kind>=widths.Length)throw new InvalidDataException();
          Frames(widths[kind]);
        }
      }
    }
    void Animation(){
      Timelines(0,8,12);Timelines(8,12,12,12);
      for(int i=Count();i>0;i--){Var();Frames(15);}
      for(int i=Count();i>0;i--){Var();Frames(20);}
      Timelines(8,8,12);
      for(int skin=Count();skin>0;skin--){
        Var();
        for(int slot=Count();slot>0;slot--){
          Var();
          for(int a=Count();a>0;a--){Var();Frames(-1);}
        }
      }
      for(int i=Count();i>0;i--){
        Skip(4);for(int j=Count();j>0;j--){Var();Var();}
      }
      for(int i=Count();i>0;i--){
        Skip(4);int id=Count(audio.Length-1);Var();Skip(4);
        if(Flag())SkipText();if(audio[id])Skip(8);
      }
    }
    internal string[] Read(){
      SkipText();
      if(!Name().StartsWith("3.8.",StringComparison.Ordinal))throw new InvalidDataException();
      Skip(16);extras=Flag();
      if(extras){Skip(4);SkipText();SkipText();}
      for(int i=Count();i>0;i--)SkipText();
      int bones=Count();
      for(int i=0;i<bones;i++){
        SkipText();if(i>0)Var();Skip(32);Var();Flag();if(extras)Skip(4);
      }
      for(int i=Count();i>0;i--){SkipText();Var();Skip(8);Var();Var();}
      for(int k=0;k<3;k++)for(int i=Count();i>0;i--){
        SkipText();Var();Flag();ListOfIndices();Var();
        if(k==0)Skip(12);
        if(k==1)Skip(42);
        if(k==2){Var();Var();Var();Skip(20);}
      }
      Skin(true);for(int i=Count();i>0;i--)Skin(false);
      audio=new bool[Count(65535)];
      for(int i=0;i<audio.Length;i++){
        Var();Var();Skip(4);SkipText();audio[i]=SkipText()>0;if(audio[i])Skip(8);
      }
      var names=new string[Count(4096)];
      for(int i=0;i<names.Length;i++){names[i]=Name();Animation();}
      if(at!=bytes.Length)throw new InvalidDataException();
      return names;
    }
  }
}
