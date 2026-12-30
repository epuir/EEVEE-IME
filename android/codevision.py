"""Stage MediaPipe's hand/face models and LiteRT CPU for offline camera sessions."""
import hashlib
import os
from pathlib import Path
import shutil
import sys
import urllib.request
import zipfile

ROOT = Path(__file__).resolve().parent
CACHE = Path(os.environ.get("EEVEE_VISION_CACHE", ROOT / "build/downloads/codevision"))
MAVEN = "https://dl.google.com/dl/android/maven2/com/google/ai/edge/litert/"
MODEL = "https://storage.googleapis.com/mediapipe-models/hand_landmarker/hand_landmarker/float16/1/hand_landmarker.task"
CARD = "https://huggingface.co/litert-community/MediaPipe-HandLandmarker-Full"
FACE = "https://storage.googleapis.com/mediapipe-models/face_detector/blaze_face_short_range/float16/1/blaze_face_short_range.tflite"
FACE_CARD = "https://huggingface.co/litert-community/MediaPipe-FaceDetector-BlazeFace-Short-Range"


def fetch(name, url, expected):
    CACHE.mkdir(exist_ok=True, parents=True)
    target = CACHE / name
    file = target if target.exists() else target.with_suffix(target.suffix + ".part")
    if file != target:
        with urllib.request.urlopen(url, timeout=120) as src, file.open("wb") as out:
            shutil.copyfileobj(src, out)
    if hashlib.sha256(file.read_bytes()).hexdigest() != expected:
        raise ValueError(f"SHA-256 mismatch for {file}. Remove the damaged file and retry.")
    if file != target:
        file.replace(target)
    return target


def prepare(out):
    if out.resolve() != (ROOT / "app/build/generated/codevision").resolve():
        raise ValueError("Unexpected CodeVision output path")
    models = out / "assets/codevision"
    notices = out / "assets/licenses"
    samples = out / "samples/codevision"
    for directory in (models, notices, samples):
        directory.mkdir(exist_ok=True, parents=True)

    for package, digest in [
        ("litert", "54b567572cb2d1295571c785198f87597809cbf22d6cb8acfeac23869041887d"),
        ("litert-api", "6308d3789d7905d36f7aa98111295dde3e57f094f16b76794d5c41f1e1919865"),
    ]:
        name = package + "-1.4.0.aar"
        artifact = fetch(name, MAVEN + package + "/1.4.0/" + name, digest)
        shutil.copyfile(artifact, out / (package + ".aar"))
        with zipfile.ZipFile(artifact) as archive:
            (notices / (package + ".txt")).write_bytes(archive.read("LICENSE"))

    task = fetch("hand_landmarker.task", MODEL, "fbc2a30080c3c557093b5ddfc334698132eb341044ccee322ccf8bcf3607cde1")
    with zipfile.ZipFile(task) as archive:
        for name in ("hand_detector.tflite", "hand_landmarks_detector.tflite"):
            (models / name).write_bytes(archive.read(name))
    face = fetch("blaze_face_short_range.tflite", FACE, "b4578f35940bf5a1a655214a1cce5cab13eba73c1297cd78e1a04c2380b0152f")
    shutil.copyfile(face, models / face.name)
    license_file = fetch("mediapipe-license.txt",
                         "https://raw.githubusercontent.com/google-ai-edge/mediapipe/v0.10.21/LICENSE",
                         "8707eef0533987efc5b155d64761eeb6e20793f50b9bd1a68dad1cf4719d0ed8")
    (notices / "mediapipe-hands.txt").write_text(
        "MediaPipe Hand Landmarker Full and BlazeFace Short Range by Google. Apache License 2.0.\n"
        "Original FP16 model files. Hand models unpacked unchanged from the task bundle.\n"
        f"{CARD}\n{MODEL}\n{FACE_CARD}\n{FACE}\n\n" + license_file.read_text(encoding="utf-8"), encoding="utf-8")
    # Test package only. Never place this in the app's assets.
    photo = fetch("pointing_up.jpg", "https://storage.googleapis.com/mediapipe-assets/pointing_up.jpg",
                  "ecf8ca2611d08fa25948a4fc10710af9120e88243a54da6356bacea17ff3e36e")
    shutil.copyfile(photo, samples / photo.name)
    portrait = fetch("portrait.jpg", "https://storage.googleapis.com/mediapipe-assets/portrait.jpg",
                     "a6f11efaa834706db23f275b6115058fa87fc7f14362681e6abe14e82749de3e")
    shutil.copyfile(portrait, samples / portrait.name)


if __name__ == "__main__":
    prepare(Path(sys.argv[1]))
