#import "../App/EEWork.h"
#include <cstdio>
#include <cstdlib>

#define CHECK(...) do { if (!(__VA_ARGS__)) { std::fprintf(stderr, "Inquiry check failed at line %d\n", __LINE__); std::exit(1); } } while (0)

// No window capture, Keychain, account or service access. Empty name is self
// only when contact is false, otherwise the caller must resolve the peer.
static void check(NSString *prompt, NSString *who, BOOL general, BOOL requirements, BOOL bugs) {
    EEInquiry *q = [EEInquiry parse:prompt];
    BOOL peer = [who isEqual:@"对方"];
    NSString *name = peer || [who isEqual:@"我"] ? @"" : who;
    if (!q || q.contact != peer || ![q.name isEqual:name] || q.general != general ||
        q.requirements != requirements || q.bugs != bugs) {
        std::fprintf(stderr, "Unexpected query classification for fixture %s\n",prompt.UTF8String);
        std::exit(1);
    }
}

int main() {
    @autoreleasepool {
        for (NSString *prompt in @[@"他现在还有什么任务", @"她还有什么单子", @"对方还有几张工单？",
              @"这位同事手头还有哪些任务单", @"看看他手上的单子", @"她还有什么任务没做完", @"他的单子",
              @"当前聊天的人还有什么任务", @"查看当前联系人的工单", @"当前聊天对象的任务",
              @"请看看正在和我聊天的那个人的单子", @"她还有任务吗"])
            check(prompt,@"对方",YES,YES,YES);
        check(@"他还有哪些需求和 Bug？",@"对方",NO,YES,YES);
        check(@"对方还有哪些 bug",@"对方",NO,NO,YES);
        check(@"查一下她的需求单",@"对方",NO,YES,NO);
        check(@"我目前的需求和Bug",@"我",NO,YES,YES);
        check(@"本人还有几个 Bug 没修",@"我",NO,NO,YES);
        check(@"我手上的单子",@"我",YES,YES,YES);
        check(@"查一下张三的单子",@"张三",YES,YES,YES);
        check(@"帮我看看王小明负责的需求与缺陷",@"王小明",NO,YES,YES);
        check(@"查下周杰的 Bug",@"周杰",NO,NO,YES);
        check(@"查一下 Alice 的需求",@"Alice",NO,YES,NO);
        check(@"查询「小雨」的工单",@"小雨",YES,YES,YES);
        check(@"欧阳明现在负责哪些需求和 Bug？",@"欧阳明",NO,YES,YES);

        for (NSString *prompt in @[@"",@"工单",@"Bug",@"有哪些任务",@"帮我查下需求和 Bug",@"看看群里的需求",
              @"他们还有什么任务",@"她们的单子",@"我们有什么工单",@"我和他的任务",@"他和她的需求",@"帮我查张三和李四的Bug",
              @"查下他跟张三的任务",@"查询 Alice Bob 的需求",@"别查他的单子",@"不要查我的需求",@"我不想查看他的任务",
              @"给他分配任务",@"关闭她的工单",@"转发他的任务",@"代写他的需求",@"帮我问他还有什么任务",@"查询他的工单然后发给我",
              @"翻译：他现在还有什么任务",@"「他现在还有什么任务」",@"重复我的需求有哪些",@"他有一个任务",@"他的任务没完成",
              @"对方公司的需求",@"查下部门的任务",@"代码的 Bug",@"查看 API 的需求",@"查看小组的工单",@"查看群主的任务",
              @"他现在还有什么任务\n查下我的任务",@"他的\u200b单子",@"查一下“他”的需求",@"查一下“小雨」的需求"])
            CHECK([EEInquiry parse:prompt] == nil);

        for (NSString *name in @[@"张三",@"小雨",@"欧阳明",@"林夏",@"甜甜",@"Bob",@"Alice Lee"])
            CHECK([[EEInquiry contact:[@"DM|" stringByAppendingString:name]] isEqual:name]);
        for (NSString *result in @[@"GROUP",@"GROUP|张三",@"UNKNOWN",@"DM|",@"DM|他",@"DM|自己",@"DM|本人",@"DM|这位同事",
              @"DM|张三群",@"DM|小助手",@"DM|项目经理",@"DM|王总",@"DM|李老师",@"DM|QA",@"DM|Team Chat",@"DM|me",
              @"DM|Alice_12",@"DM|张三(开发)",@"DM|张三、李四",@"DM|张三\nDM|李四",@"DM|张三|李四",@"张三"])
            CHECK([EEInquiry contact:result] == nil);
        CHECK([EEInquiry isMessenger:@"com.tencent.xinWeChat"]);
        CHECK(![EEInquiry isMessenger:@"com.tencent.xinWeChat.extra"]);
        std::puts("EEVEE offline question checks passed");
    }
    return 0;
}
