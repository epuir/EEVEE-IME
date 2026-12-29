using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using JsonMap=System.Collections.Generic.Dictionary<string,object>;

namespace EeveeIme {
  internal sealed partial class ModelService {
    // Only a terminal Responses event or an explicit [DONE] commits an answer.
    // The interim callbacks are display-only and never expose connector payloads.
    internal static async Task<string> ReadAioaEvents(HttpContent body,Func<bool> current,Action<string> lines,
        Action<string> stream,Action<int> progress,CancellationToken ct,Action<string> summary=null,
        Action<string> interrupted=null,GenerationClock clock=null){
      void Guard(){
        ct.ThrowIfCancellationRequested();
        if(current?.Invoke()==false)throw new InvalidOperationException(ModelFailure.Changed);
      }
      Guard();
      var events=new AioaStream(lines,stream,progress,summary,clock);
      try{
        using(var source=await body.ReadAsStreamAsync().ConfigureAwait(false))
        using(var reader=new StreamReader(source,new UTF8Encoding(false,true),false,4096))
        using(ct.Register(source.Dispose)){
          // Bound even a server sending a single unbroken line. Handle LF, CRLF
          // and CR across buffer boundaries without buffering the entire response.
          var row=new StringBuilder();
          var buffer=new char[4096];
          int total=0,count;
          bool cr=false;
          while((count=await reader.ReadAsync(buffer,0,buffer.Length).ConfigureAwait(false))>0){
            Guard();
            total+=count;
            if(total>16*AioaStream.Limit)throw AioaStream.TooLong();
            for(int i=0;i<count;i++){
              char ch=buffer[i];
              if(ch=='\n'&&cr){cr=false;continue;}
              cr=ch=='\r';
              if(!cr&&ch!='\n'){
                if(row.Length>=AioaStream.Limit)throw AioaStream.TooLong();
                if(total-count+i!=0||ch!='\uFEFF')row.Append(ch);
                continue;
              }
              Guard();
              if(events.Line(row.ToString())){Guard();return events.Finish();}
              row.Clear();
            }
          }
          Guard();
          if(events.Line(row.ToString())||events.Line("")){Guard();return events.Finish();}
          throw new ModelFailure("AIOA 流式响应中断，未采用部分结果。",partial:events.Partial(),interrupted:true);
        }
      }catch(Exception)when(ct.IsCancellationRequested){
        interrupted?.Invoke(events.Partial());
        throw new OperationCanceledException(ct);
      }
      catch(DecoderFallbackException){throw new InvalidOperationException("AIOA 返回了无效的 UTF-8 数据。");}
      catch(Exception e)when(e is IOException||e is HttpRequestException||e is ObjectDisposedException){
        Guard();
        interrupted?.Invoke(events.Partial());
        throw;
      }
    }

    internal static async Task<string> ReadAioaJson(HttpContent body,Func<bool> current,Action<string> summary,CancellationToken ct,Action<string> pending=null){
      void Guard(){
        ct.ThrowIfCancellationRequested();
        if(current?.Invoke()==false)throw new InvalidOperationException(ModelFailure.Changed);
      }
      Guard();
      try{
        using(var source=await body.ReadAsStreamAsync().ConfigureAwait(false))
        using(var reader=new StreamReader(source,new UTF8Encoding(false,true),false,4096))
        using(ct.Register(source.Dispose)){
          var json=new StringBuilder();
          var block=new char[4096];
          int n;
          while((n=await reader.ReadAsync(block,0,block.Length).ConfigureAwait(false))>0){
            Guard();
            if(json.Length+n>AioaStream.Limit)throw AioaStream.TooLong();
            json.Append(block,0,n);
          }
          Guard();
          var events=new AioaStream(null,null,null,summary);
          if(!events.Json(json.ToString().TrimStart('\uFEFF').Trim(),pending))return null;
          Guard();
          return events.Finish();
        }
      }catch(Exception)when(ct.IsCancellationRequested){throw new OperationCanceledException(ct);}
      catch(DecoderFallbackException){throw new InvalidOperationException("AIOA 返回了无效的 UTF-8 数据。");}
    }

    sealed class AioaStream {
      internal const int Limit=1024*1024;
      readonly JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=Limit,RecursionLimit=48};
      readonly StringBuilder frame=new StringBuilder(),text=new StringBuilder();
      readonly Action<string> lines,stream;
      readonly Action<int> progress;
      readonly Stopwatch clock=Stopwatch.StartNew();
      string name="",previous;
      int partStart;
      bool previewed;
      readonly SummaryParts summaries;
      readonly GenerationClock budget;
      internal AioaStream(Action<string> lines,Action<string> stream,Action<int> progress,Action<string> summary,
        GenerationClock budget=null){
        this.budget=budget;
        this.lines=lines;this.stream=stream;this.progress=progress;
        if(summary!=null)summaries=new SummaryParts(summary);
      }
      internal static InvalidOperationException TooLong()=>new InvalidOperationException("AIOA 响应过长，已停止。");
      static InvalidOperationException Invalid()=>new InvalidOperationException("AIOA 返回了无效的响应数据，未采用部分结果。");
      static InvalidOperationException Failed()=>new InvalidOperationException("AIOA 请求失败或输出不完整，请检查所选服务的权限并重试。");
      static object Field(JsonMap obj,string key)=>obj!=null&&obj.TryGetValue(key,out var val)?val:null;
      static string Str(JsonMap obj,string key)=>Field(obj,key) as string;
      internal bool Line(string row){
        if(row.Length==0)return Dispatch();
        if(row.StartsWith("event:",StringComparison.Ordinal)){
          if(frame.Length>0&&Dispatch())return true;
          name=row.Substring(6).Trim();
        }else if(row.StartsWith("data:",StringComparison.Ordinal)){
          string data=row.Substring(5).Trim();
          // Some gateways use newline-delimited events without blank separators.
          if(frame.Length>0&&frame[frame.Length-1]=='}'&&
             (data.StartsWith("{",StringComparison.Ordinal)||data=="[DONE]")&&Dispatch())return true;
          if(frame.Length+data.Length+1>Limit)throw TooLong();
          if(frame.Length>0)frame.Append('\n');
          frame.Append(data);
        }
        return false;
      }
      bool Dispatch(){
        string kind=name;name="";
        if(kind=="error"||kind=="response.failed"||kind=="response.cancelled"||
           kind=="response.incomplete"&&frame.Length==0)throw Failed();
        if(frame.Length==0)return false;
        string data=frame.ToString();frame.Clear();
        if(data=="[DONE]")return true;
        var obj=Decode(data);
        return Dispatch(kind,obj);
      }
      JsonMap Decode(string data){
        if(data.Length==0||data[0]!='{'||data[data.Length-1]!='}')throw Invalid();
        JsonMap obj;
        try{obj=json.DeserializeObject(data) as JsonMap;}
        catch(Exception ex)when(ex is ArgumentException||ex is InvalidOperationException||ex is FormatException||ex is OverflowException){
          throw Invalid();
        }
        return obj??throw Invalid();
      }
      internal bool Json(string data,Action<string> pending){
        var obj=Decode(data);
        if(pending!=null&&Str(obj,"status")=="in_progress"&&Field(obj,"error")==null&&
           Str(obj,"id") is string id&&Regex.IsMatch(id,@"\Aresp_[0-9a-f]{32}\z")){
          pending(id);return false;
        }
        if(Str(obj,"status")=="incomplete")throw Incomplete(obj);
        if(Str(obj,"status")!="completed")throw Failed();
        Complete(obj);
        return true;
      }
      void Complete(JsonMap result){
        if(result==null)throw Invalid();
        if(Str(result,"status")=="incomplete")throw Incomplete(result);
        if(Field(result,"error")!=null||Field(result,"incomplete_details")!=null||
           result.ContainsKey("status")&&Str(result,"status")!="completed")throw Failed();
        string final=FinalText(result);
        if(final!=null){text.Clear();Append(final);}
        summaries?.Final(Field(result,"output") as object[]);
      }
      // Only a documented output limit can resume. A premature EOF is
      // display-only. Refusals, failed tools and filtering expose no draft.
      InvalidOperationException Incomplete(JsonMap result){
        if(Field(result,"error")!=null||
            Str(Field(result,"incomplete_details") as JsonMap,"reason")!="max_output_tokens")return Failed();
        return Truncated(FinalText(result,true));
      }
      ModelFailure Truncated(string final=null)=>new ModelFailure("AIOA 输出达到长度上限，内容未完成。",
        partial:Partial(final),truncated:true);
      internal string Partial(string final=null){
        var draft=SafeDraft(final??text.ToString())?.Trim();
        if(string.IsNullOrEmpty(draft))return null;
        foreach(char c in draft)if(char.IsControl(c)&&c!='\t'&&c!='\n'&&c!='\r')return null;
        return draft;
      }
      bool Dispatch(string kind,JsonMap obj){
        if(Field(obj,"error")!=null||Str(obj,"status")=="failed")throw Failed();
        if(Str(obj,"role") is string source&&source!="assistant")return false;
        string type=Str(obj,"type");
        if(kind==""||kind=="message")kind=type??"";
        else if(type!=null&&type!=kind)throw Invalid();
        if(Str(obj,"status")=="incomplete")throw Incomplete(obj);
        switch(kind){
          case "response.incomplete":throw Incomplete(Field(obj,"response") as JsonMap??obj);
          case "error":case "response.failed":case "response.cancelled":
          case "response.refusal.delta":case "response.refusal.done":throw Failed();
          case "response.output_text.delta":case "text_delta":case "delta":
            Append(Str(obj,"delta")??Str(obj,"text")??Str(Field(obj,"delta") as JsonMap,"content")??throw Invalid());
            break;
          case "response.output_text.done":
            // A done event is the complete content part, never another delta.
            if(Str(obj,"text") is string done){
              text.Length=partStart;
              Append(done);
            }
            partStart=text.Length;
            break;
          case "response.completed":
            Complete(obj.ContainsKey("response")?Field(obj,"response") as JsonMap:obj);
            return true;
          case "response.reasoning_summary_part.added":case "response.reasoning_summary_part.done":
          case "response.reasoning_summary_text.delta":case "response.reasoning_summary_text.done":
          case "response.output_item.done":
            if(kind=="response.reasoning_summary_text.delta"&&!string.IsNullOrEmpty(Str(obj,"delta")))budget?.Renew();
            summaries?.Event(kind,obj);
            break;
          case "response.reasoning_text.delta":
            if(!string.IsNullOrEmpty(Str(obj,"delta")))budget?.Renew();
            break;
          case "":
            if(Str(obj,"delta") is string delta)Append(delta);
            else if(Field(obj,"choices") is object[] choices&&choices.Length>0){
              var first=choices[0] as JsonMap;
              string finish=Str(first,"finish_reason");
              if(finish!=null&&finish!="stop"&&finish!="length")throw Failed();
              var part=Field(first,"delta") as JsonMap;
              if(Str(part,"role") is string role&&role!="assistant"||Field(part,"refusal")!=null)throw Failed();
              Append(Str(part,"content")??"");
              if(finish=="length")throw Truncated();
            }
            break;
          // Agent, tool, reasoning and annotation events are not user output.
        }
        return false;
      }
      // A public summary may arrive several times (deltas, a full part, the
      // finished item, then the final response). Full snapshots replace their
      // own slots. No tool argument, raw reasoning or annotation is inspected.
      sealed class SummaryParts {
        const int MaxChars=128*1024,MaxParts=512;
        readonly SortedDictionary<long,StringBuilder> parts=new SortedDictionary<long,StringBuilder>();
        readonly Action<string> show;
        readonly Stopwatch timer=Stopwatch.StartNew();
        int total;
        string previous;
        internal SummaryParts(Action<string> show){this.show=show;}
        static int Index(JsonMap row,string key)=>Field(row,key) is int n&&n>=0?n:0;
        static string SummaryText(JsonMap part)=>Str(part,"type")=="summary_text"?Str(part,"text"):null;
        void Set(int item,int part,string value,bool add=false){
          if(string.IsNullOrEmpty(value))return;
          long key=((long)item<<32)|(uint)part;
          if(!parts.TryGetValue(key,out var slot)){
            if(parts.Count>=MaxParts)return;
            parts[key]=slot=new StringBuilder();
          }
          if(!add){total-=slot.Length;slot.Clear();}
          int count=Math.Min(MaxChars-total,value.Length);
          if(count>0&&char.IsHighSurrogate(value[count-1]))count--;
          slot.Append(value,0,count);total+=count;
        }
        void Item(int index,JsonMap item){
          if(Str(item,"type")!="reasoning"||!(Field(item,"summary") is object[] values))return;
          for(int i=0;i<values.Length&&i<MaxParts;i++)Set(index,i,SummaryText(values[i] as JsonMap));
        }
        internal void Event(string kind,JsonMap obj){
          int item=Index(obj,"output_index"),part=Index(obj,"summary_index");
          switch(kind){
            case "response.output_item.done":Item(item,Field(obj,"item") as JsonMap);break;
            case "response.reasoning_summary_text.delta":Set(item,part,Str(obj,"delta"),true);break;
            case "response.reasoning_summary_text.done":Set(item,part,Str(obj,"text"));break;
            default:Set(item,part,SummaryText(Field(obj,"part") as JsonMap));break;
          }
          if(previous==null||timer.ElapsedMilliseconds>=85)Publish();
        }
        internal void Final(object[] output){
          if(output==null)return;
          for(int i=0;i<output.Length;i++)Item(i,output[i] as JsonMap);
        }
        internal void Publish(){
          if(total==0)return;
          var all=new StringBuilder();
          foreach(var part in parts.Values){
            if(part.Length==0)continue;
            if(all.Length>0)all.Append("\n\n");
            all.Append(part);
          }
          string value=all.ToString().Trim();
          if(value.Length==0||value==previous||value.Contains("<think>"))return;
          previous=value;timer.Restart();show(value);
        }
      }
      static string FinalText(JsonMap result,bool incomplete=false){
        if(Str(result,"output_text") is string flat)return flat;
        if(!(Field(result,"output") is object[] items))return null;
        var answer=new StringBuilder();
        foreach(var item in items){
          if(!(item is JsonMap message)||Str(message,"type")!="message"||
             Str(message,"role") is string role&&role!="assistant"||!(Field(message,"content") is object[] parts))continue;
          if(Str(message,"status") is string status&&status!="completed"&&!(incomplete&&status=="incomplete"))throw Failed();
          foreach(var value in parts){
            var part=value as JsonMap;
            if(Str(part,"type")=="refusal")throw Failed();
            if(Str(part,"type")=="output_text")answer.Append(Str(part,"text")??throw Invalid());
          }
        }
        return answer.Length==0?null:answer.ToString();
      }
      void Append(string delta){
        if(delta.Length==0)return;
        budget?.Renew();
        if(text.Length+delta.Length>Limit)throw TooLong();
        text.Append(delta);
        bool line=lines!=null&&delta.Contains("\n");
        if(!line&&previewed&&clock.ElapsedMilliseconds<85)return;
        previewed=true;clock.Restart();
        if(!line&&stream==null&&progress==null)return;
        Publish(text.ToString().TrimStart(),line);
      }
      void Publish(string value,bool line){
        if(value.Length==0||value==previous||value[0]=='<'||value.Contains("<think>")||
          value.Contains(ToolPrefix)||ToolPrefix.StartsWith(value,StringComparison.Ordinal))return;
        previous=value;
        progress?.Invoke(value.Length);
        if(value[0]=='[')return;
        int end=line?value.LastIndexOf('\n'):-1;
        if(end>=0)lines?.Invoke(value.Substring(0,end).TrimEnd('\r'));
        stream?.Invoke(value);
      }
      static string Visible(string value)=>Regex.Replace(value,@"<think>[\s\S]*?(?:</think>|\z)","").Trim();
      internal string Finish(){
        var answer=Visible(text.ToString());
        if(answer.Length==0)throw new ModelFailure("AIOA 没有返回可用文字，请检查授权或调整查询。",completedEmpty:true);
        summaries?.Publish();
        Publish(answer,false);
        return answer;
      }
    }
  }
}
