using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace EeveeIme {
  // Shared with Setup. One visible, per-user shortcut, without any task data.
  internal sealed class TerminalLoginLink {
    internal const string Argument="--terminal-login";
    internal readonly string PathName;
    readonly string app;
    internal TerminalLoginLink(string app,string folder){
      this.app=app;
      if(!string.IsNullOrEmpty(folder)&&Path.IsPathRooted(folder))
        PathName=Path.Combine(folder,"EEVEE 终端任务.lnk");
    }
    internal static TerminalLoginLink ForUser(string app)=>new TerminalLoginLink(app,
      Environment.GetFolderPath(Environment.SpecialFolder.Startup,Environment.SpecialFolderOption.DoNotVerify));

    // WScript.Shell loses characters in shortcut paths outside the system ANSI code page.
    [ComImport,Guid("000214F9-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellLinkW {
      void GetPath([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder path,int count,IntPtr data,uint flags);
      void GetIDList(out IntPtr pidl);
      void SetIDList(IntPtr pidl);
      void GetDescription([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder text,int count);
      void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
      void GetWorkingDirectory([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder path,int count);
      void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string path);
      void GetArguments([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder args,int count);
      void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
      void GetHotkey(out ushort key);
      void SetHotkey(ushort key);
      void GetShowCmd(out int mode);
      void SetShowCmd(int mode);
      void GetIconLocation([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder path,int count,out int index);
      void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path,int index);
      void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path,uint reserved);
      void Resolve(IntPtr owner,uint flags);
      void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
    }
    bool Shortcut(bool create){
      var shell=Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046"),true));
      try{
        var link=(IShellLinkW)shell;
        var file=(IPersistFile)shell;
        if(create){
          link.SetPath(app);
          link.SetArguments(Argument);
          link.SetWorkingDirectory(Path.GetDirectoryName(app));
          link.SetDescription("登录 Windows 后运行在 EEVEE 终端任务中心勾选的收藏");
          file.Save(PathName,true);
          return File.Exists(PathName);
        }
        file.Load(PathName,0);
        var path=new StringBuilder(32768);
        var args=new StringBuilder(32768);
        link.GetPath(path,path.Capacity,IntPtr.Zero,4); // SLGP_RAWPATH, no resolution
        link.GetArguments(args,args.Capacity);
        return string.Equals(path.ToString(),app,StringComparison.OrdinalIgnoreCase)&&args.ToString()==Argument;
      }finally{
        Marshal.FinalReleaseComObject(shell);
      }
    }
    internal bool Registered {
      get{
        try{return File.Exists(PathName)&&Shortcut(false);}
        catch{return false;}
      }
    }
    internal string Enable(){
      try{
        if(File.Exists(PathName))return Registered?null:"启动文件夹中已有同名快捷方式，未覆盖。";
        if(PathName!=null&&File.Exists(app)){
          Directory.CreateDirectory(Path.GetDirectoryName(PathName));
          if(Shortcut(true)&&Registered)return null;
        }
      }catch{}
      return "无法创建 EEVEE 启动快捷方式，请检查 Windows 启动文件夹。";
    }
    internal string Remove(){
      try{
        if(!File.Exists(PathName))return null;
        if(Registered){
          File.Delete(PathName);
          return null;
        }
      }catch{}
      return "请在 Windows 启动文件夹中检查「EEVEE 终端任务」快捷方式。";
    }
  }
}
