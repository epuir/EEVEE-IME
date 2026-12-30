#if CHECK
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using UI=System.Windows.Automation;

namespace EeveeIme {
  internal static partial class Checks {
    // Only exercise newly built synthetic tasks. No input is sent to the
    // foreground desktop and no installed instance is selected by name.
    sealed class ExportPlayerProbe:IDisposable {
      [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr h,out Bounds bounds);
      [DllImport("user32.dll")]static extern bool PrintWindow(IntPtr h,IntPtr dc,uint flags);
      [StructLayout(LayoutKind.Sequential)]struct Bounds {internal int Left,Top,Right,Bottom;}
      readonly Process child;
      readonly string title;
      IntPtr window;

      internal ExportPlayerProbe(string exe,string name,bool localFile=false){
        title=name;
        var start=new ProcessStartInfo(exe){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(exe)};
        start.EnvironmentVariables.Remove("EEVEE_PANEL");
        // Only the synthetic saved-file fixture needs -File. Apply the same
        // local test policy as build.ps1, only to this child and its shell.
        if(localFile)start.EnvironmentVariables["PSExecutionPolicyPreference"]="RemoteSigned";
        child=Process.Start(start);
      }
      bool Owns(IntPtr handle)=>handle!=IntPtr.Zero&&!child.HasExited&&
        Native.GetWindowThreadProcessId(handle,out uint pid)!=0&&pid==child.Id;
      // WPF controls share the window handle. Query fresh automation peers
      // after each view or skin change, never the desktop automation root.
      UI.AutomationElement Find(string key,bool byName=false){
        if(!Owns(window))return null;
        var root=UI.AutomationElement.FromHandle(window);
        if(root==null||root.Current.ProcessId!=child.Id)return null;
        var property=byName?UI.AutomationElement.NameProperty:UI.AutomationElement.AutomationIdProperty;
        var element=root.FindFirst(UI.TreeScope.Descendants,new UI.PropertyCondition(property,key));
        return element!=null&&element.Current.ProcessId==child.Id?element:null;
      }
      internal bool Visible(string id){
        var element=Find(id);
        return element!=null&&!element.Current.IsOffscreen;
      }
      internal bool LabelExists(string name)=>Find(name,true)!=null;
      internal string Text(string id){
        var node=Find(id);
        if(node==null)return "";
        if(node.TryGetCurrentPattern(UI.ValuePattern.Pattern,out var value))return ((UI.ValuePattern)value).Current.Value;
        if(node.TryGetCurrentPattern(UI.TextPattern.Pattern,out var text))return ((UI.TextPattern)text).DocumentRange.GetText(-1);
        return node.Current.Name;
      }
      internal string ItemStatus(string id)=>Find(id)?.Current.ItemStatus??"";
      internal bool Checked(string id)=>Find(id)?.GetCurrentPattern(UI.TogglePattern.Pattern) is UI.TogglePattern toggle&&
        toggle.Current.ToggleState==UI.ToggleState.On;
      internal async Task Until(Func<bool> ready,string message){
        var elapsed=Stopwatch.StartNew();
        while(!child.HasExited&&elapsed.ElapsedMilliseconds<15000){
          try{
            if(await Task.Run(ready)){Assert(true,"Export player: "+message);return;}
          }catch(UI.ElementNotAvailableException){} // WPF may still be recreating peers.
          await Task.Delay(100);
        }
        throw new Exception("Export player: "+message+"; "+(child.HasExited?"exited "+child.ExitCode:
          await Task.Run(()=>child.MainWindowTitle+" / "+Text("Status")+" / "+Text("Output"))));
      }
      internal async Task Open(){
        await Until(()=>{
          child.Refresh();
          window=child.MainWindowHandle;
          return Owns(window)&&child.MainWindowTitle.Contains(title)&&Visible("Script")&&Visible("Run");
        },"review window opens in isolated directory for "+title);
        await Task.Run(()=>{
          var github=Find("GitHub");
          Assert(github!=null&&!github.Current.IsOffscreen&&github.Current.Name=="GitHub 项目主页"&&
            github.Current.HelpText=="https://github.com/epuir/EEVEE-IME",
            "Export player: project link has the correct destination without opening a browser");
        });
      }
      internal async Task Click(string id){
        await Task.Run(()=>{
          var element=Find(id);
          if(element==null||!element.Current.IsEnabled||element.Current.IsOffscreen||!Owns(window))
            throw new Exception("Export control unavailable: "+id);
          if(element.TryGetCurrentPattern(UI.TogglePattern.Pattern,out var toggle))((UI.TogglePattern)toggle).Toggle();
          else ((UI.InvokePattern)element.GetCurrentPattern(UI.InvokePattern.Pattern)).Invoke();
        });
      }
      internal async Task Snapshot(string path){
        await Task.Delay(230); // UIA Invoke returns before the new frame is composed.
        if(!Owns(window)||!GetWindowRect(window,out var b))return;
        using(var image=new Bitmap(b.Right-b.Left,b.Bottom-b.Top)){
          using(var graphics=Graphics.FromImage(image)){
            var dc=graphics.GetHdc();
            try{if(!PrintWindow(window,dc,2))return;}
            finally{graphics.ReleaseHdc(dc);}
          }
          image.Save(path,System.Drawing.Imaging.ImageFormat.Png);
        }
      }
      internal async Task Close(){
        Assert(Owns(window)&&child.CloseMainWindow()&&await Task.Run(()=>child.WaitForExit(5000))&&child.ExitCode==0,
          "Export player: window closes cleanly for "+title);
      }
      public void Dispose(){
        using(child){
          if(!child.HasExited){
            if(Owns(window))child.CloseMainWindow();
            if(!child.WaitForExit(2000)){child.Kill();child.WaitForExit(3000);}
          }
        }
      }
    }

    static async Task CheckExportPlayers(string directory){
      async Task<ExportPlayerProbe> Open(string title,string code,ExportFormat format,double[] values=null,bool saved=false){
        var task=new TaskExport(saved?
          EffectRecord.Program("Windows PowerShell","powershell.exe -NoProfile -File \"C:\\TerminalScripts\\EEVEE-removed.ps1\"",title,code):
          EffectRecord.Program("Windows PowerShell",code,title),values);
        var path=Directory.CreateDirectory(Path.Combine(directory,title)).FullName;
        var exe=Path.Combine(path,task.FileName(format));
        var bytes=await Task.Run(()=>task.Build(format,CancellationToken.None));
        TaskExport.Save(exe,format,bytes,false,CancellationToken.None);
        Assert(Directory.GetFileSystemEntries(path).Length==1,"Export player: single EXE has no sidecar files");
        return new ExportPlayerProbe(exe,title,saved);
      }
      const string ordinary="导出测试 普通版",panel="导出测试 调节版";
      const string basic="[IO.File]::WriteAllText((Join-Path $PWD.Path 'result.txt'),'ok');Write-Output '任务完成 123'";
      using(var app=await Open(ordinary,basic,ExportFormat.Application)){
        var result=Path.Combine(directory,ordinary,"result.txt");
        await app.Open();
        await app.Snapshot(Path.Combine(directory,"export-home.png"));
        Assert(!File.Exists(result)&&await Task.Run(()=>app.Text("Script")==basic),
          "Export player: launch only shows the complete source");
        await app.Click("Run");
        await app.Until(()=>File.Exists(result)&&app.Text("Status").Contains("退出码 0")&&app.Text("Output").Contains("任务完成 123"),
          "reviewed task writes to its own directory and reports output and exit code");
        await app.Snapshot(Path.Combine(directory,"export-application.png"));
        await app.Close();
      }
      // Read the same shared doubles the generated scripts consume. The file
      // lock and heartbeat independently verify that the child really exits.
      const string code="<#EeveePanel:toggle|开启护眼|1;range|降低亮度|0|65|1|12;color|护眼色|#FFB568;choice|模式|0|柔和|清晰#>"+
        "$m=[IO.MemoryMappedFiles.MemoryMappedFile]::OpenExisting($env:EEVEE_PANEL,[IO.MemoryMappedFiles.MemoryMappedFileRights]::Read);"+
        "$v=$m.CreateViewAccessor(0,0,[IO.MemoryMappedFiles.MemoryMappedFileAccess]::Read);"+
        "[IO.File]::WriteAllText((Join-Path $PWD.Path 'run.txt'),[Guid]::NewGuid().ToString());"+
        "$f=[IO.StreamWriter]::new((Join-Path $PWD.Path 'samples.txt'),$true);$f.AutoFlush=$true;"+
        "try{for($i=0;$i -lt 500;$i++){$f.WriteLine(('{0},{1}' -f $v.ReadDouble(0),$v.ReadDouble(8)));"+
        "Start-Sleep -Milliseconds 100}}finally{$f.Dispose();$v.Dispose();$m.Dispose()}";
      var data=Path.Combine(directory,panel,"samples.txt");
      string Last(){
        try{
          using(var stream=File.Open(data,FileMode.Open,FileAccess.Read,FileShare.ReadWrite))
          using(var reader=new StreamReader(stream))return reader.ReadToEnd().TrimEnd().Split('\n').Last().Trim();
        }catch(IOException){return "";}
      }
      bool Released(){
        try{using(File.Open(data,FileMode.Open,FileAccess.Read,FileShare.None))return true;}
        catch(IOException){return false;}
      }
      using(var app=await Open(panel,code,ExportFormat.Panel,new double[]{0,24,0xffb568,0})){
        await app.Open();
        Assert(!File.Exists(data),"Export player: no panel script execution before approval");
        await app.Click("Run");
        await app.Until(()=>Last()=="0,24"&&app.Visible("Parameter0")&&!app.Checked("Parameter0"),
          "panel reads exported live values");
        await app.Click("Parameter0");
        await app.Until(()=>Last()=="1,24","toggle propagates through the standalone shared map");
        await app.Snapshot(Path.Combine(directory,"export-panel.png"));
        var active=SkinUI.Current;
        string initial=active.Dark?"夜间":"日间",switched=active.Dark?"日间":"夜间";
        string runFile=Path.Combine(directory,panel,"run.txt"),runId=File.ReadAllText(runFile);
        long before=new FileInfo(data).Length;
        await app.Click("ThemeMenu");
        await app.Until(()=>app.ItemStatus("ThemeMenu")==active.Name&&app.ItemStatus("Night")==initial&&
          Enumerable.Range(0,9).All(i=>app.Visible("Theme"+i)),
          "the theme picker preserves the exported skin and offers all nine choices");
        await app.Snapshot(Path.Combine(directory,"export-themes.png"));
        for(int id=0;id<SkinCatalog.Count;id++){
          await app.Click("Theme"+id);
          await app.Until(()=>app.ItemStatus("ThemeMenu")==SkinCatalog.Get(id).Name&&app.Checked("Parameter0")&&Last()=="1,24",
            "live theme retains controls for "+SkinCatalog.Get(id).Name);
          if(id==0)await app.Snapshot(Path.Combine(directory,"export-eevee.png"));
        }
        int next=active.Id==5?1:5;
        await app.Click("Theme"+next);
        await app.Until(()=>app.ItemStatus("ThemeMenu")==SkinCatalog.Get(next).Name,
          "theme change is reflected by the live window");
        await app.Snapshot(Path.Combine(directory,"export-theme-selected.png"));
        await app.Click("Night");
        await app.Until(()=>app.ItemStatus("Night")==switched&&app.ItemStatus("ThemeMenu")==SkinCatalog.Get(next).Name,
          "switching day and night keeps the selected theme");
        await app.Snapshot(Path.Combine(directory,"export-theme-switched.png"));
        await app.Click("ThemeMenu");
        await app.Until(()=>!app.Visible("Theme0")&&app.Visible("Parameter0")&&app.Checked("Parameter0")&&
          app.Visible("Stop")&&!Released()&&new FileInfo(data).Length>before&&Last()=="1,24",
          "the running child and its live control values survive both changes");
        Assert(File.ReadAllText(runFile)==runId,"Export player: switching themes does not relaunch the task");
        await app.Snapshot(Path.Combine(directory,"export-panel-switched.png"));
        await app.Click("Reset");
        await app.Until(()=>Last()=="1,12","restore defaults updates the running child");
        await app.Click("Stop");
        await app.Until(()=>app.Text("Status").Contains("已停止")&&Released(),"stop releases the live script");
        await app.Click("Run");
        await app.Until(()=>Last()=="0,24"&&!Released(),"restart creates a fresh map with exported values");
        Assert(File.ReadAllText(runFile)!=runId,"Export player: explicit restart launches a new task");
        await app.Close();
        for(int i=0;i<40&&!Released();i++)await Task.Delay(100);
        var length=new FileInfo(data).Length;
        await Task.Delay(400);
        Assert(Released()&&new FileInfo(data).Length==length,"Export player: closing the panel stops writes and releases the file");
      }
      const string multi="六屏调节测试";
      string header="<#EeveePanel:toggle|开启护眼|1;range|降低亮度|0|65|1|12;range|暖色强度|0|60|1|18;color|护眼色|#FFB568;"+
        string.Join(";",Enumerable.Range(1,6).Select(n=>"toggle|屏幕"+n+"|1"))+";"+
        string.Join(";",Enumerable.Range(1,6).Select(n=>"range|屏"+n+"强度|0|150|1|100"))+"#>";
      var multiCode=header+"Add-Type -ReferencedAssemblies System.Core -TypeDefinition 'using System;using System.IO.MemoryMappedFiles;"+
        "public static class CheckSix{public static double Last(){using(var m=MemoryMappedFile.OpenExisting(Environment.GetEnvironmentVariable(\"EEVEE_PANEL\"),MemoryMappedFileRights.Read))"+
        "using(var v=m.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read)){return v.ReadDouble(15*8);}}}';"+
        "[IO.File]::WriteAllText((Join-Path $PWD.Path 'last.txt'),[CheckSix]::Last().ToString());Start-Sleep -Seconds 20";
      using(var app=await Open(multi,multiCode,ExportFormat.Panel,new double[]{1,12,18,0xffb568,1,1,1,1,1,1,100,100,100,100,100,137})){
        string path=Path.Combine(directory,multi,"last.txt");
        await app.Open();
        await app.Click("Run");
        await app.Until(()=>File.Exists(path)&&File.ReadAllText(path)=="137"&&app.LabelExists("屏6强度"),
          "16 controls match the six-monitor layout and embedded C# reads the last exported slot");
        await app.Snapshot(Path.Combine(directory,"export-six.png"));
        await app.Close();
      }
      const string savedTitle="保存脚本测试";
      using(var app=await Open(savedTitle,"param()\r\n#"+new string('x',38000)+
        "\r\n[IO.File]::WriteAllText((Join-Path $PWD.Path 'path.txt'),$PSCommandPath)",ExportFormat.Application,saved:true)){
        var file=Path.Combine(directory,savedTitle,"path.txt");
        await app.Open();
        await app.Click("Run");
        await app.Until(()=>File.Exists(file)&&app.Text("Status").Contains("退出码 0"),"saved multiline EXE completes via -File with a long script");
        string snapshot=File.ReadAllText(file);
        Assert(snapshot.EndsWith(".ps1")&&!File.Exists(snapshot),"Export player: saved temporary file is removed on completion");
        await app.Close();
      }
    }
  }
}
#endif
