/* One invocation, one fresh QuickJS runtime. No native JS functions, module
 * loader, job queue pump, filesystem, sockets, timers or Android bindings. */
#include <jni.h>
#include <stdlib.h>
#include <stdint.h>
#include <time.h>
#include "quickjs.h"

#define INPUT_LIMIT  (512 * 1024)
#define OUTPUT_LIMIT (64 * 1024)
#define HEAP_LIMIT   (8 * 1024 * 1024)
#define STACK_LIMIT  (192 * 1024)
#define BUDGET_NS    INT64_C(100000000)

static int64_t now_ns(void) {
    struct timespec ts;
    if (clock_gettime(CLOCK_MONOTONIC, &ts)) return -1;
    return (int64_t)ts.tv_sec * INT64_C(1000000000) + ts.tv_nsec;
}

static int expired(JSRuntime *rt, void *opaque) {
    (void)rt;
    int64_t now = now_ns();
    return now < 0 || now >= *(const int64_t *)opaque;
}

static jbyteArray fail(JNIEnv *env, const char *message) {
    if (!(*env)->ExceptionCheck(env)) {
        jclass exception = (*env)->FindClass(env, "java/io/IOException");
        if (exception) (*env)->ThrowNew(env, exception, message);
    }
    return NULL;
}

JNIEXPORT jbyteArray JNICALL
Java_ime_eevee_AutomationJs_execute(JNIEnv *env, jclass type, jbyteArray input) {
    (void)type;
    jsize size = input ? (*env)->GetArrayLength(env, input) : 0;
    if (size <= 0 || size > INPUT_LIMIT) return fail(env, "自动化代码为空或过长");
    char *src = malloc((size_t)size + 1);
    if (!src) return fail(env, "自动化引擎内存不足");
    (*env)->GetByteArrayRegion(env, input, 0, size, (jbyte *)src);
    if ((*env)->ExceptionCheck(env)) {
        free(src);
        return NULL;
    }
    /* JS_Eval requires a sentinel even when input_len is explicit. */
    src[size] = '\0';

    JSRuntime *rt = JS_NewRuntime();
    JSContext *ctx = NULL;
    JSValue result = JS_UNDEFINED;
    jbyteArray output = NULL;
    const char *error = "自动化引擎初始化失败";
    if (!rt) goto done;
    JS_SetMemoryLimit(rt, HEAP_LIMIT);
    JS_SetMaxStackSize(rt, STACK_LIMIT);
    JS_SetCanBlock(rt, 0);
    ctx = JS_NewContext(rt);
    if (!ctx) goto done;

    int64_t deadline = now_ns() + BUDGET_NS;
    JS_SetInterruptHandler(rt, expired, &deadline);
    JSValue script = JS_Eval(ctx, src, (size_t)size, "automation.js",
                             JS_EVAL_TYPE_GLOBAL | JS_EVAL_FLAG_STRICT | JS_EVAL_FLAG_COMPILE_ONLY);
    /* Never stringify thrown objects: a guest can implement its own getters. */
    if (JS_IsException(script)) {
        error = "自动化代码无法编译，请检查语法和代码长度";
    } else {
        result = JS_EvalFunction(ctx, script); /* consumes script */
        if (JS_IsException(result)) {
            error = "自动化代码运行异常或超过内存限制";
        } else if (!JS_IsString(result)) {
            error = "自动化代码需要同步返回 JSON 字符串";
        } else {
            size_t length;
            const char *value = JS_ToCStringLen(ctx, &length, result);
            if (!value) error = "自动化引擎内存不足";
            else {
                if (length > OUTPUT_LIMIT) error = "自动化结果超过 64 KiB";
                else {
                    output = (*env)->NewByteArray(env, (jsize)length);
                    if (output && length)
                        (*env)->SetByteArrayRegion(env, output, 0, (jsize)length, (const jbyte *)value);
                }
                JS_FreeCString(ctx, value);
            }
        }
    }
    if (expired(rt, &deadline)) {
        output = NULL;
        error = "自动化代码运行超时";
    }
done:
    if (ctx) {
        JS_FreeValue(ctx, result);
        JS_FreeContext(ctx);
    }
    if (rt) JS_FreeRuntime(rt);
    free(src);
    return output ? output : fail(env, error);
}

/* Project preflight is deliberately compile-only. No JS_EvalFunction, JS jobs,
 * loaded modules or user callbacks, even for a syntactically valid program. */
JNIEXPORT jint JNICALL
Java_ime_eevee_ProjectSyntax_compile(JNIEnv *env, jclass type, jbyteArray input) {
    (void)type;
    jsize n = (*env)->GetArrayLength(env, input);
    if (n < 1 || n > 1024 * 1024) return -1;
    char *src = malloc((size_t)n + 1);
    if (!src) return -1;
    (*env)->GetByteArrayRegion(env,input,0,n,(jbyte *)src);
    src[n] = 0;
    int status = -1;
    JSRuntime *rt = (*env)->ExceptionCheck(env) ? NULL : JS_NewRuntime();
    if (rt) {
        JS_SetMemoryLimit(rt, 24 * 1024 * 1024);
        JS_SetMaxStackSize(rt, STACK_LIMIT);
        JS_SetCanBlock(rt, 0);
        JSContext *ctx = JS_NewContext(rt);
        if (ctx) {
            int64_t deadline = now_ns() + 5 * BUDGET_NS;
            JS_SetInterruptHandler(rt, expired, &deadline);
            JSValue compiled = JS_Eval(ctx,src,(size_t)n,"project.js",JS_EVAL_TYPE_GLOBAL | JS_EVAL_FLAG_COMPILE_ONLY);
            if (JS_IsException(compiled)) {
                JSValue err = JS_GetException(ctx);
                JSValue line = JS_GetPropertyStr(ctx,err,"lineNumber");
                int32_t at = 0;
                if (JS_IsNumber(line)) JS_ToInt32(ctx,&at,line);
                status = at > 0 ? at : 0;
                JS_FreeValue(ctx,line);
                JS_FreeValue(ctx,err);
            } else {
                JS_FreeValue(ctx,compiled);
                status = -2;
            }
            JS_FreeContext(ctx);
        }
        JS_FreeRuntime(rt);
    }
    free(src);
    return status;
}
