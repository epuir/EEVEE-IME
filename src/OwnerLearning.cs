using System;
using System.Text.RegularExpressions;
using System.Threading;

namespace EeveeIme {
  internal sealed partial class OwnerMemory {
    // A request keeps just the numeric signals and an immutable style hint.
    // It can count once, only on a successful answer and before any reset.
    internal sealed class Turn {
      readonly OwnerMemory source;
      readonly int generation,topic,tone,detail;
      int done;
      internal readonly string Hint;
      internal Turn(OwnerMemory memory,int epoch,string hint,int group,int voice,int length){
        source=memory;generation=epoch;Hint=hint;topic=group;tone=voice;detail=length;
      }
      internal bool Current=>Volatile.Read(ref source.revision)==generation;
      internal void Complete(){
        if(Interlocked.Exchange(ref done,1)!=0)return;
        lock(source.sync){
          if(!Current||!source.state.Enabled||!source.state.Learn)return;
          var next=source.state.Copy();
          next.Count=Math.Min(1000000,next.Count+1);
          if(topic>0)next.Activities[topic-1]=Math.Min(1000000,next.Activities[topic-1]+1);
          if(next.Tone==0)Vote(next.Tones,tone);
          if(next.Detail==0)Vote(next.Lengths,detail);
          try{source.Save(next,false);}catch(InvalidOperationException){ /* The preview still belongs to the user. */ }
        }
      }
    }
    // Repeated requests reinforce one preference. Opposing cues gradually
    // displace older ones. Neutral requests never create a preference.
    static void Vote(int[] scores,int signal){
      if(signal<=0)return;
      for(int i=0;i<scores.Length;i++)
        scores[i]=i==signal-1?Math.Min(4,scores[i]+1):Math.Max(0,scores[i]-1);
    }
    static readonly Regex[] toneCues={
      new Regex(@"温柔|温和|暖心|亲切|体贴|柔和|贴心"),
      new Regex(@"活泼|俏皮|可爱|幽默|风趣|逗趣|调皮|轻松点|搞笑"),
      new Regex(@"正式|沉稳|严谨|严肃|稳重|商务|专业一点")};
    static readonly Regex[] lengthCues={
      new Regex(@"简短|简洁|精简|简练|简明|短一?些|短一?点|说短|简单一?点|直接一?点|长话短说|言简意赅|一句话|两句话|只说重点|只给结论|直奔主题|直接说重点|不要太长|别太长|别啰嗦"),
      new Regex(@"详细|细致|详尽|多写一?点|展开说|展开讲|讲细|说细|具体一?点|解释清楚|一步一步|分步讲")};
    static int Cue(Regex[] cues,string prompt){
      int found=0;
      for(int i=0;i<cues.Length;i++){
        var match=cues[i].Match(prompt);
        if(!match.Success)continue;
        var prefix=prompt.Substring(0,match.Index);
        if(found!=0||Regex.IsMatch(prefix,@"(?:不|别|无需|避免|勿|禁止|不要|不用|拒绝)(?:再|太|那么|这么|过于|写得|说得|用|很|更|太过){0,3}$"))return 0;
        // Describing a cute cat or an official launch isn't a tone request.
        if(cues==toneCues&&!Regex.IsMatch(prefix,@"(?:语气|口吻|风格|写得|说得|说话|回复|回答|表达|措辞|文案)(?:再|稍微|更|要|请|保持|尽量|偏)?$")&&
          !Regex.IsMatch(prompt.Substring(match.Index+match.Length),@"^(?:一?[点些]|的?(?:语气|口吻|风格|写法|方式|文案|表达|回复|回答|地写|地说)|[，。！？!?]|$)"))continue;
        found=i+1;
      }
      return found;
    }
    static int Category(string request,bool terminal){
      if(terminal||Regex.IsMatch(request,@"代码|编程|函数|脚本|终端|命令行|编译|调试|正则表达式|PowerShell|Python|JavaScript",RegexOptions.IgnoreCase))return 2;
      if(Regex.IsMatch(request,@"回复|回一下|回消息|代写|写一?[封句段]|文案|润色|安利|群里|朋友圈|发给|聊天"))return 1;
      if(Regex.IsMatch(request,@"行程|攻略|旅行|旅游|规划|计划|安排|日程|清单|预算"))return 4;
      if(Regex.IsMatch(request,@"学习|资料|解释|教程|查一?下|怎么|为什么|讲讲|科普|总结|原理|介绍"))return 3;
      return 0;
    }
    static string Style(State s,bool toneAllowed,bool lengthAllowed){
      int voice=toneAllowed?Voice(s):0,detail=lengthAllowed?Length(s):0;
      if(voice==0&&detail==0)return "";
      return "\n仅在用户没有指定、且符合场合时参考以下表达偏好。"+
        (voice==1?"语气温柔自然。":voice==2?"语气轻松活泼。":voice==3?"语气沉稳得体。":"")+
        (detail==1?"尽量简短，先讲重点。":detail==2?"需要时分步讲清细节。":"")+
        "本次指令和既定格式优先。不给代写内容加私人称呼，不谈偏好或记忆，不影响代码、原文翻译和精确值。";
    }
    internal Turn Begin(string prompt,FieldKind field,bool terminal=false,bool style=true){
      if(field!=FieldKind.Text&&field!=FieldKind.Chat||string.IsNullOrWhiteSpace(prompt)||prompt.Length>Writing.DraftLimit)return null;
      lock(sync){
        if(!state.Enabled||DialogueBook.IsSensitive(prompt)||Regex.IsMatch(prompt,@"https?://|www\.",RegexOptions.IgnoreCase))return null;
        // Suppress signals in quotations, code blocks and pasted payloads.
        string own=Regex.Replace(prompt,@"[“「『""‘][^”」』""’]*[”」』""’]|\u0060[^\u0060]*\u0060"," ");
        own=Regex.Split(own,@"[\r\n:：]")[0];
        var group=Category(own,terminal);
        bool exact=terminal||group==2||Regex.IsMatch(own,@"翻译|照抄|原样|一字不改|原封不动");
        int voice=exact?0:Cue(toneCues,own),length=exact?0:Cue(lengthCues,own);
        string hint=exact||!style?"":Style(state,!Array.Exists(toneCues,r=>r.IsMatch(own)),!Array.Exists(lengthCues,r=>r.IsMatch(own)));
        return new Turn(this,revision,hint,group,voice,length);
      }
    }
    internal static bool IsQuery(string prompt)=>Regex.IsMatch(prompt??"",
      @"\A(?:伊布[，, ]*)?(?:查看主人记忆|看看主人记忆|主人记忆|你记得我什么|你都记得我什么|你对我了解多少|你记得我的哪些偏好)[？?。！!]*\z");
    internal string Describe(){
      var data=View();
      if(!data.Enabled)return "主人记忆已关闭。你可以在大模型设置里开启，选择我对你的称呼和说话方式。";
      if(data.Count==0&&data.Tone==0&&data.Detail==0&&data.Learn)
        return data.Greeting+"\n我会先用温柔的语气陪你。以后你常说“简短一点”或“再详细些”，我就会慢慢记住。你随时可以到「主人记忆」里改主意。";
      return data.Greeting+"\n"+data.Summary+"\n"+
        (data.Learn?"我会留意你反复提出的表达要求。":"自动学习已暂停。")+
        "在「大模型设置 → 主人记忆」可以改称呼、调整偏好或清空。";
    }
  }
}
