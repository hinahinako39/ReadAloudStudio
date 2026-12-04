"""Compatibility of on-demand and older shared Piper voice caches."""
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "engine"))
import demo_voices


class DemoVoiceTests(unittest.TestCase):
    def test_isolated_article_and_context_use_distinct_pronunciations(self):
        from types import SimpleNamespace
        from unittest.mock import Mock
        voice = Mock()
        voice.config.sample_rate = 22050
        voice.synthesize.return_value = [SimpleNamespace(audio_int16_bytes=b"\0\0")]
        with patch.object(demo_voices, "_load", return_value=voice):
            demo_voices.synthesize("gb-cori", "The", isolated=True)
            voice.synthesize.assert_called_with("[[ðˈiː]]")
            self.assertEqual(demo_voices.british_ipa("the"), "ðiː")
            demo_voices.synthesize("gb-cori", "The word.")
            voice.synthesize.assert_called_with("The word.")
            demo_voices.synthesize("gb-cori", "spoke", isolated=True)
            voice.synthesize.assert_called_with("spoke")

    def test_per_voice_revision_and_old_shared_cache(self):
        temp = Path(tempfile.gettempdir()).resolve()
        fixture_parent = str(temp)
        if sys.platform == "win32":
            # Create and clean up the fixture even when TEMP itself is a long sandbox path.
            fixture_parent = ("\\\\?\\UNC\\" + fixture_parent[2:] if fixture_parent.startswith("\\\\")
                              else "\\\\?\\" + fixture_parent)
        with tempfile.TemporaryDirectory(dir=fixture_parent) as folder:
            cache = Path(folder)
            self.enterContext(patch.object(demo_voices, "_CACHE", temp / cache.name))
            refs = cache / "refs"
            refs.mkdir()
            old, new = "1" * 40, "2" * 40
            (refs / "main").write_text(old)
            paths = {}
            for voice, name in demo_voices.VOICES.items():
                model = cache / "snapshots" / old / "en/en_GB" / name / "medium" / f"en_GB-{name}-medium.onnx"
                model.parent.mkdir(parents=True)
                model.write_bytes(b"fixture")
                model.with_suffix(".onnx.json").write_text("{}")
                paths[voice] = model
                self.assertTrue(demo_voices.model_path(voice).samefile(model))
            (refs / "cori").write_text(new)
            cori = paths["gb-cori"]
            updated = cache / "snapshots" / new / cori.relative_to(cache / "snapshots" / old)
            updated.parent.mkdir(parents=True)
            updated.write_bytes(b"fixture")
            self.assertTrue(demo_voices.model_path("gb-cori").samefile(cori))
            updated.with_suffix(".onnx.json").write_text("{}")
            self.assertTrue(demo_voices.model_path("gb-cori").samefile(updated))
            self.assertTrue(demo_voices.model_path("gb-northern").samefile(paths["gb-northern"]))
