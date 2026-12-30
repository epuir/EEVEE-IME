using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32.SafeHandles;

namespace EeveeIme {
  // A launch owns one verified copy of the bundled runtime. The parent only
  // stages the file. Loading it and running JS are confined to the Job child.
  internal sealed class FreeRenderer:IDisposable {
    const string Library="Export.Free.dll";
    [DllImport("kernel32.dll",ExactSpelling=true,CharSet=CharSet.Unicode,SetLastError=true)]
    static extern SafeFileHandle CreateFileW(string name,uint access,uint share,IntPtr security,uint disposition,uint flags,IntPtr template);
    [DllImport("kernel32.dll",ExactSpelling=true,CharSet=CharSet.Unicode,SetLastError=true)]
    static extern IntPtr LoadLibraryExW(string path,IntPtr file,uint flags);
    [DllImport("kernel32.dll",ExactSpelling=true,CharSet=CharSet.Ansi,SetLastError=true)]
    static extern IntPtr GetProcAddress(IntPtr module,string symbol);
    [DllImport("kernel32.dll")]static extern bool FreeLibrary(IntPtr module);

    static Stream Resource()=>typeof(FreeRenderer).Assembly.GetManifestResourceStream(Library)
      ??throw new InvalidOperationException("此版本没有打包自由模式运行库。");
    static string Folder(string map){
      const string prefix=@"Local\EEVEE.Panel.";
      var root=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
      if(root.Length<3||root[1]!=':'||root[2]!='\\'||map==null||!map.StartsWith(prefix,StringComparison.Ordinal)||
         !Guid.TryParseExact(map.Substring(prefix.Length),"N",out Guid id))
        throw new InvalidOperationException("无法确定自由模式的本机运行目录。");
      return Path.Combine(root,"EEVEE.Free."+id.ToString("N"));
    }

    internal sealed class Package:IDisposable {
      readonly string folder,path;
      SafeFileHandle directory;
      FileStream locked;
      bool created;
      internal Package(string map){
        folder=Folder(map);path=Path.Combine(folder,Library);
        var security=new DirectorySecurity();
        security.SetAccessRuleProtection(true,false);
        using(var user=WindowsIdentity.GetCurrent())
          security.AddAccessRule(new FileSystemAccessRule(user.User,FileSystemRights.FullControl,
            InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
        if(Directory.Exists(folder))throw new IOException("自由模式运行目录已存在。");
        Directory.CreateDirectory(folder,security);
        try{
          // Open the directory itself, refusing rename/delete or a junction.
          directory=CreateFileW(folder,0,3,IntPtr.Zero,3,0x02000000|0x00200000,IntPtr.Zero);
          if(directory.IsInvalid)throw new Win32Exception();
          if((File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)throw new IOException("运行目录无效。");
          using(var data=Resource())
          using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
            created=true;
            data.CopyTo(file);
          }
          locked=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        }catch{Dispose();throw;}
      }
      public void Dispose(){
        locked?.Dispose();
        try{
          if(created){created=false;File.Delete(path);}
        }catch(IOException){}catch(UnauthorizedAccessException){}
        directory?.Dispose();
        try{Directory.Delete(folder,false);}
        catch(IOException){}catch(UnauthorizedAccessException){}
      }
    }

    // Mirror Standalone/Free/ee.h. The runtime owns the command array and
    // UTF-8 strings until the next frame. No managed callbacks or host objects.
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate IntPtr Open([In] byte[] source,[Out] byte[] error,int capacity);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate int Frame(IntPtr state,double seconds,double delta,double width,double height,
      [In] double[] values,int count,double mouseX,double mouseY,out IntPtr commands,[Out] byte[] error,int capacity);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate void Close(IntPtr state);
    readonly Open open;
    readonly Frame frame;
    readonly Close close;
    IntPtr module;
    T Resolve<T>(string name) where T:Delegate {
      var address=GetProcAddress(module,name);
      if(address==IntPtr.Zero)throw new Win32Exception();
      return Marshal.GetDelegateForFunctionPointer<T>(address);
    }

    internal FreeRenderer(string map){
      if(IntPtr.Size!=8)throw new InvalidOperationException("自由模式需要 64 位运行环境。");
      var folder=Folder(map);
      var path=Path.Combine(folder,Library);
      // Compare every byte to this EXE's resource while holding a read-only
      // lock. Resolve dependencies exclusively from the system directory.
      using(var expected=Resource())
      using(var actual=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
        const string error="自由模式运行库校验失败，请重新导出或安装。";
        if(((File.GetAttributes(folder)|File.GetAttributes(path))&FileAttributes.ReparsePoint)!=0||
            expected.Length!=actual.Length)throw new InvalidOperationException(error);
        var a=new byte[16384];
        var b=new byte[a.Length];
        int n;
        while((n=expected.Read(a,0,a.Length))>0){
          if(actual.Read(b,0,n)!=n)throw new InvalidOperationException(error);
          for(int i=0;i<n;i++)if(a[i]!=b[i])throw new InvalidOperationException(error);
        }
        module=LoadLibraryExW(path,IntPtr.Zero,0x800); // LOAD_LIBRARY_SEARCH_SYSTEM32
        if(module==IntPtr.Zero)throw new Win32Exception();
      }
      try{
        open=Resolve<Open>("ee_open");
        frame=Resolve<Frame>("ee_frame");
        close=Resolve<Close>("ee_close");
      }catch{Dispose();throw;}
    }
    public void Dispose(){
      if(module!=IntPtr.Zero){FreeLibrary(module);module=IntPtr.Zero;}
    }

    internal sealed class Machine:IDisposable {
      const int Slots=12,TextOffset=Slots*sizeof(double),Stride=TextOffset+8;
      static readonly Typeface Face=new Typeface("Microsoft YaHei UI, Segoe UI");
      readonly FreeRenderer engine;
      readonly byte[] buffer=new byte[4096];
      readonly double[] a=new double[Slots];
      readonly Dictionary<Color,SolidColorBrush> brushes=new Dictionary<Color,SolidColorBrush>();
      IntPtr state;
      double previous=-1;

      internal Machine(FreeRenderer engine,string source){
        this.engine=engine;
        state=engine.open(Encoding.UTF8.GetBytes(source+"\0"),buffer,buffer.Length);
        if(state==IntPtr.Zero)throw Error("初始化");
      }
      public void Dispose(){
        if(state!=IntPtr.Zero){engine.close(state);state=IntPtr.Zero;}
      }
      InvalidOperationException Error(string stage){
        int end=Array.IndexOf(buffer,(byte)0);
        return new InvalidOperationException("自由模式"+stage+"失败。"+Encoding.UTF8.GetString(buffer,0,end<0?buffer.Length:end));
      }

      internal void Draw(DrawingVisual visual,double seconds,double width,double height,double[] values,double x,double y,double dpi){
        buffer[0]=0;
        int count=engine.frame(state,seconds,previous<0?0:seconds-previous,width,height,values,values.Length,
          x,y,out var commands,buffer,buffer.Length);
        previous=seconds;
        if(count<0)throw Error("绘制");
        if(count>4096||count!=0&&commands==IntPtr.Zero)throw new InvalidOperationException("自由模式绘图数据无效。");
        if(brushes.Count>1024)brushes.Clear();
        using(var dc=visual.RenderOpen()){
          dc.PushClip(new RectangleGeometry(new Rect(0,0,width,height)));
          Paint(dc,commands,count,dpi);
          dc.Pop();
        }
      }

      static Color Tint(double number,double alpha){
        int rgb=(int)number;
        return Color.FromArgb((byte)Math.Round(255*alpha),(byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb);
      }
      SolidColorBrush Ink(double rgb,double alpha){
        var color=Tint(rgb,alpha);
        if(!brushes.TryGetValue(color,out var ink)){
          ink=new SolidColorBrush(color);
          ink.Freeze();
          brushes.Add(color,ink);
        }
        return ink;
      }
      Pen Stroke(double width,double rgb,double alpha){
        var pen=new Pen(Ink(rgb,alpha),width){LineJoin=PenLineJoin.Round,StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
        pen.Freeze();
        return pen;
      }
      string Text(IntPtr address){
        if(address==IntPtr.Zero)return "";
        int n=0;
        while(n<buffer.Length&&(buffer[n]=Marshal.ReadByte(address,n))!=0)n++;
        return Encoding.UTF8.GetString(buffer,0,n);
      }

      void Paint(DrawingContext dc,IntPtr commands,int count,double dpi){
        PathGeometry path=null;
        PathFigure figure=null;
        Geometry snapshot=null;
        void Move(Point p){
          if(path==null)path=new PathGeometry{FillRule=FillRule.Nonzero};
          figure=new PathFigure{StartPoint=p};
          path.Figures.Add(figure);
          snapshot=null;
        }
        for(int i=0;i<count;i++){
          var command=IntPtr.Add(commands,i*Stride);
          Marshal.Copy(command,a,0,Slots);
          var p=new Point(a[1],a[2]);
          switch((int)a[0]){
            case 1:
              dc.DrawEllipse(Ink(a[4],a[5]),null,p,a[3],a[3]);
              break;
            case 2:
              dc.DrawRectangle(Ink(a[5],a[6]),null,new Rect(p.X,p.Y,a[3],a[4]));
              break;
            case 3:
              dc.DrawLine(Stroke(a[5],a[6],a[7]),p,new Point(a[3],a[4]));
              break;
            case 4:{
              string content=Text(Marshal.ReadIntPtr(command,TextOffset));
              if(content.Length==0||a[3]<=0)break;
              var text=new FormattedText(content,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,
                Face,a[3],Ink(a[4],a[5]),dpi);
              dc.DrawText(text,new Point(p.X-text.Width/2,p.Y-text.Height/2));
              break;
            }
            case 5:{
              double size=a[4];
              dc.PushOpacity(a[5]);
              dc.DrawImage(SkinCatalog.Get((int)a[1]).Buddy,new Rect(a[2]-size/2,a[3]-size/2,size,size));
              dc.Pop();
              break;
            }
            case 6:
              dc.DrawEllipse(Ink(a[5],a[6]),null,p,a[3],a[4]);
              break;
            case 7:{
              var glow=new RadialGradientBrush(Tint(a[4],a[5]),Tint(a[4],0));
              glow.Freeze();
              dc.DrawEllipse(glow,null,p,a[3],a[3]);
              break;
            }
            case 8:{
              var gradient=new LinearGradientBrush(Tint(a[5],a[7]),Tint(a[6],a[7]),new Point(0,0),new Point(0,1));
              gradient.Freeze();
              dc.DrawRectangle(gradient,null,new Rect(p.X,p.Y,a[3],a[4]));
              break;
            }
            case 9:
              path=null;figure=null;snapshot=null;
              break;
            case 10:
              Move(p);
              break;
            case 11:
              if(figure==null){Move(p);break;}
              if(figure.IsClosed)Move(figure.StartPoint);
              figure.Segments.Add(new LineSegment(p,true));
              snapshot=null;
              break;
            case 12:
              if(figure==null)Move(p);
              if(figure.IsClosed)Move(figure.StartPoint);
              figure.Segments.Add(new BezierSegment(p,new Point(a[3],a[4]),new Point(a[5],a[6]),true));
              snapshot=null;
              break;
            case 13:
              if(figure!=null)figure.IsClosed=true;
              snapshot=null;
              break;
            case 14:case 15:
              if(path==null)break;
              // WPF retains geometries. Later path edits must not change a
              // previous draw, but fill and stroke can share a frozen copy.
              if(snapshot==null)snapshot=(Geometry)path.GetAsFrozen();
              if(a[0]==14)dc.DrawGeometry(Ink(a[1],a[2]),null,snapshot);
              else dc.DrawGeometry(null,Stroke(a[1],a[2],a[3]),snapshot);
              break;
            default:throw new InvalidOperationException("无法识别自由模式绘图指令。");
          }
        }
      }
    }
  }
}
