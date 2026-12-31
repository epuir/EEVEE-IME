"""Validate the one universal preview built in this job, then stage that APK for testing."""
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import zipfile


def require(ok, reason):
    if not ok:
        raise ValueError(reason)


def verify(apk, build_tools):
    meta = json.loads((apk.parent / "output-metadata.json").read_text(encoding="utf-8"))
    require(meta["applicationId"] == "ime.eevee" and meta["variantName"] == "preview", "Not the preview app")
    item, = meta["elements"]
    require(item["outputFile"] == apk.name and not item["filters"], "Expected one universal APK")
    version = item["versionName"]
    require(re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+-preview", version), "Unexpected preview version")
    code = item["versionCode"]
    require(type(code) is int and code > 0, "Missing versionCode")

    subprocess.run([build_tools / ("apksigner.bat" if os.name == "nt" else "apksigner"), "verify", apk], check=True)
    aapt = build_tools / ("aapt2.exe" if os.name == "nt" else "aapt2")
    manifest = subprocess.check_output([aapt, "dump", "badging", apk], encoding="utf-8", errors="replace")
    expected = f"package: name='ime.eevee' versionCode='{code}' versionName='{version}'"
    require(manifest.startswith(expected) and "application-debuggable" not in manifest,
            "Invalid app ID, version or debuggable preview")

    machines = {"arm64-v8a": 183, "x86_64": 62}
    with zipfile.ZipFile(apk) as archive:
        entries = archive.namelist()
        require(len(entries) == len(set(entries)) and archive.testzip() is None, "Duplicate or damaged APK entries")
        require(not any(n.startswith("assets/speech/") for n in entries), "Test audio in preview APK")
        required = {
            "AndroidManifest.xml", "classes.dex", "assets/pinyin/dictionary.tsv",
            "assets/pinyin/SharedChat.tsv", "assets/pinyin/chat.tsv", "assets/player/classes.dex.bin",
            "assets/pinyin/licenses/jieba-LICENSE.txt", "assets/python/eevee_bootstrap.py",
            "assets/python/LICENSE.txt", "assets/sensevoice/model.int8.onnx",
            "assets/code/examples/glass.html", "assets/code/examples/city.html", "assets/code/examples/shatter.html", "assets/code/examples/tide.html",
            "assets/sensevoice/tokens.txt", "assets/licenses/SenseVoiceSmall.md",
            "assets/tts/model.onnx", "assets/tts/lexicon.txt", "assets/tts/tokens.txt",
            "assets/licenses/vits-icefall-zh-aishell3.txt", "assets/licenses/quickjs.txt",
            "assets/code/host.html", "assets/code/physics.js", "assets/effects/stage.html",
        }
        for abi in machines:
            for lib in ("eeveepinyin", "eeveeice", "eeveeautomation", "eeveegraphics", "eeveepython", "eeveeshell", "sherpa-onnx-jni"):
                required.add(f"lib/{abi}/lib{lib}.so")
        for name in required:
            require(archive.getinfo(name).file_size > 0, f"Empty entry: {name}")
        for path in entries:
            if not path.startswith("lib/") or not path.endswith(".so"):
                continue
            _, abi, _ = path.split("/")
            with archive.open(path) as src:
                header = src.read(20)
            require(abi in machines and header[:6] == b"\x7fELF\x02\x01" and
                    int.from_bytes(header[18:20], "little") == machines[abi], f"Incorrect ELF architecture: {path}")
    return version, code


if __name__ == "__main__":
    root = Path(__file__).resolve().parent
    preview = root / "app/build/outputs/apk/preview/app-preview.apk"
    version, code = verify(preview, Path(os.environ["ANDROID_HOME"]) / "build-tools/35.0.0")
    staged = root.parent / "outputs" / f"EEVEE-Android-{version}.apk"
    staged.parent.mkdir(exist_ok=True)
    with preview.open("rb") as source, staged.open("xb") as destination:
        shutil.copyfileobj(source, destination)
    with staged.open("rb") as source:
        digest = hashlib.file_digest(source, "sha256").hexdigest()
    print(f"{staged.name} ({code}), arm64-v8a and x86_64. CI SHA-256 {digest}")
    with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
        print(f"version={version}", file=output)
        print(f"sha256={digest}", file=output)
