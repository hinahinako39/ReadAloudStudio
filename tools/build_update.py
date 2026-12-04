"""Build the portable Windows ZIP after running source/Build.ps1."""
from pathlib import Path
import argparse
import hashlib
import os
import tempfile
import xml.etree.ElementTree as ET
import zipfile

ROOT = Path(__file__).resolve().parents[1]
FILES = (
    "ReadAloudStudio.exe", "Install-Stefn.ps1", "README.md", "README.zh-CN.md", "README.en.md",
    "user-guide.zh-CN.txt", "source/developer-notes.zh-CN.txt", "LICENSE", "THIRD_PARTY_NOTICES.md",
    "source/Fetch-Models.ps1", "source/install_runtime.py", "source/models.json",
    "source/requirements.txt", "source/runtime-lock.txt", "source/OpenPronounce-en-GB.patch",
)
GROUPS = ("engine/*.py", "engine/data/*.json", "engine/lexicons/*", "source/licenses/*.txt", "docs/images/*.png")


def package_files():
    files = [ROOT / name for name in FILES]
    for pattern in GROUPS:
        matches = sorted(path for path in ROOT.glob(pattern) if path.is_file())
        if not matches:
            raise FileNotFoundError(pattern)
        files.extend(matches)
    return files


def build(output):
    version = ET.parse(ROOT / "source/Desktop/ReadAloudStudio.csproj").findtext(".//Version")
    output.mkdir(parents=True, exist_ok=True)
    target = output / f"Stefn-{version}-win-x64-portable.zip"
    files = package_files()
    with tempfile.TemporaryDirectory(dir=output) as stage:
        archive = Path(stage) / target.name
        with zipfile.ZipFile(archive, "w", zipfile.ZIP_DEFLATED) as bundle:
            for path in files:
                bundle.write(path, path.relative_to(ROOT).as_posix())
        with zipfile.ZipFile(archive) as bundle:
            if bad := bundle.testzip():
                raise ValueError(f"ZIP verification failed: {bad}")
        os.replace(archive, target)
    with target.open("rb") as stream:
        digest = hashlib.file_digest(stream, "sha256").hexdigest()
    target.with_suffix(".zip.sha256").write_bytes(f"{digest}  {target.name}\n".encode("ascii"))
    print(f"{target.name}  {target.stat().st_size} bytes  SHA256 {digest}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    build(parser.parse_args().output)
