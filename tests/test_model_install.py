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
    def check_groups(self, expected, group=None):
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
            (source / "models.json").write_text(json.dumps(manifest), encoding="ascii")
            # Redirect every download to a one-byte fixture. Unexpected runner requests fail.
            script = """
$ErrorActionPreference = 'Stop'
function curl.exe {
    if ($args[-1] -notlike 'https://huggingface.co/test/*/resolve/abc/fixture') {
        throw 'Unexpected download'
    }
    $dest = $args[[array]::IndexOf($args, '--output') + 1]
    [IO.File]::WriteAllBytes($dest, [byte[]]@(120))
    $global:LASTEXITCODE = 0
}
& (Join-Path $PSScriptRoot 'source/Fetch-Models.ps1') @args
"""
            (root / "check.ps1").write_text(script, encoding="ascii")
            command = [POWERSHELL, "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass",
                       "-File", str(root / "check.ps1")]
            if group:
                command.append(group)
            # Let Windows PowerShell find its own modules when the caller runs PowerShell 7.
            env = {key: value for key, value in os.environ.items() if key.upper() != "PSMODULEPATH"}
            process = subprocess.run(command, cwd=root, env=env, capture_output=True, text=True)
            self.assertEqual(process.returncode, 0, process.stderr)
            hub = root / "engine/models/hub"
            self.assertEqual({p.name for p in hub.iterdir()}, {"models--test--" + g for g in expected})
            self.assertFalse((root / "runtime/llama").exists())

    def test_default_downloads_only_speech_models(self):
        self.check_groups({"asr", "phones", "voices"})

    def test_legacy_coach_remains_an_explicit_separate_download(self):
        self.check_groups({"coach-legacy"}, group="coach-legacy")
