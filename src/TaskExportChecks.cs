#if CHECK
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace EeveeIme {
  internal static partial class Checks {
    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern uint PrivateExtractIconsW(string file,int index,int width,int height,out IntPtr icon,out uint id,uint count,uint flags);
    [DllImport("user32.dll")]static extern bool DestroyIcon(IntPtr icon);
    // Ask the Windows shell to resolve icon zero from the emitted PE, not
    // from the running application, its XAML window or the intermediate ICO.
    static void CheckTaskIcon(string file,SkinCatalog skin){
      var sizes=new[]{16,20,24,32,40,48,64,96,128,256};
      foreach(int n in sizes){
        if(PrivateExtractIconsW(file,0,n,n,out var handle,out _,1,0)!=1||handle==IntPtr.Zero)
          throw new Exception("Missing exported icon at "+n+" px");
        try{
          using(var icon=System.Drawing.Icon.FromHandle(handle))
          using(var image=icon.ToBitmap()){
            var art=skin.Id==0?(n<=32?EeveeArt.Make("Badge"):EeveeArt.Face):skin.Buddy;
            var visual=new DrawingVisual();
            using(var draw=visual.RenderOpen())draw.DrawImage(art,new Rect(0,0,n,n));
            var bitmap=new RenderTargetBitmap(n,n,96,96,PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var pixels=new byte[4*n*n];
            bitmap.CopyPixels(pixels,4*n,0);
            int solid=0,same=0;
            for(int i=0;i<n*n;i++){
              if(pixels[4*i+3]!=255)continue;
              solid++;
              var color=image.GetPixel(i%n,i/n);
              if(color.A>250&&Math.Abs(color.B-pixels[4*i])<=2&&Math.Abs(color.G-pixels[4*i+1])<=2&&
                Math.Abs(color.R-pixels[4*i+2])<=2)same++;
            }
            Assert(image.Width==n&&image.Height==n&&solid>n*n/12&&same>=solid*.95,
              "Export: native EXE icon matches "+skin.Name+" at "+n+" px");
            if(n==256)image.Save(Path.Combine(where,"export-icon-"+skin.Id+".png"),System.Drawing.Imaging.ImageFormat.Png);
          }
        }finally{DestroyIcon(handle);}
      }
    }
    static async Task CheckTaskExport(){
      var none=CancellationToken.None;
      const string shell="Windows PowerShell";
      const string title="护眼调节";
      var dir=Directory.CreateDirectory(Path.Combine(where,"portable")).FullName;
      const string read="<#EeveePanel:toggle|启用|1;range|亮度|0|65|0.5|12;color|护眼色|#FFB568;choice|屏幕|0|全部|主屏#>"+
        "$m=[IO.MemoryMappedFiles.MemoryMappedFile]::OpenExisting($env:EEVEE_PANEL,[IO.MemoryMappedFiles.MemoryMappedFileRights]::Read);"+
        "$v=$m.CreateViewAccessor(0,0,[IO.MemoryMappedFiles.MemoryMappedFileAccess]::Read);"+
        "try{[IO.File]::WriteAllText((Join-Path $PWD.Path 'actual.txt'),"+
        "(($v.ReadDouble(0),$v.ReadDouble(8),$v.ReadDouble(16),$v.ReadDouble(24)) -join '|'))}finally{$v.Dispose();$m.Dispose()}";
      var state=new double[]{0,35.5,0x123456,1};
      var row=EffectRecord.Program(shell,read,title);
      row.DirectoryPath=@"C:\store-not-for-export";
      var task=new TaskExport(row,state);
      state[0]=1;row.Command="throw 'stale'";
      Assert(task.Live&&task.Controls==4&&task.Code==read,"Export: immutable snapshot of the task and live settings");
      void Reject(Action action,string label){
        bool rejected=false;
        try{action();}catch(Exception ex)when(ex is InvalidOperationException||ex is ArgumentException||ex is IOException||ex is OperationCanceledException){rejected=true;}
        Assert(rejected,"Export: rejects "+label);
      }
      Reject(()=>new TaskExport(new EffectRecord{Kind="rain"}),"non-script tasks");
      Reject(()=>new TaskExport(EffectRecord.Program(shell,"& 'C:\\Program Files\\EEVEE-IME\\EEVEE-IME.exe' --task "+new string('f',32)+" run","launcher")),"internal task launcher");
      Reject(()=>new TaskExport(EffectRecord.Program(shell,read,title),new[]{1d}),"partial panel values");
      Reject(()=>new TaskExport(EffectRecord.Program(shell,read,title),new[]{0d,999d,5d,1d}),"out of range values");
      Reject(()=>new TaskExport(EffectRecord.Program(shell,"$v=(",title)).Build(ExportFormat.Script,none),"syntax error before writing");
      Reject(()=>task.Build(ExportFormat.Application,new CancellationToken(true)),"cancelled compilation");
      async Task RunPs(string file){
        var start=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe"),
          "-NoProfile -NonInteractive -ExecutionPolicy RemoteSigned -File \""+file+"\""){WorkingDirectory=dir,UseShellExecute=false,
            CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true};
        start.EnvironmentVariables.Remove("EEVEE_PANEL");
        using(var child=Process.Start(start)){
          var stderr=child.StandardError.ReadToEndAsync();
          var stdout=child.StandardOutput.ReadToEndAsync();
          if(!await Task.Run(()=>child.WaitForExit(15000))){child.Kill();throw new Exception("Export: PS1 timeout");}
          if(child.ExitCode!=0)throw new Exception("PS1 exit="+child.ExitCode+" "+await stderr+" "+await stdout);
        }
      }
      var bytes=await Task.Run(()=>task.Build(ExportFormat.Script,none));
      string path=Path.Combine(dir,task.FileName(ExportFormat.Script));
      TaskExport.Save(path,ExportFormat.Script,bytes,false,none);
      Assert(bytes.Take(3).SequenceEqual(new byte[]{239,187,191})&&!File.ReadAllText(path).Contains("store-not-for-export")&&
        !File.Exists(Path.Combine(dir,"actual.txt")),"Export: PS1 has a BOM, no working directory, no execution on save");
      Reject(()=>TaskExport.Save(path,ExportFormat.Script,new byte[]{0},false,none),"unconfirmed replacement");
      Reject(()=>TaskExport.Save(path,ExportFormat.Application,bytes,true,none),"incorrect extension");
      Reject(()=>TaskExport.Save(path,ExportFormat.Script,bytes,true,new CancellationToken(true)),"cancelled replacement");
      Assert(File.ReadAllBytes(path).SequenceEqual(bytes)&&Directory.GetFiles(dir,"*.tmp").Length==0,"Export: failed save keeps prior file and removes staging data");
      await RunPs(path);
      Assert(File.ReadAllText(Path.Combine(dir,"actual.txt"))=="0|35.5|1193046|1","Export: standalone PS1 keeps toggle, fractional slider, RGB and choice");
      var original=EffectRecord.Program(shell,read,title);
      var defaults=new TaskExport(original);
      TaskExport.Save(path,ExportFormat.Script,defaults.Build(ExportFormat.Script,none),true,none);
      await RunPs(path);
      Assert(File.ReadAllText(Path.Combine(dir,"actual.txt"))=="1|12|"+0xffb568+"|0","Export: standalone PS1 defaults and explicit overwrite");
      var cmd=new TaskExport(EffectRecord.Program("CMD","echo O'Connor>cmd.txt","CMD"));
      var cmdFile=Path.Combine(dir,cmd.FileName(ExportFormat.Script));
      TaskExport.Save(cmdFile,ExportFormat.Script,cmd.Build(ExportFormat.Script,none),false,none);
      await RunPs(cmdFile);
      Assert(File.ReadAllText(Path.Combine(dir,"cmd.txt")).Trim()=="O'Connor","Export: CMD wrapper preserves quotes and redirects via CMD");
      string body="$name = '中文脚本'\r\n# "+new string('t',34000)+"\r\n[IO.File]::WriteAllText((Join-Path $PWD.Path 'saved.txt'), $name)";
      var savedRecord=EffectRecord.Program(shell,"powershell.exe -NoProfile -File \"C:\\TerminalScripts\\EEVEE-absent.ps1\"","脚本快照",body);
      var saved=new TaskExport(savedRecord);
      var savedFile=Path.Combine(dir,saved.FileName(ExportFormat.Script));
      TaskExport.Save(savedFile,ExportFormat.Script,saved.Build(ExportFormat.Script,none),false,none);
      Assert(File.ReadAllText(savedFile)==body,"Export: saved multiline script uses exact reviewed body without any machine paths");
      await RunPs(savedFile);
      Assert(File.ReadAllText(Path.Combine(dir,"saved.txt"))=="中文脚本","Export: PS1 over the command line limit executes from an isolated location");
      var ps7=new TaskExport(EffectRecord.Program("PowerShell 7","Write-Output '7'","PS7"));
      Assert(ps7.PowerShell().StartsWith("#requires -Version 7.0")&&ps7.Description(ExportFormat.Panel).Contains("PowerShell 7"),
        "Export: a PowerShell 7 task retains its host requirement");
      var skin=SkinUI.Current;
      try{
        foreach(bool dark in new[]{false,true}){
          SkinUI.Apply(dark?5:0,dark);
          var chosen=SkinUI.Current;
          var example=new TaskExport(original,new double[]{0,35.5,0x123456,1});
          var format=dark?ExportFormat.Panel:ExportFormat.Application;
          var package=dark?example:new TaskExport(savedRecord);
          SkinUI.Apply(dark?0:5,!dark);
          var app=await Task.Run(()=>package.Build(format,none));
          Assert(package.ThemeName==chosen.Name+(dark?" · 夜间":" · 日间"),"Export: theme is frozen before compilation");
          using(var pe=new PEReader(new MemoryStream(app,false))){
            var manifest=pe.GetMetadataReader();
            var allowed=new[]{"mscorlib","System","System.Core","System.Drawing","System.Windows.Forms","System.Xaml","System.Xml",
              "WindowsBase","PresentationCore","PresentationFramework"};
            Assert(manifest.AssemblyReferences.All(h=>allowed.Contains(manifest.GetString(manifest.GetAssemblyReference(h).Name))),
              "Export: only inbox desktop framework references, no app or compiler dependencies");
            var resources=manifest.ManifestResources.Select(h=>manifest.GetString(manifest.GetManifestResource(h).Name));
            Assert(resources.OrderBy(a=>a).SequenceEqual(new[]{"Player.xaml","Task.info","Task.ps1"})&&
              !Encoding.UTF8.GetString(app).Contains("absent.ps1"),"Export: standalone WPF template and reviewed script travel without machine paths");
          }
          var exe=Path.Combine(dir,package.FileName(format));
          TaskExport.Save(exe,format,app,false,none);
          CheckTaskIcon(exe,chosen);
          SkinUI.Apply(chosen.Id,chosen.Dark);
          var w=TaskExportDialog.Create(panel.Window,example);
          w.WindowStartupLocation=WindowStartupLocation.Manual;w.Left=-3500;w.Top=-1500;w.ShowActivated=false;
          try{
            w.Show();await Task.Delay(90);w.UpdateLayout();
            IEnumerable<FrameworkElement> Children(DependencyObject parent){
              if(parent is FrameworkElement element)yield return element;
              for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
                foreach(var item in Children(VisualTreeHelper.GetChild(parent,i)))yield return item;
            }
            var controls=Children(w).ToArray();
            var source=controls.OfType<TextBox>().Single(t=>t.Name=="ExportSource");
            Assert(source.Text==read&&source.IsReadOnly&&source.ActualHeight>60&&w.Background==SkinUI.Paper,"Export UI: reviewable source and current skin dark="+dark);
            foreach(var name in new[]{"SaveScript","SaveApplication","SavePanel"}){
              var b=controls.OfType<Button>().Single(c=>c.Name==name);
              b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));w.UpdateLayout();
              Assert(b.IsVisible&&b.Background==SkinUI.Selected&&source.Text==read,"Export UI: selection "+name+" dark="+dark);
            }
            var image=new RenderTargetBitmap((int)w.ActualWidth,(int)w.ActualHeight,96,96,PixelFormats.Pbgra32);
            image.Render(w);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));
            using(var file=File.Create(Path.Combine(where,dark?"export-night.png":"export-day.png")))png.Save(file);
          }finally{w.Close();}
        }
        await CheckExportPlayers(dir);
      }finally{SkinUI.Apply(skin.Id,skin.Dark);}
    }
  }
}
#endif
