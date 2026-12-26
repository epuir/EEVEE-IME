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
      var binding=new TerminalReader.Pane(null);
      binding.Bind(a);
      bool switched=false;
      try{binding.Bind(b);}catch(InvalidOperationException){switched=true;}
      Assert(switched&&binding.Key==a,"Terminal reader: a second attempt cannot replace the first pane");

      bool active=true,enabled=true;
      var shot=WindowShot.ForTest("cmd.exe",()=>active,()=>null);
      shot.EditorTarget.DialogueField=a;
      const string sample="C:\\work>dir\nFile Not Found\nC:\\work>";
      int reads=0;
      Task<TerminalExcerpt> Read(CancellationToken ct=default(CancellationToken))=>
        shot.TerminalText("cmd.exe",true,()=>enabled,ct);
      async Task<bool> Blocked(){
        try{await Read();return false;}catch(InvalidOperationException){return true;}
      }
      shot.TestTerminal=ct=>Task.FromResult(++reads==1?null:sample);
      Assert((await Read())?.Text.Contains("File Not Found")==true&&reads==2&&shot.TerminalPane==a,
        "Terminal reader: empty first attempt retries on the original pane");
      Assert(await shot.SameTerminalPane(a,CancellationToken.None)&&!await shot.SameTerminalPane(b,CancellationToken.None)&&
        !await shot.SameTerminalPane(null,CancellationToken.None)&&reads==2,
        "Terminal reader: preview validation is metadata-only and rejects other or missing pane IDs");
      active=false;
      Assert(!await shot.SameTerminalPane(a,CancellationToken.None)&&reads==2,
        "Terminal reader: preview validation rejects lost focus without reading");
      active=true;reads=0;
      shot.TestTerminal=ct=>{if(++reads==1)throw new TimeoutException();return Task.FromResult(sample);};
      Assert(await Read()!=null&&reads==2,"Terminal reader: transient timeout retries once");
      reads=0;
      shot.TestTerminal=ct=>{++reads;return Task.FromResult("C:\\work>");};
      Assert(await Read()==null&&reads==2,"Terminal reader: an empty prompt retries once, then permits normal fallback");
      reads=0;
      shot.TestTerminal=ct=>{++reads;return Task.FromResult("API_KEY=redaction_test_value");};
      Assert(await Blocked()&&reads==1,"Terminal reader: masked content never retries or permits screenshot fallback");
      reads=0;
      shot.TestTerminal=ct=>{++reads;throw new InvalidOperationException("protected");};
      Assert(await Blocked()&&reads==1,"Terminal reader: refused access never retries");
      reads=0;
      shot.TestTerminal=ct=>{++reads;enabled=false;return Task.FromResult<string>(null);};
      Assert(await Blocked()&&reads==1,"Terminal reader: disabled setting prevents retry");
      enabled=true;reads=0;
      shot.TestTerminal=ct=>{++reads;shot.EditorTarget.DialogueField=b;return Task.FromResult<string>(null);};
      Assert(await Blocked()&&reads==1&&!await shot.SameTerminalPane(a,CancellationToken.None),
        "Terminal reader: pane switch blocks retry and invalidates prior preview");
      shot.EditorTarget.DialogueField=a;reads=0;cancelled=false;
      using(var cancel=new CancellationTokenSource()){
        shot.TestTerminal=ct=>{++reads;return Task.FromResult<string>(null);};
        var waiting=Read(cancel.Token);
        cancel.Cancel();
        try{await waiting;}catch(OperationCanceledException){cancelled=true;}
      }
      Assert(cancelled&&reads==1,"Terminal reader: cancellation during retry delay prevents any further reads");
    }
  }
}
#endif
