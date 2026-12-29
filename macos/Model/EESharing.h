#pragma once
#import <Foundation/Foundation.h>

// Apply the same check to each question, draft and model-produced note before forwarding.
static inline BOOL EEAllowsSharing(NSString *s, NSUInteger limit) {
    if (!s.length || s.length>limit || ![s stringByTrimmingCharactersInSet:NSCharacterSet.whitespaceAndNewlineCharacterSet].length) return NO;
    NSString *normalized=s.precomposedStringWithCompatibilityMapping;
    normalized=[normalized stringByReplacingOccurrencesOfString:@"[\\p{Cf}\\p{Cc}]" withString:@""
        options:NSRegularExpressionSearch range:NSMakeRange(0,normalized.length)];
    if (!normalized.length) return NO;
    return [normalized rangeOfString:
        @"data:image/|-----BEGIN|\\[\\[EEVEE_|密码|验证码|动态码|口令|私钥|密钥|令牌|助记词|身份证|银行卡|password|passwd|authorization|cookie|"
         "secret|token|bearer|credential|(?:api|private)[ _-]?key|(?:sk-|ghp_|akia)[a-z0-9_-]{8,}|[a-z0-9_+/=-]{32,}|"
         "\\b(?:otp|pwd|pin|cvv|mfa)\\b|\\d{9,}|[●•]{2,}|/Users/|[a-z]:\\\\|[\\w.+-]{1,128}@\\S+"
         "|(?:https?://[^\\s/]+@)|(?:https?://\\S+[?&](?:key|auth|sig|session|code)=)|-----BEGIN(?:\\s+[A-Z0-9]+)*\\s+PRIVATE\\s+KEY"
        options:NSRegularExpressionSearch|NSCaseInsensitiveSearch].location==NSNotFound;
}
