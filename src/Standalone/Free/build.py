"""Build the shared QuickJS scene runtime using Python >=3.11, ziglang==0.14.1.

The native player contains no quickjs-libc, CLI, module loader or system bindings.
This maintainer step is separate from the offline Windows build and task export.
"""
from concurrent.futures import ThreadPoolExecutor
import hashlib
from pathlib import Path
import struct
import subprocess
import sys
import tarfile
import urllib.request

HERE = Path(__file__).resolve().parent
OUT = HERE.parents[2] / "tmp" / "free32"
VERSION = "2026-06-04"
SRC = OUT / ("quickjs-" + VERSION)
SHA = "b376e839b322978313d929fd20663b11ba58b75df5a46c126dd19ea2fa70ad2a"
ZIG = [sys.executable, "-m", "ziglang"]
CORE = ("quickjs", "dtoa", "libregexp", "libunicode", "cutils")
TARGETS = {"win": "x86_64-windows-gnu", "arm64": "aarch64-macos.13.0", "x86_64": "x86_64-macos.13.0"}


def source():
    OUT.mkdir(exist_ok=True, parents=True)
    archive = OUT / (SRC.name + ".tar.xz")
    if not archive.exists():
        urllib.request.urlretrieve("https://bellard.org/quickjs/" + archive.name, archive)
    if hashlib.sha256(archive.read_bytes()).hexdigest() != SHA:
        raise ValueError("Unexpected QuickJS release digest")
    with tarfile.open(archive) as tar:
        for item in tar:
            name = Path(item.name)
            if name.parent == Path(SRC.name) and item.isfile() and (name.suffix in (".h", ".c") or name.name == "LICENSE"):
                dest = SRC / name.name
                dest.parent.mkdir(exist_ok=True)
                data = tar.extractfile(item).read()
                if name.name == "quickjs.c":
                    # No native shared-memory wait/notify or Atomics on the UI thread.
                    data = data.replace(b"#define CONFIG_ATOMICS\n", b"/* no CONFIG_ATOMICS */\n")
                if not dest.exists() or dest.read_bytes() != data:
                    dest.write_bytes(data)
    if (SRC / "LICENSE").read_text() != (HERE / "QuickJS-LICENSE.txt").read_text():
        raise ValueError("Unexpected QuickJS license")


def obj(platform, unit):
    dest = OUT / (unit + "-" + platform + ".o")
    src = HERE / "ee.c" if unit == "ee" else SRC / (unit + ".c")
    flags = ["-target", TARGETS[platform], "-O2", "-g0", "-std=gnu11", "-fno-ident",
             "-D_GNU_SOURCE", "-DNDEBUG", '-DCONFIG_VERSION="' + VERSION + '"', "-I" + str(SRC)]
    if platform == "win":
        flags += ["-include", "malloc.h"]
    if unit == "ee":
        flags += ["-Wall", "-Werror", "-Wno-unused-parameter"]
    sources = [src, Path(__file__), *SRC.glob("*.h")]
    if unit == "ee":
        sources.extend(HERE.glob("*.h"))
    if not dest.exists() or any(f.stat().st_mtime > dest.stat().st_mtime for f in sources):
        subprocess.run(ZIG + ["cc", *flags, "-c", str(src), "-o", str(dest)], cwd=OUT, check=True)
    return dest


def link(platform):
    objects = [str(OUT / (unit + "-" + platform + ".o")) for unit in (*CORE, "ee")]
    if platform == "win":
        dest = OUT / "EEVEEFree.dll"
        subprocess.run(ZIG + ["cc", "-target", TARGETS[platform], "-shared", "-s",
                              *objects, "-o", dest.name], cwd=OUT, check=True)
        # The MinGW linker stamps the COFF header with wall time. Normalize
        # only that field before comparing the unsigned build byte for byte.
        data = bytearray(dest.read_bytes())
        pe = struct.unpack_from("<I", data, 60)[0]
        if data[pe:pe+4] != b"PE\0\0":
            raise ValueError("Invalid PE header")
        struct.pack_into("<I", data, pe + 8, 0)
        dest.write_bytes(data)
        target = HERE / "Free.x64.bin"
        if not target.exists() or target.read_bytes() != dest.read_bytes():
            if "--check" in sys.argv:
                raise ValueError("Windows runtime differs from the bundled binary")
            target.write_bytes(dest.read_bytes())
    else:
        dest = OUT / ("libFree-" + platform + ".a")
        subprocess.run(ZIG + ["ar", "rcsD", str(dest), *objects], cwd=OUT, check=True)
    print(dest.name, dest.stat().st_size, hashlib.sha256(dest.read_bytes()).hexdigest())


if __name__ == "__main__":
    if subprocess.check_output(ZIG + ["version"], text=True).strip() != "0.14.1":
        raise SystemExit("Use ziglang==0.14.1")
    source()
    with ThreadPoolExecutor(max_workers=4) as pool:
        objs = CORE if "--core" in sys.argv else (*CORE, "ee")
        jobs = [pool.submit(obj, platform, unit) for unit in objs for platform in TARGETS]
        for job in jobs:
            job.result()
    if "--core" not in sys.argv:
        for platform in ("arm64", "x86_64", "win"):
            link(platform)
