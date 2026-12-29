#import "EECompanionStore.h"
#import "EECompletion.h"
#import "EEVault.h"
#import <Carbon/Carbon.h>
#include <cmath>

NSString *const EECompanionPad = @"eevee.independent-pad";

namespace EECompanion {
NSArray<NSString *> *tones() { return @[@"自动",@"温柔",@"活泼",@"沉稳"]; }
NSArray<NSString *> *lengths() { return @[@"随内容调整",@"简短",@"详细"]; }

namespace {
NSString *const ownerArea = @"companion";
NSString *const habitArea = @"companion-habits";
constexpr NSUInteger maxGroups = 5000, maxVariants = 6;
constexpr double halfLife = 30*24*3600;
NSDictionary *profile, *groups;
NSUInteger revision = 1;
BOOL offline;

BOOL matches(NSString *s, NSString *pattern) {
    return s.length && [s rangeOfString:pattern options:NSRegularExpressionSearch|NSCaseInsensitiveSearch].location!=NSNotFound;
}
BOOL secure() { return !EEVaultOffline() && IsSecureEventInputEnabled(); }
BOOL sensitive(NSString *s) {
    return matches(s,@"[\\p{C}@＠]|\\p{Nd}{4}|[●•]{2}|://|www\\.|[a-z0-9_=-]{24,}|"
                     @"密码|验证码|口令|令牌|密钥|私钥|助记词|身份证|银行卡|手机号|账号|邮箱|登录|"
                     @"password|passwd|secret|token|bearer|cookie|api[ _-]?key|credential");
}
BOOL validName(NSString *s) {
    return [s isKindOfClass:NSString.class] && (!s.length ||
        (matches(s,@"\\A[\\p{Han}a-z0-9]{1,6}\\z") && !sensitive(s)));
}
BOOL validCode(NSString *s) {
    return [s isKindOfClass:NSString.class] && s.length<=128 &&
        matches(s,@"\\A[a-z]+(?:'[a-z]+)*\\z");
}
BOOL validWord(NSString *s) {
    return [s isKindOfClass:NSString.class] && s.length && s.length<=96 &&
        matches(s,@"\\p{Han}") && !sensitive(s);
}
BOOL validNumber(id n, NSInteger max) {
    return [n isKindOfClass:NSNumber.class] && [n integerValue]>=0 &&
        [n integerValue]<=max && [n doubleValue]==[n integerValue];
}
BOOL scores(id list, NSUInteger count) {
    if (![list isKindOfClass:NSArray.class] || [list count]!=count) return NO;
    for (NSNumber *number in list) if (!validNumber(number,1000000)) return NO;
    return YES;
}

NSDictionary *defaults() {
    return @{@"version":@1,@"enabled":@NO,@"learning":@NO,@"interactive":@YES,@"habits":@NO,
        @"name":@"",@"tone":@0,@"length":@0,@"count":@0,@"tones":@[@0,@0,@0],
        @"lengths":@[@0,@0],@"tasks":@[@0,@0,@0,@0]};
}
BOOL validProfile(NSDictionary *state) {
    return [state[@"version"] isEqual:@1] && validName(state[@"name"]) && validNumber(state[@"tone"],3) &&
        validNumber(state[@"length"],2) && validNumber(state[@"count"],1000000) &&
        validNumber(state[@"enabled"],1) && validNumber(state[@"learning"],1) &&
        validNumber(state[@"interactive"],1) && validNumber(state[@"habits"],1) &&
        scores(state[@"tones"],3) && scores(state[@"lengths"],2) && scores(state[@"tasks"],4);
}
BOOL writeProfile(NSDictionary *state, BOOL changed) {
    if (!validProfile(state) || !EEVaultWrite(ownerArea,state)) return NO;
    profile = state.copy;
    if (changed) {
        ++revision;
        if (![profile[@"habits"] boolValue]) groups = nil;
        if (!EEVaultOffline()) EEPreferencesChanged();
    }
    return YES;
}
NSInteger lead(NSArray *items, NSInteger minimum) {
    NSInteger best = 0, high = minimum-1;
    for (NSUInteger i=0; i<items.count; ++i) {
        NSInteger n = [items[i] integerValue];
        if (n>high) { high = n; best = i+1; }
        else if (n==high) best = 0;
    }
    return best;
}
NSInteger voice(NSDictionary *state) {
    NSInteger fixed = [state[@"tone"] integerValue];
    return fixed ? fixed : MAX(1,lead(state[@"tones"],2));
}
NSInteger detail(NSDictionary *state) {
    NSInteger fixed = [state[@"length"] integerValue];
    return fixed ? fixed : lead(state[@"lengths"],2);
}
NSArray *votes(NSArray *base, NSInteger signal, BOOL decrease) {
    if (signal<=0) return base;
    NSMutableArray *updated = [base mutableCopy];
    for (NSUInteger i=0; i<base.count; ++i) {
        NSInteger current = [base[i] integerValue];
        updated[i] = @((NSInteger)i+1==signal ? MIN(current+1,decrease ? 4 : 1000000) : MAX(0,current-(decrease ? 1 : 0)));
    }
    return updated;
}
struct Hints {
    NSInteger task = 0, tone = 0, length = 0;
    BOOL exact = NO;
};
// Return -1 for negated, ambiguous or descriptive cues. They should neither
// train the profile nor be overridden by a default on this turn.
NSInteger cue(NSString *text, NSArray *patterns, BOOL tone) {
    NSInteger found = 0;
    for (NSUInteger i=0; i<patterns.count; ++i) {
        NSRange at = [text rangeOfString:patterns[i] options:NSRegularExpressionSearch];
        if (at.location==NSNotFound) continue;
        NSString *before = [text substringToIndex:at.location], *after = [text substringFromIndex:NSMaxRange(at)];
        if (found || matches(before,@"(?:不|别|避免|不要|不用|禁止|无需|请勿)(?:写得|说得|再|很|太|过于|用|那么){0,3}\\z")) return -1;
        if (tone && !matches(before,@"(?:语气|口吻|风格|写得|说得|回答|表达|回复|文案|措辞)(?:要|更|再|请|偏|稍微)?\\z") &&
            !matches(after,@"\\A(?:一?[些点]|的?(?:语气|口吻|风格|写法|表达|回复|地写|地说)|[，。、！!？?])") && after.length) return -1;
        found = i+1;
    }
    return found;
}
Hints hints(NSString *request) {
    Hints h;
    NSString *own = [request stringByReplacingOccurrencesOfString:@"[“「『\"‘][^”」』\"’]*[”」』\"’]|\x60[^\x60]*\x60"
        withString:@" " options:NSRegularExpressionSearch range:NSMakeRange(0,request.length)];
    own = [own componentsSeparatedByCharactersInSet:[NSCharacterSet characterSetWithCharactersInString:@"：:\n\r"]].firstObject;
    if (matches(own,@"代码|编程|脚本|函数|调试|编译|终端|命令行|python|javascript|powershell")) h.task = 2;
    else if (matches(own,@"回复|润色|发给|聊天|代写|写一?[封句段]|文案")) h.task = 1;
    else if (matches(own,@"攻略|安排|行程|旅行|计划|预算|规划|清单")) h.task = 4;
    else if (matches(own,@"资料|解释|总结|讲讲|教程|学习|怎么|为什么|原理|科普|介绍")) h.task = 3;
    h.exact = h.task==2 || matches(own,@"翻译|照抄|原样|一字不改|只输出|仅输出|严格格式|json|xml|yaml|sql|正则");
    if (!h.exact) {
        h.tone = cue(own,@[@"温柔|温和|暖心|亲切|体贴|柔和",@"活泼|俏皮|可爱|幽默|风趣|搞笑|调皮|轻松",
                           @"正式|沉稳|严谨|严肃|稳重|商务|专业一点"],YES);
        h.length = cue(own,@[@"简短|简洁|精简|简练|短一?[些点]|一句话|只说重点|只给结论|言简意赅|别太长|不要太长",
                            @"详细|细致|详尽|多写一?点|展开说|展开讲|解释清楚|分步讲|一步一步"],NO);
    }
    return h;
}
BOOL applicable(NSString *request) {
    return [settings()[@"enabled"] boolValue] && !secure() && request.length && request.length<=8000 &&
        !sensitive(request) && !EECompanionRecall(request);
}

// A group key contains only the normalized app ID, spelling mode and spelling.
// Within a group, each record holds text, count, timestamp and decayed weight.
NSString *key(NSString *bundle, NSString *spelling, BOOL initials) {
    if (!matches(bundle,@"\\A[a-z0-9-]+(?:\\.[a-z0-9-]+)+\\z") || bundle.length>200 || !validCode(spelling)) return nil;
    if (![bundle isEqual:EECompanionPad] && (EEIsTerminal(bundle) ||
        matches(bundle,@"password|bitwarden|keepass|keychainaccess|onepassword|authenticator") ||
        (!EEVaultOffline() && !EEAllowedApp(bundle)))) return nil;
    return [NSString stringWithFormat:@"%@|%@|%@",bundle.lowercaseString,initials ? @"i" : @"m",spelling.lowercaseString];
}
BOOL validGroups(NSDictionary *data) {
    if (!data || data.count>maxGroups) return NO;
    for (NSString *group in data) {
        NSArray *parts = [group componentsSeparatedByString:@"|"], *rows = data[group];
        if (parts.count!=3 || !matches(parts[0],@"\\A[a-z0-9-]+(?:\\.[a-z0-9-]+)+\\z") ||
            ![@[@"m",@"i"] containsObject:parts[1]] || !validCode(parts[2]) ||
            ![rows isKindOfClass:NSArray.class] || !rows.count || rows.count>maxVariants) return NO;
        NSMutableSet *seen = [NSMutableSet set];
        for (NSArray *row in rows) {
            if (![row isKindOfClass:NSArray.class] || row.count!=4 || !validWord(row[0]) ||
                !validNumber(row[1],1000000) || ![row[2] isKindOfClass:NSNumber.class] ||
                ![row[3] isKindOfClass:NSNumber.class] || [row[2] doubleValue]<=0 ||
                [row[3] doubleValue]<=0 || [seen containsObject:row[0]]) return NO;
            [seen addObject:row[0]];
        }
    }
    return YES;
}
NSDictionary *history() {
    if (groups) return groups;
    NSDictionary *data = EEVaultRead(habitArea);
    if (validGroups(data)) groups = data;
    return groups;
}
BOOL writeHistory(NSDictionary *next, BOOL notify) {
    if (!EEVaultWrite(habitArea,next)) return NO;
    groups = next.copy;
    if (notify) {
        ++revision;
        if (!EEVaultOffline()) EEPreferencesChanged();
    }
    return YES;
}
double weight(NSArray *row, NSTimeInterval now) {
    return [row[3] doubleValue]*std::exp2(-MAX(0.0,now-[row[2] doubleValue])/halfLife);
}
NSArray *sorted(NSArray *rows, NSTimeInterval now) {
    return [rows sortedArrayUsingComparator:^NSComparisonResult(NSArray *a, NSArray *b){
        double left = weight(a,now), right = weight(b,now);
        if (left!=right) return left>right ? NSOrderedAscending : NSOrderedDescending;
        return [b[2] compare:a[2]];
    }];
}
NSArray *learn(NSArray *rows, NSString *word, NSTimeInterval now) {
    NSMutableArray *next = [NSMutableArray array];
    NSInteger count = 0;
    double score = 0;
    for (NSArray *row in rows) {
        if ([row[0] isEqual:word]) {
            count = [row[1] integerValue];
            score = weight(row,now);
        } else [next addObject:row];
    }
    [next insertObject:@[word,@(MIN(count+1,1000000)),@(now),@(score+1)] atIndex:0];
    if (next.count>maxVariants) [next removeObject:sorted(next,now).lastObject];
    return next;
}
NSTimeInterval newest(NSArray *rows) {
    NSTimeInterval result = 0;
    for (NSArray *row in rows) result = MAX(result,[row[2] doubleValue]);
    return result;
}
void prune(NSMutableDictionary *next) {
    if (next.count<=maxGroups) return;
    NSString *old = nil;
    NSTimeInterval first = 0;
    for (NSString *k in next) {
        NSTimeInterval last = newest(next[k]);
        if (!old || last<first) { old = k; first = last; }
    }
    if (old) [next removeObjectForKey:old];
}
NSString *manual(NSString *spelling) {
    if (EEVaultOffline()) return nil;
    return [NSUserDefaults.standardUserDefaults dictionaryForKey:@"CustomWords"][spelling.lowercaseString];
}
NSArray *rank(NSArray *base, NSArray *rows, NSString *custom, NSTimeInterval now) {
    if (!rows.count) return base;
    NSMutableOrderedSet *out = [NSMutableOrderedSet orderedSet];
    if (custom && [base containsObject:custom]) [out addObject:custom];
    for (NSArray *row in sorted(rows,now)) [out addObject:row[0]];
    [out addObjectsFromArray:base];
    return out.array;
}
}

NSDictionary *settings() {
    if (offline!=EEVaultOffline()) {
        offline = EEVaultOffline();
        profile = nil;
        groups = nil;
        ++revision;
    }
    if (profile) return profile;
    NSDictionary *data = EEVaultRead(ownerArea);
    if (data && !data.count) data = defaults();
    if (validProfile(data)) profile = data;
    return profile;
}
BOOL save(NSString *name, NSInteger tone, NSInteger length, BOOL enabled, BOOL learn, BOOL interactive, BOOL habits) {
    NSMutableDictionary *s = [settings() mutableCopy];
    if (!s || !validName(name) || (habits && !history())) return NO;
    [s addEntriesFromDictionary:@{@"name":name,@"tone":@(tone),@"length":@(length),@"enabled":@(enabled),
        @"learning":@(learn && enabled),@"interactive":@(interactive),@"habits":@(habits)}];
    return writeProfile(s,YES);
}
BOOL forgetOwner(BOOL clear) {
    NSDictionary *before = settings();
    if (!before) return NO;
    NSMutableDictionary *next = [defaults() mutableCopy];
    next[@"interactive"] = before[@"interactive"];
    next[@"habits"] = before[@"habits"];
    if (!clear) for (NSString *k in @[@"name",@"tone",@"length",@"enabled",@"learning"]) next[k] = before[k];
    return writeProfile(next,YES);
}
NSString *describe() {
    NSDictionary *s = settings();
    if (!s) return @"无法读取加密偏好，请检查钥匙串。已有记录保持不变。";
    if (![s[@"enabled"] boolValue]) return @"主人记忆已关闭。启用并保存后，称呼用于本机互动，语气和篇幅用于普通 AI 指令。";
    NSInteger task = lead(s[@"tasks"],3);
    NSArray *categories = @[@"暂无明显偏好",@"聊天和代写",@"编程和命令",@"学习和查资料",@"日常规划"];
    return [NSString stringWithFormat:@"%@，当前语气为%@，篇幅为%@。\n已统计 %@ 次普通指令。常用场景 · %@",
        [s[@"name"] length] ? s[@"name"] : @"主人",tones()[voice(s)],lengths()[detail(s)],s[@"count"],categories[task]];
}
NSArray *records(NSString *query) {
    NSDictionary *data = history();
    if (!data) return nil;
    NSMutableArray *out = [NSMutableArray array];
    for (NSString *group in data) {
        NSArray *parts = [group componentsSeparatedByString:@"|"];
        NSString *name = [parts[0] isEqual:EECompanionPad] ? @"独立面板" : parts[0];
        BOOL hit = !query.length || [name localizedCaseInsensitiveContainsString:query] ||
            [parts[2] localizedCaseInsensitiveContainsString:query];
        for (NSArray *row in data[group]) {
            if (!hit && ![row[0] localizedCaseInsensitiveContainsString:query]) continue;
            [out addObject:@{@"group":group,@"app":name,@"mode":[parts[1] isEqual:@"i"] ? @"简拼" : @"混拼",
                @"keys":parts[2],@"text":row[0],@"count":row[1],@"time":row[2]}];
        }
    }
    return [out sortedArrayUsingDescriptors:@[[NSSortDescriptor sortDescriptorWithKey:@"time" ascending:NO]]];
}
BOOL forgetRows(NSArray *selected) {
    NSMutableDictionary *data = [history() mutableCopy];
    if (!data || !selected.count) return NO;
    for (NSDictionary *row in selected) {
        NSString *k = row[@"group"];
        NSMutableArray *remaining = [NSMutableArray array];
        for (NSArray *choice in data[k]) if (![choice[0] isEqual:row[@"text"]]) [remaining addObject:choice];
        if (remaining.count) data[k] = remaining;
        else [data removeObjectForKey:k];
    }
    return writeHistory(data,YES);
}
BOOL clearRows() { return writeHistory(@{},YES); }
}

using namespace EECompanion;

NSUInteger EECompanionRevision(void) { settings(); return revision; }
BOOL EECompanionRecall(NSString *request) {
    return matches(request,@"\\A\\s*(?:伊布[，, ]*)?(?:查看主人记忆|看看主人记忆|主人记忆|你(?:都)?记得我什么|"
        @"你对我了解多少|你记得我的哪些偏好)[？?。！!]*\\s*\\z");
}
NSString *EECompanionPrompt(NSString *request) {
    if (!applicable(request)) return request;
    Hints h = hints(request);
    if (h.exact) return request;
    NSDictionary *state = settings();
    NSString *tone = h.tone ? @"" : @[@"",@"语气温柔自然。",@"语气轻松活泼。",@"语气沉稳得体。"][voice(state)];
    NSString *length = h.length ? @"" : @[@"",@"简短说明重点。",@"分步说明细节。"][detail(state)];
    if (!tone.length && !length.length) return request;
    return [NSString stringWithFormat:@"仅在适合且用户未指定时参考以下偏好。%@%@本次要求和格式优先，"
        @"不要添加私人称呼或提及偏好。\n本次请求：\n%@",tone,length,request];
}
void EECompanionAnswered(NSString *request, NSUInteger token) {
    if (token!=EECompanionRevision() || ![settings()[@"learning"] boolValue] || !applicable(request)) return;
    Hints h = hints(request);
    NSMutableDictionary *state = [settings() mutableCopy];
    state[@"count"] = @(MIN(1000000,[state[@"count"] integerValue]+1));
    state[@"tasks"] = votes(state[@"tasks"],h.task,NO);
    if (![state[@"tone"] integerValue]) state[@"tones"] = votes(state[@"tones"],h.tone,YES);
    if (![state[@"length"] integerValue]) state[@"lengths"] = votes(state[@"lengths"],h.length,YES);
    writeProfile(state,NO);
}
BOOL EECompanion::interactionsEnabled() {
    return !secure() && [settings()[@"interactive"] boolValue];
}
NSString *EECompanion::feedbackLine(EECompanionEvent event,NSUInteger variant) {
    if (event<EECompanionTyping || event>=EECompanionEventCount || !interactionsEnabled()) return @"";
    NSDictionary *state = settings();
    BOOL enabled = [state[@"enabled"] boolValue];
    NSString *name = enabled && [state[@"name"] length] ? state[@"name"] : @"主人";
    NSInteger v = enabled ? voice(state) : 1;
    static NSArray *voices;
    static dispatch_once_t once;
    dispatch_once(&once,^{
        voices = @[
            @[@"慢慢打，我在。|我听着呢。",@"挑个合适的吧。|这条合适吗？",@"想写什么呢？|今天想聊什么？",
              @"稍等一会儿。|我陪你等。",@"先看看合不合适。|结果出来啦。",@"好快呀，我跟上啦。|慢慢来就好。",
              @"换一页看看。|再找找看。",@"接着说吧。|还想补充什么？",@"已经复制好啦。",@"再改一改吧。|不急，慢慢改。",
              @"先核对要附的图片。",@"看看填入的位置吧。",@"去聊天窗接着说。",@"这次只用文字。"],
            @[@"跟上啦！|继续继续！",@"这条怎么样？|我陪你挑！",@"来个新点子？|开始吧！",
              @"稍等一下呀。|一起等一会儿。",@"准备好啦！|快看看吧！",@"手速好快！|我追上啦！",
              @"再翻一页！|看看下一组！",@"接着聊！|下一个问题呢？",@"复制好啦！",@"换个说法试试！|再来一版？",
              @"看看图片选对了吗？",@"填入啦，再检查一眼！",@"去聊天窗吧！",@"好，这次只发文字！"],
            @[@"请继续输入。|等你写好。",@"请核对选词。|确认后再选用。",@"请说说需求。|准备好了。",
              @"正在整理。|请稍候。",@"请核对结果。|可以查看结果了。",@"我还在听。|请继续。",
              @"已换页。|请查看这一页。",@"请补充问题。|接着上一轮。",@"已复制所选内容。",@"可以继续修改。|请核对修改内容。",
              @"请确认附图范围。",@"请核对填入内容。",@"可在聊天窗继续。",@"本次仅使用文字。"]
        ];
    });
    NSArray *versions = [voices[v-1][event] componentsSeparatedByString:@"|"];
    NSString *line = versions[variant%versions.count];
    return event==EECompanionAsking ? [NSString stringWithFormat:@"%@，%@",name,line] : line;
}
NSString *EECompanionLine(EECompanionEvent event) { return feedbackLine(event,0); }
BOOL EECompanionHabitsEnabled(void) { return !secure() && [settings()[@"habits"] boolValue]; }
NSArray<NSString *> *EECompanionWords(NSString *bundle, NSString *spelling, BOOL initials, NSArray<NSString *> *local) {
    if (![settings()[@"habits"] boolValue] || secure()) return local;
    NSString *k = key(bundle,spelling,initials);
    if (!k) return local;
    return rank(local,history()[k],manual(spelling),NSDate.date.timeIntervalSince1970);
}
void EECompanionPicked(NSString *bundle, NSString *spelling, BOOL initials, NSString *word) {
    if (![settings()[@"habits"] boolValue] || secure() || !validWord(word)) return;
    NSString *k = key(bundle,spelling,initials);
    if (!k || [manual(spelling) isEqual:word] ||
        (initials && (word.length!=spelling.length || !matches(word,@"\\A[\\u3400-\\u9fff]+\\z")))) return;
    NSMutableDictionary *next = [history() mutableCopy];
    if (!next) return;
    next[k] = learn(next[k],word.precomposedStringWithCanonicalMapping,NSDate.date.timeIntervalSince1970);
    prune(next);
    writeHistory(next,NO);
}

namespace {
BOOL checkOwner() {
    NSString *request = @"帮我回复，活泼一点，简短一些";
    if ([settings()[@"enabled"] boolValue] || [settings()[@"learning"] boolValue] || [settings()[@"habits"] boolValue] ||
        ![EECompanionPrompt(request) isEqual:request] || !EECompanionRecall(@"伊布，你记得我什么？") ||
        EECompanionRecall(@"请帮我回复伊布，你记得我什么？") || !EECompanionLine(EECompanionTyping).length ||
        save(@"超过六个字的称呼",0,0,YES,YES,YES,NO) || save(@"a|b",0,0,YES,YES,YES,NO) ||
        !save(@"小林",0,0,YES,YES,YES,NO) || ![EECompanionLine(EECompanionAsking) containsString:@"小林"] ||
        !testFeedback(YES)) return NO;
    if (![EECompanionPrompt(@"写个开场白") containsString:@"温柔"] ||
        ![EECompanionPrompt(@"原样翻译") isEqual:@"原样翻译"] ||
        ![EECompanionPrompt(@"这是密码") isEqual:@"这是密码"] || ![EECompanionPrompt(request) isEqual:request]) return NO;
    for (NSUInteger i=0; i<2; ++i) EECompanionAnswered(request,EECompanionRevision());
    EECompanionAnswered(@"帮我回复「正式一点，详细一点」",EECompanionRevision());
    EECompanionAnswered(@"不要正式，不要详细",EECompanionRevision());
    EECompanionAnswered(@"验证码1234",EECompanionRevision());
    EECompanionAnswered(@"查看 https://example.org/",EECompanionRevision());
    NSString *style = EECompanionPrompt(@"继续写");
    if (![style containsString:@"活泼"] || ![style containsString:@"简短"] || [style containsString:@"小林"] ||
        [settings()[@"count"] integerValue]!=4 || ![settings()[@"tasks"][0] isEqual:@3] ||
        ![describe() containsString:@"聊天和代写"] || hints(@"正式上线的新闻").tone>0 ||
        ![EECompanionPrompt(@"正式一点，详细一点") isEqual:@"正式一点，详细一点"]) return NO;
    NSString *saved = [[NSString alloc] initWithData:[NSJSONSerialization dataWithJSONObject:EEVaultRead(ownerArea)
        options:0 error:nullptr] encoding:NSUTF8StringEncoding];
    if ([saved containsString:@"帮我"] || [saved containsString:@"回复"] || [saved containsString:@"活泼"] ||
        !save(@"小林",3,2,YES,NO,NO,NO) || EECompanionLine(EECompanionSelecting).length || !testFeedback(NO) ||
        ![EECompanionPrompt(@"写点新鲜的") containsString:@"沉稳"] ||
        ![EECompanionPrompt(@"写点新鲜的") containsString:@"分步"]) return NO;
    EECompanionAnswered(request,EECompanionRevision());
    if ([settings()[@"count"] integerValue]!=4 || !save(@"小林",0,0,YES,YES,YES,NO)) return NO;
    NSUInteger stale = EECompanionRevision();
    if (!forgetOwner(NO)) return NO;
    EECompanionAnswered(request,stale);
    return [settings()[@"count"] integerValue]==0 && [settings()[@"name"] isEqual:@"小林"] && forgetOwner(YES) &&
        ![settings()[@"enabled"] boolValue] && ![settings()[@"learning"] boolValue] && ![settings()[@"name"] length];
}

BOOL checkHabits() {
    NSString *app = @"org.example.Editor", *other = @"org.example.Chat";
    NSArray *base = @[@"微笑",@"我想",@"微信"];
    EECompanionPicked(app,@"wx",NO,@"我想");
    if (records(@"").count || !save(@"",0,0,NO,NO,YES,YES)) return NO;
    for (NSString *text in @[@"raw",@"账号1234",@"示例＠测试",@"网站 https://example.org/",@"验证码",@"图１２３４"])
        EECompanionPicked(app,@"wx",NO,text);
    EECompanionPicked(nil,@"wx",NO,@"我想");
    EECompanionPicked(@"com.apple.Terminal",@"wx",NO,@"我想");
    EECompanionPicked(app,@"wx",YES,@"我不想");
    EECompanionPicked(app,@"w x",NO,@"我想");
    if (records(@"").count) return NO;
    EECompanionPicked(app,@"WX",NO,@"我想");
    EECompanionPicked(app.lowercaseString,@"wx",NO,@"我想");
    EECompanionPicked(app,@"wx",NO,@"微信");
    EECompanionPicked(app,@"wx",YES,@"我先");
    EECompanionPicked(other,@"wx",NO,@"午休");
    EECompanionPicked(EECompanionPad,@"wx",NO,@"晚霞");
    groups = nil;
    if (![EECompanionWords(app,@"wx",NO,base) isEqual:@[@"我想",@"微信",@"微笑"]] ||
        ![EECompanionWords(app,@"wx",YES,base).firstObject isEqual:@"我先"] ||
        ![EECompanionWords(other,@"wx",NO,base).firstObject isEqual:@"午休"] ||
        ![EECompanionWords(EECompanionPad,@"wx",NO,base).firstObject isEqual:@"晚霞"] ||
        records(@"wx").count!=5 || records(@"EDITOR").count!=3 || records(@"独立面板").count!=1 ||
        ![records(@"我想").firstObject[@"count"] isEqual:@2] || !testPanel()) return NO;
    if (!save(@"",0,0,NO,NO,YES,NO)) return NO;
    EECompanionPicked(app,@"wx",NO,@"危险");
    if (![EECompanionWords(app,@"wx",NO,base) isEqual:base] || records(@"危险").count ||
        !save(@"",0,0,NO,NO,YES,YES) || !forgetRows(records(@"我想")) || records(@"我想").count ||
        records(@"EDITOR").count!=2 || ![EECompanionWords(app,@"wx",NO,base).firstObject isEqual:@"微信"]) return NO;
    NSArray *earlier = learn(@[],@"我想",10);
    earlier = learn(earlier,@"我想",11);
    NSArray *later = learn(earlier,@"微信",12+2*halfLife);
    if (![rank(base,later,nil,12+2*halfLife).firstObject isEqual:@"微信"] ||
        ![rank(base,later,@"微笑",12+2*halfLife).firstObject isEqual:@"微笑"]) return NO;
    for (NSString *s in @[@"候选甲",@"候选乙",@"候选丙",@"候选丁",@"候选戊",@"候选己",@"候选庚"])
        later = learn(later,s,20+2*halfLife);
    if (later.count!=maxVariants) return NO;
    NSMutableDictionary *many = [NSMutableDictionary dictionaryWithObject:earlier forKey:@"old"];
    for (NSUInteger i=0; i<maxGroups; i++) many[@(i).stringValue] = @[later.firstObject];
    prune(many);
    if (many.count!=maxGroups || many[@"old"] || !clearRows()) return NO;
    groups = nil;
    return history() && !records(@"").count;
}
}

BOOL EETestCompanion(void) {
    if (!EEVaultOffline()) return NO;
    NSDictionary *owner = EEVaultRead(ownerArea), *habits = EEVaultRead(habitArea);
    if (!owner || !habits) return NO;
    profile = nil;
    groups = nil;
    BOOL ok = EEVaultWrite(ownerArea,@{}) && EEVaultWrite(habitArea,@{}) && checkOwner() && checkHabits();
    BOOL restored = EEVaultWrite(ownerArea,owner);
    restored = EEVaultWrite(habitArea,habits) && restored;
    profile = nil;
    groups = nil;
    ++revision;
    return ok && restored;
}
