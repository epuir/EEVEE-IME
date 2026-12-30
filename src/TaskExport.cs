using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management.Automation.Language;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace EeveeIme {
  internal enum ExportFormat { Script, Application, Panel, MacEye, MacScript, MacScene }

  // A snapshot contains only the reviewed source, public title, display theme
  // and controls. Never serialize a task record or a task-host launch ticket.
  internal sealed class TaskExport {
    internal readonly string Title,Shell,Code;
    internal readonly SceneProgram Scene;
    internal string ThemeName=>skin.Name+(skin.Dark?" · 夜间":" · 日间");
    internal ImageSource Portrait=>skin.Buddy;
    internal SkinCatalog ExportSkin=>skin;
    internal double[] ExportValues=>values==null?null:(double[])values.Clone();
    internal readonly int Controls;
    internal readonly bool Live,Saved;
    readonly double[] values;
    readonly SkinCatalog skin;
    static readonly Encoding utf8=new UTF8Encoding(false,true);
    static readonly Regex localLauncher=new Regex(
      @"\bEEVEE-IME\.exe\b|--task\s+[0-9a-f]{16,}\b|(?:^|[\\/])TerminalScripts[\\/]EEVEE-[^""'\r\n]*\.ps1\b",
      RegexOptions.CultureInvariant|RegexOptions.IgnoreCase,TimeSpan.FromMilliseconds(500));
    internal TaskExport(EffectRecord record,double[] current=null){
      if(record==null||!record.Script)throw new InvalidOperationException("此任务没有可导出的脚本。");
      Shell=record.Origin;Saved=record.SavedBody!=null;
      Code=record.SavedBody??record.Command;
      if(Shell!="CMD"&&Shell!="Windows PowerShell"&&Shell!="PowerShell 7"&&Shell!=SceneProgram.Host||
         Saved&&Shell!="Windows PowerShell"||!TerminalPayload.ValidScript(Code)||
         !Saved&&!TerminalCommand.SingleLine(Code,TerminalCommand.DirectLimit(Shell,TerminalCommand.Limit)))
        throw new InvalidOperationException("脚本正文不完整或终端类型不受支持，请重新选择原始任务。");
      if(Shell==SceneProgram.Host)Scene=SceneProgram.Parse(Code);
      else if(localLauncher.IsMatch(Code))
        throw new InvalidOperationException("这条命令依赖本机 EEVEE，请从原任务或已保存的脚本正文导出。");
      Title=TerminalCommand.SingleLine(record.Title,100)?record.Title:"独立任务";
      using(var panel=ScriptPanel.Parse(Code)){
        Controls=panel?.Items.Length??0;
        if(current!=null&&current.Length!=Controls)
          throw new InvalidOperationException("任务的调节参数已变化，请重新导出。");
        if(Controls!=0){
          Live=current!=null;
          values=new double[Controls];
          for(int i=0;i<Controls;i++)
            values[i]=Live?panel.Items[i].Snap(current[i]):panel.Items[i].Default;
        }else if(Code.IndexOf("EEVEE_PANEL",StringComparison.OrdinalIgnoreCase)>=0)
          throw new InvalidOperationException("脚本使用了调节面板，但缺少参数声明。请先补全脚本。");
      }
      // Capture one immutable catalog entry before background compilation.
      skin=SkinUI.Current;
    }

    internal string FileName(ExportFormat format){
      string name=string.Concat(Title.Select(c=>Path.GetInvalidFileNameChars().Contains(c)?'_':c)).Trim().TrimEnd('.',' ');
      if(name.Length==0)name="独立任务";
      if(Regex.IsMatch(name,@"^(?:con|aux|prn|nul|com[0-9]|lpt[0-9])(?:\.|$)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))name="_"+name;
      if(Extension(format)==".zip")return name+" - macOS.zip";
      if(Scene!=null&&format==ExportFormat.Panel)return name+" - Windows.exe";
      return name+(format==ExportFormat.Script?".ps1":format==ExportFormat.Panel?" - 调节版.exe":".exe");
    }
    internal static string Extension(ExportFormat format){
      switch(format){
        case ExportFormat.Script:return ".ps1";
        case ExportFormat.Application:
        case ExportFormat.Panel:return ".exe";
        case ExportFormat.MacEye:
        case ExportFormat.MacScene:
        case ExportFormat.MacScript:return ".zip";
        default:throw new ArgumentOutOfRangeException(nameof(format));
      }
    }
    internal const string Warning="文件内含可读取的脚本。请核对密钥、私人信息和本机路径，外部文件和模块不会打包。";
    internal string Description(ExportFormat format){
      if(Scene!=null)return (format==ExportFormat.MacScene?"Mac 应用 · Apple 芯片和 Intel":"Windows 独立 EXE")+
        "   ·   "+(Scene.JavaScript!=null?"自由编程":Scene.Layers.Length+" 个图层")+"   ·   "+Controls+" 项调节   ·   "+(Live?"当前设置":"默认设置");
      string requirement=Shell=="PowerShell 7"?"目标电脑须另装 PowerShell 7。":
        format==ExportFormat.Script?"请用 Windows PowerShell 运行。":"适用于 Windows 10 / 11，无需安装 EEVEE。";
      string detail=Controls==0?"":(Live?"保留当前 ":"使用默认 ")+Controls+" 项参数。";
      if(format==ExportFormat.Panel)
        detail=Controls==0?"脚本未声明可调参数，仅提供运行和停止等通用操作。":detail+"运行中可实时调节。";
      else if(Controls>0)detail+="不显示调节控件。";
      if(format!=ExportFormat.Script)detail+="启动后先核对脚本，再点运行。工作目录为 EXE 所在文件夹。";
      if(format==ExportFormat.Script||Saved)detail+="运行 .ps1 需目标电脑的 PowerShell 策略允许。";
      return requirement+detail;
    }

    // Validation is entirely local. It does not round-trip through repair,
    // request another model, launch the command or read an old script path.
    internal void Validate(CancellationToken ct){
      ct.ThrowIfCancellationRequested();
      if(Scene!=null){SceneProgram.Parse(Code);return;}
      string problem=TerminalValidation.Check(Shell,Code,ct,out var scope);
      if(problem!=null)throw new InvalidOperationException(problem);
      if(scope==null&&Shell!="CMD")throw new InvalidOperationException("无法核对脚本，请先在指令中心检查。");
      utf8.GetByteCount(Code);
    }
    static byte[] TextFile(string content){
      return new UTF8Encoding(true).GetPreamble().Concat(utf8.GetBytes(content)).ToArray();
    }

    internal string PowerShell(){
      if(Scene!=null)throw new InvalidOperationException("跨平台场景需要 EEVEE 绘图引擎，请导出独立应用。");
      if(Shell=="CMD"){
        // Pass a single literal to cmd, not a second round of PowerShell parsing.
        return "$command = '"+Code.Replace("'","''")+"'\r\n"+
          "$info = [Diagnostics.ProcessStartInfo]::new([IO.Path]::Combine([Environment]::SystemDirectory, 'cmd.exe'))\r\n"+
          "$info.UseShellExecute = $false\r\n$info.WorkingDirectory = $PWD.ProviderPath\r\n"+
          "$info.Arguments = '/D /S /C \"' + $command + '\"'\r\n"+
          "$child = [Diagnostics.Process]::Start($info)\r\ntry { $child.WaitForExit(); exit $child.ExitCode } finally { $child.Dispose() }\r\n";
      }
      var version=Shell=="PowerShell 7"?"#requires -Version 7.0\r\n":"";
      if(values==null)return version+Code;
      // Leave directives, using statements and script parameters in their
      // original positions. The script remains plain text in the .ps1.
      var ast=Parser.ParseInput(Code,out _,out var errors);
      if(errors.Length!=0||ast.EndBlock==null||!ast.EndBlock.Unnamed||ast.BeginBlock!=null||
         ast.ProcessBlock!=null||ast.DynamicParamBlock!=null||ast.EndBlock.Statements.Count==0)
        throw new InvalidOperationException("带面板的脚本需要普通 PowerShell 正文，无法安全插入参数。可改用 EXE。");
      int start=ast.EndBlock.Statements[0].Extent.StartOffset;
      var result=new StringBuilder(version).Append(Code,0,start).Append("\r\n");
      result.AppendLine("# 独立运行使用以下面板参数，脚本退出时释放共享内存。");
      result.Append("$eeTaskValues = [double[]]@(")
        .Append(string.Join(", ",values.Select(v=>v.ToString("R",CultureInfo.InvariantCulture)))).AppendLine(")");
      result.AppendLine(@"$eeTaskPrevious = $env:EEVEE_PANEL
$eeTaskName = 'Local\Task.Panel.' + [Guid]::NewGuid().ToString('N')
$eeTaskMap = $null
$eeTaskWriter = $null
try {
  $eeTaskMap = [IO.MemoryMappedFiles.MemoryMappedFile]::CreateNew($eeTaskName, [long](8 * $eeTaskValues.Length))
  $eeTaskWriter = $eeTaskMap.CreateViewAccessor()
  for ($eeTaskIndex=0; $eeTaskIndex -lt $eeTaskValues.Length; $eeTaskIndex++) {
    $eeTaskWriter.Write([long](8 * $eeTaskIndex), [double]$eeTaskValues[$eeTaskIndex])
  }
  $env:EEVEE_PANEL = $eeTaskName");
      result.Append(Code.Substring(start)).Append("\r\n").AppendLine(@"} finally {
  $env:EEVEE_PANEL = $eeTaskPrevious
  if ($eeTaskWriter) { $eeTaskWriter.Dispose() }
  if ($eeTaskMap) { $eeTaskMap.Dispose() }
}");
      var text=result.ToString();
      Parser.ParseInput(text,out _,out errors);
      if(errors.Length>0)throw new InvalidOperationException("无法在保留原脚本语法的同时添加调节值，请改用 EXE。");
      return text;
    }

    static readonly Lazy<MetadataReference[]> framework=new Lazy<MetadataReference[]>(()=>new[]{
      typeof(object),typeof(Uri),typeof(Enumerable),typeof(System.Drawing.Graphics),typeof(System.Windows.Forms.Form),
      typeof(System.Windows.DependencyObject),typeof(Visual),typeof(System.Windows.Window),typeof(System.Xaml.XamlReader),typeof(System.Xml.XmlReader)
    }.Select(t=>MetadataReference.CreateFromFile(t.Assembly.Location)).ToArray());
    static readonly Lazy<SyntaxTree[]> sources=new Lazy<SyntaxTree[]>(()=>new[]{
      "TerminalLine","TerminalJob","TerminalJobOutput","ScriptPanel","SceneProgram","SceneRenderer","FreeRenderer","EeveeArt","Evolutions","SkinCatalog","PortableTask","Player"
    }.Select(name=>{
      using(var stream=typeof(TaskExport).Assembly.GetManifestResourceStream("Export."+name+".cs"))
      using(var reader=new StreamReader(stream,utf8,true))
        return CSharpSyntaxTree.ParseText(reader.ReadToEnd(),path:name+".cs");
    }).ToArray());
    byte[] Metadata(bool withPanel){
      using(var stream=new MemoryStream())
      using(var writer=new BinaryWriter(stream,utf8,true)){
        writer.Write(2);writer.Write(Title);writer.Write(Shell);
        writer.Write(withPanel);writer.Write(Saved);
        writer.Write(skin.Id);writer.Write(skin.Dark);
        writer.Write((byte)Controls);
        if(values!=null)foreach(double v in values)writer.Write(v);
        writer.Flush();
        return stream.ToArray();
      }
    }
    // Only the selected portrait becomes a native shell icon. Render from the
    // same vectors as the window, without shipping nine separate ICO files.
    byte[] RenderIcon(CancellationToken ct){
      int[] sizes={16,20,24,32,40,48,64,96,128,256};
      var portrait=skin.Id==0?EeveeArt.Face:skin.Buddy;
      var small=skin.Id==0?EeveeArt.Make("Badge"):portrait;
      var frames=new byte[sizes.Length][];
      using(var buffer=new MemoryStream())
      using(var writer=new BinaryWriter(buffer)){
        writer.Write((ushort)0);writer.Write((ushort)1);writer.Write((ushort)sizes.Length);
        int offset=6+16*sizes.Length;
        for(int i=0;i<sizes.Length;i++){
          ct.ThrowIfCancellationRequested();
          int size=sizes[i];
          var visual=new DrawingVisual();
          using(var dc=visual.RenderOpen())
            dc.DrawImage(size<=32?small:portrait,new System.Windows.Rect(0,0,size,size));
          var image=new RenderTargetBitmap(size,size,96,96,PixelFormats.Pbgra32);
          image.Render(visual);
          var png=new PngBitmapEncoder();
          png.Frames.Add(BitmapFrame.Create(image));
          using(var frame=new MemoryStream()){
            png.Save(frame);
            frames[i]=frame.ToArray();
          }
          byte dimension=size==256?(byte)0:(byte)size;
          writer.Write(dimension);writer.Write(dimension);writer.Write((ushort)0);
          writer.Write((ushort)1);writer.Write((ushort)32);writer.Write(frames[i].Length);writer.Write(offset);
          offset+=frames[i].Length;
        }
        foreach(var frame in frames)writer.Write(frame);
        return buffer.ToArray();
      }
    }
    byte[] NativeIcon(CancellationToken ct){
      if(Thread.CurrentThread.GetApartmentState()==ApartmentState.STA)return RenderIcon(ct);
      var ready=new TaskCompletionSource<byte[]>();
      var worker=new Thread(()=>{
        try{ready.SetResult(RenderIcon(ct));}
        catch(Exception ex){ready.SetException(ex);}
        finally{System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();}
      }){IsBackground=true,Name="Task icon"};
      worker.SetApartmentState(ApartmentState.STA);
      worker.Start();
      return ready.Task.GetAwaiter().GetResult();
    }
    internal byte[] Build(ExportFormat format,CancellationToken ct){
      ct.ThrowIfCancellationRequested();
      if(format==ExportFormat.MacScene)return MacTaskPackage.Scene(this,ct);
      if(format==ExportFormat.MacEye)return MacTaskPackage.Eye(this,ct);
      if(format==ExportFormat.MacScript)throw new InvalidOperationException("请先转换并核对 Mac 脚本。");
      Validate(ct);
      if(format==ExportFormat.Script)return TextFile(PowerShell());
      if(format!=ExportFormat.Panel&&format!=ExportFormat.Application)throw new ArgumentOutOfRangeException(nameof(format));
      // Emit a regular managed Windows application. Only fixed, reviewed
      // sources enter the compilation. No model-generated C# is executed here.
      var compilation=CSharpCompilation.Create("StandaloneTask",sources.Value,framework.Value,
        new CSharpCompilationOptions(OutputKind.WindowsApplication,optimizationLevel:OptimizationLevel.Release,
          deterministic:true,concurrentBuild:false));
      var resources=new System.Collections.Generic.List<ResourceDescription>{
        new ResourceDescription("Player.xaml",()=>typeof(TaskExport).Assembly.GetManifestResourceStream("Player.xaml"),true),
        new ResourceDescription("Task.info",()=>new MemoryStream(Metadata(Scene!=null||format==ExportFormat.Panel)),true),
        new ResourceDescription(Scene!=null?"Task.scene":Shell=="CMD"?"Task.cmd":"Task.ps1",()=>new MemoryStream(TextFile(Code)),true)
      };
      if(Scene?.JavaScript!=null)
        foreach(var resource in new[]{"Export.Free.dll","QuickJS-LICENSE.txt"})
          resources.Add(new ResourceDescription(resource,()=>typeof(TaskExport).Assembly.GetManifestResourceStream(resource),true));
      using(var output=new MemoryStream())
      using(var icon=new MemoryStream(NativeIcon(ct),false))
      using(var win32=compilation.CreateDefaultWin32Resources(true,false,null,icon)){
        var emit=compilation.Emit(output,win32Resources:win32,manifestResources:resources,cancellationToken:ct);
        if(!emit.Success)throw new InvalidOperationException("生成独立程序失败。"+emit.Diagnostics.First(d=>d.Severity==DiagnosticSeverity.Error));
        return output.ToArray();
      }
    }
    internal static void Save(string path,ExportFormat format,byte[] content,bool replace,CancellationToken ct){
      string target=Path.GetFullPath(path);
      if(!string.Equals(Path.GetExtension(target),Extension(format),StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException("文件扩展名与所选格式不符。");
      string temp=Path.Combine(Path.GetDirectoryName(target),".task-"+Guid.NewGuid().ToString("N")+".tmp");
      bool created=false;
      try{
        ct.ThrowIfCancellationRequested();
        using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
          created=true;
          file.Write(content,0,content.Length);
        }
        ct.ThrowIfCancellationRequested();
        if(replace&&File.Exists(target))File.Replace(temp,target,null);
        else File.Move(temp,target);
        created=false;
      }finally{
        if(created)try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}
      }
    }
  }
}
