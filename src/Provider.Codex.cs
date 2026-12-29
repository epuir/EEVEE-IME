// Provider-Sources: CodexText.cs CodexThreadApi.cs Provider.CodexThreads.cs Provider.CodexCatalog.cs
// Provider-Types: CodexText CodexThreadApi
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
[assembly:EeveeIme.RegisterModel(typeof(EeveeIme.CodexProvider))]
namespace EeveeIme {
  internal sealed partial class CodexProvider:ModelProvider,IThreadTransport {
    internal CodexProvider():base(ModelProfile.CodexId,"Codex · ChatGPT","",CodexText.Model,"Codex"){}
    public override ModelFeatures Features(ModelProfile p)=>(base.Features(p)&~ModelFeatures.TextThinking)|ModelFeatures.NativeSearch|
      ModelFeatures.LinkedThreads|ModelFeatures.DesktopAccount|(p.EffortLevels?.Length==0?ModelFeatures.None:ModelFeatures.EffortPicker);
    internal override bool LegacyDesktopRoot=>true;
    internal override void SetActive(ModelService service,ModelProfile profile)=>service.ActivateCodex(profile);
    internal override bool SeparateSettings=>true;
    internal override bool DefaultContext=>true;
#if CHECK
    internal static Func<ModelProfile,CancellationToken,Task> TestIdentity;
#endif
    internal override Task CheckHandoff(ModelProfile profile,CancellationToken token){
#if CHECK
      return TestIdentity==null?Task.CompletedTask:TestIdentity(profile,token);
#else
      // Verify the active login before releasing data or using external credentials.
      return CodexText.ThreadRequest(profile,_=>true,token);
#endif
    }
    internal override string VisionHint=>"使用所选登录账号和模型。识图能力可按模型设置。";
    internal override string Endpoint(ModelProfile p)=>null;
    internal override bool Installed=>CodexText.Installed;
    internal override string Executable()=>CodexText.Executable();
    internal override void Validate(ModelProfile p){
      if(p.Model.Any(char.IsWhiteSpace))throw new ArgumentException("模型 ID 不能含空格。");
      if(!string.IsNullOrEmpty(p.Secret)||!string.IsNullOrEmpty(p.Base))
        throw new ArgumentException("Codex 使用 ChatGPT 登录，无需配置 API。");
    }
    public bool ValidThread(string id)=>CodexThreadApi.ValidId(id);
    public Task<LinkedThreadPage> List(ModelProfile p,string cursor,CancellationToken ct)=>CodexThreadApi.List(p,cursor,ct);
    public Task<string> Read(ModelProfile p,string id,CancellationToken ct)=>CodexThreadApi.Read(p,id,ct);
    public Task Send(ModelProfile p,string id,string text,CancellationToken ct,Func<bool> current)=>CodexThreadApi.Send(p,id,text,ct,current);
    public override Task<string> Generate(ModelService service,ModelRequest r)=>service.GenerateDesktop(r);
  }
  internal sealed partial class ModelService {
    // Typing, project commands and address lookups must not wait in the same
    // queue. Warm transports only. Never send a dummy question.
    CodexText codex,projectWorker,navigationWorker,scriptWorker;
    internal void ActivateCodex(ModelProfile profile){
      CodexText retiring=null,retiringProject=null,retiringNavigation=null,retiringScript=null;
      lock(sync){
        if(closing||profile!=codex?.Recipient){
          retiring=codex;codex=null;retiringProject=projectWorker;projectWorker=null;
          retiringNavigation=navigationWorker;navigationWorker=null;retiringScript=scriptWorker;scriptWorker=null;
        }
        if(!closing&&profile!=null&&codex==null){
          codex=new CodexText(profile);
#if !CHECK
          codex.Warm();
          navigationWorker=new CodexText(profile);
          navigationWorker.Warm(live:true);
          navigationWorker.Warm();
#endif
        }
      }
      retiring?.Dispose();retiringProject?.Dispose();retiringNavigation?.Dispose();retiringScript?.Dispose();
    }
#if CHECK
    internal Func<string,string,byte[],CancellationToken,Action<string>,Task<string>> TestCodex;
    internal ProjectContext.Agent TestAgent;
    internal ILinkedContext TestLinked;
    internal LongText TestDocuments;
    internal AttachedPicture[] TestPictures;
    internal Action<string> TestStream;
    internal PublicSearch TestSearch,TestNavigation;
    internal Task WarmTestNavigation(){
      if(navigationWorker==null)navigationWorker=new CodexText();
      return Task.WhenAll(navigationWorker.Warm(live:true),navigationWorker.Warm());
    }
    internal Func<bool> TestSendGuard;
    internal Action<int> TestScriptProgress;
    internal bool TestSingleScript;
    internal Action<string,byte[],byte[],AttachedPicture[]> TestImageRequest;
    int testScriptCalls;
#endif
    internal async Task<string> GenerateDesktop(ModelRequest r){
        // A page owns its live worker. Do not block or reuse the address-bar
        // lane while the user continues browsing and composing commands.
        if(r.Search?.PageTopic!=null){
          using(var page=new CodexText(r.Model)){
#if CHECK
            page.TestTransport=TestResearchTransport;
#endif
            return await page.Generate(r.Instruction,r.Content,null,r.Cancellation,canSend:r.Current,
              search:r.Search,reasoningLevel:r.Level).ConfigureAwait(false);
          }
        }
        var instruction=r.Instruction;var content=r.Content;var preview=r.Preview;var detail=r.Detail;var pictures=r.Pictures;
        var agent=r.Agent;var search=r.Search;var documents=r.Documents;var linked=r.Linked;
        var canSend=r.Current;var cancellation=r.Cancellation;var onLines=r.Lines;var streamText=r.Stream;var teamProgress=r.Progress;
        var longCommand=r.Long;var reasoningLevel=r.Level;var useNavigationWorker=r.Navigation;
#if CHECK
        // The opt-in picture replay must not offer a network lookup tool.
        if(TestImageRequest!=null)search=null;
        TestLinked=linked;TestAgent=agent;TestSearch=search;TestSendGuard=canSend;TestDocuments=documents;TestPictures=pictures;TestStream=streamText;
        TestScriptProgress=teamProgress;
        TestImageRequest?.Invoke(content,preview,detail,pictures);
        if(TestSingleScript){
          if(Interlocked.Increment(ref testScriptCalls)!=1||teamProgress==null||agent!=null||documents!=null||preview!=null||
             detail!=null||pictures?.Length>0||linked!=null||reasoningLevel!=4||!longCommand)
            throw new InvalidOperationException("Unexpected live test context or additional call");
          search=null;
        }
        if(search?.LinkOnly==true)TestNavigation=search;
        if(TestCodex!=null)return await TestCodex(instruction,content,preview,cancellation,onLines).ConfigureAwait(false);
#endif
        CodexText worker;
        lock(sync){
          if(closing)throw new OperationCanceledException();
          if(codex?.Recipient!=r.Model)worker=null;
          else if((useNavigationWorker||search?.LinkOnly==true)&&codex!=null){
            if(navigationWorker==null)navigationWorker=new CodexText(r.Model);
            worker=navigationWorker;
          }else if(teamProgress!=null&&codex!=null){
            if(scriptWorker==null)scriptWorker=new CodexText(r.Model);
            worker=scriptWorker;
          }else if((reasoningLevel>1||agent!=null||search!=null||documents!=null||streamText!=null)&&codex!=null){
            if(projectWorker==null)projectWorker=new CodexText(r.Model);
            worker=projectWorker;
          }else worker=codex;
        }
        if(worker!=null)return await worker.Generate(instruction,content,preview,cancellation,onLines,canSend,agent,search,detail,documents,streamText,longCommand,reasoningLevel,teamProgress,pictures,linked).ConfigureAwait(false);
        // Tests and auxiliary roles must never borrow another profile's transport.
        using(var test=new CodexText(r.Model))
          return await test.Generate(instruction,content,preview,cancellation,onLines,canSend,agent,search,detail,documents,streamText,longCommand,reasoningLevel,teamProgress,pictures,linked).ConfigureAwait(false);
      }
  }
}
