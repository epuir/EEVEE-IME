#if CHECK
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;

namespace EeveeIme {
  internal static partial class Checks {
    // A continuously rotating star globe with independently tilted comet trails.
    const string OrbitExample="<#EeveePanel:range|运行秒数|0|120|1|30;toggle|跟随鼠标|1;range|转速|0|4|0.1|1;"+
      "color|星光|#FFD577;range|星数|40|480|10|240;choice|轨道|1|单环|双环|三环#>EeveeJS/1;duration|@1;"+
      "function draw(g,t,dt,w,h,p,s,m){const {sin,cos,sqrt,PI}=Math,R=Math.min(136,w*.24,h*.24),follow=m.inside&&p[1],"+
      "x=follow?m.x:w/2,y=follow?m.y:h/2,k=1-Math.exp(-9*dt);if(!s.pos)s.pos=[x,y];"+
      "s.pos[0]+=(x-s.pos[0])*k;s.pos[1]+=(y-s.pos[1])*k;s.a=(s.a||0)+dt*p[2];"+
      "const a=s.a,c=p[3],n=p[4],u=s.pos[0],v=s.pos[1],blue=0x88EDFF;"+
      "function point(x,y,z){const q=g.project(x,y,z,600);return [u+q.x-w/2,v+q.y-h/2,q.scale]}"+
      "g.glow(u,v,R*1.35,0x2764CB,.27);g.glow(u,v,R*.55,blue,.19);"+
      "for(let i=0;i<n;i++){const b=1-(2*i+1)/n,r=sqrt(1-b*b),f=i*2.39996+a*.65,z=r*sin(f),"+
      "[X,Y,S]=point(R*r*cos(f),R*(.94*b-.342*z),R*(.342*b+.94*z)),hue=i%4?blue:c,"+
      "shine=(.64+.25*sin(i*3+a*3))*(.71-.28*z);g.circle(X,Y,1.65*S,hue,shine);"+
      "if(i%6===0)g.glow(X,Y,9*S,hue,shine*.57)}"+
      "for(let j=0;j<=p[5];j++){let prev;const tilt=.48-j*1.1,co=cos(tilt),si=sin(tilt),hue=j===1?blue:c;"+
      "for(let i=60;i>=0;i--){const f=a*(1.4+j*.26)-i*.065+PI*j*.82,A=R*1.45*cos(f),B=R*.39*sin(f),"+
      "q=point(A*co-B*si,A*si+B*co,R*sin(f)),L=1-i/61;"+
      "if(prev)g.line(prev[0],prev[1],q[0],q[1],.4+2*L*L,hue,.89*L*L);prev=q}"+
      "const [X,Y,S]=prev;g.glow(X,Y,24*S,hue,.9);g.circle(X,Y,3*S,0xffffff);"+
      "g.line(X-9,Y,X+9,Y,1,0xffffff,.82);g.line(X,Y-9,X,Y+9,1,0xffffff,.82)}}";
    static async Task CheckFreeEngine(){
      CheckFreeDrawing();
      var scene=SceneProgram.Parse(OrbitExample);
      Assert(scene.JavaScript.StartsWith("function draw(")&&scene.Duration==-1&&scene.Layers.Length==0&&
        SceneProgram.Parse(SceneGeneration.Example).JavaScript==null,"Free: separate versioned bodies with common control bindings");
      const string prefix="<#EeveePanel:range|时长|1|5|1|3#>EeveeJS/1;duration|@1;";
      foreach(string body in new[]{"","function draw(","function other(){}","async function draw(){}",
        "function* draw(){}","function draw(){import('x')}","function draw(){eval('1')}","function draw(){let x=;}",
        "function draw(){}\n","function draw(){}"+new string(' ',SceneProgram.FreeLimit)})
        Assert(!SceneProgram.Valid(prefix+body),"Free: reject incomplete, dynamic or overlong code");
      foreach(var invalid in new[]{"@2","@4","-1","86401","@17","Infinity"})
        Assert(!SceneProgram.Valid(OrbitExample.Replace("duration|@1","duration|"+invalid)),"Free: invalid duration "+invalid);
      var directory=Directory.CreateDirectory(Path.Combine(where,"free")).FullName;
      var record=EffectRecord.Program(SceneProgram.Host,OrbitExample,"星轨");
      var token=CancellationToken.None;
      Assert(TerminalRevision.Rules(record,24000).Contains(FreeGeneration.Language),"Free: discussion retains its language");
      string Revision(string code)=>TerminalRevision.Begin+"\nscene 星轨二号\n"+code+"\n"+TerminalRevision.End;
      var changed=await TerminalRevision.Parse(Revision(OrbitExample.Replace("FFD577","FFEEDD")),record,24000,()=>true,null,null,token);
      Assert(changed.Command.Contains("FFEEDD")&&record.Command==OrbitExample,"Free: discussion creates a separate revision");
      try{await TerminalRevision.Parse(Revision(SceneGeneration.Example),record,24000,()=>true,null,null,token);throw new Exception("engine switched");}
      catch(InvalidOperationException){Assert(true,"Free: discussion cannot downgrade to layers");}
      var previous=SkinUI.Current;
      try{
        SkinUI.Apply(5,true);
        var task=new TaskExport(record,new double[]{10,0,1.5,0x92dff0,280,2});
        await CheckSceneDialog(task,directory);
        var win=await Task.Run(()=>task.Build(ExportFormat.Panel,token));
        var mac=await Task.Run(()=>task.Build(ExportFormat.MacScene,token));
        const string root="星轨.app/Contents/";
        var files=MacArchive(mac,root+"MacOS/Scene");
        CheckMacBinary(files[root+"MacOS/Scene"]);
        var settings=MacPlist(files[root+"Resources/Task.plist"]);
        XmlNode Field(string key)=>settings.SelectSingleNode("key[.='"+key+"']/following-sibling::*[1]");
        Assert(files.Count==15&&files.ContainsKey(root+"Resources/QuickJS-LICENSE.txt")&&
          Field("Version").InnerText=="2"&&Field("JavaScript").InnerText==task.Scene.JavaScript&&
          Field("Layers").ChildNodes.Count==0&&Field("Controls").ChildNodes.Count==6&&
          Field("Duration").InnerText=="-1"&&Field("Skin").InnerText=="5"&&Field("Themes").ChildNodes.Count==18&&
          Field("Values").ChildNodes[2].InnerText=="1.5"&&Field("Defaults").ChildNodes[2].InnerText=="1",
          "Free: universal Mac package contains the reviewed JS, themes, current controls and defaults");
        Assert(Encoding.UTF8.GetString(win).Contains(OrbitExample)&&win.Length>1000000,
          "Free: Windows embeds the same source and runtime");
        var map=@"Local\EEVEE.Panel."+Guid.NewGuid().ToString("N");
        using(var pkg=new FreeRenderer.Package(map))
        using(var lib=new FreeRenderer(map))
        using(var vm=new FreeRenderer.Machine(lib,scene.JavaScript)){
          var visual=new DrawingVisual();
          for(int frame=0;frame<12;frame++)vm.Draw(visual,frame/30.0,640,480,task.ExportValues,-1,-1,1);
          var target=new RenderTargetBitmap(640,480,96,96,PixelFormats.Pbgra32);
          target.Render(visual);
          var px=new uint[640*480];target.CopyPixels(px,640*4,0);
          Assert(px[0]==0&&px.Count(v=>v!=0)>15000,"Free: animated sample draws non-empty content on a transparent background");
          var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(target));
          using(var output=File.Create(Path.Combine(directory,"orbit.png")))encoder.Save(output);
        }
        await CheckSceneJobs(directory,true);
        await CheckScenePlayer(directory,true);
      }finally{SkinUI.Apply(previous.Id,previous.Dark);}
    }
  }
}
#endif
