using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal sealed partial class TaskBook {
    ModelProfile taskModel;
    long modelEpoch;
    internal Func<ModelProfile,ModelService> Service;
    internal long ModelEpoch{get{lock(sync)return modelEpoch;}}
    bool ContextAllowed=>!closed&&!unreadable&&taskModel?.Configured==true&&taskModel.ContextEnabled&&
      (Service==null||Service(taskModel)!=null);
    internal bool ContextReady{get{lock(sync)return ContextAllowed;}}
    internal bool ModelCurrent(ModelProfile writer,long epoch){
      lock(sync)return epoch==modelEpoch&&writer==taskModel&&ContextAllowed;
    }
    // Existing files, app grants and Codex links were created for Codex only.
    // A compatible API is identified by its endpoint, never by its secret.
    string Workspace(ModelProfile model){
      if(model?.Codex()==true)return root;
      string key="unconfigured";
      if(model!=null&&model.Index()>=0){
        string endpoint=model.Endpoint();
        key=model.Provider+"-"+BitConverter.ToString(IndexVersion(Encoding.UTF8.GetBytes(endpoint)),0,16).Replace("-","");
      }
      return Path.Combine(root,"providers",key);
    }
    internal void SetModel(ModelProfile profile){
      string directory=Workspace(profile);
      lock(sync){
        if(closed)return;
        modelEpoch++;
        Reset();running=null;
        ClearAllWork();
        taskModel=profile;
        if(path!=Path.Combine(directory,FileName)){
          RetryPictureDeletes();
          DeleteBriefs(Array.Empty<string>());
          LoadIndex(directory);
        }
      }
      Changed?.Invoke();
    }
#if CHECK
    // Legacy tests suspend the worker without replacing their fixture library.
    internal void SetCodexSelected(bool enabled){
      lock(sync){
        taskModel=enabled?ModelProfile.Preset(ModelProfile.CodexId):null;
        modelEpoch++;Reset();ClearAllWork();
      }
    }
#endif
    Task<string> Infer(string rules,string data,long generation,CancellationToken token){
      ModelProfile writer;
      lock(sync){
        token.ThrowIfCancellationRequested();
        if(generation!=revision||!CanSummarize)throw new OperationCanceledException();
        writer=taskModel;
      }
      if(writer.Codex()&&cloudInfer!=null)return cloudInfer(rules,data,token);
      var client=Service?.Invoke(writer);
      if(client==null)throw new OperationCanceledException();
      bool Current(){
        lock(sync)return !token.IsCancellationRequested&&generation==revision&&writer==taskModel&&
          CanSummarize&&Service(writer)==client;
      }
      return client.Chat(writer,rules,data,4096,token,canSend:Current);
    }
  }
}
