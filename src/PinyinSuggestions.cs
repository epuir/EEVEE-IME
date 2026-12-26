using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace EeveeIme {
  internal sealed partial class Language {
    // Language is used under the decoder gate. Keep copies of the five plain
    // candidates, never the mutable list passed on to task and habit ranking.
    internal sealed class PageCache {
      readonly int capacity;
      readonly LinkedList<string> usage=new LinkedList<string>();
      readonly Dictionary<string,(LinkedListNode<string> node,List<Candidate> rows)> pages=
        new Dictionary<string,(LinkedListNode<string>,List<Candidate>)>();
      internal PageCache(int capacity){this.capacity=capacity;}
      internal void Clear(){pages.Clear();usage.Clear();}
      internal int Count=>pages.Count;
      internal bool TryRead(string key,out List<Candidate> rows){
        if(!pages.TryGetValue(key,out var saved)){rows=null;return false;}
        usage.Remove(saved.node);
        usage.AddFirst(saved.node);
        rows=Lexicon.Page(saved.rows);
        return true;
      }
      internal void Remember(string key,List<Candidate> rows){
        if(rows.Count==0||rows.Any(c=>c.Kind=="个人"||c.Kind=="原文"))return;
        if(pages.Count>=capacity){pages.Remove(usage.Last.Value);usage.RemoveLast();}
        pages.Add(key,(usage.AddFirst(key),Lexicon.Page(rows)));
      }
    }
    readonly PageCache simplePages=new PageCache(192),contextPages=new PageCache(32);
    string pageContext;
    internal PageCache PagesFor(string context){
      if(context!=pageContext){contextPages.Clear();pageContext=context.Length<=200?context:null;}
      return context.Length==0?simplePages:pageContext==null?null:contextPages;
    }

    // Keep syllable boundaries with the word. A single greedy split cannot
    // distinguish e.g. xie/xie/n from xie/xi/en. Each bit is a possible
    // position after matching all characters so far (no model calls per split).
    sealed class LocalWord {
      public string Text,Full;
      public string[] Sounds;
      public bool Common;
      // Given an exact abbreviation for the rest of the phrase, allow
      // one missing letter inside a full syllable (e.g. bw/kan/yi/xa).
      public bool MissingLetter(string raw,int i=0,int soundIndex=0,bool missed=false){
        if(soundIndex==Sounds.Length)return missed&&i==raw.Length;
        if(raw.Length-i<Sounds.Length-soundIndex)return false;
        string sound=Sounds[soundIndex];
        if(sound[0]!=raw[i])return false;
        if(MissingLetter(raw,i+1,soundIndex+1,missed))return true;
        int n=sound.Length;
        if(n<=1||i+n-1>raw.Length)return false;
        if(i+n<=raw.Length&&string.CompareOrdinal(raw,i,sound,0,n)==0&&
           MissingLetter(raw,i+n,soundIndex+1,missed))return true;
        if(missed||n<3)return false;
        int k=1;
        while(k<n-1&&sound[k]==raw[i+k])k++;
        return string.CompareOrdinal(raw,i+k,sound,k+1,n-k-1)==0&&
          MissingLetter(raw,i+n-1,soundIndex+1,true);
      }
      public bool Matches(string raw){
        if(raw.Length<Sounds.Length||raw.Length>Full.Length)return false;
        if(raw.Length==Full.Length)return raw==Full;
        ulong positions=1;
        foreach(string sound in Sounds){
          ulong next=0;
          for(int i=0;positions!=0&&i<raw.Length;i++,positions>>=1){
            if((positions&1)==0||raw[i]!=sound[0])continue;
            next|=1UL<<(i+1);
            if(sound.Length>=2&&sound[1]=='h'&&i+1<raw.Length&&raw[i+1]=='h'&&
               (sound[0]=='z'||sound[0]=='c'||sound[0]=='s'))next|=1UL<<(i+2);
            if(sound.Length>1&&i+sound.Length<=raw.Length&&string.CompareOrdinal(raw,i,sound,0,sound.Length)==0)
              next|=1UL<<(i+sound.Length);
          }
          positions=next;
          if(positions==0)return false;
        }
        return (positions&(1UL<<raw.Length))!=0;
      }
    }
    readonly List<LocalWord>[] wordsByInitial=Enumerable.Range(0,26).Select(_=>new List<LocalWord>()).ToArray();
    readonly HashSet<string> commonTerms=new HashSet<string>(StringComparer.Ordinal);
    void IndexWord(string word,bool common){
      if(word.Length<2||word.Length>12||commonTerms.Contains(word))return;
      var sounds=new string[word.Length];
      for(int i=0;i<word.Length;i++){
        if(!readings.TryGetValue(word[i],out var py))return;
        string sound=py[0];
        if(py.Length>1){
          // Only use alternatives supported by our local pronunciation table.
          string other=word[i]=='行'&&!word.Contains("银行")?"xing":
            word[i]=='觉'&&word.Contains("睡觉")?"jiao":
            word[i]=='乐'&&word.Contains("音乐")?"yue":
            word[i]=='重'&&!word.Contains("重新")&&!word.Contains("重启")&&!word.Contains("重庆")?"zhong":
            word[i]=='长'&&word.Contains("时间")?"chang":null;
          if(other!=null&&Array.IndexOf(py,other)>=0)sound=other;
        }
        sounds[i]=sound;
      }
      var full=string.Concat(sounds);
      if(full.Length>48||full[0]<'a'||full[0]>'z')return;
      if(common)commonTerms.Add(word);
      wordsByInitial[full[0]-'a'].Add(new LocalWord{Text=word,Full=full,Sounds=sounds,Common=common});
    }
    void IndexFrequent(string word)=>IndexWord(word,false);
    void IndexEveryday(){
      using(var file=typeof(Language).Assembly.GetManifestResourceStream("everyday.txt"))
      using(var reader=new StreamReader(file,Encoding.UTF8)){
        for(string line;(line=reader.ReadLine())!=null;){
          if(line.StartsWith("#",StringComparison.Ordinal))continue;
          foreach(string word in line.Split(new[]{' ','\t'},StringSplitOptions.RemoveEmptyEntries))IndexWord(word,true);
        }
      }
      foreach(var phrase in Lexicon.Phrases)IndexWord(Lexicon.Identity(phrase),true);
      void Combine(string starts,string ends){
        foreach(string a in starts.Split(' '))
          foreach(string b in ends.Split(' '))IndexWord(a+b,true);
      }
      Combine("帮我 麻烦你 请帮我 给我 麻烦帮我",
        "看一下 查一下 试一下 优化一下 修复一下 修改一下 解决一下 处理一下 调整一下 更新一下 安装一下 测试一下 生成一下 运行一下 解释一下 翻译一下 分析一下 总结一下 检查一下 确认一下");
      Combine("打开 关闭 重启 更新 安装 下载 重新打开 帮我打开 帮我关闭",
        "微信 浏览器 联想浏览器 支付宝 输入法 伊布输入法 任务中心 电脑 软件");
      Combine("今天 明天 晚上 下午 周末 今天晚上 明天晚上",
        "见 有空吗 一起吃饭 一起吃饭吗 去哪里 几点下班 要上班吗");
      Combine("我想 我想要 我要 我们一起 我们去 一起", "吃饭 喝水 喝咖啡 出去玩 回家 休息 睡觉 看电影 打游戏");
    }

    // Bounded edit distance with adjacent transpositions. Skip matching runs,
    // then try only the operations at the first disagreement, at most twice.
    internal static int Edits(string a,string b,int left,int i=0,int j=0){
      if(Math.Abs((a.Length-i)-(b.Length-j))>left)return 3;
      while(i<a.Length&&j<b.Length&&a[i]==b[j]){i++;j++;}
      if(i==a.Length||j==b.Length)return (a.Length-i)+(b.Length-j);
      if(left==0)return 3;
      int best=Edits(a,b,left-1,i+1,j+1);
      if(best!=0&&i+1<a.Length&&j+1<b.Length&&a[i]==b[j+1]&&a[i+1]==b[j])
        best=Math.Min(best,Edits(a,b,left-1,i+2,j+2));
      if(best!=0)best=Math.Min(best,Edits(a,b,left-1,i+1,j));
      if(best!=0)best=Math.Min(best,Edits(a,b,left-1,i,j+1));
      return Math.Min(3,1+best);
    }
    static bool Swapped(string raw,string full){
      if(raw.Length!=full.Length)return false;
      int i=0;
      while(i<raw.Length&&raw[i]==full[i])i++;
      return i+1<raw.Length&&raw[i]==full[i+1]&&raw[i+1]==full[i]&&
        string.CompareOrdinal(raw,i+2,full,i+2,raw.Length-i-2)==0;
    }

    internal void SuggestSpellings(List<Candidate> rows,string raw,bool full,bool contextual,CancellationToken ct){
      if(raw.Length<2||raw.Length>40||syllable.ContainsKey(raw))return;
      // Don't guess spelling errors in consonant shortcuts or explicit initials mode.
      bool fuzzy=full&&raw.Length>=5;
      LocalWord exact=null,also=null,near=null,partial=null;
      int cost=3;
      int count=0;
      foreach(var entry in wordsByInitial[raw[0]-'a']){
        if((count++&255)==0)ct.ThrowIfCancellationRequested();
        if(!entry.Common&&raw.Length<4)break;
        if(entry.Matches(raw)){
          if(exact==null)exact=entry;
          else if(also==null)also=entry;
          if(also!=null)break;
          continue;
        }
        if(!fuzzy||exact!=null)continue;
        if(entry.Common&&partial==null&&raw.Length>=6&&entry.Full.Length>raw.Length+1&&
           raw.Length>=entry.Text.Length+2&&entry.MissingLetter(raw))partial=entry;
        int limit=entry.Common&&raw.Length>=8&&entry.Full.Length>=7?2:1;
        if(limit>=cost)limit=cost-1;
        if(limit<1||Math.Abs(entry.Full.Length-raw.Length)>limit)continue;
        int distance=Edits(raw,entry.Full,limit);
        if(distance<=limit){near=entry;cost=distance;}
      }
      // If the first letter itself is missing, extra or wrong, only look at
      // the small common set. Never promote such a guess over the typed initials.
      if(exact==null&&fuzzy&&(cost>1||!near.Common)){
        foreach(var group in wordsByInitial){
          if(group==wordsByInitial[raw[0]-'a'])continue;
          foreach(var entry in group){
            if(!entry.Common)break;
            if(Edits(raw,entry.Full,1)==1){near=entry;cost=1;break;}
          }
          if(cost==1&&near.Common)break;
        }
      }
      bool priority=rows.Count>0&&(rows[0].Kind=="常用"||rows[0].Kind=="混拼"||rows[0].Kind=="语境"||
        rows[0].Kind=="词组"||rows[0].Kind=="个人"||rows[0].Kind=="语法"&&(contextual||exact==null));
      void Offer(LocalWord word,int index,string kind){
        if(word==null)return;
        int prev=rows.FindIndex(c=>Lexicon.Identity(c.Text)==word.Text);
        if(prev>=0&&prev<=index)return;
        if(prev>=0)rows.RemoveAt(prev);
        rows.Insert(Math.Min(rows.Count,index),new Candidate{Text=word.Text,Kind=kind});
      }
      if(exact!=null){
        // Keep existing high confidence / contextual first choices. Dictionary
        // homophones are suggestions, never automatic replacements.
        bool lead=exact.Common&&!priority&&(!contextual||raw.Length>=3);
        Offer(exact,lead?0:1,"混拼");
        Offer(also,2,"混拼");
      }else{
        // Ambiguous or two-error readings stay opt-in. Keep the decoder's
        // original, including its segment metadata, on the same page.
        bool likely=cost==1&&near.Common&&!priority&&near.Full[0]==raw[0]&&
          (Tokens(raw,true).Any(Short)||Swapped(raw,near.Full));
        Offer(near,likely?0:1,"纠错");
        Offer(partial,2,"纠错");
      }
    }
  }
}
