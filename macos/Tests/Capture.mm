// No access to the desktop, permission store, or running applications.
#import "EECapture.h"
#import <ImageIO/ImageIO.h>
#include <cstdio>
#include <cstdlib>
#include <vector>

static void check(bool ok, const char *message) {
    if (!ok) { std::fprintf(stderr, "Capture: %s\n", message); std::exit(1); }
}

static NSDictionary *window(pid_t pid, int number, bool shared = true, int height = 400) {
    NSDictionary *bounds = CFBridgingRelease(CGRectCreateDictionaryRepresentation(CGRectMake(0, 0, 600, height)));
    return @{(__bridge NSString *)kCGWindowOwnerPID:@(pid), (__bridge NSString *)kCGWindowNumber:@(number),
             (__bridge NSString *)kCGWindowIsOnscreen:@YES, (__bridge NSString *)kCGWindowLayer:@0,
             (__bridge NSString *)kCGWindowAlpha:@1, (__bridge NSString *)kCGWindowBounds:bounds,
             (__bridge NSString *)kCGWindowSharingState:@(shared ? kCGWindowSharingReadOnly : kCGWindowSharingNone)};
}

static void testTarget() {
    NSDictionary *first = window(31, 1), *second = window(31, 2);
    NSArray *origin = @[first, second];
    check(EETestCaptureTarget(origin, origin, 31), "same application and window");
    check(!EETestCaptureTarget(origin, @[second, first], 31), "different window of the same app");
    check(!EETestCaptureTarget(origin, @[window(32, 1), first], 31), "different process");
    check(!EETestCaptureTarget(origin, @[window(31, 1, false), second], 31), "protected front window");
    check(!EETestCaptureTarget(origin, @[window(31, 1, true, 500)], 31), "resized window");
    check(!EETestCaptureTarget(origin, @[], 31), "closed window");
}

static constexpr uint32_t format = kCGBitmapByteOrder32Big | (uint32_t)kCGImageAlphaNoneSkipLast;
static void testImage(size_t width, size_t height, size_t headerRows, bool noisy = false) {
    // RGBX in top-to-bottom order. Everything below the permitted rows is blue.
    std::vector<unsigned char> pixels(width * height * 4, 0);
    uint32_t seed = 42;
    for (size_t i = 0; i < pixels.size(); i += 4) {
        if (noisy) {
            for (int j = 0; j < 3; ++j) {
                seed = seed * 1664525U + 1013904223U;
                pixels[i + j] = (unsigned char)(seed >> 24);
            }
        } else pixels[i + (i / (width * 4) < headerRows ? 0 : 2)] = 255;
    }
    CGColorSpaceRef color = CGColorSpaceCreateWithName(kCGColorSpaceSRGB);
    CGContextRef context = CGBitmapContextCreate(pixels.data(), width, height, 8, width * 4, color, format);
    check(context, "synthetic bitmap");
    CGImageRef source = CGBitmapContextCreateImage(context);
    CGContextRelease(context);
    check(source, "input image");
    CGSize points = CGSizeMake(width / 2.0, height / 2.0);
    check(!EETestCaptureJPEG(source, CGSizeMake(points.width, points.height + 64), YES), "unexpected dimensions");
    NSData *data = EETestCaptureJPEG(source, points, !noisy);
    CGImageRelease(source);
    check(data.length > 0 && data.length <= 2000000, "bounded JPEG");
    CGImageSourceRef decoder = CGImageSourceCreateWithData((__bridge CFDataRef)data, nullptr);
    check(decoder && CGImageSourceGetCount(decoder) == 1, "one frame");
    CGImageRef image = CGImageSourceCreateImageAtIndex(decoder, 0, nullptr);
    CFRelease(decoder);
    check(image, "decode result");
    if (!noisy) {
        check(CGImageGetWidth(image) == width && CGImageGetHeight(image) == headerRows, "header dimensions");
        std::vector<unsigned char> decoded(width * headerRows * 4);
        CGContextRef output = CGBitmapContextCreate(decoded.data(), width, headerRows, 8, width * 4, color, format);
        check(output, "decode buffer");
        CGContextDrawImage(output, CGRectMake(0, 0, width, headerRows), image);
        CGContextRelease(output);
        for (size_t i = 0; i < decoded.size(); i += 4)
            check(decoded[i] > 225 && decoded[i + 2] < 30, "header cannot contain the blue window body");
    }
    CGImageRelease(image);
    CGColorSpaceRelease(color);
}

int main() {
    @autoreleasepool {
        testTarget();
        testImage(1280, 1600, 224); // 112 pt on a 2x display
        testImage(1280, 400, 100);  // 1/4 of a short window
        testImage(2400, 1800, 0, true);
        __block int calls = 0;
        [EECapture captureApplication:@"invalid.example" headerOnly:YES valid:^BOOL {
            check(NSThread.isMainThread, "validation on main thread");
            return NO;
        } completion:^(NSData *image, NSString *message) {
            check(NSThread.isMainThread && !image && message.length, "invalidated before requesting a frame");
            ++calls;
        }];
        check(calls == 1, "one completion");
        std::puts("Capture: synthetic target changes, protected windows, top-only crop and JPEG size passed.");
    }
    return 0;
}
