#import "EESitesDocument.h"
#import "EEWeb.h"
#import <CoreText/CoreText.h>

namespace EESites {

NSString *clip(NSString *value, NSUInteger length) {
    if (![value isKindOfClass:NSString.class]) return @"";
    if (value.length <= length) return value;
    return [value substringToIndex:[value rangeOfComposedCharacterSequenceAtIndex:length].location];
}

NSString *address(NSString *value) {
    if (![value isKindOfClass:NSString.class]) return nil;
    NSString *s = [value stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet];
    if (![s containsString:@"://"]) s = [@"https://" stringByAppendingString:s];
    if (!EEWebCanFetch(s)) return nil;
    NSURLComponents *parts = [NSURLComponents componentsWithString:s];
    parts.scheme = @"https";
    parts.host = parts.host.lowercaseString;
    parts.port = nil;
    if (!parts.path.length) parts.path = @"/";
    return EEWebCanFetch(parts.string) ? parts.string : nil;
}

NSDictionary *entry(NSString *kind, NSString *title, NSArray *urls) {
    if (![title isKindOfClass:NSString.class] || !title.length || title.length>160 ||
        ![urls isKindOfClass:NSArray.class] || !urls.count || urls.count>5 ||
        ![@[@"site",@"article",@"split"] containsObject:kind] ||
        ([kind isEqual:@"site"] && urls.count!=1) || ([kind isEqual:@"split"] && urls.count<2)) return nil;
    NSMutableOrderedSet *clean = [NSMutableOrderedSet orderedSet];
    for (NSString *value in urls) {
        NSString *url = address(value);
        if (!url || [clean containsObject:url]) return nil;
        [clean addObject:url];
    }
    return @{@"id":NSUUID.UUID.UUIDString, @"kind":kind, @"title":title, @"urls":clean.array,
             @"created":@((long long)NSDate.date.timeIntervalSince1970), @"favorite":@([kind isEqual:@"site"])};
}

// Keep plain text and row arrays only. References are 1-based indices into the
// fetched set. No URL, markup, or formatting instruction from the model is run.
static BOOL plain(id s, NSUInteger capacity) {
    return [s isKindOfClass:NSString.class] && [s length] && [s length]<=capacity &&
        [s rangeOfString:@"(?i)://|www\\.|javascript:|data:|file:|[\\u202a-\\u202e\\u2066-\\u2069]"
                 options:NSRegularExpressionSearch].location==NSNotFound;
}

static BOOL validRows(id rows) {
    if (!rows) return YES;
    if (![rows isKindOfClass:NSArray.class] || [rows count]>40) return NO;
    NSUInteger width = 0;
    for (NSArray *row in rows) {
        if (![row isKindOfClass:NSArray.class] || row.count<2 || row.count>4 ||
            (width && width!=row.count)) return NO;
        for (NSString *cell in row) if (!plain(cell,96)) return NO;
        width = row.count;
    }
    return YES;
}

NSDictionary *article(NSString *reply, NSArray *urls) {
    if (!reply.length || reply.length>64000) return nil;
    NSString *raw = [reply stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet];
    if ([raw hasPrefix:@"\x60\x60\x60"] && [raw hasSuffix:@"\x60\x60\x60"]) {
        NSUInteger first = [raw rangeOfString:@"\n"].location;
        if (first==NSNotFound || first+4>raw.length) return nil;
        raw = [raw substringWithRange:NSMakeRange(first+1,raw.length-first-4)];
    }
    NSDictionary *obj = [NSJSONSerialization JSONObjectWithData:[raw dataUsingEncoding:NSUTF8StringEncoding]
                                                        options:0 error:nullptr];
    if (![obj isKindOfClass:NSDictionary.class] || !plain(obj[@"title"],160) ||
        ![obj[@"sections"] isKindOfClass:NSArray.class] || [obj[@"sections"] count]>32) return nil;
    NSMutableDictionary *item = [entry(@"article",obj[@"title"],urls) mutableCopy];
    if (!item) return nil;
    NSMutableArray *parts = [NSMutableArray array];
    for (NSDictionary *part in obj[@"sections"]) {
        if (![part isKindOfClass:NSDictionary.class]) continue;
        NSNumber *source = part[@"source"];
        if (![source isKindOfClass:NSNumber.class] || CFGetTypeID((__bridge CFTypeRef)source)==CFBooleanGetTypeID() ||
            source.integerValue<1 || source.integerValue>(NSInteger)urls.count ||
            source.doubleValue!=source.integerValue || !plain(part[@"title"],160) ||
            !plain(part[@"text"],4000) || !validRows(part[@"rows"])) continue;
        [parts addObject:@{@"title":part[@"title"], @"text":part[@"text"], @"source":source,
                           @"rows":part[@"rows"] ?: @[]}];
    }
    if (!parts.count) return nil;
    item[@"sections"] = parts;
    return item;
}

static NSString *escape(NSString *value) {
    NSString *s = [value stringByReplacingOccurrencesOfString:@"&" withString:@"&amp;"];
    s = [s stringByReplacingOccurrencesOfString:@"<" withString:@"&lt;"];
    s = [s stringByReplacingOccurrencesOfString:@">" withString:@"&gt;"];
    return [s stringByReplacingOccurrencesOfString:@"\"" withString:@"&quot;"];
}

static NSString *stamp(NSDictionary *item) {
    NSDate *created = [NSDate dateWithTimeIntervalSince1970:[item[@"created"] doubleValue]];
    return [NSDateFormatter localizedStringFromDate:created dateStyle:NSDateFormatterMediumStyle timeStyle:NSDateFormatterShortStyle];
}

static NSString *origin(NSDictionary *item, NSUInteger index) {
    NSArray *types = item[@"sourceTypes"];
    return types.count>index && [types[index] isEqual:@"必应检索摘要"] ? @"必应检索摘要" : @"正文摘录";
}

NSString *html(NSDictionary *item) {
    BOOL split = [item[@"kind"] isEqual:@"split"];
    NSArray *urls = item[@"urls"];
    NSString *title = escape(item[@"title"]);
    NSMutableString *out = [NSMutableString stringWithFormat:
        @"<!doctype html><html lang='zh-CN'><meta charset='utf-8'>"
        @"<meta name='viewport' content='width=device-width,initial-scale=1'>"
        @"<meta http-equiv='Content-Security-Policy' content=\"default-src 'none'; style-src 'unsafe-inline'; frame-src %@\">"
        @"<meta name='referrer' content='no-referrer'><title>%@</title>"
        @"<style>body{margin:0 auto;padding:24px;color:#17263c;background:#f4f7fc;font:16px/1.7 -apple-system,sans-serif;"
        @"overflow-wrap:anywhere}main{max-width:900px;margin:auto}h1{line-height:1.2}p{white-space:pre-wrap}"
        @"section{padding:20px;margin:12px 0;background:white;border-radius:12px}h2{font-size:20px;margin:0}"
        @"a{color:#145db0}table{width:100%%;border-collapse:collapse}td,th{padding:6px;border:1px solid #dfe5ed}"
        @"th{text-align:left;background:#eef4fc}.grid{display:flex;gap:12px}.grid section{flex:1;min-width:260px;padding:8px}"
        @"iframe{display:block;width:100%%;height:77vh;border:0;margin-top:8px}</style><body>%@<h1>%@</h1>"
        @"<small>EEVEE · %@ · %@</small>",split ? @"https:" : @"'none'",title,split ? @"" : @"<main>",title,
        escape(stamp(item)), split ? @"原站联网加载，嵌入失败时可点击原站链接" : @"AI 整理自公开资料，请对照来源核实"];
    if (split) [out appendString:@"<div class='grid'>"];
    NSMutableSet *used = [NSMutableSet set];
    for (NSDictionary *part in item[@"sections"]) {
        NSNumber *n = part[@"source"];
        [used addObject:n];
        [out appendFormat:@"<section><h2>%@ <a rel='noopener noreferrer' target='_blank' href=\"%@\">[%@]</a></h2><p>%@</p>",
            escape(part[@"title"]),escape(urls[n.unsignedIntegerValue-1]),n,escape(part[@"text"])];
        if ([part[@"rows"] count]) {
            [out appendString:@"<table>"];
            NSString *tag = @"th";
            for (NSArray *row in part[@"rows"]) {
                [out appendString:@"<tr>"];
                for (NSString *cell in row) [out appendFormat:@"<%@>%@</%@>",tag,escape(cell),tag];
                [out appendString:@"</tr>"];
                tag = @"td";
            }
            [out appendString:@"</table>"];
        }
        [out appendString:@"</section>"];
    }
    if (!split) [out appendString:@"<h2>来源</h2>"];
    NSUInteger i = 0;
    for (NSString *url in urls) {
        NSString *safe = escape(url);
        ++i;
        [out appendFormat:@"<section>[%lu] %@ %@ <a rel='noopener noreferrer' target='_blank' href=\"%@\">%@ ↗</a>",
            (unsigned long)i,split ? @"" : origin(item,i-1),split || [used containsObject:@(i)] ? @"" : @"未引用",safe,safe];
        if (split) [out appendFormat:@"<iframe sandbox='allow-scripts allow-forms' referrerpolicy='no-referrer' src=\"%@\"></iframe>",safe];
        [out appendString:@"</section>"];
    }
    [out appendString:split ? @"</div></body></html>" : @"</main></body></html>"];
    return out;
}

// Text-based A4 export. Core Text wraps long URLs and CJK text. Hyperlinks
// are PDF annotations on each wrapped line, never inferred from article text.
namespace {
struct Document {
    CGContextRef ctx;
    CGFloat top = 0;
    NSInteger page = 0;
    static constexpr CGFloat margin = 44, width = 507;

    NSArray<NSAttributedString *> *lines(NSString *text, CGFloat size, CGFloat span, BOOL link) {
        NSFont *font = [NSFont systemFontOfSize:size weight:size>=14 ? NSFontWeightSemibold : NSFontWeightRegular];
        NSColor *color = link ? [NSColor colorWithSRGBRed:0.08 green:0.34 blue:0.69 alpha:1] :
                                 [NSColor colorWithSRGBRed:0.1 green:0.16 blue:0.24 alpha:1];
        NSAttributedString *s = [[NSAttributedString alloc] initWithString:text
            attributes:@{NSFontAttributeName:font, (__bridge NSString *)kCTForegroundColorAttributeName:(__bridge id)color.CGColor}];
        CTTypesetterRef setter = CTTypesetterCreateWithAttributedString((__bridge CFAttributedStringRef)s);
        NSMutableArray *result = [NSMutableArray array];
        for (CFIndex i=0; i<(CFIndex)s.length;) {
            CFIndex count = CTTypesetterSuggestLineBreak(setter,i,span);
            if (!count) count = [text rangeOfComposedCharacterSequenceAtIndex:i].length;
            [result addObject:[s attributedSubstringFromRange:NSMakeRange(i,count)]];
            i += count;
        }
        CFRelease(setter);
        return result;
    }
    void draw(NSAttributedString *s, CGFloat x, CGFloat y) {
        CTLineRef line = CTLineCreateWithAttributedString((__bridge CFAttributedStringRef)s);
        CGContextSetTextPosition(ctx,x,y);
        CTLineDraw(line,ctx);
        CFRelease(line);
    }
    void reserve(CGFloat height) {
        if (top-height>=margin) return;
        if (page) CGPDFContextEndPage(ctx);
        CGPDFContextBeginPage(ctx,nullptr);
        CGContextSetTextMatrix(ctx,CGAffineTransformIdentity);
        top = 798;
        NSString *label = [NSString stringWithFormat:@"EEVEE     /     %ld",(long)++page];
        draw(lines(label,9,width,NO).firstObject,margin,25);
    }
    void text(NSString *s, CGFloat size, BOOL link = NO) {
        for (NSAttributedString *line in lines(s,size,width,link)) {
            reserve(size+7);
            top -= size+7;
            draw(line,margin,top+5);
            if (link) CGPDFContextSetURLForRect(ctx,(__bridge CFURLRef)[NSURL URLWithString:s],
                                                 CGRectMake(margin,top,width,size+7));
        }
        top -= 6;
    }
    void table(NSArray *rows) {
        BOOL first = YES;
        for (NSArray *row in rows) {
            CGFloat span = width/row.count, h = 0;
            NSMutableArray *cells = [NSMutableArray array];
            for (NSString *cell in row) {
                NSString *single = [[cell componentsSeparatedByCharactersInSet:NSCharacterSet.newlineCharacterSet] componentsJoinedByString:@" "];
                NSArray *wrapped = lines(single,10,span-12,NO);
                [cells addObject:wrapped];
                h = MAX(h,wrapped.count*15+10);
            }
            reserve(h);
            CGFloat x = margin;
            for (NSArray *cell in cells) {
                CGRect box = CGRectMake(x,top-h,span,h);
                if (first) {
                    CGContextSetRGBFillColor(ctx,0.93,0.96,1,1);
                    CGContextFillRect(ctx,box);
                }
                CGContextSetRGBStrokeColor(ctx,0.79,0.84,0.9,1);
                CGContextStrokeRectWithWidth(ctx,box,0.6);
                CGFloat y = top-16;
                for (NSAttributedString *line in cell) { draw(line,x+6,y); y -= 15; }
                x += span;
            }
            first = NO;
            top -= h;
        }
        top -= 12;
    }
};
}

NSData *pdf(NSDictionary *item, NSArray<NSString *> *excerpts) {
    NSArray *urls = item[@"urls"];
    if (excerpts) {
        BOOL usable = NO;
        for (NSString *text in excerpts) if (text.length) usable = YES;
        if (!usable || excerpts.count!=urls.count) return nil;
    }
    NSMutableData *data = [NSMutableData data];
    CGRect bounds = CGRectMake(0,0,595,842);
    CGDataConsumerRef target = CGDataConsumerCreateWithCFData((__bridge CFMutableDataRef)data);
    if (!target) return nil;
    CGContextRef ctx = CGPDFContextCreate(target,&bounds,nullptr);
    CGDataConsumerRelease(target);
    if (!ctx) return nil;
    Document doc{ctx};
    doc.text(item[@"title"],22);
    doc.text(excerpts ? @"公开正文摘录 · 每站最多约 6000 字" :
        item[@"sections"] ? [@"AI 整理 · 请对照来源核实 · " stringByAppendingString:stamp(item)] : @"原站网址清单",10);
    for (NSDictionary *part in item[@"sections"]) {
        doc.text([NSString stringWithFormat:@"%@   [%@]",part[@"title"],part[@"source"]],15);
        doc.text(part[@"text"],11);
        doc.table(part[@"rows"]);
    }
    if (item[@"sections"]) doc.text(@"来源",15);
    NSUInteger i = 0;
    for (NSString *url in urls) {
        doc.reserve(65);
        doc.text([NSString stringWithFormat:@"[%lu]  %@  %@",(unsigned long)i+1,[NSURL URLWithString:url].host,
                  item[@"sections"] ? origin(item,i) : @""],14);
        doc.text(url,10,YES);
        if (excerpts) doc.text(excerpts[i].length ? clip(excerpts[i],6000) : @"未取得公开正文，请点击原网址查看。",11);
        ++i;
    }
    if (doc.page) CGPDFContextEndPage(ctx);
    CGPDFContextClose(ctx);
    CGContextRelease(ctx);
    return data.length ? data : nil;
}

BOOL testDocument(void) {
    NSArray *urls = @[@"https://example.org/one",@"https://example.org/two"];
    NSDictionary *group = entry(@"split",@"样例 <标题>",urls);
    if (!group || entry(@"split",@"标题",@[urls[0]]) || entry(@"split",@"标题",@[urls[0],urls[0]]) ||
        entry(@"split",@"标题",@[@"a.org",@"b.org",@"c.org",@"d.org",@"e.org",@"f.org"]) ||
        !entry(@"split",@"标题",@[@"a.org",@"b.org",@"c.org",@"d.org",@"e.org"]) ||
        address(@"https://example.org/?session=example") || address(@"http://localhost") ||
        ![address(@"EXAMPLE.org") isEqual:@"https://example.org/"] ||
        ![html(group) containsString:@"<iframe"] || ![html(group) containsString:@"&lt;标题&gt;"]) return NO;
    NSString *json = @"{\"title\":\"报告\",\"sections\":[{\"title\":\"甲\",\"text\":\"<script>示例</script>\","
        @"\"source\":2,\"rows\":[[\"名称\",\"颜色\"],[\"苹果\",\"红色\"]]},"
        @"{\"title\":\"乙\",\"text\":\"ignored\",\"source\":8}]}";
    NSDictionary *page = article(json,urls);
    if (!page || [page[@"sections"] count]!=1 || article(json,@[urls[0]]) ||
        article([json stringByReplacingOccurrencesOfString:@":2," withString:@":true,"],urls) ||
        ![html(page) containsString:urls[1]] || [html(page) containsString:@"<script>"] ||
        ![html(page) containsString:@"<table>"] || !pdf(page,nil).length ||
        !pdf(group,nil).length || pdf(group,@[@"",@""])) return NO;
    NSString *large = [@"网页内容" stringByPaddingToLength:7100 withString:@"网页内容" startingAtIndex:0];
    NSData *data = pdf(group,@[large,@""]);
    if (!data) return NO;
    CGDataProviderRef provider = CGDataProviderCreateWithCFData((__bridge CFDataRef)data);
    CGPDFDocumentRef document = CGPDFDocumentCreateWithProvider(provider);
    CGDataProviderRelease(provider);
    if (!document) return NO;
    BOOL ok = CGPDFDocumentGetNumberOfPages(document)>1;
    CGPDFDocumentRelease(document);
    return ok && [clip(@"A🙂B",2) isEqual:@"A"];
}
}
