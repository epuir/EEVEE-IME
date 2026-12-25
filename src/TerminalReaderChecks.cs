#if CHECK
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckTerminalReader(){
      var history=string.Join("\r\n",Enumerable.Range(1,160).Select(i=>"line"+i))+"\r\n  \r\n";
      var tail=TerminalReader.Tail(history).Split('\n');
      Assert(tail.Length==100&&tail[0]=="line61"&&tail[99]=="line160","Terminal reader: most recent hundred rows and no trailing padding");
      Assert(TerminalReader.Tail("\r\n  ")==null&&TerminalReader.Tail(null)==null,"Terminal reader: empty buffer has no context");
      var wide=TerminalReader.Tail("🌞"+new string('x',23998)+"!");
      Assert(wide.Length==23999&&!char.IsLowSurrogate(wide[0])&&wide.EndsWith("!"),"Terminal reader: bounded tail keeps complete UTF-16 characters");
      var t=new Native.Target{Window=new IntPtr(1),Focus=new IntPtr(2),Process=1,App="cmd.exe",Field=FieldKind.Protected};
      int probes=0;
      async Task<bool> Refused(bool allow){
        try{await TerminalReader.Read(t,false,()=>{++probes;return allow;},CancellationToken.None);return false;}
        catch(InvalidOperationException){return true;}
      }
      Assert(await Refused(true)&&probes==0,"Terminal reader: protected fields rejected before inspecting the provider");
      t.Field=FieldKind.Text;t.App="notepad.exe";
      Assert(await Refused(true)&&probes==0,"Terminal reader: non-terminal target rejected before probing");
      t.App="windowsterminal.exe";
      Assert(await Refused(false)&&probes>0,"Terminal reader: changed focus blocks capture");
      bool cancelled=false;
      try{await TerminalReader.Read(t,true,()=>true,new CancellationToken(true));}
      catch(OperationCanceledException){cancelled=true;}
      Assert(cancelled,"Terminal reader: cancelled request does not access UIA");
      var a=CommandField.FieldKey(t,t.Field,new[]{42,1},false);
      var b=CommandField.FieldKey(t,t.Field,new[]{42,2},false);
      Assert(a!=null&&b!=null&&a!=b,"Terminal reader: two panes sharing a window have different identities");
    }
  }
}
#endif
