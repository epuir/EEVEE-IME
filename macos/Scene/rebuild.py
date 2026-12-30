"""Rebuild the two offline players from the reviewed Windows release sources.

On Windows run 'git fetch origin windows', then 'python macos/Scene/rebuild.py'.
Requires .NET SDK 7.0.407 and the .NET Framework 4.7.1 targeting pack.
No prompts, user files, model settings or dynamically generated sources are used.
"""
from pathlib import Path
import os
import subprocess
import tempfile
import struct
import hashlib

PIN = "0d282ff24c47ad0ad9eae3273e480af6c4daf82f"
ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "macos/Resources"
CSC = Path(os.environ["ProgramFiles"]) / "dotnet/sdk/7.0.407/Roslyn/bincore/csc.dll"
FRAMEWORK = Path(os.environ["ProgramFiles(x86)"]) / "Reference Assemblies/Microsoft/Framework/.NETFramework/v4.7.1"


def pinned(name):
    return subprocess.check_output(["git", "show", PIN + ":src/" + name], cwd=ROOT)


def windows(work):
    sources = []
    for name in ("TerminalLine TerminalJob TerminalJobOutput ScriptPanel SceneProgram "
                 "SceneRenderer FreeRenderer EeveeArt Evolutions SkinCatalog "
                 "Standalone/PortableTask Standalone/Player").split():
        path = Path(name).name + ".cs"
        (work / path).write_bytes(pinned(name + ".cs"))
        sources.append(path)
    refs = ("mscorlib System System.Core System.Drawing System.Windows.Forms WindowsBase "
            "PresentationCore PresentationFramework System.Xaml System.Xml").split()
    resources = {
        "Player.xaml": pinned("Standalone/Player.xaml"),
        "Export.Free.dll": pinned("Standalone/Free/Free.x64.bin"),
        "QuickJS-LICENSE.txt": pinned("Standalone/Free/QuickJS-LICENSE.txt"),
        "Task.info": b"EEVEE-METADATA-01".ljust(1024, b"\0"),
        "Task.scene": b"EEVEE-DRAWINGS-01".ljust(73728, b"\0"),
    }
    for key, value in resources.items():
        (work / key).write_bytes(value)
    subprocess.run(["dotnet", str(CSC), "-nologo", "-noconfig", "-nostdlib", "-deterministic",
                    "-optimize+", "-target:winexe", "-platform:x64", "-out:StandaloneTask.exe",
                    "-codepage:65001", *["-r:" + str(FRAMEWORK / (ref + ".dll")) for ref in refs],
                    *[f"-resource:{key},{key}" for key in resources], *sources], cwd=work, check=True)
    data = (work / "StandaloneTask.exe").read_bytes()
    for name in ("Task.info", "Task.scene"):
        slot = resources[name]
        assert data.count(struct.pack("<I", len(slot)) + slot) == 1
    return data


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as temp:
        for item, blob in {
            "Scene.windows.bin": windows(Path(temp)),
            "Scene.universal": pinned("Standalone/Mac/Scene.universal"),
            "QuickJS-LICENSE.txt": pinned("Standalone/Free/QuickJS-LICENSE.txt")
        }.items():
            (OUT / item).write_bytes(blob)
            print(hashlib.sha256(blob).hexdigest(), item)
