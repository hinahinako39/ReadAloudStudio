import json
from pathlib import Path
import sys
import subprocess
import tempfile
import unittest
from unittest.mock import patch
from uuid import uuid4

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "engine"))
import gb_reference
import library
import service
from passages import PUNCT, TOKEN, split_reference


class LibraryTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.store = service.PracticeStore(self.root)
        self.lib = self.store.library

    def test_author_catalog(self):
        rows, errors = library.read_catalog(samples=self.root / "no-bundled-audio")
        self.assertEqual(errors, [])
        self.assertTrue(rows)
        self.assertTrue(all(row["sample"] is None for row in rows))
        for row in rows:
            with self.subTest(row=row["id"]):
                self.assertTrue(split_reference(row["text"]))
                unknown = {w.lower() for w in TOKEN.findall(row["text"].translate(PUNCT)) if gb_reference.is_guessed(w)}
                self.assertLessEqual(len(unknown), 2, unknown)
        self.assertFalse(self.store.history())

    def test_invalid_entries_are_logged_and_recovery_is_live(self):
        valid = library.read_catalog()[0][0]
        broken = [dict(valid, id="BAD"), valid, dict(valid), dict(valid, level=True),
                  dict(valid, category=[]), dict(valid, source={"en": "Book"}), dict(valid, sample="../outside.wav"),
                  dict(valid, sample="no-such.wav"), {k:v for k,v in valid.items() if k != "focus"}]
        self.lib.path = self.root / "catalog.json"
        self.lib.path.write_text(json.dumps({"version":1, "texts":broken}), encoding="utf-8")
        with self.assertLogs(level="WARNING") as log:
            rows = self.lib.snapshot()
        self.assertEqual([r["id"] for r in rows], [valid["id"]])
        self.assertEqual(len(log.output), len(broken)-1)
        self.lib.path.write_text("{", encoding="utf-8")
        mine = None
        with self.assertLogs(level="WARNING"):
            mine = self.lib.save({"body":"My own reading."})["id"]
            self.assertEqual([r["id"] for r in self.lib.snapshot()], [mine])
        self.lib.path = library.CATALOG
        self.assertGreater(len(self.lib.snapshot()), 1)

    def test_user_text_lifecycle_and_bounds(self):
        body = "One two three four five six seven eight nine ten."
        ident = self.lib.save({"body":"  "+body+"  "})["id"]
        def entry():
            return next(row for row in self.lib.snapshot() if row["id"] == ident)
        self.assertEqual(self.lib.save({"body":body})["id"], ident)
        self.assertEqual(entry()["title"], dict(zh="One two three four five six", en="One two three four five six"))
        self.assertEqual(entry()["level"], 1)
        for count, level in ((11,2),(15,2),(16,3)):
            self.lib.save(dict(id=ident, title="My story", body=" ".join(["word"]*count)))
            self.assertEqual((entry()["level"], entry()["wordCount"]), (level,count))
        self.lib = service.PracticeStore(self.root).library
        self.assertEqual(entry()["category"], "mine")
        self.assertEqual(entry()["title"]["en"], "My story")
        self.assertIsNone(entry()["source"])
        self.lib.remove(ident)
        self.assertNotIn(ident, {row["id"] for row in self.lib.snapshot()})
        with self.store._transaction() as db:
            self.assertEqual(db.execute("SELECT deleted FROM texts WHERE id=?", (ident,)).fetchone(), (1,))
        with self.assertRaises(service.InputError):
            self.lib.save(dict(id=ident,body=body))
        for invalid in ("", "12345", "我", "a"*6001, []):
            with self.assertRaises(service.InputError):
                self.lib.save({"body":invalid})
        self.assertTrue(library.preview("x"*6000)["valid"])

    def test_author_check_exit_codes_and_warnings(self):
        path = self.root / "library.json"
        row = dict(library.read_catalog()[0][0], text="Count 12 qzxyq.", level=3, sample=None)
        def run(catalog):
            path.write_text(catalog, encoding="utf-8")
            return subprocess.run([sys.executable, "-I", "-B", "-X", "utf8", str(ROOT/"tools/check_library.py"), str(path)],
                                  capture_output=True, text=True, encoding="utf-8", check=False)
        result = run(json.dumps({"version":1, "texts":[row]}))
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("12@7", result.stdout)
        self.assertEqual(result.stdout.count("WARNING:"), 3)
        for payload in ("{", json.dumps({"version":1, "texts":[row,row]})):
            result = run(payload)
            self.assertNotEqual(result.returncode, 0)
            self.assertIn("ERROR:", result.stdout)

    def test_concurrent_practice_saves_share_one_text(self):
        from concurrent.futures import ThreadPoolExecutor
        with ThreadPoolExecutor(max_workers=4) as pool:
            saved = list(pool.map(self.lib.save, [{"body":"Read this.\r\nTry it again."}]*4))
        self.assertEqual(len({r["id"] for r in saved}), 1)
        self.assertEqual([r["body"] for r in self.lib.snapshot() if r["category"]=="mine"], ["Read this.\nTry it again."])

    def test_read_only_and_source_round_trip(self):
        originals, _ = library.read_catalog()
        items = {r["id"]:r for r in self.lib.snapshot()}
        for original in originals:
            item = items[original["id"]]
            self.assertEqual(item["sourceType"], "builtin")
            self.assertEqual(item["source"], original["source"])
            self.assertEqual(item["demo"], "recording" if original["sample"] else "synthetic")
        row = originals[0]
        self.assertEqual(self.lib.save({"body":row["text"]})["id"], row["id"])
        with self.assertRaises(service.InputError):
            self.lib.save(dict(id=row["id"],body="Try this."))
        with self.assertRaises(service.InputError):
            self.lib.remove(row["id"])
        with self.store._transaction() as db:
            self.assertEqual(db.execute("SELECT count(*) FROM texts").fetchone()[0], 0)

    def test_scores_match_example_key_and_effective_assessment(self):
        body = "Some words.\nMore words."
        ident = self.lib.save({"body":body.replace("\n","\r\n")})["id"]
        def put(db, text, score, day, reliable=True):
            i = str(uuid4())
            db.execute("INSERT INTO attempts VALUES(?,?,?,?,?,?)",
                       (i,text,service.reference_key(text),f"2026-12-0{day}T10:00:00Z",
                        json.dumps(dict(reliable=reliable,scores={"total":score})), "{}"))
            return i
        with self.store._transaction() as db:
            i = put(db, " "+body.replace("\n","\r\n")+" ", 90, 1)
            db.execute("INSERT INTO assessment_versions VALUES(?,?,?,?)",
                       (i,gb_reference.PROFILE,json.dumps(dict(reliable=True,scores={"total":83})), "{}"))
            put(db, body, 72, 2)
            put(db, body, 99, 3, False)
            put(db, body.lower(), 100, 4)
            db.execute("INSERT INTO example_tracks VALUES(?,?,?,?)", (str(uuid4()), body, "", "{}"))
        row = next(r for r in self.lib.snapshot() if r["id"]==ident)
        self.assertEqual((row["bestTotal"], row["lastPracticed"], row["demo"]), (83, "2026-12-02T10:00:00Z", "recording"))

    def test_phone_cache_is_content_based_and_dictionary_only(self):
        ident = self.lib.save({"body":"Think thin think qzxyq 123."})["id"]
        with patch.object(library, "phone_counts", wraps=library.phone_counts) as count, \
             patch.object(gb_reference.demo_voices, "british_ipa", side_effect=AssertionError("G2P")):
            first = self.lib.snapshot()
            before = count.call_count
            self.assertEqual(next(r for r in first if r["id"]==ident)["phoneCounts"]["θ"], 3)
            self.lib.save(dict(id=ident, title="Changed title", body="Think thin think qzxyq 123."))
            self.lib.snapshot()
            self.assertEqual(count.call_count, before)
            self.lib.save(dict(id=ident,body="The sheet."))
            second = self.lib.snapshot()
            self.assertEqual(count.call_count, before+1)
            self.assertEqual(next(r for r in second if r["id"]==ident)["phoneCounts"]["ʃ"], 1)
