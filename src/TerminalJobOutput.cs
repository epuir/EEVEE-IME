using System;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace EeveeIme {
  // One consumer per redirected stream: a full stdout pipe must never stop
  // the shell from reporting an error on stderr. Only memory is used.
  internal sealed class TerminalJobOutput {
    const int Limit=8192,Head=2048;
    const string Marker="\r\n… 中间输出已省略 …\r\n";
    readonly AnonymousPipeServerStream pipe;
    readonly StringBuilder text=new StringBuilder(Limit,Limit);
    bool truncated;
    volatile bool complete;
    internal bool Complete=>complete;
    internal SafeHandle Writer=>pipe.ClientSafePipeHandle;
    internal void CloseWriter()=>pipe.DisposeLocalCopyOfClientHandle();

    internal TerminalJobOutput(Encoding encoding){
      pipe=new AnonymousPipeServerStream(PipeDirection.In,HandleInheritability.None,16384);
      try{
        // Anonymous pipes are synchronous. Avoid blocking the UI or tying up
        // thread-pool workers needed for the task host and its stop requests.
        new Thread(()=>Drain(encoding)){IsBackground=true,Name="EEVEE terminal output"}.Start();
      }catch{pipe.Dispose();throw;}
    }
    void Drain(Encoding encoding){
      try{
        using(pipe)
        using(var reader=new StreamReader(pipe,encoding,true,4096)){
          var chunk=new char[2048];
          int count;
          while((count=reader.Read(chunk,0,chunk.Length))>0){
            lock(text){
              if(text.Length+count>Limit){
                truncated=true;
                text.Remove(Head,text.Length+count-Limit);
              }
              text.Append(chunk,0,count);
            }
          }
        }
      }catch(IOException){
        lock(text){
          const string notice="\r\n[输出读取中断]";
          if(text.Length>Limit-notice.Length)text.Length=Limit-notice.Length;
          text.Append(notice);
        }
      }finally{complete=true;}
    }
    internal string Text {
      get{
        lock(text){
          // Do not split a non-BMP character at either edge of an excerpt.
          int end=text.Length;
          if(end!=0&&char.IsHighSurrogate(text[end-1]))end--;
          if(!truncated)return text.ToString(0,end);
          int keep=char.IsHighSurrogate(text[Head-1])?Head-1:Head;
          int tail=Head+Marker.Length;
          if(char.IsLowSurrogate(text[tail]))tail++;
          return text.ToString(0,keep)+Marker+text.ToString(tail,end-tail);
        }
      }
    }
  }
}
