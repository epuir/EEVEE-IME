using System;
using System.IO;
using System.Runtime.InteropServices;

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

    bool Shortcut(bool create){
      dynamic shell=null,link=null;
      try{
        shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
        link=shell.CreateShortcut(PathName);
        if(create){
          link.TargetPath=app;
          link.Arguments=Argument;
          link.WorkingDirectory=Path.GetDirectoryName(app);
          link.Description="登录 Windows 后运行在 EEVEE 终端任务中心勾选的收藏";
          link.Save();
          return File.Exists(PathName);
        }
        return string.Equals((string)link.TargetPath,app,StringComparison.OrdinalIgnoreCase)&&
          (string)link.Arguments==Argument;
      }finally{
        if(link!=null)Marshal.FinalReleaseComObject((object)link);
        if(shell!=null)Marshal.FinalReleaseComObject((object)shell);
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
