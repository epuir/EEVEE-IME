using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace EeveeIme {
  // A matched command with no subject requests a reaction to the conversation.
  // A blank subject is reserved for the local collection.
  internal static class StickerCommand {
    static readonly Regex direct=new Regex(@"^(?:搜|搜索)?表情(?:包)?[ 　:：]+(.*)$");
    static readonly Regex polite=new Regex(@"^(?:(?:能不能|能否|可以|请你|请|麻烦|帮我|再)[ 　]*)+");
    static readonly Regex requester=new Regex(@"^(?:给我|我想要|想要)[ 　]*");
    static readonly Regex verb=new Regex(@"^(?:有没有|找一下|找找|找|搜索|搜搜|搜|来|换|给|推荐|挑|选|整|配|发|回|求|要|弄|上)[ 　]*");
    static readonly Regex subject=new Regex(@"^(?:一个|一张|一组|一套|一款|一些|几[个张]|[个张点])?[ 　]*(.*?)(?:的)?(?:表情包|表情|动图|梗图|斗图)$");
    static readonly char[] endings="呀啊啦哦噢喔吧呗呢嘛吗哈哇～~。！？!? 　".ToCharArray();
    static readonly Regex conversational=new Regex(
      @"应景|合适|适合|贴切|符合|搭配|当前|场景|语境|上下文|聊天|对话|这句|这段|回复|回他|回她|回对方|接话|怎么回|怎么接|配合|斗图");
    static readonly Regex otherTask=new Regex(
      @"如何|什么是|怎么(?!回|接)|为什么|教我|讲讲|介绍|制作|生成|设计|解释|教程|文案|文字方案|科普|文件名|写一个|写个|画一|画个|做一|做个");
    internal static bool TryParse(string text,out string word){
      word=null;
      if(string.IsNullOrEmpty(text)||text.Length>96||text.Any(char.IsControl))return false;
      text=text.Trim().TrimEnd('。','！','!').TrimEnd();
      var match=direct.Match(text);
      if(match.Success){
        word=match.Groups[1].Value.Trim();
        return word.Length>0;
      }
      text=text.TrimEnd(endings);
      switch(text){
        case "我的表情收藏":case "收藏的表情包":case "表情收藏":case "我的收藏表情":
        case "我的表情包":case "收藏的表情":case "我的收藏表情包":case "表情包收藏":word="";return true;
        case "表情包":case "表情":case "动图":case "梗图":case "斗图":return true;
      }
      if(otherTask.IsMatch(text))return false;
      bool context=conversational.IsMatch(text);
      string phrase=polite.Replace(text,"");
      string body=verb.Replace(requester.Replace(phrase,""),"");
      if(body.Length==phrase.Length&&!Regex.IsMatch(body,@"^(?:表情包|表情|动图|梗图|斗图)")&&
         !(context&&Regex.IsMatch(body,@"^(?:用|根据|结合|看|怎么回|怎么接)")))return false;
      if(Regex.IsMatch(body,@"^[做画写]"))return false;
      if(context&&Regex.IsMatch(body,@"(?:表情包|表情|动图|梗图)(?:回|接)"))return true;
      match=subject.Match(body);
      if(!match.Success)return false;
      var term=match.Groups[1].Value.Trim().Trim('“','”','「','」','"').Trim();
      if(term.Length>0&&!context)word=term;
      return true;
    }
    internal static bool Safe(string key)=>!string.IsNullOrEmpty(key)&&key.Length<=32&&
      !DialogueBook.IsSensitive(key)&&Regex.IsMatch(key,@"\A[\p{L}\p{M}\p{N} _·～~！!?？、，-]+\z")&&
      !Regex.IsMatch(key,@"\d{7}|(?:当前|这张|根据|上面).*(?:聊天|对话|截图|图片)");
    internal const string Hint="请用短关键词，例如 <表情 无语>，或输入 <我的表情收藏>";
  }

  // The search page stays available while browsing local favourites. Only
  // content hashes (never previous pages of pictures) are kept for deduplication.
  internal sealed class StickerBrowser {
    readonly StickerFavorites favorites;
    readonly IStickerSource search;
    HashSet<string> seen=new HashSet<string>(StringComparer.Ordinal);
    bool[] marked=Array.Empty<bool>();
    StickerImage[] results=Array.Empty<StickerImage>(),saved;
    int batch,savedPage;
    internal string Keyword {get;private set;}
    internal bool Recommendation {get;}
    string label="";
    internal bool Local=>saved!=null;
    internal int Page=>Local?savedPage:Math.Max(batch,1);
    internal StickerImage[] Items=>saved??results;
    internal string Status {get;private set;}
    internal bool Starred(int index)=>index<marked.Length&&marked[index];
    internal StickerBrowser(string keyword,StickerFavorites store,IStickerSource provider){
      Recommendation=keyword==null;
      Keyword=keyword??"万能回复";favorites=store;search=provider;
      if(Recommendation)label="常用回复 · 未结合聊天";
      if(Keyword.Length==0){saved=Array.Empty<StickerImage>();savedPage=1;}
    }
    internal void SelectReaction(string tag){
      if(!Recommendation||tag==null)return;
      Keyword=tag;label="按当前对话推荐";
    }
    string SearchStatus=>(label.Length>0?label+" · ":"")+search.Provider+" · 点击图片复制";
    // Keep a previously issued page intact until the next one is accepted.
    // Thumbnails and result arrays are immutable and can be shared.
    internal StickerBrowser Snapshot(){
      var copy=(StickerBrowser)MemberwiseClone();
      copy.seen=new HashSet<string>(seen,StringComparer.Ordinal);
      return copy;
    }
    internal static bool Slot(string action,string verb,out int index){
      index=-1;
      if(action==null||action.Length!=verb.Length+1||!action.StartsWith(verb,StringComparison.Ordinal))return false;
      index=action[verb.Length]-'0';
      return index>=0&&index<6;
    }
    internal static bool ValidAction(string action)=>action=="next"||action=="prev"||action=="saved"||
      action=="back"||Slot(action,"copy",out _)||Slot(action,"star",out _);

    void ReadSaved(int page){
      int last=Math.Max(1,(favorites.Count+5)/6);
      int target=Math.Min(last,Math.Max(1,page));
      var items=favorites.Page(target);
      if(target>1&&items.Length==0){
        target=Math.Max(1,Math.Min(target-1,(favorites.Count+5)/6));
        items=favorites.Page(target);
      }
      saved=items;savedPage=target;
      Status=items.Length==0?"还没有收藏，点图片旁的星号收藏":page>last?"已经是最后一页":"本机收藏 · 点击图片复制";
    }
    internal async Task Apply(string action,Action<StickerImage> copy,Func<bool> current,CancellationToken ct){
      await Update(action,copy,current,ct).ConfigureAwait(false);
      // Resolve on the worker so rendering never waits for the disk lock.
      marked=new bool[Items.Length];
      try{
        for(int i=0;i<Items.Length;i++)marked[i]=Local||favorites.Contains(Items[i].Id);
      }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    async Task Update(string action,Action<StickerImage> copy,Func<bool> current,CancellationToken ct){
      void Check(){
        ct.ThrowIfCancellationRequested();
        if(!current())throw new InvalidOperationException("输入框已变化，请重新搜索表情");
      }
      Check();
      if(action=="saved"||action=="find"&&Keyword.Length==0){ReadSaved(1);return;}
      if(action=="back"&&Local&&Keyword.Length>0){
        saved=null;Status=results.Length==0?"没有找到表情，请换个词":SearchStatus;return;
      }
      if(Local&&(action=="next"||action=="prev")){
        ReadSaved(savedPage+(action=="next"?1:-1));return;
      }
      if(!Local&&(action=="find"||action=="next")){
        if(!StickerCommand.Safe(Keyword))throw new InvalidOperationException(StickerCommand.Hint);
        if(batch>=100){Status="已看完，请换个词搜索";return;}
        var next=await search.NextAsync(Keyword,batch+1,seen,ct).ConfigureAwait(false);
        Check();
        if(next.Length==0){
          Status=results.Length>0?"没有更多表情，已保留当前一批":"没有找到表情，请换个词";return;
        }
        foreach(var image in next)seen.Add(image.Id);
        results=next;batch++;Status=SearchStatus;return;
      }
      if(Slot(action,"star",out int index)&&index<Items.Length){
        bool added=favorites.Toggle(Items[index]);
        if(Local)ReadSaved(savedPage);
        Status=added?"已收藏到本机":"已取消收藏";return;
      }
      if(Slot(action,"copy",out index)&&index<Items.Length){
        copy(Items[index]);Status="已复制，按 Ctrl+V 粘贴";return;
      }
      throw new InvalidOperationException("表情候选已变化，请重新选择");
    }
  }

  internal partial class PanelApp {
    readonly StickerFavorites stickerFavorites;
    readonly string stickerRoot;
    StickerBrowser OpenStickers(string keyword){
#if CHECK
      if(TestStickerClient!=null)return new StickerBrowser(keyword,stickerFavorites,new StickerSearch(TestStickerClient));
#endif
      return new StickerBrowser(keyword,stickerFavorites,new StickerSearch());
    }
    void CopySticker(StickerImage image,Func<bool> current,CancellationToken ct){
      var data=image.ForClipboard(stickerRoot);
      Window.Dispatcher.Invoke(()=>{
        ct.ThrowIfCancellationRequested();
        if(closing||!current())throw new InvalidOperationException("输入框已变化，未复制");
#if CHECK
        if(TestStickerCopy!=null){TestStickerCopy(data);return;}
#endif
        Clipboard.SetDataObject(data,true);
      },DispatcherPriority.Normal,ct);
    }
    static string StickerError(Exception error,string action){
      if(error is InvalidOperationException&&error.Message==StickerCommand.Hint)return StickerCommand.Hint;
      if(action.StartsWith("copy",StringComparison.Ordinal))return "图片复制失败，请重试";
      if(action.StartsWith("star",StringComparison.Ordinal)||action=="saved"||action=="prev")return "收藏读写失败，请重试";
      return "暂时无法加载表情，请检查网络后重试";
    }
  }
}
