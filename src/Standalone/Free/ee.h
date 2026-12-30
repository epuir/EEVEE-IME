#pragma once

#ifdef _WIN32
#define EE_API __declspec(dllexport)
#else
#define EE_API
#endif
typedef struct EEState EEState;
typedef struct EECommand {
    double a[12];
    const char *text; // null or UTF-8
} EECommand;

// x64/arm64. UTF-8 strings terminated with NUL. Each frame's commands are
// borrowed and remain valid until the next frame or ee_close. No host callbacks.
EE_API EEState *ee_open(const char *javascript, char *error, int capacity);
EE_API int ee_frame(EEState *state, double seconds, double delta, double width, double height,
                    const double *values, int count, double mouseX, double mouseY,
                    const EECommand **commands, char *error, int capacity);
EE_API void ee_close(EEState *state);
// ee_frame returns a non-negative command count (<=4096), or -1 on failure.
// a[0] = opcode, arguments below begin at a[1]. Colors 0xRRGGBB. Alpha 0..1.
// 1 circle(x,y,r,color,alpha)      2 rect(x,y,w,h,color,alpha) top left
// 3 line(x1,y1,x2,y2,width,color,alpha)
// 4 text(x,y,fontSize,color,alpha) centered; string in text
// 5 image(skin0to8,x,y,size,alpha) centered, built-in skin
// 6 ellipse(x,y,rx,ry,color,alpha) centered
// 7 glow(x,y,r,color,alpha) radial from center to transparent
// 8 gradient(x,y,w,h,color1,color2,alpha) vertical, top left
// 9 beginPath()     10 moveTo(x,y)          11 lineTo(x,y)
// 12 bezierTo(cx1,cy1,cx2,cy2,x,y)       13 closePath()
// 14 fill(color,alpha)       15 stroke(width,color,alpha)
// One path until next beginPath, can fill then stroke. Empty list clears.
// For pointer outside this screen: mouseX=mouseY=-1. Time is in seconds.
