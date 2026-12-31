"""Build the two-ABI preview independently of Gradle and the keyboard app."""
import os
from pathlib import Path
import platform
import shutil
import subprocess
import tempfile
import zipfile

ROOT = Path(__file__).resolve().parent
BUILD = ROOT / "build"
ABIS = {
    "arm64-v8a": ("arm64", "aarch64-linux-android"),
    "x86_64": ("amd64", "x86_64-linux-android"),
}
HOST = {"Windows": "windows", "Darwin": "darwin", "Linux": "linux"}[platform.system()]
EXE = ".exe" if HOST == "windows" else ""


def run(*args, env=None):
    subprocess.run(args, cwd=ROOT, env=env, check=True)


def toolchain():
    jdk = Path(os.environ["JAVA_HOME"]) / "bin"
    sdk = Path(os.environ.get("ANDROID_HOME") or os.environ["ANDROID_SDK_ROOT"])
    ndk = Path(os.environ.get("ANDROID_NDK_HOME") or os.environ["ANDROID_NDK_ROOT"])
    clang = ndk / f"toolchains/llvm/prebuilt/{HOST}-x86_64/bin/clang{EXE}"
    tools = sdk / "build-tools/35.0.0"
    android = sdk / "platforms/android-35/android.jar"
    go = Path(os.environ.get("GO") or shutil.which("go") or ROOT.parents[1] / f"tmp/go/bin/go{EXE}")
    for path in (jdk / f"javac{EXE}", clang, tools / f"aapt2{EXE}", android, go):
        if not path.is_file():
            raise SystemExit(f"Missing tool: {path}")
    return jdk, tools, android, clang, go


def native(go, clang, stage):
    env = dict(os.environ, GOTOOLCHAIN="local", GOWORK="off",
               GOCACHE=str(BUILD / "gocache"), GOPATH=str(BUILD / "gopath"),
               GOMODCACHE=str(BUILD / "gomodcache"))
    for abi, (arch, triple) in ABIS.items():
        print("Building", abi, flush=True)
        output = stage / "lib" / abi / "libeeveelink.so"
        output.parent.mkdir(parents=True)
        env.update(GOOS="android", GOARCH=arch, CGO_ENABLED="1",
                   CC=f'"{clang.as_posix()}" --target={triple}26')
        run(go, "build", "-mod=readonly", "-buildvcs=false", "-trimpath", "-buildmode=c-shared",
            "-ldflags=-s -w -extldflags=-Wl,-z,max-page-size=16384,-z,relro,-z,now",
            "-o", output, ".", env=env)
    return Path(subprocess.check_output([go, "env", "GOROOT"], cwd=ROOT, env=env, text=True).strip())


def java_classes(jdk, tools, android, stage):
    java, javac = jdk / f"java{EXE}", jdk / f"javac{EXE}"
    classes, tests = stage / "classes", stage / "tests"
    classes.mkdir()
    tests.mkdir()
    run(javac, "-encoding", "UTF-8", "--release", "8", "-classpath",
        android, "-d", classes, *sorted((ROOT / "src").rglob("*.java")))
    run(javac, "-encoding", "UTF-8", "--release", "8", "-classpath", classes,
        "-d", tests, *sorted((ROOT / "tests").rglob("*.java")))
    run(java, "-cp", os.pathsep.join([str(classes), str(tests)]), "ime.eevee.linkpreview.LinkChecks")
    run(java, "-cp", tools / "lib/d8.jar", "com.android.tools.r8.D8", "--release",
        "--min-api", "26", "--lib", android, "--output", stage, *sorted(classes.rglob("*.class")))


def assemble(jdk, tools, android, stage, goroot):
    aapt, align = tools / f"aapt2{EXE}", tools / f"zipalign{EXE}"
    unsigned, aligned = stage / "raw.apk", stage / "aligned.apk"
    run(aapt, "compile", "--dir", ROOT / "res", "-o", stage / "resources.zip")
    run(aapt, "link", "--manifest", ROOT / "AndroidManifest.xml",
        "-I", android, "-o", unsigned, stage / "resources.zip")
    with zipfile.ZipFile(unsigned, "a") as apk:
        apk.write(stage / "classes.dex", "classes.dex")
        apk.write(goroot / "LICENSE", "assets/licenses/go.txt", zipfile.ZIP_DEFLATED)
        for abi in ABIS:
            lib = f"lib/{abi}/libeeveelink.so"
            apk.write(stage / lib, lib, zipfile.ZIP_STORED)
    run(align, "-P", "16", "4", unsigned, aligned)

    key = BUILD / "preview.keystore"
    if not key.exists():
        run(jdk / f"keytool{EXE}", "-genkeypair", "-keystore", key, "-storepass", "android",
            "-alias", "androiddebugkey", "-keypass", "android", "-keyalg", "RSA",
            "-keysize", "2048", "-validity", "10000", "-dname", "CN=EEVEE Link Preview")
    signed = stage / "EEVEE-Link-Preview.apk"
    signer = (jdk / f"java{EXE}", "-jar", tools / "lib/apksigner.jar")
    run(*signer, "sign", "--ks", key, "--ks-pass", "pass:android",
        "--v4-signing-enabled", "false", "--out", signed, aligned)
    run(*signer, "verify", "--verbose", signed)
    run(align, "-c", "-P", "16", "4", signed)
    print(signed.replace(BUILD / signed.name))


def build():
    web = ROOT.parents[1] / "portable/link/web"
    for asset in ("index.html", "app.js"):
        if not (web / asset).is_file():
            raise SystemExit(f"Missing panel resource: {web / asset}")
    jdk, tools, android, clang, go = toolchain()
    BUILD.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(dir=BUILD) as directory:
        stage = Path(directory)
        java_classes(jdk, tools, android, stage)
        goroot = native(go, clang, stage)
        assemble(jdk, tools, android, stage, goroot)


if __name__ == "__main__":
    build()
