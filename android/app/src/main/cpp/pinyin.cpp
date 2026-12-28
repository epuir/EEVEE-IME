#include "Engine.hpp"
#include <jni.h>

// Published once by Pinyin.prepare(), then used read-only on the IME thread.
static eevee::Engine dictionary;

extern "C" JNIEXPORT jboolean JNICALL
Java_ime_eevee_Pinyin_load(JNIEnv* env, jclass, jstring directory) {
    const char* path = env->GetStringUTFChars(directory, nullptr);
    if (!path) return JNI_FALSE;
    bool ok = dictionary.load(path);
    env->ReleaseStringUTFChars(directory, path);
    return ok;
}

extern "C" JNIEXPORT jbyteArray JNICALL
Java_ime_eevee_Pinyin_lookup(JNIEnv* env, jclass, jstring spelling) {
    const char* keys = env->GetStringUTFChars(spelling, nullptr);
    if (!keys) return nullptr;
    auto words = dictionary.lookup(keys, 24);
    env->ReleaseStringUTFChars(spelling, keys);
    if (words.empty()) return nullptr;

    // Dictionary fields are UTF-8, not JNI Modified UTF-8. Pass the candidates
    // in one buffer to preserve supplementary characters and their ranking.
    std::string bytes;
    for (const auto& word : words) {
        if (!bytes.empty()) bytes += '\n';
        bytes += word;
    }
    auto size = static_cast<jsize>(bytes.size());
    auto result = env->NewByteArray(size);
    if (result) env->SetByteArrayRegion(result, 0, size, reinterpret_cast<const jbyte*>(bytes.data()));
    return result;
}
