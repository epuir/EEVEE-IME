// Private to EEChat.mm. This is deliberately separate from the strict access
// gates on tasks, cross-app context, screenshots and additional model roles.
namespace EEChatPrivacy {
NSString *const hidden=@"[已脱敏]";

NSArray<NSRegularExpression *> *rules() {
    static NSArray *list=[]() -> NSArray * {
        NSString *intro=@"['\"’”\x60】\\]*_]{0,4}\\s{0,12}(?:[:：=](?![=>])|"
            @"(?:是|为|设为|设置为|改为|改成)(?!什么|啥|否|用来|用于|为了|怎么|如何|一种|指的?)|"
            @"is\\b(?!\\s+(?:used|stored|required|not|needed|a|an|confidential|sensitive|private)\\b))[\\s:：]{0,32}";
        NSString *english=@"(?:password|passwd|passphrase|pwd|token|secret|authorization|credential|"
            @"(?:api|access|private|secret)[ _-]?key|(?<![a-z])(?:otp|cvv|pin|mfa))(?![a-z])";
        NSString *code=@"验证码|校验码|动态码|登录码|支付码|授权码";
        NSString *grouped=@"(?:1[3-9]\\d[ -]\\d{4}[ -]\\d{4}|\\d{4}(?:[ -]\\d{4}){3}(?:[ -]\\d{3})?)(?!\\d)";
        NSString *bare=@"[^\\s,，。；;、：？！\"'‘’“”\x60<>\\]\\[{}()（）]+";
        NSArray *patterns=@[
            @"(-----BEGIN [A-Z0-9 ]{0,48}PRIVATE KEY-----[\\s\\S]*?(?:-----END [A-Z0-9 ]{0,48}PRIVATE KEY-----|\\z))",
            [NSString stringWithFormat:@"(?:助记词|(?:seed|mnemonic|recovery) phrase)(?:%@|\\s+(?=[a-z]))([^\\r\\n,，。;；]+)",intro],
            @"(?:set-cookie|cookie)['\"]?\\s{0,12}[:=：]\\s{0,12}([^\\r\\n]+)",
            [NSString stringWithFormat:
                @"(?:(?:密码|密钥|秘钥|口令|令牌|身份证(?:号码?)?|银行卡(?:号码?)?|私钥|%@)(?:%@|[*】\\s]{0,8}(?=[0-9a-z【]))|"
                 "%@(?:%@|[*\\s]{0,8}(?=[a-z0-9])(?=[a-z]{0,15}[\\d+/_=-]|[a-z]{16}))|--?%@\\s+|"
                 "[?&](?:key|auth|sig|session|code)=)"
                 "(?!\\[已脱敏\\])(\"(?:[^\"\\\\\\r\\n]|\\\\.)*\"|'(?:[^'\\\\\\r\\n]|\\\\.)*'|“[^”\\r\\n]*”|‘[^’\\r\\n]*’|"
                 "【[^】\\r\\n]*】|\x60[^\x60\\r\\n]*\x60|(?:bearer|basic)\\s+%@|%@|\\d{3}[ -]\\d{3}(?!\\d)|%@)",
                    code,intro,english,intro,english,bare,grouped,bare],
            @"((?:sk-|akia)[a-z0-9_-]{8,}|(?:gh[pousr]_|github_pat_)[a-z0-9_]{16,}|eyJ[\\w-]{8,}\\.[\\w-]{8,}\\.[\\w-]{8,})",
            @"(?:Bearer\\s+(?!token(?![a-z0-9+/_=.~-])|authentication\\b)|Basic\\s+(?!authentication\\b)(?=[a-z0-9+/=]{12}))([a-z0-9+/_=.~-]+)",
            @"://([^\\s/:@]{1,128}:[^\\s/@]{1,256})@",
            [NSString stringWithFormat:@"((?<!\\d)(?:\\d{17}x|\\d{11,19}|%@|\\d{4,8}(?=\\s*(?:是|为)(?:您|你)?的?(?:%@)))(?!\\d))",grouped,code],
            @"(?<![a-z0-9.+_%-])([a-z0-9.+_%-]+@[a-z0-9.-]+\\.[a-z0-9-]+)",
            @"(?<![\\w.+%-])([\\w.+%-]+@[\\w.-]+\\.\\w+)"
        ];
        NSMutableArray *compiled=[NSMutableArray array];
        for (NSString *pattern in patterns) {
            NSRegularExpression *rule=[NSRegularExpression regularExpressionWithPattern:pattern
                options:NSRegularExpressionCaseInsensitive error:nullptr];
            if (rule.numberOfCaptureGroups!=1) return nil;
            [compiled addObject:rule];
        }
        return compiled.copy;
    }();
    return list;
}

// Accept ordinary discussions of security terms in this window only. Keep
// paths, control tokens, obfuscation and unrecognized long secrets excluded.
BOOL localHistory(NSString *masked) {
    if (!masked.length || masked.length>12000) return NO;
    if (EEAllowsSharing(masked,12000)) return YES;
    NSString *plain=[masked stringByReplacingOccurrencesOfString:
        @"密码|口令|验证码|动态码|密钥|令牌|私钥|助记词|身份证|银行卡|password|passwd|bearer|secret|token|"
         "(?:api|private)[ _-]?key|cookie|authorization|credential|\\b(?:otp|pwd|pin|cvv|mfa)\\b"
        withString:@"术语" options:NSRegularExpressionSearch|NSCaseInsensitiveSearch range:NSMakeRange(0,masked.length)];
    return EEAllowsSharing(plain,12000);
}

NSString *excerpt(NSString *text) {
    if (text.length<=1850) return text;
    NSUInteger split=1849;
    if (CFStringIsSurrogateHighCharacter([text characterAtIndex:split-1])) --split;
    return [[text substringToIndex:split] stringByAppendingString:@"…"];
}
}

// One instance lives only for the duration of the request. Never persist the
// matched tokens or carry them across requests, users, providers or windows.
@interface EEChatRedactor : NSObject
@property(readonly) BOOL changed;
- (NSArray<NSString *> *)mask:(NSArray<NSString *> *)texts;
@end
@implementation EEChatRedactor {
    NSMutableSet<NSString *> *_tokens;
    NSUInteger _length;
    BOOL _overflow;
}
- (void)remember:(NSString *)value {
    if (value.length<4 || [value isEqual:EEChatPrivacy::hidden] || [_tokens containsObject:value]) return;
    if (_tokens.count>=64 || value.length>65536-_length) { _overflow=YES; return; }
    [_tokens addObject:value.copy];
    _length+=value.length;
}
- (NSString *)clean:(NSString *)text {
    if (!text.length) return text;
    if (!EEChatPrivacy::rules().count) { _overflow=YES; return nil; }
    NSString *input=[text stringByReplacingOccurrencesOfString:@"[\\p{Cf}&&[^\\x{200D}]]" withString:@""
        options:NSRegularExpressionSearch range:NSMakeRange(0,text.length)];
    // Bound pathological logs and fail closed instead of leaking the suffix.
    NSTimeInterval deadline=NSProcessInfo.processInfo.systemUptime+3;
    for (NSRegularExpression *rule in EEChatPrivacy::rules()) {
        if ([rule.pattern containsString:@"@"] && ![input containsString:@"@"]) continue;
        if ([rule.pattern hasPrefix:@"(-----"] && ![input containsString:@"-----"]) continue;
        __block NSUInteger offset=0;
        __block NSMutableString *pieces=nil;
        [rule enumerateMatchesInString:input options:NSMatchingReportProgress|NSMatchingReportCompletion
            range:NSMakeRange(0,input.length) usingBlock:^(NSTextCheckingResult *result,NSMatchingFlags flags,BOOL *stop){
                if ((flags&NSMatchingInternalError) || NSProcessInfo.processInfo.systemUptime>deadline) {
                    self->_overflow=YES; *stop=YES; return;
                }
                if (!result) return;
                NSRange value=[result rangeAtIndex:1];
                if (value.location==NSNotFound || !value.length) return;
                if (!pieces) pieces=[NSMutableString string];
                [pieces appendString:[input substringWithRange:NSMakeRange(offset,value.location-offset)]];
                [pieces appendString:EEChatPrivacy::hidden];
                offset=NSMaxRange(value);
                NSString *token=[[input substringWithRange:value] stringByTrimmingCharactersInSet:
                    [NSCharacterSet characterSetWithCharactersInString:@"\"'“”‘’【】\x60*"]];
                [self remember:token];
                NSRange end=[token rangeOfString:@"&"];
                if (end.location!=NSNotFound) [self remember:[token substringToIndex:end.location]];
                [self remember:[token stringByTrimmingCharactersInSet:[NSCharacterSet characterSetWithCharactersInString:@".!?"]]];
                if (self->_overflow) *stop=YES;
            }];
        if (_overflow) return nil;
        if (pieces) {
            [pieces appendString:[input substringFromIndex:offset]];
            input=pieces.copy;
        }
    }
    return input;
}
- (NSArray<NSString *> *)mask:(NSArray<NSString *> *)texts {
    if (!_tokens) _tokens=[NSMutableSet set];
    NSMutableArray *out=[NSMutableArray array];
    for (NSString *text in texts) {
        NSString *clean=[self clean:text];
        if (!clean || _overflow) return nil;
        [out addObject:clean];
    }
    NSArray *keys=[_tokens.allObjects sortedArrayUsingComparator:^NSComparisonResult(NSString *a,NSString *b) {
        return a.length>b.length ? NSOrderedAscending : a.length<b.length ? NSOrderedDescending : NSOrderedSame;
    }];
    for (NSUInteger i=0;i<out.count;++i) {
        NSString *clean=out[i];
        for (NSString *key in keys)
            clean=[clean stringByReplacingOccurrencesOfString:key withString:EEChatPrivacy::hidden options:NSLiteralSearch
                range:NSMakeRange(0,clean.length)];
        if (![texts[i] isEqual:clean]) _changed=YES;
        out[i]=clean;
    }
    return out.copy;
}
@end

// Never serialize this object. A successful save drops the temporary entries
// rather than retrying a write of previous turns.
@interface EEChatTail : NSObject
@property(copy) NSString *source;
@property NSUInteger version,access;
@property(readonly,copy) NSArray<NSString *> *turns;
- (void)add:(NSString *)question reply:(NSString *)reply;
@end
@implementation EEChatTail
- (void)add:(NSString *)question reply:(NSString *)reply {
    NSMutableArray *next=[_turns mutableCopy] ?: [NSMutableArray array];
    [next addObject:[NSString stringWithFormat:@"用户：%@\n回答：%@",EEChatPrivacy::excerpt(question),EEChatPrivacy::excerpt(reply)]];
    if (next.count>4) [next removeObjectAtIndex:0];
    _turns=next.copy;
}
@end
