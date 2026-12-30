#pragma once
#import <Foundation/Foundation.h>

// All mutation, signalling and child reaping happens on the main thread.
extern NSString *const EETerminalChanged;
NSString *EETerminalProblem(NSString *command, NSString *directory);
NSString *EETerminalName(NSString *text);
// No declarations returns an empty list. Invalid declarations fail closed.
NSArray<NSDictionary *> *EETerminalControls(NSString *script);
extern NSString *const EETerminalControlGuide;

@interface EETerminalJob : NSObject
@property(nonatomic, readonly) NSDictionary *entry;
@property(nonatomic, readonly) NSString *status;
@property(nonatomic, readonly) NSString *output;
@property(nonatomic, readonly) NSString *errorOutput;
@property(nonatomic, readonly) NSArray<NSDictionary *> *controls;
- (NSString *)valueForControl:(NSDictionary *)item;
- (BOOL)changeControl:(NSDictionary *)item value:(NSString *)value;
- (BOOL)resetControls;
@property(nonatomic, readonly) BOOL active, paused, stopping, succeeded;
- (BOOL)togglePause;
- (BOOL)stop;
@end

@interface EETerminalDesk : NSObject
@property(nonatomic, readonly) NSArray<EETerminalJob *> *jobs;
@property(nonatomic, readonly) NSArray<NSDictionary *> *recent, *favorites;
@property(nonatomic, readonly) NSString *problem;
@property(nonatomic, readonly) NSUInteger running;
+ (instancetype)shared;
+ (void)shutdownShared;
- (EETerminalJob *)jobForEntry:(NSDictionary *)entry;
- (NSDictionary *)favoriteForEntry:(NSDictionary *)entry;
- (BOOL)record:(NSString *)command directory:(NSString *)directory name:(NSString *)name confirmedRun:(BOOL)run;
- (BOOL)record:(NSString *)command directory:(NSString *)directory name:(NSString *)name confirmedRun:(BOOL)run
       launched:(EETerminalJob **)launched;
// Only the manual run confirmation may opt in. Login jobs never use this path.
- (BOOL)record:(NSString *)command directory:(NSString *)directory name:(NSString *)name confirmedRun:(BOOL)run
     independent:(BOOL)independent launched:(EETerminalJob **)launched;
- (BOOL)favorite:(NSDictionary *)entry name:(NSString *)name; // Empty name removes a favorite.
- (BOOL)setLogin:(BOOL)enabled forFavorite:(NSDictionary *)entry;
- (BOOL)loginForEffect:(NSDictionary *)preset;
- (BOOL)setLogin:(BOOL)enabled forEffect:(NSDictionary *)preset;
- (NSUInteger)startLoginFavorites:(NSString *)session;
- (BOOL)removeRecent:(NSDictionary *)entry; // nil clears recent history.
- (void)clearFinished;
- (void)shutdown;
@end
