"""Statistics fixtures use explicit instants and calendars. No speech models or recordings are needed."""
import json
import sys
import tempfile
import unittest
from concurrent.futures import ThreadPoolExecutor
from contextlib import closing
from datetime import datetime, timedelta, timezone
from pathlib import Path
from threading import Barrier
from time import sleep
from unittest.mock import Mock, patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "engine"))
from practice_stats import RP_PHONES, calculate_stats

UTC = timezone.utc
SG = timezone(timedelta(hours=8))
NOW = datetime(2026, 12, 2, 8, tzinfo=UTC)
DAY = timedelta(days=1)


def phone(expected="θ", risk=0, heard=""):
    return {"expected": expected, "risk": risk, "heard": heard}


def word(index, text, *phones, **flags):
    return {"index": index, "text": text, "phones": list(phones), **flags}


def take(ago, *words, reliable=True, total=75, duration=2.5, **fields):
    return {"created": (NOW - ago * DAY).isoformat(), "duration": duration, "reliable": reliable,
            "scores": {"total": total} if total is not None else {}, "words": list(words), **fields}


def stats(*results, zone=SG):
    return calculate_stats(results, 7, NOW, lambda stamp: stamp.astimezone(zone).date())


def by_phone(report):
    return {p["phone"]: p for p in report["phonemes"]}


class StatisticsTests(unittest.TestCase):
    def test_reliable_evidence_and_complete_activity(self):
        marked = phone(risk=.8, heard="s")
        passage = take(1, word(8, "Outside", marked), word(5, "Keep", marked, flagged=True), word(6, "Skip", marked),
                       word(4, "Guess", marked, guessed=True), word(3, "Miss", marked, missing=True),
                       word(2, "Outside", marked), reliable=False, total=100, sections=[
                           {"firstWord": 3, "wordCount": 3, "reliable": True},
                           {"firstWord": 6, "wordCount": 2, "reliable": False}])
        report = stats(take(0, word(0, "Keep", phone()), total=65),
                       take(2, word(0, "Unreliable", marked), reliable=False, total=99), passage)
        self.assertEqual((report["practice"]["attempts"], report["practice"]["streak"]), (3, 3))
        self.assertEqual(sum(d["seconds"] for d in report["practice"]["daily"]), 7.5)
        self.assertEqual(report["practice"]["averageTotal"], 65)
        self.assertEqual((by_phone(report)["θ"]["occurrences"], by_phone(report)["θ"]["problems"]), (2, 1))
        self.assertEqual(report["words"], [{"word":"keep", "seen":2, "flagged":1,
                                           "lastFlagged":"2026-12-01", "phone":"θ"}])

    def test_daily_reliable_sentences_including_retake_across_local_midnight(self):
        # 16:00 UTC is local midnight. A reliable section counts even if the passage total is pending.
        passage = take(0, reliable=False, sections=[
            {"firstWord": i, "wordCount": 1, "reliable": ok} for i, ok in enumerate((True, False, True))],
            created="2026-12-01T16:05:00Z")
        retake = take(0, sentencePractice={"sectionIndex": 1}, created="2026-12-01T16:30:00Z")
        earlier = take(0, created="2026-12-01T15:59:59Z")
        pending = take(0, reliable=False)
        rows = [earlier, passage, retake, pending, take(0)]
        practice = stats(*rows)["practice"]
        self.assertEqual(practice["today"], {"attempts": 4, "sentences": 4})
        self.assertEqual([row["sentences"] for row in practice["daily"]], [0, 0, 0, 0, 0, 1, 4])
        short = calculate_stats(rows, 1, NOW, lambda stamp: stamp.astimezone(SG).date())["practice"]
        self.assertEqual(short["today"], practice["today"])
        self.assertEqual(stats(earlier)["practice"]["today"], {"attempts": 0, "sentences": 0})
        self.assertEqual(stats(take(0, sections=[{"reliable": False}]))["practice"]["today"]["sentences"], 0)
        # Older summaries can retain a reliable section without word alignment.
        unaligned = stats(take(0, word(0, "Test", phone()), sections=[{"reliable": True}]))
        self.assertEqual(unaligned["practice"]["today"]["sentences"], 1)
        self.assertEqual(by_phone(unaligned)["θ"]["occurrences"], 0)

    def test_threshold_confusions_and_example_limits(self):
        phones = [phone(risk=.499, heard="x"), phone(risk=.5, heard=""), phone(risk=.5, heard="θ")]
        phones += [phone(risk=.5, heard=h) for h in "ssffzdtkb"]
        report = stats(take(0, *(word(i, f"W{i:02}", p, flagged=True) for i, p in enumerate(phones))))
        th = by_phone(report)["θ"]
        self.assertEqual((th["occurrences"], th["problems"], th["reliable"]), (12, 10, True))
        self.assertAlmostEqual(th["accuracy"], 2 / 12)
        self.assertEqual(th["confusions"], [{"heard":h, "count":n} for h,n in
                                             [("f",2),("s",2),("b",1),("d",1),("k",1)]])
        self.assertEqual(th["words"], [{"word":f"w{i:02}", "count":1} for i in (1,3,4,5,6)])
        self.assertEqual(len(report["words"]), 12)

    def test_full_rp_map_other_and_weakest(self):
        phones = [phone("θ", 1, "s")] * 9 + [phone("ð", 1, "z")] * 10
        phones += [phone("ɚ", 1, "ə")] * 12 + [phone("ɾ")] + [phone("v")] * 10
        phones += [phone(p) for p in ("e", "ɛ", "ɹ", "r", "iə", "ɪə", "g", "ɡ")]
        report = stats(take(0, word(0, "test", *phones, flagged=True)))
        all_phones = by_phone(report)
        self.assertEqual(len(set(RP_PHONES)), 44)
        self.assertEqual(set(all_phones), set(RP_PHONES) | {"other"})
        self.assertFalse(all_phones["θ"]["reliable"])
        self.assertIsNone(all_phones["p"]["accuracy"])
        self.assertEqual(report["weakest"], ["ð", "v"])
        self.assertEqual(report["phonemes"][-1]["phone"], "other")
        self.assertEqual(all_phones["other"]["occurrences"], 13)
        for symbol in ("e", "ɹ", "ɪə", "ɡ"):
            self.assertEqual(all_phones[symbol]["occurrences"], 2)
        ordered = [p["accuracy"] for p in report["phonemes"][:-1] if p["accuracy"] is not None]
        self.assertEqual(ordered, sorted(ordered))
        many = stats(take(0, word(0, "test", *[phone(p, risk) for p, bad in zip("pbtdks", range(6))
                                               for risk in [1] * bad + [0] * (10-bad)], flagged=True)))
        self.assertEqual(many["weakest"], list("skdtb"))

    def test_windows_reliable_baseline_and_delta(self):
        good, bad = phone(), phone(risk=.7, heard="s")
        report = stats(take(0, word(0, "now", *[good]*9)), take(6, word(0, "new", bad, flagged=True), total=65),
                       take(7, word(0, "prev", *[bad]*3, flagged=True), total=50),
                       take(13, word(0, "prev", *[good]*7, *[phone("v")]*9, *[phone("k")]*10), total=80),
                       take(14, word(0, "old", *[bad]*40), total=0), take(-1, total=0))
        th = by_phone(report)["θ"]
        self.assertEqual((th["accuracy"], th["previousAccuracy"]), (.9, .7))
        self.assertAlmostEqual(th["delta"], .2)
        self.assertIsNone(by_phone(report)["v"]["previousAccuracy"])
        self.assertIsNone(by_phone(report)["v"]["delta"])
        previous_only = by_phone(report)["k"]
        self.assertEqual((previous_only["accuracy"], previous_only["previousAccuracy"], previous_only["delta"]),
                         (None, 1.0, None))
        self.assertEqual(report["practice"]["averageTotal"], 70)
        self.assertEqual(report["practice"]["previousAverageTotal"], 65)
        no_baseline = stats(take(0, word(0, "now", *[good]*10)), take(7, reliable=False, total=100))
        self.assertIsNone(by_phone(no_baseline)["θ"]["previousAccuracy"])
        self.assertIsNone(by_phone(no_baseline)["θ"]["delta"])
        self.assertIsNone(no_baseline["practice"]["previousAverageTotal"])
        empty = stats()
        self.assertIsNone(empty["practice"]["averageTotal"])
        self.assertEqual((empty["practice"]["streak"], empty["weakest"], len(empty["phonemes"])), (0, [], 44))

    def test_local_midnight_and_zero_filled_days(self):
        report = stats(take(0, created="2026-12-01T16:30:00Z", duration=12.4),
                       take(0, created="2026-12-01T15:59:59+00:00", duration=1.8),
                       take(0, created="2026-11-25T16:00:00Z", duration=3),
                       take(0, created="2026-11-25T15:59:59Z"))
        daily = report["practice"]["daily"]
        self.assertEqual([d["date"] for d in daily], [(NOW.date() - n*DAY).isoformat() for n in reversed(range(7))])
        self.assertEqual([d["attempts"] for d in daily], [1,0,0,0,0,1,1])
        self.assertEqual([d["seconds"] for d in daily], [3,0,0,0,0,1.8,12.4])
        self.assertEqual(datetime.fromisoformat(report["generated"]), NOW)

    def test_calendar_uses_the_offset_of_each_instant(self):
        change = datetime(2026, 10, 25, 1, tzinfo=UTC)
        def local_day(stamp):
            offset = timedelta(hours=1) if stamp < change else timedelta(0)
            return (stamp + offset).date()
        reports = [take(0, created=stamp) for stamp in
                   ("2026-10-24T23:30:00Z", "2026-10-25T00:30:00Z", "2026-10-25T01:30:00Z",
                    "2026-10-25T23:30:00Z", "2026-10-26T00:00:00Z")]
        daily = calculate_stats(reports, 7, change + DAY, local_day)["practice"]["daily"]
        self.assertEqual([d["attempts"] for d in daily[-3:]], [0, 4, 1])

    def test_streak_today_yesterday_gap_and_history_beyond_windows(self):
        for offsets, count in [([0,0,1,2,4],3), ([1,2,3],3), ([2,3],0),
                               (list(range(22)),22), (list(range(1,23)),22)]:
            with self.subTest(offsets=offsets):
                self.assertEqual(stats(*(take(i, reliable=False) for i in offsets))["practice"]["streak"], count)

    def test_word_counts_dates_and_most_common_problem(self):
        a, b = phone("θ", .8, "s"), phone("v", .7, "f")
        report = stats(take(0, word(0, "Think", a, b, b, flagged=True), word(1, "THINK", phone())),
                       take(1, word(0, "think", b, flagged=True), word(1, "Spare", flagged=True)),
                       take(2, word(0, "think", phone(risk=.8, heard="θ"))), take(7, word(0, "Past", a)))
        self.assertEqual(report["words"], [
            {"word":"think", "seen":4, "flagged":2, "lastFlagged":"2026-12-02", "phone":"v"},
            {"word":"spare", "seen":1, "flagged":1, "lastFlagged":"2026-12-01", "phone":None}])
        self.assertEqual(by_phone(report)["v"]["words"], [{"word":"think", "count":3}])


class StoreStatsTests(unittest.TestCase):
    def setUp(self):
        import service
        self.service = service
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.store = service.PracticeStore(Path(directory.name))
        # Pin the instant, but use the machine's own calendar for the SQLite boundaries.
        class Clock(datetime):
            instant = NOW
            @classmethod
            def now(cls, tz=None):
                return cls.instant.astimezone(tz)
        self.clock = Clock
        fixed = patch.object(service, "datetime", Clock)
        fixed.start()
        self.addCleanup(fixed.stop)

    def insert(self, key, result):
        with closing(self.store.connect()) as db, db:
            db.execute("INSERT INTO attempts VALUES (?,?,?,?,?,?)",
                       (key, "fixture", "fixture", result["created"], json.dumps(result), "{}"))

    def test_effective_british_version_cache_and_original_date(self):
        source = take(0, word(0, "base", *[phone()]*10), total=95)
        self.insert("take", source)
        initial = self.store.stats(7)
        self.assertIs(initial, self.store.stats(7))
        self.assertEqual(self.store.stats(30)["days"], 30)
        self.assertIs(initial, self.store.stats(7))
        revision = take(5, word(0, "Think", *[phone(risk=.8, heard="s")]*10, flagged=True), total=42,
                        assessedAt=NOW.isoformat())
        with closing(self.store.connect()) as db, db:
            db.execute("INSERT INTO assessment_versions VALUES (?,?,?,?)",
                       ("take", self.service.gb_reference.PROFILE, json.dumps(revision), "{}"))
        updated = self.store.stats(7)
        self.assertIsNot(updated, initial)
        self.assertEqual((updated["practice"]["attempts"], updated["practice"]["averageTotal"]), (1, 42))
        self.assertEqual(updated["practice"]["daily"][-1]["attempts"], 1)
        self.assertEqual(by_phone(updated)["θ"]["confusions"], [{"heard":"s", "count":10}])
        with closing(self.store.connect()) as db, db:
            revision.update(assessedAt=(NOW + timedelta(minutes=1)).isoformat(), scores={"total":51})
            db.execute("UPDATE assessment_versions SET result_json=? WHERE attempt_id=? AND profile=?",
                       (json.dumps(revision), "take", self.service.gb_reference.PROFILE))
            db.execute("INSERT INTO assessment_versions VALUES (?,?,?,?)",
                       ("take", "other-profile", json.dumps(source), "{}"))
        self.assertEqual(self.store.stats(7)["practice"]["averageTotal"], 51)
        # Same record counts and practice date; only the latest British assessment time changes.
        with closing(self.store.connect()) as db, db:
            revision.update(assessedAt=(NOW + timedelta(minutes=2)).isoformat(), scores={"total":52})
            db.execute("UPDATE assessment_versions SET result_json=? WHERE attempt_id=? AND profile=?",
                       (json.dumps(revision), "take", self.service.gb_reference.PROFILE))
        self.assertEqual(self.store.stats(7)["practice"]["averageTotal"], 52)
        self.insert("older", take(1, total=80))
        self.assertEqual(self.store.stats(7)["practice"]["attempts"], 2)
        self.clock.instant += DAY
        rolled = self.store.stats(7)
        self.assertEqual([row["attempts"] for row in rolled["practice"]["daily"][-3:]], [1,1,0])

    def test_unbounded_streak_reads_only_dates_before_previous_window(self):
        for i in range(20):
            self.insert(str(i), take(i))
        with closing(self.store.connect()) as db, db:
            db.execute("UPDATE attempts SET result_json='unused old report' WHERE id='18'")
        report = self.store.stats(7)
        self.assertEqual((report["practice"]["streak"], report["practice"]["attempts"]), (20, 7))

    def test_get_query_routing_and_bad_days(self):
        handler = object.__new__(self.service.Handler)
        handler.authorized = lambda: True
        handler.server = Mock(store=self.store)
        def request(path):
            handler.path, handler.send_json = path, Mock()
            handler.do_GET()
            return handler.send_json.call_args.args
        for query in ["", "days=0", "days=6", "days=366", "days=-7", "days=7.0", "days=abc",
                      "days=7&days=30", "days=%207", "days=" + "9"*5000]:
            with self.subTest(query=query[:20]):
                self.assertEqual(request("/stats?" + (query or "days="))[0], 400)
        for path, days in [("/stats",30), ("/stats?days=007",7), ("/stats?days=365",365)]:
            self.assertEqual(request(path)[1]["days"], days)
        self.assertEqual(request("/history?x=1"), (200, []))
        self.assertEqual(request("/attempt/aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee?x=1")[0], 404)
        self.assertEqual(request("/attempt/invalid?x=1")[0], 400)
        with patch.object(self.service, "inference", return_value=Mock(device={"kind":"cpu"})), patch.object(self.store, "warm_reader"):
            self.assertEqual(request("/health?x=1")[1]["device"], {"kind":"cpu"})

    def test_stats_skips_speech_startup_and_concurrent_speech_shares_one_runtime(self):
        start = Barrier(4)
        def load():
            sleep(.015)
            return object()
        def request(_):
            start.wait(timeout=5)
            return self.service.inference()
        with patch.object(self.service, "_runtime", None), patch.object(self.service, "Inference", side_effect=load) as create:
            self.store.stats(30)
            create.assert_not_called()
            with ThreadPoolExecutor(max_workers=4) as workers:
                instances = list(workers.map(request, range(4)))
            create.assert_called_once()
            self.assertTrue(all(item is instances[0] for item in instances))


if __name__ == "__main__":
    unittest.main()
