using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace EeveeIme {
  // Every TSF request originates in its host process. Resolve that caller rather
  // than sampling whichever window happens to be in front after a focus change.
  internal static class AppScope {
    public const string Panel="@panel";
    [DllImport("kernel32.dll")]
    static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe,out uint pid);
    [DllImport("kernel32.dll")]
    internal static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe,out uint pid);
    [DllImport("kernel32.dll")]
    static extern SafeProcessHandle OpenProcess(uint access,bool inherit,uint pid);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
    static extern bool QueryFullProcessImageName(SafeProcessHandle process,uint flags,StringBuilder file,ref int size);

    public static uint CallerId(NamedPipeServerStream pipe){
      uint pid;
      try{return GetNamedPipeClientProcessId(pipe.SafePipeHandle,out pid)?pid:0;}
      catch{return 0;}
    }
    public static string Caller(NamedPipeServerStream pipe)=>FromProcess(CallerId(pipe));
    public static string FromProcess(uint pid)=>FromFile(ProcessPath(pid));
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
    static extern uint GetLongPathName(string path,StringBuilder result,int size);
    internal static string OfficeFolder(string path){
      var folder=Path.GetDirectoryName(path);
      if(folder==null||folder.IndexOf('~')<0)return folder;
      // The frame and the editor may report long and DOS spellings of
      // the same installed directory. Never guess an 8.3 alias.
      var name=new StringBuilder(32768);
      uint length=GetLongPathName(folder,name,name.Capacity);
      return length>0&&length<name.Capacity?name.ToString():folder;
    }
    internal static bool SameOfficeFolder(uint frame,uint editor){
      var a=ProcessPath(frame);var b=ProcessPath(editor);
      return !string.IsNullOrEmpty(a)&&!string.IsNullOrEmpty(b)&&
        string.Equals(OfficeFolder(a),OfficeFolder(b),StringComparison.OrdinalIgnoreCase);
    }
    internal static bool SameProgram(uint pid)=>string.Equals(ProcessPath(pid),typeof(AppScope).Assembly.Location,StringComparison.OrdinalIgnoreCase);
    static string ProcessPath(uint pid){
      if(pid==0)return null;
      try{
        using(var process=OpenProcess(0x1000,false,pid)){ // PROCESS_QUERY_LIMITED_INFORMATION
          if(process==null||process.IsInvalid)return null;
          var file=new StringBuilder(1024);int size=file.Capacity;
          return QueryFullProcessImageName(process,0,file,ref size)?file.ToString():null;
        }
      }catch{return null;}
    }
    internal static string FromFile(string path){
      var name=Path.GetFileName(path);
      if(string.IsNullOrWhiteSpace(name)||name.Length>120||name.Any(char.IsControl)||
         !name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)||name.Length==4)return null;
      return name.ToLowerInvariant();
    }
    public static string Name(string app){
      switch(app){
        case null:case "":return "旧版未分类";
        case Panel:return "独立面板";
        case "code.exe":return "VS Code";
        case "codex.exe":return "Codex";
        case "devenv.exe":return "Visual Studio";
        case "cocoscreator.exe":return "Cocos Creator";
        case "dingtalk.exe":return "钉钉";
        case "dingtalkdoc.exe":return "钉钉文档";
        case "wechat.exe":return "微信 (WeChat)";
        case "weixin.exe":return "微信 (Weixin)";
        case "chatgpt.exe":return "ChatGPT";
        case "excel.exe":return "Excel";
        case "winword.exe":return "Word";
        case "powerpnt.exe":return "PowerPoint";
        case "msedge.exe":return "Microsoft Edge";
        case "chrome.exe":return "Chrome";
        case "slbrowser.exe":return "联想浏览器";
        case "cmd.exe":return "CMD";
        case "powershell.exe":return "Windows PowerShell";
        case "pwsh.exe":return "PowerShell 7";
        case "windowsterminal.exe":case "windowsterminalpreview.exe":return "Windows Terminal";
        case "notepad.exe":return "记事本";
        default:return Path.GetFileNameWithoutExtension(app);
      }
    }
  }
}
