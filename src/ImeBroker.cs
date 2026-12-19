using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Diagnostics;
using System.Collections.Generic;

namespace EeveeIme {
  internal partial class PanelApp {
    // The TSF module only requests candidates while its language profile is selected.
    // The desktop helper retains the model and credentials outside client applications.
    readonly CancellationTokenSource stopPipes = new CancellationTokenSource();
    readonly SemaphoreSlim clients = new SemaphoreSlim(12,12);
    readonly SemaphoreSlim smart = new SemaphoreSlim(1,1);
    string pipeName;
    internal void StartIme(){
      pipeName="EeveeIme.2.1."+Process.GetCurrentProcess().SessionId;
      Task.Run(()=>AcceptRequests(stopPipes.Token));
    }
    void StopIme(){stopPipes.Cancel();}
    async Task AcceptRequests(CancellationToken stop){
      var access=new PipeSecurity();
      using(var identity=WindowsIdentity.GetCurrent()){
        access.SetAccessRuleProtection(true,false);
        access.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),PipeAccessRights.FullControl,AccessControlType.Deny));
        access.AddAccessRule(new PipeAccessRule(identity.User,PipeAccessRights.FullControl,AccessControlType.Allow));
      }
      while(!stop.IsCancellationRequested){
        NamedPipeServerStream stream=null;
        try{
          await clients.WaitAsync(stop).ConfigureAwait(false);
          stream=new NamedPipeServerStream(pipeName,PipeDirection.InOut,16,PipeTransmissionMode.Message,PipeOptions.Asynchronous,2048,4096,access);
          await stream.WaitForConnectionAsync(stop).ConfigureAwait(false);
          var channel=stream;
          _=Task.Run(()=>Answer(channel,stop));
          stream=null;
        }catch(OperationCanceledException){stream?.Dispose();break;}
         catch{stream?.Dispose();clients.Release();await Task.Delay(400).ConfigureAwait(false);}
      }
    }
    static string Clean(string t){
      return new string((t??"").Replace('\n',' ').Replace('\r',' ').Where(c=>!char.IsControl(c)).ToArray()).Trim();
    }
    async Task Answer(NamedPipeServerStream channel,CancellationToken stop){
      using(channel)
      using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop)){
        try{
          timeout.CancelAfter(1900);
          var bytes=new byte[2048];
          int n=await channel.ReadAsync(bytes,0,bytes.Length,timeout.Token).ConfigureAwait(false);
          if(n<6||n%2!=0||!channel.IsMessageComplete)return;
          var parts=Encoding.Unicode.GetString(bytes,0,n).Split('\t');
          if(parts.Length!=3||parts[0].Length!=1||parts[1].Length<1||parts[1].Length>78||parts[2].Length>260)return;
          if(parts[1].Any(c=>!(c>='a'&&c<='z'||c=='\'')))return;
          char op=parts[0][0];
          if(!"qQgGtT".Contains(op))return;
          bool full=char.IsUpper(op);op=char.ToLowerInvariant(op);
          timeout.CancelAfter(op=='q'?3500:55000);
          string response;
          try{response=await Candidates(op,full,parts[1],parts[2],timeout.Token).ConfigureAwait(false);}
          catch(OperationCanceledException){return;}
          catch{response="!\t请求失败，请打开 EEVEE 检查模型设置";}
          var reply=Encoding.Unicode.GetBytes(response);
          if(reply.Length<=4000)await channel.WriteAsync(reply,0,reply.Length,timeout.Token).ConfigureAwait(false);
        }catch{}finally{clients.Release();}
      }
    }
    async Task<string> Candidates(char op,bool full,string raw,string selected,CancellationToken ct){
      var snapshot=await Window.Dispatcher.InvokeAsync(()=>new{Words=memory.Snapshot(),Profile=profile,Quick=engine});
      var guesses=new List<string>();
      if(op=='q'||op=='g'||string.IsNullOrWhiteSpace(selected)){
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try{guesses=Lexicon.Guess(raw,"",full,snapshot.Words,snapshot.Quick,ct).Select(c=>Clean(c.Text)).Where(x=>x.Length>0&&x.Length<=260).ToList();}
        finally{gate.Release();}
      }
      if(op!='q'){
        if(snapshot.Profile.Provider<=1&&string.IsNullOrEmpty(snapshot.Profile.Secret))return "!\t请在 EEVEE 设置里连接模型";
        if(!await smart.WaitAsync(0,ct).ConfigureAwait(false))return "!\t模型正忙，稍后重试";
        try{
          if(op=='t'){
            string source=string.IsNullOrWhiteSpace(selected)?guesses.FirstOrDefault():selected;
            if(string.IsNullOrWhiteSpace(source))return "!\t请先选择候选";
            string translation=Clean(await service.Translate(snapshot.Profile,source,"中英互译",ct).ConfigureAwait(false));
            if(translation.Length>260)return "!\t译文过长，按 Ctrl + Alt + T 分段翻译";
            guesses=new List<string>{translation,source};
          }else{
            var more=await service.Expand(snapshot.Profile,raw,"",guesses.ToArray(),full,ct).ConfigureAwait(false);
            guesses=more.Concat(guesses).ToList();
          }
        }catch(Exception e){return "!\t"+Clean(ModelService.Error(e));}finally{smart.Release();}
      }
      var output=guesses.Select(Clean).Where(x=>x.Length>0&&x.Length<=260).Distinct().Take(3).ToArray();
      return output.Length==0?"!\t暂无候选，回车保留原文":"+\t"+string.Join("\t",output);
    }
  }
}
