using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Json=System.Collections.Generic.Dictionary<string,object>;

namespace EeveeIme {
  internal sealed partial class CodexProvider {
    internal override Task<ModelEntry[]> Catalog(ModelService service,ModelProfile profile,CancellationToken ct){
      ct.ThrowIfCancellationRequested();
#if CHECK
      // A settings-panel test must not start an installed desktop app.
      if(CodexThreadApi.TestTransport==null)return Task.FromResult(Array.Empty<ModelEntry>());
#endif
      return CodexText.ThreadRequest(profile,rpc=>{
        var result=new List<ModelEntry>();
        var pages=new HashSet<string>(StringComparer.Ordinal);
        string cursor=null;
        for(int n=0;n<64;n++){
          ct.ThrowIfCancellationRequested();
          var reply=rpc("model/list",new{cursor,limit=100,modelProvider="openai",includeHidden=false});
          if(!(CodexThreadApi.Get(reply,"data") is object[] data))break;
          foreach(var item in data){
            if(!(item is Json row)||Equals(CodexThreadApi.Get(row,"hidden"),true))continue;
            string id=CodexThreadApi.Get(row,"model") as string??CodexThreadApi.Get(row,"id") as string;
            if(!ModelEntry.ValidId(id))continue;
            var entry=new ModelEntry{Id=id,Name=CodexThreadApi.Get(row,"displayName") as string??id};
            ModelEntry.ReadFeatures(entry,row);
            result.Add(entry);
            if(result.Count>4096)throw new InvalidOperationException(CodexThreadApi.Unavailable);
          }
          var continuation=CodexThreadApi.Get(reply,"nextCursor");
          if(continuation==null||Equals(continuation,""))return ModelEntry.Merge(result.ToArray(),null,null);
          cursor=continuation as string;
          if(string.IsNullOrWhiteSpace(cursor)||cursor.Length>4096||!pages.Add(cursor))break;
        }
        throw new InvalidOperationException(CodexThreadApi.Unavailable);
      },ct);
    }
  }
}
