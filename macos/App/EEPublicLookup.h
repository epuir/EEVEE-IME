#pragma once
#import <Foundation/Foundation.h>

// Explicit public search and time-sensitive questions. No field content,
// screenshots, attachment, conversation or task references cross this API.
NSString *EEPublicQuery(NSString *request);
void EEOpenPublicLookup(NSString *query);
BOOL EEChatPublicLookup(NSString *query, BOOL (^valid)(void), void (^deliver)(NSString *,NSString *));
// Only for an opted-in chat. Other subjects and /web always use manual review.
BOOL EECanAutoLookup(NSString *query);
typedef void (^EEStopLookup)(void);
EEStopLookup EEAutoLookup(NSString *query, BOOL (^valid)(void), void (^finish)(NSString *,NSString *));
BOOL EETestPublicLookup(void);
