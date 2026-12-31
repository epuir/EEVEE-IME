"""Build QuickJS for event expressions. Do not compile the shell or the OS/IO module."""
from concurrent.futures import ThreadPoolExecutor
import hashlib
import os
from pathlib import Path
import platform
import shutil
import subprocess
import sys
import tarfile
import tempfile
import urllib.request

ROOT = Path(__file__).resolve().parent
CACHE = Path(os.environ.get("EEVEE_QUICKJS_CACHE", ROOT / "build/downloads/quickjs"))
VERSION = "2026-06-04"
PACKAGE = "quickjs-" + VERSION
URL = f"https://bellard.org/quickjs/{PACKAGE}.tar.xz"
DIGEST = "b376e839b322978313d929fd20663b11ba58b75df5a46c126dd19ea2fa70ad2a"
TARGETS = {"arm64-v8a": "aarch64-linux-android26", "x86_64": "x86_64-linux-android26"}
SOURCES = ["quickjs.c", "dtoa.c", "libregexp.c", "libunicode.c", "cutils.c"]
HEADERS = ["quickjs.h", "quickjs-atom.h", "quickjs-opcode.h", "list.h", "dtoa.h", "cutils.h",
           "libregexp.h", "libregexp-opcode.h", "libunicode.h", "libunicode-table.h"]


def archive():
    CACHE.mkdir(parents=True, exist_ok=True)
    path = CACHE / f"{PACKAGE}.tar.xz"
    pending = path if path.is_file() else path.with_suffix(".part")
    if pending != path:
        with urllib.request.urlopen(URL, timeout=120) as response, pending.open("wb") as output:
            shutil.copyfileobj(response, output)
    if hashlib.sha256(pending.read_bytes()).hexdigest() != DIGEST:
        raise ValueError(f"QuickJS SHA-256 mismatch in {pending}. Remove the damaged download and retry.")
    if pending != path:
        pending.replace(path)
    return path


def build(output, ndk, abis):
    host = {"Windows": "windows", "Darwin": "darwin", "Linux": "linux"}[platform.system()]
    tools = ndk / f"toolchains/llvm/prebuilt/{host}-x86_64/bin"
    clang = tools / ("clang.exe" if host == "windows" else "clang")
    if not abis or not set(abis) <= TARGETS.keys():
        raise ValueError(f"Unsupported ABI list {abis}")
    with tempfile.TemporaryDirectory(prefix="eevee-quickjs-") as temp:
        src = Path(temp)
        notices = set()
        with tarfile.open(archive(), "r:xz") as tar:
            for name in SOURCES + HEADERS:
                data = tar.extractfile(f"{PACKAGE}/{name}").read()
                (src / name).write_bytes(data)
                for line in data.splitlines()[:25]:
                    if line.startswith(b" * Copyright"):
                        notices.add(line[3:])
            license_text = tar.extractfile(f"{PACKAGE}/LICENSE").read()
        licenses = output / "assets/licenses"
        licenses.mkdir(parents=True, exist_ok=True)
        (licenses / "quickjs.txt").write_bytes(URL.encode() + b"\n" + b"\n".join(sorted(notices))
                                               + b"\n\n" + license_text)

        def compile_abi(abi):
            libs = output / "jniLibs" / abi
            libs.mkdir(parents=True, exist_ok=True)
            subprocess.run([clang, "--target=" + TARGETS[abi], "-std=gnu11", "-shared", "-fPIC", "-O2",
                            "-fvisibility=hidden", "-fstack-protector-strong", "-D_FORTIFY_SOURCE=2",
                            "-D_GNU_SOURCE", f'-DCONFIG_VERSION="{VERSION}"', "-DNDEBUG",
                            "-I", src, ROOT / "automationjs.c", *(src / file for file in SOURCES),
                            "-lm", "-Wl,--no-undefined,-z,max-page-size=16384,-z,relro,-z,now", "-Wl,-s",
                            "-o", libs / "libeeveeautomation.so"], check=True)

        with ThreadPoolExecutor(max_workers=2) as workers:
            list(workers.map(compile_abi, sorted(set(abis))))
        for abi in TARGETS.keys() - set(abis):
            (output / "jniLibs" / abi / "libeeveeautomation.so").unlink(missing_ok=True)


if __name__ == "__main__":
    build(Path(sys.argv[1]), Path(sys.argv[2]), sys.argv[3].split(","))
