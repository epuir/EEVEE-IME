using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;

namespace EeveeIme {
  internal partial class PanelApp {
    sealed partial class CommandTurn {
      PublicSearch search;
      SiteMemory.Visit site;
      CommandChoice directHome;
      PageCandidate[] kept;
      CommandChoice[] pinned;
      string ReadLinks(string raw,out string ask,string[] lines=null){
        if(lines==null&&search.CanChoose)lines=CommandChoice.Split(ref raw);
        ask=NavigationQuestion(raw,prompt);
#if CHECK
        CodexText.TestTiming?.Invoke("address reply: search="+search.Used+" retry="+search.Retrying+" ask="+(ask!=null)+" options="+(lines?.Length??0)+" body chars="+raw.Length);
#endif
        var rows=CommandChoice.Parse(lines,FieldKind.Address,prompt,search,paged:paged);
        if(rows?.Length>0){ask=null;picks=rows;return rows[0].Value;}
        if(ask!=null){SetChoices(CommandChoice.Parse(lines,FieldKind.Address,prompt,search,replies:true,paged:paged));return null;}
        var verified=search.VerifiedLink(raw);
        if(verified!=null)picks=null;
        return verified;
      }
      // Parse only completed final-answer rows. The public helper's search
      // snippets and the private planner's intermediate tool messages never
      // enter this path. All values pass the final answer's evidence checks.
      void PublishLinks(CommandChoice[] rows){
        ct.ThrowIfCancellationRequested();
        if(rows==null||rows.Length==0||!beforeSend())return;
        rows=PageList(rows);
        if(rows==null)return;
        if(visible==null){
          picks=rows;
          var initial=Finish(rows[0].Value);
          if(string.IsNullOrEmpty(firstId))return;
          visibleWire=initial;
        }else{
          rows=ChoiceRefill.Merge(visible,rows,true,paged);
          if(rows.Length<=visible.Length)return;
          var updated="候选答案\n"+CommandChoice.Describe(rows);
          if(!log.ExtendChoices(null,firstId,firstRecord,updated,visit,ct,PageRows(rows)))return;
          firstRecord=updated;
          hostApp.sites.Offer(site,firstId,search,rows);
          visibleWire=CommandChoice.Encode(firstId,firstContext,rows,chat.CanDescribe,paged);
        }
        visible=chat.Options=rows;
        chat.ChoosingLink=true;
        if(beforeSend())chat.Progress(visibleWire,rows);
      }
      void StreamNavigation(){
        if(address&&!discuss&&!ValueOnly&&chat?.CanChoose==true&&chat.StreamChoices&&chat.Progress!=null&&
           !string.IsNullOrEmpty(owner)&&!DialogueBook.IsSensitive(prompt)){
          if(directHome!=null)PublishLinks(new[]{directHome});
          else if(!rejected&&(automatic||parent.Length==0))
            search.InitialLink=row=>{
              if(automatic){continued=false;parent="";}
              PublishLinks(new[]{row});
            };
          stream=raw=>{
            ct.ThrowIfCancellationRequested();
            if(!search.Used||!paged&&visible?.Length==CommandChoice.PageSize||!raw.Contains(CommandChoice.Tag))return;
            bool? decision=null;
            if(automatic){
              try{decision=DialogueBook.ReadDecision(ref raw);}
              catch(InvalidOperationException){return;}
              if(continued.HasValue&&decision.HasValue&&decision!=continued)return;
            }
            var lines=CommandChoice.Split(ref raw);
            if(!string.IsNullOrWhiteSpace(raw))return;
            var rows=CommandChoice.Parse(lines,FieldKind.Address,prompt,search,paged:paged);
            if(rows.Length==0)return;
            if(visible==null&&decision.HasValue){
              continued=decision;
              if(continued==false)parent="";
            }
            PublishLinks(rows);
          };
        }
      }

      Task<string> OfferLinks(string link){
        if(!address||chat?.CanChoose!=true||search?.CanChoose!=true){
          // Ranking can use several verified sources even when an older
          // caller can only consume a single value.
          picks=null;
          return Task.FromResult(Finish(search?.Home?.Value??link));
        }
        var rows=link==null?null:picks??new[]{new CommandChoice(link)};
        complete=true; // Only verified sources may appear. No generic text refill.
        if(visible!=null){
          if(link!=null)PublishLinks(rows);
          return Offer(visible);
        }
        var list=PageList(rows);
        if(list==null)return Task.FromResult("!\t新网址过长，已保留原列表");
        if(list.Length==1&&picks!=null&&!discuss){
          picks=list;
          return Task.FromResult(Finish(list[0].Value));
        }
        return Offer(list);
      }
      bool ExtendedLookup=>ReasoningPolicy.Priority(writer,level)==4||ReasoningPolicy.Budget(writer,thinking)==Thinking.Max;
      Task<string> Navigate(string role,string input,int tokens,CancellationToken token)=>
        hostApp.service.Navigate(writer,search,role,input,tokens,beforeSend,thinking,level,stream,UpdateSummary,changeRule,token);

      async Task<string> ReadNavigation(){
        // If the web worker failed to copy a URL or timed out after
        // retrieving results, rank a bounded list from this lookup only.
        // No second web search, file tools, screenshot or typing lane.
        async Task<string> RecoverLinks(){
          if(!address||!search.HasMenu||search.MenuOffered&&!unavailable)return null;
          int limit=ExtendedLookup?(int)Math.Min(50000,240000-started.ElapsedMilliseconds):
            (int)Math.Min(8500,49000-started.ElapsedMilliseconds);
          if(limit<1200)return null;
          using(var rank=CancellationTokenSource.CreateLinkedTokenSource(ct)){
            rank.CancelAfter(limit);
            try{
              var selection=await hostApp.service.RankLinks(writer,search,continued==false?prompt:search.PublicQuestions,
                beforeSend,thinking,level,stream,UpdateSummary,changeRule,rank.Token).ConfigureAwait(false);
              ct.ThrowIfCancellationRequested();
              if(rank.IsCancellationRequested||!beforeSend())return null;
              return ReadLinks(selection,out _);
            }catch(OperationCanceledException)when(!ct.IsCancellationRequested){timedOut=true;return null;}
             catch(ModelFailure e)when(!ct.IsCancellationRequested&&(ModelFailure.SearchUnavailable(e)||ModelFailure.EmptyCompletion(e))){
               timedOut|=ModelFailure.SearchTimedOut(e);unavailable|=ModelFailure.SearchUnavailable(e);return null;
             }
          }
        }
        var link=ReadLinks(answer,out var ask,choiceLines);
        if(link==null&&(visible==null||!search.MenuOffered&&!unavailable))link=await RecoverLinks().ConfigureAwait(false);
        if(link!=null||visible!=null||search.Home!=null)return await OfferLinks(link).ConfigureAwait(false);
        // A category question is not a destination. Give the public worker
        // one chance to return usable pages before opening a separate chat.
        if(!changingSites&&ask!=null&&!search.Used&&(!search.CanChoose||rejected||chat?.Following==true)){
          discuss=chat!=null;
          return Finish(ask,null,true);
        }

        // Share one deadline between attempts instead of starting a
        // second full-length search at the end of the first.
        int budget=ExtendedLookup?(int)Math.Min(80000,268000-started.ElapsedMilliseconds):
          address?(int)Math.Min(21000,41000-started.ElapsedMilliseconds):
          (int)Math.Min(36000,82000-started.ElapsedMilliseconds);
        if(budget>1000){
          search=search.RetryNavigation(appName,continued!=false);
          timedOut=unavailable=false;
          string retryText=address&&continued!=false?content:prompt;
          string retryRole=CommandField.Planner+"\n"+CommandField.AddressRule+"\n"+PublicSearch.RetryRules;
          if(search.CanChoose)retryRole+=CommandChoice.Links;
          retryRole+=changeRule;
          if(address&&continued!=false&&parent.Length>0)retryRole+=DialogueBook.Rules;
          if(automatic&&!continued.HasValue)retryRole+=DialogueBook.ReopenRules;
          using(var retry=CancellationTokenSource.CreateLinkedTokenSource(ct)){
            retry.CancelAfter(budget);
            try{
              answer=await Navigate(retryRole,retryText,512,retry.Token).ConfigureAwait(false);
              retry.Token.ThrowIfCancellationRequested();
              if(automatic&&!continued.HasValue){
                continued=DialogueBook.ReadDecision(ref answer);
                if(continued==false)parent="";
              }
              link=ReadLinks(answer,out var revised);
              if(revised!=null)ask=revised;
            }catch(OperationCanceledException)when(!ct.IsCancellationRequested){timedOut=unavailable=true;}
             catch(Exception ex)when(ModelFailure.SearchUnavailable(ex)){timedOut=ModelFailure.SearchTimedOut(ex);unavailable=true;}
          }
        }
        ct.ThrowIfCancellationRequested();
        if(!beforeSend())return "!\t"+ModelFailure.Changed;
        if(link==null&&visible==null&&search.Retrying)link=await RecoverLinks().ConfigureAwait(false);
        if(link!=null||visible!=null||search.Home!=null)return await OfferLinks(link).ConfigureAwait(false);
        if(changingSites)return unavailable?"!\t换批未完成，已保留原列表":"!\t暂无其他网址，已保留原列表";
        discuss=chat!=null;
        var reason=timedOut?"这次查询超时了。":unavailable?"这次联网查询未完成。":"还没找到能核对的网址。";
        return Finish(ask??reason+"你想找哪个网站，或者想在网页里做什么？",null,true);
      }
    }
  }
}
