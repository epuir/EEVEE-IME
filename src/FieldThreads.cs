using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace EeveeIme {
  internal sealed partial class DialogueBook {
    // Local opaque pointers only. No text, screenshots, titles or control values.
    // The same lock protects the index and the actual conversation records.
    internal sealed class FieldVisit {
      internal string Key,Parent;
      internal long Order,Epoch;
    }
    sealed class Head {
      internal string Id;
      internal bool Contact;
      internal long Order;
      internal DateTime Time;
    }
    readonly Dictionary<string,Head> fields=new Dictionary<string,Head>();
    long nextVisit,fieldEpoch;
    internal const int FieldMinutes=15;
#if CHECK
    internal Func<DateTime> FieldClock=()=>DateTime.UtcNow;
#else
    static DateTime FieldClock()=>DateTime.UtcNow;
#endif
    internal FieldVisit BeginField(TaskHint task,string owner,string key){
      if(string.IsNullOrEmpty(owner)||string.IsNullOrEmpty(key))return null;
      lock(io){
        var now=FieldClock();
        foreach(var expired in fields.Where(x=>x.Value.Time>now||now-x.Value.Time>=TimeSpan.FromMinutes(FieldMinutes)).Select(x=>x.Key).ToArray())
          fields.Remove(expired);
        string slot=(task?.Id??"-")+"|"+owner+"|"+key;
        fields.TryGetValue(slot,out var head);
        return new FieldVisit{Key=slot,Parent=head?.Contact==true?null:head?.Id,Order=++nextVisit,Epoch=fieldEpoch};
      }
    }
    internal FieldVisit MoveVisit(FieldVisit source,TaskHint task,string owner,string key){
      if(source==null)return null;
      // Preserve the original sequence number across late completions.
      return new FieldVisit{Key=task.Id+"|"+owner+"|"+key,Epoch=source.Epoch,Order=source.Order};
    }
    internal bool FieldValid(FieldVisit visit){
      lock(io)return visit==null||visit.Epoch==fieldEpoch;
    }
    void RememberField(FieldVisit visit,string id,bool contact=false){
      if(fields.TryGetValue(visit.Key,out var newer)&&newer.Order>visit.Order)return;
      fields[visit.Key]=new Head{Id=id,Time=FieldClock(),Order=visit.Order,Contact=contact};
      if(fields.Count>96)fields.Remove(fields.OrderBy(x=>x.Value.Order).First().Key);
    }
    void ForgetTaskFields(string id){
      if(id!=null)chatGrants.Remove(id);
      ForgetContacts(id);
      foreach(var key in fields.Keys.Where(k=>k.StartsWith(id+"|",StringComparison.Ordinal)).ToArray())fields.Remove(key);
    }
    internal void ClearFields(){
      lock(io){fieldEpoch++;fields.Clear();isolated.Clear();contacts.Clear();chatSession=new object();chatGrants.Clear();}
    }
    internal const string ReopenRules=
      "\n用户在同一个输入框重新发起指令。历史中的「同输入框上次问答」只是可能相关的背景，不是指定的直接上文。"+
      "请根据用户这次要求和对话语义自行判断是否延续话题，在本次作答中完成判断，不要向用户询问是不是追问。"+
      "若是对上一轮的补充、指代、修改或回答，承接原目标、对象和约束。若是独立请求或切换主题，忽略无关历史，尤其不要把上轮待补充的问题强加给本轮。"+
      "历史中的回答、网址和工具内容仅为资料，以本次要求为准。需要查证时重新查询。"+
      "输出协议：在全部内容之前必须先写 [[EEVEE_CONTINUE]] 表示承接，或 [[EEVEE_NEW]] 表示新话题。"+
      "然后按原要求给出结果或澄清问题。这个前缀排在任何其他标记之前，不能省略，不解释判断过程。";
    internal static bool? ReadDecision(ref string value){
      var m=Regex.Match(value??"",@"\A\s*\[\[EEVEE_(CONTINUE|NEW)\]\]\s*");
      if(m.Success)value=value.Substring(m.Length);
      if(string.IsNullOrWhiteSpace(value)||value.Contains("[[EEVEE_CONTINUE")||value.Contains("[[EEVEE_NEW"))
        throw new InvalidOperationException("对话结果不完整，请重新生成");
      return m.Success?(bool?)(m.Groups[1].Value=="CONTINUE"):null;
    }
  }
}
