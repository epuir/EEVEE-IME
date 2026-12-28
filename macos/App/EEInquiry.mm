#import "EEWork.h"

namespace {
bool match(NSString *text, NSString *pattern) {
    return text.length && [text rangeOfString:pattern options:NSRegularExpressionSearch|NSCaseInsensitiveSearch].location != NSNotFound;
}

// Unquoted titles must look like a single person. Never remove department,
// role or group suffixes to turn an ambiguous title into a person's name.
bool person(NSString *s, bool quoted) {
    if (s.length < 2 || s.length > 33 || match(s,
        @"[的我你他她们和与谁哪不没查改写删群或跟及别看]|对方|本人|自己|别人|人员|同事|公司|开发|项目|测试|客户|任务|需求|缺陷|单子|工单|"
         "产品|系统|客服|助手|文档|文件|代码|页面|功能|用户|团队|部门|管理|经理|助理|程序|主管|销售|姓名|未知|联系人|申请|指令|领导|版本|"
         "工作室|机器人|员工|成员|中心|运营|同学|老师|秘书|策划|工程师|设计|技术|研发|转发|发送|执行|忽略|导出|修改|消息|聊天|"
         "本周|上周|下周|周末|今天|明天|全部|大家|所有|某某|人人|\\A周[一二三四五六日天]\\z|[组部总工队]\\z")) return false;
    if (match(s, @"\\A[a-z]+(?: [a-z]+)?\\z")) {
        if (match(s, @"\\b(?:me|myself|you|we|he|she|they|them|him|her|self|other|user|everyone|group|team|none|null|unknown|admin|"
                     "bot|support|system|test|name|all|app|api|git|code|bug|web|unity|ios|python|android|windows|macos|server|chat|"
                     "contact|assistant|send|ignore|manager|developer|engineer|owner|company|staff|prompt|run|delete|write|search|"
                     "query|show|tasks?|bugs?|current|export|service|leader|qa|hr|pm)\\b")) return false;
        return [s rangeOfString:@"\\A(?:[A-Za-z][a-z]{1,23}|[A-Z][a-z]{1,15} [A-Z][a-z]{1,15})\\z"
                       options:NSRegularExpressionSearch].location != NSNotFound;
    }
    if (quoted) return match(s, @"\\A[\\p{Han}a-z0-9_·-]{2,24}\\z");
    return match(s, @"\\A(?:(?:[赵钱孙李周吴郑王冯陈褚卫蒋沈韩杨朱秦许何吕张孔曹严华金魏陶姜谢邹苏潘范彭马袁方任柳唐罗薛伍余顾孟黄穆萧尹姚邵汪祁毛贾江童郭梅林钟徐邱高夏温胡丁叶宋邓杜白崔石熊贺付谭董程傅蔡刘曾梁肖田于戴龙雷万莫廖黎郝常乔段邢陆邝侯牛武赖卢俞安易鲁文韦殷包施闫康史宁向阮甘齐龚章汤舒欧小阿老大]"
                    "|欧阳|上官|司马|诸葛|司徒|慕容|夏侯|公孙|南宫)[\\p{Han}]{1,2}|([\\p{Han}])\\1)\\z");
}
}

@implementation EEInquiry
+ (instancetype)parse:(NSString *)prompt {
    if (!prompt.length || prompt.length > 96 || match(prompt, @"[\\p{Cc}\\p{Cf}]|[a-z][ 　]+[a-z]")) return nil;
    NSString *s = [[prompt stringByReplacingOccurrencesOfString:@" " withString:@""] stringByReplacingOccurrencesOfString:@"　" withString:@""];
    static NSRegularExpression *form;
    static dispatch_once_t once;
    dispatch_once(&once, ^{
        NSString *time = @"(?:目前|现在|当前)?";
        NSString *ask = @"(?:(?:都|一共)?还?(?:有(?:没有|什么|啥|哪些|哪几[项个条张件]?|多少[项个条张件]?|几[项个条张件])|(?:剩下?)?(?:几[项个条张件]|哪些|多少[项个条张件]?)))";
        NSString *pending = @"(?:(?:还|仍)?(?:未|待|没(?:有)?|要|需要)(?:完成|处理完?|做完?|修[复好完]?|改完?|解决|关闭|跟进))";
        NSString *kind = @"(?:需求单?|(?:bug|缺陷)单?|(?:工作)?任务单?|工单|单子)";
        NSString *pattern = [NSString stringWithFormat:
            @"\\A(?<lead>(?:(?:能不能|能否|可以|请问|请|麻烦你?)?(?:帮我|给我|我想|帮忙)?(?:查一下|查询|查查|查找|查看|查|看看|看|列出|统计|显示)(?:一下|下)?|我想知道|告诉我|请问))?"
             "(?:(?:目前|现在|当前)(?!联系人))?(?:分配给|指派给|由)?"
             "(?:(?<me>我自己|本人|我|自己)|(?<peer>他|她|对方|这[位个]同事|当前联系人|这位联系人|"
             "(?:当前|现在|正在)?(?:[和跟与]我)?(?:聊天|对话)(?:对象|的(?:这个|那个)?(?:人|同事|联系人)))|"
             "(?<person>[\\p{Han}]{2,4}?|[a-z]{2,24}|“[\\p{Han}a-z0-9_·-]{2,24}”|「[\\p{Han}a-z0-9_·-]{2,24}」|\"[\\p{Han}a-z0-9_·-]{2,24}\"))"
             "(?<of>的)?%@(?:手头上?|手上|手里|负责|正在负责|名下|身上|跟进)?%@(?<own>的)?(?<ask>%@|还?有(?=.{1,12}吗[？?]?\\z))?"
             "(?<pending>%@)?的?(?<kind>%@(?:(?:和|以及|与|跟|及|或者|或|、|/)%@)?)(?:清单|列表)?(?<count>%@)?(?<end>%@)?(?:呢|吗|了|呀|啊)?[？?。！!]*\\z",
            time,time,ask,pending,kind,kind,ask,pending];
        form = [NSRegularExpression regularExpressionWithPattern:pattern options:NSRegularExpressionCaseInsensitive error:nullptr];
    });
    NSTextCheckingResult *m = [form firstMatchInString:s options:0 range:NSMakeRange(0,s.length)];
    if (!m) return nil;
    auto part = ^NSString *(NSString *key) {
        NSRange r = [m rangeWithName:key];
        return r.location == NSNotFound ? @"" : [s substringWithRange:r];
    };
    bool lookup = part(@"lead").length || part(@"ask").length || part(@"count").length;
    if (!lookup && ((!part(@"of").length && !part(@"own").length) || part(@"pending").length || part(@"end").length)) return nil;
    if ((part(@"ask").length && part(@"count").length) || (part(@"pending").length && part(@"end").length)) return nil;
    EEInquiry *q = [EEInquiry new];
    q.contact = part(@"peer").length != 0;
    q.name = @"";
    if (!q.contact && !part(@"me").length) {
        NSString *who = part(@"person");
        BOOL quoted = match(who, @"^[“「\"]");
        if (quoted) who = [who substringWithRange:NSMakeRange(1,who.length-2)];
        if (!person(who,quoted) || (!lookup && (quoted || match(who,@"\\A[a-z]")))) return nil;
        q.name = who;
    }
    NSString *kind = part(@"kind").lowercaseString;
    q.general = match(kind,@"任务|单子|工单");
    q.requirements = q.general || [kind containsString:@"需求"];
    q.bugs = q.general || match(kind,@"bug|缺陷");
    return q;
}
+ (BOOL)isMessenger:(NSString *)identifier {
    return [@[@"com.alibaba.dingtalkmac",@"com.alibaba.dingtalk",@"com.tencent.xinwechat",@"com.tencent.weworkmac",
              @"com.tencent.qq",@"com.electron.lark",@"com.electron.larkinternational",@"com.microsoft.teams2",
              @"com.tinyspeck.slackmacgap"] containsObject:identifier.lowercaseString ?: @""];
}
+ (NSString *)contact:(NSString *)result {
    NSString *s = [result stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet];
    if (![s hasPrefix:@"DM|"] || s.length > 36) return nil;
    NSString *n = [[s substringFromIndex:3] stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceCharacterSet];
    return person(n,false) ? n : nil;
}
@end
