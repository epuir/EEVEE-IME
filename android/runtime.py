"""Cross-compile JNI code and pack the official CPython runtime, never user scripts."""
import hashlib
from pathlib import Path
import os
import platform
import shutil
import subprocess
import sys
import tarfile
import urllib.request

ROOT = Path(__file__).resolve().parent
CPP = ROOT / "app/src/main/cpp"
PINYIN = ROOT.parent / "portable/pinyin"
VERSION = "3.14.11"
# https://www.python.org/downloads/release/python-31411/
TARGETS = {
    "arm64-v8a": ("aarch64-linux-android", "7d4ee7897a964d7045a4f0938d19491583a5e747165d69ad25dfa038189e8ab4"),
    "x86_64": ("x86_64-linux-android", "01b813a6500a0408a5294883dec293ccd8aff1c8a906e4701aa097176c4b0cd0"),
}
CACHE = Path(os.environ.get("EEVEE_PYTHON_CACHE", ROOT / "build/downloads"))


def archive(triple, digest):
    CACHE.mkdir(parents=True, exist_ok=True)
    filename = f"python-{VERSION}-{triple}.tar.gz"
    path = CACHE / filename
    if not path.exists():
        url = f"https://www.python.org/ftp/python/{VERSION}/{filename}"
        print("Fetching", url, flush=True)
        pending = path.with_suffix(".part")
        with urllib.request.urlopen(url, timeout=90) as response, pending.open("wb") as dst:
            shutil.copyfileobj(response, dst)
        if hashlib.sha256(pending.read_bytes()).hexdigest() != digest:
            sys.exit(f"CPython download failed SHA-256 verification: {url}")
        pending.replace(path)
    if hashlib.sha256(path.read_bytes()).hexdigest() != digest:
        sys.exit(f"CPython download failed SHA-256 verification. Remove {path} and retry.")
    return path


def stage(archive_path, headers, libs, stdlib):
    with tarfile.open(archive_path, 'r|gz') as tar:
        for item in tar:
            if not item.isfile():
                continue
            name = item.name.removeprefix("./prefix/")
            path = Path(name)
            if path.is_absolute() or ".." in path.parts:
                raise ValueError(name)
            if name.startswith("include/python3.14/"):
                dest = headers / path.relative_to("include/python3.14")
            elif name in ("lib/libpython3.14.so", "lib/libsqlite3_python.so"):
                dest = libs / path.name
            elif name.startswith("lib/python3.14/lib-dynload/") and name.endswith(".so"):
                module = path.name.split(".")[0]
                if module.startswith(("_test", "xx", "_xx")) or module in {
                    "_ctypes", "_ctypes_test", "_ssl", "_hashlib", "_hmac", "_remote_debugging",
                }:
                    continue
                # Android extracts only libraries named lib*.so. The bootstrap
                # maps these back to the original CPython extension names.
                dest = libs / f"libpy_{module}.so"
            elif stdlib and name.startswith("lib/python3.14/") and path.suffix in (".py", ".txt"):
                rel = path.relative_to("lib/python3.14")
                if rel.parts[0] in ("test", "idlelib", "tkinter", "ensurepip", "turtledemo"):
                    continue
                if rel.name.startswith("_sysconfigdata_"):
                    continue
                dest = stdlib / rel
            else:
                continue
            dest.parent.mkdir(parents=True, exist_ok=True)
            with dest.open("wb") as dst:
                shutil.copyfileobj(tar.extractfile(item), dst)


def build(ndk, output, abis):
    host = {"Windows": "windows", "Darwin": "darwin", "Linux": "linux"}[platform.system()]
    tools = ndk / f"toolchains/llvm/prebuilt/{host}-x86_64/bin"
    suffix = ".exe" if host == "windows" else ""
    stdlib = output / "assets/python"
    if output.resolve() != (ROOT / "app/build/generated/eevee").resolve():
        raise ValueError("Unexpected build output location")
    for directory in (output / "jniLibs", stdlib):
        if directory.exists():
            shutil.rmtree(directory)
    for i, abi in enumerate(abis):
        triple, sha = TARGETS[abi]
        libs = output / "jniLibs" / abi
        headers = output / "headers" / abi
        stage(archive(triple, sha), headers, libs, stdlib if i == 0 else None)
        common = ["--target=" + triple + "26", "-shared", "-fPIC", "-O2", "-fvisibility=hidden",
                  "-Wl,--no-undefined,-z,max-page-size=16384,-z,relro,-z,now", "-Wl,-s"]
        subprocess.run([tools / ("clang++" + suffix), *common, "-std=c++17", "-static-libstdc++",
                        "-I", PINYIN, PINYIN / "Engine.cpp", CPP / "pinyin.cpp",
                        "-o", libs / "libeeveepinyin.so"], check=True)
        subprocess.run([tools / ("clang" + suffix), *common, "-I", headers,
                        CPP / "python.c", "-L", libs, "-lpython3.14",
                        "-o", libs / "libeeveepython.so"], check=True)
        subprocess.run([tools / ("clang" + suffix), *common, "-Wall", "-Wextra", "-Werror",
                        CPP / "ice.c", "-o", libs / "libeeveeice.so"], check=True)
        goarch = {"arm64-v8a": "arm64", "x86_64": "amd64"}[abi]
        cc = f'"{(tools / ("clang" + suffix)).as_posix()}" --target={triple}26'
        env = dict(os.environ, GOOS="android", GOARCH=goarch, CGO_ENABLED="1", CC=cc)
        subprocess.run(["go", "build", "-trimpath", "-buildmode=c-shared",
                        "-ldflags=-s -w -extldflags=-Wl,-z,max-page-size=16384",
                        "-o", libs / "libeeveeshell.so", "."], cwd=ROOT / "shell", env=env, check=True)
        print(f"Built offline keyboard, Shell and Python {VERSION} for {abi}", flush=True)
    shutil.copyfile(ROOT / "bootstrap.py", stdlib / "eevee_bootstrap.py")
    notices = stdlib / "licenses"
    notices.mkdir(exist_ok=True)
    goroot = subprocess.check_output(["go", "env", "GOROOT"], text=True).strip()
    shutil.copyfile(Path(goroot) / "LICENSE", notices / "go.txt")
    for package in ("mvdan.cc/sh/v3", "golang.org/x/sys", "golang.org/x/term"):
        path = subprocess.check_output(["go", "list", "-m", "-f", "{{.Dir}}", package],
                                       cwd=ROOT / "shell", text=True).strip()
        shutil.copyfile(Path(path) / "LICENSE", notices / (package.replace("/", "-") + ".txt"))


if __name__ == "__main__":
    build(Path(sys.argv[1]), Path(sys.argv[2]), sys.argv[3].split(","))
