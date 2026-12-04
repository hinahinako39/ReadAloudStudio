from datetime import date, datetime, time, timedelta, timezone
import json
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch
from uuid import uuid4

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "engine"))
import gb_reference
import service
import wordbook


def instant(day, hour=12, minute=0):
    return datetime.combine(day, time(hour, minute)).astimezone(timezone.utc)


def token(text, index=0, **values):
    return dict({"text": text, "index": index, "flagged": True, "ipa": "", "phones": []}, **values)


class WordbookTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.today = date.today()
        self.open()

    def open(self):
        self.store = service.PracticeStore(self.root)
        self.book = self.store.wordbook
        self.book.clock = lambda: instant(self.today)

    def save(self, words, reference="Think again.", when=None, **fields):
        identifier = str(uuid4())
        report = dict(id=identifier, reference=reference, sentenceKey=service.reference_key(reference),
                      created=(when or instant(self.today)).isoformat(), reliable=True, words=words)
        report.update(fields)
        (self.root / "drafts" / (identifier + ".wav")).touch()
        with patch.object(self.store, "_score_recording", return_value=(report, json.dumps(report), "{}")):
            self.store.assess(dict(id=identifier, reference=reference))
        return report

    def review(self, correct=True, reliable=True, identifier=None, **evidence):
        identifier = identifier or str(uuid4())
        path = self.root / "drafts" / (identifier + ".wav")
        path.touch()
        word = token("think", start=0.1, end=0.5, flagged=not correct)
        report = dict(reliable=reliable, reasons=[] if reliable else ["recording silent"], words=[word | evidence])
        with patch.object(self.store, "_score_recording", return_value=(report, "{}", "{}")):
            result = self.book.review(dict(id=identifier, word="Think"))
        self.assertFalse(path.exists())
        return result

    def enrol(self):
        self.save([token("think")])
        self.save([token("Think")])

    def test_distinct_takes_reliable_sections_and_marking(self):
        sound = dict(expected="θ", heard="s", risk=.5)
        one = self.save([token("think"), token("think", 1)], "Think, think.", when=instant(self.today, 8))
        self.store.assess(dict(id=one["id"], reference=one["reference"]))
        self.assertEqual(self.book.snapshot()["total"], 0)
        source = "Think again. Think later!"
        sections = [dict(reference="Think again.", firstWord=0, wordCount=2, reliable=False),
                    dict(reference="Think later!", transcript="Sink later", firstWord=2, wordCount=2, reliable=True)]
        self.save([token("think"), token("again", 1), token("think", 2, flagged=False, phones=[sound, dict(expected="ɪ")]),
                   token("later", 3, guessed=True)], source, sections=sections, reliable=False)
        book = self.book.snapshot()
        entry, = book["due"]
        self.assertEqual((entry["word"], entry["flagged"], entry["phone"], entry["sentence"], entry["position"]),
                         ("think", 3, "θ", "Think later!", 0))
        self.assertTrue(entry["ipa"])
        self.assertEqual((entry["box"], entry["due"], book["mastered"]), (1, self.today.isoformat(), 0))

    def test_exclusions_and_null_candidates(self):
        words = ["AND", "are", "it’s", "A", "x", "2026", "2nd", "river", "meadow", "north", "blue"]
        for _ in range(2):
            self.save([token(w, i, guessed=w=="meadow", missing=w=="north", flagged=w not in ("north", "blue"),
                             phones=[dict(risk=.99, expected="u", heard="u")] if w=="blue" else []) for i,w in enumerate(words)])
            self.save([token("light")], reliable=False)
        book = self.book.snapshot()
        self.assertEqual({e["word"] for e in book["due"]}, {"river","north"})
        self.assertTrue(all(e["phone"] is None for e in book["due"]))

    def test_30_local_dates_including_midnight(self):
        first = self.today - timedelta(days=29)
        self.save([token("early")], when=instant(first, 0) - timedelta(seconds=1))
        self.save([token("early")], when=instant(self.today, 0))
        self.save([token("meadow")], when=instant(first, 0))
        self.save([token("meadow")], when=instant(self.today, 0))
        self.assertEqual([e["word"] for e in self.book.snapshot()["due"]], ["meadow"])

    def test_intervals_mastery_restart_and_isolation(self):
        self.enrol()
        history = self.store.history()
        volume = self.store.stats(7)["practice"]
        for box, delay in [(2, 2), (3, 4), (4, 8), (5, 16)]:
            identifier = str(uuid4())
            grade = self.review(identifier=identifier)
            due = self.today + timedelta(days=delay)
            self.assertEqual((grade["box"], grade["due"], grade["interval"]), (box, due.isoformat(), delay))
            self.assertEqual(self.book.review(dict(id=identifier, word="think")), grade)
            self.assertEqual(self.book.snapshot()["reviewedToday"], 1)
            self.assertEqual(self.book.snapshot()["due"], [])
            self.today = due - timedelta(days=1)
            self.assertEqual(self.book.snapshot()["tomorrow"], 1)
            self.today = due
            self.open()
            self.assertEqual(len(self.book.snapshot()["due"]), 1)
        self.assertTrue(self.review()["mastered"])
        self.open()
        book = self.book.snapshot()
        self.assertEqual((book["total"], book["mastered"], book["due"], book["words"][0]["reviews"]), (1,1,[],5))
        self.assertEqual(self.store.history(), history)
        self.assertEqual(self.store.stats(7)["practice"], volume)
        self.assertEqual(len(list((self.root / "recordings").iterdir())), 2)

    def test_lapse_and_unreliable_retry(self):
        self.enrol()
        self.review()
        self.today += timedelta(days=2)
        before = self.book.snapshot()["due"]
        uncertain = self.review(reliable=False)
        self.assertIsNone(uncertain["correct"])
        self.assertEqual(self.book.snapshot()["due"], before)
        self.assertEqual(self.book.snapshot()["reviewedToday"], 0)
        grade = self.review(correct=False)
        self.assertEqual((grade["correct"], grade["box"], grade["interval"]), (False,1,1))
        entry, = self.book.snapshot()["words"]
        self.assertEqual((entry["lapses"], entry["reviews"], entry["due"]), (1,2,(self.today+timedelta(days=1)).isoformat()))
        with self.assertRaises(wordbook.WordbookError):
            self.review()

    def test_unaligned_isolated_word_never_advances_or_lapses(self):
        self.enrol()
        before = self.book.snapshot()
        for evidence in (dict(guessed=True), dict(missing=True), dict(start=None), dict(end=0.1), dict(text="thin")):
            with self.subTest(evidence=evidence):
                result = self.review(correct=False, **evidence)
                self.assertFalse(result["reliable"])
                self.assertIsNone(result["correct"])
                self.assertEqual(self.book.snapshot(), before)

    def test_delete_and_two_new_takes(self):
        self.enrol()
        self.book.remove("THINK")
        self.open()
        self.assertEqual(self.book.snapshot()["total"], 0)
        self.today += timedelta(days=1)
        self.save([token("think")])
        self.assertEqual(self.book.snapshot()["total"], 0)
        self.save([token("think")])
        self.assertEqual(self.book.snapshot()["words"][0]["flagged"], 2)

    def test_upgrade_and_rescore_use_one_effective_assessment(self):
        first = self.save([token("think", flagged=False)])
        self.save([token("think")])
        fixed = dict(first, words=[token("think")], referenceProfile=gb_reference.PROFILE)
        with patch.object(self.store, "_score_recording", return_value=(fixed, json.dumps(fixed), "{}")):
            self.store.rescore({"id": first["id"]})
            self.store.rescore({"id": first["id"]})
        self.assertEqual(self.book.snapshot()["words"][0]["flagged"], 2)
        with self.store._transaction() as db:
            for table in ("wordbook", "wordbook_marks", "wordbook_reviews", "wordbook_removed"):
                db.execute("DROP TABLE " + table)
        self.open()
        self.assertEqual(self.book.snapshot()["words"][0]["flagged"], 2)

    def test_mark_migration_preserves_recordings_and_reviewed_cards(self):
        self.enrol()
        self.review()
        for _ in range(2):
            self.save([token("spoke")], "Spoke.")
        before = self.book.snapshot()
        self.assertEqual(before["total"], 2)
        with self.store._transaction() as db:
            db.execute("UPDATE attempts SET result_json=json_set(result_json,'$.words[0].flagged',json('false'))")
            originals = db.execute("SELECT result_json,raw_json FROM attempts ORDER BY id").fetchall()
            db.execute("PRAGMA user_version=0")
        self.open()
        self.open()
        entry, = self.book.snapshot()["words"]
        self.assertEqual((entry["word"],entry["reviews"],entry["box"],entry["flagged"]),("think",1,2,0))
        with self.store._transaction() as db:
            self.assertEqual(db.execute("SELECT result_json,raw_json FROM attempts ORDER BY id").fetchall(), originals)


if __name__ == "__main__":
    unittest.main()
