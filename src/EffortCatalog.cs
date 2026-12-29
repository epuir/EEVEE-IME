using System;
using System.Linq;

namespace EeveeIme {
  internal static partial class ReasoningPolicy {
    // Catalog selections belong to the model snapshot for this turn. Only
    // protocol strings are persisted. A reordered catalog cannot change them.
    const int Offset=16;
    internal const int MaxOptions=20;
    internal static bool CatalogCode(int n)=>n>=Offset&&n<Offset+MaxOptions;
    internal static bool Dynamic(ModelProfile p)=>p?.EffortLevels?.Length>0;
    internal static void Validate(ModelProfile p){
      if(p.EffortLevels!=null&&(!ModelEntry.ValidLevels(p.EffortLevels)||p.EffortLevels.Any(x=>ModelEntry.Private(x,p.Secret))))
        throw new ArgumentException("请核对思考档位，每项最多 32 位英文、数字或 ._-，最多 20 项，不能重复。");
    }
    internal static string[] Scale(ModelProfile p){
      if(Dynamic(p))return new[]{p.SupportsEffortPicker?"自动":p.Adapter.EffortZero}.Concat(p.EffortLevels).ToArray();
      return p?.Has(ModelFeatures.TextThinking)==true&&!p.SupportsEffortPicker?PanelApp.TextLevels:Labels;
    }
    static int Find(ModelProfile p,string raw)=>string.IsNullOrEmpty(raw)?0:1+Array.IndexOf(p.EffortLevels,raw);
    internal static int Selected(ModelProfile p,bool typing=false){
      if(!Dynamic(p))return p?.Has(ModelFeatures.TextThinking)==true&&!p.SupportsEffortPicker?
        (typing?LegacyTyping(p):(int)p.CommandThinking):PanelApp.ReadDefaultEffort(p?.DefaultEffort);
      var chosen=typing?p.TypingSelection:p.EffortSelection;
      if(chosen!=null)return Find(p,chosen);
      if(p.SupportsEffortPicker){
        int prior=PanelApp.ReadDefaultEffort(p.DefaultEffort);
        return prior==0?0:Find(p,names[prior]);
      }
      if(p.Adapter.LegacyTextScale(p)){
        int prior=typing?LegacyTyping(p):p.ProCommandThinking;
        if(prior==0)return 0;
        int existing=Find(p,LegacyWire((Thinking)prior));
        if(existing>0)return existing;
      }
      return Find(p,p.SuggestedEffort);
    }
    static int LegacyTyping(ModelProfile p)=>p.TypingThinking is int n&&Enum.IsDefined(typeof(Thinking),n)?n:(int)Thinking.Max;
    internal static string SelectedId(ModelProfile p,int choice){
      if(choice<0||choice>p.EffortLevels.Length)throw new InvalidOperationException("思考档位已变化，请重新选择。");
      return choice==0?"":p.EffortLevels[choice-1];
    }
    internal static int Encode(ModelProfile p,int choice){
      if(!Dynamic(p))return choice;
      SelectedId(p,choice);
      return choice==0?0:Offset+choice-1;
    }
    internal static int DefaultCode(ModelProfile p,bool typing=false)=>Encode(p,Selected(p,typing));
    static string Raw(ModelProfile p,int code){
      if(!Dynamic(p)||!CatalogCode(code)||code-Offset>=p.EffortLevels.Length)
        throw new InvalidOperationException("思考档位已变化，请重新选择。");
      return p.EffortLevels[code-Offset];
    }
    internal static int Priority(ModelProfile p,int code){
      if(!CatalogCode(code))return code;
      switch(Raw(p,code).ToLowerInvariant()){
        case "none":case "off":case "minimal":case "low":return 1;
        case "medium":case "normal":return 2;
        case "high":return 3;
        case "xhigh":case "ultra":case "max":return 4;
      }
      return code-Offset+1==p.EffortLevels.Length?4:2;
    }
    internal static Thinking Budget(ModelProfile p,Thinking value){
      if(!CatalogCode((int)value))return value;
      int n=Priority(p,(int)value);
      return n==4?Thinking.Max:n==3?Thinking.High:Thinking.Low;
    }
    static string LegacyWire(Thinking value)=>value==Thinking.Max?"max":value==Thinking.High?"high":value==Thinking.Low?"low":null;
    internal static string TextWire(ModelProfile p,Thinking value){
      if(value==Thinking.Off)return null;
      if(CatalogCode((int)value))return Raw(p,(int)value);
      var raw=LegacyWire(value);
      if(raw==null||p.EffortLevels!=null&&!p.EffortLevels.Contains(raw))
        throw new InvalidOperationException("当前模型不支持所选思考档位，请重新选择。");
      return raw;
    }
    internal static string Wire(ModelProfile p,int level){
      if(p?.EffortLevels==null)return Wire(level);
      if(p.EffortLevels.Length==0)return null;
      if(CatalogCode(level))return Raw(p,level);
      // Legacy requests and Auto use an estimated priority. Only send
      // values actually declared by this model.
      var raw=Wire(level);
      if(p.EffortLevels.Contains(raw))return raw;
      var choices=p.EffortLevels;
      return choices.OrderBy(n=>Math.Abs(Priority(p,Offset+Array.IndexOf(choices,n))-level))
        .ThenBy(n=>n==p.SuggestedEffort?0:1).First();
    }
    internal static string Display(ModelProfile p,int level)=>Dynamic(p)?Wire(p,level):
      level>=0&&level<Labels.Length?Labels[level]:"";
    internal static string TextDisplay(ModelProfile p,Thinking value)=>Dynamic(p)?TextWire(p,value)??p.Adapter.EffortZero:
      PanelApp.TextLevels[(int)value];
    internal static int DefaultLevel(ModelProfile p,int fallback=1){
      int level=p.SupportsEffortPicker?DefaultCode(p):0;
      return level==0?fallback:level;
    }
    internal static int ForRole(ModelProfile p,string input)=>p.SupportsEffortPicker?
      Resolve(DefaultCode(p),input,true,false,false,false,false):1;
    internal static int Index(ModelProfile p,int code)=>Dynamic(p)?Find(p,Wire(p,code)):code;
    internal static bool UnwrapCatalog(ref string message,ModelProfile p,bool bound,ref Thinking? text,ref int? level){
      if(!message.StartsWith("i~R",StringComparison.Ordinal))return true;
      if(text.HasValue||level.HasValue||!bound||!Dynamic(p)||!p.HasCommandPicker||
          message.Length<8||message[4]!='\t'||message[5]!='i')return false;
      int index=message[3]-'A';
      if(index<0||index>p.EffortLevels.Length)return false;
      int value=Encode(p,index);
      if(p.SupportsEffortPicker)level=value;else text=(Thinking)value;
      message=message.Substring(5);
      return true;
    }
  }
}
