using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows.Forms;
using System.IO.Compression;
using Microsoft.Win32;
using System.ComponentModel;
using System.Collections.Generic;

[assembly:AssemblyTitle("EEVEE输入法安装程序")]
[assembly:AssemblyCompany("EEVEE-IME")]
[assembly:AssemblyVersion("2.2.1.0")]

static class Setup {
    const string name="EEVEE输入法";
    const string tip="0804:{04C7D8E6-9D84-4B79-A9E1-EF0C22149812}{F613CDB3-1950-4D6E-9D03-C77F997263A4}";
    const string uninstall=@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\EEVEE-IME-21";
    static readonly string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"EEVEE-IME");
    static readonly string app=Path.Combine(dir,"EEVEE-IME.exe");
    static readonly string installer=Path.Combine(dir,"EEVEE-Setup.exe");
    static string self=Assembly.GetExecutingAssembly().Location;
    static readonly string data=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"EEVEE-IME");
    static string link=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"EEVEE输入法.lnk");
    [DllImport("input.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern bool InstallLayoutOrTip(string psz,uint flags);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool MoveFileEx(string from,string to,uint flags);
    delegate bool VisitWindow(IntPtr window,IntPtr parameter);
    [DllImport("user32.dll")]static extern bool EnumThreadWindows(uint thread,VisitWindow visit,IntPtr data);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetWindowText(IntPtr window,System.Text.StringBuilder value,int size);
    [DllImport("user32.dll")]static extern bool PostMessage(IntPtr window,uint message,IntPtr w,IntPtr l);
    // Close only a hidden tray instance of this installation on the current desktop.
    static Process PreviousHelper(){
        if(Admin()||!File.Exists(app))return null;
        foreach(var p in Process.GetProcessesByName("EEVEE-IME")){
            try{
                if(p.SessionId==Process.GetCurrentProcess().SessionId&&
                   String.Equals(p.MainModule.FileName,app,StringComparison.OrdinalIgnoreCase)&&
                   new[]{"2.1.0.0","2.2.0.0"}.Contains(p.MainModule.FileVersionInfo.ProductVersion))return p;
            }catch{}
            p.Dispose();
        }
        return null;
    }
    static void Retire(Process previous){
        if(previous==null)return;
        try{
            if(previous.HasExited)return;
            bool sent=false;
            foreach(ProcessThread thread in previous.Threads){
                EnumThreadWindows((uint)thread.Id,(window,param)=>{
                    var text=new System.Text.StringBuilder(120);
                    GetWindowText(window,text,text.Capacity);
                    if(text.ToString()=="EEVEE输入法 · 输入和翻译"&&!IsWindowVisible(window)){
                        sent=PostMessage(window,0x0010,IntPtr.Zero,IntPtr.Zero);return false;
                    }
                    return true;
                },IntPtr.Zero);
                if(sent)break;
            }
            if(sent)previous.WaitForExit(2500);
        }catch{}finally{previous.Dispose();}
    }
    static bool Admin(){
        using(var identity=WindowsIdentity.GetCurrent())return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }
    static void Log(string message){
        try{Directory.CreateDirectory(data);File.AppendAllText(Path.Combine(data,"install.log"),DateTime.Now.ToString("s")+"  "+message+Environment.NewLine);}catch{}
    }
    static ZipArchive Bundle(){
        return new ZipArchive(Assembly.GetExecutingAssembly().GetManifestResourceStream("Files.zip"),ZipArchiveMode.Read);
    }
    static string Target(string file){
        if(string.IsNullOrEmpty(file)||file.Contains(":")||file.Contains("..")||Path.IsPathRooted(file))throw new InvalidDataException();
        var path=Path.GetFullPath(Path.Combine(dir,file));
        if(!path.StartsWith(dir+"\\",StringComparison.OrdinalIgnoreCase))throw new InvalidDataException();
        return path;
    }
    static void CheckPath(string path){
        if((File.Exists(path)||Directory.Exists(path))&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
            throw new IOException("安装路径包含链接，请先检查安装目录。");
    }
    static void Verify(){
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using(var z=Bundle())foreach(var e in z.Entries){
            if(!names.Add(Target(e.FullName)))throw new InvalidDataException();
            using(var s=e.Open())s.CopyTo(Stream.Null);
        }
        if(!names.Contains(app)||!names.Contains(Target("EeveeTip-x64.dll"))||!names.Contains(Target("EeveeTip-x86.dll"))||!names.Contains(Target(@"model\lm_step.ort")))throw new InvalidDataException();
    }
    static void Register(bool x64,bool remove){
        string system=x64?Environment.SystemDirectory:Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"SysWOW64");
        var exe=Path.Combine(system,"regsvr32.exe");
        var dll=Target(x64?"EeveeTip-x64.dll":"EeveeTip-x86.dll");
        if(remove&&!File.Exists(dll))return;
        using(var p=Process.Start(new ProcessStartInfo(exe,"/s "+(remove?"/u ":"")+"\""+dll+"\""){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=system})){
            if(!p.WaitForExit(30000)||p.ExitCode!=0)throw new InvalidOperationException(Path.GetFileName(dll)+(remove?" 注销失败。":" 注册失败。"));
        }
    }
    static void MachineInstall(){
        if(!Admin())throw new UnauthorizedAccessException();
        Verify();CheckPath(dir);Directory.CreateDirectory(dir);
        bool updating=File.Exists(installer);
        if(!updating&&Directory.EnumerateFileSystemEntries(dir).Any())throw new IOException("目标目录已包含其他文件，未覆盖。");
        CheckPath(installer);
        if(updating){
            using(var settings=Registry.LocalMachine.OpenSubKey(uninstall)){
                if(settings==null||!String.Equals(settings.GetValue("InstallLocation") as string,dir,StringComparison.OrdinalIgnoreCase)
                    ||!new[]{"2.1.0","2.2.0","2.2.1"}.Contains(settings.GetValue("DisplayVersion") as string))
                    throw new IOException("未识别现有安装版本，未覆盖文件。");
            }
        }
        var moved=new Dictionary<string,string>();
        var added=new List<string>();
        bool started=false;
        Action<string> stage=path=>{
            if(File.Exists(path)){
                if(!updating)throw new IOException("目标文件已存在。");
                var backup=path+"."+Guid.NewGuid().ToString("N")+".old";
                File.Move(path,backup);moved.Add(path,backup);
            }
            added.Add(path);
        };
        try{
            using(var z=Bundle())foreach(var e in z.Entries){
                var path=Target(e.FullName);var parent=Path.GetDirectoryName(path);CheckPath(parent);CheckPath(path);Directory.CreateDirectory(parent);
                if(File.Exists(path)){
                    using(var a=e.Open())using(var b=File.OpenRead(path))using(var hash=System.Security.Cryptography.SHA256.Create()){
                        if(hash.ComputeHash(a).SequenceEqual(hash.ComputeHash(b)))continue;
                    }
                }
                stage(path);e.ExtractToFile(path);
            }
            if(!String.Equals(installer,self,StringComparison.OrdinalIgnoreCase)){
                stage(installer);File.Copy(self,installer);
            }
            started=true;
            Register(true,false);Register(false,false);
            using(var settings=Registry.LocalMachine.CreateSubKey(uninstall)){
                settings.SetValue("DisplayName",name);
                settings.SetValue("DisplayVersion","2.2.1");
                settings.SetValue("InstallLocation",dir);
                settings.SetValue("DisplayIcon",app+",0");
                settings.SetValue("UninstallString","\""+installer+"\" --remove");
                settings.SetValue("NoModify",1,RegistryValueKind.DWord);
                settings.SetValue("NoRepair",1,RegistryValueKind.DWord);
            }
        }catch{
            if(started&&!updating){try{Register(true,true);}catch{}try{Register(false,true);}catch{}}
            foreach(var path in added.AsEnumerable().Reverse()){
                if(File.Exists(path))File.Delete(path);
                if(moved.ContainsKey(path))File.Move(moved[path],path);
            }
            if(started&&updating){Register(true,false);Register(false,false);}
            throw;
        }
        foreach(var saved in moved.Values){try{DeleteInstalledFile(saved);}catch{Log("Old version retained until cleanup.");}}
    }
    static void DeleteInstalledFile(string path){
        CheckPath(path);
        try{if(File.Exists(path))File.Delete(path);}
        catch(IOException){if(!MoveFileEx(path,null,4))throw;}
        catch(UnauthorizedAccessException){if(!MoveFileEx(path,null,4))throw;}
    }
    static void MachineRemove(){
        if(!Admin())throw new UnauthorizedAccessException();
        CheckPath(dir);CheckPath(installer);
        if(!File.Exists(installer))throw new InvalidOperationException("未找到已安装的 EEVEE输入法。");
        Register(true,true);Register(false,true);
        using(var z=Bundle())foreach(var file in z.Entries){
            string path=Target(file.FullName);CheckPath(Path.GetDirectoryName(path));DeleteInstalledFile(path);
        }
        DeleteInstalledFile(installer);
        foreach(string folder in new[]{"model","runtime","licenses",""}){
            string path=Path.Combine(dir,folder);CheckPath(path);
            if(Directory.Exists(path)&&!Directory.EnumerateFileSystemEntries(path).Any())Directory.Delete(path,false);
        }
        Registry.LocalMachine.DeleteSubKeyTree(uninstall,false);
    }
    static void Shortcut(bool remove){
        try{
            if(remove){if(File.Exists(link))File.Delete(link);return;}
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic s=shell.CreateShortcut(link);s.TargetPath=app;s.WorkingDirectory=dir;s.IconLocation=app+",0";s.Save();
        }catch{Log("Shortcut skipped");}
    }
    [STAThread]static int Main(string[] args){
        bool remove=args.Contains("--remove");
        bool automatic=args.Contains("--install");
        try{
            if(args.Contains("--verify")){Verify();return 0;}
            if(args.Contains("--machine-add")){MachineInstall();return 0;}
            if(args.Contains("--machine-remove")){MachineRemove();return 0;}
            if(!automatic&&!args.Contains("--enable")){
                if(MessageBox.Show(remove?"要取消注册并卸载 EEVEE输入法吗？个人配置和词库会保留。":"将 EEVEE输入法安装到 Program Files 并加入简体中文输入法列表。现有输入法会保留。是否继续？",name,MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return 1223;
            }
            var previous=PreviousHelper();
            if(!args.Contains("--enable")){
                Log(remove?"Requesting removal":"Requesting TSF installation");
                if(remove)InstallLayoutOrTip(tip,1);
                int result=0;
                if(!Admin()){
                    string stage=remove?"--machine-remove":"--machine-add";
                    var info=new ProcessStartInfo(self,stage+(automatic?" --install":"")){UseShellExecute=true,Verb="runas",WorkingDirectory=Environment.SystemDirectory};
                    using(var child=Process.Start(info)){child.WaitForExit();result=child.ExitCode;}
                }else if(remove)MachineRemove();else MachineInstall();
                if(result!=0){if(remove)InstallLayoutOrTip(tip,0);Log("Elevated stage failed "+result);return result;}
            }
            Retire(previous);
            if(remove){
                Shortcut(true);Log("Removed");
                MessageBox.Show("已取消注册。部分被占用的文件会在重启后移除。",name);return 0;
            }
            if(!File.Exists(app))throw new IOException("找不到输入法安装目录。");
            bool active=InstallLayoutOrTip(tip,0);
            Log("Registration complete. User profile enabled="+active);
            Shortcut(false);
            if(!Admin())Process.Start(new ProcessStartInfo(app,"--ime"){UseShellExecute=false,WorkingDirectory=dir,CreateNoWindow=true});
            if(!automatic)MessageBox.Show(active?"安装完成。按 Win + 空格选择 EEVEE输入法。":"组件注册已完成，请在 Windows 简体中文的键盘设置中添加 EEVEE输入法。",name);
            return active?0:3;
        }catch(Win32Exception ex)when(ex.NativeErrorCode==1223){Log("User cancelled");return 1223;}
        catch(Exception ex){
            if(!args.Contains("--verify"))Log("Error: "+ex.GetBaseException().Message);
            if(!automatic&&!args.Contains("--verify"))MessageBox.Show(ex.GetBaseException().Message,name,MessageBoxButtons.OK,MessageBoxIcon.Error);
            return 1;
        }
    }
}
