#if CHECK
using System;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EeveeIme {
  internal static partial class Checks {
    // Only fixed synthetic sources and offscreen visuals. Never load a user's
    // task, read a cursor position or put a window on the desktop.
    static void CheckFreeDrawing(){
      const string script=@"function draw(g,t,dt,w,h,p,s,m){
        if(m.inside || m.x!==-1 || m.y!==-1 || w!==256 || h!==128)throw Error('viewport');
        if(t===0 ? (s.seen || dt!==0) : (!s.seen || dt!==t))throw Error('VM state');
        s.seen=true;
        let pt=g.project(12,14,600);
        if(pt.x!==134 || pt.y!==71 || pt.scale!==0.5)throw Error('projection');
        g.circle(15,15,12,p[0]); g.rect(32,5,20,20,'#00FF00'); g.line(60,5,80,25,4,255);
        g.text(105,15,16,0xFFFFFF,'中文'); g.image(0,150,15,28,1); g.ellipse(180,15,12,10,0xFF00FF);
        g.glow(220,15,10,0xFFFF00); g.gradient(10,35,20,20,0xFF0000,0x0000FF);
        g.beginPath(); g.moveTo(45,35); g.lineTo(70,35); g.bezierTo(70,45,70,50,70,55);
        g.lineTo(45,55); g.closePath(); g.fill(0xFFFF00); g.stroke(3,0xFFFFFF);
        g.moveTo(95,55); g.lineTo(115,55); g.lineTo(110,80); g.closePath(); g.fill(0xFF0000,0.5);
        g.ring(160,50,12,3,0xFF00FF); g.poly([183,34,187,40,200,31],0xFFFFFF);
      }";
      var pixels=new uint[256*128];
      var visual=new DrawingVisual();
      void Paint(FreeRenderer.Machine vm,double time,double color,double x=-1,double y=-1){
        vm.Draw(visual,time,256,128,new[]{color},x,y,1);
        var image=new RenderTargetBitmap(256,128,96,96,PixelFormats.Pbgra32);
        image.Render(visual);
        image.CopyPixels(pixels,256*4,0);
      }
      uint At(int x,int y)=>pixels[x+256*y];
      int Area(int left,int width){
        int n=0;
        for(int x=left;x<left+width;x++)for(int y=0;y<30;y++)if(At(x,y)!=0)n++;
        return n;
      }

      string map=@"Local\EEVEE.Panel."+Guid.NewGuid().ToString("N");
      using(var package=new FreeRenderer.Package(map))
      using(var lib=new FreeRenderer(map)){
        using(var first=new FreeRenderer.Machine(lib,script))
        using(var second=new FreeRenderer.Machine(lib,script)){
          Paint(first,0,0xFF0000);
          Assert(At(15,15)==0xFFFF0000&&At(40,15)==0xFF00FF00&&At(70,15)==0xFF0000FF&&
            At(180,15)==0xFFFF00FF&&Area(85,40)>24&&Area(136,28)>100&&At(1,125)==0,
            "Free drawing: shapes, UTF-8 text, skin image and transparent background");
          Assert((At(220,15)>>24)>200&&(At(228,15)>>24)<100&&(At(15,36)&255)<60&&(At(15,54)&255)>200,
            "Free drawing: radial glow and vertical gradient");
          Assert(At(55,45)>>24==255&&At(108,62)>>24>100&&At(108,62)>>24<160&&
            At(172,50)>>24>160&&At(189,35)>>24>160,"Free drawing: frozen paths, opacity, ring and polygon");
          Paint(second,0,0x112233);
          Assert(At(15,15)==0xFF112233,"Free drawing: independent state per monitor");
          Paint(first,.033,0x778899);
          Assert(At(15,15)==0xFF778899,"Free drawing: persistent state, elapsed time and live controls");
        }
        using(var mouse=new FreeRenderer.Machine(lib,
          "function draw(g,t,dt,w,h,p,s,m){if(m.inside&&!t)g.circle(m.x,m.y,5,p[0]);}")){
          Paint(mouse,0,0xABCDEF,100,80);
          Assert(At(100,80)==0xFFABCDEF,"Free drawing: monitor-local mouse position");
          Paint(mouse,.033,0xABCDEF,100,80);
          Assert(Array.TrueForAll(pixels,p=>p==0),"Free drawing: empty frame clears the previous image");
        }
        void Reject(string source,string reason){
          try{using(var vm=new FreeRenderer.Machine(lib,source))Paint(vm,0,0);}
          catch(InvalidOperationException ex)when(ex.Message.Contains(reason)){
            Assert(true,"Free drawing: rejected "+reason);return;
          }
          throw new Exception("Free drawing failed to reject "+reason);
        }
        Reject("let n=1;","缺少");
        Reject("function draw(){throw Error('中文异常')}","中文异常");
        Reject("function draw(g){g.line(1,2,3,4,2,'green')}","颜色");
        Reject("for(;;){}function draw(){}","超时");
        Reject("function draw(){while(true){}}","超时");
        Reject("function draw(){try{new ArrayBuffer(64*1024*1024)}catch(e){throw Error('内存限制')}}","内存限制");
        using(var isolated=new FreeRenderer.Machine(lib,
          "function draw(g){if(typeof eval!=='undefined'||typeof Function!=='undefined'||typeof fetch!=='undefined'||"+
          "typeof require!=='undefined'||typeof process!=='undefined'||typeof std!=='undefined'||typeof os!=='undefined'||"+
          // With the function prototypes' own constructor removed, objects
          // inherit Object.prototype.constructor, which cannot compile JS.
          "[function(){},async function(){},function*(){},async function*(){}].some(fn=>fn.constructor!==Object))"+
          "throw Error('unexpected host function');g.circle(32,32,5,255);}")){
          Paint(isolated,0,0);
          Assert(At(32,32)==0xFF0000FF,"Free drawing: no host bindings or dynamic constructor");
        }
        Reject("function draw(g){for(let i=0;i<4097;i++)g.circle(0,0,1,0)}","超限");
      }
    }
  }
}
#endif
