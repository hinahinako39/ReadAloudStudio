from contextlib import closing
import json
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch
from uuid import uuid4

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0,str(ROOT/"engine"))
import drills
import gb_reference
import service


class MinimalPairCatalogTests(unittest.TestCase):
    def test_all_pairs_are_dictionary_minimal_pairs(self):
        lexicon = {}
        for line in (ROOT/"engine/lexicons/en_UK.txt").read_text(encoding="utf-8").splitlines():
            word, raw = line.split("\t")
            lexicon[word] = {drills.units(f) for f in raw.strip("/").split(",")}
        excluded = set("thy phi lathe wan kook kooky math shall been".split())
        spellings = {}
        self.assertEqual(len(drills.catalog()), 12)
        for group in drills.catalog():
            with self.subTest(group=group["id"]):
                pairs = group["pairs"]
                self.assertTrue(6 <= len(pairs) <= 20)
                spellings[group["id"]] = {(p["target"], p["contrast"]) for p in pairs}
                self.assertEqual(len(spellings[group["id"]]), len(pairs))
                scores = [p["minZipf"] for p in pairs]
                self.assertEqual(scores, sorted(scores,reverse=True))
                extras = {"th-f": {("thaw","four"), ("thrill","frill"), ("oath","oaf"), ("sheath","sheaf")},
                          "dh-d": {("those","doze"), ("worthy","wordy"), ("breathes","breeds"), ("loathe","load")}}.get(group["id"], set())
                self.assertLessEqual(extras, spellings[group["id"]])
                automatic = [p for p in pairs if (p["target"], p["contrast"]) not in extras]
                if min(p["minZipf"] for p in automatic) < 3.5:
                    self.assertEqual(len(automatic), 6)
                for pair in pairs:
                    left, right = (drills.units(pair[k]) for k in ("targetIpa", "contrastIpa"))
                    for key, form in (("target",left),("contrast",right)):
                        self.assertRegex(pair[key], r"^[a-z]{2,}$")
                        self.assertNotIn(pair[key], excluded)
                        self.assertIn(form, lexicon[pair[key]])
                    if group["id"] == "final-td":
                        self.assertEqual(left[:-1], right)
                        self.assertIn(left[-1], ("t","d"))
                    else:
                        self.assertEqual(len(left),len(right))
                        self.assertEqual([(a,b) for a,b in zip(left,right) if a!=b], [(group["target"],group["contrast"])])

        self.assertLessEqual({("seethe", "sees"), ("teething", "teasing"), ("writhe", "rise")}, spellings["dh-z"])
        self.assertLessEqual({("would", "wooed"), ("should", "shooed"), ("could", "cooed")}, spellings["foot-goose"])

    def test_no_homophones_on_either_side_of_a_set(self):
        pairs_by_id = {}
        for group in drills.catalog():
            pairs = group["pairs"]
            pairs_by_id[group["id"]] = {(p["target"], p["contrast"]) for p in pairs}
            for side in ("targetIpa", "contrastIpa"):
                with self.subTest(group=group["id"], side=side):
                    sounds = [drills.units(p[side]) for p in pairs]
                    self.assertEqual(len(set(sounds)), len(sounds))

        # The rarer spelling can tie on the pair's minimum Zipf (e.g. seethe–seize).
        preferred = {"th-s": {("thought", "sort"), ("fourth", "force"), ("thumb", "some")},
                     "dh-d": {("their", "dare")}, "r-l": {("right", "light")},
                     "long-i": {("steel", "still")}, "sh-s": {("she", "see")}, "dh-z": {("seethe", "sees")}}
        for group, examples in preferred.items():
            self.assertLessEqual(examples, pairs_by_id[group])

    def test_every_word_has_one_reading_across_the_three_british_sources(self):
        merged = gb_reference._lexicon()
        for group in drills.catalog():
            for pair in group["pairs"]:
                for side in ("target", "contrast"):
                    word = pair[side]
                    with self.subTest(group=group["id"], word=word):
                        forms = {tuple("e" if p == "ɛ" else p for p in form) for form in merged[word]}
                        self.assertEqual(forms, {drills.units(pair[side + "Ipa"])})


class DrillTests(unittest.TestCase):
    def setUp(self):
        tmp=tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.store=service.PracticeStore(Path(tmp.name))
        self.group=drills.catalog()[0]
        self.pair=next(p for p in self.group["pairs"] if p["target"]=="think")

    def request(self, slot=0, session=None, pair=None):
        pair=pair or self.pair
        return {"id":str(uuid4()),"setId":"th-s","word":pair["target"],"contrastWord":pair["contrast"],
                "target":"θ","contrast":"s","sessionId":session or str(uuid4()),"slot":slot}

    def score(self, pair, risk, heard, reliable=True):
        expected=drills.units(pair["targetIpa"])
        phones=[{"expected":e,"risk":0,"heard":e} for e in expected]
        phones[drills.position(pair)].update(risk=risk,heard=heard)
        return {"reliable":reliable,"words":[{"phones":phones}],"reasons":[]}

    def test_threshold_alignment_and_specific_contrast(self):
        for risk,heard,correct,alternative in ((.499,"s",True,None),(.5,"s",False,"sink"),(.9,"f",False,None)):
            out=drills.assess_phone(self.score(self.pair,risk,heard),self.pair)
            self.assertEqual((out["correct"],out["soundsLike"],out["heard"],out["risk"]),(correct,alternative,heard,risk))
        repeated={"targetIpa":"tɛst","contrastIpa":"tɛs","contrast":"test fixture"}
        out=drills.assess_phone(self.score(repeated,.8,""),repeated)
        self.assertEqual((out["correct"],out["soundsLike"]),(False,"test fixture"))
        for scored in (self.score(self.pair,0,"θ",False),{"reliable":True,"words":[{"phones":[]}]}):
            out=drills.assess_phone(scored,self.pair)
            self.assertIsNone(out["correct"]);self.assertFalse(out["reliable"]);self.assertTrue(out["reasons"])

    def test_dedup_cleanup_history_stats_and_round_completion(self):
        session=str(uuid4())
        for i,pair in enumerate(self.group["pairs"][:6]):
            listen=self.request(i,session,pair) | {"correct":i!=0}
            self.store.drills.listen(listen); self.store.drills.listen(listen)
            read=self.request(i,session,pair)
            draft=self.store.data/"drafts"/(read["id"]+".wav")
            draft.touch()
            with patch.object(self.store,"_score_recording",return_value=(self.score(pair,0,"θ"),"","")) as score:
                self.assertTrue(self.store.drills.assess(read)["correct"])
                self.store.drills.assess(read);score.assert_called_once()
            self.assertFalse(draft.exists())
            summary=self.store.drills.summary()["sets"][0]
            self.assertEqual(summary["completedToday"],i==5)
        self.assertAlmostEqual(summary["listenAccuracy"],5/6);self.assertEqual(summary["readAccuracy"],1)
        self.assertTrue(summary["lastPractised"])
        self.assertEqual(self.store.history(),[])
        volume=self.store.stats()["practice"]
        self.assertEqual((volume["attempts"],volume["today"]["sentences"],volume["streak"]),(0,0,0))
        self.assertEqual(list((self.store.data/"recordings").iterdir()),[])
        with closing(self.store.connect()) as db:
            self.assertEqual(db.execute("SELECT count(*) FROM drill_results").fetchone()[0],12)
            self.assertEqual(db.execute("SELECT count(*) FROM assessment_versions").fetchone()[0],0)
        with self.assertRaises(drills.DrillError):
            self.store.drills.listen(self.request(0,session) | {"correct":True})

    def test_unreliable_can_retry_and_partial_rounds_do_not_combine(self):
        for i in range(6):
            self.store.drills.listen(self.request(i) | {"correct":False})
        read=self.request()
        path=self.store.data/"drafts"/(read["id"]+".wav");path.touch()
        with patch.object(self.store,"_score_recording",return_value=({"reliable":False,"reasons":["silent"]},"","")):
            self.assertIsNone(self.store.drills.assess(read)["correct"])
        self.assertFalse(path.exists())
        self.assertIsNone(self.store.drills.summary()["sets"][0]["readAccuracy"])
        retry=read | {"id":str(uuid4())};(path.parent/(retry["id"]+".wav")).touch()
        with patch.object(self.store,"_score_recording",return_value=(self.score(self.pair,.5,"s"),"","")):
            self.assertEqual(self.store.drills.assess(retry)["soundsLike"],"sink")
        self.assertFalse(self.store.drills.summary()["sets"][0]["completedToday"])
        for bad in ({"word":"two words"},{"target":"v"},{"slot":7},{"contrastWord":"unlisted"}):
            with self.assertRaises(drills.DrillError):
                self.store.drills.assess(read|bad)
        with self.assertRaises(drills.DrillError):
            self.store.drills.listen(self.request() | {"correct":1})

    def test_listen_records_played_contrast_and_rejects_conflicting_replays(self):
        req = self.request() | {"word": "sink", "pairWord": "think", "correct": False}
        self.assertEqual(self.store.drills.listen(req), {"correct": False})
        with closing(self.store.connect()) as db:
            row = db.execute("SELECT word,correct FROM drill_results WHERE id=?", (req["id"],)).fetchone()
            self.assertEqual(row, ("sink", 0))
        for conflict in ({"correct": True}, {"word": "other"}, {"pairWord": "thumb"}):
            with self.assertRaises(drills.DrillError):
                self.store.drills.listen(req | conflict)

    def test_minimal_request_and_scoring_failure_cleanup(self):
        req={k:v for k,v in self.request().items() if k in ("id","word","target","contrast")}
        path=self.store.data/"drafts"/(req["id"]+".wav");path.touch()
        with patch.object(self.store,"_score_recording",side_effect=RuntimeError("test scorer")):
            with self.assertRaises(RuntimeError):
                self.store.drills.assess(req)
        self.assertFalse(path.exists())
        self.assertEqual(self.store.history(),[])
