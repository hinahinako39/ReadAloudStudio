"""Collect reliable reading evidence and schedule local-calendar Leitner reviews."""
from collections import Counter
from datetime import datetime, timedelta, timezone
import json
import re

import gb_reference
import pronunciation_feedback
from passages import PUNCT
from reading_hints import FUNCTION_WORDS


class WordbookError(ValueError):
    pass


INTERVALS = (1, 2, 4, 8, 16)


def spelling(value):
    text = value.translate(PUNCT).lower() if isinstance(value, str) else ""
    return text if len(text) > 1 and re.fullmatch(r"[a-z]+(?:'[a-z]+)*", text) and text not in FUNCTION_WORDS else None


def marking(word):
    """Match the desktop's Word.NeedsReview and its highest-risk Candidate."""
    if word.get("guessed"):
        return False, None
    if word.get("omission", word.get("missing")):
        return True, None
    alternatives = (p for p in word.get("phones") or () if p.get("problem")
                    and p.get("heard") and p["heard"] != p.get("expected"))
    candidate = max(alternatives, key=lambda p: p["risk"], default=None)
    return bool(word.get("review", word.get("flagged"))), candidate.get("expected") if candidate else None


def marks(report):
    report = pronunciation_feedback.annotate(report)
    words = report.get("words") or []
    indexed = {w.get("index", i): w for i, w in enumerate(words)}
    sections = report.get("sections") or [{"reference": report.get("reference", ""), "firstWord": 0,
                                          "wordCount": len(words), "reliable": report.get("reliable")}]
    for section in sections:
        if not section.get("reliable"):
            continue
        first = section["firstWord"]
        for pos in range(section["wordCount"]):
            index = first + pos
            item = indexed.get(index, {})
            word = spelling(item.get("text"))
            marked, phone = marking(item)
            if word and marked:
                yield index, word, section.get("reference") or "", pos, phone, item.get("britishIpa") or item.get("ipa") or ""


def schedule(box, correct, today):
    if correct and box == 5:
        return 5, None
    new_box = min(box + 1, 5) if correct else 1
    return new_box, (today + timedelta(days=INTERVALS[new_box - 1])).isoformat()


class Wordbook:
    def __init__(self, store, canonical_id, db):
        self.store = store
        self.canonical_id = canonical_id
        self.clock = lambda: datetime.now(timezone.utc)
        db.execute("BEGIN IMMEDIATE")
        first_install = not db.execute("SELECT 1 FROM sqlite_master WHERE type='table' AND name='wordbook'").fetchone()
        db.execute("""CREATE TABLE IF NOT EXISTS wordbook (
            word TEXT PRIMARY KEY, box INTEGER NOT NULL CHECK(box BETWEEN 1 AND 5), due TEXT,
            added TEXT NOT NULL, last_reviewed TEXT, reviews INTEGER NOT NULL DEFAULT 0,
            lapses INTEGER NOT NULL DEFAULT 0)""")
        db.execute("""CREATE TABLE IF NOT EXISTS wordbook_marks (
            attempt_id TEXT NOT NULL, token INTEGER NOT NULL, word TEXT NOT NULL, created TEXT NOT NULL,
            sentence TEXT NOT NULL, position INTEGER NOT NULL, phone TEXT, ipa TEXT NOT NULL,
            PRIMARY KEY(attempt_id,token))""")
        db.execute("CREATE INDEX IF NOT EXISTS wordbook_word_date ON wordbook_marks(word,created)")
        db.execute("CREATE TABLE IF NOT EXISTS wordbook_removed (word TEXT PRIMARY KEY, removed TEXT NOT NULL)")
        db.execute("""CREATE TABLE IF NOT EXISTS wordbook_reviews (
            id TEXT PRIMARY KEY, word TEXT NOT NULL, created TEXT NOT NULL, correct INTEGER, result_json TEXT NOT NULL)""")
        db.execute("CREATE INDEX IF NOT EXISTS wordbook_review_date ON wordbook_reviews(created)")
        version, = db.execute("PRAGMA user_version").fetchone()
        if first_install or version == 0:
            now = self.clock()
            query = store._results
            params = (gb_reference.PROFILE,)
            if first_install:
                query += " WHERE a.created >= ? AND a.created < ?"
                params += self.window(now)
            for identifier, reference, _, created, payload in db.execute(query, params):
                self.replace_marks(db, identifier, created, dict(json.loads(payload), reference=reference))
            if not first_install:
                # Only retract automatic enrolments. Keep every card the learner has reviewed.
                db.execute("""DELETE FROM wordbook WHERE reviews=0
                    AND NOT EXISTS (SELECT 1 FROM wordbook_reviews r WHERE r.word=wordbook.word)
                    AND (SELECT count(DISTINCT attempt_id) FROM wordbook_marks m WHERE m.word=wordbook.word)<2""")
            self.enrol(db, now)
            if version == 0:
                db.execute("PRAGMA user_version=1")

    def window(self, now):
        today = now.astimezone().date()
        return self.store._midnight_utc(today - timedelta(days=29)), self.store._midnight_utc(today + timedelta(days=1))

    @staticmethod
    def replace_marks(db, identifier, created, report):
        db.execute("DELETE FROM wordbook_marks WHERE attempt_id=?", (identifier,))
        db.executemany("""INSERT INTO wordbook_marks(attempt_id,created,token,word,sentence,position,phone,ipa)
            SELECT ?,?,?,?,?,?,?,? WHERE NOT EXISTS (SELECT 1 FROM wordbook_removed WHERE word=? AND removed>=?)""",
            ((identifier, created, token, word, sentence, pos, phone, ipa, word, created)
             for token, word, sentence, pos, phone, ipa in marks(report)))

    def enrol(self, db, now, attempt=None):
        lo, hi = self.window(now)
        sql = """INSERT OR IGNORE INTO wordbook(word,box,due,added)
                 SELECT word,1,?,? FROM wordbook_marks WHERE created>=? AND created<?"""
        args = [now.astimezone().date().isoformat(), now.isoformat(), lo, hi]
        if attempt is not None:
            sql += " AND word IN (SELECT word FROM wordbook_marks WHERE attempt_id=?)"
            args.append(attempt)
        db.execute(sql + " GROUP BY word HAVING count(DISTINCT attempt_id)>=2", args)

    def observe(self, db, report):
        self.replace_marks(db, report["id"], report["created"], report)
        self.enrol(db, self.clock(), report["id"])

    def snapshot(self):
        today = self.clock().astimezone().date()
        day = today.isoformat()
        tomorrow = (today + timedelta(days=1)).isoformat()
        with self.store._transaction() as db:
            db.execute("BEGIN")
            entries = {word: dict(word=word, box=box, due=due, added=added, lastReviewed=last, reviews=reviews,
                                  lapses=lapses, flagged=0, sentence="", position=0, ipa="", phone=None)
                       for word, box, due, added, last, reviews, lapses in db.execute(
                       "SELECT word,box,due,added,last_reviewed,reviews,lapses FROM wordbook ORDER BY due IS NULL,due,box,word")}
            phones = {}
            for word, sentence, position, phone, ipa in db.execute("""SELECT m.word,sentence,position,phone,ipa
                    FROM wordbook_marks m JOIN wordbook b ON b.word=m.word ORDER BY m.created DESC,m.attempt_id,m.token DESC"""):
                entry = entries[word]
                if not entry["flagged"]:
                    entry.update(sentence=sentence, position=position, ipa=ipa)
                entry["flagged"] += 1
                if phone:
                    phones.setdefault(word, Counter())[phone] += 1
            reviewed, = db.execute("""SELECT count(DISTINCT word) FROM wordbook_reviews
                     WHERE correct IS NOT NULL AND created>=? AND created<?""",
                     (self.store._midnight_utc(today), self.store._midnight_utc(today + timedelta(days=1)))).fetchone()
        for word, entry in entries.items():
            entry["ipa"] = gb_reference.stress_ipa(word) or entry["ipa"]
            if word in phones:
                entry["phone"] = min(phones[word], key=lambda phone: (-phones[word][phone], phone))
        words = list(entries.values())
        return dict(date=day, words=words, due=[w for w in words if w["due"] and w["due"] <= day],
                    total=len(words), mastered=sum(w["due"] is None for w in words),
                    tomorrow=sum(w["due"] == tomorrow for w in words), reviewedToday=reviewed)

    def remove(self, value):
        word = spelling(value)
        if not word:
            raise WordbookError("Invalid wordbook word.")
        with self.store._transaction() as db:
            if db.execute("DELETE FROM wordbook WHERE word=?", (word,)).rowcount:
                db.execute("DELETE FROM wordbook_marks WHERE word=?", (word,))
                db.execute("INSERT OR REPLACE INTO wordbook_removed VALUES(?,?)", (word, self.clock().isoformat()))
        return {"removed": word}

    def previous(self, db, identifier, word):
        row = db.execute("SELECT word,result_json FROM wordbook_reviews WHERE id=?", (identifier,)).fetchone()
        if row and row[0] != word:
            raise WordbookError("Exercise identifier already used.")
        return json.loads(row[1]) if row else None

    @staticmethod
    def due_box(db, word, today):
        row = db.execute("SELECT box,due FROM wordbook WHERE word=? AND due<=?", (word, today.isoformat())).fetchone()
        if row is None:
            raise WordbookError("This word is not due for review.")
        return row

    def review(self, request):
        identifier = self.canonical_id(request.get("id"))
        word = spelling(request.get("word"))
        if not word:
            raise WordbookError("Invalid wordbook word.")
        draft = self.store.data / "drafts" / (identifier + ".wav")
        with self.store.assessment_lock:
            try:
                with self.store._transaction() as db:
                    cached = self.previous(db, identifier, word)
                    if cached is not None:
                        return cached
                    self.due_box(db, word, self.clock().astimezone().date())
                if not draft.is_file():
                    raise WordbookError("Recording not found.")
                report, _, _ = self.store._score_recording(identifier, word, draft)
                items = report.get("words") or []
                item = items[0] if len(items) == 1 else {}
                start, end = item.get("start"), item.get("end")
                reliable = bool(report.get("reliable") and not item.get("guessed") and not item.get("omission", item.get("missing"))
                                and spelling(item.get("text")) == word and start is not None and end is not None and end > start)
                correct = not marking(item)[0] if reliable else None
                with self.store._transaction() as db:
                    db.execute("BEGIN IMMEDIATE")
                    cached = self.previous(db, identifier, word)
                    if cached is not None:
                        return cached
                    now = self.clock()
                    today = now.astimezone().date()
                    box, due = self.due_box(db, word, today)
                    if reliable:
                        box, due = schedule(box, correct, today)
                        db.execute("""UPDATE wordbook SET box=?,due=?,last_reviewed=?,reviews=reviews+1,
                                   lapses=lapses+? WHERE word=?""", (box, due, now.isoformat(), int(not correct), word))
                    result = dict(word=word, reliable=reliable, correct=correct, box=box, due=due,
                                  interval=INTERVALS[box-1] if reliable and due else None, mastered=reliable and due is None,
                                  reasons=[] if reliable else report.get("reasons") or ["Target sound could not be aligned."])
                    db.execute("INSERT INTO wordbook_reviews VALUES(?,?,?,?,?)",
                               (identifier, word, now.isoformat(), correct, json.dumps(result, ensure_ascii=False)))
                    return result
            finally:
                draft.unlink(missing_ok=True)
