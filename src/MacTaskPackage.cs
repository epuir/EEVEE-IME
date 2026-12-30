using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;

namespace EeveeIme {
  // The local port implements one reviewed program. Its Windows body is only
  // an identifier. Neither the source nor a task record enters the .app.
  internal static partial class MacTaskPackage {
    const string EyeBody="FB809D92D56CB60D3DEC04BDEDBB30919CED46C4142531BECCF9486C0749B84D";
    const string Safety="本包未经 Apple 公证。请保留 macOS 的安全检查。若系统阻止打开，请向提供者索取已签名并公证的版本。\n"+
      "无需安装 EEVEE。包内不含输入法、AI 模型或 EEVEE 账户配置。\n";
    static readonly Encoding utf8=new UTF8Encoding(false,true);

    internal static bool IsEye(TaskExport task){
      if(task==null||task.Controls!=16||task.Shell!="Windows PowerShell"&&task.Shell!="PowerShell 7")return false;
      using(var panel=ScriptPanel.Parse(task.Code)){
        bool Match(int i,string kind,string label,int max){
          var c=panel.Items[i];
          return c.Label==label&&c.Kind==kind&&c.Min==0&&c.Step==1&&c.Max==max;
        }
        if(!Match(0,"toggle","开启护眼",1)||!Match(1,"range","降低亮度",65)||
           !Match(2,"range","暖色强度",60)||!Match(3,"color","护眼色",0xffffff))return false;
        for(int i=0;i<6;i++)
          if(!Match(4+i,"toggle","屏幕"+(i+1),1)||!Match(10+i,"range","屏"+(i+1)+"强度",150))return false;
      }
      // Allow different panel defaults but never silently replace a different
      // effect or a script with additional actions by a screen overlay.
      var body=task.Code.Substring(task.Code.IndexOf("#>",StringComparison.Ordinal)+2);
      using(var hash=SHA256.Create()){
        var bytes=hash.ComputeHash(utf8.GetBytes(body.Trim()));
        return BitConverter.ToString(bytes).Replace("-","")==EyeBody;
      }
    }

    static string PublicName(TaskExport task,string fallback){
      var title=task.Title.Trim().TrimEnd('.',' ');
      if(title.Length==0||title.Length>60||title[0]=='.'||title[0]=='-'||title.Contains("..")||
         title.IndexOfAny(Path.GetInvalidFileNameChars())>=0)return fallback;
      return title;
    }

    internal static byte[] Script(TaskExport task,string reviewedZsh,CancellationToken ct){
      ct.ThrowIfCancellationRequested();
      if(task.Scene!=null)throw new InvalidOperationException("请直接导出跨平台应用。");
      // Never prepend startup commands or alter bytes after the review.
      if(reviewedZsh==null||MacScriptConversion.Parse(reviewedZsh)!=reviewedZsh)
        throw new InvalidOperationException("请先检查并确认完整的 Mac 脚本。");
      string file=PublicName(task,"Mac 任务")+".command";
      return Pack(new Dictionary<string,byte[]>{
        {file,utf8.GetBytes(reviewedZsh)},
        {"使用说明.txt",utf8.GetBytes("Mac 终端脚本\n\n用访达解压 ZIP。请先用文本编辑器核对 .command 内容、所需依赖和文件路径。"+
          "仅在信任来源并了解操作后双击运行，输出显示在终端中。\n这是 AI 转换的 zsh 脚本，未在 Mac 上验证，外部程序和文件不随包附带。\n\n"+Safety)}
      },file,ct);
    }

    internal static byte[] Eye(TaskExport task,CancellationToken ct){
      ct.ThrowIfCancellationRequested();
      if(!IsEye(task))throw new InvalidOperationException("本地导出仅支持已识别的六屏护眼脚本。其他任务请使用 AI 转换并核对代码。");
      return PackageEye(task,ct);
    }
    static byte[] PackageEye(TaskExport task,CancellationToken ct)=>Application(task,null,ct);
    internal static byte[] Scene(TaskExport task,CancellationToken ct){
      ct.ThrowIfCancellationRequested();
      if(task.Scene==null||task.Shell!=SceneProgram.Host)throw new InvalidOperationException("请从跨平台方案导出。");
      return Application(task,SceneProgram.Parse(task.Code),ct);
    }
    static byte[] Application(TaskExport task,SceneProgram scene,CancellationToken ct){
      string title=PublicName(task,scene==null?"护眼模式":"伊布桌面场景");
      string player=scene==null?"EyeComfort":"Scene";
      string contents=title+".app/Contents/",resources=contents+"Resources/",exe=contents+"MacOS/"+player;
      var files=new Dictionary<string,byte[]>();
      using(var binary=typeof(MacTaskPackage).Assembly.GetManifestResourceStream("Export.Mac."+player))
      using(var buffer=new MemoryStream()){
        if(binary==null||binary.Length<48)throw new InvalidOperationException("安装包缺少 Mac 应用模板，请重新安装。");
        binary.CopyTo(buffer);
        files.Add(exe,buffer.ToArray());
      }
      files.Add(contents+"Info.plist",Info(title,player));
      files.Add(resources+"Task.plist",Settings(title,task,scene));
      if(scene!=null){
        using(var license=typeof(MacTaskPackage).Assembly.GetManifestResourceStream("QuickJS-LICENSE.txt"))
        using(var buffer=new MemoryStream()){
          license.CopyTo(buffer);
          files.Add(resources+"QuickJS-LICENSE.txt",buffer.ToArray());
        }
      }
      AddImages(files,resources,task.ExportSkin.Id,ct);
      files.Add("使用说明.txt",utf8.GetBytes(title+" · macOS 13 或更高版本（Apple 芯片或 Intel）\n\n"+
        "用访达解压 ZIP，保留整个 .app。确认来源可信后，将应用拖到“应用程序”文件夹并双击打开。\n"+
        (scene!=null?"点击运行开始绘制，在面板实时调整效果、切换伊布主题。停止或关闭窗口将移除所有图层。\n":
        "可在控制窗口开关护眼效果、调整亮度和暖色，并为前六块屏幕分别调节。屏幕顺序以 Mac 为准。退出应用可移除遮罩。\n")+
        "应用使用本机绘图功能，无需 PowerShell。\n\n"+Safety));
      return Pack(files,exe,ct);
    }

    static byte[] Plist(Action<XmlWriter> fields){
      using(var buffer=new MemoryStream()){
        using(var w=XmlWriter.Create(buffer,new XmlWriterSettings{Encoding=utf8,Indent=true,NewLineChars="\n"})){
          w.WriteStartDocument();
          w.WriteDocType("plist","-//Apple//DTD PLIST 1.0//EN","http://www.apple.com/DTDs/PropertyList-1.0.dtd",null);
          w.WriteStartElement("plist");w.WriteAttributeString("version","1.0");
          w.WriteStartElement("dict");
          fields(w);
          w.WriteEndElement();w.WriteEndElement();
          w.WriteEndDocument();
        }
        return buffer.ToArray();
      }
    }
    static void Field(XmlWriter w,string key,string value){
      w.WriteElementString("key",key);w.WriteElementString("string",value);
    }
    static void Number(XmlWriter w,string key,int value){
      w.WriteElementString("key",key);w.WriteElementString("integer",XmlConvert.ToString(value));
    }
    static byte[] Info(string title,string player)=>Plist(w=>{
      Field(w,"CFBundleDevelopmentRegion","zh_CN");
      Field(w,"CFBundleDisplayName",title);
      Field(w,"CFBundleName",title);
      Field(w,"CFBundleExecutable",player);
      Field(w,"CFBundleIdentifier","com.github.epuir.eevee."+player.ToLowerInvariant());
      Field(w,"CFBundleInfoDictionaryVersion","6.0");
      Field(w,"CFBundlePackageType","APPL");
      Field(w,"CFBundleIconFile","AppIcon.icns");
      Field(w,"CFBundleVersion","1");
      Field(w,"CFBundleShortVersionString","1.0");
      Field(w,"LSMinimumSystemVersion","13.0");
      w.WriteElementString("key","NSHighResolutionCapable");w.WriteElementString("true","");
    });
    static byte[] Settings(string title,TaskExport task,SceneProgram scene)=>Plist(w=>{
      void Scalar(double n){
        if(n%1==0)w.WriteElementString("integer",XmlConvert.ToString(checked((int)n)));
        else w.WriteElementString("real",XmlConvert.ToString(n));
      }
      void Real(string key,double n){w.WriteElementString("key",key);Scalar(n);}
      void Values(string key,IEnumerable<double> values){
        w.WriteElementString("key",key);w.WriteStartElement("array");
        foreach(var n in values)Scalar(n);
        w.WriteEndElement();
      }
      int Rgb(Color c)=>(c.R<<16)|(c.G<<8)|c.B;
      var skin=task.ExportSkin;
      Field(w,"Title",title);Number(w,"Skin",skin.Id);
      w.WriteElementString("key","Dark");w.WriteElementString(skin.Dark?"true":"false","");
      Values("Values",task.ExportValues);
      using(var panel=ScriptPanel.Parse(task.Code)){
        Values("Defaults",panel.Items.Select(item=>item.Default));
        if(scene!=null){
          Number(w,"Version",scene.JavaScript==null?1:2);
          if(scene.JavaScript!=null)Field(w,"JavaScript",scene.JavaScript);
          Real("Duration",scene.Duration);
          w.WriteElementString("key","Controls");w.WriteStartElement("array");
          foreach(var item in panel.Items){
            w.WriteStartElement("dict");
            Field(w,"Kind",item.Kind);Field(w,"Label",item.Label);
            Real("Min",item.Min);Real("Max",item.Max);Real("Step",item.Step);
            w.WriteElementString("key","Options");w.WriteStartElement("array");
            foreach(string label in item.Options)w.WriteElementString("string",label);
            w.WriteEndElement();w.WriteEndElement();
          }
          w.WriteEndElement();
          w.WriteElementString("key","Layers");w.WriteStartElement("array");
          foreach(var layer in scene.Layers){
            w.WriteStartElement("dict");Field(w,"Op",layer.Op);Field(w,"Text",layer.Text);
            Real("Enabled",layer.Enabled);Values("Args",layer.Args);
            w.WriteEndElement();
          }
          w.WriteEndElement();
        }
      }
      w.WriteElementString("key","Themes");w.WriteStartElement("array");
      for(int i=0;i<18;i++){
        var s=SkinCatalog.Get(i%9,i>=9);
        w.WriteStartElement("dict");
        Field(w,"Name",s.Name);Number(w,"Ink",Rgb(s.Ink));Number(w,"Accent",Rgb(s.Accent));
        Number(w,"Paper",Rgb(s.Paper));Number(w,"Wash",Rgb(s.Wash));Number(w,"Soft",Rgb(s.Soft));
        Number(w,"Border",Rgb(s.Border));Number(w,"Selected",Rgb(s.Selected));
        w.WriteEndElement();
      }
      w.WriteEndElement();
    });

    static byte[] Png(DrawingImage source,int size){
      var visual=new DrawingVisual();
      using(var draw=visual.RenderOpen())draw.DrawImage(source,new System.Windows.Rect(0,0,size,size));
      var bitmap=new RenderTargetBitmap(size,size,96,96,PixelFormats.Pbgra32);
      bitmap.Render(visual);
      var png=new PngBitmapEncoder();
      png.Frames.Add(BitmapFrame.Create(bitmap));
      using(var stream=new MemoryStream()){
        png.Save(stream);
        return stream.ToArray();
      }
    }
    static byte[] Icns(int id,CancellationToken ct){
      // PNG chunks in an icns file carry their own 4-byte type and a
      // big-endian length which includes the chunk header.
      using(var stream=new MemoryStream())
      using(var writer=new BinaryWriter(stream)){
        void Length(int value)=>writer.Write(System.Net.IPAddress.HostToNetworkOrder(value));
        writer.Write(Encoding.ASCII.GetBytes("icns"));Length(0);
        var portrait=id==0?EeveeArt.Face:SkinCatalog.Get(id).Buddy;
        int size=16;
        foreach(var type in new[]{"icp4","icp5","icp6","ic07","ic08","ic09","ic10"}){
          ct.ThrowIfCancellationRequested();
          var bytes=Png(size<=32&&id==0?EeveeArt.Make("Badge"):portrait,size);
          writer.Write(Encoding.ASCII.GetBytes(type));Length(bytes.Length+8);writer.Write(bytes);
          size*=2;
        }
        stream.Position=4;Length((int)stream.Length);
        return stream.ToArray();
      }
    }
    static void AddImages(Dictionary<string,byte[]> files,string prefix,int id,CancellationToken ct){
      // Only frozen SkinCatalog drawings cross threads. The WPF visual and
      // PNG encoder are created and disposed on the same apartment.
      void Render(){
        for(int i=0;i<9;i++){
          ct.ThrowIfCancellationRequested();
          files.Add(prefix+"Skin"+i+".png",Png(SkinCatalog.Get(i).Buddy,256));
        }
        files.Add(prefix+"AppIcon.icns",Icns(id,ct));
      }
      if(Thread.CurrentThread.GetApartmentState()==ApartmentState.STA){Render();return;}
      var done=new TaskCompletionSource<bool>();
      var worker=new Thread(()=>{
        try{Render();done.SetResult(true);}
        catch(Exception ex){done.SetException(ex);}
        finally{System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();}
      }){IsBackground=true,Name="Mac task images"};
      worker.SetApartmentState(ApartmentState.STA);
      worker.Start();
      done.Task.GetAwaiter().GetResult();
    }

    static byte[] Pack(Dictionary<string,byte[]> files,string executable,CancellationToken ct){
      using(var output=new MemoryStream()){
        using(var zip=new ZipArchive(output,ZipArchiveMode.Create,true,Encoding.UTF8)){
          foreach(var file in files){
            ct.ThrowIfCancellationRequested();
            var item=zip.CreateEntry(file.Key);
            // POSIX mode occupies the high word. Keep the low DOS attributes clear.
            item.ExternalAttributes=(file.Key==executable?0x81ed:0x81a4)<<16;
            using(var entry=item.Open())entry.Write(file.Value,0,file.Value.Length);
          }
        }
        ct.ThrowIfCancellationRequested();
        var bytes=output.ToArray();
        // Windows .NET Framework writes a DOS creator id. Signal Unix so
        // Finder preserves the mode set above. Patch only our own short,
        // comment-free non-ZIP64 central directory, never an external file.
        int Short(int offset)=>BitConverter.ToUInt16(bytes,offset);
        int end=bytes.Length-22;
        if(BitConverter.ToUInt32(bytes,end)!=0x06054b50||Short(end+10)!=files.Count)throw new InvalidDataException();
        int p=BitConverter.ToInt32(bytes,end+16);
        bool found=false;
        for(int i=0;i<files.Count;i++){
          if(p<0||p>end-46||BitConverter.ToUInt32(bytes,p)!=0x02014b50)throw new InvalidDataException();
          int length=Short(p+28);
          bool run=utf8.GetString(bytes,p+46,length)==executable;
          bytes[p+5]=3;
          if(Short(p+40)!=(run?0x81ed:0x81a4))throw new InvalidDataException("Mac 文件权限写入失败。");
          found|=run;
          p+=46+length+Short(p+30)+Short(p+32);
        }
        if(!found||p!=end)throw new InvalidDataException();
        return bytes;
      }
    }
  }
}
