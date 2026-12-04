"""Exercise the source installer with an empty cache and no network."""
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest


ROOT = Path(__file__).resolve().parents[1]
POWERSHELL = shutil.which("powershell.exe") or shutil.which("pwsh")
GROUPS = ("phones", "asr", "voices", "coach", "coach-legacy")


@unittest.skipUnless(POWERSHELL, "PowerShell is required to test the model installer")
class ModelInstallTests(unittest.TestCase):
    def check_groups(self, expected, group=None, expected_voices=(), interrupt=False):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            source = root / "source"
            source.mkdir()
            shutil.copyfile(ROOT / "source/Fetch-Models.ps1", source / "Fetch-Models.ps1")
            digest = hashlib.sha256(b"x").hexdigest()
            manifest = [
                {"group": group, "id": "test/" + group, "revision": "abc",
                 "files": [{"name": "fixture", "bytes": 1, "sha256": digest}]}
                for group in GROUPS
            ]
            voices = next(m for m in manifest if m["group"] == "voices")
            voices["files"] = [
                {"name": f"en/en_GB/{name}/medium/{file}", "bytes": 1, "sha256": digest}
                for name in ("cori", "northern_english_male")
                for file in ("voice.onnx", "voice.onnx.json", "MODEL_CARD")
            ]
            (source / "models.json").write_text(json.dumps(manifest), encoding="ascii")
            # Exercise the real curl process and .part handling against a local file origin.
            # Only the origin in the staged installer changes; even an unexpected model has no network access.
            origin = root / "origin"
            for model in manifest:
                for entry in model["files"]:
                    fixture = origin / model["id"] / "resolve" / model["revision"] / entry["name"]
                    fixture.parent.mkdir(parents=True, exist_ok=True)
                    fixture.write_bytes(b"x")
            staged = source / "Fetch-Models.ps1"
            script = staged.read_text(encoding="utf-8-sig")
            origin_text = "'https://huggingface.co/'"
            self.assertEqual(script.count(origin_text), 1)
            staged.write_text(script.replace(origin_text, "'" + origin.as_uri() + "/'"), encoding="utf-8-sig")
            command = [POWERSHELL, "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass",
                       "-File", str(staged)]
            if group:
                command.append(group)
            # Let Windows PowerShell find its own modules when the caller runs PowerShell 7.
            env = {key: value for key, value in os.environ.items() if key.upper() != "PSMODULEPATH"}
            if interrupt:
                # Lose the second model after the first snapshot was verified. The first origin
                # disappears before retry, so success requires a real cache hit.
                missing = origin / "test/asr/resolve/abc/fixture"
                missing.unlink()
                interrupted = subprocess.run(command, cwd=root, env=env, capture_output=True, text=True)
                self.assertNotEqual(interrupted.returncode, 0)
                cache = root / "engine/models/hub"
                first = cache / "models--test--phones/snapshots/abc/fixture"
                stamp = first.stat().st_mtime_ns
                self.assertEqual(first.read_bytes(), b"x")
                (origin / "test/phones/resolve/abc/fixture").unlink()
                damaged = cache / "models--test--asr/snapshots/abc/fixture"
                damaged.write_bytes(b"z")  # Same size, wrong SHA-256.
                damaged.with_suffix(".part").write_bytes(b"interrupted")
                missing.write_bytes(b"x")
            process = subprocess.run(command, cwd=root, env=env, capture_output=True, text=True)
            self.assertEqual(process.returncode, 0, process.stderr)
            if interrupt:
                self.assertEqual(first.stat().st_mtime_ns, stamp)
                self.assertEqual(damaged.read_bytes(), b"x")
                self.assertFalse(damaged.with_suffix(".part").exists())
            self.assertRegex(process.stdout, r"(?m)^STEFN-PROGRESS stage=models step=\d+ total=\d+ label=[^\r\n]+ bytes=0 of=1")
            self.assertRegex(process.stdout, r"(?m)^STEFN-PROGRESS stage=models step=\d+ total=\d+ label=[^\r\n]+ bytes=1 of=1")
            hub = root / "engine/models/hub"
            self.assertEqual({p.name for p in hub.iterdir()}, {"models--test--" + g for g in expected})
            self.assertFalse((root / "runtime/llama").exists())
            voice_root = hub / "models--test--voices/snapshots/abc/en/en_GB"
            self.assertEqual({p.name for p in voice_root.glob("*")}, set(expected_voices))
            for name in expected_voices:
                self.assertEqual(len(list((voice_root / name / "medium").iterdir())), 3)

    def test_default_downloads_only_speech_models(self):
        self.check_groups({"asr", "phones"})

    def test_retry_keeps_verified_models_and_replaces_corrupt_and_partial_files(self):
        self.check_groups({"asr", "phones"}, interrupt=True)

    def test_voices_are_individually_installable(self):
        for group, voices in (("cori", ["cori"]), ("northern", ["northern_english_male"]),
                              ("voices", ["cori", "northern_english_male"])):
            with self.subTest(group=group):
                self.check_groups({"voices"}, group, voices)

    def test_legacy_coach_remains_an_explicit_separate_download(self):
        self.check_groups({"coach-legacy"}, group="coach-legacy")
