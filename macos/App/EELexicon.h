#pragma once
#import <AppKit/AppKit.h>

NS_ASSUME_NONNULL_BEGIN
NSView *EELexiconPage(NSRect frame);

// Main thread, ordinary local pinyin only. Pass the engine's unmodified
// candidates before combining with any suggestions from another source.
NSArray<NSString *> *EEPreferredWords(NSString *spelling, NSArray<NSString *> *standard);
// Rerank a single local page without touching the lookup cache or learning
// state. Call only after filtering the current field's prefix.
NSArray<NSString *> *EERankPrefix(NSString *spelling,NSString *prefix,NSString *topic,NSArray<NSString *> *page);
BOOL EERememberWord(NSString *spelling, NSString *word);
void EERememberJoined(NSString *spelling, NSString *word);
BOOL EELearnedWord(NSString *spelling, NSString *word);
void EEForgetWord(NSString *spelling, NSString *word);
void EEClearLearning(void);

#ifdef EE_LEXICON_TESTS
void EELexiconUseTestDefaults(NSUserDefaults *defaults);
#endif
NS_ASSUME_NONNULL_END
