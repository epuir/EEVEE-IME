// Only check data and syntax. Never execute a scene in the input method.
namespace scene {
NSString *trim(NSString *s) { return [s stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceCharacterSet]; }
BOOL matches(NSString *s,NSString *expr) {
    return s.length && [s rangeOfString:expr options:NSRegularExpressionSearch].location!=NSNotFound;
}
NSArray<NSString *> *tokens(NSString *s) {
    NSMutableArray *fields=[NSMutableArray array];
    for (NSString *f in [s componentsSeparatedByString:@"|"]) [fields addObject:trim(f)];
    return fields;
}
NSNumber *hex(NSString *s) {
    if (!matches(s,@"^#[0-9a-fA-F]{6}$")) return nil;
    return @(strtoul([s substringFromIndex:1].UTF8String,nullptr,16));
}
BOOL label(NSString *s,NSMutableSet *seen) {
    if (!s.length || s.length>24 || [seen containsObject:s.lowercaseString] || matches(s,@"[#<>]")) return NO;
    [seen addObject:s.lowercaseString];
    return YES;
}
NSDictionary *control(NSString *row,NSMutableSet *names) {
    NSArray<NSString *> *f=tokens(row);
    if (f.count<3 || !label(f[1],names)) return nil;
    NSString *kind=f[0].lowercaseString;
    double lo=0,hi=1,step=1,value=0;
    NSArray *options=@[];
    if ([kind isEqual:@"range"] && f.count==6) {
        for (int i=2;i<6;++i) {
            if (f[i].length>24 || !matches(f[i],@"^[-+]?(?:[0-9]+(?:\\.[0-9]{0,6})?|\\.[0-9]{1,6})$") ||
                fabs(f[i].doubleValue)>1e9) return nil;
        }
        lo=f[2].doubleValue; hi=f[3].doubleValue; step=f[4].doubleValue; value=f[5].doubleValue;
        // Match ScriptPanel's decimal ticks on Windows.
        auto scaled=[](NSString *s) {
            return [[NSDecimalNumber decimalNumberWithString:s] decimalNumberByMultiplyingByPowerOf10:6].longLongValue;
        };
        auto a=scaled(f[2]), b=scaled(f[3]), d=scaled(f[4]), v=scaled(f[5]);
        if (b<=a || d<=0 || d>b-a || (b-a-1)/d>=1000000 || v<a || v>b || (v!=b && (v-a)%d)) return nil;
    } else if ([kind isEqual:@"color"] && f.count==3 && hex(f[2])) {
        hi=0xffffff; value=hex(f[2]).doubleValue;
    } else if ([kind isEqual:@"toggle"] && f.count==3 && matches(f[2],@"^[01]$")) {
        value=f[2].intValue;
    } else if ([kind isEqual:@"choice"] && f.count>=5 && f.count<=15 && matches(f[2],@"^[0-9]{1,2}$")) {
        options=[f subarrayWithRange:NSMakeRange(3,f.count-3)];
        NSMutableSet *used=[NSMutableSet set];
        for (NSString *option in options) if (!label(option,used)) return nil;
        hi=options.count-1; value=f[2].intValue;
        if (value>hi) return nil;
    } else return nil;
    return @{@"Kind":kind,@"Label":f[1],@"Min":@(lo),@"Max":@(hi),@"Step":@(step),@"Default":@(value),@"Options":options};
}
struct Input { int low,high; NSString *__unsafe_unretained type=nil; bool integer=false; };
NSNumber *operand(NSString *token,Input input,NSArray *controls,NSMutableIndexSet *used) {
    if (matches(token,@"^@[1-9][0-9]?$")) {
        NSUInteger idx=[token substringFromIndex:1].integerValue-1;
        if (idx>=controls.count) return nil;
        NSDictionary *c=controls[idx];
        NSString *type=c[@"Kind"];
        if (input.type ? ![input.type isEqual:type] : ![@[@"range",@"choice"] containsObject:type]) return nil;
        double lo=[c[@"Min"] doubleValue], hi=[c[@"Max"] doubleValue], step=[c[@"Step"] doubleValue];
        if (lo<input.low || hi>input.high || (input.integer && (lo!=floor(lo) || hi!=floor(hi) || step!=floor(step)))) return nil;
        [used addIndex:idx];
        return @(-1-(int)idx);
    }
    if ([input.type isEqual:@"color"]) return hex(token);
    if (token.length>16 || !matches(token,@"^(?:[0-9]+(?:\\.[0-9]*)?|\\.[0-9]+)$")) return nil;
    double value=token.doubleValue;
    if (value<input.low || value>input.high || (input.integer && value!=floor(value))) return nil;
    return @(value);
}
NSDictionary *legacy(NSString *row,NSArray *controls,NSMutableIndexSet *used,double minimum) {
    NSArray<NSString *> *f=tokens(row);
    NSString *op=f.firstObject,*text=@"";
    NSUInteger i=1;
    const Input rgb{0,0xffffff,@"color"}, pct{0,100};
    std::vector<Input> spec;
    if ([op isEqual:@"tint"]) spec={rgb,{0,90}};
    else if ([@[@"snow",@"rain",@"stars",@"bubbles"] containsObject:op])
        spec={rgb,{1,500,nil,true},{0,300},{1,60},pct};
    else if ([@[@"text",@"clock",@"countdown"] containsObject:op]) {
        if ([op isEqual:@"text"]) {
            if (f.count<2 || !f[1].length || f[1].length>120) return nil;
            text=f[i++];
        }
        if ([op isEqual:@"countdown"] && minimum<1) return nil;
        spec={rgb,{10,240},pct,pct,pct};
    } else if ([op isEqual:@"buddy"]) spec={{0,8,nil,true},{20,400},pct,pct,{0,300},pct};
    else if ([@[@"circle",@"rect"] containsObject:op]) spec={rgb,{1,1200},{1,1200},pct,pct,pct};
    else return nil;
    if (f.count<i+spec.size() || f.count>i+spec.size()+1) return nil;
    NSMutableArray *args=[NSMutableArray array];
    for (auto input:spec) {
        NSNumber *n=operand(f[i++],input,controls,used);
        if (!n) return nil;
        [args addObject:n];
    }
    NSNumber *enabled=i<f.count?operand(f[i],{0,1,@"toggle",true},controls,used):@1;
    return enabled?@{@"Op":op,@"Args":args,@"Enabled":enabled,@"Text":text}:nil;
}
BOOL syntax(JSGlobalContextRef context,NSString *source) {
    JSStringRef text=JSStringCreateWithCFString((__bridge CFStringRef)source);
    bool valid=JSCheckScriptSyntax(context,text,nullptr,1,nullptr);
    JSStringRelease(text);
    return valid;
}
NSString *checkJS(NSString *js) {
    if (matches(js,@"\\b(eval|Function|Atomics|import|await|async|require|fetch|XMLHttpRequest)\\b"))
        return @"绘图不支持模块、异步操作、网络或动态执行代码。";
    if (!matches(js,@"\\bfunction\\s+draw\\s*\\(")) return @"需声明 function draw(g,t,dt,w,h,p,s,mouse)。";
    NSString *script=[@"\"use strict\";" stringByAppendingString:js];
    JSGlobalContextRef ctx=JSGlobalContextCreate(nullptr);
    BOOL ok=syntax(ctx,script);
    // A top-level function conflicts with a second lexical binding, unlike
    // text in a string, comment or nested callback. No evaluation needed.
    BOOL bound=ok && !syntax(ctx,[script stringByAppendingString:@"\n;let draw;"]);
    JSGlobalContextRelease(ctx);
    return !ok?@"JavaScript 语法错误，请检查括号和字符串。":!bound?@"请在顶层声明 draw 函数。":@"";
}

NSString *parse(NSString *code,NSMutableDictionary *result) {
    if (!code.length || code.length>24000 || ![code canBeConvertedToEncoding:NSUTF8StringEncoding] ||
        matches(code,@"[\\p{Cc}\\p{Cf}\\p{Zl}\\p{Zp}]|\\x60{3}") ||
        [code.uppercaseString containsString:@"[[EEVEE_"]) return @"请提供不含控制字符的单行场景，最多 24000 字符。";
    code=trim(code);
    NSString *prefix=@"<#EeveePanel:";
    NSRange end=[code rangeOfString:@"#>"];
    if (!EESceneLooksLike(code) || end.location==NSNotFound || end.location<=prefix.length ||
        end.location-prefix.length>6144 || [[code substringFromIndex:prefix.length].lowercaseString containsString:prefix.lowercaseString])
        return @"请用 <#EeveePanel:控件#> 声明调节项。";
    NSArray *rows=[[code substringWithRange:NSMakeRange(prefix.length,end.location-prefix.length)] componentsSeparatedByString:@";"];
    if (rows.count>16) return @"最多支持 16 个调节项。";
    NSMutableSet *names=[NSMutableSet set];
    NSMutableArray *controls=[NSMutableArray array];
    for (NSString *row in rows) {
        NSDictionary *item=control(row,names);
        if (!item) return [NSString stringWithFormat:@"第 %lu 个控件名称、范围、步长或默认值无效。",(unsigned long)controls.count+1];
        [controls addObject:item];
    }
    NSString *body=trim([code substringFromIndex:NSMaxRange(end)]);
    NSRange separator=[body rangeOfString:@";"];
    if (separator.location==NSNotFound) return @"缺少场景和时长。";
    NSString *kind=trim([body substringToIndex:separator.location]);
    BOOL freeMode=[kind isEqual:@"EeveeJS/1"];
    if (!freeMode && (![kind isEqual:@"EeveeScene/1"] || code.length>8192)) return @"场景格式不支持或图层脚本超过 8192 字符。";
    body=[body substringFromIndex:NSMaxRange(separator)];
    separator=[body rangeOfString:@";"];
    if (separator.location==NSNotFound) return @"请在时长后提供图层或绘图函数。";
    NSArray<NSString *> *timing=tokens([body substringToIndex:separator.location]);
    NSMutableIndexSet *used=[NSMutableIndexSet indexSet];
    NSNumber *seconds=timing.count==2 && [timing[0] isEqual:@"duration"] ?
        operand(timing[1],{0,86400,freeMode?@"range":nil},controls,used):nil;
    if (!seconds) return @"duration 必须是 0 至 86400 秒，或引用有效的时长控件。";
    body=trim([body substringFromIndex:NSMaxRange(separator)]);
    NSMutableArray *layers=[NSMutableArray array];
    if (freeMode) {
        NSString *problem=checkJS(body);
        if (problem.length) return problem;
        result[@"JavaScript"]=body;
    } else {
        double minimum=seconds.doubleValue;
        if (minimum<0) minimum=[controls[-1-seconds.intValue][@"Min"] doubleValue];
        for (NSString *row in [body componentsSeparatedByString:@";"]) {
            NSDictionary *data=legacy(row,controls,used,minimum);
            if (!data || layers.count>=8) return @"请检查图层类型、数量（1 至 8）、引用位置和参数范围。";
            [layers addObject:data];
        }
        if (used.count!=controls.count) return @"每个调节项都应绑定到图层或时长。";
    }
    result[@"Version"]=freeMode?@2:@1;
    result[@"Controls"]=controls;
    result[@"Values"]=[controls valueForKey:@"Default"];
    result[@"Defaults"]=result[@"Values"];
    result[@"Duration"]=seconds;
    result[@"Layers"]=layers;
    return @"";
}
}
