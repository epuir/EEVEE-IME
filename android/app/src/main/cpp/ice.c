// Ice trial, private to the short-lived Shizuku renderer. A read-only snapshot moves
// the decoration's canvas. Never read the input event queue, keys or gestures.
#include <jni.h>
#include <fcntl.h>
#include <linux/input.h>
#include <stdio.h>
#include <string.h>
#include <sys/ioctl.h>
#include <time.h>
#include <unistd.h>

#define ICE(name) Java_ime_eevee_IceRenderer_##name
#define MAX_CONTACTS 32
static int panel = -1, slots, held;
static struct input_absinfo horizontal, vertical;
static time_t expires;
static jmethodID translate;

static time_t seconds(void) {
    struct timespec ts;
    clock_gettime(CLOCK_BOOTTIME, &ts);
    return ts.tv_sec;
}

static int direct_screen(int fd) {
    unsigned int props = 0;
    if (ioctl(fd, EVIOCGPROP(sizeof(props)), &props) < 0) return 0;
    if (props & (1u << INPUT_PROP_POINTER)) return 0;
    if (props & (1u << INPUT_PROP_DIRECT)) return 1;
    // The stock Android emulator declares its primary touchscreen in an IDC.
    char name[96] = {0};
    return ioctl(fd, EVIOCGNAME(sizeof(name) - 1), name) > 0 &&
           strcmp(name, "virtio_input_multi_touch_1") == 0;
}

JNIEXPORT jint JNICALL ICE(prepareIce)(JNIEnv *env, jclass type) {
    (void)type;
    if (getuid() != 2000 || expires) return 1;
    expires = seconds() + 61;
    jclass matrix = (*env)->FindClass(env, "android/graphics/Matrix");
    if (!matrix || !(translate = (*env)->GetMethodID(env, matrix, "setTranslate", "(FF)V"))) return 1;
    int supported = 0;
    for (int i = 0; i < 64; ++i) {
        char path[40];
        snprintf(path, sizeof(path), "/dev/input/event%d", i);
        int fd = open(path, O_RDONLY | O_CLOEXEC | O_NONBLOCK | O_NOFOLLOW);
        if (fd < 0) continue;
        struct input_absinfo slot;
        if (direct_screen(fd) && !ioctl(fd, EVIOCGABS(ABS_MT_SLOT), &slot)
                && slot.minimum == 0 && slot.maximum >= 0 && slot.maximum < MAX_CONTACTS
                && !ioctl(fd, EVIOCGABS(ABS_MT_POSITION_X), &horizontal)
                && !ioctl(fd, EVIOCGABS(ABS_MT_POSITION_Y), &vertical)
                && horizontal.maximum > horizontal.minimum && vertical.maximum > vertical.minimum) {
            int probe[2] = { ABS_MT_TRACKING_ID, 0 };
            supported = 1;
            if (ioctl(fd, EVIOCGMTSLOTS(sizeof(probe)), probe) == 0) {
                slots = slot.maximum + 1;
                panel = fd;
                return 0;
            }
        }
        close(fd);
    }
    return supported ? 3 : 2;
}

// Keep positioning in this process. No getter, trace, event buffer or coordinate IPC.
// 0 idle, 1 new ice, 2 still visible, negative means stop the trial.
JNIEXPORT jint JNICALL ICE(positionIce)(JNIEnv *env, jclass type, jobject matrix, jint width,
        jint height, jint rotation, jint left, jint top) {
    (void)type;
    if (panel < 0 || seconds() >= expires || !matrix) return -1;
    int ids[MAX_CONTACTS + 1] = { ABS_MT_TRACKING_ID };
    if (ioctl(panel, EVIOCGMTSLOTS((slots + 1) * sizeof(int)), ids) != 0) return -1;
    // Ignore multi-touch. Only the primary contact can place the ice texture.
    if (ids[1] < 0) return held = 0;
    for (int i = 2; i <= slots; ++i) if (ids[i] >= 0) return held = 0;
    int a[2] = { ABS_MT_POSITION_X, 0 }, b[2] = { ABS_MT_POSITION_Y, 0 };
    if (ioctl(panel, EVIOCGMTSLOTS(sizeof(a)), a) || ioctl(panel, EVIOCGMTSLOTS(sizeof(b)), b)) return -1;
    float u = (a[1] - (float)horizontal.minimum) / (horizontal.maximum - (float)horizontal.minimum);
    float v = (b[1] - (float)vertical.minimum) / (vertical.maximum - (float)vertical.minimum);
    if (!(u >= 0 && u <= 1 && v >= 0 && v <= 1)) return held = 0;
    float x = rotation == 1 ? v : rotation == 2 ? 1 - u : rotation == 3 ? 1 - v : u;
    float y = rotation == 1 ? 1 - u : rotation == 2 ? 1 - v : rotation == 3 ? u : v;
    (*env)->CallVoidMethod(env, matrix, translate, x * (width - 1) - left, y * (height - 1) - top);
    int phase = held ? 2 : 1;
    held = 1;
    return phase;
}

JNIEXPORT void JNICALL ICE(closeIce)(JNIEnv *env, jclass type) {
    (void)env; (void)type;
    if (panel >= 0) close(panel);
    panel = -1;
    held = 0;
}
