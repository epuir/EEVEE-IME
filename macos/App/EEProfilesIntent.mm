#import "EEProfiles.h"

// Intent recognition is pure. No loading providers, credentials, local links
// or task metadata just because someone typed a prefix.
NSString *EECodexLinkQuery(NSString *prompt) {
    NSString *s=[prompt stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet];
    if (!s.length) return nil;
    NSRange marker=[s rangeOfString:@"\\A(?:联通摘要|问联通)[\\s:：]*" options:NSRegularExpressionSearch];
    if (marker.location==NSNotFound) return nil;
    NSString *body=[s substringFromIndex:NSMaxRange(marker)];
    if (![s hasPrefix:@"联通摘要"]) return body;
    NSString *summary=@"请仅依据摘录，分点总结已完成的事项、待办和未决问题。未提及的信息请标为未知。";
    return body.length ? [summary stringByAppendingFormat:@"重点关注：%@",body] : summary;
}

BOOL EECodexLinkRequested(NSString *prompt) { return EECodexLinkQuery(prompt)!=nil; }
