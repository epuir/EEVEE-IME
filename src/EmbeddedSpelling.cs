using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal partial class PanelApp {
    bool embeddedDraft;
    // The panel's raw edit intentionally disables IMEs. Resolve the last
    // syllables locally, without sending unconfirmed letters to a model.
    internal static int SpellingStart(string draft){
      if(string.IsNullOrEmpty(draft)||draft[0]!='<')return -1;
      int i=draft.Length;
      while(i>1&&draft[i-1]>='a'&&draft[i-1]<='z')i--;
      return i==draft.Length||draft.Length-i>80?-1:i;
    }
    async Task<bool> EmbeddedSpelling(string raw,CancellationToken ct){
      int start=SpellingStart(raw);
      if(!ready||start<0||raw!=keys.Text)return false;
      var spelling=raw.Substring(start);
      var local=memory.Snapshot();
      busy=embeddedDraft=true;
      Label("Caption").Text="拼音 · 选词填入指令";
      Label("ModelTip").Text=KeyHint("PanelSpace")+" 选词，"+KeyHint("Generate")+" 只发送指令正文。";
      try{
        await Task.Delay(32,ct);
        await gate.WaitAsync(ct);
        try{
          var rows=await Task.Run(()=>Lexicon.Guess(spelling,"",true,local,engine,ct),ct);
          if(ct.IsCancellationRequested||closing||keys.Text!=raw)return true;
          var list=rows.Where(x=>x.Kind!="原文").ToList();
          if(list.Count==0)return false;
          choices.ItemsSource=list;choices.SelectedIndex=0;choices.IsHitTestVisible=true;
          B("Confirm").IsEnabled=true;
          return true;
        }finally{gate.Release();}
      }catch(OperationCanceledException){return true;}
      catch(Exception){return false;}
      finally{
        if(!ct.IsCancellationRequested){
          busy=false;
          if(choices.Items.Count==0)embeddedDraft=false;
        }
      }
    }
    void AcceptEmbeddedSpelling(){
      string word=Selected();
      int start=SpellingStart(keys.Text);
      if(start<0||target?.Embedded==null||string.IsNullOrEmpty(word))return;
      keys.Select(start,keys.Text.Length-start);
      InsertPanelText(word);FocusKeys();
    }
  }
}
