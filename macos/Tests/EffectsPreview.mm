#import "EEEffectsCanvas.h"

// A visual regression artifact produced by the app's native preview layers.
// Synthetic scenes only. Never capture a screen, window or user preference.
int main(int argc, const char *argv[]) {
    @autoreleasepool {
        if (argc!=2) return 1;
        [NSApplication sharedApplication];
        const NSInteger width = 1416, height = 1054;
        NSBitmapImageRep *bitmap = [[NSBitmapImageRep alloc] initWithBitmapDataPlanes:nullptr
            pixelsWide:width pixelsHigh:height bitsPerSample:8 samplesPerPixel:4 hasAlpha:YES
            isPlanar:NO colorSpaceName:NSDeviceRGBColorSpace bytesPerRow:0 bitsPerPixel:0];
        NSGraphicsContext *context = [NSGraphicsContext graphicsContextWithBitmapImageRep:bitmap];
        if (!context) return 1;
        [NSGraphicsContext saveGraphicsState];
        NSGraphicsContext.currentContext = context;
        [[NSColor colorWithSRGBRed:.045 green:.059 blue:.108 alpha:1] setFill];
        NSRectFill(NSMakeRect(0,0,width,height));
        auto label = [](NSString *s, int x, int y, CGFloat size, BOOL bright) {
            NSColor *ink = bright ? NSColor.whiteColor :
                [NSColor colorWithSRGBRed:.63 green:.70 blue:.84 alpha:1];
            [s drawAtPoint:NSMakePoint(x,y) withAttributes:@{NSForegroundColorAttributeName:ink,
                NSFontAttributeName:[NSFont systemFontOfSize:size weight:bright ? NSFontWeightSemibold : NSFontWeightMedium]}];
        };
        label(@"EEVEE   /   桌面特效",28,989,28,YES);
        label(@"macOS     ·     预览",1250,992,17,NO);
        NSArray *names = @[@"飘雪  ·  鼠标扫雪",@"雨幕  ·  窗沿接雨",@"星光",@"彩纸",@"樱花",@"流萤",@"鼠标光影",@"彩虹粒子",@"双人舞"];
        if (names.count!=EEWeather::Kinds) return 1;
        for (int k=0;k<EEWeather::Kinds;++k) @autoreleasepool {
            EEWeather::Settings s;
            s.kind=k;
            s.pile=k==EEWeather::Snow;
            s.interactive=s.pile || k==EEWeather::Rain;
            s.density=1.8;
            EEEffectsCanvas *field = [[EEEffectsCanvas alloc] initWithSeed:42+k];
            CALayer *background = EEEffectsPreviewLayer();
            [background addSublayer:field.layer];
            for (int frame=0;frame<(s.pile ? 270 : 36);++frame) {
                if (k==EEWeather::Dance) field.intensity=.5+.5*std::sin(frame*.53);
                [field preview:s size:CGSizeMake(440,245) seconds:1./24];
            }
            int x=28+460*(k%3), y=712-314*(k/3);
            CGContextSaveGState(context.CGContext);
            CGContextTranslateCTM(context.CGContext,x,y);
            [background renderInContext:context.CGContext];
            CGContextRestoreGState(context.CGContext);
            label([NSString stringWithFormat:@"0%d",k+1],x+2,y-34,16,NO);
            label(names[k],x+34,y-36,20,YES);
        }
        [NSGraphicsContext restoreGraphicsState];
        NSData *data = [bitmap representationUsingType:NSBitmapImageFileTypePNG properties:@{}];
        return data.length>4096 && [data writeToFile:[NSString stringWithUTF8String:argv[1]]
            options:NSDataWritingAtomic error:nullptr] ? 0 : 1;
    }
}
