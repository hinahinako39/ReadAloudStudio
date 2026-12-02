"""Local minimal-pair exercises. Drill evidence lives outside passage and sentence history."""
from datetime import datetime, timezone
from functools import lru_cache
import json
import math
from pathlib import Path

from gb_reference import _tokens


class DrillError(ValueError):
    pass


@lru_cache(maxsize=1)
def catalog():
    path = Path(__file__).with_name("data") / "minimal_pairs.json"
    return json.loads(path.read_text(encoding="utf-8"))["sets"]


def units(ipa):
    return tuple("e" if p == "ɛ" else p for p in _tokens(ipa))


def position(pair):
    target, other = units(pair["targetIpa"]), units(pair["contrastIpa"])
    return next((i for i, (a, b) in enumerate(zip(target, other)) if a != b), len(target) - 1)


def assess_phone(result, pair):
    def uncertain():
        return {"correct": None, "risk": None, "heard": "", "soundsLike": None, "reliable": False,
                "reasons": result.get("reasons") or ["Target sound could not be aligned."]}
    word = next(iter(result.get("words", [])), {})
    if not result.get("reliable") or word.get("guessed") or word.get("missing"):
        return uncertain()
    expected, other = units(pair["targetIpa"]), units(pair["contrastIpa"])
    pos = position(pair)
    phones = word.get("phones", [])
    actual = tuple("".join(units(p.get("expected") or "")) for p in phones)
    # The scorer can select an alternative dictionary form. Keep the distinguishing
    # occurrence (especially the final stop), even if an earlier vowel changed.
    if len(expected) != len(other):
        index = len(actual) - 1
    elif len(actual) == len(expected) and actual[pos] == expected[pos]:
        index = pos
    else:
        matches = [i for i, phone in enumerate(actual) if phone == expected[pos]]
        if len(matches) != expected.count(expected[pos]):
            return uncertain()
        index = matches[expected[:pos].count(expected[pos])]
    if index < 0 or actual[index] != expected[pos]:
        return uncertain()
    phone = phones[index]
    risk = phone.get("risk")
    if not isinstance(risk, (int, float)) or not math.isfinite(risk):
        return uncertain()
    heard = phone.get("heard") or ""
    correct = risk < .5
    contrast = ("".join(units(heard)) == other[pos] if len(expected) == len(other)
                else heard in ("", "∅", "sil", "<blank>", "missing"))
    return {"correct": correct, "risk": risk, "heard": heard, "soundsLike": pair["contrast"] if not correct and contrast else None,
            "reliable": True, "reasons": []}


class DrillStore:
    def __init__(self, store, canonical_id, db):
        self.store = store
        self.canonical_id = canonical_id
        db.execute("""CREATE TABLE IF NOT EXISTS drill_results (
            id TEXT PRIMARY KEY, set_id TEXT NOT NULL, word TEXT NOT NULL, mode TEXT NOT NULL,
            correct INTEGER, created TEXT NOT NULL, session_id TEXT, slot INTEGER,
            contrast_word TEXT NOT NULL, result_json TEXT NOT NULL)""")
        db.execute("""CREATE UNIQUE INDEX IF NOT EXISTS drill_slot ON drill_results(session_id,mode,slot)
                      WHERE session_id IS NOT NULL AND correct IS NOT NULL""")
        db.execute("CREATE INDEX IF NOT EXISTS drill_recent ON drill_results(set_id,mode,created DESC)")

    def identity(self, request, mode):
        identifier = self.canonical_id(request.get("id"))
        word = request.get("word")
        session, slot = request.get("sessionId"), request.get("slot")
        if session is not None or slot is not None:
            session = self.canonical_id(session)
            if type(slot) is not int or not 0 <= slot < 6:
                raise DrillError("Invalid exercise position.")
        for group in catalog():
            if request.get("setId") not in (None, group["id"]):
                continue
            for pair in group["pairs"]:
                if request.get("contrastWord") not in (None, pair["contrast"]):
                    continue
                if mode == "read":
                    if word != pair["target"]:
                        continue
                    a, b = group["target"], group["contrast"]
                    if a == "t/d":
                        if request.get("target") not in (a, units(pair["targetIpa"])[-1]) or request.get("contrast") not in (b, ""):
                            continue
                    elif (request.get("target"), request.get("contrast")) != (a, b):
                        continue
                else:
                    if request.get("setId") != group["id"] or request.get("pairWord") not in (None, pair["target"]):
                        continue
                    if word not in (pair["target"], pair["contrast"]):
                        continue
                return (identifier, group["id"], word, mode, session, slot, pair["contrast"]), pair
        raise DrillError("Unknown minimal pair.")

    @staticmethod
    def existing(db, key):
        row = db.execute("""SELECT id,set_id,word,mode,session_id,slot,contrast_word,result_json
                            FROM drill_results WHERE id=?""", (key[0],)).fetchone()
        if row and row[:-1] != key:
            raise DrillError("Exercise identifier already used.")
        return json.loads(row[-1]) if row else None

    def save(self, key, result):
        with self.store._transaction() as db:
            db.execute("""INSERT OR IGNORE INTO drill_results
                          (id,set_id,word,mode,session_id,slot,contrast_word,correct,created,result_json)
                          VALUES (?,?,?,?,?,?,?,?,?,?)""", (*key, result["correct"], datetime.now(timezone.utc).isoformat(),
                                                          json.dumps(result, ensure_ascii=False)))
            saved = self.existing(db, key)
            if saved != result:
                raise DrillError("Exercise already answered.")
            return saved

    def listen(self, request):
        if type(request.get("correct")) is not bool or request.get("mode", "listen") != "listen":
            raise DrillError("Invalid listening result.")
        key, _ = self.identity(request, "listen")
        return self.save(key, {"correct": request["correct"]})

    def assess(self, request):
        key, pair = self.identity(request, "read")
        draft = self.store.data / "drafts" / (key[0] + ".wav")
        with self.store.assessment_lock:
            with self.store._transaction() as db:
                previous = self.existing(db, key)
            if previous is not None:
                draft.unlink(missing_ok=True)
                return previous
            if not draft.is_file():
                raise DrillError("Recording not found.")
            try:
                scored, _, _ = self.store._score_recording(key[0], key[2], draft)
                return self.save(key, assess_phone(scored, pair))
            finally:
                draft.unlink(missing_ok=True)

    def summary(self):
        with self.store._transaction() as db:
            rates = {(g, m): rate for g, m, rate in db.execute("""
                SELECT set_id,mode,avg(correct) FROM (
                  SELECT set_id,mode,correct,row_number() OVER
                    (PARTITION BY set_id,mode ORDER BY created DESC,id) AS n
                  FROM drill_results WHERE correct IS NOT NULL
                ) WHERE n<=6 GROUP BY set_id,mode""")}
            dates = dict(db.execute("SELECT set_id,date(max(created),'localtime') FROM drill_results GROUP BY set_id"))
            complete = {r[0] for r in db.execute("""SELECT set_id FROM drill_results
                WHERE session_id IS NOT NULL AND correct IS NOT NULL GROUP BY set_id,session_id
                HAVING count(*)=12 AND date(max(created),'localtime')=date('now','localtime')""")}
        return {"sets": [dict(group, listenAccuracy=rates.get((group["id"], "listen")),
                              readAccuracy=rates.get((group["id"], "read")), lastPractised=dates.get(group["id"]),
                              completedToday=group["id"] in complete) for group in catalog()]}
