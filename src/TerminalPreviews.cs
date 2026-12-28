using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  // Keep only the filtered text the user can inspect. The normal writing
  // packet carries a random, single-use reference, never a transcript.
  internal sealed class TerminalPreviews {
    sealed class Entry {
      internal string Id,App,Window,Pane;
      internal IntPtr Focus;
      internal ModelProfile Writer;
      internal TerminalExcerpt Excerpt;
      internal long Until;
    }
    readonly List<Entry> entries=new List<Entry>();
    readonly Stopwatch clock=Stopwatch.StartNew();
    const int Lifetime=300000;
    bool sweeping;
    async Task Sweep(){
      for(;;){
        await Task.Delay(30000).ConfigureAwait(false);
        lock(entries){
          entries.RemoveAll(e=>e.Until<=clock.ElapsedMilliseconds);
          if(entries.Count==0){sweeping=false;return;}
        }
      }
    }
    internal string Save(WindowShot source,ModelProfile writer,TerminalExcerpt excerpt){
      if(!writer.ContextEnabled||string.IsNullOrEmpty(source.TerminalPane)||excerpt==null||string.IsNullOrWhiteSpace(excerpt.Text)||
          excerpt.Text.Length>8000)return "!\t未读到可用输出";
      var entry=new Entry{Id=Guid.NewGuid().ToString("N"),App=source.EditorTarget.App,
        Window=source.ConversationWindow,Focus=source.EditorTarget.Focus,Pane=source.TerminalPane,
        Writer=writer,Excerpt=excerpt,Until=clock.ElapsedMilliseconds+Lifetime};
      lock(entries){
        if(entries.Count>=12)entries.RemoveAt(0);
        entries.Add(entry);
        if(!sweeping){sweeping=true;_=Sweep();}
      }
      return "+\t"+entry.Id+"\t"+(excerpt.Redacted?"1":"0")+"\t"+excerpt.Text;
    }
    internal async Task<TerminalExcerpt> Take(string id,WindowShot source,ModelProfile writer,string app,CancellationToken ct){
      Entry entry;
      lock(entries){
        entry=entries.Find(e=>e.Id==id);
        if(entry==null)return null;
        entries.Remove(entry);
      }
      if(entry.Writer!=writer||!writer.ContextEnabled||entry.App!=app||entry.App!=source.EditorTarget.App||
         entry.Window!=source.ConversationWindow||entry.Focus!=source.EditorTarget.Focus||
         entry.Until<=clock.ElapsedMilliseconds||!await source.SameTerminalPane(entry.Pane,ct).ConfigureAwait(false))return null;
      return writer.ContextEnabled&&entry.Until>clock.ElapsedMilliseconds&&source.Current()?entry.Excerpt:null;
    }
  }

  internal partial class PanelApp {
    readonly TerminalPreviews terminalPreviews=new TerminalPreviews();
    async Task<string> CaptureTerminalPreview(uint caller,string message,CancellationToken ct){
      var fields=message.Split('\t');
      var writer=profile;
      if(fields.Length!=3||caller==0||!terminalContext||closing||!writer.ContextEnabled)return "!\t终端读取未开启";
      var app=AppScope.FromProcess(caller);
      if(TerminalCommand.Host(app,FieldKind.Text)==null)return "!\t请在终端输入区读取";
      var origin=WindowShot.BindWriting(caller,fields[1],fields[2]);
      if(origin==null||await origin.Field(FieldKind.Text,ct).ConfigureAwait(false)!=FieldKind.Text)
        return "!\t终端已切换或受保护";
      return await PreviewTerminal(origin,app,ct,writer).ConfigureAwait(false);
    }
    async Task<string> PreviewTerminal(WindowShot origin,string app,CancellationToken ct,ModelProfile writer){
      bool Enabled()=>!closing&&terminalContext&&profile==writer&&writer.ContextEnabled;
      if(!Enabled())return "!\t终端读取未开启";
      try{
        var excerpt=await origin.TerminalText(app,false,Enabled,ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if(!Enabled()||!origin.Current())return "!\t终端或设置已变化";
        if(excerpt==null)return "!\t"+origin.TerminalReadFailure;
        return terminalPreviews.Save(origin,writer,excerpt);
      }catch(InvalidOperationException ex){
        // Return fixed labels only. A provider exception can contain user data.
        if(ex.Message.Contains("敏感"))return "!\t内容敏感，已阻止发送";
        if(ex.Message.Contains("脱敏"))return "!\t脱敏超时，请重读";
        if(ex.Message.Contains("终端输入区"))return "!\t输入区受保护或不可读";
        return "!\t终端、分屏或设置已变化";
      }catch(Exception)when(!ct.IsCancellationRequested){return "!\t读取失败，请重读";}
    }
  }
}
