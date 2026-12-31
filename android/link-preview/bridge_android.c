#include <jni.h>
#include <stdlib.h>
#include "_cgo_export.h"

// Both the IPv4 list and the loopback URL are ASCII.
JNIEXPORT jstring JNICALL Java_ime_eevee_linkpreview_LinkActivity_openPanel(
        JNIEnv *env, jclass cls, jlong id, jstring addresses, jboolean guest) {
    const char *ips = (*env)->GetStringUTFChars(env, addresses, NULL);
    if (!ips) return NULL;
    char *url = OpenPanel(id, (char *)ips, guest);
    (*env)->ReleaseStringUTFChars(env, addresses, ips);
    if (!url) return NULL;
    jstring result = (*env)->NewStringUTF(env, url);
    free(url);
    return result;
}

JNIEXPORT void JNICALL Java_ime_eevee_linkpreview_LinkActivity_waitPanel(
        JNIEnv *env, jclass cls, jlong id) {
    WaitPanel(id);
}

JNIEXPORT void JNICALL Java_ime_eevee_linkpreview_LinkActivity_closePanel(
        JNIEnv *env, jclass cls, jlong id) {
    ClosePanel(id);
}
