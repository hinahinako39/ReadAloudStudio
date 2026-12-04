"""Install pinned dependencies into Stefn's private Windows interpreter."""
import hashlib
import importlib.metadata
import json
from pathlib import Path
import struct
import subprocess
import sys
import sysconfig
import tempfile

SOURCE = Path(__file__).resolve().parent
TORCH_HASHES = {
    "cpu": "7631ef49fbd38d382909525b83696dc12a55d68492ade4ace3883c62b9fc140f",
    "cu128": "34c55443aafd31046a7963b63d30bc3b628ee4a704f826796c865fdfd05bb596",
}


PATCHED_FILES = {
    "languages.py": "44e2c67538f1cdb6afe3a982f8ec926645382b47d8a10e62e5e6bac4757d71ab",
    "g2p.py": "dc1dc699012a61c0a8200cf51a3f9dac05891bf24039cb3c1c47e88556eddaaa",
    "gop.py": "56af5910b782e85a11a29a2fff9e96b11080990db21db525457d6100c7e68504",
    "phones.py": "131892480c472a3adb9c1eb6dd46dbc19c393c74d82335f0c12ed37a72c0e596",
}

def patched(package_dir):
    files = package_dir / "openpronounce"
    return all((files / name).is_file() and hashlib.sha256((files / name).read_bytes().replace(b"\r\n", b"\n")).hexdigest() == digest
               for name, digest in PATCHED_FILES.items())


# Approximate compressed Windows x64 package sizes, in decimal bytes. Small wheels
# share an estimate. Exclude each pinned distribution already present at its version.
LARGE_PACKAGES = {
    "scipy": 41_000_000, "llvmlite": 30_000_000, "onnxruntime": 16_000_000,
    "numpy": 16_000_000, "scikit-learn": 9_000_000, "transformers": 12_000_000,
    "piper-tts": 14_000_000, "sympy": 6_000_000, "tokenizers": 3_000_000,
    "numba": 3_000_000, "networkx": 2_000_000, "openpronounce": 4_000_000,
}


def progress(stage, label):
    print(f"STEFN-PROGRESS stage={stage} step=1 total=1 label={label}", flush=True)


def inspect_runtime():
    try:
        import pip as _pip  # A private interpreter without pip cannot prepare its dependencies.
    except ImportError:
        return {"python": False, "torch": "", "missingPackageBytes": 0}
    versions = {d.metadata["Name"].lower().replace("_", "-"): d.version
                for d in importlib.metadata.distributions() if d.metadata["Name"]}
    missing = 0
    for line in (SOURCE / "runtime-lock.txt").read_text().splitlines():
        name, version = line.split("==")
        name = name.lower().replace("_", "-")
        if name != "torch" and versions.get(name) != version:
            missing += LARGE_PACKAGES.get(name, 500_000)
    if not patched(Path(sysconfig.get_path("purelib"))) and versions.get("openpronounce") == "1.1.0":
        missing += LARGE_PACKAGES["openpronounce"]
    return {"python": sys.version_info[:2] == (3, 11) and struct.calcsize("P") == 8,
            "torch": versions.get("torch", ""), "missingPackageBytes": missing}


def pip(*args):
    subprocess.run([sys.executable, "-I", "-m", "pip", "--disable-pip-version-check", *args], check=True)


def main(variant):
    if sys.version_info[:2] != (3, 11) or struct.calcsize("P") != 8:
        raise SystemExit("Stefn requires 64-bit CPython 3.11.")
    torch_version = "2.8.0+" + variant
    try:
        installed = importlib.metadata.version("torch")
    except importlib.metadata.PackageNotFoundError:
        installed = None
    progress("torch", torch_version)
    if installed != torch_version:
        wheel = f"torch-2.8.0%2B{variant}-cp311-cp311-win_amd64.whl"
        pip("install", "--no-deps", f"https://download-r2.pytorch.org/whl/{variant}/{wheel}#sha256={TORCH_HASHES[variant]}")
    progress("packages", "requirements.txt")
    with tempfile.TemporaryDirectory() as temp:
        requirements = Path(temp, "requirements.txt")
        constraints = Path(temp, "constraints.txt")
        lines = (SOURCE / "requirements.txt").read_text().splitlines()
        requirements.write_text("\n".join(line for line in lines if not line.startswith("--extra-index-url")).replace("2.8.0+cu128", torch_version))
        constraints.write_text((SOURCE / "runtime-lock.txt").read_text().replace("2.8.0+cu128", torch_version))
        pip("install", "-r", str(requirements), "-c", str(constraints), "patch-ng==1.19.1")

    import patch_ng

    package_dir = Path(sysconfig.get_path("purelib"))
    if not patched(package_dir):
        patch_file = str(SOURCE / "OpenPronounce-en-GB.patch")
        patch = patch_ng.fromfile(patch_file)
        if not patch or not patch.apply(root=str(package_dir)) or not patched(package_dir):
            pip("install", "--force-reinstall", "--no-deps", "openpronounce==1.1.0")
            patch = patch_ng.fromfile(patch_file)
            if not patch or not patch.apply(root=str(package_dir)) or not patched(package_dir):
                raise SystemExit("British English scoring patch failed verification.")
    pip("check")
    subprocess.run([sys.executable, "-I", "-c", "import torch, openpronounce, onnxruntime, soundfile; print('PyTorch', torch.__version__)"], check=True)


if __name__ == "__main__":
    if sys.argv[1] == "--inspect":
        print(json.dumps(inspect_runtime()))
    else:
        main(sys.argv[1])
