#if CHECK
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EeveeIme {
  internal static partial class Checks {
    static async Task CheckGrammar(SimulatedAPI endpoint){
      var decoder=panel.TestDecoder;
      var parser=decoder.Grammar;
      const string input="clbgwhxhsqm",context="这个饼干真好吃，最喜欢吃甜食了，";
      int start=endpoint.calls;
      var examples=new[]{
        new[]{input,context,"除了饼干我还喜欢沙琪玛"},
        new[]{"cldgthxhqkl","这个蛋糕真好吃","除了蛋糕他还喜欢巧克力"},
        new[]{"clpbwhxhyy","平时经常跑步","除了跑步我还喜欢游泳"},
        new[]{"clhcwmyxhhnc","饮料里我喜欢红茶","除了红茶我们也喜欢喝奶茶"},
        new[]{"xzydsngmx","","现在用的是哪个模型"},
        new[]{"gjljnlhsydr","这次补全有问题","感觉理解能力还是有点弱"},
        new[]{"whsxhkzc","鱿鱼味道不错，","我还是喜欢烤着吃"},
        new[]{"nkybcwjm","","你可以保存文件吗"},
        new[]{"zqswsm","","之前是为什么"},
        new[]{"tigaozql","试一下","提高准确率"},
        new[]{"zgmxnljsxwm","","这个模型能理解上下文吗"}
      };
      foreach(var item in examples){
        var reply=await panel.TestIme('q',item[0],before:item[1]);
        var rows=reply.Split('\t').Skip(2).ToArray();
        Assert(rows.Length==5&&rows.Distinct().Count()==5&&rows[0]==item[2],"Grammar first page "+item[0]);
      }
      Assert(endpoint.calls==start,"Grammar never initiates a cloud request");
      Assert(parser.Parse("clbgwhxhbg",context,CancellationToken.None)==null&&
        parser.Parse("clbgwhxhsqmz",context,CancellationToken.None)==null,
        "No identical parallel object or partial spelling");
      Assert(parser.Parse("whhqkl","",CancellationToken.None)==null&&
        parser.Parse("wnbnxzkjjm","",CancellationToken.None)==null,
        "Reject incompatible object and double questions");
      var personal=new Dictionary<string,string>{{input,"我的自定义词"}};
      Assert(Lexicon.Guess(input,context,false,personal,decoder,CancellationToken.None)[0].Text=="我的自定义词",
        "Personal shortcut overrides syntax");
      Assert(Lexicon.Guess(input,context,true,new Dictionary<string,string>(),decoder,CancellationToken.None)[0].Text==examples[0][2],
        "Mixed: automatic initials retain grammar");
      await CheckMixed(endpoint);
      const string alternative="吃了饼干我好像很少去买";
      panel.TestHabits.Record(input,false,alternative);
      try{
        Assert((await panel.TestIme('q',input,before:context)).Split('\t')[2]==alternative,
          "Preserve learned first choice");
      }finally{panel.TestHabits.Clear();}
      endpoint.forced="吃了不过我还是很少去买\n"+alternative;
      try{
        var rows=(await panel.TestIme('g',input,before:context)).Split('\t').Skip(2).ToArray();
        Assert(rows[0]==examples[0][2]&&rows[1]==alternative&&!rows.Take(Lexicon.PageSize).Contains("吃了不过我还是很少去买")&&rows.Skip(Lexicon.PageSize).Contains("吃了不过我还是很少去买"),
          "Keep the complete parse and exact alternative before unverified extra slots");
        Assert(endpoint.body.Contains("除了 / 饼干 / 我 / 还 / 喜欢 / 沙琪玛")&&
          !endpoint.body.Contains("吃了不过")&&endpoint.calls==start+1,
          "Send only the segmented reading without extra cloud calls");
        endpoint.forced="我还是喜欢看中超";
        var match=await panel.TestIme('g',"whsxhkzc",before:"英超比赛也好看，");
        Assert(match.Split('\t')[2]==endpoint.forced,"Any API can outrank a grammar guess with an exact first reading");
      }finally{endpoint.forced=null;}
    }
  }
}
#endif
