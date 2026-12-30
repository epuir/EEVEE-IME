"""Rebuild both bundled Mac players with Zig 0.14.1 (python -m pip install ziglang==0.14.1).

Run ../Free/build.py first to build the embedded runtimes in tmp/free32.
Only needed by maintainers changing this template. Never compile a user's script.
No Apple SDK files or framework implementations are distributed.
"""
import hashlib
from pathlib import Path
import struct
import subprocess
import sys
import tempfile

ROOT = Path(__file__).resolve().parent
FREE = ROOT.parents[2] / "tmp" / "free32"
ZIG = [sys.executable, "-m", "ziglang"]
ARCHS = [("aarch64", 0x0100000C, 0), ("x86_64", 0x01000007, 3)]


def stub(folder, name, path, classes, symbols=""):
    # Import declarations for the fixed external references used by this player.
    names = symbols.split()
    for cls in classes.split():
        names.extend(["_OBJC_CLASS_$_" + cls, "_OBJC_METACLASS_$_" + cls])
    text = """--- !tapi-tbd
tbd-version: 4
targets: [ x86_64-macos, arm64-macos ]
install-name: '%s'
exports:
  - targets: [ x86_64-macos, arm64-macos ]
    symbols: [ %s ]
...
""" % (path, ", ".join(names))
    (folder / ("lib" + name + ".tbd")).write_text(text, encoding="ascii", newline="\n")


def build(out, name):
    stub(out, "objc", "/usr/lib/libobjc.A.dylib", "NSObject", """
         __objc_empty_cache _objc_alloc _objc_autoreleasePoolPop _objc_autoreleasePoolPush
         _objc_autoreleaseReturnValue _objc_msgSend _objc_msgSendSuper2 _objc_msgSend_stret
         _objc_release _objc_retain _objc_retainAutoreleasedReturnValue _objc_storeStrong
         _objc_unsafeClaimAutoreleasedReturnValue""")
    frameworks = "/System/Library/Frameworks/"
    stub(out, "CoreFoundation", frameworks+"CoreFoundation.framework/Versions/A/CoreFoundation",
         "", "___CFConstantStringClassReference")
    stub(out, "Foundation", frameworks+"Foundation.framework/Versions/C/Foundation",
         "NSBundle NSDictionary NSMutableArray NSString NSURL NSArray NSNumber NSDate NSDateFormatter "
         "NSLocale NSProcessInfo NSRunLoop NSTimer", "_NSRunLoopCommonModes")
    stub(out, "AppKit", frameworks+"AppKit.framework/Versions/C/AppKit", """
         NSAppearance NSApplication NSBezierPath NSButton NSColor NSColorSpace NSColorWell
         NSFont NSImage NSImageView NSMenu NSPanel NSPopUpButton NSScreen NSSlider NSTextField
         NSView NSWindow NSWorkspace NSScrollView NSEvent NSGradient NSGraphicsContext""",
         "_NSRectFillUsingOperation _NSForegroundColorAttributeName _NSFontAttributeName")
    fat = bytearray(struct.pack(">II", 0xCAFEBABE, len(ARCHS)) + bytes(20*len(ARCHS)))
    for i, (arch, cpu, subtype) in enumerate(ARCHS):
        libraries = []
        if name == "Scene":
            lib = FREE / ("libFree-" + ("arm64" if arch == "aarch64" else arch) + ".a")
            if not lib.is_file():
                raise SystemExit(f"Missing {lib}. Run src/Standalone/Free/build.py first.")
            libraries.append(str(lib))
        subprocess.run(ZIG + [
            "cc", "-target", arch+"-macos.13.0", "-fobjc-arc", "-fobjc-runtime=macosx-13.0",
            "-Oz", "-s", "-Wall", "-Werror", str(ROOT/(name+".m")), *libraries, "-L.",
            "-lAppKit", "-lFoundation", "-lCoreFoundation", "-lobjc", "-o", name
        ], cwd=out, check=True)
        part = (out/name).read_bytes()
        if struct.unpack_from("<IIII", part) != (0xFEEDFACF, cpu, subtype, 2):
            raise ValueError("Invalid executable header for " + arch)
        fat.extend(bytes(-len(fat) % 16384))
        struct.pack_into(">IIIII", fat, 8+20*i, cpu, subtype, len(fat), len(part), 14)
        fat.extend(part)
    return fat


if __name__ == "__main__":
    if subprocess.check_output(ZIG+["version"], text=True).strip() != "0.14.1":
        raise SystemExit("Use ziglang==0.14.1")
    for name in ("EyeComfort", "Scene"):
        with tempfile.TemporaryDirectory() as work:
            binary = build(Path(work), name)
        target = ROOT/(name+".universal")
        if not target.exists() or target.read_bytes() != binary:
            if "--check" in sys.argv:
                raise SystemExit(name+" differs from bundled template. Rebuild and review the binary.")
            target.write_bytes(binary)
        print(target.name, len(binary), hashlib.sha256(binary).hexdigest())
