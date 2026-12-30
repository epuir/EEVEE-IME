// AppKit adapter for ../Free/ee.h, included by Scene.m after SceneProgram.
// One instance per display. Only timer / panel updates advance the script.
// AppKit can repaint the most recent borrowed frame any number of times.
#pragma once
#include <stddef.h>
#include "../Free/ee.h"

@interface FreeDraw : NSObject {
    EEState *state;
    const EECommand *commands;
    int count;
    double previous;
}
- (NSString *)advance:(SceneProgram *)program screen:(NSRect)frame;
- (void)draw:(SceneProgram *)program;
@end

static NSBezierPath *Pen(void) {
    NSBezierPath *path=[NSBezierPath bezierPath];
    [path setLineCapStyle:NSLineCapStyleRound];
    [path setLineJoinStyle:NSLineJoinStyleRound];
    return path;
}

static NSString *ScriptError(NSString *stage, const char *message) {
    NSString *text=[NSString stringWithUTF8String:message];
    return [text length] ? [NSString stringWithFormat:@"%@ · %@",stage,text] : stage;
}

@implementation FreeDraw
- (void)dealloc {
    if (state) ee_close(state);
}

- (NSString *)advance:(SceneProgram *)program screen:(NSRect)frame {
    char error[4096]={0};
    double delta=state ? program->elapsed-previous : 0;
    if (!state) {
        state=ee_open([program->javascript UTF8String],error,sizeof(error));
        if (!state) return ScriptError(@"脚本初始化失败",error);
    }
    previous=program->elapsed;
    NSPoint p=[NSEvent mouseLocation];
    double x=p.x-frame.origin.x, y=frame.origin.y+frame.size.height-p.y;
    if (x<0 || x>=frame.size.width || y<0 || y>=frame.size.height) x=y=-1;
    commands=NULL;
    count=ee_frame(state,previous,delta,frame.size.width,frame.size.height,program->values,
                   (int)program->controlCount,x,y,&commands,error,sizeof(error));
    if (count<0) return ScriptError(@"脚本绘制失败",error);
    if (count>4096 || (count && !commands)) {
        count=0;
        return @"自由模式绘图数据无效";
    }
    return nil;
}

- (void)draw:(SceneProgram *)program {
    NSBezierPath *path=nil;
    NSPoint start={0,0};
    BOOL closed=NO;
    for (int i=0;i<count;++i) {
        const double *a=commands[i].a;
        switch ((int)a[0]) {
            case 1: case 6: { // Circle / ellipse
                BOOL circle=a[0]==1;
                double rx=a[3], ry=circle?rx:a[4];
                if (rx<=0 || ry<=0) break;
                [Color((NSInteger)a[circle?4:5],a[circle?5:6]) setFill];
                NSBezierPath *oval=[NSBezierPath bezierPath];
                [oval appendBezierPathWithOvalInRect:Centered(a[1],a[2],2*rx,2*ry)];
                [oval fill];
                break;
            }
            case 2: // Rect
                [Color((NSInteger)a[5],a[6]) setFill];
                NSRectFillUsingOperation(NSMakeRect(a[1],a[2],a[3],a[4]),NSCompositingOperationSourceOver);
                break;
            case 3: { // Line
                if (a[5]<=0) break; // AppKit would otherwise draw a one-pixel hairline.
                NSBezierPath *line=Pen();
                [line moveToPoint:(NSPoint){a[1],a[2]}];
                [line lineToPoint:(NSPoint){a[3],a[4]}];
                [line setLineWidth:a[5]];
                [Color((NSInteger)a[6],a[7]) setStroke];
                [line stroke];
                break;
            }
            case 4: { // Text is centered in logical screen points.
                if (!commands[i].text || a[3]<=0) break;
                NSString *text=[NSString stringWithUTF8String:commands[i].text];
                if (![text length]) break;
                NSDictionary *ink=@{NSFontAttributeName:[NSFont systemFontOfSize:a[3] weight:0],
                                    NSForegroundColorAttributeName:Color((NSInteger)a[4],a[5])};
                NSSize size=[text sizeWithAttributes:ink];
                [text drawAtPoint:(NSPoint){a[1]-size.width/2,a[2]-size.height/2} withAttributes:ink];
                break;
            }
            case 5: { // The only supported images are the nine bundled portraits.
                if (a[4]<=0) break;
                NSImage *picture=program->skins[(int)Clamp(a[1],0,SkinCount-1)];
                [picture drawInRect:Centered(a[2],a[3],a[4],a[4]) fromRect:NSMakeRect(0,0,0,0)
                          operation:NSCompositingOperationSourceOver fraction:a[5] respectFlipped:YES hints:nil];
                break;
            }
            case 7: { // Glow
                if (a[3]<=0) break;
                NSPoint center={a[1],a[2]};
                NSGradient *light=[[NSGradient alloc] initWithStartingColor:Color((NSInteger)a[4],a[5])
                                                               endingColor:Color((NSInteger)a[4],0)];
                [light drawFromCenter:center radius:0 toCenter:center radius:a[3] options:0];
                break;
            }
            case 8: { // Linear gradient in a flipped view, top to bottom.
                if (a[3]<=0 || a[4]<=0) break;
                NSGradient *gradient=[[NSGradient alloc] initWithStartingColor:Color((NSInteger)a[5],a[7])
                                                                  endingColor:Color((NSInteger)a[6],a[7])];
                [NSGraphicsContext saveGraphicsState];
                [[NSBezierPath bezierPathWithRect:NSMakeRect(a[1],a[2],a[3],a[4])] addClip];
                [gradient drawFromPoint:(NSPoint){a[1],a[2]} toPoint:(NSPoint){a[1],a[2]+a[4]} options:0];
                [NSGraphicsContext restoreGraphicsState];
                break;
            }
            case 9:
                path=nil;
                closed=NO;
                break;
            case 10: case 11: case 12: {
                NSPoint p={a[1],a[2]};
                if (!path || a[0]==10) {
                    if (!path) path=Pen();
                    start=p;
                    [path moveToPoint:p];
                } else {
                    if (closed) [path moveToPoint:start];
                    if (a[0]==11) [path lineToPoint:p];
                }
                if (a[0]==12)
                    [path curveToPoint:(NSPoint){a[5],a[6]} controlPoint1:p controlPoint2:(NSPoint){a[3],a[4]}];
                closed=NO;
                break;
            }
            case 13:
                if (path && !closed) {
                    [path closePath];
                    closed=YES;
                }
                break;
            case 14:
                [Color((NSInteger)a[1],a[2]) setFill];
                [path fill];
                break;
            case 15:
                if (a[1]<=0) break;
                [path setLineWidth:a[1]];
                [Color((NSInteger)a[2],a[3]) setStroke];
                [path stroke];
                break;
        }
    }
}
@end
