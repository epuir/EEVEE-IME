using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Json=System.Collections.Generic.Dictionary<string,object>;

namespace EeveeIme {
  // Only the fields below may enter a cached directory. No request or response bodies.
  internal class ModelEntry {
    public string Id {get;set;}
    public string Name {get;set;}
    public bool? Pictures {get;set;}
    public string[] EffortLevels {get;set;}
    public string SuggestedEffort {get;set;}
    public bool? OverridePictures {get;set;}
    public string[] OverrideEfforts {get;set;}
    public string EffortSelection {get;set;}
    public string TypingSelection {get;set;}
    public int? LegacyTyping {get;set;}
    public int? LegacyThinking {get;set;}
    public int? LegacyLevel {get;set;}
    internal string Description;
    internal bool Enabled;
    public override string ToString()=>string.IsNullOrEmpty(Name)?Id:Name;
    internal ModelEntry Copy()=>(ModelEntry)MemberwiseClone();
    internal static bool ValidLevels(string[] a)=>a!=null&&a.Length<=20&&
      a.All(x=>x!=null&&Regex.IsMatch(x,@"\A[A-Za-z0-9_.-]{1,32}\z"))&&a.Distinct(StringComparer.OrdinalIgnoreCase).Count()==a.Length;
    internal static bool ValidId(string s)=>!string.IsNullOrWhiteSpace(s)&&s.Length<=128&&!s.Any(c=>char.IsControl(c)||char.IsWhiteSpace(c));
    internal static bool Private(string s,string key)=>!string.IsNullOrEmpty(key)&&s!=null&&(key==s||key.Length>=8&&s.Contains(key));
    static object Field(Json x,params string[] names){
      if(x!=null)foreach(string n in names)if(x.TryGetValue(n,out var value)&&value!=null)return value;
      return null;
    }
    internal static void ReadFeatures(ModelEntry row,Json item){
      var capabilities=Field(item,"capabilities") as Json;
      var modes=(Field(item,"input_modalities","inputModalities")??Field(capabilities,"input_modalities")) as object[];
      if(modes?.Length>0&&modes.All(x=>x is string))row.Pictures=modes.Any(x=>string.Equals(x as string,"image",StringComparison.OrdinalIgnoreCase));
      else if((Field(item,"supports_vision","supportsVision")??Field(capabilities,"vision","images")) is bool images)row.Pictures=images;
      var effort=Field(item,"effort","reasoning") as Json;
      var levels=(Field(effort,"supported_levels","efforts")??Field(item,"supported_reasoning_efforts","supportedReasoningEfforts","reasoning_efforts")??Field(capabilities,"reasoning_efforts")) as object[];
      if(levels==null)return;
      var list=levels.Select(x=>x as string??Field(x as Json,"reasoningEffort","effort","id") as string).ToArray();
      if(!ValidLevels(list))return;
      row.EffortLevels=list;
      var preferred=(Field(effort,"default_level")??Field(item,"default_reasoning_effort","defaultReasoningEffort")) as string;
      row.SuggestedEffort=list.Contains(preferred)?preferred:null;
    }
    internal static ModelEntry[] Merge(ModelEntry[] rows,ModelEntry[] previous,string key){
      var old=(previous??Array.Empty<ModelEntry>()).Where(x=>x?.Id!=null).GroupBy(x=>x.Id).ToDictionary(g=>g.Key,g=>g.First());
      var unique=new HashSet<string>(StringComparer.Ordinal);
      var next=new List<ModelEntry>();
      foreach(var row in rows??Array.Empty<ModelEntry>()){
        if(row==null||!ValidId(row.Id)||Private(row.Id,key)||!unique.Add(row.Id))continue;
        var copy=row.Copy();
        if(string.IsNullOrEmpty(copy.Name)||copy.Name.Length>140||copy.Name.Any(char.IsControl)||Private(copy.Name,key))copy.Name=copy.Id;
        if(!ValidLevels(copy.EffortLevels)||copy.EffortLevels.Any(x=>Private(x,key)))copy.EffortLevels=null;
        if(old.TryGetValue(copy.Id,out var last)){
          if(copy.Pictures==null)copy.Pictures=last.Pictures;
          if(copy.EffortLevels==null){copy.EffortLevels=last.EffortLevels;copy.SuggestedEffort=last.SuggestedEffort;}
          copy.OverridePictures=last.OverridePictures;copy.OverrideEfforts=last.OverrideEfforts;
          copy.EffortSelection=last.EffortSelection;copy.TypingSelection=last.TypingSelection;
          copy.LegacyTyping=last.LegacyTyping;copy.LegacyThinking=last.LegacyThinking;copy.LegacyLevel=last.LegacyLevel;
        }
        if(copy.EffortLevels?.Contains(copy.SuggestedEffort)!=true)copy.SuggestedEffort=null;
        next.Add(copy);
        if(next.Count>4096)throw new InvalidOperationException("模型列表过大，请手动填写模型 ID。");
      }
      if(next.Count==0)throw new InvalidOperationException("未返回可选模型，保留原选择。");
      return next.ToArray();
    }
    internal static ModelEntry[] WithSelection(ModelEntry[] rows,ModelProfile p){
      var id=p.Adapter.ModelId(p);
      var all=(rows??Array.Empty<ModelEntry>()).ToList();
      if(!ValidId(id))return all.ToArray();
      int index=all.FindIndex(r=>r.Id==id);
      var current=Selection(p,index>=0?all[index]:null);
      if(index>=0)all[index]=current;else all.Add(current);
      return all.ToArray();
    }
    internal static ModelEntry Selection(ModelProfile p,ModelEntry previous=null){
      var id=p.Adapter.ModelId(p);
      var current=previous?.Copy()??new ModelEntry{Id=id,Name=id};
      current.Pictures=p.ReportedPictures;
      current.OverridePictures=p.PictureInput;
      if(p.ManualEffort)current.OverrideEfforts=p.EffortLevels;
      else {current.OverrideEfforts=null;current.EffortLevels=p.EffortLevels;current.SuggestedEffort=p.SuggestedEffort;}
      current.EffortSelection=p.EffortSelection;current.TypingSelection=p.TypingSelection;
      current.LegacyTyping=p.TypingThinking;current.LegacyThinking=p.ProCommandThinking;current.LegacyLevel=p.DefaultEffort;
      return current;
    }
  }

  internal sealed partial class ModelService {
#if CHECK
    internal bool TestDirectoryEnabled {get;set;}
#endif
    internal async Task<ModelEntry[]> ListModels(ModelProfile p,CancellationToken ct){
      string endpoint=p.Endpoint();
      const string suffix="/chat/completions";
      if(!endpoint.EndsWith(suffix,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("该接口未提供模型列表。");
      string url=endpoint.Substring(0,endpoint.Length-suffix.Length)+"/models";
      var seen=new HashSet<string>(StringComparer.Ordinal);
      var result=new List<ModelEntry>();
      string after=null;
      using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
      timeout.CancelAfter(18000);
      for(int page=0;page<32;page++){
        var token=timeout.Token;
        token.ThrowIfCancellationRequested();
        using var request=new HttpRequestMessage(HttpMethod.Get,url+(after==null?"":"?after="+Uri.EscapeDataString(after)));
        if(!string.IsNullOrWhiteSpace(p.Secret))request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",p.Secret);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        using var response=await web.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,token).ConfigureAwait(false);
        using var cancel=token.Register(response.Dispose);
        if(!response.IsSuccessStatusCode)throw new InvalidOperationException("读取目录失败，HTTP "+(int)response.StatusCode);
        const int limit=2*1024*1024;
        if(response.Content==null||response.Content.Headers.ContentLength>limit)throw new InvalidOperationException("目录为空或过大。");
        await response.Content.LoadIntoBufferAsync(limit).ConfigureAwait(false);
        string data=await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        var json=new JavaScriptSerializer{MaxJsonLength=limit,RecursionLimit=32};
        object parsed;
        try{parsed=json.DeserializeObject(data);}
        catch(Exception ex)when(ex is ArgumentException||ex is InvalidOperationException||ex is FormatException||ex is OverflowException){
          throw new InvalidOperationException("模型目录格式无效。");
        }
        if(!(parsed is Json root)||root.ContainsKey("error")||
           !root.TryGetValue("data",out var items)||!(items is object[] rows))throw new InvalidOperationException("未返回标准模型目录。");
        foreach(var row in rows.OfType<Json>()){
          if(!row.TryGetValue("id",out var value)||!(value is string id)||!ModelEntry.ValidId(id)||ModelEntry.Private(id,p.Secret))continue;
          var entry=new ModelEntry{Id=id,Name=row.TryGetValue("name",out var n)?n as string:id};
          ModelEntry.ReadFeatures(entry,row);
          result.Add(entry);
          if(result.Count>4096)throw new InvalidOperationException("目录过大。");
        }
        if(root.TryGetValue("has_more",out var more)&&!(more is bool))throw new InvalidOperationException("目录分页无效。");
        if(!Equals(more,true))return ModelEntry.Merge(result.ToArray(),null,p.Secret);
        after=root.TryGetValue("last_id",out var cursor)?cursor as string:null;
        if(!ModelEntry.ValidId(after)||ModelEntry.Private(after,p.Secret)||!seen.Add(after))break;
      }
      throw new InvalidOperationException("目录分页不完整，保留原选择。");
    }
  }
}
