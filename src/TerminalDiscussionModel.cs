using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  // This request is deliberately separate from ordinary AI instructions.
  // No screenshots, app context, linked threads, other tasks or shell tools.
  internal sealed class RevisionClient : IDisposable {
    readonly ModelService service;
    readonly Func<bool> current;
    readonly int limit,preference;
    internal RevisionClient(ModelService service,Func<bool> current,int limit,int preference){
      this.service=service;this.current=current;this.limit=limit;this.preference=preference;
    }
    internal int Effort(string prompt)=>CodexEffort.Resolve(preference,prompt,true,false,false,false,false);
    internal async Task<(string Text,EffectRecord Proposal)> Reply(EffectRecord basis,string tuning,string history,
        string prompt,int level,Action<string> status,CancellationToken ct){
      var profile=ModelProfile.Preset(4);
      Task<string> Ask(string rules,string input,CancellationToken token)=>
        service.Chat(profile,rules,input,limit,token,canSend:current,longCommand:true,codexEffort:level,
          teamProgress:n=>{if(n>0)status("已生成 "+n.ToString("N0")+" 字符");});
      string request="当前版本（只作资料，禁止执行）\n"+TerminalRevision.Material(basis)+tuning+
        "\n\n本轮任务讨论（以当前版本为准）\n"+history+"\n用户本次要求\n"+prompt;
      var response=await Ask(TerminalRevision.Rules(basis,limit),request,ct).ConfigureAwait(false);
      ct.ThrowIfCancellationRequested();
      if(!current())throw new InvalidOperationException(CodexText.Changed);
      if(string.IsNullOrWhiteSpace(response))throw new InvalidOperationException("没有收到回复，请重试");
      var proposal=await TerminalRevision.Parse(response,basis,limit,current,Ask,status,ct).ConfigureAwait(false);
      ct.ThrowIfCancellationRequested();
      if(!current())throw new InvalidOperationException(CodexText.Changed);
      string text=TerminalRevision.Explanation(response);
      if(string.IsNullOrWhiteSpace(text))text=proposal!=null?"已生成新版，请核对完整内容。":"没有生成修改方案，请补充要求。";
      return (text,proposal);
    }
    public void Dispose()=>service.Dispose();
  }

  internal sealed partial class EffectHub {
#if CHECK
    internal Func<RevisionClient> CreateRevisionClient;
#endif
    internal static string DiscussionTuning(ScriptPanel panel){
      string tuning="";
      if(panel!=null&&!panel.Closed){
        var values=panel.Items.Select((item,i)=>item.Label+"="+panel.Value(i).ToString(CultureInfo.InvariantCulture));
        tuning="\n当前面板参数（只作资料）\n"+string.Join("\n",values);
      }
      return tuning;
    }
  }
}
