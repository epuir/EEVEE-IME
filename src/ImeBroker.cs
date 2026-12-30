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
  internal static partial class Writing {
    internal const string ApiFocusTag="iA4+",DeepFocusTag="iD4+";
    internal static bool FocusedShot(string wire)=>wire.StartsWith(ApiFocusTag+"\t",StringComparison.Ordinal)||
      wire.StartsWith(DeepFocusTag+"\t",StringComparison.Ordinal);
    internal const string ApiShotTag="iA+",ApiShotHeader=ApiShotTag+"\t",ApiEnvelope="i~A\t";
    internal const string SessionEnvelope="i~M\t";
    internal static bool UnwrapProvider(ref string wire,ModelProfile recipient,out bool api)=>
      UnwrapProvider(ref wire,recipient,out api,out _);
    internal static bool UnwrapProvider(ref string wire,ModelProfile recipient,out bool api,out bool bound){
      bound=wire.StartsWith(SessionEnvelope,StringComparison.Ordinal);
      if(bound){
        api=true;
        if(recipient==null||!recipient.Configured)return false;
        string header=SessionEnvelope+recipient.Session+"\t";
        if(!wire.StartsWith(header,StringComparison.Ordinal)||wire.Length<=header.Length)return false;
        wire=wire.Substring(header.Length);
        return !wire.StartsWith(ApiEnvelope,StringComparison.Ordinal)&&!wire.StartsWith(SessionEnvelope,StringComparison.Ordinal);
      }
      api=wire.StartsWith(ApiEnvelope,StringComparison.Ordinal);
      if(!api)return true;
      if(recipient==null||recipient.Codex()||!recipient.Configured)return false;
      string prefix=ApiEnvelope+recipient.Name()+"\t"+recipient.Session+"\t";
      if(!wire.StartsWith(prefix,StringComparison.Ordinal)||wire.Length<=prefix.Length)return false;
      wire=wire.Substring(prefix.Length);
      return !wire.StartsWith(ApiEnvelope,StringComparison.Ordinal)&&!wire.StartsWith(SessionEnvelope,StringComparison.Ordinal);
    }
    internal static bool UnwrapThinking(ref string message,ModelProfile recipient,bool bound,out Thinking? value){
      value=null;
      if(!message.StartsWith("i~T",StringComparison.Ordinal))return true;
      if(!bound||!recipient.Has(ModelFeatures.TextThinking)||recipient.SupportsEffortPicker||
         message.Length<8||message[3]<'0'||message[3]>'3'||message[4]!='\t'||message[5]!='i')return false;
      value=(Thinking)(message[3]-'0');
      message=message.Substring(5);
      return true;
    }
    internal const string DeepSeekShotTag="iD+",DeepSeekShotHeader=DeepSeekShotTag+"\t";
    // The wire format distinguishes old dedicated screenshot grants from a
    // normal API grant. It never chooses the model that reads the pixels.
    internal static bool ShotRecipient(ModelProfile profile,bool deepShot,bool apiShot=false)=>
      deepShot?!profile.Codex()&&!profile.UsesApiScreenshot:apiShot?profile.SupportsPictures&&profile.UsesApiScreenshot:profile.Codex();
    // i3 and iD+ carry a field and a verified source, even without a chat
    // envelope. The P marker only negotiates the card's payload capacity.
    internal static void RequestChoices(Discussion card,bool paged,bool wideStream,bool nested,bool plainCard){
      if(card==null)return;
      card.PlainCard=plainCard;
      if(plainCard)card.CanChoose=card.CanDescribe=true;
      card.PagedChoices=card.Force||paged&&(wideStream||nested||plainCard);
    }
    internal static bool ScopedCommand(string message)=>
      message.StartsWith("i3\t",StringComparison.Ordinal)||message.StartsWith("i3+\t",StringComparison.Ordinal)||
      FocusedShot(message)||message.StartsWith("i4+\t",StringComparison.Ordinal)||message.StartsWith(DeepSeekShotHeader,StringComparison.Ordinal)||message.StartsWith(ApiShotHeader,StringComparison.Ordinal);
  }
  // The script-choice envelope and its inner command must agree on the
  // negotiated transport. X/Y and F/G require a streaming client.
  internal static class ScriptWire {
    internal static bool Console(char op)=>op=='z'||op=='y';
    internal static bool Effects(char op)=>op=='F'||op=='G';
    internal static bool Progress(char op)=>Effects(op)||op=='X'||op=='Y';
    internal static bool Extended(char op,bool stream)=>op=='V'||op=='W'||stream&&Progress(op);
  }
  internal partial class PanelApp {
    // The TSF module only requests candidates while its language profile is selected.
    // The desktop helper retains the model and credentials outside client applications.
    readonly CancellationTokenSource stopPipes = new CancellationTokenSource();
    readonly SemaphoreSlim clients = new SemaphoreSlim(12,12);
    readonly SemaphoreSlim smart = new SemaphoreSlim(1,1);
    internal const int ReplyUnits=8192;
    internal const int TerminalReplyUnits=32768;
    internal static bool UnwrapTerminal(ref string message)=>UnwrapTerminal(ref message,out _,out _);
    internal static bool UnwrapTerminal(ref string message,out bool programs,out bool largePreview)=>
      UnwrapTerminal(ref message,out programs,out largePreview,out _);
    internal static bool UnwrapTerminal(ref string message,out bool programs,out bool largePreview,out bool team)=>
      UnwrapTerminal(ref message,out programs,out largePreview,out team,out _);
    internal static bool UnwrapTerminal(ref string message,out bool programs,out bool largePreview,out bool team,out bool effects){
      programs=largePreview=team=effects=false;
      int i=message.StartsWith("i~",StringComparison.Ordinal)?2:1;
      if(message.Length<=i+1||message[0]!='i'||message[i+1]!='\t')return false;
      effects=i==2&&ScriptWire.Effects(message[i]);
      team=i==2&&ScriptWire.Progress(message[i]);
      largePreview=ScriptWire.Extended(message[i],i==2);
      if(!largePreview&&!"puPU".Contains(message[i]))return false;
      programs=largePreview||message[i]=='P'||message[i]=='U';
      message=message.Substring(0,i)+("pPVXF".Contains(message[i])?"k":"m")+message.Substring(i+1);
      return true;
    }
    // Optional terminal status messages are display-only. A worker never
    // writes directly to the pipe, even if several parts finish together.
    internal static byte[] TeamFrame(string text)=>TerminalCommand.SingleLine(text,32)?
      Encoding.Unicode.GetBytes("~\tteam\t"+text):null;
    // Large V/W requests still have the sliding clock if progress negotiation
    // fails. Only X/Y or F/G may write intermediate status messages.
    internal static int ScriptPipeMs(bool configured,bool terminal,bool large,bool effort,bool console)=>
      configured&&(terminal&&large&&effort||console)?ModelFailure.TerminalCapMs+60000:300000;
    // z/y add long JavaScript cards to the existing k/m transports. A
    // reported capability alone never identifies a Cocos process or field.
    internal static bool UnwrapConsole(ref string message){
      int i=message.StartsWith("i~",StringComparison.Ordinal)?2:1;
      if(message.Length<=i+1||message[0]!='i'||message[i+1]!='\t'||!ScriptWire.Console(message[i]))return false;
      message=message.Substring(0,i)+(message[i]=='z'?"k":"m")+message.Substring(i+1);
      return true;
    }
    // The current turn is the authorization root. An optional final field
    // contains only fixed-width turn/index handles, never caller-supplied URLs.
    const string InvalidPageSelection="!\t所选网页不可用，请回到网址候选重新勾选";
    internal string OpenPageRequest(string message,string appName,string owner){
      const int header=3+32;
      if(message==null||message.Length<header||message.Length>header+2+5*36||
         !(message.StartsWith("iw\t",StringComparison.Ordinal)||message.StartsWith("iZ\t",StringComparison.Ordinal)))
        return InvalidPageSelection;
      var id=message.Substring(3,32);
      if(!Guid.TryParseExact(id,"N",out _))return InvalidPageSelection;
      bool stitch=message[1]=='Z';
      string selection=null;
      if(message.Length>header){
        if(message[header]!='\t')return InvalidPageSelection;
        // ChosenPages validates every handle, including its original row index.
        selection=message.Substring(header+1);
        if(!PageCandidate.ValidSelection(selection,5,stitch?2:1))return InvalidPageSelection;
      }
      return stitch?StartStitch(id,appName,owner,selection):StartPage(id,appName,owner,selection);
    }
    internal static string FitReply(string result,bool wide,bool console=false,bool terminal=false,bool managed=false,bool scriptChoices=false,bool effectChoices=false){
      if(result.StartsWith(TerminalSubmission.EffectWire,StringComparison.Ordinal))
        return wide&&terminal&&managed&&effectChoices&&result.Length<=TerminalSubmission.EffectLimit?
          result:"!\t当前输入组件无法接收特效候选，请重开指令框";
      bool script=result.StartsWith(CocosConsole.Wire,StringComparison.Ordinal);
      if(script&&!console)return "!\t当前输入组件不支持 JS 候选，请关闭指令框后重试";
      if(terminal&&wide&&(result.StartsWith("+\t",StringComparison.Ordinal)||result.StartsWith("+@\t",StringComparison.Ordinal)||
                          result.StartsWith("!E\tR\t",StringComparison.Ordinal))){
        var parts=result.Split(new[]{'\t'},4);
        bool valid=parts.Length==2&&parts[0]=="+"||parts.Length==4&&
          (parts[0]=="+@"&&Guid.TryParseExact(parts[1],"N",out _)&&parts[2].Length<=64||
           parts[0]=="!E"&&parts[1]=="R"&&TerminalCommand.SingleLine(parts[2],512));
        int max=managed?TerminalCommand.Limit:DirectCommandLimit;
        return valid&&result.Length<=max+768&&TerminalCommand.SingleLine(parts[parts.Length-1],max)?
          result:"!\t命令格式或长度超出预览范围，未截断";
      }
      bool extended=console&&(script||result.StartsWith("!E\tR\t",StringComparison.Ordinal));
      if(result.Length<=(script&&scriptChoices?CocosConsole.ChoiceUnits:extended?CocosConsole.ReplyUnits:wide?ReplyUnits:2048))return result;
      return wide?"!\t结果超出预览容量，未截断，请转聊天":"!\t当前窗口仍使用旧版输入法，未截断。请关闭指令框后重试";
    }
    string pipeName;
    // A local user may reopen a specific saved turn after upgrading. The
    // launcher transmits an opaque ID and receives only a status, never text.
    internal static int ResumeSavedTurn(string id){
      if(!Guid.TryParseExact(id,"N",out _))return 2;
      return PrimaryRequest("EeveeIme.2.2.1."+Process.GetCurrentProcess().SessionId,"ir\t"+id,Discussion.Opened,3000);
    }
    internal static int ForwardTerminalLogin()=>PrimaryRequest(TaskPipe(),TerminalLoginLink.Argument,"ok",15000);
    static int PrimaryRequest(string name,string request,string expected,int connectMs){
      try{
        using(var pipe=new NamedPipeClientStream(".",name,
          PipeDirection.InOut,PipeOptions.Asynchronous,TokenImpersonationLevel.Identification)){
          pipe.Connect(connectMs);
          if(!AppScope.GetNamedPipeServerProcessId(pipe.SafePipeHandle,out var pid)||!AppScope.SameProgram(pid))return 3;
          var data=Encoding.Unicode.GetBytes(request);
          pipe.Write(data,0,data.Length);
          var buffer=new byte[512];
          var read=pipe.ReadAsync(buffer,0,buffer.Length);
          if(!read.Wait(10000))return 4;
          return Encoding.Unicode.GetString(buffer,0,read.Result)==expected?0:5;
        }
      }catch{return 6;}
    }
    EventWaitHandle effectCapability,teamCapability,longReplyCapability,pagedCapability,scriptCapability,toolCardCapability;
    internal void StartIme(){
      // The marker advertises only the wire format for this broker PID.
      // Older clients keep V/W, and a new client can still use an old broker.
      try{effectCapability=new EventWaitHandle(false,EventResetMode.ManualReset,@"Local\EEVEE.EffectChoices."+Process.GetCurrentProcess().Id);}
      catch(UnauthorizedAccessException){}
      catch(WaitHandleCannotBeOpenedException){}
      catch(IOException){}
      try{teamCapability=new EventWaitHandle(false,EventResetMode.ManualReset,@"Local\EEVEE.TeamProgress."+Process.GetCurrentProcess().Id);}
      catch(UnauthorizedAccessException){}
      catch(WaitHandleCannotBeOpenedException){}
      catch(IOException){}
      try{longReplyCapability=new EventWaitHandle(false,EventResetMode.ManualReset,LongReply.Marker+Process.GetCurrentProcess().Id);}
      catch(UnauthorizedAccessException){}
      catch(WaitHandleCannotBeOpenedException){}
      catch(IOException){}
      try{pagedCapability=new EventWaitHandle(false,EventResetMode.ManualReset,LongReply.PagedMarker+Process.GetCurrentProcess().Id);}
      catch(UnauthorizedAccessException){}
      catch(WaitHandleCannotBeOpenedException){}
      catch(IOException){}
      try{scriptCapability=new EventWaitHandle(false,EventResetMode.ManualReset,LongReply.ScriptMarker+Process.GetCurrentProcess().Id);}
      catch(UnauthorizedAccessException){}
      catch(WaitHandleCannotBeOpenedException){}
      catch(IOException){}
      try{toolCardCapability=new EventWaitHandle(false,EventResetMode.ManualReset,LongReply.ToolMarker+Process.GetCurrentProcess().Id);}
      catch(UnauthorizedAccessException){}
      catch(WaitHandleCannotBeOpenedException){}
      catch(IOException){}
      pipeName="EeveeIme.2.2.1."+Process.GetCurrentProcess().SessionId;
#if CHECK
      pipeName+=".test";
#endif
      Task.Run(()=>AcceptRequests(stopPipes.Token));
    }
    void StopIme(){stopPipes.Cancel();effectCapability?.Dispose();teamCapability?.Dispose();longReplyCapability?.Dispose();pagedCapability?.Dispose();scriptCapability?.Dispose();toolCardCapability?.Dispose();}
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
          stream=new NamedPipeServerStream(pipeName,PipeDirection.InOut,16,PipeTransmissionMode.Message,PipeOptions.Asynchronous,
            LongReply.MaxPacket*sizeof(char),Math.Max(CocosConsole.ReplyUnits,TerminalSubmission.MaxPacket)*sizeof(char),access);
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
    static async Task ObserveClose(NamedPipeServerStream channel,CancellationTokenSource request,Action disconnected=null){
      try{await channel.ReadAsync(new byte[1],0,1,request.Token).ConfigureAwait(false);}
      catch(OperationCanceledException){return;}
      catch(ObjectDisposedException){return;}
      catch(IOException){}
      if(request.IsCancellationRequested)return;
      disconnected?.Invoke();
      try{request.Cancel();}catch(ObjectDisposedException){}
    }
    // The generation deadline may have expired. Allow only a short independent
    // write of a local diagnostic, never another generation or command.
    internal static async Task RejectCommand(NamedPipeServerStream pipe,string reason,CancellationToken stop){
      if(stop.IsCancellationRequested||!pipe.IsConnected)return;
      using(var delivery=CancellationTokenSource.CreateLinkedTokenSource(stop)){
        delivery.CancelAfter(1000);
        try{
          var frame=Encoding.Unicode.GetBytes("!\t"+BrokerFailure.Notice(reason));
          await pipe.WriteAsync(frame,0,frame.Length,delivery.Token).ConfigureAwait(false);
        }catch(Exception e)when(e is IOException||e is InvalidOperationException||e is OperationCanceledException){
          BrokerLog.Write("error-undelivered",e);
        }
      }
    }
    async Task Answer(NamedPipeServerStream channel,CancellationToken stop){
      using(channel)
      using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop)){
        IDisposable command=null;
        bool sent=false;
        int detached=0;
        var stage=BrokerFailure.Stage.Request;
        // Only constant component names enter the journal, never request data.
        string invalidPart="header",invalidReason="指令类型无法识别，请重新打开指令框";
        void Invalid(string part,string reason){invalidPart=part;invalidReason=reason;}
        try{
          timeout.CancelAfter(1900);
          var bytes=new byte[2048];
          int n=await channel.ReadAsync(bytes,0,bytes.Length,timeout.Token).ConfigureAwait(false);
          if(n>=2&&!channel.IsMessageComplete&&"aApPrRgGvVi".Contains((char)bytes[0])){
            int capacity=bytes[0]=='i'&&bytes[1]==0?LongReply.MaxPacket*sizeof(char):65536;
            Array.Resize(ref bytes,capacity);
            while(!channel.IsMessageComplete&&n<bytes.Length){
              int got=await channel.ReadAsync(bytes,n,bytes.Length-n,timeout.Token).ConfigureAwait(false);
              if(got==0)return;
              n+=got;
            }
          }
          if(n<6||n%2!=0||!channel.IsMessageComplete)return;
          var message=Encoding.Unicode.GetString(bytes,0,n);
          var recipient=profile;
          if(!Writing.UnwrapProvider(ref message,recipient,out var api,out var bound)){
            var warning=Encoding.Unicode.GetBytes("!\t模型已切换，请重新打开指令");
            await channel.WriteAsync(warning,0,warning.Length,timeout.Token).ConfigureAwait(false);
            return;
          }
          // Only a session-bound suggestion can use the approved image reader.
          // Direct searches and subsequent clicks never enter the model path.
          if(message.StartsWith("iB\t",StringComparison.Ordinal)){
            using var lease=Commands.Enter();
            if(lease==null)return;
            timeout.CancelAfter(bound?49000:23000);
            _=ObserveClose(channel,timeout);
            var card=await StickerRequest(AppScope.CallerId(channel),message,bound?recipient:null,timeout.Token).ConfigureAwait(false);
            await channel.WriteAsync(card,0,card.Length,timeout.Token).ConfigureAwait(false);
            return;
          }
          if(message.Length>Writing.PacketLimit&&!LongReply.HasPrefix(message,0)&&
             !((message.StartsWith("i~E",StringComparison.Ordinal)||bound&&(message.StartsWith("i~T",StringComparison.Ordinal)||message.StartsWith("i~R",StringComparison.Ordinal)))&&LongReply.HasPrefix(message,5)))return;
          // A chat transfer has an exact turn ID, while --task includes a verb.
          if(message.StartsWith("it\t",StringComparison.Ordinal)&&
             !(message.Length>=35&&Guid.TryParseExact(message.Substring(3,32),"N",out _)&&
               (message.Length==35||message.IndexOf("\t@pics:",StringComparison.Ordinal)==35))){
            timeout.CancelAfter(8000);
            await AnswerTask(channel,message.Substring(3),timeout.Token).ConfigureAwait(false);
            return;
          }
          if(message==TerminalLoginLink.Argument){
            // The IME may already own the desktop process before Explorer
            // opens the Startup shortcut. No task ID or command is accepted.
            if(!AppScope.SameProgram(AppScope.CallerId(channel)))return;
            QueueTerminalLogin();
            var ack=Encoding.Unicode.GetBytes("ok");
            await channel.WriteAsync(ack,0,ack.Length,timeout.Token).ConfigureAwait(false);
            return;
          }
          if(message=="settings"){
            await Window.Dispatcher.InvokeAsync(OpenSettings);
            var ack=Encoding.Unicode.GetBytes("ok");
            await channel.WriteAsync(ack,0,ack.Length,timeout.Token).ConfigureAwait(false);
            return;
          }
          if(message.StartsWith("iR\t",StringComparison.Ordinal)){
            timeout.CancelAfter(8200);
            _=ObserveClose(channel,timeout);
            var previewReply=await CaptureTerminalPreview(AppScope.CallerId(channel),message,timeout.Token).ConfigureAwait(false);
            var packet=Encoding.Unicode.GetBytes(previewReply);
            await channel.WriteAsync(packet,0,packet.Length,timeout.Token).ConfigureAwait(false);
            return;
          }
          if(message.StartsWith("ir\t",StringComparison.Ordinal)){
            if(!Guid.TryParseExact(message.Substring(3),"N",out _)||!AppScope.SameProgram(AppScope.CallerId(channel)))return;
            timeout.CancelAfter(9000);
            var ack=Encoding.Unicode.GetBytes(await ResumeDiscussion(message.Substring(3),timeout.Token).ConfigureAwait(false));
            await channel.WriteAsync(ack,0,ack.Length,timeout.Token).ConfigureAwait(false);
            return;
          }
          if(message.Length>=37&&message.Length<=40&&message.StartsWith("ic\t",StringComparison.Ordinal)&&
             Guid.TryParseExact(message.Substring(3,32),"N",out _)){
            var pid=AppScope.CallerId(channel);
            if(pid!=0)sites.Receipt(pid.ToString(),message);
            return;
          }
          if(message.StartsWith("iw\t",StringComparison.Ordinal)||message.StartsWith("iZ\t",StringComparison.Ordinal)){
            var pid=AppScope.CallerId(channel);
            if(pid==0)return;
            var pageApp=AppScope.FromProcess(pid);
            var result=await Window.Dispatcher.InvokeAsync(()=>recipient==profile?OpenPageRequest(message,pageApp,pid.ToString()):"!\t模型已切换，请重新查询",
              System.Windows.Threading.DispatcherPriority.Normal,timeout.Token);
            var ack=Encoding.Unicode.GetBytes(result);
            await channel.WriteAsync(ack,0,ack.Length,timeout.Token).ConfigureAwait(false);
            return;
          }
          if(message.StartsWith("it\t",StringComparison.Ordinal)){
            var pid=AppScope.CallerId(channel);
            if(pid==0)return;
            var originApp=AppScope.FromProcess(pid);
            timeout.CancelAfter(15000);
            var id=message.Substring(3,32);
            var previous=taskBook.Dialogues.Transfer(taskBook.ForTurn(originApp,id),pid.ToString(),originApp,id);
            string opened;
            try{
              if(previous!=null){
                previous.Recipient=recipient;
                if(recipient.ShowSummary)previous.Summary=RecallSummary(recipient,id);
              }
              if(previous!=null&&message.Length>35){
                if(previous.Navigation||!recipient.SupportsPictures)throw new InvalidOperationException("当前聊天不支持附件");
                previous.Pictures=DraftPictures.Read(pid,message.Substring(36),timeout.Token);
              }
              opened=await OpenChat(previous,timeout.Token).ConfigureAwait(false);
            }catch(InvalidOperationException e){opened="!\t"+e.Message;}
            var ack=Encoding.Unicode.GetBytes(opened);
            await channel.WriteAsync(ack,0,ack.Length,timeout.Token).ConfigureAwait(false);
            return;
          }
          // This scope includes target detection, generation, review and pipe
          // delivery. An update must not retire the broker between any two.
          if(message.StartsWith("i",StringComparison.Ordinal)){
            command=Commands.Enter();
            if(command==null){
              await RejectCommand(channel,"输入法正在更新，请重新打开指令",stop).ConfigureAwait(false);
              return;
            }
          }
          if(!Writing.UnwrapThinking(ref message,recipient,bound,out var requestedThinking)||
             !ReasoningPolicy.Unwrap(ref message,out var requestedEffort)||(requestedThinking.HasValue&&requestedEffort.HasValue)||
             !ReasoningPolicy.UnwrapCatalog(ref message,recipient,bound,ref requestedThinking,ref requestedEffort)){
            Invalid("effort","思考强度设置无效，请重新选择");return;
          }
          if(!LongReply.Unwrap(ref message,out var longText,out var paged,out var scriptChoices,out var toolCards)||toolCards&&!bound){
            Invalid("choices","候选格式与后台不兼容或指令过长，请检查输入法版本和指令长度");return;
          }
          if(!NestedCommand.Unwrap(ref message,out var nested)){
            Invalid("nested","子指令或选区格式无效，请重新选择");return;
          }
          // Only k clients can read a long single-command preview. An old
          // core can still be loaded while a floating card keeps it busy.
          bool terminalClient=UnwrapTerminal(ref message,out var supportsPrograms,out var largePreview,out var teamClient,out var effectClient);
          if(requestedEffort.HasValue&&!recipient.SupportsEffortPicker){
            Invalid("model","当前模型已切换，请重新打开指令框");return;
          }
          if(teamClient&&!requestedEffort.HasValue&&!api){
            Invalid("binding","终端指令格式不完整，缺少模型信息，请重新打开指令框");return;
          }
          bool jsClient=UnwrapConsole(ref message);
          if(!FieldEdit.Unwrap(ref message,out var snapshot)){
            Invalid("edit","待编辑的原文信息不完整，请重新选择");return;
          }
          bool wideStream=message.StartsWith("i~k\t",StringComparison.Ordinal);
          bool wide=wideStream||message.StartsWith("ik\t",StringComparison.Ordinal);
          bool streamLinks=wideStream||message.StartsWith("i~j\t",StringComparison.Ordinal);
          bool fieldStatus=streamLinks||message.StartsWith("i~h\t",StringComparison.Ordinal);
          bool streamCommand=fieldStatus||message.StartsWith("i~e\t",StringComparison.Ordinal);
          if(wide||fieldStatus||message.StartsWith("ih\t",StringComparison.Ordinal)||message.StartsWith("ij\t",StringComparison.Ordinal))
            message="ie\t"+message.Substring(fieldStatus?4:3);
          else if(streamCommand)message=message.Remove(1,1);
          bool supportsChat=Discussion.Unwrap(ref message,out var chat);
          if(streamCommand&&chat!=null)chat.StreamChoices=true;
          bool plainCard=!supportsChat&&nested==null&&chat!=null;
          Writing.RequestChoices(chat,paged,wideStream,nested!=null,plainCard);
          if(chat!=null){chat.ScriptChoices=scriptChoices&&wideStream;chat.InteractiveApi=api;chat.Recipient=recipient;}
          bool positioned=Writing.FocusedShot(message)||message.StartsWith("i4+\t",StringComparison.Ordinal);
          bool deepShot=message.StartsWith(Writing.DeepFocusTag+"\t",StringComparison.Ordinal)||message.StartsWith(Writing.DeepSeekShotHeader,StringComparison.Ordinal);
          bool apiShot=message.StartsWith(Writing.ApiFocusTag+"\t",StringComparison.Ordinal)||message.StartsWith(Writing.ApiShotHeader,StringComparison.Ordinal);
          if((apiShot||Writing.FocusedShot(message))&&!api){
            Invalid("picture-model","截图缺少对应模型信息，请重新打开指令框");return;
          }
          bool scoped=Writing.ScopedCommand(message);
          if(requestedEffort.HasValue||requestedThinking.HasValue){
            if(!scoped||chat==null||!supportsChat&&nested==null){
              Invalid("effort-field","指令缺少有效的输入框信息，请重新打开指令框");return;
            }
            chat.TextThinkingChoice=requestedThinking;
          }
          if(requestedEffort.HasValue){
            chat.EffortChoice=requestedEffort;
            chat.EffortStatus=level=>{
              timeout.Token.ThrowIfCancellationRequested();
              var packet=Encoding.Unicode.GetBytes("~\teffort\t"+(ReasoningPolicy.Dynamic(recipient)?
                ((char)('A'+ReasoningPolicy.Index(recipient,level))).ToString():level.ToString()));
              channel.Write(packet,0,packet.Length);
            };
          }
          bool dialogue=scoped||message.StartsWith("i2\t",StringComparison.Ordinal)||message.StartsWith("i2+\t",StringComparison.Ordinal);
          bool illustrated=apiShot||deepShot||positioned||message.StartsWith("i+\t",StringComparison.Ordinal)||message.StartsWith("i2+\t",StringComparison.Ordinal)||message.StartsWith("i3+\t",StringComparison.Ordinal);
          if(supportsChat&&!scoped){
            Invalid("field","指令缺少输入框信息，请重新打开指令框");return;
          }
          if(dialogue||illustrated||message.StartsWith("i\t",StringComparison.Ordinal)){
            timeout.CancelAfter(api||requestedEffort.HasValue||longText?300000:deepShot?190000:106000);
            _=ObserveClose(channel,timeout,()=>Interlocked.Exchange(ref detached,1));
            stage=BrokerFailure.Stage.Target;
            WindowShot origin=null;
            var fields=message.Split('\t');
            int at=scoped?6:dialogue?5:4;
            int expected=at+(illustrated||scoped?2:0)+(positioned?1:0);
            bool interactive=scoped&&supportsChat&&(api||requestedEffort.HasValue)&&nested==null;
            if(!TerminalContext.Parse(fields,expected,out var terminalMode,out var manual,out var terminalSnapshot)||
               !interactive&&(manual||terminalMode.HasValue)){
              Invalid("fields","指令字段或附加信息格式无效，请重新打开指令框");return;
            }
            string parent=dialogue?fields[4]:"";
            if(!Discussion.ReadParent(ref parent,chat)){
              Invalid("parent","上一次回复或所选候选的信息无效，请重新选择");return;
            }
            var caller=AppScope.CallerId(channel);
            FieldKind kind=FieldKind.Text;
            if(scoped&&!CommandField.Scope(fields[5],out kind)){
              Invalid("purpose","无法识别原输入框类型，请重新打开指令框");return;
            }
#if CHECK
            // Only the in-process pipe fixture substitutes a synthetic TSF field.
            var fixture=caller==Process.GetCurrentProcess().Id?TestPipeOrigin:null;
            if(fixture!=null)origin=fixture;
            else
#endif
            if(illustrated||scoped){
              origin=WindowShot.BindWriting(caller,fields[at],fields[at+1]);
              if(origin==null)kind=FieldKind.Protected;
              else{
                if(positioned)origin.SetSelection(fields[at+2]);
                kind=await origin.Field(kind,timeout.Token).ConfigureAwait(false);
              }
            }
            if(manual){
              stage=BrokerFailure.Stage.Capture;
              try{
                if(!recipient.SupportsPictures||kind==FieldKind.Address||kind==FieldKind.Protected)
                  throw new InvalidOperationException("地址栏、受保护输入框或当前模型不支持图片，未发送");
                chat.Pictures=DraftPictures.Read(caller,fields[expected],timeout.Token);
              }catch(InvalidOperationException e){
                var failure=Encoding.Unicode.GetBytes("!\t"+e.Message);
                await channel.WriteAsync(failure,0,failure.Length,timeout.Token).ConfigureAwait(false);
                sent=true;
                return;
              }
            }
            if((fieldStatus||nested!=null)&&kind==FieldKind.Address){
              // Inform the new native card before the model runs. Older
              // streaming clients only understand candidate packets.
              var addressStatus=Encoding.Unicode.GetBytes("~\taddress");
              await channel.WriteAsync(addressStatus,0,addressStatus.Length,timeout.Token).ConfigureAwait(false);
              if(streamLinks&&chat!=null)chat.Progress=(wire,rows)=>{
                timeout.Token.ThrowIfCancellationRequested();
                var packet=Encoding.Unicode.GetBytes("~\t"+wire);
                channel.Write(packet,0,packet.Length);
              };
            }
            var appName=AppScope.FromProcess(caller);
#if CHECK
            if(fixture!=null)appName=fixture.EditorTarget.App;
#endif
            bool terminalHost=TerminalCommand.Host(appName,kind)!=null;
            terminalClient=terminalClient&&nested==null&&scoped&&terminalHost;
            var submission=terminalClient?new TerminalSubmission{LargePreview=largePreview,Interactive=interactive,EffectChoices=effectClient&&interactive&&wideStream}:null;
            Action endProgress=null;
            bool reports=terminalClient&&teamClient&&(recipient.ContextEnabled||effectClient);
            jsClient=jsClient&&CocosFocus.IsApp(appName)&&kind==FieldKind.Text&&origin?.CocosConsole!=false;
            // Leave time for validation and delivery after the generation cap.
            if(terminalClient||jsClient&&recipient.Configured){
              int pipeMs=ScriptPipeMs(recipient.Configured,terminalClient,largePreview,api||requestedEffort.HasValue,jsClient);
              var clock=Stopwatch.StartNew();
              timeout.CancelAfter(pipeMs);
              if(submission!=null)submission.RemainingMs=()=>pipeMs-(int)clock.ElapsedMilliseconds-5000;
            }
            if(reports){
              var gate=new object();
              long next=0;
              string phase=null;
              var elapsed=Stopwatch.StartNew();
              var token=timeout.Token;
              endProgress=()=>{lock(gate)submission.TeamProgress=null;};
              submission.TeamProgress=text=>{
                lock(gate){
                  token.ThrowIfCancellationRequested();
                  if(submission.TeamProgress==null)return;
                  var packet=TeamFrame(text);
                  if(packet==null)return;
                  // Throttle repeated counts, never the start of a stage.
                  var stepName=text.Split(' ')[0];
                  if(stepName==phase&&elapsed.ElapsedMilliseconds<next)return;
                  phase=stepName;
                  next=elapsed.ElapsedMilliseconds+120;
                  try{channel.WriteAsync(packet,0,packet.Length,token).GetAwaiter().GetResult();}
                  catch(IOException){timeout.Cancel();throw new OperationCanceledException(token);}
                }
              };
            }
            if(chat!=null&&!chat.Force)chat.Anchor=origin?.Placement();
            message="i\t"+string.Join("\t",fields,1,3);
            bool ToolCurrent()=>!closing&&profile==recipient&&origin!=null&&origin.CurrentForWriting();
            var toolSession=toolCards&&interactive&&wideStream&&!manual&&!jsClient&&parent.Length==0&&
              CommandToolSession.Allowed(appName,kind)?CreateToolSession(ToolCurrent):null;
            string result;
            stage=BrokerFailure.Stage.Generate;
            try{
              result=scoped&&origin==null?"!\t提交前未能核对原窗口，请回到原输入框重试":
                kind==FieldKind.Protected?"!\t输入框已变化或受保护，未发送":
                illustrated&&(profile!=recipient||!(bound?apiShot&&recipient.SupportsPictures:Writing.ShotRecipient(recipient,deepShot,apiShot)))?"!\t截图服务已切换，请重新打开指令":
                await GenerateCommand(new WritingRequest{Message=message,Shot=illustrated?origin:null,AppName=appName,ExpectedProvider=recipient,ToolSession=toolSession,
                  Parent=parent,Owner=dialogue?caller.ToString():null,Field=kind,FieldKey=scoped?origin?.DialogueField:null,Chat=chat,
                  JsClient=jsClient,ConsoleFocus=origin?.CocosConsole,NativeText=true,Nested=nested,TerminalClient=terminalClient,Submission=submission,LongText=longText,
                  TerminalOrigin=interactive&&recipient.ContextEnabled&&terminalHost?origin:null,TerminalMode=terminalMode,TerminalSnapshot=terminalSnapshot,
                  SheetOrigin=interactive&&recipient.ContextEnabled&&SheetCommand.Host(appName)?origin:null,
                  EditorOrigin=interactive&&recipient.ContextEnabled?origin:null,
                  AllowSites=kind==FieldKind.Address&&origin?.SiteWindow==true,
                  Edit=FieldEdit.For(snapshot,kind,imeContext&&supportsChat&&scoped&&recipient.ContextEnabled)},timeout.Token).ConfigureAwait(false);
            }finally{endProgress?.Invoke();}
            stage=BrokerFailure.Stage.Preview;
            if(chat!=null)chat.EffortStatus=null;
            if(result==CommandToolSession.ImagesReady&&toolSession?.Images!=null){
              var owner=caller+"/"+fields[at]+"/"+fields[at+1];
              var frame=await StickerAction(owner,"find",null,toolSession.Images,toolSession.Current,timeout.Token).ConfigureAwait(false);
              stage=BrokerFailure.Stage.Reply;
              sent=true; // A second, scalar diagnostic must never follow a binary frame.
              await channel.WriteAsync(frame,0,frame.Length,timeout.Token).ConfigureAwait(false);
              return;
            }
            if(nested==null)result=await DeliverChat(chat,result,timeout.Token,supportsChat).ConfigureAwait(false);
            stage=BrokerFailure.Stage.Reply;
            if(streamCommand&&chat?.Refill!=null&&result.Length<=(chat.PagedChoices?CommandChoice.PacketUnits:CommandChoice.LegacyUnits)){
              var first=Encoding.Unicode.GetBytes("~\t"+result);
              await channel.WriteAsync(first,0,first.Length,timeout.Token).ConfigureAwait(false);
              // ObserveClose cancels the optional request on commit, edit or Esc.
              result=await chat.MoreChoices(timeout.Token).ConfigureAwait(false)??".";
            }
            if((longText||nested!=null)&&result.Length>ReplyUnits){
              int bodyAt=LongReply.BodyStart(result,nested!=null);
              if(bodyAt>=0){
                if(!longText||result.Length-bodyAt>Writing.Limit){
                  result=await KeepLongResult(result.Substring(bodyAt),longText?"结果超过 20 万字，未填入。":"旧版指令框放不下，更新后可直接填回。",timeout.Token).ConfigureAwait(false);
                }else{
                  sent=true; // No scalar diagnostic after a partial long frame.
                  foreach(var frame in LongReply.Frames(result,nested!=null)){
                    var part=Encoding.Unicode.GetBytes(frame);
                    await channel.WriteAsync(part,0,part.Length,timeout.Token).ConfigureAwait(false);
                  }
                  return;
                }
              }
            }
            bool wideChoices=plainCard&&paged&&CommandChoice.IsPacket(result);
            var preview=FitReply(result,wide||wideChoices||nested!=null,jsClient,terminalClient,largePreview&&submission?.Launchers!=null,chat?.ScriptChoices==true,submission?.EffectPacket==true);
            if(submission?.Launchers!=null)preview=supportsPrograms?submission.Frame(preview):
              "!\t命令已存到任务中心「最近」，请重开指令框使用新版预览";
            if(preview.StartsWith("!\t",StringComparison.Ordinal)){
              BrokerLog.Write("command-error");
              preview="!\t"+BrokerFailure.Notice(preview.Substring(2));
            }
            var responseBytes=Encoding.Unicode.GetBytes(preview);
            await channel.WriteAsync(responseBytes,0,responseBytes.Length,timeout.Token).ConfigureAwait(false);
            sent=true;
            return;
          }
          string app=AppScope.Caller(channel);
          var parts=message.Split('\t');
          if(parts[0]=="n+"||parts[0]=="f+"||parts[0]=="l+"||parts[0]=="L+"){
            string typingReply=await TypingAction(parts,app,AppScope.CallerId(channel)).ConfigureAwait(false);
            if(typingReply!=null){
              var typingBytes=Encoding.Unicode.GetBytes(typingReply);
              await channel.WriteAsync(typingBytes,0,typingBytes.Length,timeout.Token).ConfigureAwait(false);
            }
            return;
          }
          if(parts.Length==3&&(parts[0]=="l"||parts[0]=="L")){
            // A commit notification contains only the spelling and chosen candidate.
            await RecordTopic(app,parts[2],AppScope.CallerId(channel)).ConfigureAwait(false);
            habits.Record(parts[1],Lexicon.UsesSyllables(parts[1],parts[0]=="L"),parts[2],app);
            return;
          }
          if(parts.Length<5||parts[0].Length==0||parts[1].Length<1||parts[1].Length>78||parts[2].Length>260||parts[3].Length>2000||parts[4].Length>3000)return;
          if(parts[1].Any(c=>!(c>='a'&&c<='z'||c=='\'')))return;
          char op=parts[0][0];
          bool anonymous=parts[0].Length>=2&&parts[0][1]=='!'&&"qQpP".Contains(op);
          if(anonymous)parts[0]=parts[0].Remove(1,1);
          // Older text services read exactly one response. Only send a second
          // message when the client has explicitly opted into streaming.
          bool stream=parts[0].Length>=2&&parts[0][1]=='~'&&"aAgGrRvV".Contains(op);
          if(stream)parts[0]=parts[0].Remove(1,1);
          string pins=null;
          if(parts[0].Length>1){
            if(parts[0].Length!=parts[1].Length+2||parts[0][1]!=':'||!"qagprv".Contains(op))return;
            pins=parts[0].Substring(2);
          }
          // t/T from an older loaded TIP only receive a local migration notice.
          if(!"qQaAgGtTpPrRvV".Contains(op))return;
          bool full=char.IsUpper(op);op=char.ToLowerInvariant(op);
          WindowShot shot=null;
          if(op=='v'){
            if(parts.Length<6)return;
            shot=WindowShot.Bind(AppScope.CallerId(channel),parts[5]);
            if(shot==null){
              var error=Encoding.Unicode.GetBytes("!\t窗口已切换或受保护，未截图");
              await channel.WriteAsync(error,0,error.Length,timeout.Token).ConfigureAwait(false);return;
            }
            parts=parts.Take(5).Concat(parts.Skip(6)).ToArray();
            op='g';
          }
          bool page=op=='p'||op=='r'||op=='g'&&parts.Length>5;
          if(!page&&parts.Length!=5)return;
          if(page&&(parts.Length<6||parts.Skip(5).Any(s=>s.Length<1||s.Length>260||s.Any(char.IsControl))))return;
          // Explicit visual routes may involve two requests. Do not raise
          // deadlines for short automatic typing requests.
          bool maxText=op=='g'&&recipient.Has(ModelFeatures.TextThinking)&&ReasoningPolicy.Budget(recipient,(Thinking)TypingLevel(recipient))==Thinking.Max;
          timeout.CancelAfter(op=='q'?3500:shot!=null?(OffersVisionStages(recipient)||recipient.ExplicitReader||recipient.UsesDefaultReader?360000:maxText?250000:90000):maxText?250000:55000);
          string response;
          if(op!='q')_=ObserveClose(channel,timeout);
          Action<string> progress=null;
          if(stream)progress=pageText=>{
            if(timeout.IsCancellationRequested||!pageText.StartsWith("+\t",StringComparison.Ordinal))return;
            var part=Encoding.Unicode.GetBytes("~"+pageText.Substring(1));
            if(part.Length>4000)return;
            try{channel.Write(part,0,part.Length);}catch(IOException){timeout.Cancel();return;}
#if CHECK
            if((parts[1]=="llcs"||parts[1]=="llms")&&Environment.GetEnvironmentVariable("EEVEE_UI")=="broker"){
              if(EventWaitHandle.TryOpenExisting(@"Local\EEVEE.TestStream."+AppScope.CallerId(channel),out var marker))
                using(marker)marker.Set();
            }
#endif
          };
          try{response=await Candidates(op,full,parts[1],parts[2],timeout.Token,parts[3],parts[4],page?parts.Skip(5).ToArray():null,app,pins,shot,progress,
              parts[2].StartsWith("<",StringComparison.Ordinal)&&CommandField.Browser(app)?AppScope.CallerId(channel):0,recipient,anonymous).ConfigureAwait(false);}
          catch(OperationCanceledException){return;}
          catch{response="!\t请求失败，请打开 EEVEE 检查模型设置";}
          var reply=Encoding.Unicode.GetBytes(response);
          if(reply.Length<=4000)await channel.WriteAsync(reply,0,reply.Length,timeout.Token).ConfigureAwait(false);
        }catch(Exception e){
          if(command!=null&&!sent&&Volatile.Read(ref detached)==0&&!stop.IsCancellationRequested){
            sent=true;
            BrokerLog.Write("failure-"+stage.ToString().ToLowerInvariant(),e);
            await RejectCommand(channel,BrokerFailure.Describe(stage,e,timeout.IsCancellationRequested),stop).ConfigureAwait(false);
          }
        }finally{
          try{
            if(command!=null&&!sent&&Volatile.Read(ref detached)==0&&!stop.IsCancellationRequested){
              BrokerLog.Write("rejected-"+stage.ToString().ToLowerInvariant()+"-"+invalidPart);
              await RejectCommand(channel,timeout.IsCancellationRequested?BrokerFailure.Label(stage)+"超时，请重试":
                invalidReason,stop).ConfigureAwait(false);
            }
          }finally{
            if(command!=null&&!sent&&Volatile.Read(ref detached)!=0)BrokerLog.Write("client-closed");
            command?.Dispose();clients.Release();
          }
        }
      }
    }
    internal static string Tail(string value,int count){
      if(value.Length<=count)return value;
      int start=value.Length-count;
      if(char.IsLowSurrogate(value[start]))start++;
      return value.Substring(start);
    }
    internal static string CombineContext(string before,string last,int limit=5000){
      before=Tail(Clean(before),Math.Min(2000,limit));last=Tail(Clean(last),Math.Min(3000,limit));
      if(before.Length==0)return last;
      if(last.Length==0||before.Contains(last))return before;
      if(last.EndsWith(before,StringComparison.Ordinal))return last;
      int overlap=Math.Min(last.Length,before.Length);
      while(overlap>0&&string.CompareOrdinal(last,last.Length-overlap,before,0,overlap)!=0)overlap--;
      string joined=last+(overlap==0?"\n":"")+before.Substring(overlap);
      // The separator is metadata, not one of the 2,000+3,000 characters.
      return Tail(joined,limit==5000?5001:limit);
    }
    // An explicit saved route always keeps the selected primary.
    internal static bool OffersVisionStages(ModelProfile primary)=>VisionPair.For(primary)!=null;
    static string ContextLabel(string caret,string ctx){
      if(ctx.Length==0)return "";
      return caret.Length>0?" · 前文"+caret.Length+"字":" · 上屏"+ctx.Length+"字";
    }
    async Task<string> Candidates(char op,bool full,string raw,string selected,CancellationToken ct,string before="",string last="",string[] history=null,string app=null,string pins=null,WindowShot shot=null,Action<string> progress=null,uint caller=0,ModelProfile recipient=null,bool anonymous=false){
      // Reject retired requests before reading the editor, memory or model.
      if(op=='t'||op=='T')return "!\t请在 AI 指令里输入翻译要求";
#if CHECK
      if(raw=="czqw"&&op=='g'&&Environment.GetEnvironmentVariable("EEVEE_UI")=="broker"&&Environment.GetEnvironmentVariable("EEVEE_REAL")=="0")
        return before==new string('远',1998)+"近处"?"+\tCodex\t长前文完整":"!\t长前文读取失败";
      if((raw=="llcs"||raw=="llms")&&Environment.GetEnvironmentVariable("EEVEE_UI")=="broker"&&Environment.GetEnvironmentVariable("EEVEE_REAL")=="0"){
        if(op=='q')return "*\t快选\t原始快选";
        if(op=='g'||op=='a'){
          progress?.Invoke("+\tCodex\t流式首条\t本地");
          if(raw=="llcs")await Task.Delay(960,ct).ConfigureAwait(false);
          return "+\tCodex\t流式首条\t本地\t\t\t\t原句甲\t原句乙";
        }
      }
      if(raw=="qwnb"&&Environment.GetEnvironmentVariable("EEVEE_UI")=="broker"&&Environment.GetEnvironmentVariable("EEVEE_REAL")=="0"){
        if(op=='q')return "+\t快选\t前往南部\t请问您把\t\t\t\t原句甲\t原句乙";
        if(op=='p'&&history!=null&&history.SequenceEqual(new[]{"前往南部","请问您把","原句甲","原句乙"}))return "+\t重新生成\t前往南边";
      }
#endif
      // A cold start can receive its first key before ONNX finishes loading.
      for(int i=0;i<80&&!await Window.Dispatcher.InvokeAsync(()=>ready);i++)await Task.Delay(20,ct).ConfigureAwait(false);
      var snapshot=await Window.Dispatcher.InvokeAsync(()=>new{Words=anonymous?new Dictionary<string,string>():memory.Snapshot(),Profile=profile,Quick=engine,UseContext=!anonymous&&imeContext,Auto=!anonymous&&imeAuto,ProThinking=(Thinking)TypingLevel(profile)});
      if(recipient!=null&&recipient!=snapshot.Profile)return "!\t模型已切换，请重试";
      if(pins!=null&&(full||snapshot.Quick==null||!snapshot.Quick.ValidPins(raw,pins)))return "!\t锁定位置与拼音不符";
      // "<" identifies draft composition, including refreshes and manual
      // pages ("<5"). "<u" restricts URL fields to the draft itself.
      bool draft=selected.StartsWith("<",StringComparison.Ordinal);
      bool address=draft&&selected.StartsWith("<u",StringComparison.Ordinal);
      bool privateDraft=false;
      if(draft){
        if(shot!=null||before.Length>Writing.DraftLimit)return "!\t指令补全仅支持短草稿";
        selected=selected.Substring(address?2:1);
        last="";
        privateDraft=DialogueBook.IsSensitive(before);
        if(privateDraft&&(op=='a'||op=='g'||op=='r'))return "!\t指令疑似含敏感信息，已暂停补全";
      }
      full=Lexicon.UsesSyllables(raw,full);
      bool expanded=shot==null&&snapshot.Profile.ContextEnabled&&(op=='g'||op=='a'||op=='r');
      int budget=!expanded?200:op=='g'?5000:512;
      string caret=!snapshot.UseContext?"":Tail(Clean(before),expanded?Math.Min(2000,budget):144);
      string ctx=!snapshot.UseContext?"":CombineContext(caret,expanded?last:Tail(last,120),budget);
      bool Current()=>snapshot.Profile==profile&&(ctx.Length==0||imeContext);
      // A new draft in a reused chat field may follow a different message.
      // Keep the immediate caret text authoritative for the short decoder.
      string near=Tail(caret.Length==0?ctx:caret,200);
      var model=snapshot.Profile;
      bool automatic=!privateDraft&&snapshot.Auto&&model.Configured&&model.Adapter.Installed&&
        raw.Length>=(ctx.Length>0||app!=null?2:3);
      if((op=='a'||op=='r')&&!automatic)return "!\t";
      // Some browser toolbars report a generic text field. Keep the fast
      // path local and only attach a topic after confirming a page editor.
      if(draft&&!address&&!privateDraft&&CommandField.Browser(app)){
        var target=op=='q'||op=='p'||caller==0?null:Native.Capture(IntPtr.Zero);
        address=target==null||target.Process!=caller||target.App!=app||!await CommandField.PageEditor(target).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
      }
      var task=!anonymous&&shot==null&&model.ContextEnabled&&!privateDraft&&!address?taskBook.TypingHint(app,near):null;
      var textEffort=shot==null&&op=='g'&&model.Has(ModelFeatures.TextThinking)
        ?snapshot.ProThinking:Thinking.Off;
      var route=VisionMode.Cancel;
      VisionPair shown=null;
      byte[] jpeg=null;
      if(shot!=null){
        if(op!='g'||!model.SupportsPictureCompletion)return "!\t请先在设置中连接支持截图补全的模型";
        shown=VisionPair.For(model);
        var assistant=shown==null?model.ReaderTitle:null;
        jpeg=await shot.Capture(ct).ConfigureAwait(false);
        if(jpeg==null)return "!\t无法截取当前窗口，未发送";
        try{
          var confirm=await Window.Dispatcher.InvokeAsync(()=>WindowShot.Review(jpeg,raw,ctx,pins,()=>Current()&&shot.Current(),ct,
            model.Name()+" · "+model.DisplayModel,assistant,shown?.ReaderId,shown?.WriterId));
          route=await confirm.ConfigureAwait(false);
          if(route==VisionMode.Cancel||!shot.Current())return "!\t已取消截图，未发送";
        }catch(OperationCanceledException){throw;}
         catch{return "!\t预览失败，未发送";}
      }
      string source="快选",taskTerm=null;
      ModelReadings readings=null;
      var guesses=new List<string>();
      var priority=new List<Candidate>();
      if(op=='p'){
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try{
          var fresh=Lexicon.Regenerate(raw,near,full,history,snapshot.Quick,ct,pins);
          if(fresh.Count==0)return "!\t没有更多不同的候选了";
          var info="重新生成"+ContextLabel(caret,ctx);
          return (automatic?"*\t":"+\t")+info+"\t"+string.Join("\t",fresh.Select(c=>c.Text));
        }finally{gate.Release();}
      }
      Candidate grammatical=null;
      string[] rejected=null;
      var drafts=new List<string>();
      if(op=='r'||op=='g'&&history!=null){
        int size;
        if(!int.TryParse(selected,out size)||size<1||size>Lexicon.PageSize||history.Length<=size)return "!\t";
        rejected=history.Take(history.Length-size).ToArray();
        guesses=history.Skip(rejected.Length).ToList();
      }else if(op=='q'||op=='g'||string.IsNullOrWhiteSpace(selected)){
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try{
          var quick=Lexicon.Guess(raw,near,full,snapshot.Words,snapshot.Quick,ct,pins);
          if(op=='q'&&task!=null){
            string term=task.Match(snapshot.Quick,raw,full,pins);
            if(term!=null){
              // Keep explicit caret rules and personal entries ahead of inferred work terms.
              quick.Insert(near.Length>0&&quick.Count>0?1:0,new Candidate{Text=term,Kind="任务"});
              if(near.Length==0)taskTerm=term;
            }
          }
          grammatical=shot==null?quick.FirstOrDefault(c=>c.Segments!=null):null;
          if(grammatical!=null&&op=='q')source="语法快选";
          if(op=='q'&&quick.FirstOrDefault()?.Kind=="纠错")source="拼音纠错";
          priority=quick.Where(c=>c.Kind=="个人"||c.Kind=="语境").ToList();
          guesses=quick.Select(c=>Clean(c.Text)).Where(x=>x.Length>0&&x.Length<=260&&ReverseLexicon.Accept(pins,x)).ToList();
          if(shot==null&&pins==null&&grammatical==null&&(op=='a'||op=='g')&&!full&&snapshot.Quick!=null&&raw.Length>=5){
            var path=Lexicon.PhrasePath(raw,near,snapshot.Quick);
            var opening=Lexicon.OpeningPath(path);
            if(opening!=null&&opening!=path){
              var alternative=snapshot.Quick.Decode(opening,Lexicon.DecoderContext(near),false,ct).FirstOrDefault();
              if(alternative!=null)drafts.Add(alternative);
            }
            // Extra model drafts are not allowed to replace the visible page
            // if the model returns no candidate matching this spelling.
            drafts=drafts.Concat(guesses).Select(Lexicon.RefineComparison).Distinct().ToList();
          }
        }
        finally{gate.Release();}
      }
      if(op!='q'){
        if(!model.Configured)return "!\t请在 EEVEE 设置里连接模型";
        await smart.WaitAsync(ct).ConfigureAwait(false);
        try{
          ct.ThrowIfCancellationRequested();
          if(!Current()||((op=='a'||op=='r')&&!imeAuto))return "!\t模型或补全设置已变化，未发送";
          if(shot!=null&&!shot.Current())return "!\t窗口已切换，未发送";
          source=model.Name()+(route==VisionMode.Selected?" 看图":route==VisionMode.Max?" 双模型最高":route==VisionMode.Deep?" 双模型深度":
            route==VisionMode.Light?" 双模型轻量":route==VisionMode.Pair?" 双模型":route==VisionMode.ReaderOnly?" 仅识图":
            textEffort!=Thinking.Off?" "+ReasoningPolicy.TextDisplay(model,textEffort):"");
          // Never forward a prior page, user dictionary or learned choices to a provider.
          bool published=false;
          void Publish(List<string> lines,ModelReadings early){
            if(snapshot.Profile!=profile||published||progress==null||ct.IsCancellationRequested||lines.Count==0||
                (shot!=null&&!shot.Current()))return;
            var pageText=Render(lines,early);
            if(!pageText.StartsWith("+\t",StringComparison.Ordinal))return;
            published=true;
            progress(pageText);
          }
          Action<ModelReadings> first=null;
          Action<List<string>> firstVision=null;
          if(progress!=null){
            first=early=>Publish(early.Best,early);
            firstVision=lines=>Publish(lines,null);
          }
          List<string> more;
          if(shot==null){
            readings=await service.ExtendedReadings(model,raw,ctx,full,ct,true,rejected,caret,
                grammatical,pins,snapshot.Quick,first,task,draft,textEffort,()=>Current()&&((op!='a'&&op!='r')||imeAuto)).ConfigureAwait(false);
            more=readings.Best;
          }else more=await service.VisionExpand(route,model,jpeg,raw,ctx,full,pins,()=>Current()&&shot.Current(),ct,firstVision,shown).ConfigureAwait(false);
          if(snapshot.Profile!=profile||((op=='a'||op=='r')&&!imeAuto))return "!\t";
          return Render(more,readings);
        }catch(OperationCanceledException){throw;}
         catch(Exception e){return "!\t"+Clean(ModelService.Error(e));}finally{smart.Release();}
      }
      return Render(null,null);

      // Both the first useful line and the completed page must obey the
      // same ranking, lock, history and spelling rules. Never mutate the
      // quick candidates while calculating the provisional page.
      string Render(List<string> generated,ModelReadings current){
        var pageWords=guesses;
        string label=source,contextual=null;
        if(generated!=null){
          var more=generated.ToList();
          if(full&&snapshot.Quick!=null&&current==null)more=more.Where(s=>snapshot.Quick.FitsSpelling(raw,s)).ToList();
          if(!full&&snapshot.Quick!=null){
            // A whole-word pinyin span can cover multiple letters. An identical
            // parse already passed the word-level spelling check.
            if(current==null)more=more.Select(Lexicon.RefineComparison).Where(s=>ReverseLexicon.Accept(pins,s)).Where(s=>
              grammatical!=null&&Lexicon.Identity(s)==Lexicon.Identity(grammatical.Text)||
              snapshot.Quick.Fits(raw,s,pins!=null||grammatical!=null)).ToList();
            if(shot!=null&&more.Count==0)return "!\t"+label+" 未匹配，保留原候选";
            if(op=='a'&&pageWords.Count>0&&more.Count>0&&snapshot.Quick.KeepExactDraft(raw,pageWords[0],more[0]))
              more.Insert(0,pageWords[0]);
          }
          // Only a matching first reading should outrank a full grammar parse.
          // Later matches still get a regular slot before unverified extras.
          if(more.Count==0)label=grammatical!=null?"语法快选":"快选";
          else if(grammatical!=null&&current?.FirstReadingMatched==false&&
                  Lexicon.Identity(more[0])!=Lexicon.Identity(grammatical.Text)){
            label="语法+"+model.Name();
            more.Insert(0,grammatical.Text);
          }
          if(rejected!=null){
            var seen=new HashSet<string>(rejected.Select(Lexicon.Identity));
            more=more.Where(s=>!seen.Contains(Lexicon.Identity(s))).ToList();
            if(more.Count==0&&(current==null||current.Extras(pageWords).Count==0))return op=='r'?"!\t":"!\t没有新的补全，保留本页";
          }
          if(op=='a'&&(ctx.Length>0||task!=null))contextual=more.FirstOrDefault();
          pageWords=more.Concat(pageWords).ToList();
          if(op=='a'&&snapshot.Words.ContainsKey(raw))pageWords.Insert(0,snapshot.Words[raw]);
        }
        ct.ThrowIfCancellationRequested();
        if(!anonymous&&(op=='q'||op=='a')){
          var initial=pageWords.Where(s=>ReverseLexicon.Accept(pins,s)).Select(t=>new Candidate{Text=t,Kind=label}).ToList();
          var ranked=habits.Rank(raw,full,priority.Concat(initial).ToList(),app,contextual??taskTerm);
          if(op=='q'&&!draft&&!address&&pins==null)
            ranked=habits.ApplyPairs(raw,full,ranked,app,near);
          if(ranked.Count>0&&ranked[0].Kind==HabitStore.Label&&op=='q')label="个人习惯";
          pageWords=ranked.Select(c=>c.Text).Where(s=>ReverseLexicon.Accept(pins,s))
            .Concat(initial.Select(c=>c.Text)).ToList();
        }
        if(op=='q'&&draft&&pins==null&&snapshot.Quick!=null){
          var command=snapshot.Quick.CommandReading(raw,near,full,ct);
          if(command!=null){pageWords.Insert(0,command.Text);label="指令选词";}
        }
        if(task!=null){
          if(!task.Current())return "!\t任务已变更，请重试";
          label+=(!draft&&task.Files!=null&&model.ContextEnabled?" · 项目 ":" · 任务 ")+(task.Title.Length>8?task.Title.Substring(0,8)+"…":task.Title);
        }
        label+=ContextLabel(caret,ctx);
        var output=pageWords.Select(Clean).Where(x=>x.Length>0&&x.Length<=260&&ReverseLexicon.Accept(pins,x))
          .GroupBy(Lexicon.Identity).Select(g=>g.First()).Take(Lexicon.PageSize).ToArray();
        if(current!=null){
          if(output.Length==0&&current.Extras(output).Count!=0&&pins==null)output=new[]{raw};
          if(output.Length>0)output=current.Slots(output);
        }
        return output.Length==0?"!\t暂无候选，"+Shortcuts.Label("Raw")+" 保留原文":(op=='q'&&automatic?"*\t":"+\t")+label+"\t"+string.Join("\t",output);
      }
    }
  }
}
