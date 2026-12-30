#pragma once
#import <Foundation/Foundation.h>

// This parser is also used by the Objective-C transport when a service
// answers with a bare Markdown table instead of the requested JSON envelope.
static inline NSString *EEChoiceTrim(NSString *s) {
    return [s stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet];
}
static inline BOOL EEChoiceMatch(NSString *s,NSString *pattern) {
    return s.length && [s rangeOfString:pattern options:NSRegularExpressionSearch|NSCaseInsensitiveSearch].location!=NSNotFound;
}
static inline NSString *EEChoiceCell(NSString *s) {
    s=EEChoiceTrim(s);
    for (NSString *mark in @[@"**",@"\x60"]) {
        if (s.length>=2*mark.length && [s hasPrefix:mark] && [s hasSuffix:mark])
            s=EEChoiceTrim([s substringWithRange:NSMakeRange(mark.length,s.length-2*mark.length)]);
    }
    return s;
}
static inline NSArray<NSString *> *EEChoiceFields(NSString *line) {
    NSString *s=[EEChoiceTrim(line) stringByReplacingOccurrencesOfString:@"｜" withString:@"|"];
    if ([s hasPrefix:@"|"]) s=[s substringFromIndex:1];
    if ([s hasSuffix:@"|"]) s=[s substringToIndex:s.length-1];
    return [s componentsSeparatedByString:@"|"];
}
static inline BOOL EEChoiceBlocked(NSString *prompt) {
    return EEChoiceMatch(prompt,@"步骤|教程|方法|清单|列表说明|过程|解释|为什么|区别|原理|代码块|脚本|函数|逐行|诗|原样|照抄|全文|文章|"
                         @"(?:只要|仅|只给|只需|只选)一个|表格|对比|比较|分析|汇总|统计|markdown|compare|instructions|steps|explain");
}
static inline BOOL EEChoiceAlternatives(NSString *prompt) {
    return EEChoiceMatch(prompt,@"候选|备选|选项|起名|取名|命名|名字|网名|名称|标题|短句|文案|昵称|怎么回|帮我回|回复|祝福语|搜索词|"
                         @"关键词|同义词|近义词|推荐.{0,6}(?:几|[两二三四五六七八九十2-9])|alternatives|suggestions|names\\b");
}
static inline BOOL EEChoiceSafeValue(NSString *s) {
    return s.length && s.length<=300 && ![s containsString:@"://"] &&
        !EEChoiceMatch(s,@"^[=+@-]|[\\x60<>{};\\p{Cc}\\p{Cf}\\p{Zl}\\p{Zp}]|\\[\\[EEVEE_|密码|密钥|验证码|令牌|password|bearer |api[-_ ]?key");
}
static inline BOOL EEChoiceBareHex(NSString *prompt,NSString *bundle) {
    return (EEChoiceMatch(bundle,@"cocos") && !EEChoiceMatch(prompt,@"#|css|网页")) ||
        EEChoiceMatch(prompt,@"(?:不带|不要|去掉|不加|无)\\s*#");
}
// nil denotes ordinary prose. An empty array denotes a table to preserve
// intact. Display metadata stays separate from selected and copied values.
static inline NSArray<NSString *> *EEChoiceTable(NSString *answer,NSString *prompt,NSString *bundle,
                                                NSMutableDictionary<NSString *,NSString *> *captions) {
    if (!answer.length || answer.length>200000 || ![answer containsString:@"-"] ||
        (![answer containsString:@"|"] && ![answer containsString:@"｜"])) return nil;
    if (EEChoiceBlocked(prompt) || [answer containsString:@"\x60\x60\x60"] || [answer containsString:@"~~~"] ||
        [answer containsString:@"[[EEVEE_"] || EEChoiceMatch(answer,@"\\A\\s*[\\[{]|<[/!a-z]|[\\p{Cf}\\x00-\\x08\\x0b\\x0c\\x0e-\\x1f]")) return @[];
    NSMutableArray<NSString *> *lines=[NSMutableArray array];
    for (NSString *raw in [answer componentsSeparatedByCharactersInSet:NSCharacterSet.newlineCharacterSet]) {
        NSString *line=EEChoiceTrim(raw);
        if (line.length) [lines addObject:line];
        if (lines.count>1024) return @[];
    }
    NSUInteger divider=0, columns=0;
    for (NSUInteger i=1;i+1<lines.count;++i) {
        NSString *line=lines[i];
        if (![line containsString:@"-"] || !EEChoiceMatch(line,@"^[-:|｜\\s]+$")) continue;
        NSArray *cells=EEChoiceFields(line);
        if (cells.count<2 || cells.count>16) continue;
        BOOL rule=YES;
        for (NSString *s in cells) if (!EEChoiceMatch(EEChoiceTrim(s),@"^:?-+:?$")) { rule=NO; break; }
        if (!rule) continue;
        if (divider) return @[];
        divider=i;
        columns=cells.count;
    }
    if (!divider) return nil;
    NSArray<NSString *> *headers=EEChoiceFields(lines[divider-1]);
    if (headers.count!=columns) return @[];
    NSUInteger label=NSNotFound, note=NSNotFound, value=NSNotFound;
    BOOL colour=NO;
    for (NSUInteger i=0;i<columns;++i) {
        NSString *s=EEChoiceCell(headers[i]);
        if (s.length>80) return @[];
        s=[[s componentsSeparatedByCharactersInSet:NSCharacterSet.whitespaceCharacterSet] componentsJoinedByString:@""];
        if (EEChoiceMatch(s,@"^(?:cocos(?:creator)?)?(?:(?:color|colour|颜色|配色)?(?:色值|颜色值|颜色代码|色号|色码|hex|hex值|rgba?|rrggbb(?:aa)?)|color|colour)"
                           @"(?:[（(](?:hex|rgba?|rrggbb(?:aa)?|[68八六]位)[)）])?$")) {
            if (value!=NSNotFound) return @[];
            value=i; colour=YES;
        } else if (EEChoiceMatch(s,@"^(?:候选值|可填值|填入值|输入值|填写内容|可填内容|候选名称|搜索词|关键词|标题|文案|value|keyword|title)$")) {
            if (value!=NSNotFound) return @[];
            value=i;
        } else if (EEChoiceMatch(s,@"^(?:名称|名字|配色|颜色|色名|颜色名|颜色名称|方案|选项|风格|类型|候选|name|label|style)$")) label=i;
        else if (EEChoiceMatch(s,@"^(?:简介|特点|说明|描述|寓意|含义|视觉感觉|视觉感受|视觉效果|感觉|推荐理由|适用场景|适合场景|description|note)$")) note=i;
    }
    if (value==NSNotFound || (label==NSNotFound && note==NSNotFound) || (!colour && !EEChoiceAlternatives(prompt))) return @[];
    BOOL bare=EEChoiceBareHex(prompt,bundle);
    NSMutableSet *seen=[NSMutableSet set];
    NSMutableArray *rows=[NSMutableArray array];
    for (NSUInteger i=divider+1;i<lines.count && rows.count<100;++i) {
        NSArray<NSString *> *cells=EEChoiceFields(lines[i]);
        if (cells.count<2) break;
        if (cells.count!=columns) continue;
        NSString *item=EEChoiceCell(cells[value]);
        if (colour) {
            if (!EEChoiceMatch(item,@"^#?[a-f0-9]{6}(?:[a-f0-9]{2})?$")) continue;
            if (bare && [item hasPrefix:@"#"]) item=[item substringFromIndex:1];
        } else if (!EEChoiceSafeValue(item)) continue;
        NSString *key=colour ? item.lowercaseString : item;
        if ([seen containsObject:key]) continue;
        [seen addObject:key];
        [rows addObject:item];
        if (captions) {
            NSMutableArray *info=[NSMutableArray array];
            NSString *name=label==NSNotFound ? @"" : EEChoiceCell(cells[label]);
            name=[name stringByReplacingOccurrencesOfString:@"^[^\\p{L}\\p{Nd}]+" withString:@""
                options:NSRegularExpressionSearch range:NSMakeRange(0,name.length)];
            NSString *detail=note==NSNotFound ? @"" : EEChoiceCell(cells[note]);
            if (name.length<=32 && EEChoiceSafeValue(name)) [info addObject:name];
            if (detail.length<=120 && EEChoiceSafeValue(detail)) [info addObject:detail];
            if (info.count) captions[item]=[info componentsJoinedByString:@" · "];
        }
    }
    return rows.copy;
}
static inline NSArray<NSString *> *EEChoiceRows(NSString *answer,NSString *prompt) {
    return EEChoiceTable(answer,prompt,@"",nil);
}
static inline NSArray<NSString *> *EEChoiceColours(NSString *answer,NSString *prompt,NSString *bundle,
                                                  NSMutableDictionary<NSString *,NSString *> *captions) {
    BOOL bare=EEChoiceBareHex(prompt,bundle);
    NSMutableArray *rows=[NSMutableArray array];
    NSMutableSet *seen=[NSMutableSet set];
    NSMutableDictionary *info=[NSMutableDictionary dictionary];
    NSRegularExpression *hex=[NSRegularExpression regularExpressionWithPattern:
        @"(?i)(?<![a-z0-9_#])#[a-f0-9]{6}(?:[a-f0-9]{2})?(?![a-z0-9_])" options:0 error:NULL];
    for (NSString *raw in [answer componentsSeparatedByCharactersInSet:NSCharacterSet.newlineCharacterSet]) {
        NSString *line=EEChoiceTrim(raw);
        if (!line.length) continue;
        NSArray<NSTextCheckingResult *> *found=[hex matchesInString:line options:0 range:NSMakeRange(0,line.length)];
        if (found.count>100) return nil;
        for (NSUInteger i=0;i<MAX(1u,found.count);++i) {
            NSRange range=found.count ? found[i].range : [line rangeOfString:
                @"(?i)(?:^|(?<=[：:|｜]))\\s*[a-f0-9]{6}(?:[a-f0-9]{2})?$" options:NSRegularExpressionSearch];
            if (range.location==NSNotFound) continue;
            NSString *code=EEChoiceTrim([line substringWithRange:range]);
            if (bare && [code hasPrefix:@"#"]) code=[code substringFromIndex:1];
            if ([seen containsObject:code.lowercaseString]) continue;
            [seen addObject:code.lowercaseString];
            [rows addObject:code];
            if (rows.count>100) return nil;
            if (found.count<2) {
                NSString *name=[line stringByReplacingCharactersInRange:range withString:@""];
                name=[name stringByTrimmingCharactersInSet:[NSCharacterSet characterSetWithCharactersInString:@" （）()-—：:|｜\x60"]];
                if (name.length<=30 && EEChoiceSafeValue(name)) info[code]=name;
            }
        }
    }
    if (rows.count<2) return nil;
    [captions addEntriesFromDictionary:info];
    return rows.copy;
}
static inline NSArray<NSString *> *EEComposerValues(NSArray<NSString *> *choices,NSString *prompt,NSString *bundle,
                                                   NSMutableDictionary<NSString *,NSString *> *captions) {
    // Some providers send each table row as a separate JSON choice. Do not
    // make headers and line separators independent insertable candidates.
    if (choices.count>2 && choices.count<=1024) {
        BOOL divider=NO;
        NSUInteger size=0;
        for (NSString *row in choices) {
            size+=row.length+1;
            if (size>200000) return choices;
            if ([row containsString:@"-"] && ([row containsString:@"|"] || [row containsString:@"｜"]) &&
                EEChoiceMatch(row,@"^[-:|｜\\s]+$")) divider=YES;
        }
        if (divider) {
            NSString *body=[choices componentsJoinedByString:@"\n"];
            NSArray *table=EEChoiceTable(body,prompt,bundle,captions);
            if (table) return table.count ? table : @[body];
        }
    }
    if (choices.count!=1 || EEChoiceBlocked(prompt)) return choices;
    NSString *answer=choices.firstObject;
    NSArray *rows=EEChoiceTable(answer,prompt,bundle,captions);
    if (rows) return rows.count ? rows : choices;
    if (answer.length>32000 || [answer containsString:@"~~~"] || [answer containsString:@"\x60\x60\x60"] ||
        [answer containsString:@"[[EEVEE_"] || [answer containsString:@"://"]) return choices;
    if (EEChoiceMatch(prompt,@"颜色|配色|色号|色值|色调|color|colour|hex\\b|rgb\\b")) {
        NSArray *colours=EEChoiceColours(answer,prompt,bundle,captions);
        if (colours.count) return colours;
    }
    if (!EEChoiceAlternatives(prompt) || ![answer containsString:@"\n"]) return choices;
    NSMutableOrderedSet *items=[NSMutableOrderedSet orderedSet];
    BOOL bullets=NO;
    for (NSString *raw in [answer componentsSeparatedByCharactersInSet:NSCharacterSet.newlineCharacterSet]) {
        NSString *line=EEChoiceTrim(raw);
        if (!line.length) continue;
        if (!items.count) bullets=EEChoiceMatch(line,@"^[-•*]\\s+\\S");
        NSString *prefix=bullets ? @"^[-•*]\\s+" :
            [NSString stringWithFormat:@"^%lu[.．、)）](?![0-9])\\s*",(unsigned long)items.count+1];
        NSRange match=[line rangeOfString:prefix options:NSRegularExpressionSearch];
        if (match.location==NSNotFound || items.count>=100) return choices;
        NSString *item=EEChoiceCell([line substringFromIndex:NSMaxRange(match)]);
        if (!EEChoiceSafeValue(item) || [items containsObject:item]) return choices;
        [items addObject:item];
    }
    return items.count>=2 ? items.array : choices;
}
