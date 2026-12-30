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
    internal const string PagedMarker=@"Local\EEVEE.PagedChoices.";
    internal const string PagedPrefix="i~P\t";
    internal const string ToolMarker=@"Local\EEVEE.ToolCards.";
    internal const string ToolPrefix="i~K\t";
    // A 2.88 reader can page ordinary choices but still rejects a sixth
    // script. Negotiate the script format separately during a live upgrade.
    internal const string ScriptMarker=@"Local\EEVEE.ScriptChoices.";
    internal const string ScriptPrefix="i~Q\t";
    internal const int Slice=8000;
    internal const int NestedPacket=Writing.PacketLimit+Writing.Limit;
    internal const int MaxPacket=NestedPacket+4+(4+32+1+32+1);
    internal static bool HasPrefix(string wire,int offset)=>wire.Length>=offset+Prefix.Length&&
      (string.CompareOrdinal(wire,offset,Prefix,0,Prefix.Length)==0||
       string.CompareOrdinal(wire,offset,PagedPrefix,0,PagedPrefix.Length)==0||
       string.CompareOrdinal(wire,offset,ToolPrefix,0,ToolPrefix.Length)==0||
       string.CompareOrdinal(wire,offset,ScriptPrefix,0,ScriptPrefix.Length)==0);
    internal static bool Unwrap(ref string wire,out bool enabled)=>Unwrap(ref wire,out enabled,out _);
    internal static bool Unwrap(ref string wire,out bool enabled,out bool paged)=>Unwrap(ref wire,out enabled,out paged,out _);
    internal static bool Unwrap(ref string wire,out bool enabled,out bool paged,out bool scripts)=>
      Unwrap(ref wire,out enabled,out paged,out scripts,out bool cards)&&!cards;
    internal static bool Unwrap(ref string wire,out bool enabled,out bool paged,out bool scripts,out bool cards){
      scripts=wire.StartsWith(ScriptPrefix,StringComparison.Ordinal);
      cards=wire.StartsWith(ToolPrefix,StringComparison.Ordinal);
      paged=cards||scripts||wire.StartsWith(PagedPrefix,StringComparison.Ordinal);
      enabled=HasPrefix(wire,0);
      if(enabled){
        wire=wire.Substring(Prefix.Length);
        if(cards)return wire.Length<=Writing.PacketLimit&&
          (wire.StartsWith("i~k\t",StringComparison.Ordinal)||wire.StartsWith("i~m\t",StringComparison.Ordinal));
        // Script packets are atomic. This wrapper never enables ~L text
        // segmentation, changes the host, or authorizes a launch.
        if(scripts){
          enabled=false;
          return wire.Length<=Writing.PacketLimit&&wire.Length>=4&&wire[0]=='i'&&wire[1]=='~'&&
            wire[3]=='\t'&&(ScriptWire.Console(wire[2])||ScriptWire.Extended(wire[2],true));
        }
        // Cocos uses the Console-capable transport even for asset search.
        // Negotiate paged text choices without granting segmented JS frames.
        if(paged&&(wire.StartsWith("i~z\t",StringComparison.Ordinal)||wire.StartsWith("i~y\t",StringComparison.Ordinal))){
          enabled=false;
          return wire.Length<=Writing.PacketLimit;
        }
        if(!wire.StartsWith("i~n\t",StringComparison.Ordinal)&&
           !wire.StartsWith("i~k\t",StringComparison.Ordinal)&&
           !wire.StartsWith("i~m\t",StringComparison.Ordinal)&&
           !wire.StartsWith("i3\t",StringComparison.Ordinal)&&
           !wire.StartsWith("i3+\t",StringComparison.Ordinal)&&
           !Writing.FocusedShot(wire)&&
           !wire.StartsWith(Writing.ApiShotHeader,StringComparison.Ordinal)&&
           !wire.StartsWith(Writing.DeepSeekShotHeader,StringComparison.Ordinal)&&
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
    internal LongResultWindow.Resume TestResume;
#endif
    async Task<string> KeepLongResult(string text,string reason,CancellationToken ct,Func<bool> valid=null,bool unverifiedCommand=false,
      LongResultWindow.Resume resume=null){
      ct.ThrowIfCancellationRequested();
      return await Window.Dispatcher.InvokeAsync(()=>{
        ct.ThrowIfCancellationRequested();
        if(valid!=null&&!valid())return "!\t"+ModelFailure.Changed;
#if CHECK
        if(TestLongResult!=null){TestResume=resume;TestLongResult(text,reason);}
        else
#endif
        LongResultWindow.Show(LongResultWindow.Create(text,reason,resume));
        if(resume!=null)return "!\t片段已保留，可在长结果预览中继续生成";
        return unverifiedCommand?"!\t原代码已保留在「长结果预览」，仅供复制":"!\t已保留在「长结果预览」，可复制";
      },System.Windows.Threading.DispatcherPriority.Normal,ct);
    }
  }
}
