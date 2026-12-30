#import "EETerminalReview.h"
#import "EETerminalJobs.h"
#import "EECommandLimits.h"
#import "EEVault.h"

namespace EETerminalReview {
namespace {
BOOL match(NSString *s, NSString *pattern) {
    return s.length && [s rangeOfString:pattern options:NSRegularExpressionSearch|NSCaseInsensitiveSearch].location!=NSNotFound;
}
NSString *trim(NSString *s) {
    return [s stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet];
}
}
// Lightweight in-process review only. No interpreter, command expansion,
// subprocess, clipboard access or filesystem reads on model output.
NSString *problem(NSString *script) {
    NSString *issue = EETerminalProblem(script,@"/");
    if (issue) return issue;
    if (script.length>EECommandLimit()) return @"命令超过自定义长度上限，请缩短后重试。";
    // A desktop program is never a zsh command.
    if (match(script,@"\\A\\s*(?:<#EeveePanel:|Eevee(?:JS|Scene)/)"))
        return @"这是跨平台绘图程序，请在「AI 指令」用自由编程模式打开。";
    if (!EETerminalControls(script)) return @"实时参数声明无效，请核对参数名、类型、范围和初值。";
    if (match(script,@"(?m)^\\s*(?:\x60\x60\x60|~~~|<script\\b|PS[ >]|\\$ )"))
        return @"有代码围栏、提示符或非 zsh 标记。";
    BOOL executable = NO, escaped = NO, comment = NO;
    unichar quote = 0;
    BOOL heredoc = [script containsString:@"<<"];
    for (NSUInteger i=0; i<script.length; ++i) {
        unichar c = [script characterAtIndex:i];
        if (comment) { if (c=='\n') comment = NO; continue; }
        if (escaped) { escaped = NO; continue; }
        if (c=='\\' && quote!='\'') { escaped = YES; continue; }
        if (quote) { if (c==quote) quote = 0; continue; }
        if (c=='#' && (!i || [NSCharacterSet.whitespaceAndNewlineCharacterSet characterIsMember:[script characterAtIndex:i-1]])) {
            comment = YES; continue;
        }
        if (![NSCharacterSet.whitespaceAndNewlineCharacterSet characterIsMember:c]) executable = YES;
        if (c=='\'' || c=='"' || c==96) quote = c;
    }
    if (!executable) return @"只有注释或空行，请先补充需求。";
    if (!heredoc && (quote || escaped)) return @"引号或续行符可能尚未闭合。";
    if (match(trim(script),@"(?:\\|\\|?|&&|\\\\)\\z|(?:待补充|未完待续|此处省略|truncated)\\s*\\z"))
        return @"命令结尾可能不完整。";
    return nil;
}
NSString *risk(NSString *script) {
    NSMutableArray *items = [NSMutableArray array];
    if (match(script,@"\\b(?:sudo|su|doas|chown|chmod|chflags)\\b")) [items addObject:@"提权或权限变更"];
    if (match(script,@"\\b(?:rm|rmdir|unlink|trash|truncate|mv|dd|diskutil)\\b|\\s-delete\\b")) [items addObject:@"删除或覆盖"];
    if (match(script,@">|\\b(?:cp|touch|tee|mkdir|install|defaults)\\b")) [items addObject:@"文件写入"];
    if (match(script,@"https?://|\\b(?:curl|wget|ssh|scp|git|rsync|nc|brew)\\b")) [items addObject:@"联网"];
    if (match(script,@"\\b(?:eval|exec|source|osascript|sh|bash|python3?|perl|ruby|node)\\b")) [items addObject:@"动态执行"];
    if (match(script,@"\\b(?:nohup|launchctl|disown)\\b|(?<!&)&(?![&>])")) [items addObject:@"后台进程"];
    return items.count ? [@"请核查可能的操作 · " stringByAppendingString:[items componentsJoinedByString:@"、"]] :
        @"未匹配常见风险标记。格式检查无法验证实际行为。";
}
NSString *json(id value) {
    NSData *data = [NSJSONSerialization dataWithJSONObject:value options:NSJSONWritingPrettyPrinted|NSJSONWritingWithoutEscapingSlashes error:nullptr];
    return data ? [[NSString alloc] initWithData:data encoding:NSUTF8StringEncoding] : nil;
}
NSDictionary *decode(NSString *answer) {
    if (!answer.length || answer.length>65536) return nil;
    NSData *data = [answer dataUsingEncoding:NSUTF8StringEncoding];
    id object = data ? [NSJSONSerialization JSONObjectWithData:data options:0 error:nullptr] : nil;
    return [object isKindOfClass:NSDictionary.class] ? object : nil;
}
NSArray *variants(NSString *answer) {
    NSDictionary *obj = decode(answer);
    NSArray *options = obj[@"options"];
    if (obj.count!=1) return @[];
    if (![options isKindOfClass:NSArray.class] || options.count>10) return @[];
    NSMutableArray *out = [NSMutableArray array];
    NSMutableSet *seen = [NSMutableSet set];
    for (NSDictionary *option in options) {
        if (![option isKindOfClass:NSDictionary.class] || ![option[@"script"] isKindOfClass:NSString.class]) continue;
        NSString *script = [option[@"script"] stringByReplacingOccurrencesOfString:@"\r\n" withString:@"\n"];
        NSString *key = trim(script);
        if (!key.length || [seen containsObject:key]) continue;
        [seen addObject:key];
        NSString *title = [option[@"name"] isKindOfClass:NSString.class] ? EETerminalName(option[@"name"]) : nil;
        title = title ?: [NSString stringWithFormat:@"方案 %lu",(unsigned long)out.count+1];
        [out addObject:@{@"title":title,@"script":script,@"issue":problem(script) ?: @""}];
    }
    return out;
}
// Only user-selected task-center output can enter a preview. Nothing is
// sampled from another app. Exclude the directory field and obvious secrets.
NSString *excerpt(NSString *output) {
    if (!output.length) return @"";
    NSArray *lines = [output componentsSeparatedByCharactersInSet:NSCharacterSet.newlineCharacterSet];
    if (lines.count>100) lines = [lines subarrayWithRange:NSMakeRange(lines.count-100,100)];
    NSMutableArray *safe = [NSMutableArray array];
    for (NSString *line in lines) {
        if (match(line,@"password|passwd|token|authorization|cookie|secret|bearer|api[ _-]?key|密码|密钥|令牌|"
                        @"[A-Za-z0-9_=+/\\-]{32,}|[\\p{Cf}\\x1B]|\\S+@\\S+|-----BEGIN"))
            [safe addObject:@"[已隐藏疑似敏感行]"];
        else [safe addObject:[line stringByReplacingOccurrencesOfString:@"/Users/[^/\\s]+" withString:@"~"
            options:NSRegularExpressionSearch range:NSMakeRange(0,line.length)]];
    }
    NSString *joined = [safe componentsJoinedByString:@"\n"];
    return joined.length<=8000 ? joined : [joined substringFromIndex:NSMaxRange([joined rangeOfComposedCharacterSequenceAtIndex:joined.length-8001])];
}
BOOL test(void) {
    if (!EEVaultOffline() || problem(@"printf '%s\\n' '示例'") || !problem(@"# 待补充") ||
        !problem(@"<#EeveePanel:value#>EeveeJS/1;duration|0;") || !problem(@"echo '未完成") || !problem(@"echo ok |") || !problem(@"~~~zsh\necho hi\n~~~") ||
        ![risk(@"mkdir 示例") containsString:@"写入"] || ![risk(@"curl") containsString:@"联网"]) return NO;
    NSArray *items = variants(json(@{@"options":@[@{@"script":@"pwd"},@{@"script":@"pwd\n"},
        @{@"name":@"未完成",@"script":@"echo ok &&"},@{@"script":@1}]}));
    NSString *safe = excerpt(@"ok\n/Users/sample/Desktop\npassword=placeholder\n完成");
    return items.count==2 && ![items[0][@"issue"] length] && [items[1][@"issue"] length] &&
        !variants(@"{\"options\":").count && !variants(@"{\"question\":\"补充时长\"}").count &&
        [safe containsString:@"~/Desktop"] && ![safe containsString:@"placeholder"] && [safe containsString:@"完成"];
}
}
