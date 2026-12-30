// Minimal declarations for this fixed AppKit player when cross-building without an SDK.
// Darwin LP64 only. BOOL differs between arm64 and x86_64. NSRect must be an
// aggregate of four doubles so clang generates the right struct-return ABI.
// No Apple framework implementation is embedded. The Mac supplies those at runtime.
#pragma once

#if !defined(__APPLE__) || !defined(__LP64__) || !(defined(__arm64__) || defined(__x86_64__))
#error Only 64-bit arm64 and x86_64 macOS builds are supported.
#endif

#if __has_include(<AppKit/AppKit.h>)
#import <AppKit/AppKit.h>
#else
#if __OBJC_BOOL_IS_BOOL
typedef _Bool BOOL;
#else
typedef signed char BOOL;
#endif
#define YES ((BOOL)1)
#define NO ((BOOL)0)
#define nil ((id)0)
typedef long NSInteger;
typedef unsigned long NSUInteger;
typedef double CGFloat;
typedef struct CGPoint { CGFloat x, y; } NSPoint;
typedef struct CGSize { CGFloat width, height; } NSSize;
typedef struct CGRect { NSPoint origin; NSSize size; } NSRect;
static inline NSRect NSMakeRect(CGFloat x, CGFloat y, CGFloat w, CGFloat h) {
    return (NSRect){{x,y},{w,h}};
}

@class NSString, NSNotification, NSAppearance, NSMenu, NSMenuItem, NSFont;
@protocol NSApplicationDelegate, NSWindowDelegate;

__attribute__((objc_root_class))
@interface NSObject {
    // Reserve the root object header. NSView/NSPanel may additionally grow
    // their private ivars at load time via the non-fragile Darwin runtime.
    Class isa;
}
+ (instancetype)alloc;
+ (instancetype)new;
- (instancetype)init;
@end

@interface NSString : NSObject
+ (instancetype)stringWithFormat:(NSString *)format, ... __attribute__((format(__NSString__,1,2)));
@end
@interface NSNumber : NSObject
- (NSInteger)integerValue;
- (double)doubleValue;
- (BOOL)boolValue;
@end
@interface NSArray : NSObject
- (NSUInteger)count;
- (id)objectAtIndexedSubscript:(NSUInteger)index;
@end
@interface NSMutableArray : NSArray
- (void)addObject:(id)object;
- (void)removeLastObject;
- (id)lastObject;
@end
@interface NSDictionary : NSObject
+ (instancetype)dictionaryWithContentsOfFile:(NSString *)path;
- (id)objectForKeyedSubscript:(id)key;
@end
@interface NSBundle : NSObject
+ (NSBundle *)mainBundle;
- (NSString *)pathForResource:(NSString *)name ofType:(NSString *)extension;
@end
@interface NSURL : NSObject
+ (instancetype)URLWithString:(NSString *)string;
@end
@interface NSWorkspace : NSObject
+ (NSWorkspace *)sharedWorkspace;
- (BOOL)openURL:(NSURL *)url;
@end

enum {
    NSApplicationActivationPolicyRegular = 0,
    NSWindowStyleMaskBorderless = 0,
    NSWindowStyleMaskTitled = 1,
    NSWindowStyleMaskClosable = 2,
    NSWindowStyleMaskMiniaturizable = 4,
    NSWindowStyleMaskNonactivatingPanel = 1 << 7,
    NSBackingStoreBuffered = 2,
    NSWindowCollectionBehaviorCanJoinAllSpaces = 1 << 0,
    NSWindowCollectionBehaviorStationary = 1 << 4,
    NSWindowCollectionBehaviorIgnoresCycle = 1 << 6,
    NSWindowCollectionBehaviorFullScreenAuxiliary = 1 << 8,
    NSTextAlignmentRight = 1,
    NSLineBreakByTruncatingTail = 4
};
#define NSAppearanceNameDarkAqua @"NSAppearanceNameDarkAqua"
#define NSAppearanceNameAqua @"NSAppearanceNameAqua"

@protocol NSApplicationDelegate
@end
@protocol NSWindowDelegate
@end
@interface NSApplication : NSObject
+ (NSApplication *)sharedApplication;
- (BOOL)setActivationPolicy:(NSInteger)policy;
- (void)setDelegate:(id<NSApplicationDelegate>)delegate;
- (void)setMainMenu:(NSMenu *)menu;
- (void)setApplicationIconImage:(id)image;
- (void)activateIgnoringOtherApps:(BOOL)flag;
- (void)run;
- (void)terminate:(id)sender;
@end
@interface NSMenu : NSObject
- (instancetype)initWithTitle:(NSString *)title;
- (NSMenuItem *)addItemWithTitle:(NSString *)title action:(SEL)action keyEquivalent:(NSString *)key;
@end
@interface NSMenuItem : NSObject
- (void)setSubmenu:(NSMenu *)menu;
- (void)setTarget:(id)target;
@end
@interface NSAppearance : NSObject
+ (NSAppearance *)appearanceNamed:(NSString *)name;
@end
@interface NSColorSpace : NSObject
+ (NSColorSpace *)sRGBColorSpace;
@end
@interface NSColor : NSObject
+ (NSColor *)colorWithSRGBRed:(CGFloat)red green:(CGFloat)green blue:(CGFloat)blue alpha:(CGFloat)alpha;
- (NSColor *)colorUsingColorSpace:(NSColorSpace *)space;
- (CGFloat)redComponent;
- (CGFloat)greenComponent;
- (CGFloat)blueComponent;
- (void)setFill;
- (void)setStroke;
@end
@interface NSBezierPath : NSObject
+ (NSBezierPath *)bezierPathWithRoundedRect:(NSRect)rect xRadius:(CGFloat)x yRadius:(CGFloat)y;
- (void)fill;
- (void)stroke;
@end
@interface NSFont : NSObject
+ (NSFont *)systemFontOfSize:(CGFloat)size weight:(CGFloat)weight;
@end
@interface NSScreen : NSObject
+ (NSArray *)screens;
- (NSRect)frame;
- (NSString *)localizedName;
@end
@interface NSView : NSObject
- (instancetype)initWithFrame:(NSRect)rect;
- (void)setFrame:(NSRect)rect;
- (void)setNeedsDisplay:(BOOL)flag;
- (void)setToolTip:(NSString *)tip;
- (void)addSubview:(NSView *)view;
@end
@interface NSWindow : NSObject
- (instancetype)initWithContentRect:(NSRect)rect styleMask:(NSUInteger)style
                           backing:(NSUInteger)backing defer:(BOOL)defer;
- (void)setDelegate:(id<NSWindowDelegate>)delegate;
- (void)setReleasedWhenClosed:(BOOL)flag;
- (void)setTitle:(NSString *)title;
- (void)setContentView:(NSView *)view;
- (void)setAppearance:(NSAppearance *)appearance;
- (void)setLevel:(NSInteger)level;
- (void)setCollectionBehavior:(NSUInteger)flags;
- (void)setCanHide:(BOOL)flag;
- (void)setIgnoresMouseEvents:(BOOL)flag;
- (void)setHasShadow:(BOOL)flag;
- (void)setOpaque:(BOOL)flag;
- (void)setBackgroundColor:(NSColor *)color;
- (void)setAlphaValue:(CGFloat)value;
- (void)setFrame:(NSRect)frame display:(BOOL)display;
- (void)center;
- (void)makeKeyAndOrderFront:(id)sender;
- (void)orderFront:(id)sender;
- (void)orderOut:(id)sender;
- (void)close;
@end
@interface NSPanel : NSWindow
- (void)setHidesOnDeactivate:(BOOL)flag;
@end
@interface NSControl : NSView
- (void)setAction:(SEL)action;
- (void)setTarget:(id)target;
- (void)setEnabled:(BOOL)flag;
- (void)setContinuous:(BOOL)flag;
- (void)setFont:(NSFont *)font;
- (void)setAlignment:(NSInteger)alignment;
- (void)setLineBreakMode:(NSUInteger)mode;
- (void)setDoubleValue:(double)value;
- (double)doubleValue;
- (void)setStringValue:(NSString *)text;
@end
@interface NSImage : NSObject
- (instancetype)initWithContentsOfFile:(NSString *)path;
@end
@interface NSImageView : NSControl
- (void)setImage:(NSImage *)image;
@end
@interface NSTextField : NSControl
+ (instancetype)labelWithString:(NSString *)text;
- (void)setTextColor:(NSColor *)color;
@end
@interface NSButton : NSControl
+ (instancetype)buttonWithTitle:(NSString *)title target:(id)target action:(SEL)action;
+ (instancetype)checkboxWithTitle:(NSString *)title target:(id)target action:(SEL)action;
- (void)setTitle:(NSString *)title;
- (void)setState:(NSInteger)state;
- (NSInteger)state;
- (void)setBezelColor:(NSColor *)color;
@end
@interface NSPopUpButton : NSButton
- (instancetype)initWithFrame:(NSRect)frame pullsDown:(BOOL)flag;
- (void)addItemWithTitle:(NSString *)title;
- (void)selectItemAtIndex:(NSInteger)index;
- (NSInteger)indexOfSelectedItem;
@end
@interface NSColorWell : NSControl
- (void)setColor:(NSColor *)color;
- (NSColor *)color;
@end
@interface NSSlider : NSControl
+ (instancetype)sliderWithValue:(double)value minValue:(double)minimum maxValue:(double)maximum
                         target:(id)target action:(SEL)action;
- (void)setTrackFillColor:(NSColor *)color;
@end
#endif
