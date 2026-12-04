"""Build the per-user Windows setup EXE from a Stefn release ZIP using NSIS 3."""
import argparse
import hashlib
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import zipfile

# Stefn's private interpreter is normally invoked with -I.
sys.path.insert(0, str(Path(__file__).resolve().parent))
from build_update import ROOT, package_files


def file_macro(name, paths):
    return [f"!macro {name} Action", *(f'  !insertmacro ${{Action}} "{path}"' for path in paths), "!macroend"]


def build(archive, output, compiler):
    paths = sorted((p.relative_to(ROOT) for p in package_files()),
                   key=lambda p: (p.name == "ReadAloudStudio.exe", p.as_posix()))
    output = output.resolve()
    output.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=output) as tmp:
        stage = Path(tmp)
        payload = stage / "payload"
        with zipfile.ZipFile(archive) as bundle:
            entries = [p.as_posix() for p in paths]
            if sorted(bundle.namelist()) != sorted(entries):
                raise ValueError("ZIP entries differ from the Stefn distribution manifest")
            # Filenames come from the project's release manifest. Reading to EOF also verifies ZIP CRCs.
            for path in paths:
                dest = payload / path
                dest.parent.mkdir(parents=True, exist_ok=True)
                with bundle.open(path.as_posix()) as src, dest.open("wb") as dst:
                    shutil.copyfileobj(src, dst)
        directories = sorted({p for file in paths for p in file.parents if p != Path(".")},
                             key=lambda p: (len(p.parts), p.as_posix()))
        names = [str(p) for p in paths] + [r"source\licenses\NSIS-Setup.txt", "Uninstall-Stefn.exe"]
        manifest = file_macro("PackageFiles", names) + file_macro("PackageDirs", directories)
        manifest += file_macro("ReversePackageDirs", reversed(directories))
        (stage / "payload.nsh").write_text("\n".join(manifest) + "\n", encoding="utf-8-sig")
        shutil.copyfile(ROOT / "tools/StefnSetup.nsi", stage / "StefnSetup.nsi")
        shutil.copyfile(ROOT / "source/Desktop/Assets/stefn.ico", stage / "stefn.ico")
        flags = ["/V2", "/WX", "/INPUTCHARSET", "UTF8"]
        subprocess.run([str(compiler), *flags, "StefnSetup.nsi"], cwd=stage, check=True)
        result = output / "Stefn-Setup.exe"
        (stage / result.name).replace(result)
    with result.open("rb") as handle:
        digest = hashlib.file_digest(handle, "sha256").hexdigest()
    result.with_suffix(".exe.sha256").write_bytes(f"{digest}  {result.name}\n".encode("ascii"))
    print(f"{result.name}  {result.stat().st_size} bytes  SHA256 {digest}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive", type=Path, help="ZIP produced by build_update.py")
    parser.add_argument("output", type=Path)
    parser.add_argument("--makensis", default="makensis.exe", help="Path to the NSIS 3 Windows compiler")
    args = parser.parse_args()
    compiler = shutil.which(args.makensis)
    if not compiler:
        parser.error("NSIS 3 was not found. Supply --makensis with the path to makensis.exe.")
    build(args.archive, args.output, Path(compiler).resolve())
