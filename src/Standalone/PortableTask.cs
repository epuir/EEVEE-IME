using System;
using System.IO;
using System.Reflection;
using System.Text;

namespace EeveeIme {
  // This file is a source resource, compiled only for an exported application.
  // No file, argument or environment variable supplies a replacement command.
  internal sealed class PortableTask {
    internal string Title,Shell,Code;
    internal bool WithPanel;
    internal double[] Values;
    internal int SkinId;
    internal bool Dark;
    bool saved;
    internal static PortableTask Load(){
      var assembly=Assembly.GetExecutingAssembly();
      var task=new PortableTask();
      var utf8=new UTF8Encoding(false,true);
      using(var reader=new BinaryReader(assembly.GetManifestResourceStream("Task.info"),utf8)){
        if(reader.ReadInt32()!=2)throw new InvalidDataException("无法识别任务文件格式。");
        task.Title=reader.ReadString();
        task.Shell=reader.ReadString();
        task.WithPanel=reader.ReadBoolean();
        task.saved=reader.ReadBoolean();
        task.SkinId=reader.ReadInt32();task.Dark=reader.ReadBoolean();
        if(task.SkinId<0||task.SkinId>=SkinCatalog.Count)throw new InvalidDataException("任务主题无效。");
        int count=reader.ReadByte();
        if(count>16)throw new InvalidDataException("调节参数数量无效。");
        if(count>0){
          task.Values=new double[count];
          for(int i=0;i<count;i++)task.Values[i]=reader.ReadDouble();
        }
        if(reader.BaseStream.Position!=reader.BaseStream.Length||!TerminalCommand.SingleLine(task.Title,100)||
           task.Shell!="Windows PowerShell"&&task.Shell!="PowerShell 7"&&task.Shell!="CMD"&&task.Shell!=SceneProgram.Host||
           task.saved&&task.Shell!="Windows PowerShell")throw new InvalidDataException("任务信息无效。");
      }
      string resource=task.Shell==SceneProgram.Host?"Task.scene":task.Shell=="CMD"?"Task.cmd":"Task.ps1";
      using(var reader=new StreamReader(assembly.GetManifestResourceStream(resource),utf8,true))
        task.Code=reader.ReadToEnd();
      if(task.Shell==SceneProgram.Host)SceneProgram.Parse(task.Code);
      if(string.IsNullOrWhiteSpace(task.Code)||task.Code.Length>TerminalCommand.Limit||task.Code.IndexOf('\0')>=0||
         !task.saved&&!TerminalCommand.SingleLine(task.Code))throw new InvalidDataException("脚本正文无效。");
      using(var panel=ScriptPanel.Parse(task.Code)){
        if((panel?.Items.Length??0)!=(task.Values?.Length??0))throw new InvalidDataException("调节参数不匹配。");
        if(panel!=null)for(int i=0;i<task.Values.Length;i++)panel.Set(i,task.Values[i]);
      }
      return task;
    }
    internal TerminalJob Start(){
      string directory=AppDomain.CurrentDomain.BaseDirectory;
      return saved?TerminalJob.StartSnapshot(Code,directory,Values):
        TerminalJob.Start(Shell,Code,directory,true,Values);
    }
  }

  internal sealed partial class TerminalJob {
    // A saved .ps1 can contain parameters, here-strings, directives and long
    // lines. Keep -File semantics and normal Windows execution policy.
    FileStream snapshot;
    internal static TerminalJob StartSnapshot(string script,string directory,double[] values){
      string path=Path.Combine(Path.GetTempPath(),"Task-"+Guid.NewGuid().ToString("N")+".ps1");
      bool created=false;
      FileStream locked=null;
      try{
        using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
          created=true;
          using(var writer=new StreamWriter(file,new UTF8Encoding(true,true)))writer.Write(script);
        }
        locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        using(var reader=new StreamReader(locked,new UTF8Encoding(true,true),true,4096,true))
          if(reader.ReadToEnd()!=script)throw new InvalidDataException("临时脚本内容有变化，未运行。");
        var result=StartHost("Windows PowerShell"," -NoProfile -NonInteractive -File "+Quote(path),directory,
          savedBody:script,capture:true,values:values);
        result.snapshot=locked;
        created=false;locked=null;
        return result;
      }finally{
        locked?.Dispose();
        if(created)RemoveSnapshot(path);
      }
    }
    static void RemoveSnapshot(string path){
      try{File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    partial void ReleaseSnapshot(){
      if(snapshot==null)return;
      string path=snapshot.Name;
      if(!process.IsClosed)WaitForSingleObject(process,500);
      snapshot.Dispose();snapshot=null;
      RemoveSnapshot(path);
    }
  }
}
