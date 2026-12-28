#pragma once
#import <Foundation/Foundation.h>

// nil means ordinary text. Empty arguments still belong to the command and
// must not fall through to a screenshot or the ordinary model transport.
NSString *EEProjectTerms(NSString *prompt);
NSString *EETerminalTerms(NSString *prompt);
NSString *EEEffectTerms(NSString *prompt);
NSString *EEWithMemory(NSString *prompt, NSString *memory);
