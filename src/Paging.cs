using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace EeveeIme {
  internal partial class PanelApp {
    readonly List<List<Candidate>> pageCache=new List<List<Candidate>>();
    readonly List<string> previousChoices=new List<string>();
    int pageIndex;
    bool generating,exhausted;
    void ResetPager(){
      pageCache.Clear();previousChoices.Clear();pageIndex=0;
      exhausted=generating=false;
      if(choices.Items.Count==0||string.IsNullOrWhiteSpace(keys.Text))Show("Pager",false);
    }
    void UpdatePager(){
      bool show=choices.Items.Count>0;
      Show("Pager",show);
      if(!show)return;
      var items=choices.Items.Cast<Candidate>().ToList();
      if(pageIndex==pageCache.Count)pageCache.Add(items);else pageCache[pageIndex]=items;
      B("PreviousPage").IsEnabled=!generating&&pageIndex>0;
      B("NextPage").IsEnabled=!generating&&(!exhausted||pageIndex+1<pageCache.Count);
      Label("PageNumber").Text=(pageIndex+1).ToString();
    }
    void TrackPage(){
      foreach(var c in choices.Items.Cast<Candidate>()){
        if(!previousChoices.Contains(c.Text))previousChoices.Add(c.Text);
      }
    }
    async void TurnPage(int step){
      if(currentPage!="Compose"||generating||busy||pending==null||choices.Items.Count==0)return;
      int dest=pageIndex+step;
      if(dest<0||dest>=pageCache.Count&&exhausted)return;
      var request=pending;var ct=request.Token;
      CancelExpand();userPicked=true;
      bool fresh=dest>=pageCache.Count;
      if(fresh){
        TrackPage();
        string raw=keys.Text.Trim(),ctx=context.Text;
        bool isFull=full;string[] skip=previousChoices.ToArray();
        generating=true;UpdatePager();
        B("Expand").IsEnabled=false;
        Label("Caption").Text="正在生成新候选…";
        try{
          await gate.WaitAsync(ct);
          List<Candidate> more;
          try{more=await Task.Run(()=>Lexicon.Regenerate(raw,ctx,isFull,skip,engine,ct),ct);}
          finally{gate.Release();}
          if(closing||ct.IsCancellationRequested||request!=pending||currentPage!="Compose")return;
          if(more.Count==0){
            exhausted=true;Label("Caption").Text="没有更多不同的候选了";return;
          }
          pageCache.Add(more);
        }catch(OperationCanceledException){return;}
         catch{if(!ct.IsCancellationRequested)Label("Caption").Text="生成失败，请重试";return;}
         finally{
          if(request==pending&&!closing){
            generating=false;B("Expand").IsEnabled=ready;
            if(!ct.IsCancellationRequested)UpdatePager();
          }
        }
      }
      pageIndex=dest;choices.ItemsSource=pageCache[dest];choices.SelectedIndex=0;
      choices.ScrollIntoView(choices.Items[0]);Label("Caption").Text=dest==0?"候选":"新候选";
      UpdatePager();ModelHint();FocusKeys();
      if(fresh&&profile.Extended()&&profile.Auto&&keys.Text.Trim().Length>=(target?.App!=null?2:3)){
        userPicked=false;Expand(true);
      }
    }
  }
}
