// AppKit / Foundation declarations used only by the fixed Mac scene player.
// Native SDK builds use the actual framework headers instead of these declarations.
#pragma once
#import "MacKit.h"

#if !__has_include(<AppKit/AppKit.h>)
@interface NSObject (SceneTypes)
+ (Class)class;
- (BOOL)isKindOfClass:(Class)cls;
@end
@interface NSDictionary (SceneAttributes)
+ (instancetype)dictionaryWithObjects:(const id [])objects forKeys:(const id [])keys count:(NSUInteger)count;
@end
@interface NSString (SceneText)
+ (instancetype)stringWithUTF8String:(const char *)text;
- (const char *)UTF8String;
- (NSUInteger)lengthOfBytesUsingEncoding:(NSUInteger)encoding;
- (BOOL)isEqualToString:(NSString *)other;
- (NSUInteger)length;
- (NSSize)sizeWithAttributes:(NSDictionary *)attributes;
- (void)drawAtPoint:(NSPoint)point withAttributes:(NSDictionary *)attributes;
@end
@interface NSColor (SceneColors)
+ (NSColor *)clearColor;
@end
@interface NSView (SceneBounds)
- (NSRect)bounds;
@end
@interface NSWindow (SceneWindow)
- (NSView *)contentView;
- (NSRect)frame;
@end
@interface NSEvent : NSObject
+ (NSPoint)mouseLocation;
@end
@interface NSScreen (SceneScreen)
+ (NSScreen *)mainScreen;
- (NSRect)visibleFrame;
@end
@interface NSImage (SceneImage)
- (void)drawInRect:(NSRect)rect fromRect:(NSRect)source operation:(NSUInteger)operation
          fraction:(CGFloat)alpha respectFlipped:(BOOL)flip hints:(NSDictionary *)hints;
@end
@interface NSBezierPath (SceneDrawing)
+ (instancetype)bezierPath;
+ (instancetype)bezierPathWithRect:(NSRect)rect;
- (void)addClip;
- (void)moveToPoint:(NSPoint)p;
- (void)lineToPoint:(NSPoint)p;
- (void)curveToPoint:(NSPoint)end controlPoint1:(NSPoint)cp1 controlPoint2:(NSPoint)cp2;
- (void)closePath;
- (void)appendBezierPathWithOvalInRect:(NSRect)rect;
- (void)setLineWidth:(CGFloat)width;
- (void)setLineCapStyle:(NSInteger)style;
- (void)setLineJoinStyle:(NSInteger)style;
@end
@interface NSGradient : NSObject
- (instancetype)initWithStartingColor:(NSColor *)a endingColor:(NSColor *)b;
- (void)drawFromPoint:(NSPoint)a toPoint:(NSPoint)b options:(NSUInteger)options;
- (void)drawFromCenter:(NSPoint)a radius:(CGFloat)start toCenter:(NSPoint)b radius:(CGFloat)end options:(NSUInteger)options;
@end
@interface NSGraphicsContext : NSObject
+ (void)saveGraphicsState;
+ (void)restoreGraphicsState;
@end
@interface NSScrollView : NSView
- (void)setDocumentView:(NSView *)view;
- (void)setHasVerticalScroller:(BOOL)value;
- (void)setAutohidesScrollers:(BOOL)value;
- (void)setDrawsBackground:(BOOL)value;
@end
@interface NSProcessInfo : NSObject
+ (NSProcessInfo *)processInfo;
- (double)systemUptime;
@end
@interface NSDate : NSObject
+ (instancetype)date;
@end
@interface NSLocale : NSObject
+ (instancetype)localeWithLocaleIdentifier:(NSString *)identifier;
@end
@interface NSDateFormatter : NSObject
- (void)setDateFormat:(NSString *)format;
- (void)setLocale:(NSLocale *)locale;
- (NSString *)stringFromDate:(NSDate *)date;
@end
@interface NSTimer : NSObject
+ (NSTimer *)timerWithTimeInterval:(double)interval target:(id)target selector:(SEL)selector
                          userInfo:(id)info repeats:(BOOL)repeat;
- (void)invalidate;
@end
@interface NSRunLoop : NSObject
+ (NSRunLoop *)mainRunLoop;
- (void)addTimer:(NSTimer *)timer forMode:(NSString *)mode;
@end
extern NSString *const NSRunLoopCommonModes;
extern NSString *const NSForegroundColorAttributeName;
extern NSString *const NSFontAttributeName;
enum { NSCompositingOperationClear = 0, NSCompositingOperationSourceOver = 2, NSUTF8StringEncoding = 4,
       NSLineCapStyleRound = 1, NSLineJoinStyleRound = 1 };
extern void NSRectFillUsingOperation(NSRect rect, NSUInteger operation);
#endif
