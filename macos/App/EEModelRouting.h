#pragma once
#import "EEModel.h"
#import "EEWork.h"
#import "EESharing.h"

// Call sites decide whether they hold an independent message or a composite
// payload. No inference from the generated prompt should grant cross-service access.
namespace EERouting {
inline BOOL shareable(NSString *s) { return EEAllowsSharing(s,12000); }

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
        label=[NSString stringWithFormat:@"%@ 识图%@，%@ 根据笔记回答",reader,
            [EEModel.roleSettings[@"vision"][@"includeQuestion"] isEqual:@YES] ? @"（可附本轮问题）" : @"",primary];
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
