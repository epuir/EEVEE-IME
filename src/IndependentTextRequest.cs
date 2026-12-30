using System;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  // A standalone turn has one recipient and one text input. Freeze these
  // settings before queue admission, then reject stale requests and replies.
  internal sealed class IndependentTextRequest {
    readonly ModelService service;
    readonly Func<ModelProfile> current;
    readonly ModelProfile selected,writer;
    internal string ModelName{get;}

    internal IndependentTextRequest(ModelService service,Func<ModelProfile> current,ModelProfile selected){
      this.service=service;this.current=current;this.selected=selected;
      ModelName=selected.Configured?selected.Name()+" · "+DesktopCommands.Source(selected):"未配置模型";
      writer=selected.DirectOnly();
      writer.ShareContext=writer.Recall=writer.WritingScreenshot=writer.ReviewImageDrafts=false;
      writer.TeamRoute=writer.ReviewRoute=null;
      if(writer.Configured)writer.Adapter.ClearExtras(writer);
    }
    internal bool Available=>current()==selected&&writer.Configured&&selected.Configured&&
      selected.Provider==writer.Provider&&selected.Base==writer.Base&&selected.Secret==writer.Secret&&
      selected.ConnectionId==writer.ConnectionId&&selected.Slot==writer.Slot&&
      selected.Adapter.ModelId(selected)==writer.Adapter.ModelId(writer);

    internal async Task<string> Send(string rules,string source,CancellationToken token){
      token.ThrowIfCancellationRequested();
      if(!writer.Configured)throw new InvalidOperationException("请先在「AI 能力」中选择并配置模型。");
      if(!ModelService.ShareableText(source,TerminalCommand.Limit))
        throw new InvalidOperationException("内容为空、过长或可能含有凭据和个人信息，未发送。请检查后再试。");
      const string changed="模型或连接已切换，请核对后重新提交。";
      if(!Available)throw new InvalidOperationException(changed);
      string result;
      try{
        result=await service.Chat(writer,rules,source,8192,token,
          canSend:()=>Available,longCommand:true,independent:true).ConfigureAwait(false);
      }catch(Exception)when(!token.IsCancellationRequested&&!Available){
        throw new InvalidOperationException(changed);
      }
      token.ThrowIfCancellationRequested();
      if(!Available)throw new InvalidOperationException(changed);
      return result;
    }
  }
}
