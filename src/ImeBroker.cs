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
      pipeName="EeveeIme.2.2.1."+Process.GetCurrentProcess().SessionId;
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
    // A request owns its pipe until the result arrives. A new key, a changed focus,
    // or an explicit choice closes it so obsolete inference stops promptly.
    static async Task ObserveClose(NamedPipeServerStream channel,CancellationTokenSource request){
      try{await channel.ReadAsync(new byte[1],0,1,request.Token).ConfigureAwait(false);}
      catch{}
      try{request.Cancel();}catch(ObjectDisposedException){}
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
          if(parts.Length!=5||parts[0].Length!=1||parts[1].Length<1||parts[1].Length>78||parts[2].Length>260||parts[3].Length>144||parts[4].Length>120)return;
          if(parts[1].Any(c=>!(c>='a'&&c<='z'||c=='\'')))return;
          char op=parts[0][0];
          if(!"qQaAgGtT".Contains(op))return;
          bool full=char.IsUpper(op);op=char.ToLowerInvariant(op);
          timeout.CancelAfter(op=='q'?3500:55000);
          string response;
          if(op!='q')_=ObserveClose(channel,timeout);
          try{response=await Candidates(op,full,parts[1],parts[2],timeout.Token,parts[3],parts[4]).ConfigureAwait(false);}
          catch(OperationCanceledException){return;}
          catch{response="!\t请求失败，请打开 EEVEE 检查模型设置";}
          var reply=Encoding.Unicode.GetBytes(response);
          if(reply.Length<=4000)await channel.WriteAsync(reply,0,reply.Length,timeout.Token).ConfigureAwait(false);
        }catch{}finally{clients.Release();}
      }
    }
    internal static string CombineContext(string before,string last){
      before=Clean(before);last=Clean(last);
      if(before.Length==0)return last;
      if(last.Length==0||before.Contains(last))return before;
      if(last.EndsWith(before,StringComparison.Ordinal))return last;
      int overlap=Math.Min(last.Length,before.Length);
      while(overlap>0&&string.CompareOrdinal(last,last.Length-overlap,before,0,overlap)!=0)overlap--;
      string joined=last+(overlap==0?"\n":"")+before.Substring(overlap);
      if(joined.Length<=200)return joined;
      int offset=joined.Length-200;
      if(char.IsLowSurrogate(joined[offset]))offset++;
      return joined.Substring(offset);
    }
    async Task<string> Candidates(char op,bool full,string raw,string selected,CancellationToken ct,string before="",string last=""){
      // A cold start can receive its first key before ONNX finishes loading.
      for(int i=0;i<80&&!await Window.Dispatcher.InvokeAsync(()=>ready);i++)await Task.Delay(20,ct).ConfigureAwait(false);
      var snapshot=await Window.Dispatcher.InvokeAsync(()=>new{Words=memory.Snapshot(),Profile=profile,Quick=engine,UseContext=imeContext,Auto=imeAuto});
      string ctx=op=='t'||!snapshot.UseContext?"":CombineContext(before,last);
      bool local=op=='a'||op=='t';
      bool automatic=snapshot.Auto&&ModelService.Installed&&raw.Length>=(ctx.Length>0?2:3);
      if(op=='a'&&!automatic)return "!\t";
      var model=local?ModelProfile.Preset(3):snapshot.Profile;
      string source="快选";
      var guesses=new List<string>();
      if(op=='q'||op=='g'||string.IsNullOrWhiteSpace(selected)){
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try{
          guesses=Lexicon.Guess(raw,ctx,full,snapshot.Words,snapshot.Quick,ct).Select(c=>Clean(c.Text)).Where(x=>x.Length>0&&x.Length<=260).ToList();
          if((op=='a'||op=='g')&&!full&&snapshot.Quick!=null&&raw.Length>=5){
            var path=Lexicon.PhrasePath(raw,ctx,snapshot.Quick);
            if(path!=raw)guesses=snapshot.Quick.Decode(path,ctx,false,ct).Take(2).Concat(guesses).Distinct().ToList();
            var opening=Lexicon.OpeningPath(path);
            if(opening!=null&&opening!=path){
              var alternative=snapshot.Quick.Decode(opening,ctx,false,ct).FirstOrDefault();
              if(alternative!=null)guesses.Insert(0,alternative);
            }
            guesses=guesses.Select(Lexicon.RefineComparison).Distinct().ToList();
          }
        }
        finally{gate.Release();}
      }
      if(op!='q'){
        if(model.Provider<=1&&string.IsNullOrEmpty(model.Secret))return "!\t请在 EEVEE 设置里连接模型";
        if(model.Local()&&!ModelService.Installed)return "!\t未安装本机千问，请到面板选择翻译服务";
        await smart.WaitAsync(ct).ConfigureAwait(false);
        try{
          ct.ThrowIfCancellationRequested();
          source=model.Local()?"本机千问":model.Name();
          if(op=='t'){
            string original=string.IsNullOrWhiteSpace(selected)?guesses.FirstOrDefault():selected;
            if(string.IsNullOrWhiteSpace(original))return "!\t请先选择候选";
            string translation=Clean(await service.Translate(model,original,"中英互译",ct).ConfigureAwait(false));
            if(translation.Length>260)return "!\t译文过长，请在面板分段翻译";
            guesses=new List<string>{translation,original};
            source+="翻译";
          }else{
            var more=await service.Expand(model,raw,ctx,guesses.ToArray(),full,ct,true).ConfigureAwait(false);
            if(!full&&snapshot.Quick!=null){
              more=more.Select(Lexicon.RefineComparison).Where(s=>snapshot.Quick.Fits(raw,s)).ToList();
              if(more.Count==0)source="快选";
            }
            guesses=more.Concat(guesses).ToList();
            if(op=='a'&&snapshot.Words.ContainsKey(raw))guesses.Insert(0,snapshot.Words[raw]);
          }
        }catch(OperationCanceledException){throw;}
         catch(Exception e){return "!\t"+Clean(ModelService.Error(e));}finally{smart.Release();}
      }
      ct.ThrowIfCancellationRequested();
      if(ctx.Length>0)source+=before.Length>0?" · 已参考前文":" · 已参考上屏";
      var output=guesses.Select(Clean).Where(x=>x.Length>0&&x.Length<=260).Distinct().Take(3).ToArray();
      return output.Length==0?"!\t暂无候选，回车保留原文":(op=='q'&&automatic?"*\t":"+\t")+source+"\t"+string.Join("\t",output);
    }
  }
}
