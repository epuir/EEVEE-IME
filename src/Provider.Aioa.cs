// Provider-Sources: AioaQuery.cs AioaEvents.cs AioaCatalog.cs
// Provider-Types: AioaOption ModelService.AioaQuery
using System.Linq;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
[assembly:EeveeIme.RegisterModel(typeof(EeveeIme.AioaProvider))]
namespace EeveeIme {
  internal sealed class AioaProvider:ModelProvider {
    internal AioaProvider():base(ModelProfile.AioaId,"AIOA",ModelProfile.AioaUrl,"AIOA"){}
    public override ModelFeatures Features(ModelProfile p)=>base.Features(p)|ModelFeatures.Summary;
    internal override bool SeparateSettings=>true;
    internal override string LegacyFolder=>"aioa";
    internal override bool DirectoryTools=>true;
    internal override DirectoryPreferences ReadDirectory(ModelProfile p)=>new DirectoryPreferences{
      Expert=p.AioaExpertId,Connectors=p.AioaSelection,Stream=p.AioaStreaming,Summary=p.AioaShowSummary};
    internal override void SaveDirectory(ModelProfile p,DirectoryPreferences options){
      p.AioaExpertId=options.Expert;p.AioaConnectorIds=options.Connectors;
      p.AioaStreaming=options.Stream;p.AioaShowSummary=options.Summary;
    }
    internal override string DefaultChoice=>"服务默认模型";
    internal override string WorkspaceVariant(ModelProfile p)=>p.AioaExpertId;
    internal override Task<ModelEntry[]> Catalog(ModelService service,ModelProfile p,System.Threading.CancellationToken ct)=>DirectoryList(service,p,"models",ct);
    internal override async Task<ModelEntry[]> DirectoryList(ModelService service,ModelProfile p,string kind,System.Threading.CancellationToken ct)=>
      await service.AioaList(p.Secret,kind,ct).ConfigureAwait(false);
    internal override string ModelId(ModelProfile p)=>p.AioaModelId;
    internal override void UseModel(ModelProfile p,string id)=>p.AioaModelId=id;
    internal override void ClearExtras(ModelProfile p){
      p.AioaConnectorIds=Array.Empty<string>();p.AioaExpertId=null;p.AioaShowSummary=false;
    }
    internal override bool ShowSummary(ModelProfile p)=>p.AioaShowSummary;
    internal override string DisplayModel(ModelProfile p)=>string.IsNullOrEmpty(p.AioaModelId)?"AIOA 默认模型":p.AioaModelId;
    internal override string Endpoint(ModelProfile p){
      if(p.Base!=Host)throw new ArgumentException("AIOA 仅使用固定的服务地址。");
      return Host;
    }
    internal override void Validate(ModelProfile p){
        ModelService.ValidateAioaKey(p.Secret);
        bool BadId(string value)=>string.IsNullOrWhiteSpace(value)||value.Length>512||value.Any(char.IsControl);
        if(p.AioaModelId!=null&&BadId(p.AioaModelId)||p.AioaExpertId!=null&&BadId(p.AioaExpertId)||
           p.AioaSelection.Any(BadId)||p.AioaSelection.Distinct(StringComparer.Ordinal).Count()!=p.AioaSelection.Length)
          throw new ArgumentException("AIOA 的选项无效，请刷新列表后重新选择。");
        p.Model=DefaultModel;
    }
    internal override Task<string> Reply(ModelService client,ApiTurn turn){
      var r=turn.Request;
      return client.AioaQuery(r.Model,turn.Content,r.Cancellation,r.Current,turn.Stream,r.Summary,
        r.Preview,r.Detail,r.Pictures,turn.Instruction,r.Lines,r.Progress,turn.ToolImages,r.ConfirmedVision,
        business:r.Business&&r.Stream!=null&&!r.ConfirmedVision,clock:turn.Clock,effort:r.Thinking);
    }
  }
}
