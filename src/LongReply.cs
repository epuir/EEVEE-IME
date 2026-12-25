using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  // Explicit opt-in after verifying the process at the other end of the pipe.
  // Only plain command cards can request long text. Never make a generic
  // response wrapper that could carry a replacement, launcher or URL list.
  internal static class LongReply {
    internal const string Marker=@"Local\EEVEE.LongReply.";
    internal const string Prefix="i~L\t";
    internal const int Slice=8000;
    internal const int NestedPacket=Writing.PacketLimit+Writing.Limit;
    internal const int MaxPacket=NestedPacket+4;
    internal static bool Unwrap(ref string wire,out bool enabled){
      enabled=wire.StartsWith(Prefix,StringComparison.Ordinal);
      if(enabled){
        wire=wire.Substring(Prefix.Length);
        if(!wire.StartsWith("i~n\t",StringComparison.Ordinal)&&
           !wire.StartsWith("i~k\t",StringComparison.Ordinal)&&
           !wire.StartsWith("i~m\t",StringComparison.Ordinal)&&
           !wire.StartsWith("i3\t",StringComparison.Ordinal)&&
           !wire.StartsWith("i3+\t",StringComparison.Ordinal)&&
           !wire.StartsWith("i4+\t",StringComparison.Ordinal))return false;
      }
      return wire.Length<=(enabled&&wire.StartsWith("i~n\t",StringComparison.Ordinal)?NestedPacket:Writing.PacketLimit);
    }
    internal static int BodyStart(string wire,bool nested){
      if(wire.StartsWith("+\t",StringComparison.Ordinal))return 2;
      if(nested||wire.Length<=36||!wire.StartsWith("+@\t",StringComparison.Ordinal)||
         wire[35]!='\t'||!Guid.TryParseExact(wire.Substring(3,32),"N",out _))return -1;
      int end=wire.IndexOf('\t',36);
      if(end<=36||end>100)return -1;
      for(int i=36;i<end;i++){
        if(char.IsSurrogatePair(wire,i)){++i;continue;}
        if(char.IsSurrogate(wire[i])||char.IsControl(wire[i]))return -1;
      }
      return end+1;
    }
    internal static IEnumerable<string> Frames(string wire,bool nested=false){
      if(wire.Length<=PanelApp.ReplyUnits){yield return wire;yield break;}
      int at=BodyStart(wire,nested);
      if(at<0||wire.Length-at>Writing.Limit)throw new InvalidOperationException("无效的长结果");
      for(int i=at;i<wire.Length;i++){
        char c=wire[i];
        if(char.IsSurrogatePair(wire,i)){++i;continue;}
        if(char.IsSurrogate(c)||char.IsControl(c)&&c!='\n')throw new InvalidOperationException("长结果包含无效字符");
      }
      // Offsets count UTF-16 units in the complete wire, including the
      // status prefix. Each message can be decoded independently.
      for(int offset=0;offset<wire.Length;){
        int end=Math.Min(offset+Slice,wire.Length);
        if(end<wire.Length&&char.IsSurrogatePair(wire,end-1))--end;
        yield return FormattableString.Invariant($"~L\t{offset}\t{wire.Length}\t")+wire.Substring(offset,end-offset);
        offset=end;
      }
    }
  }

  // Pass the original body to the read-only viewer without embedding it in
  // exception messages, a task record, a launcher or the clipboard.
  internal sealed class OversizedCommand:InvalidOperationException {
    internal readonly string Body;
    internal OversizedCommand(string body,int limit):base("命令超过 "+limit+" 个字符，未截断。请缩短命令或调整设置"){
      Body=body;
    }
  }

  internal partial class PanelApp {
#if CHECK
    internal Action<string,string> TestLongResult=(text,reason)=>{};
#endif
    async Task<string> KeepLongResult(string text,string reason,CancellationToken ct,Func<bool> valid=null,bool unverifiedCommand=false){
      ct.ThrowIfCancellationRequested();
      return await Window.Dispatcher.InvokeAsync(()=>{
        ct.ThrowIfCancellationRequested();
        if(valid!=null&&!valid())return "!\t"+CodexText.Changed;
#if CHECK
        if(TestLongResult!=null)TestLongResult(text,reason);
        else
#endif
        LongResultWindow.Show(text,reason);
        return unverifiedCommand?"!\t原代码已保留在「长结果预览」，仅供复制":"!\t已保留在「长结果预览」，可复制";
      },System.Windows.Threading.DispatcherPriority.Normal,ct);
    }
  }
}
