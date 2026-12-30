// Narrow, value-only QuickJS interface shared by both players.
#include "ee.h"
#include "quickjs.h"
#include <string.h>
#include <math.h>
#include <stdlib.h>
#include <stdio.h>
#ifdef _WIN32
#include <windows.h>
static uint64_t now(void) { return GetTickCount64(); }
#else
#include <time.h>
static uint64_t now(void) {
    struct timespec t;
    clock_gettime(CLOCK_MONOTONIC, &t);
    return (uint64_t)t.tv_sec * 1000 + t.tv_nsec / 1000000;
}
#endif

struct EEState {
    JSRuntime *rt;
    JSContext *ctx;
    JSValue draw, pen, data;
    uint64_t deadline;
    int expired, failed, count, path, segments;
    double width, height, area;
    size_t used;
    EECommand items[4096];
    char strings[32768];
};

static int interrupt(JSRuntime *rt, void *opaque) {
    EEState *s = opaque;
    if (now() >= s->deadline) s->expired = 1;
    return s->expired;
}

static void message(char *err, int cap, const char *msg) {
    if (!err || cap < 1) return;
    size_t n = strlen(msg);
    if (n >= cap) {
        n = cap - 1;
        while (n && ((unsigned char)msg[n] & 192) == 128) n--;
    }
    memcpy(err, msg, n);
    err[n] = 0;
}

static void report(EEState *s, char *err, int cap) {
    if (s->expired) { message(err, cap, "自由程序执行超时，请减少循环和单帧计算量。"); return; }
    if (s->failed) { message(err, cap, "单帧绘图超限，请减少图形、路径或文字。"); return; }
    JSContext *ctx = s->ctx;
    JSValue ex = JS_GetException(ctx);
    JSValue detail = JS_IsError(ctx, ex) ? JS_GetPropertyStr(ctx, ex, "message") : JS_DupValue(ctx, ex);
    const char *text = JS_IsString(detail) ? JS_ToCString(ctx, detail) : NULL;
    message(err, cap, text && *text ? text : "自由程序异常或内存不足，请检查代码。");
    if (text) JS_FreeCString(ctx, text);
    JS_FreeValue(ctx, detail);
    JS_FreeValue(ctx, ex);
}

static int color(JSContext *ctx, JSValueConst v, double *out) {
    if (JS_IsNumber(v))
        return JS_ToFloat64(ctx, out, v) == 0 && *out >= 0 && *out <= 16777215 && floor(*out) == *out;
    if (!JS_IsString(v)) return 0;
    size_t n;
    const char *p = JS_ToCStringLen(ctx, &n, v);
    if (!p) return 0;
    int ok = n == 7 && p[0] == '#';
    int val = 0;
    for (int i = 1; ok && i < 7; i++) {
        int c = p[i];
        if (c >= '0' && c <= '9') val = 16 * val + c - '0';
        else if ((c | 32) >= 'a' && (c | 32) <= 'f') val = 16 * val + (c | 32) - 'a' + 10;
        else ok = 0;
    }
    JS_FreeCString(ctx, p);
    *out = val;
    return ok;
}

static const struct { const char *name; int n, rgb, alpha; } ops[] = {
    {"",0,0,0}, {"circle",5,4,1}, {"rect",6,5,1}, {"line",7,6,1},
    {"text",5,4,1}, {"image",5,0,1}, {"ellipse",6,5,1}, {"glow",5,4,1},
    {"gradient",7,5,1}, {"beginPath",0,0,0}, {"moveTo",2,0,0}, {"lineTo",2,0,0},
    {"bezierTo",6,0,0}, {"closePath",0,0,0}, {"fill",2,1,1}, {"stroke",3,2,1}, {"project",4,0,0}
};

static JSValue paint(JSContext *ctx, JSValueConst self, int argc, JSValueConst *argv, int op) {
    EEState *s = JS_GetContextOpaque(ctx);
    double a[12] = {op};
    int n = ops[op].n, supplied = argc - (op == 4);
    if (supplied != n && !((ops[op].alpha || op == 16) && supplied == n - 1))
        return JS_ThrowTypeError(ctx, "g.%s 参数个数有误", ops[op].name);
    for (int i = 1; i <= n; i++) {
        if (i > supplied || (i == n && (ops[op].alpha || op == 16) && JS_IsUndefined(argv[i-1]))) {
            a[i] = op == 16 ? 600 : 1;
        } else if (i == ops[op].rgb || (op == 8 && i == 6)) {
            if (!color(ctx, argv[i-1], &a[i])) return JS_ThrowRangeError(ctx, "g.%s 颜色应为 RGB 整数或 #RRGGBB", ops[op].name);
        } else if (!JS_IsNumber(argv[i-1]) || JS_ToFloat64(ctx, &a[i], argv[i-1]) ||
                   !isfinite(a[i]) || fabs(a[i]) > 32768) {
            return JS_ThrowRangeError(ctx, "g.%s 第 %d 个参数应为有限数值且绝对值不超过 32768", ops[op].name, i);
        }
    }
    if (op == 16) {
        if (a[4] <= 0 || a[3] + a[4] <= 0) return JS_ThrowRangeError(ctx, "g.project 焦距或深度无效");
        double k = a[4] / (a[3] + a[4]);
        JSValue v = JS_NewObject(ctx);
        if (JS_IsException(v)) return v;
        if (JS_DefinePropertyValueStr(ctx,v,"x",JS_NewFloat64(ctx,s->width*.5+a[1]*k),JS_PROP_C_W_E)<0 ||
            JS_DefinePropertyValueStr(ctx,v,"y",JS_NewFloat64(ctx,s->height*.5+a[2]*k),JS_PROP_C_W_E)<0 ||
            JS_DefinePropertyValueStr(ctx,v,"scale",JS_NewFloat64(ctx,k),JS_PROP_C_W_E)<0) {
            JS_FreeValue(ctx,v);
            return JS_EXCEPTION;
        }
        return v;
    }
    if (ops[op].alpha && (a[n] < 0 || a[n] > 1))
        return JS_ThrowRangeError(ctx, "g.%s 不透明度应在 0 至 1 之间", ops[op].name);
    const char *text = NULL;
    if (s->failed || s->count >= 4096) goto limit;
    switch (op) {
    case 1: case 7:
        if (a[3] < 0) goto size;
        s->area += 4 * a[3] * a[3]; break;
    case 2: case 6: case 8:
        if (a[3] < 0 || a[4] < 0) goto size;
        s->area += a[3] * a[4] * (op == 6 ? 4 : 1); break;
    case 3:
        if (a[5] < 0 || a[5] > 1024) goto size;
        s->area += (fabs(a[3]-a[1])+fabs(a[4]-a[2]))*a[5]; break;
    case 4: {
        if (a[3] <= 0 || a[3] > 1024) goto size;
        JSValueConst v = argv[argc-1];
        if (!JS_IsString(v) && !JS_IsNumber(v)) return JS_ThrowTypeError(ctx,"g.text 需要字符串或数字");
        size_t len;
        const char *p = JS_ToCStringLen(ctx, &len, v);
        if (!p) return JS_EXCEPTION;
        if (len > 512 || s->used + len + 1 > sizeof(s->strings) || memchr(p,0,len)) {
            JS_FreeCString(ctx,p);
            goto limit;
        }
        text = s->strings + s->used;
        memcpy(s->strings+s->used,p,len+1);
        JS_FreeCString(ctx,p);
        s->used += len+1;
        s->area += a[3]*a[3]*len;
        break;
    }
    case 5:
        if (a[1] < 0 || a[1] > 8 || floor(a[1]) != a[1]) return JS_ThrowRangeError(ctx,"g.image 形态编号应为 0 至 8");
        if (a[4] < 0) goto size;
        s->area += a[4]*a[4]; break;
    case 9: s->path = 0; break;
    case 10: case 11: case 12: case 13: s->path++; break;
    case 14: case 15:
        if (op == 15 && (a[1] < 0 || a[1] > 1024)) goto size;
        s->segments += s->path;
        if (s->segments > 32768) goto limit;
        break;
    }
    if (s->area > 128000000.0) goto limit;
    EECommand *item = &s->items[s->count++];
    memcpy(item->a,a,sizeof(a));
    item->text = text;
    return JS_UNDEFINED;
size:
    return JS_ThrowRangeError(ctx,"g.%s 图形尺寸有误", ops[op].name);
limit:
    s->failed = 1;
    return JS_ThrowRangeError(ctx,"单帧绘图超限");
}

static const char helpers[] =
    "(function(g){"
    "g.poly=function(a,c,b=1){if(a.length<6||a.length%2)throw new Error('g.poly 至少需要三对坐标');"
    "g.beginPath();g.moveTo(a[0],a[1]);for(let i=2;i<a.length;i+=2)g.lineTo(a[i],a[i+1]);g.closePath();g.fill(c,b)};"
    "g.ring=function(x,y,r,w,c,a=1){let k=r*0.55228475;g.beginPath();g.moveTo(x+r,y);"
    "g.bezierTo(x+r,y+k,x+k,y+r,x,y+r);g.bezierTo(x-k,y+r,x-r,y+k,x-r,y);"
    "g.bezierTo(x-r,y-k,x-k,y-r,x,y-r);g.bezierTo(x+k,y-r,x+r,y-k,x+r,y);g.closePath();g.stroke(w,c,a)};"
    "Object.freeze(g);"
    "for(const fn of [function(){},function*(){},async function(){},async function*(){}])"
    "delete Object.getPrototypeOf(fn).constructor;"
    "delete globalThis.eval;delete globalThis.Function;"
    "})";

void ee_close(EEState *s) {
    if (!s) return;
    if (s->ctx) {
        JS_FreeValue(s->ctx,s->draw);
        JS_FreeValue(s->ctx,s->pen);
        JS_FreeValue(s->ctx,s->data);
        JS_FreeContext(s->ctx);
    }
    if (s->rt) JS_FreeRuntime(s->rt);
    free(s);
}

EEState *ee_open(const char *js, char *err, int cap) {
    message(err,cap,"自由程序初始化失败");
    if (!js || strlen(js) > 96000) return NULL;
    EEState *s = calloc(1,sizeof(*s));
    if (!s) return NULL;
    s->draw = s->pen = s->data = JS_UNDEFINED;
    s->rt = JS_NewRuntime();
    if (!s->rt) goto fail;
    JS_SetMemoryLimit(s->rt,24*1024*1024);
    JS_SetMaxStackSize(s->rt,256*1024);
    JS_SetCanBlock(s->rt,0);
    JS_SetInterruptHandler(s->rt,interrupt,s);
    s->deadline = now() + 300;
    s->ctx = JS_NewContext(s->rt);
    JSContext *ctx = s->ctx;
    if (!ctx) goto fail;
    JS_SetContextOpaque(ctx,s);
    s->pen = JS_NewObject(ctx);
    s->data = JS_NewObject(ctx);
    if (JS_IsException(s->pen) || JS_IsException(s->data)) goto error;
    for (int i=1; i<=16; i++) {
        const char *name = ops[i].name;
        if (JS_SetPropertyStr(ctx,s->pen,name,JS_NewCFunctionMagic(ctx,paint,name,0,JS_CFUNC_generic_magic,i))<0) goto error;
    }
    JSValue setup = JS_Eval(ctx,helpers,strlen(helpers),"pen.js",JS_EVAL_TYPE_GLOBAL|JS_EVAL_FLAG_STRICT);
    if (JS_IsException(setup)) goto error;
    JSValue ret = JS_Call(ctx,setup,JS_UNDEFINED,1,&s->pen);
    JS_FreeValue(ctx,setup);
    if (JS_IsException(ret)) goto error;
    JS_FreeValue(ctx,ret);
    ret = JS_Eval(ctx,js,strlen(js),"scene.js",JS_EVAL_TYPE_GLOBAL|JS_EVAL_FLAG_STRICT);
    if (JS_IsException(ret)) goto error;
    JS_FreeValue(ctx,ret);
    JSValue global = JS_GetGlobalObject(ctx);
    s->draw = JS_GetPropertyStr(ctx,global,"draw");
    JS_FreeValue(ctx,global);
    if (JS_IsException(s->draw) || interrupt(s->rt,s)) goto error;
    if (!JS_IsFunction(ctx,s->draw)) { message(err,cap,"缺少 function draw"); goto fail; }
    message(err,cap,"");
    return s;
error:
    report(s,err,cap);
fail:
    ee_close(s);
    return NULL;
}

int ee_frame(EEState *s, double seconds, double delta, double width, double height,
             const double *values, int count, double x, double y,
             const EECommand **commands, char *err, int cap) {
    if (!s || !commands || count < 0 || count > 16 || (!values && count)) return -1;
    *commands = NULL;
    JSContext *ctx = s->ctx;
    JS_UpdateStackTop(s->rt);
    s->deadline = now() + 75;
    s->width = width; s->height = height;
    s->count = s->path = s->segments = 0;
    s->area = s->used = 0;
    JSValue p = JS_NewArray(ctx), mouse = JS_NewObject(ctx);
    int result = -1;
    if (JS_IsException(p) || JS_IsException(mouse)) goto done;
    for (int i=0; i<count; i++)
        if (JS_DefinePropertyValueUint32(ctx,p,i,JS_NewFloat64(ctx,values[i]),JS_PROP_C_W_E)<0) goto done;
    if (JS_DefinePropertyValueStr(ctx,mouse,"x",JS_NewFloat64(ctx,x),JS_PROP_C_W_E)<0 ||
        JS_DefinePropertyValueStr(ctx,mouse,"y",JS_NewFloat64(ctx,y),JS_PROP_C_W_E)<0 ||
        JS_DefinePropertyValueStr(ctx,mouse,"inside",JS_NewBool(ctx,x>=0 && y>=0 && x<width && y<height),JS_PROP_C_W_E)<0) goto done;
    JSValue args[] = {s->pen,JS_NewFloat64(ctx,seconds),JS_NewFloat64(ctx,delta),
                      JS_NewFloat64(ctx,width),JS_NewFloat64(ctx,height),p,s->data,mouse};
    JSValue ret = JS_Call(ctx,s->draw,JS_UNDEFINED,8,args);
    if (JS_IsException(ret)) goto done;
    JS_FreeValue(ctx,ret);
    if (s->failed || interrupt(s->rt,s)) goto done;
    *commands = s->items;
    result = s->count;
done:
    JS_FreeValue(ctx,p);
    JS_FreeValue(ctx,mouse);
    if (result < 0) report(s,err,cap);
    else message(err,cap,"");
    return result;
}
