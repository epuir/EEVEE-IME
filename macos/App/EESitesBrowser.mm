#import "EESitesDocument.h"
#import "EEVault.h"
#import <WebKit/WebKit.h>

@interface EESitesBrowser : NSWindowController <NSWindowDelegate,WKNavigationDelegate>
- (instancetype)initWithItem:(NSDictionary *)item;
@end

// Reuse live panes for the same ordered set. Closing destroys the ephemeral
// profiles. Neither their contents nor navigation history enter the manager.
static NSMutableDictionary<NSString *,EESitesBrowser *> *browsers;
static NSString *browserKey(NSDictionary *item) {
    return item[@"sections"] ? item[@"id"] : [item[@"urls"] componentsJoinedByString:@"\n"];
}

@implementation EESitesBrowser {
    NSDictionary *_item;
    NSArray<WKWebView *> *_panes;
    NSArray<NSButton *> *_links;
    NSSegmentedControl *_selector;
}

- (instancetype)initWithItem:(NSDictionary *)item {
    NSWindow *w = [[NSWindow alloc] initWithContentRect:NSMakeRect(0,0,1100,710)
        styleMask:NSWindowStyleMaskTitled|NSWindowStyleMaskClosable|NSWindowStyleMaskResizable|NSWindowStyleMaskMiniaturizable
        backing:NSBackingStoreBuffered defer:NO];
    if (!(self = [super initWithWindow:w])) return nil;
    _item = item;
    w.releasedWhenClosed = NO;
    w.restorable = NO;
    w.sharingType = NSWindowSharingNone;
    w.title = item[@"title"];
    w.minSize = NSMakeSize(570,360);
    [w center];
    BOOL article = item[@"sections"]!=nil;
    NSArray *urls = item[@"urls"];
    NSMutableArray *parts = [NSMutableArray array], *links = [NSMutableArray array];
    NSMutableArray *labels = [NSMutableArray arrayWithObject:@"全部分栏"];
    for (NSString *url in urls) {
        WKWebViewConfiguration *config = [WKWebViewConfiguration new];
        config.websiteDataStore = WKWebsiteDataStore.nonPersistentDataStore;
        config.defaultWebpagePreferences.allowsContentJavaScript = !article;
        WKWebView *pane = [[WKWebView alloc] initWithFrame:NSZeroRect configuration:config];
        pane.navigationDelegate = self;
        [w.contentView addSubview:pane];
        [parts addObject:pane];
        if (article) {
            [pane loadHTMLString:EESites::html(item) baseURL:nil];
            break;
        }
        NSURL *target = [NSURL URLWithString:url];
        [pane loadRequest:[NSURLRequest requestWithURL:target]];
        [labels addObject:@(parts.count).stringValue];
        NSString *label = [NSString stringWithFormat:@"%lu · %@ ↗",(unsigned long)parts.count,target.host];
        NSButton *link = [NSButton buttonWithTitle:label target:self action:@selector(openOriginal:)];
        link.toolTip = url;
        link.tag = links.count;
        link.lineBreakMode = NSLineBreakByTruncatingMiddle;
        [links addObject:link];
        [w.contentView addSubview:link];
    }
    _panes = parts;
    _links = links;
    if (!article) {
        _selector = [NSSegmentedControl segmentedControlWithLabels:labels trackingMode:NSSegmentSwitchTrackingSelectOne
            target:self action:@selector(layoutPanes:)];
        _selector.selectedSegment = 0;
        [w.contentView addSubview:_selector];
    }
    w.delegate = self;
    [self layoutPanes:nil];
    return self;
}
- (void)layoutPanes:(id)sender {
    NSRect frame = self.window.contentView.bounds;
    if (!_selector) { _panes.firstObject.frame = frame; return; }
    CGFloat h = NSHeight(frame), w = NSWidth(frame);
    _selector.frame = NSMakeRect(10,h-36,340,28);
    NSInteger selected = _selector.selectedSegment;
    CGFloat width = selected>0 ? w : w/_panes.count;
    for (NSUInteger i=0; i<_panes.count; ++i) {
        BOOL hide = selected>0 && selected-1!=(NSInteger)i;
        CGFloat x = selected>0 ? 0 : width*i;
        _panes[i].hidden = hide;
        _links[i].hidden = hide;
        if (!hide) {
            _links[i].frame = NSMakeRect(x+3,h-69,width-6,29);
            _panes[i].frame = NSMakeRect(x+1,0,width-2,h-73);
        }
    }
}
- (void)openOriginal:(NSButton *)sender {
    [NSWorkspace.sharedWorkspace openURL:[NSURL URLWithString:_item[@"urls"][sender.tag]]];
}
- (void)webView:(WKWebView *)webView decidePolicyForNavigationAction:(WKNavigationAction *)action
    decisionHandler:(void (^)(WKNavigationActionPolicy))handler {
    NSURL *url = action.request.URL;
    BOOL allow = NO;
    if (_item[@"sections"]) {
        if (action.navigationType==WKNavigationTypeLinkActivated && [_item[@"urls"] containsObject:url.absoluteString])
            [NSWorkspace.sharedWorkspace openURL:url];
        allow = [url.absoluteString isEqual:@"about:blank"];
    } else {
        allow = [url.scheme.lowercaseString isEqual:@"https"] && !url.user && !url.password && !action.shouldPerformDownload;
    }
    handler(allow ? WKNavigationActionPolicyAllow : WKNavigationActionPolicyCancel);
}
- (void)windowDidResize:(NSNotification *)notification { [self layoutPanes:nil]; }
- (void)windowWillClose:(NSNotification *)notification {
    for (WKWebView *pane in _panes) { pane.navigationDelegate = nil; [pane stopLoading]; }
    [browsers removeObjectForKey:browserKey(_item)];
}
@end

BOOL EESites::openContent(NSDictionary *item) {
    if (EEVaultOffline()) return NO;
    if ([item[@"kind"] isEqual:@"site"])
        return [NSWorkspace.sharedWorkspace openURL:[NSURL URLWithString:[item[@"urls"] firstObject]]];
    if (!browsers) browsers = [NSMutableDictionary dictionary];
    NSString *key = browserKey(item);
    EESitesBrowser *controller = browsers[key];
    if (!controller) browsers[key] = controller = [[EESitesBrowser alloc] initWithItem:item];
    [controller showWindow:nil];
    [controller.window makeKeyAndOrderFront:nil];
    return controller.window!=nil;
}
