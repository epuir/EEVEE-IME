"""Compile audited shaders at build time. No shader compiler or native handles in guest JS."""
from pathlib import Path
import platform
import struct
import subprocess
import sys
import tempfile

ROOT = Path(__file__).resolve().parent
TARGETS = {"arm64-v8a": "aarch64-linux-android26", "x86_64": "x86_64-linux-android26"}


def build(out, ndk, abis):
    if not abis or not abis <= TARGETS.keys():
        raise ValueError(f"Unsupported ABI list {abis}")
    host = {"Windows": "windows", "Darwin": "darwin", "Linux": "linux"}[platform.system()]
    ext = ".exe" if host == "windows" else ""
    toolchain = ndk / f"toolchains/llvm/prebuilt/{host}-x86_64/bin"
    tools = ndk / f"shader-tools/{host}-x86_64"
    with tempfile.TemporaryDirectory(prefix="eevee-vk-") as temp:
        tmp = Path(temp)
        with (tmp / "shaders.h").open("w", encoding="ascii") as header:
            for stage in ("vert", "frag"):
                code = tmp / (stage + ".spv")
                subprocess.run([tools / ("glslc" + ext), "-O", "--target-env=vulkan1.0",
                                ROOT / ("glass." + stage), "-o", code], check=True)
                validator = tools / ("spirv-val" + ext)
                if validator.is_file():
                    subprocess.run([validator, "--target-env", "vulkan1.0", code], check=True)
                header.write("static const uint32_t " + stage + "[] = {\n")
                for word, in struct.iter_unpack("<I", code.read_bytes()):
                    header.write(f"0x{word:08x},\n")
                header.write("};\n")
        for abi, target in TARGETS.items():
            lib = out / abi / "libeeveegraphics.so"
            if abi not in abis:
                lib.unlink(missing_ok=True)
                continue
            lib.parent.mkdir(parents=True, exist_ok=True)
            subprocess.run([toolchain / ("clang" + ext), "--target=" + target,
                            "-O2", "-std=c11", "-Wall", "-Wextra", "-Werror", "-shared", "-fPIC",
                            "-fvisibility=hidden", "-fstack-protector-strong", "-D_FORTIFY_SOURCE=2",
                            "-I", tmp, ROOT / "backdrop.c", "-lvulkan", "-landroid", "-llog",
                            "-Wl,--no-undefined,-z,max-page-size=16384,-z,relro,-z,now", "-Wl,-s",
                            "-o", lib], check=True)


if __name__ == "__main__":
    build(Path(sys.argv[1]), Path(sys.argv[2]), set(sys.argv[3].split(",")))
