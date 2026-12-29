#pragma once
#import "EEModel.h"
#import "EEWork.h"

// Call sites decide whether they hold an independent message or a composite
// payload. No inference from the generated prompt should grant cross-service access.
namespace EERouting {
inline BOOL shareable(NSString *s) {
    if (!s.length || s.length>12000) return NO;
    NSString *normalized=s.precomposedStringWithCompatibilityMapping;
    normalized=[normalized stringByReplacingOccurrencesOfString:@"[\\p{Cf}\\p{Cc}]" withString:@""
        options:NSRegularExpressionSearch range:NSMakeRange(0,normalized.length)];
    return [normalized rangeOfString:
        @"密码|验证码|动态码|口令|私钥|密钥|令牌|助记词|身份证|银行卡|password|passwd|authorization|cookie|"
         "secret|token|bearer|credential|(?:api|private)[ _-]?key|(?:sk-|ghp_|akia)[a-z0-9_-]{8,}|[a-z0-9_+/=-]{32,}|"
         "\\b(?:otp|pwd|pin|cvv|mfa)\\b|\\d{9,}|[●•]{2,}|/Users/|[a-z]:\\\\|[\\w.+-]+@\\S+"
         "|(?:https?://[^\\s/]+@)|(?:https?://\\S+[?&](?:key|auth|sig|session|code)=)|-----BEGIN(?:\\s+[A-Z0-9]+)*\\s+PRIVATE\\s+KEY"
        options:NSRegularExpressionSearch|NSCaseInsensitiveSearch].location==NSNotFound;
}

inline NSString *purpose(NSString *prompt, BOOL privateContext, BOOL picture, BOOL optional) {
    BOOL reviewable=!privateContext && shareable(prompt);
    if (!picture) return reviewable ? @"ordinary" : nil;
    if (optional) return reviewable ? @"screenshot" : @"screenshotOnly";
    return reviewable ? @"attachment" : @"attachmentOnly";
}

inline void prepare(EEModel *model, NSString *question, BOOL privateContext, BOOL picture, BOOL optional) {
    NSString *target=purpose(question,privateContext,picture,optional);
    model.requestPurpose=target;
    model.reviewQuestion=target && ![target hasSuffix:@"Only"] ? question : nil;
}

// The leading entry is an explicit request for the model default. The
// surrounding controls also have their own "follow saved setting" option.
inline NSArray<NSString *> *levels(BOOL chat=NO) {
    NSArray<NSString *> *names=EEModel.currentEfforts;
    if (names) return names.count ? [@[@"模型默认"] arrayByAddingObjectsFromArray:names] : @[];
    if (!EEModel.usesAPI) return @[@"自动",@"低思考",@"中思考",@"高思考",@"Ultra"];
    return EEModel.deepSeekWriting && (chat || [EEModel.apiModel isEqual:@"deepseek-v4-pro"]) ?
        @[@"不思考",@"轻量",@"深度",@"Max"] : @[];
}

inline NSString *destination(BOOL image, BOOL mayReview) {
    NSString *primary=EEProviderLabel();
    NSString *reader=image ? [EEModel roleLabel:@"vision"] : nil;
    NSString *label=primary;
    if (reader.length)
        label=[NSString stringWithFormat:@"%@ 识图，%@ 根据笔记回答",reader,primary];
    else if (image && EEModel.deepSeekWriting)
        label=@"DeepSeek Flash 识图，Pro 根据笔记回答";
    if (mayReview && (!image || [EEModel.roleSettings[@"review"][@"includeImageDraft"] boolValue])) {
        NSString *review=[EEModel roleLabel:@"review"];
        if (review.length) label=[label stringByAppendingFormat:@"，%@ 复核文字草稿",review];
    }
    return label;
}

// The crop sheet offers a separate text-only action. In particular it may
// enable ordinary review when sharing an image-derived draft is disallowed.
inline NSString *cropRecipients(BOOL mayReview) {
    NSString *pictured=destination(YES,mayReview), *text=destination(NO,mayReview);
    return [pictured isEqual:text] ? pictured :
        [pictured stringByAppendingFormat:@"  ·  仅发文字时由 %@ 处理",text];
}
}
