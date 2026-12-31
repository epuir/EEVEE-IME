"""Stage the pinned SenseVoiceSmall ASR and multi-speaker VITS models and Android runtime at build time."""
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


def stage_tts(out, notices):
    name = "vits-icefall-zh-aishell3"
    url = RELEASE + "tts-models/" + name + ".tar.bz2"
    archive = fetch(name + ".tar.bz2", url,
                    "ab468db3a3308cdd861495e0db2f25d79418a0c00639f74944c7cdf5dd8c6ec1")
    output = out / "assets/tts"
    output.mkdir(parents=True, exist_ok=True)
    # Use the individual number/date/phone normalizers, not the 180 MB rule.far.
    wanted = {name + "/" + key: output / key for key in
              ("model.onnx", "tokens.txt", "lexicon.txt", "phone.fst", "date.fst", "number.fst")}
    with tarfile.open(archive, "r|bz2") as src:
        for item in src:
            if item.name in wanted and item.isfile():
                with src.extractfile(item) as data, wanted.pop(item.name).open("wb") as dest:
                    shutil.copyfileobj(data, dest)
    if wanted or sha256(output / "model.onnx") != "5511d651b7840c0a93a6bbfd4afd070a2c7f39ca1ec3ff2ecd73191519bbb852":
        sys.exit("Unexpected Mandarin speech synthesis model")
    (notices / "vits-icefall-zh-aishell3.txt").write_text(
        "VITS Mandarin TTS, icefall / sherpa-onnx, unmodified ONNX model and runtime data.\n"
        + url + "\nhttps://huggingface.co/csukuangfj/icefall-tts-aishell3-vits-low-2024-04-06\n"
        "Trained on AISHELL-3, Beijing Shell Shell Technology Co., Ltd. https://www.openslr.org/93/\n"
        "Apache License 2.0 (see sherpa-onnx.txt).\n", encoding="utf-8")


def prepare(out):
    if out.resolve() != (ROOT / "app/build/generated/sensevoice").resolve():
        raise ValueError("Unexpected SenseVoice output path")
    assets = out / "assets/sensevoice"
    notices = out / "assets/licenses"
    samples = out / "samples/speech"
    for directory in (assets, notices, samples):
        directory.mkdir(parents=True, exist_ok=True)
    stage_tts(out, notices)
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
