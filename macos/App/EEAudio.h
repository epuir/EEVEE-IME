#import <Foundation/Foundation.h>

// All entry points run on the main thread. Scene zero opens just the player.
// File URLs, samples and source permissions are never persisted.
void EEOpenAudio(NSInteger sceneID, NSString *name);
double EEAudioIntensity(NSInteger sceneID);
BOOL EEAudioLinked(NSInteger sceneID);
void EEPauseAudio(NSInteger sceneID, BOOL paused);
void EEUnlinkAudio(NSInteger sceneID);
void EEStopAudio(void);
// Task-center row only. Neither media identity nor its path leaves this panel.
NSDictionary *EEAudioTask(void);
BOOL EEChangeAudioTask(NSDictionary *snapshot, BOOL close);
BOOL EETestAudio(void);

FOUNDATION_EXPORT NSNotificationName const EEAudioStateChanged;
