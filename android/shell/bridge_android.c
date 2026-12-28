#include <jni.h>
#include "_cgo_export.h"

JNIEXPORT jbyteArray JNICALL Java_ime_eevee_ScriptService_shell(
        JNIEnv *env, jclass cls, jbyteArray code, jbyteArray stdin_text) {
    jbyte *script = (*env)->GetByteArrayElements(env, code, NULL);
    if (!script) return NULL;
    jbyte *input = (*env)->GetByteArrayElements(env, stdin_text, NULL);
    if (!input) {
        (*env)->ReleaseByteArrayElements(env, code, script, JNI_ABORT);
        return NULL;
    }
    int size = 0;
    void *output = RunScript(script, (*env)->GetArrayLength(env, code),
                             input, (*env)->GetArrayLength(env, stdin_text), &size);
    (*env)->ReleaseByteArrayElements(env, code, script, JNI_ABORT);
    (*env)->ReleaseByteArrayElements(env, stdin_text, input, JNI_ABORT);
    jbyteArray answer = (*env)->NewByteArray(env, size);
    if (answer) (*env)->SetByteArrayRegion(env, answer, 0, size, output);
    free(output);
    return answer;
}
