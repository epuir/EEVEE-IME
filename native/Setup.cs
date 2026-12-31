using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Security.AccessControl;
using System.Threading;
using System.Windows.Forms;
using System.IO.Compression;
using Microsoft.Win32;
using System.ComponentModel;
using System.Collections.Generic;

[assembly:AssemblyTitle("EEVEE输入法安装程序")]
[assembly:AssemblyCompany("EEVEE-IME")]
[assembly:AssemblyProduct("EEVEE-IME")]
[assembly:AssemblyVersion("2.99.39.0")]

static class Setup {
    const string name="EEVEE输入法";
    const string live="EeveeLive.v1";
    static readonly string version=Assembly.GetExecutingAssembly().GetName().Version.ToString(3);
    const string tip="0804:{B55D4C55-1236-433C-B488-8057953375BF}{5DCE4474-CAEC-4188-B391-7F95F6D2995F}";
    const string legacy="0804:{04C7D8E6-9D84-4B79-A9E1-EF0C22149812}{F613CDB3-1950-4D6E-9D03-C77F997263A4}";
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
    [DllImport("input.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern bool SetDefaultLayoutOrTip(string psz,uint flags);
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
                   String.Equals(p.MainModule.FileName,app,StringComparison.OrdinalIgnoreCase)){
                    if(System.Threading.EventWaitHandle.TryOpenExisting(@"Local\EEVEE.TerminalHost."+p.Id,out var marker))
                        marker.Dispose();
                    else return p;
                }
            }catch{}
            p.Dispose();
        }
        return null;
    }
    static void Retire(Process previous){
        if(previous==null)return;
        try{
            if(previous.HasExited)return;
            IntPtr hidden=IntPtr.Zero;
            bool busy=false;
            foreach(ProcessThread thread in previous.Threads){
                EnumThreadWindows((uint)thread.Id,(window,param)=>{
                    var text=new System.Text.StringBuilder(120);
                    GetWindowText(window,text,text.Capacity);
                    // Accept the old window title when upgrading a pre-2.65 background instance.
                    string title=text.ToString();
                    // Older particle surfaces have an empty title. Don't send
                    // WM_CLOSE to their owner, even when its panel is hidden.
                    if(IsWindowVisible(window)&&(title=="EEVEE · 聊天"||title=="EEVEE · 长结果预览"||
                       title=="EEVEE · 拼接原网页"||title.StartsWith("EEVEE · 原网页拼接",StringComparison.Ordinal)||
                       title=="EEVEE · AI 生成网页"||title=="EEVEE · 终端任务中心"||
                       title=="EEVEE · 表格预览"||title=="EEVEE · Blender 脚本预览"||title.Length==0))busy=true;
                    if((title=="EEVEE输入法 · 输入面板"||title=="EEVEE输入法 · 输入和翻译")&&!IsWindowVisible(window))hidden=window;
                    return true;
                },IntPtr.Zero);
                if(busy)return;
            }
            // 2.78/2.79 do not guard their main window against shutdown. An
            // AudioGraph can also be active without any visible surface.
            if(previous.MainModule.FileVersionInfo.FileMinorPart is 78 or 79 &&
               previous.Modules.Cast<ProcessModule>().Any(m=>m.ModuleName.StartsWith("Windows.Media.",StringComparison.OrdinalIgnoreCase)))return;
            if(hidden!=IntPtr.Zero&&!IsWindowVisible(hidden)&&PostMessage(hidden,0x0010,IntPtr.Zero,IntPtr.Zero))
                previous.WaitForExit(2500);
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
    static string ReadLicense(ZipArchive bundle){
        var entry=bundle.GetEntry("LICENSE.md");
        if(entry==null||entry.Length==0||entry.Length>256*1024)throw new InvalidDataException("安装包缺少有效的授权协议。");
        var expected=Assembly.GetExecutingAssembly().GetCustomAttributes<AssemblyMetadataAttribute>().Single(a=>a.Key=="LicenseSHA256").Value;
        using(var stream=entry.Open())
        using(var hash=System.Security.Cryptography.SHA256.Create()){
            if(BitConverter.ToString(hash.ComputeHash(stream)).Replace("-","")!=expected)
                throw new InvalidDataException("安装包内的授权协议校验失败，请重新下载安装包。");
        }
        using(var stream=entry.Open())
        using(var reader=new StreamReader(stream,new System.Text.UTF8Encoding(false,true),false)){
            string text=reader.ReadToEnd().TrimStart('\uFEFF');
            if(!text.StartsWith("# EEVEE 输入法非商业授权协议",StringComparison.Ordinal)||!text.Contains("## 第十二条"))
                throw new InvalidDataException("安装包内的授权协议不完整。");
            return text;
        }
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
    static string[] EngineNames(string ids){
        if(ids==null||ids.Length!=64||ids.Any(c=>!(c>='0'&&c<='9'||c>='A'&&c<='F')))throw new InvalidDataException("输入组件的版本信息无效。");
        return new[]{"EeveeCore-x64-"+ids.Substring(0,32)+".dll","EeveeCore-x86-"+ids.Substring(32)+".dll"};
    }
    static string[] PreviousEngines(){
        string file=Target(live);CheckPath(file);
        if(!File.Exists(file)||new FileInfo(file).Length!=64)return new string[0];
        try{return EngineNames(File.ReadAllText(file));}catch(InvalidDataException){return new string[0];}
    }
    static string ReadVersions(ZipArchive z){
        var e=z.GetEntry(live);
        if(e==null||e.Length!=64)throw new InvalidDataException();
        using(var stream=e.Open())using(var reader=new StreamReader(stream,System.Text.Encoding.ASCII,false))return reader.ReadToEnd();
    }
    // Publish only after extraction succeeds for both architectures. Existing
    // clients may read the old file until this same-directory replacement.
    static void Publish(string ids){
        var path=Target(live);CheckPath(path);
        if(File.Exists(path)&&File.ReadAllText(path)==ids)return;
        var next=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{
            using(var stream=new FileStream(next,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                var data=System.Text.Encoding.ASCII.GetBytes(ids);stream.Write(data,0,data.Length);stream.Flush(true);
            }
            if(!MoveFileEx(next,path,1|8))throw new Win32Exception(Marshal.GetLastWin32Error());
        }finally{if(File.Exists(next))File.Delete(next);}
    }
    static void Verify(){
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using(var z=Bundle())foreach(var e in z.Entries){
            if(!names.Add(Target(e.FullName)))throw new InvalidDataException();
            using(var s=e.Open())s.CopyTo(Stream.Null);
        }
        if(!names.Contains(app)||!names.Contains(Target("EeveeBridge-x64.dll"))||!names.Contains(Target("EeveeBridge-x86.dll"))||!names.Contains(Target(@"model\lm_step.ort")))throw new InvalidDataException();
        using(var z=Bundle()){
            ReadLicense(z);
            var ids=ReadVersions(z);var cores=EngineNames(ids);
            for(int i=0;i<cores.Length;i++){
                var file=z.GetEntry(cores[i]);
                if(file==null)throw new InvalidDataException("缺少输入组件。");
                using(var s=file.Open())using(var hash=System.Security.Cryptography.SHA256.Create()){
                    var digest=BitConverter.ToString(hash.ComputeHash(s)).Replace("-","");
                    if(!digest.StartsWith(ids.Substring(i*32,32),StringComparison.Ordinal))throw new InvalidDataException("输入组件校验失败。");
                }
            }
        }
    }
    static void Register(bool x64,bool remove,bool old=false){
        string system=x64?Environment.SystemDirectory:Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"SysWOW64");
        var exe=Path.Combine(system,"regsvr32.exe");
        var dll=Target((old?"EeveeTip-":"EeveeBridge-")+(x64?"x64.dll":"x86.dll"));CheckPath(dll);
        if(remove&&!File.Exists(dll))return;
        using(var p=Process.Start(new ProcessStartInfo(exe,"/s "+(remove?"/u ":"")+"\""+dll+"\""){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=system})){
            if(!p.WaitForExit(30000)||p.ExitCode!=0)throw new InvalidOperationException(Path.GetFileName(dll)+(remove?" 注销失败。":" 注册失败。"));
        }
    }
    // Windows persists a separate icon for the keyboard switcher. Keep the
    // loaded COM bridge, profile ID, enabled state and user preferences intact.
    static readonly string keyboardKey=@"SOFTWARE\Microsoft\CTF\TIP\"+tip.Substring(5,38)+
        @"\LanguageProfile\0x00000804\"+tip.Substring(43,38);
    const int keyboardIconIndex=-101; // negative resource ID from Brand.h
    static readonly RegistryView[] views={RegistryView.Registry64,RegistryView.Registry32};
    static string Bridge(RegistryView view)=>Target(view==RegistryView.Registry64?"EeveeBridge-x64.dll":"EeveeBridge-x86.dll");
    sealed class KeyboardIcon {
        public string File;
        public int? Index;
        // Some Windows versions share the brand between the two registry
        // views. The shell reads an icon resource, not the DLL's machine code.
        public bool Current=>Index==keyboardIconIndex&&views.Any(v=>string.Equals(File,Bridge(v),StringComparison.OrdinalIgnoreCase));
    }
    static KeyboardIcon ReadKeyboardIcon(RegistryView view){
        using(var machine=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,view))
        using(var key=machine.OpenSubKey(keyboardKey)){
            return new KeyboardIcon{File=key?.GetValue("IconFile") as string,Index=key?.GetValue("IconIndex") as int?};
        }
    }
    // RegisterProfile can succeed without replacing the icon of an existing
    // profile. Migrate only these two values, never remove/disable the TIP.
    static void SetKeyboardIcon(RegistryView view,string file,int index){
        using(var machine=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,view))
        using(var key=machine.OpenSubKey(keyboardKey,true)){
            if(key==null)throw new InvalidOperationException("未找到 EEVEE 输入法注册项。");
            key.SetValue("IconFile",file,RegistryValueKind.String);
            key.SetValue("IconIndex",index,RegistryValueKind.DWord);
        }
    }
    static void CheckKeyboardIcons(){
        foreach(var view in views){
            if(!ReadKeyboardIcon(view).Current)SetKeyboardIcon(view,Bridge(view),keyboardIconIndex);
        }
        if(views.Any(view=>!ReadKeyboardIcon(view).Current))
            throw new InvalidOperationException("Windows 未能更新 EEVEE 输入法图标。");
    }
    static void RestoreKeyboardIcon(Dictionary<RegistryView,KeyboardIcon> previous){
        foreach(var pair in previous){
            var saved=pair.Value;
            if(saved.File!=null&&saved.Index.HasValue)SetKeyboardIcon(pair.Key,saved.File,saved.Index.Value);
        }
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern void SHChangeNotify(int change,uint flags,string path,IntPtr unused);
    static void MachineInstall(){
        if(!Admin())throw new UnauthorizedAccessException();
        Verify();CheckPath(dir);Directory.CreateDirectory(dir);
        bool updating=File.Exists(installer);
        if(!updating&&Directory.EnumerateFileSystemEntries(dir).Any())throw new IOException("目标目录已包含其他文件，未覆盖。");
        CheckPath(installer);
        string previousVersion=null;
        if(updating){
            using(var settings=Registry.LocalMachine.OpenSubKey(uninstall)){
                previousVersion=settings?.GetValue("DisplayVersion") as string;
                Version priorVersion;
                if(settings==null||!String.Equals(settings.GetValue("InstallLocation") as string,dir,StringComparison.OrdinalIgnoreCase)
                    ||!Version.TryParse(previousVersion,out priorVersion)||priorVersion<new Version(2,1,0)||priorVersion>new Version(version))
                    throw new IOException("未识别现有安装版本，未覆盖文件。");
            }
        }
        var prior=PreviousEngines();
        bool migrating=updating&&File.Exists(Target("EeveeTip-x64.dll"))&&!File.Exists(Target("EeveeBridge-x64.dll"));
        string ids;using(var z=Bundle())ids=ReadVersions(z);
        var names=EngineNames(ids);
        var oldIcons=views.ToDictionary(view=>view,ReadKeyboardIcon);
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
                if(e.FullName==live)continue;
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
            CheckKeyboardIcons();
            if(migrating){Register(true,true,true);Register(false,true,true);}
            using(var settings=Registry.LocalMachine.CreateSubKey(uninstall)){
                settings.SetValue("DisplayName",name);
                settings.SetValue("DisplayVersion",version);
                settings.SetValue("InstallLocation",dir);
                settings.SetValue("DisplayIcon",app+",0");
                settings.SetValue("UninstallString","\""+installer+"\" --remove");
                settings.SetValue("NoModify",1,RegistryValueKind.DWord);
                settings.SetValue("NoRepair",1,RegistryValueKind.DWord);
            }
            Publish(ids);
        }catch{
            if(started&&(!updating||migrating)){try{Register(true,true);}catch{}try{Register(false,true);}catch{}}
            foreach(var path in added.AsEnumerable().Reverse()){
                if(File.Exists(path))File.Delete(path);
                if(moved.ContainsKey(path))File.Move(moved[path],path);
            }
            if(started&&updating){
                using(var settings=Registry.LocalMachine.CreateSubKey(uninstall))settings.SetValue("DisplayVersion",previousVersion);
                Register(true,false,migrating);Register(false,false,migrating);
                try{RestoreKeyboardIcon(oldIcons);}catch{Log("Unable to restore keyboard icon.");}
            }else if(started)Registry.LocalMachine.DeleteSubKeyTree(uninstall,false);
            throw;
        }
        var retired=prior.Except(names).ToList();
        if(migrating)retired.AddRange(new[]{"EeveeTip-x64.dll","EeveeTip-x86.dll"});
        foreach(var old in retired){
            try{
                var path=Target(old);CheckPath(path);
                if(!File.Exists(path))continue;
                // Retire under a unique name. A reboot must never delete a
                // future build that happens to reuse the same content ID.
                var saved=path+"."+Guid.NewGuid().ToString("N")+".old";
                File.Move(path,saved);DeleteInstalledFile(saved);
            }catch{Log("Previous component still in use.");}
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

    // Migrate the pre-bridge keyboard once. Never activate EEVEE over another
    // keyboard, and never rewrite an unrelated default language preference.
    [StructLayout(LayoutKind.Sequential)]
    struct InputProfile {
        public uint type;
        public ushort language;
        public Guid cls,profile,category;
        public IntPtr substitute;
        public uint caps;
        public IntPtr layout;
        public uint flags;
    }
    [ComImport,Guid("71C6E74C-0F28-11D8-A82A-00065B84435C"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IProfiles {
        [PreserveSig] int ActivateProfile(uint type,ushort language,ref Guid cls,ref Guid profile,IntPtr layout,uint flags);
        [PreserveSig] int DeactivateProfile(uint type,ushort language,ref Guid cls,ref Guid profile,IntPtr layout,uint flags);
        [PreserveSig] int GetProfile(uint type,ushort language,ref Guid cls,ref Guid profile,IntPtr layout,out InputProfile result);
    }
    [ComImport,Guid("AA80E801-2021-11D2-93E0-0060B067B86E"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IThreadManager {
        [PreserveSig] int Activate(out uint client);
        [PreserveSig] int Deactivate();
    }
    static bool RestoreSelected(){
        // Use a fresh TSF apartment. The instance queried before elevation can
        // still have only the old profile in its cache during the migration.
        try{
            var manager=(IThreadManager)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("529A9E6B-6587-4F23-AB9E-9C7D683E3C50")));
            uint client;
            if(manager.Activate(out client)<0)return false;
            try{
                for(int i=0;i<5;i++){
                    if(Profile(tip,false))return true;
                    if(i==0||i==3)Profile(tip,true);
                    System.Windows.Forms.Application.DoEvents();
                    System.Threading.Thread.Sleep(120);
                }
                return Profile(tip,false);
            }finally{manager.Deactivate();Marshal.ReleaseComObject(manager);}
        }catch{return false;}
    }
    static bool Profile(string id,bool select,uint mask=1){
        try{
            var cls=new Guid(id.Substring(5,38));
            var profile=new Guid(id.Substring(43,38));
            var mgr=(IProfiles)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("33C53A50-F456-4884-B049-85FD643ECFED")));
            try{
                if(select)return mgr.ActivateProfile(1,0x0804,ref cls,ref profile,IntPtr.Zero,0x20000000|0x00000004)==0;
                InputProfile info;
                return mgr.GetProfile(1,0x0804,ref cls,ref profile,IntPtr.Zero,out info)==0&&(info.flags&mask)!=0;
            }finally{Marshal.ReleaseComObject(mgr);}
        }catch{return false;}
    }
    static bool HasLegacyDefault(){
        try{
            using(var key=Registry.CurrentUser.OpenSubKey(@"Control Panel\International\User Profile"))
                return string.Equals(key?.GetValue("InputMethodOverride") as string,legacy,StringComparison.OrdinalIgnoreCase);
        }catch{return false;}
    }
    static void Shortcut(bool remove){
        try{
            if(remove){if(File.Exists(link))File.Delete(link);return;}
            dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic s=shell.CreateShortcut(link);s.TargetPath=app;s.WorkingDirectory=dir;s.IconLocation=app+",0";s.Save();
        }catch{Log("Shortcut skipped");}
    }
    static bool ConfirmLicense(bool enableOnly){
        string text;
        using(var bundle=Bundle())text=ReadLicense(bundle);
        Application.EnableVisualStyles();
        using(var dialog=new LicenseDialog(text,version,enableOnly,File.Exists(installer)))
            return dialog.ShowDialog()==DialogResult.OK&&dialog.Agreed;
    }
    // Hand off this installation only. No saved preference or unattended
    // command-line switch can stand in for accepting the agreement.
    static string ApprovalName(int pid,Guid nonce)=>$@"Local\EEVEE.Setup.{version}.{pid}.{nonce:N}";
    static EventWaitHandle NewApproval(int pid,Guid nonce){
        var rules=new EventWaitHandleSecurity();
        using(var identity=WindowsIdentity.GetCurrent())
            rules.AddAccessRule(new EventWaitHandleAccessRule(identity.User,EventWaitHandleRights.FullControl,AccessControlType.Allow));
        rules.AddAccessRule(new EventWaitHandleAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid,null),
            EventWaitHandleRights.Synchronize,AccessControlType.Allow));
        var signal=new EventWaitHandle(true,EventResetMode.AutoReset,ApprovalName(pid,nonce),out bool created,rules);
        if(!created){signal.Dispose();throw new InvalidOperationException("请重新启动安装程序。");}
        return signal;
    }
    static bool ConsumeApproval(string[] args){
        if(args.Length!=3||!int.TryParse(args[1],out int pid)||pid<=0||!Guid.TryParseExact(args[2],"N",out Guid nonce))return false;
        if(!EventWaitHandle.TryOpenExisting(ApprovalName(pid,nonce),EventWaitHandleRights.Synchronize,out var signal))return false;
        using(signal)
        using(var parent=Process.GetProcessById(pid))
        using(var current=Process.GetCurrentProcess())
            return parent.SessionId==current.SessionId&&string.Equals(parent.MainModule.FileName,self,StringComparison.OrdinalIgnoreCase)&&signal.WaitOne(0);
    }
    static int Elevate(bool remove){
        var nonce=Guid.NewGuid();
        using(var current=Process.GetCurrentProcess())
        using(var approval=remove?null:NewApproval(current.Id,nonce)){
            string stage=remove?"--machine-remove":$"--machine-add {current.Id} {nonce:N}";
            var info=new ProcessStartInfo(self,stage){UseShellExecute=true,Verb="runas",WorkingDirectory=Environment.SystemDirectory};
            using(var child=Process.Start(info)){child.WaitForExit();return child.ExitCode;}
        }
    }
    [STAThread]static int Main(string[] args){
        string mode=args.Length==0?"":args[0];
        bool remove=mode=="--remove";
        bool automatic=mode=="--install";
        bool enableOnly=mode=="--enable";
        try{
            if(mode=="--machine-add"){
                if(!Admin()||!ConsumeApproval(args))return 1223;
                MachineInstall();return 0;
            }
            if(args.Length>1)return 87;
            if(mode=="--restore-selected")return RestoreSelected()?0:5;
            if(mode=="--verify"){Verify();return 0;}
            if(mode=="--machine-remove"){MachineRemove();return 0;}
            if(remove){
                if(MessageBox.Show("要取消注册并卸载 EEVEE输入法吗？个人配置和词库会保留。",name,MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return 1223;
            }else if(!automatic&&!enableOnly&&mode!="")return 87;
            else if(!ConfirmLicense(enableOnly))return 1223;
            bool migrate=!remove&&File.Exists(Target("EeveeTip-x64.dll"))&&!File.Exists(Target("EeveeBridge-x64.dll"));
            // Once the stable keyboard is enabled, an engine update needs no
            // user-profile change. Avoid interrupting an active composition.
            bool alreadyEnabled=!remove&&!migrate&&File.Exists(Target(live))&&Profile(tip,false,2);
            bool refreshBrand=alreadyEnabled&&views.Any(view=>!ReadKeyboardIcon(view).Current);
            bool selected=migrate&&Profile(legacy,false);
            bool wasDefault=migrate&&HasLegacyDefault();
            var previous=PreviousHelper();
            if(!enableOnly){
                Log(remove?"Requesting removal":"Requesting TSF installation");
                if(remove)InstallLayoutOrTip(tip,1);
                int result=0;
                if(!Admin())result=Elevate(remove);
                else if(remove)MachineRemove();else MachineInstall();
                if(result!=0){if(remove)InstallLayoutOrTip(tip,0);Log("Elevated stage failed "+result);return result;}
            }
            Retire(previous);
            if(remove){
                var loginError=EeveeIme.TerminalLoginLink.ForUser(app).Remove();
                if(loginError!=null)Log(loginError);
                Shortcut(true);Log("Removed");
                MessageBox.Show("已取消注册。部分被占用的文件会在重启后移除。",name);return 0;
            }
            if(!File.Exists(app))throw new IOException("找不到输入法安装目录。");
            bool active=alreadyEnabled||InstallLayoutOrTip(tip,0);
            if(refreshBrand){
                // Refresh just this enabled TIP once. Do not remove the keyboard,
                // change the default language, or restart the user's shell.
                foreach(var view in views)SHChangeNotify(0x2000,5,Bridge(view),IntPtr.Zero);
                Log("Keyboard icon refresh="+InstallLayoutOrTip(tip,0));
            }
            if(migrate&&active){
                InstallLayoutOrTip(legacy,1);
                if(wasDefault)Log("Restore EEVEE default="+SetDefaultLayoutOrTip(tip,1));
                if(selected){
                    using(var restore=Process.Start(new ProcessStartInfo(self,"--restore-selected"){UseShellExecute=false,CreateNoWindow=true}))
                        Log("Restore selected EEVEE keyboard="+(restore.WaitForExit(4500)&&restore.ExitCode==0));
                }
                Log("Migrated legacy keyboard to live updates.");
            }
            Log("Registration complete. User profile enabled="+active);
            Shortcut(false);
            // Refresh the desktop app and its shortcut. Do not reset the global icon cache.
            SHChangeNotify(0x2000,5,app,IntPtr.Zero); // SHCNE_UPDATEITEM, SHCNF_PATHW
            SHChangeNotify(0x2000,5,link,IntPtr.Zero);
            if(!Admin())Process.Start(new ProcessStartInfo(app,"--ime"){UseShellExecute=false,WorkingDirectory=dir,CreateNoWindow=true});
            if(!automatic)MessageBox.Show(active?"安装完成。使用 Win + 空格选择 EEVEE输入法，后续输入组件更新将在下一次输入时生效。":"组件注册已完成，请在 Windows 简体中文的键盘设置中添加 EEVEE输入法。",name);
            return active?0:3;
        }catch(Win32Exception ex)when(ex.NativeErrorCode==1223){Log("User cancelled");return 1223;}
        catch(Exception ex){
            if(!args.Contains("--verify"))Log("Error: "+ex.GetBaseException().Message);
            if(!automatic&&!args.Contains("--verify"))MessageBox.Show(ex.GetBaseException().Message,name,MessageBoxButtons.OK,MessageBoxIcon.Error);
            return 1;
        }
    }
}
