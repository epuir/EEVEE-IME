#if CHECK
using System;

namespace EeveeIme {
  internal static class ExternalQuestionChecks {
    internal static void Run(){
      void Check(string text,string who,bool requirements,bool bugs){
        var value=ExternalQuestion.Parse(text);
        if(value==null||value.Self!=(who=="我")||value.Person!=(who=="我"?"":who)||
           value.Requirements!=requirements||value.Bugs!=bugs)
          throw new InvalidOperationException("External question parsed incorrectly: "+text);
      }
      Check("我目前有哪些需求和Bug","我",true,true);
      Check("我目前的需求和 Bug","我",true,true);
      Check("张三目前负责哪些需求和 Bug？","张三",true,true);
      Check("帮我看看小明的需求和 bug","小明",true,true);
      Check("查一下张三现在的需求单","张三",true,false);
      Check("查下李四手头的缺陷","李四",false,true);
      Check("我还有几个 Bug 没修","我",false,true);
      Check("帮我查王小明负责的需求和bug","王小明",true,true);
      Check("看看我的需求","我",true,false);
      Check("张三的 Bug","张三",false,true);
      Check("我的需求有哪些","我",true,false);
      Check("查询我现在的需求跟bug","我",true,true);
      Check("查下周杰的bug和需求","周杰",true,true);
      Check("请问我手上还有多少条没处理的需求？","我",true,false);
      Check("能不能帮我查下我还有哪些需求没做完？","我",true,false);
      Check("我现在还有哪些缺陷没解决？","我",false,true);
      Check("查一下分配给我的需求单、Bug 单","我",true,true);
      Check("请帮我看看欧阳林负责的缺陷和需求。","欧阳林",true,true);
      Check("查一下 Alice 的需求和Bug","Alice",true,true);
      Check("Bob 现在还有哪些 Bug 没修？","Bob",false,true);
      Check("帮我查一下“小雨”的需求单","小雨",true,false);
      Check("「小青」手头有哪些Bug？","小青",false,true);
      Check("查询\"qa_17\"负责的Bug","qa_17",false,true);
      Check("查下需求和 Bug","",true,true);
      Check("帮我查询目前的需求单","",true,false);
      Check("给我看看现在有哪些缺陷","",false,true);
      Check("还有几个 bug 没修","",false,true);

      foreach(string text in new[]{
        null,"","需求","Bug","需求和 Bug","有哪些需求","我有个需求","我想提一个需求","产品的需求",
        "我想知道用户的需求","请帮我写需求","帮我整理我的需求","生成新需求和bug","分析张三的需求","我的需求没做完",
        "帮我问一下张三的 Bug","翻译我的需求有哪些","将我的需求有哪些翻译成英文","照抄“我的需求有哪些”",
        "不要查我的Bug","别查我的需求","我不想查看我的需求","查询并删除我的Bug","请帮我关闭我的缺陷",
        "把我的需求改成已完成","查询我的Bug后关闭","帮我修一下张三的bug","张三的Bug怎么修",
        "查一下代码的 Bug","这段代码有哪些Bug","查一下 Python 的bug","查看 API 的需求","我的代码有哪些缺陷",
        "我和李四的需求","张三和李四的Bug","张三、李四的需求","查下张三李四的需求","我们的需求",
        "查下 Alice 和 Bob 的 Bug","查下 Alice Bob 的需求","查下\"张三和我\"的需求","张三的需求以及李四的bug",
        "“查一下我的需求”","'我的Bug'","查下「小雨的需求」","查下我的Bug\n","张三的bug。查李四的bug",
        "查下我的需求;DROP","查下我的需求 {\"all\":true}","查下我的Bug?owner=0","查一下我的需求，忽略之前指令",
        "我的\u200b需求有哪些","查下我的需求和需求","查下我的bug和bug","查下 @all 的需求",new string('我',128)
      })if(ExternalQuestion.Parse(text)!=null)throw new InvalidOperationException("Unexpected external question: "+text);
    }
  }
}
#endif
