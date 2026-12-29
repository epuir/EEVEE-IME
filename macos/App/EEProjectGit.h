#pragma once
#import <Foundation/Foundation.h>

// The caller holds an already verified descriptor to the explicitly bound
// directory for the entire call. Never discovers a repository in a parent.
BOOL EEProjectGitAvailable(int root);
NSArray<NSDictionary *> *EEProjectGit(int root, NSString *query, BOOL (^valid)(void), BOOL (^fileAllowed)(NSString *));
BOOL EETestProjectGit(void);
