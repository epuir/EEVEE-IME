using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal partial class PanelApp {
    const string EmbeddedRules="根据用户指令生成一个或多个可直接填入单行输入框的简短文本候选，每行一个，每项最多 300 个字符。只输出候选正文，不加序号、说明或代码围栏。";

    internal static string EmbeddedPrompt(string raw,bool submitted){
      if(!submitted||raw==null||raw.Length<2||raw[0]!='<'||raw[raw.Length-1]!='>')return null;
      return raw.Substring(1,raw.Length-2).Trim();
    }

    internal static List<Candidate> EmbeddedLines(string response){
      var items=new List<Candidate>();
      var seen=new HashSet<string>(StringComparer.Ordinal);
      foreach(var line in (response??"").Split(new[]{"\r\n","\n"},StringSplitOptions.RemoveEmptyEntries)){
        // Reject control characters (including stray CR) instead of flattening or truncating a reply.
        string text=line.Trim(' ','\u3000');
        if(!Native.CanInsert(null,text)||text.StartsWith("\u0060\u0060\u0060",StringComparison.Ordinal))continue;
        bool valid=true;
        for(int i=0;i<text.Length;i++){
          if(!char.IsSurrogate(text[i]))continue;
          if(!char.IsSurrogatePair(text,i)){valid=false;break;}
          i++;
        }
        if(valid&&seen.Add(text))items.Add(new Candidate{Number=(items.Count+1).ToString(),Kind="AI",Text=text});
      }
      return items;
    }

    async Task RefreshEmbeddedWriting(string raw,CancellationToken ct,bool submitted){
      var origin=target;
      var writer=profile;
      bool Current()=>!ct.IsCancellationRequested&&!closing&&!transferring&&target==origin&&
        currentPage=="Compose"&&WritingMode&&writer==profile;
      if(origin?.Embedded==null||!Current())return;
      var caption=Label("Caption");
      var tip=Label("ModelTip");
      caption.Text="兼容输入 · AI 指令 · 仅文字";
      string prompt=EmbeddedPrompt(raw,submitted);
      if(string.IsNullOrEmpty(prompt)){
        tip.Text=prompt==null?"按 "+KeyHint("Generate")+" 只发送本次指令正文，不附截图或其他上下文。":"请在 < > 中输入一条指令。";
        return;
      }
      busy=true;
      tip.Text="正在生成单行候选… "+KeyHint("Cancel")+" 取消";
      try{
        // Keep this request separate from the normal panel's screenshot, project and history pipeline.
        var reply=await service.Chat(writer,EmbeddedRules,prompt,600,ct);
        if(!Current())return;
        var items=EmbeddedLines(reply);
        if(items.Count==0){
          tip.Text="没有可填入的单行候选。请要求更短的内容，每项最多 300 个字符。";
          return;
        }
        choices.ItemsSource=items;
        choices.SelectedIndex=0;
        choices.ScrollIntoView(items[0]);
        choices.IsHitTestVisible=true;
        B("Confirm").IsEnabled=B("Copy").IsEnabled=true;
        if(items.Count>1)EnablePanelChoiceClick();
        tip.Text=items.Count>1?WritingOptionsHint(items.Count,"只填入，不发送"):KeyHint("DraftEnter")+" 填入原窗口，不会自动发送。";
      }catch(OperationCanceledException){
        if(Current())tip.Text="生成已取消或超时。按 "+KeyHint("Generate")+" 重试。";
      }catch(Exception){
        if(Current())tip.Text="生成失败，请检查模型连接后按 "+KeyHint("Generate")+" 重试。";
      }finally{
        if(Current())busy=false;
      }
    }
  }

#if CHECK
  internal static partial class Checks {
    internal static void CheckEmbeddedWriting(){
      Assert(PanelApp.EmbeddedPrompt("<你好>",false)==null&&PanelApp.EmbeddedPrompt("<你好",true)==null&&
        PanelApp.EmbeddedPrompt("你好>",true)==null&&PanelApp.EmbeddedPrompt("< >",true)==""&&
        PanelApp.EmbeddedPrompt("< 打个招呼 >",true)=="打个招呼","兼容指令只取明确提交的正文");
      var items=PanelApp.EmbeddedLines(" 你好 \r\n你好\n\n大家好！\U0001F44B\n"+new string('好',301)+"\n"+new string('好',300));
      Assert(items.Count==3&&items[0].Text=="你好"&&items[1].Text=="大家好！\U0001F44B"&&
        items[2].Number=="3"&&items[2].Text.Length==300,"兼容候选逐行去重，不截断超限行");
      Assert(PanelApp.EmbeddedLines(null).Count==0&&
        PanelApp.EmbeddedLines("a\rb\nx\t\n\u2028a\nb\u2029\nc\0\n\ud800\n\udc00\n\u0060\u0060\u0060").Count==0,
        "兼容候选拒绝控制符、非法字符和代码围栏");
    }
  }
#endif
}
