using System;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal sealed class LinkedThreadItem {
    internal string Id,Title,Folder;
    internal long Updated;
  }
  internal sealed class LinkedThreadPage {
    internal LinkedThreadItem[] Items;
    internal string Next;
  }

  // The adapter implements the provider's membership and transport protocol.
  // All other code is scoped to the exact profile that owns the linked task.
  internal interface IThreadTransport {
    bool ValidThread(string id);
    Task<LinkedThreadPage> List(ModelProfile p,string cursor,CancellationToken token);
    Task<string> Read(ModelProfile p,string id,CancellationToken token);
    Task Send(ModelProfile p,string id,string text,CancellationToken token,Func<bool> current);
  }
  internal static class ConversationLinks {
    internal static IThreadTransport For(ModelProfile p)=>
      p?.Has(ModelFeatures.LinkedThreads)==true?p.Adapter as IThreadTransport:null;
    internal static IThreadTransport Require(ModelProfile p)=>For(p)??throw new InvalidOperationException("当前服务无法联通对话。");
    internal static bool ValidId(string id)=>!string.IsNullOrWhiteSpace(id)&&id.Length<=512&&Array.TrueForAll(id.ToCharArray(),c=>!char.IsControl(c));
  }
}
