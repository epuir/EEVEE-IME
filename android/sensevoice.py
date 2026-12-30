"""Stage the pinned SenseVoiceSmall INT8 model and Android runtime at build time."""
import hashlib
import os
from pathlib import Path
import shutil
import sys
import tarfile
import urllib.request

ROOT = Path(__file__).resolve().parent
CACHE = Path(os.environ.get("EEVEE_SENSEVOICE_CACHE", ROOT / "build/downloads/sensevoice"))
MODEL = "sherpa-onnx-sense-voice-zh-en-ja-ko-yue-int8-2024-07-17"
RELEASE = "https://github.com/k2-fsa/sherpa-onnx/releases/download/"
ORT = "https://raw.githubusercontent.com/microsoft/onnxruntime/v1.28.2/"


def sha256(path):
    digest = hashlib.sha256()
    with path.open("rb") as src:
        for block in iter(lambda: src.read(1024 * 1024), b""):
            digest.update(block)
    return digest.hexdigest()


def fetch(name, url, expected):
    CACHE.mkdir(parents=True, exist_ok=True)
    dest = CACHE / name
    if dest.exists():
        if sha256(dest) != expected:
            sys.exit(f"Unexpected SHA-256 for {dest}, remove the damaged cached file and retry")
        return dest
    partial = dest.with_suffix(dest.suffix + ".part")
    print("Fetching", url, flush=True)
    with urllib.request.urlopen(url, timeout=120) as src, partial.open("wb") as out:
        shutil.copyfileobj(src, out, 1024 * 1024)
    if sha256(partial) != expected:
        sys.exit(f"SHA-256 mismatch for {url}")
    partial.replace(dest)
    return dest


def prepare(out):
    if out.resolve() != (ROOT / "app/build/generated/sensevoice").resolve():
        raise ValueError("Unexpected SenseVoice output path")
    assets = out / "assets/sensevoice"
    notices = out / "assets/licenses"
    samples = out / "samples/speech"
    for directory in (assets, notices, samples):
        directory.mkdir(parents=True, exist_ok=True)
    runtime = fetch("sherpa.aar", RELEASE + "v2.0.4/sherpa-onnx-static-link-onnxruntime-2.0.4.aar",
                    "0a8a733aeec4da28f0a22375606ee1c7d8b9c7125babd707a9a0d4e3a3975087")
    shutil.copyfile(runtime, out / "sherpa-onnx.aar")
    archive = fetch("model.tar.bz2", RELEASE + "asr-models/" + MODEL + ".tar.bz2",
                    "7d1efa2138a65b0b488df37f8b89e3d91a60676e416f515b952358d83dfd347e")
    # Only the instrumentation APK contains the speech fixtures.
    files = {"model.int8.onnx": assets / "model.int8.onnx", "tokens.txt": assets / "tokens.txt",
             "LICENSE": notices / "sensevoice-export.txt", "test_wavs/zh.wav": samples / "zh.wav",
             "test_wavs/en.wav": samples / "en.wav"}
    wanted = {MODEL + "/" + name: dest for name, dest in files.items()}
    with tarfile.open(archive, "r|bz2", bufsize=1024 * 1024) as bundle:
        for member in bundle:
            if member.isfile() and member.name in wanted:
                with wanted.pop(member.name).open("wb") as dst:
                    shutil.copyfileobj(bundle.extractfile(member), dst, 1024 * 1024)
    if wanted or sha256(assets / "model.int8.onnx") != "c71f0ce00bec95b07744e116345e33d8cbbe08cef896382cf907bf4b51a2cd51":
        sys.exit("Missing or corrupt SenseVoiceSmall data")
    for name, url, digest in [
        ("SenseVoiceSmall.md", "https://raw.githubusercontent.com/QwenAudio/SenseVoice/995f3f014d60436dd3f0272b1cad4daa6a46d35c/MODEL_LICENSE.md",
         "43e61671aac902b3b60ca4f86f66c0e2b682f1326140ff3a7a7f602b184d8f91"),
        ("sherpa-onnx.txt", "https://raw.githubusercontent.com/k2-fsa/sherpa-onnx/v2.0.4/LICENSE",
         "cfc7749b96f63bd31c3c42b5c471bf756814053e847c10f3eb003417bc523d30"),
        ("ort-1.28.2-license.txt", ORT + "LICENSE",
         "2f07c72751aed99790b8a4869cf2311df85a860b22ded05fa22803587a48922c"),
        ("ort-1.28.2.txt", ORT + "ThirdPartyNotices.txt",
         "0e07b95f3a8d6230037707c5c4a2b554d12c4cb67369669ac255635528ffcee2"),
    ]:
        shutil.copyfile(fetch(name, url, digest), notices / name)


if __name__ == "__main__":
    prepare(Path(sys.argv[1]))
