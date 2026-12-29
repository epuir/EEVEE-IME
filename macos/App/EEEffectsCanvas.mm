#import "EEEffectsCanvas.h"

using namespace EEWeather;
namespace {
constexpr int pixels = 96;
constexpr int palettes[Kinds][8] = {
    {0xe2f5ff,0xffffff,0xc6e9ff,0xffffff,0xceebff,0xffffff,0xe1f6ff,0xe6ffff},
    {0x84c5ff,0xb2ddff,0xa1d5ff,0x88c1f8,0xb9dffe,0xd2edff,0xbce4ff,0x8acaff},
    {0xffe1a2,0xfff7d9,0xbde7ff,0xffecce,0xcbbdff,0xffffff,0xffd3ce,0xffeea2},
    {0xff5369,0xffb437,0x65e5cb,0x905ef7,0x60adff,0xff83b3,0x66daf6,0xf5e45a},
    {0xff94b6,0xffc5dd,0xffe0e8,0xffbad8,0xff8d9e,0xffabc4,0xffa4b0,0xffd3da},
    {0xf9fb72,0xbeff73,0xaffec0,0xfdcc58,0xfeef91,0xd6ff85,0xffeb58,0xcafc66}
};

struct Tint {
    CGFloat r,g,b;
    explicit Tint(int color) : r((color>>16)/255.), g(((color>>8)&255)/255.), b((color&255)/255.) {}
    void fill(CGContextRef c, CGFloat a = 1) const { CGContextSetRGBFillColor(c,r,g,b,a); }
    void halo(CGContextRef c) const {
        CGFloat stops[] = {0,.14,.42,1};
        CGFloat colors[] = {r,g,b,1, r,g,b,.77, r,g,b,.24, r,g,b,0};
        CGColorSpaceRef space = CGColorSpaceCreateDeviceRGB();
        CGGradientRef gradient = CGGradientCreateWithColorComponents(space,colors,stops,4);
        CGContextDrawRadialGradient(c,gradient,CGPointZero,0,CGPointZero,48,0);
        CGGradientRelease(gradient);
        CGColorSpaceRelease(space);
    }
};

// Draw small vector textures once per palette. All particles in the same
// field share eight immutable images. Each tick only changes transforms.
id makeSprite(int kind, unsigned index, int custom) {
    CGColorSpaceRef space = CGColorSpaceCreateDeviceRGB();
    CGContextRef c = CGBitmapContextCreate(nullptr,pixels,pixels,8,0,space,kCGImageAlphaPremultipliedLast);
    CGColorSpaceRelease(space);
    if (!c) return nil;
    CGContextTranslateCTM(c,48,48);
    Tint color(custom < 0 ? palettes[kind][index] : custom);
    color.fill(c);
    if (kind == Snow) {
        color.halo(c);
        if (index < 4) {
            CGContextSetLineCap(c,kCGLineCapRound);
            CGContextSetRGBStrokeColor(c,color.r,color.g,color.b,1);
            CGContextSetLineWidth(c,5.3);
            for (int i=0;i<6;++i) {
                CGContextMoveToPoint(c,0,0);
                CGContextAddLineToPoint(c,0,43);
                CGContextMoveToPoint(c,-10,32);
                CGContextAddLineToPoint(c,0,22);
                CGContextAddLineToPoint(c,10,32);
                CGContextStrokePath(c);
                CGContextRotateCTM(c,1.04719755);
            }
        } else CGContextFillEllipseInRect(c,CGRectMake(-25,-25,50,50));
    } else if (kind == Rain) {
        CGFloat values[] = {color.r,color.g,color.b,1, color.r,color.g,color.b,0};
        CGColorSpaceRef rgb = CGColorSpaceCreateDeviceRGB();
        CGGradientRef gradient = CGGradientCreateWithColorComponents(rgb,values,nullptr,2);
        CGContextDrawLinearGradient(c,gradient,CGPointMake(0,-48),CGPointMake(0,48),0);
        CGGradientRelease(gradient);
        CGColorSpaceRelease(rgb);
    } else if (kind == Stars) {
        color.halo(c);
        for (int i=0;i<4;++i) {
            CGContextMoveToPoint(c,-11,2);
            CGContextAddQuadCurveToPoint(c,-3,10,0,47);
            CGContextAddQuadCurveToPoint(c,3,10,11,2);
            CGContextFillPath(c);
            CGContextRotateCTM(c,1.57079633);
        }
        CGContextSetRGBFillColor(c,1,1,1,.92);
        CGContextFillEllipseInRect(c,CGRectMake(-7,-7,14,14));
    } else if (kind == Confetti) {
        CGPathRef ribbon = CGPathCreateWithRoundedRect(CGRectMake(-42,-45,84,90),9,8,nullptr);
        CGContextAddPath(c,ribbon);
        CGContextClip(c);
        CGContextFillRect(c,CGRectMake(-42,-45,84,90));
        CGContextSetRGBFillColor(c,1,1,1,.34);
        CGContextRotateCTM(c,-.4);
        CGContextFillRect(c,CGRectMake(-60,5,120,24));
        CGPathRelease(ribbon);
    } else if (kind == Sakura) {
        // Two lobes, a shallow notch at the tip and a lighter folded edge.
        CGContextMoveToPoint(c,0,-46);
        CGContextAddCurveToPoint(c,-54,-9,-37,65,-5,36);
        CGContextAddLineToPoint(c,0,26);
        CGContextAddCurveToPoint(c,22,72,60,3,0,-46);
        CGContextFillPath(c);
        CGContextSetRGBFillColor(c,1,1,1,.36);
        CGContextMoveToPoint(c,0,-44);
        CGContextAddQuadCurveToPoint(c,4,-4,0,26);
        CGContextAddCurveToPoint(c,22,72,60,3,0,-44);
        CGContextFillPath(c);
    } else {
        color.halo(c);
        CGContextSetRGBFillColor(c,1,1,.93,1);
        CGContextFillEllipseInRect(c,CGRectMake(-5,-5,10,10));
    }
    CGImageRef image = CGBitmapContextCreateImage(c);
    CGContextRelease(c);
    return CFBridgingRelease(image);
}
}

@implementation EEEffectsCanvas {
    Field _field;
    CAShapeLayer *_bank;
    NSMutableArray<CALayer *> *_sprites;
    NSMutableArray *_textures;
    int _color;
}
- (instancetype)initWithSeed:(uint32_t)seed {
    if (!(self = [super init])) return nil;
    _field = Field(seed);
    _layer = [CALayer layer];
    _layer.masksToBounds = YES;
    _bank = [CAShapeLayer layer];
    _bank.opacity = .84;
    [_layer addSublayer:_bank];
    _sprites = [NSMutableArray array];
    _textures = [NSMutableArray array];
    return self;
}
- (void)advance:(Settings)s size:(CGSize)size count:(int)count seconds:(double)seconds {
    [CATransaction begin];
    [CATransaction setDisableActions:YES];
    if (_field.kind != s.kind || _color != s.color) {
        _color = s.color;
        [_textures removeAllObjects];
        for (unsigned i=0;i<8;++i) [_textures addObject:makeSprite(s.kind,i,s.color) ?: NSNull.null];
        Tint tint(s.color < 0 ? 0xe7f7ff : s.color);
        _bank.fillColor = [NSColor colorWithSRGBRed:tint.r green:tint.g blue:tint.b alpha:1].CGColor;
    }
    if (!CGSizeEqualToSize(_layer.bounds.size,size)) {
        _layer.frame = CGRectMake(0,0,size.width,size.height);
        _bank.frame = _layer.bounds;
    }
    _field.step(s,size.width,size.height,count,seconds);
    if (_field.bankChanged) {
        CGMutablePathRef path = CGPathCreateMutable();
        CGPathMoveToPoint(path,nullptr,0,0);
        const auto &bank = _field.bank;
        if (!bank.empty()) {
            CGPathAddLineToPoint(path,nullptr,0,bank.front());
            for (size_t i=1;i<bank.size();++i)
                CGPathAddQuadCurveToPoint(path,nullptr,(i-1)*8,bank[i-1],i*8-4,(bank[i-1]+bank[i])/2);
            CGPathAddLineToPoint(path,nullptr,size.width,bank.back());
            CGPathAddLineToPoint(path,nullptr,size.width,0);
        }
        CGPathCloseSubpath(path);
        _bank.path = path;
        CGPathRelease(path);
    }
    while (_sprites.count > _field.particles.size()) {
        [_sprites.lastObject removeFromSuperlayer];
        [_sprites removeLastObject];
    }
    for (size_t i=0; i<_field.particles.size(); ++i) {
        if (i == _sprites.count) {
            CALayer *node = [CALayer layer];
            node.bounds = CGRectMake(0,0,64,64);
            [_sprites addObject:node];
            [_layer addSublayer:node];
        }
        CALayer *node = _sprites[i];
        const Particle &p = _field.particles[i];
        id texture = _textures[p.tint];
        if (node.contents != texture) node.contents = texture == NSNull.null ? nil : texture;
        node.position = CGPointMake(p.x,p.y);
        double pulse = std::clamp(self.intensity,0.,1.);
        double scale = (1.+pulse*.55)/64;
        node.affineTransform = CGAffineTransformScale(CGAffineTransformMakeRotation(p.angle),p.width*scale,p.height*scale);
        node.opacity = std::min(1.,p.alpha*(1.+.4*pulse));
    }
    [CATransaction commit];
}
@end

CALayer *EEEffectsPreviewLayer(void) {
    CALayer *box = [CALayer layer];
    box.frame = CGRectMake(0,0,440,245);
    box.cornerRadius = 13;
    box.masksToBounds = YES;
    CAGradientLayer *sky = [CAGradientLayer layer];
    sky.frame = box.bounds;
    sky.colors = @[(__bridge id)[NSColor colorWithSRGBRed:.30 green:.32 blue:.52 alpha:1].CGColor,
        (__bridge id)[NSColor colorWithSRGBRed:.07 green:.10 blue:.21 alpha:1].CGColor];
    [box addSublayer:sky];
    for (int i=0;i<3;++i) {
        CAShapeLayer *hill = [CAShapeLayer layer];
        hill.frame = box.bounds;
        CGMutablePathRef path = CGPathCreateMutable();
        CGPathMoveToPoint(path,nullptr,0,0);
        for (int x=0;x<=440;x+=4) {
            double y = 63-18*i+15*std::sin(.018*x+2*i)+6*std::cos(.036*x-i*.8);
            CGPathAddLineToPoint(path,nullptr,x,y);
        }
        CGPathAddLineToPoint(path,nullptr,440,0);
        CGPathCloseSubpath(path);
        hill.path = path;
        hill.fillColor = [NSColor colorWithSRGBRed:.04 green:.06 blue:.16 alpha:.38+i*.13].CGColor;
        CGPathRelease(path);
        [box addSublayer:hill];
    }
    return box;
}

BOOL EETestEffectPixels(void) {
    // Exercise the real layer tree, with no NSWindow and no desktop pixels.
    for (int k=0;k<Kinds;++k) {
        EEEffectsCanvas *canvas = [[EEEffectsCanvas alloc] initWithSeed:42];
        Settings s;
        s.kind = k;
        s.pile = k == Snow;
        CGSize size = CGSizeMake(320,192);
        [canvas advance:s size:size count:47 seconds:0];
        [canvas advance:s size:size count:42 seconds:.04];
        if (canvas.layer.sublayers.count != 43) return NO;
        std::vector<uint8_t> bytes(320*192*4);
        CGColorSpaceRef rgb = CGColorSpaceCreateDeviceRGB();
        CGContextRef ctx = CGBitmapContextCreate(bytes.data(),320,192,8,320*4,rgb,kCGImageAlphaPremultipliedLast);
        CGColorSpaceRelease(rgb);
        if (!ctx) return NO;
        [canvas.layer renderInContext:ctx];
        CGContextRelease(ctx);
        if (std::none_of(bytes.begin(),bytes.end(),[](uint8_t x){return x != 0;})) return NO;
    }
    return YES;
}
