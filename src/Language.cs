using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.ML.OnnxRuntime;

namespace EeveeIme {
  // Autoregressive, prefix-masked beam search over pinyin-compatible characters.
  // Each hypothesis sees the prompt, its own ancestors and itself.
  internal sealed class Language : IDisposable {
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern bool SetDllDirectory(string path);
    static readonly string[] Input={"cache_k","cache_v","cache_h","cache_z","nodes","positions","visible","candidates","steps","lengths"};
    static readonly string[] Output={"scores","next_k","next_v","next_h","next_z"};
    readonly Dictionary<char,int> ids=new Dictionary<char,int>();
    readonly Dictionary<char,string> initials=new Dictionary<char,string>();
    readonly Dictionary<string,List<int>> syllable=new Dictionary<string,List<int>>();
    readonly char[] words=new char[12288];
    readonly InferenceSession session;
    readonly RunOptions run;
    readonly long[] enders;
    readonly List<PathNode> current=new List<PathNode>();
    int count=0,position=0;
    string previous="", priorContext=null;
    IDisposableReadOnlyCollection<OrtValue> cache;
    static string Root=AppDomain.CurrentDomain.BaseDirectory;

    class PathNode {
      public string Value="";
      public double Score;
      public int[] Prev=Array.Empty<int>();
      public int Last;
    }
    public Language(){
      var folder=Path.Combine(Root,"model");
      foreach(string line in File.ReadLines(Path.Combine(folder,"keys.tsv"))){
        var p=line.Split('\t');int num=int.Parse(p[0]);char ch=(char)int.Parse(p[1]);
        ids[ch]=num; words[num]=ch;
        if(p.Length<3||p[2].Length==0)continue;
        initials[ch]=new string(p[2].Split(' ').Where(py=>py.Length>0).Select(py=>py[0]).Distinct().ToArray());
        foreach(var py in p[2].Split(' ')){
          Add(py,num);Add(py.Substring(0,1),num);
          if(py.StartsWith("zh")||py.StartsWith("sh")||py.StartsWith("ch"))Add(py.Substring(0,2),num);
        }
      }
      enders="。？！，～".Select(c=>(long)Id(c)).ToArray();
      if(!SetDllDirectory(Path.Combine(Root,"runtime")))throw new IOException("模型运行库路径无效");
      using(var opt=new SessionOptions()){
        opt.InterOpNumThreads=1;opt.IntraOpNumThreads=3;
        opt.EnableMemoryPattern=false;
        opt.GraphOptimizationLevel=GraphOptimizationLevel.ORT_ENABLE_EXTENDED;
        opt.AddSessionConfigEntry("session.intra_op.allow_spinning","0");
        session=new InferenceSession(Path.Combine(folder,"lm_step.ort"),opt);
      }
      run=new RunOptions();
    }
    int Id(char c){int id;return ids.TryGetValue(c,out id)?id:1;}
    bool Matches(char letter,char c){
      string possible;
      return letter==char.ToLowerInvariant(c)||(initials.TryGetValue(c,out possible)&&possible.IndexOf(letter)>=0);
    }
    // Reuse words already in the document as alternative paths through the
    // decoder. A run must match at least three initials, including polyphones.
    public string ContextPath(string raw,string context){
      if(string.IsNullOrEmpty(context)||raw.Length<3)return raw;
      var path=new StringBuilder();
      for(int i=0;i<raw.Length;){
        int best=2,pos=-1;
        for(int j=context.Length-3;j>=0;j--){
          int k=0;
          while(i+k<raw.Length&&j+k<context.Length&&context[j+k]>=0x3400&&Matches(raw[i+k],context[j+k]))k++;
          if(k>best){best=k;pos=j;}
        }
        if(pos<0){path.Append(raw[i]);i++;}
        else{path.Append(context,pos,best);i+=best;}
      }
      return path.ToString();
    }
    // Screen out repetitions of the prompt and invented continuations.
    // Allow a small number of missing, extra or mistyped initials on long input.
    public bool Fits(string raw,string output){
      var chars=output.Where(char.IsLetterOrDigit).ToArray();
      int tolerance=raw.Length<5?0:Math.Min(5,1+raw.Length/12);
      if(Math.Abs(raw.Length-chars.Length)>tolerance)return false;
      int[] row=Enumerable.Range(0,raw.Length+1).ToArray();
      foreach(char c in chars){
        int last=row[0]++;
        for(int i=1;i<=raw.Length;i++){
          int prior=row[i];
          row[i]=Math.Min(Math.Min(prior,row[i-1])+1,last+(Matches(raw[i-1],c)?0:1));
          last=prior;
        }
      }
      return row[raw.Length]<=tolerance;
    }
    void Add(string code,int id){
      List<int> values;
      if(!syllable.TryGetValue(code,out values))syllable[code]=values=new List<int>();
      if(values.Count==0||values[values.Count-1]!=id)values.Add(id);
    }
    void Clear(){
      if(cache!=null)cache.Dispose(); cache=null;count=0;position=0;
      previous="";priorContext=null;current.Clear();
    }
    public void Dispose(){Clear();run.Dispose();session.Dispose();}
    static OrtValue Tensor<T>(T[] data,params long[] shape)where T:unmanaged{
      return OrtValue.CreateTensorValueFromMemory<T>(data,shape);
    }
    static int[] Append(int[] previous,int index){
      var n=new int[previous.Length+1];Array.Copy(previous,n,previous.Length);n[n.Length-1]=index;return n;
    }

    List<string> Step(int[] options,char literal,string context,bool final){
      bool first=cache==null;
      long[] nodes,positions;
      bool[] visible;
      if(first){
        int len=context.Length+1;
        nodes=new long[len];nodes[0]=2;
        positions=new long[len];visible=new bool[len*len];
        for(int i=0;i<len;i++){
          if(i>0)nodes[i]=Id(context[i-1]);
          positions[i]=i;
          for(int j=0;j<=i;j++)visible[i*len+j]=true;
        }
        current.Add(new PathNode{Prev=Enumerable.Range(0,len-1).ToArray()});
      }else{
        int len=current.Count;
        nodes=new long[len];positions=new long[len];visible=new bool[len*(count+len)];
        for(int i=0;i<len;i++){
          nodes[i]=current[i].Last;positions[i]=position;
          int start=i*(len+count);
          foreach(int prev in current[i].Prev)visible[start+prev]=true;
          visible[start+count+i]=true;
        }
      }
      int n=nodes.Length;
      int size=current.Count*options.Length;
      long[] candidates=new long[size],steps=new long[size],lengths=new long[size];
      int[] parents=new int[current.Count];
      for(int j=0;j<current.Count;j++){
        parents[j]=first?n-1:count+j;
        for(int k=0;k<options.Length;k++){
          int i=j*options.Length+k;candidates[i]=options[k];steps[i]=parents[j];lengths[i]=1;
        }
      }
      var feed=new OrtValue[10];
      bool own=first;
      try{
        if(first){
          feed[0]=Tensor(new float[1],8,8,0,56);feed[1]=Tensor(new float[1],8,8,0,56);
          feed[2]=Tensor(new float[1],0,448);feed[3]=Tensor(new float[1],0);
        }else{
          int i=0;foreach(var t in cache.Skip(1))feed[i++]=t;
        }
        feed[4]=Tensor(nodes,n);feed[5]=Tensor(positions,n);
        feed[6]=Tensor(visible,n,count+n);feed[7]=Tensor(candidates,size,1);
        feed[8]=Tensor(steps,size,1);feed[9]=Tensor(lengths,size);
        var next=session.Run(run,Input,feed,final?new[]{"scores"}:Output);
        if(final){
          using(next){
            var lp=next.First().GetTensorDataAsSpan<float>();
            var ranked=new Dictionary<string,double>();
            for(int i=0;i<current.Count;i++){
              double p=0;
              for(int k=0;k<options.Length;k++)p+=Math.Exp(lp[i*options.Length+k]);
              ranked[current[i].Value]=current[i].Score+.83*Math.Log(p+1e-12);
            }
            return ranked.OrderByDescending(e=>e.Value).Take(8).Select(e=>e.Key).ToList();
          }
        }
        if(cache!=null)cache.Dispose();
        cache=next;
        var scores=cache.First().GetTensorDataAsSpan<float>();
        int width=first?26:14;
        var best=new double[width];
        var top=new int[width];int kept=0;
        for(int j=0;j<size;j++){
          int p=j/options.Length;
          double score=current[p].Score+scores[j];
          if(kept==width&&best[kept-1]>=score)continue;
          int place=Math.Min(kept,width-1);
          while(place>0&&best[place-1]<score){
            best[place]=best[place-1];top[place]=top[place-1];place--;
          }
          best[place]=score;top[place]=j;if(kept<width)kept++;
        }
        var old=current.ToArray();current.Clear();
        for(int k=0;k<kept;k++){
          int p=top[k]/options.Length;int id=(int)candidates[top[k]];
          current.Add(new PathNode{Value=old[p].Value+(literal!=0?literal:words[id]),Last=id,Score=best[k],Prev=Append(old[p].Prev,parents[p])});
        }
        count+=n;position+=first?n:1;
        return null;
      }finally{
        for(int j=own?0:4;j<feed.Length;j++)feed[j]?.Dispose();
      }
    }
    // Look ahead to punctuation so that complete thoughts beat dangling prefixes.
    public List<string> Decode(string text,string context,bool full,CancellationToken ct){
      context=context??"";
      if(context.Length>48)context=context.Substring(context.Length-48);
      if(text.Length==0)return new List<string>();
      var keys=Tokens(text,full);
      if(keys.Count==0||keys.Count>78)return new List<string>();
      string path=string.Join("\u001f",keys)+"\u001f";
      if(cache==null||priorContext!=context||previous.Length<1||!path.StartsWith(previous,StringComparison.Ordinal))Clear();
      priorContext=context;
      int skip=previous.Count(c=>c=='\u001f');
      try{
        for(int i=skip;i<keys.Count;i++){
          ct.ThrowIfCancellationRequested();
          var code=keys[i];List<int> opts;
          if(code.StartsWith("=")||!syllable.TryGetValue(code,out opts)){
            char literal=code[code.Length-1];
            Step(new int[]{Id(literal)},literal,context,false);
          }else Step(opts.Take(220).ToArray(),'\0',context,false);
          previous+=code+"\u001f";
        }
        ct.ThrowIfCancellationRequested();
        return Step(enders.Select(c=>(int)c).ToArray(),'\0',context,true);
      }catch(OperationCanceledException){throw;}
       catch{Clear();throw;}
    }
    // Full pinyin can be continuous or broken up by apostrophes.
    List<string> Tokens(string text,bool full){
      var answer=new List<string>();
      foreach(Match m in Regex.Matches(text,"[a-z]+|.",RegexOptions.Singleline)){
        string s=m.Value;
        if(s=="'"||s==" ")continue;
        if(s[0]<'a'||s[0]>'z'){answer.Add("="+s);continue;}
        if(!full){answer.AddRange(s.Select(c=>c.ToString()));continue;}
        int n=s.Length;var cost=new int[n+1];var take=new int[n];
        for(int i=n-1;i>=0;i--){
          cost[i]=999999;
          for(int k=Math.Min(6,n-i);k>=1;k--){
            string t=s.Substring(i,k);
            if(k>1&&!syllable.ContainsKey(t))continue;
            bool one=k==1&&!"aoe".Contains(t);
            int v=cost[i+k]+(one?18:(t=="zh"||t=="ch"||t=="sh")?13:5)+(k==1?2:0);
            if(v<cost[i]){cost[i]=v;take[i]=k;}
          }
        }
        for(int i=0;i<n;i+=take[i])answer.Add(s.Substring(i,take[i]));
      }
      return answer;
    }
  }
}
