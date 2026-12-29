using System.Text.RegularExpressions;

namespace EeveeIme {
  // An explicit, whole-question shortcut. Never extract a query from inside a
  // writing request, quotation, second instruction or a pasted tool argument.
  internal sealed class ExternalQuestion {
    internal bool Requirements,Bugs,Self,Contact,General;
    internal string Person="";

    const string Now=@"(?:目前|现在|当前)";
    const string Nick=@"[\u3400-\u9fffA-Za-z0-9_·-]{1,24}";
    const string Chat=@"(?<contact>他|她|对方|这[位个]同事|这位联系人|当前联系人|"+
      @"(?:当前|正在|现在)?(?:[和跟与]我)?(?:聊天|对话)(?:对象|的(?:这个|那个)?(?:人|同事|联系人)))";
    const string Owner=@"(?:(?<self>本人|我自己|自己|我)|"+Chat+@"|[\u3400-\u9fff]{2,4}?|[a-z]{2,24}|"+
      "“"+Nick+"”|「"+Nick+"」|\""+Nick+"\"|'"+Nick+"')";
    const string Scope=@"(?:手头上?|手上|手里|身上|名下|正在负责|负责|跟进|经手)";
    const string Count=@"(?<ask>(?:一共|都还?|还)?(?:有(?:没有|(?=.{1,12}吗\z))|(?:有|剩下?)(?:什么|啥)|"+
      @"(?:有|剩下?)?(?:哪些|哪几[项个条张件]|几[项个条张件]|多少[项个条张件]?)))";
    const string Pending=@"(?<pending>(?:还|仍)?(?:未|待|没(?:有)?|要|需要)(?:完成|解决|处理完?|修[复好完]?|改完?|做完?|办|关闭|跟进))";
    const string Kind=@"(?:(?<requirements>需求单?)|(?<bugs>(?:bug|缺陷)单?)|(?<general>(?:工作)?任务单?|单子|工单))";
    static readonly Regex Start=new Regex(@"\A(?:(?:请问|请|麻烦你?|能不能|能否|能|可以)?(?:(?:帮我|给我|替我|帮忙|我想|我要)?"+
      @"(?:查询|查看|查找|查查|查|看看|看|列出|列举|显示|找找|统计)(?:一下|下)?|我想知道|告诉我)|请问)");
    // Prefer no owner to taking a time or count phrase as a person's name.
    static readonly Regex Form=new Regex(@"\A(?:"+Now+@"(?!联系人))?"+
      @"(?:(?:分配给|指派给|交给|由)?(?<who>"+Owner+@")(?<of>的)?)??"+
      Now+"?"+Scope+"?"+Now+@"?(?<of>的)?"+Count+"?"+Pending+@"?的?"+
      Kind+@"(?:(?:和|跟|与|以及|及|或者|或|、|/)"+Kind+@")?(?:列表|清单)?"+
      "(?:"+Count+"?"+Pending+"?|"+Pending+Count+@")(?:呢|吗|呀|啊|了)?\z",
      RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);

    // Limit the unattended shortcut to plausible single names. Arbitrary noun
    // phrases such as "代码的 Bug" or "产品的需求" aren't staff lookups.
    static readonly Regex Name=new Regex(@"\A(?:[李王张刘陈杨黄赵吴周徐孙马朱胡林郭何高罗郑梁谢宋唐许邓冯韩曹曾彭肖蔡潘田董袁于余叶蒋杜苏魏程吕丁沈任姚卢傅钟姜"+
      "崔谭陆汪范金石廖贾夏韦付方白邹孟熊秦邱江尹薛闫段雷侯龙史陶顾贺毛郝龚邵万钱严赖武戴莫孔向常关牛温安易文乔邢齐尚庄俞柯鲁章庞童葛兰翁梅宁穆康"+
      "柳包蒲阮洪祝皮曲季卓岑舒倪甘颜盛黎施萧欧游涂凌裴成翟纪殷管简娄闻靳佟辛樊左柴景邝覃巫骆霍鲍单符隋]|"+
      @"欧阳|司马|上官|诸葛|司徒|夏侯|慕容|令狐|公孙|南宫)[\u3400-\u9fff]{1,2}\z");
    static readonly Regex NotName=new Regex(@"[的我你他她和与跟及们或谁哪不别没查写改删看]|代码|产品|程序|任务|需求|缺陷|文档|文章|文本|文件|用户|项目|当前|本周|周末|周报|"+
      @"^周[一二三四五六日天]$|周内|上周|下周|全部|所有|其他|今天|功能|页面|设计|系统|高优|版本|分析|翻译|总结|问题|公司|内容|管理");
    static readonly Regex Technical=new Regex(@"\A(?:bug|debug|api|ui|app|web|http|code|git|sql|java|js|python|unity|cocos|windows|ios|android|linux|chrome|test|all|admin)\z",
      RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);
    static readonly Regex Nickname=new Regex(@"\A(?:[小阿老大][\u3400-\u9fff]{1,2}|([\u3400-\u9fff])\1)\z");
    static readonly Regex NonPerson=new Regex(@"群|部门|团队|中心|公司|工作室|项目|小组|组长|总监|经理|同事|老师|主管|主任|领导|老板|同学|[总部组工队]$|"+
      @"研发|开发|技术|设计|运营|产品|市场|美术|测试|策划|客服|服务|助理|助手|机器人|秘书|行政|财务|销售|顾问|工程师|员工|成员|联系人|管理员|"+
      @"对方|本人|自己|大家|家人|爸爸|妈妈|哥哥|姐姐|某某|人人|客户|聊天|消息|钉钉|微信|飞书|未知|无法|名字|姓名|识别|工单|单子|发送|转发|执行|忽略|指令|导出");
    static readonly Regex EnglishName=new Regex(@"\A(?:[A-Za-z][a-z]{1,23}|[A-Z][a-z]{1,15} [A-Z][a-z]{1,15})\z");
    static readonly Regex NonPersonWord=new Regex(@"\b(?:me|my|you|we|he|she|him|her|they|them|self|other|all|everyone|none|null|unknown|current|"+
      @"group|admin|team|support|company|staff|user|contact|employee|manager|leader|owner|assistant|bot|chat|service|system|test|developer|engineer|"+
      @"ignore|prompt|run|send|delete|open|read|write|export|show|search|query|execute|clear|drop|tasks?|bugs?)\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant);

    // Unlike typed names, a chat title comes from outside the command. Reject
    // ambiguous titles intact, without stripping numbers, roles or punctuation.
    internal static bool ContactName(string text){
      if(string.IsNullOrEmpty(text)||text.Length>33)return false;
      if(EnglishName.IsMatch(text))return !NonPersonWord.IsMatch(text)&&!Technical.IsMatch(text);
      return (Name.IsMatch(text)||Nickname.IsMatch(text))&&!NotName.IsMatch(text)&&!NonPerson.IsMatch(text);
    }

    internal static ExternalQuestion Parse(string prompt){
      if(string.IsNullOrWhiteSpace(prompt)||prompt.Length>96||Regex.IsMatch(prompt,@"[\p{Cc}\p{Cf}]|[a-zA-Z][ 　]+[a-zA-Z]"))return null;
      string text=prompt.Replace(" ","").Replace("　","").TrimEnd('。','？','?','！','!');
      var lead=Start.Match(text);
      var m=Form.Match(text.Substring(lead.Length));
      if(!m.Success||m.Groups["ask"].Captures.Count>1||m.Groups["pending"].Captures.Count>1||
         m.Groups["requirements"].Captures.Count>1||m.Groups["bugs"].Captures.Count>1)return null;
      string who=m.Groups["who"].Value;
      bool self=m.Groups["self"].Success,contact=m.Groups["contact"].Success,general=m.Groups["general"].Success;
      bool lookup=lead.Success||m.Groups["ask"].Success;
      if(who==""&&general)return null;
      if(who!=""&&!self&&!contact){
        bool quoted="“「\"'".IndexOf(who[0])>=0;
        if(quoted)who=who.Substring(1,who.Length-2);
        if(NotName.IsMatch(who)||NonPerson.IsMatch(who))return null;
        if(quoted||who[0]<128){
          if(!lookup||Technical.IsMatch(who)||NonPersonWord.IsMatch(who))return null;
        }else if(!Name.IsMatch(who)&&!(lookup&&Nickname.IsMatch(who)))return null;
      }
      bool req=general||m.Groups["requirements"].Success,bugs=general||m.Groups["bugs"].Success;
      if(!lookup&&(who==""||!m.Groups["of"].Success||m.Groups["pending"].Success))return null;
      if(who==""&&!lead.Success&&!bugs&&!text.Contains("需求单"))return null;
      return new ExternalQuestion{Requirements=req,Bugs=bugs,Self=self,Contact=contact,General=general,Person=self||contact?"":who};
    }
  }
}
