using System;
using System.Diagnostics;
using System.Linq;
using System.Text;

namespace EeveeIme {
  // One instance per independent chat request, never shared with the
  // candidate parser, the live search worker or a later user request.
  internal sealed class ChatReply {
    const string More="[[EEVEE_CONTINUE]]";
    const string Protocol="[[EEVEE_";
    internal const string Rules="\n仅对长篇纯文本正文：若本次难以完整输出，请在自然分段处暂停，末尾单独一行写 "+More+
      "，收到续写请求后从断点继续。能一次写完就不写此标记。不要在选项、操作或其他协议输出中使用。";
    internal const string Resume="继续上一次未完的正文，从断点接着写，不要复述前文，不加开场、段号或额外格式。已写完就直接结束。";
    internal const int MaxPart=512*1024;
    const int MaxContinuations=3;
    readonly Action<string> stream;
    readonly Stopwatch timer=new Stopwatch();
    string last;
    bool newLine;
    internal string Text{get;private set;}="";
    internal string Incomplete=>Text.TrimEnd()+"\n\n（回复尚未完成，已保留以上内容，可继续追问。）";
    readonly Func<Exception> invalid;
    internal ChatReply(Action<string> streamText,Func<Exception> invalid){stream=streamText;this.invalid=invalid;}

    string Join(string chunk){
      if(Text.Length==0)return chunk;
      // Models sometimes replay the previous paragraph. Remove only a
      // substantial exact overlap, keeping short repeated code tokens.
      if(Text==chunk||Text.EndsWith(chunk,StringComparison.Ordinal)&&chunk.Length>=8)return Text;
      if(Text.Length>=3&&chunk.StartsWith(Text,StringComparison.Ordinal))return chunk;
      for(int n=Math.Min(2048,Math.Min(chunk.Length,Text.Length));n>=8;n--)
        if(string.CompareOrdinal(Text,Text.Length-n,chunk,0,n)==0)return Text+chunk.Substring(n);
      return Text+(newLine&&!chunk.StartsWith("\n",StringComparison.Ordinal)&&!chunk.StartsWith("\r",StringComparison.Ordinal)?"\n":"")+chunk;
    }
    void Publish(string value){
      if(string.IsNullOrWhiteSpace(value)||value==last)return;
      stream(value);last=value;timer.Restart();
    }
    internal void Delta(StringBuilder buffer){
      if(timer.IsRunning&&timer.ElapsedMilliseconds<65)return;
      timer.Restart();
      Delta(buffer.ToString());
    }
    internal void Delta(string chunk){
      if(!Safe(chunk))return;
      // Hold even a single trailing '[' until the next fragment reveals
      // whether it starts a protocol tag. Structured answers go through
      // the normal final parser and are never previewed as chat text.
      int tag=chunk.IndexOf(Protocol,StringComparison.Ordinal);
      if(tag>=0)chunk=chunk.Substring(0,tag);
      else for(int n=Math.Min(Protocol.Length-1,chunk.Length);n>0;n--)
        if(string.CompareOrdinal(chunk,chunk.Length-n,Protocol,0,n)==0){chunk=chunk.Substring(0,chunk.Length-n);break;}
      if(chunk.Length>0)Publish(Join(chunk));
    }
    static bool Safe(string value)=>!string.IsNullOrWhiteSpace(value)&&value.Length<=MaxPart&&
      value.IndexOf("<think",StringComparison.OrdinalIgnoreCase)<0&&value.IndexOf("</think",StringComparison.OrdinalIgnoreCase)<0&&
      !value.Any(c=>char.IsControl(c)&&c!='\r'&&c!='\n'&&c!='\t');
    // An interrupted stream is only ever presented as incomplete conversation
    // text. Never pass a partial control packet to the command parser.
    internal string Interrupted(string draft=null){
      if(Safe(draft)&&!draft.Contains(Protocol)){
        string clean=draft.TrimEnd();
        for(int n=Math.Min(Protocol.Length-1,clean.Length);n>0;n--){
          if(string.CompareOrdinal(clean,clean.Length-n,Protocol,0,n)==0){clean=clean.Substring(0,clean.Length-n);break;}
        }
        if(clean.Length>0)Text=Join(clean);
      }
      return string.IsNullOrWhiteSpace(Text)?null:Incomplete;
    }
    internal bool Accept(string raw,bool truncated,int turn){
      string body=raw.TrimEnd();
      bool marker=body.EndsWith("\n"+More,StringComparison.Ordinal);
      if(marker)body=body.Substring(0,body.Length-More.Length).TrimEnd('\r','\n');
      else if(truncated)body=raw;
      if(body.Contains(Protocol)){
        if(turn==0)Text=raw.Trim();
        else Text=Incomplete;
        return false;
      }
      string combined=Join(body);
      if(string.IsNullOrWhiteSpace(body)||combined==Text||body.Length>MaxPart){
        if(turn==0)throw invalid();
        Text=Incomplete;return false;
      }
      Text=combined;newLine=marker;
      Publish(Text);
      if(!marker&&!truncated)return false;
      if(turn<MaxContinuations)return true;
      Text=Incomplete;return false;
    }
  }
}
