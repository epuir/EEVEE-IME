#pragma once
#import <Foundation/Foundation.h>

// Explicit public search and time-sensitive questions. No field content,
// screenshots, attachment, conversation or task references cross this API.
NSString *EEPublicQuery(NSString *request);
void EEOpenPublicLookup(NSString *query);
BOOL EETestPublicLookup(void);
