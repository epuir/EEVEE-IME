using System;
namespace EeveeIme {
  // A draft is never parsed as a successful command. Consumers must opt in
  // to showing it in a non-executable preview after checking the turn again.
  internal class ModelFailure:InvalidOperationException {
    internal const string Changed="窗口、任务或设置已变化，请重试";
    internal const int TerminalCapMs=30*60*1000;
    internal readonly string Partial;
    internal readonly bool CompletedEmpty,Truncated,Timeout,LookupTimeout,LookupFailed,Invalid,Interrupted,Temporary;
    internal ModelFailure(string message,string partial=null,bool completedEmpty=false,bool truncated=false,
        bool timedOut=false,bool searchTimeout=false,bool searchFailed=false,bool invalid=false,bool interrupted=false,bool temporary=false):base(message){
      Partial=partial;CompletedEmpty=completedEmpty;Truncated=truncated;Timeout=timedOut;
      LookupTimeout=searchTimeout;LookupFailed=searchFailed;Invalid=invalid;Interrupted=interrupted;Temporary=temporary;
    }
    // Keep the HTTP classification separate from diagnostics and from partial
    // generation errors. In particular, never infer retryability from text.
    internal static InvalidOperationException Http(int status,string message)=>
      status==408||status==429||status>=500&&status<600?
        new ModelFailure(message,temporary:true):new InvalidOperationException(message);
    internal static string Unfinished(Exception error)=>(error as ModelFailure)?.Partial;
    internal static bool EmptyCompletion(Exception error)=>error is ModelFailure f&&f.CompletedEmpty;
    internal static bool GenerationTimedOut(Exception error)=>error is ModelFailure f&&f.Timeout;
    internal static bool GenerationInterrupted(Exception error)=>error is ModelFailure f&&f.Interrupted;
    internal static bool SearchTimedOut(Exception error)=>error is ModelFailure f&&f.LookupTimeout;
    internal static bool SearchUnavailable(Exception error)=>error is ModelFailure f&&(f.LookupTimeout||f.LookupFailed);
    internal static string TeamOutputError(Exception error)=>error is ModelFailure f?
      f.Invalid||f.CompletedEmpty?"没有返回正文":f.Truncated?"输出被截断":null:null;
  }
}
