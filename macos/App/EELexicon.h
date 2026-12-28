#pragma once
#import <AppKit/AppKit.h>

NS_ASSUME_NONNULL_BEGIN
NSView *EELexiconPage(NSRect frame);

// Main thread, ordinary local pinyin only. Pass the engine's unmodified
// candidates before combining with any suggestions from another source.
NSArray<NSString *> *EEPreferredWords(NSString *spelling, NSArray<NSString *> *standard);
void EERememberWord(NSString *spelling, NSString *word);
void EEClearLearning(void);

#ifdef EE_LEXICON_TESTS
void EELexiconUseTestDefaults(NSUserDefaults *defaults);
#endif
NS_ASSUME_NONNULL_END
