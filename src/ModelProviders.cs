using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
namespace EeveeIme {
  // Discover compiled-in providers only. Never load assemblies from a writable settings folder.
  [AttributeUsage(AttributeTargets.Assembly,AllowMultiple=true)]
  internal sealed class RegisterModelAttribute:Attribute {
    internal readonly Type Implementation;
    public RegisterModelAttribute(Type implementation){Implementation=implementation;}
  }
  internal static class ModelProviders {
    internal static readonly ModelProvider[] All=Load();
    static ModelProvider[] Load(){
      var result=typeof(ModelProviders).Assembly.GetCustomAttributes<RegisterModelAttribute>()
        .Select(a=>(ModelProvider)Activator.CreateInstance(a.Implementation,true)).OrderBy(p=>p.Id).ToArray();
      if(result.Any(p=>p.Id<0||p.Id==3||string.IsNullOrWhiteSpace(p.Label))||
         result.Select(p=>p.Id).Distinct().Count()!=result.Length||
         result.Select(p=>p.Label).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=result.Length)
        throw new InvalidOperationException("模型注册信息有误或重复。");
      return result;
    }
    internal static ModelProvider Get(int id)=>All.FirstOrDefault(p=>p.Id==id);
  }
  [Flags] internal enum ModelFeatures {
    None=0,NativeSearch=1,LinkedThreads=2,EffortPicker=4,Summary=8,TextThinking=16,
    DirectPictures=32,DesktopAccount=64,CustomUrl=128,ToolImageInput=256,VisionPicker=512
  }
  internal interface ILinkedContext {
    bool Current{get;}
    bool Used{get;}
    object Tool{get;}
    string ToolName{get;}
    void Attach(ref string role,ref string input);
    ProjectContext.Agent.Output Call(Dictionary<string,object> args,CancellationToken ct);
  }
  internal interface IModelProvider {
    ModelFeatures Features(ModelProfile profile);
    Task<string> Generate(ModelService service,ModelRequest request);
  }
  internal abstract class ModelProvider:IModelProvider {
    internal readonly int Id;
    internal readonly string Title,Label,Host,DefaultModel;
    protected ModelProvider(int id,string title,string host,string model,string label=null){
      Id=id;Title=title;Host=host;DefaultModel=model;Label=label??title;
    }
    // Null means the transport accepts images but individual model IDs may not.
    public virtual ModelFeatures Features(ModelProfile profile)=>
      ((profile.PictureInput??profile.ReportedPictures)==false?ModelFeatures.None:ModelFeatures.DirectPictures|ModelFeatures.ToolImageInput)|
      (profile.EffortLevels?.Length>0?ModelFeatures.TextThinking:ModelFeatures.None);
    internal virtual Task<ModelEntry[]> Catalog(ModelService service,ModelProfile profile,CancellationToken ct)=>service.ListModels(profile,ct);
    internal virtual bool DirectoryTools=>false;
    internal virtual DirectoryPreferences ReadDirectory(ModelProfile p)=>new DirectoryPreferences();
    internal virtual void SaveDirectory(ModelProfile p,DirectoryPreferences options){}
    internal virtual string DefaultChoice=>null;
    internal virtual string LegacyFolder=>null;
    internal virtual string WorkspaceVariant(ModelProfile p)=>"";
    internal virtual Task<ModelEntry[]> DirectoryList(ModelService service,ModelProfile p,string kind,CancellationToken ct)=>Task.FromResult(Array.Empty<ModelEntry>());
    internal virtual string EffortZero=>"服务默认";
    internal virtual bool LegacyTextScale(ModelProfile profile)=>false;
    internal virtual bool SelectableImages=>true;
    internal virtual bool SelectableModel=>true;
    internal virtual bool SeparateSettings=>false;
    internal virtual string ModelId(ModelProfile profile)=>profile.Model;
    internal virtual void UseModel(ModelProfile profile,string id)=>profile.Model=id;
    internal virtual void ClearExtras(ModelProfile profile){}
    internal virtual string VisionHint=>"自动尝试直接识图。若服务拒绝自动截图，改用本轮文字，手动附件不会被悄悄忽略。";
    internal virtual bool DefaultContext=>false;
    internal virtual Task CheckHandoff(ModelProfile profile,CancellationToken token)=>Task.CompletedTask;
    internal virtual string DisplayModel(ModelProfile profile)=>profile.Model;
    internal virtual string Endpoint(ModelProfile p)=>p.ChatEndpoint(this);
    internal virtual void Validate(ModelProfile p){}
    internal virtual void SetActive(ModelService service,ModelProfile profile){}
    internal virtual bool LegacyDesktopRoot=>false;
    internal virtual string Executable()=>null;
    internal virtual bool Installed=>true;
    internal virtual ModelProfile DefaultReader(ModelProfile p)=>null;
    internal virtual ModelProfile VisionStage(ModelProfile p,bool vision)=>throw new InvalidOperationException("此模型没有单独的看图切换选项。");
    internal virtual string ReaderName=>"视觉助手";
    internal virtual bool ShowSummary(ModelProfile p)=>false;
    internal virtual string ErrorLabel(ModelProfile p,bool images)=>Label;
    internal virtual void Parameters(Dictionary<string,object> body,int tokens,Thinking effort){body["max_tokens"]=tokens;}
    internal virtual Task<string> Reply(ModelService client,ApiTurn turn)=>client.ChatCompletions(turn);
    public virtual Task<string> Generate(ModelService service,ModelRequest request)=>service.ApiConversation(request);
  }
  // Never clone the primary turn for auxiliary work. Documents, tools and chat history stay private.
  internal sealed class ModelRequest {
    internal ModelProfile Model;
    internal string Instruction,Content,VisionPrompt;
    internal int Tokens,Level;
    internal Thinking Thinking;
    internal CancellationToken Cancellation;
    internal byte[] Preview,Detail;
    internal FocusBox VisionFocus;
    internal AttachedPicture[] Pictures;
    internal bool Navigation,Long,ConfirmedVision,AutomaticScreenshot,Business,Review,UsedTool;
    // An independently cancellable job must not queue behind a shared, single-turn transport.
    internal bool Independent;
    internal string ReviewPrompt;
    internal Action<string> Lines,Stream,Summary;
    internal Action<int> Progress;
    internal Func<bool> Current;
    internal ProjectContext.Agent Agent;
    internal PublicSearch Search;
    internal LongText Documents;
    internal ILinkedContext Linked;
    internal bool HasImages=>Preview!=null||Detail!=null||Pictures?.Length>0;
    internal void Check(){
      Cancellation.ThrowIfCancellationRequested();
      if(Current?.Invoke()==false)throw new InvalidOperationException(ModelFailure.Changed);
    }
  }
  internal sealed class ApiTurn {
    internal ModelRequest Request;
    internal GenerationClock Clock;
    internal Action<string> Stream;
    internal string Instruction,Content;
    internal List<object> Messages;
    internal List<byte[]> ToolImages=new List<byte[]>();
    internal bool HasImages;
    internal int Tokens;
    internal System.Web.Script.Serialization.JavaScriptSerializer Json;
  }
}
