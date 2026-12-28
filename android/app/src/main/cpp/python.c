#include <Python.h>
#include <jni.h>

// Invoked only in the disposable isolated service. Read modules directly from
// the signed APK, so no writable private directory or downloaded code is needed.
static PyObject *decode(JNIEnv *env, jbyteArray value) {
    jsize len = (*env)->GetArrayLength(env, value);
    jbyte *bytes = (*env)->GetByteArrayElements(env, value, NULL);
    if (!bytes) return NULL;
    PyObject *result = PyUnicode_DecodeUTF8((const char *)bytes, len, "strict");
    (*env)->ReleaseByteArrayElements(env, value, bytes, JNI_ABORT);
    return result;
}

JNIEXPORT jbyteArray JNICALL Java_ime_eevee_ScriptService_python(
        JNIEnv *env, jclass cls, jstring modules, jstring libdir, jbyteArray script, jbyteArray input) {
    PyConfig config;
    PyConfig_InitIsolatedConfig(&config);
    config.site_import = 0;
    config.write_bytecode = 0;
    config.module_search_paths_set = 1;
    const char *path = (*env)->GetStringUTFChars(env, modules, NULL);
    if (!path) return NULL;
    wchar_t *wide = Py_DecodeLocale(path, NULL);
    (*env)->ReleaseStringUTFChars(env, modules, path);
    if (!wide) return NULL;
    PyStatus result = PyWideStringList_Append(&config.module_search_paths, wide);
    PyMem_RawFree(wide);
    if (!PyStatus_Exception(result)) result = Py_InitializeFromConfig(&config);
    PyConfig_Clear(&config);
    if (PyStatus_Exception(result)) {
        (*env)->ThrowNew(env, (*env)->FindClass(env, "java/lang/IllegalStateException"),
                         result.err_msg ? result.err_msg : "Python initialization failed");
        return NULL;
    }
    const char *lib = (*env)->GetStringUTFChars(env, libdir, NULL);
    if (!lib) return NULL;
    PyObject *folder = PyUnicode_FromString(lib);
    (*env)->ReleaseStringUTFChars(env, libdir, lib);
    if (!folder || PySys_SetObject("_libdir", folder)) return NULL;
    PyObject *module = PyImport_ImportModule("eevee_bootstrap");
    PyObject *code = decode(env, script);
    PyObject *stdin_text = decode(env, input);
    PyObject *reply = module && code && stdin_text ?
        PyObject_CallMethod(module, "run", "OO", code, stdin_text) : NULL;
    if (!reply || !PyBytes_Check(reply)) {
        PyObject *ex = PyErr_GetRaisedException();
        PyObject *text = ex ? PyObject_Str(ex) : NULL;
        const char *message = text ? PyUnicode_AsUTF8(text) : NULL;
        (*env)->ThrowNew(env, (*env)->FindClass(env, "java/lang/IllegalStateException"),
                         message ? message : "Python startup failed");
        return NULL;
    }
    Py_ssize_t length = PyBytes_Size(reply);
    if (length < 0 || length > 140000) return NULL;
    jbyteArray answer = (*env)->NewByteArray(env, (jsize)length);
    if (answer) (*env)->SetByteArrayRegion(env, answer, 0, (jsize)length,
                                         (const jbyte *)PyBytes_AsString(reply));
    // No Python state is reused: the worker process terminates with this job.
    return answer;
}
