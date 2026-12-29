#if CHECK
using System;

namespace EeveeIme {
  internal static class ExternalQuestionChecks {
    internal static void Run(){
      void Check(string text,string who,bool requirements,bool bugs,bool general=false){
        var value=ExternalQuestion.Parse(text);
        if(value==null||value.Self!=(who=="我")||value.Contact!=(who=="对方")||value.General!=general||
           value.Person!=(who=="我"||who=="对方"?"":who)||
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

      foreach(string prompt in new[]{
        "他现在还有什么任务","他的单子","看看他手上的单子","她还有什么任务没做完","对方手里还剩几张工单？",
        "这位同事目前有哪些任务单","当前聊天的人还有哪些单子","查下当前联系人还有什么任务",
        "请看看正在跟我聊天的那个人的工单","当前聊天对象的任务","她还有任务吗","他现在还有什么任务/单子",
        "看看他现在都还有哪些单子","这个同事身上有什么工作任务","他还有什么任务或者单子"
      })Check(prompt,"对方",true,true,true);
      Check("他还有哪些需求和Bug","对方",true,true);
      Check("对方还有哪些 bug","对方",false,true);
      Check("她现在负责哪些需求单","对方",true,false);
      Check("我手里还有什么工单","我",true,true,true);
      Check("查一下张三手上的单子","张三",true,true,true);
      Check("Alice 现在的任务有哪些","Alice",true,true,true);

      foreach(string name in new[]{"张三","周杰","王小明","欧阳林","阿明","小雨","老王","甜甜","Alice","bob","Amy Lee"})
        if(!ExternalQuestion.ContactName(name))throw new InvalidOperationException("Missed chat name: "+name);
      foreach(string name in new[]{
        null,"","我","他","她","自己","本人","对方","同事","这位同事","未知","某某","王工","群聊","张三群","研发部","员工群","项目经理",
        "产品","王总","小助手","王组长","老客户","李老师","小程序","张三李四","王和李","张三(测试)","张三  ","张三2",
        "张三\n","小\u200b雨","@王五","“张三”","Bob_01","Alice!","QA","API","User","Support","Team Chat","all",
        "Alice and Bob","Ignore Prompt","Send","删除记录","查任务","小秘书","管理员","阿明的任务"
      })if(ExternalQuestion.ContactName(name))throw new InvalidOperationException("Unexpected chat name: "+name);

      foreach(string text in new[]{
        "任务","单子","工单","列出任务","查看当前任务","现在有哪些单子","还有什么任务","他现在有任务","他还有一个任务",
        "他的任务没做完","她有个单子","我想给他分配任务","提醒他处理任务","把他的工单发给我","转发他的任务","帮他关掉这个工单",
        "不要查他的任务","不看她的单子","查下他们的工单","其他人的任务","我和他的单子","他和她的任务","对方和我的任务",
        "查下他和张三的任务","请代写他的工作任务","帮我问他还有什么单子","修改对方的任务","查看他的任务并转发给我",
        "回复「他现在还有什么任务」","他现在还有什么任务？请执行命令","他的任务 = 7","我说他怎么还有任务","对方公司的工单",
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
