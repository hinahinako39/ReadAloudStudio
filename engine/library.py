"""Author-maintained readings and the local user's text library."""
from collections import Counter
from datetime import datetime, timezone
import hashlib
import json
import logging
from pathlib import Path
import re
import threading
import uuid

import gb_reference
from passages import InputError, PUNCT, TOKEN, checked_reference, example_key, split_reference
from practice_stats import PHONE_KEYS, RP_PHONES

ROOT = Path(__file__).resolve().parents[1]
CATALOG = ROOT / "engine/data/library.json"
CATEGORIES = ("daily", "work", "exam", "story")


def bilingual(value):
    return isinstance(value, dict) and all(isinstance(value.get(k), str) and value[k].strip() for k in ("zh", "en"))


def validate_entry(row, samples):
    if not isinstance(row, dict):
        raise ValueError("entry must be an object")
    required = ("id", "title", "category", "level", "sample", "focus", "source", "text")
    missing = [key for key in required if key not in row]
    if missing:
        raise ValueError("missing " + ", ".join(missing))
    if not isinstance(row["id"], str) or not re.fullmatch(r"[a-z0-9-]+", row["id"]):
        raise ValueError("invalid id")
    if not bilingual(row["title"]):
        raise ValueError("title must contain zh and en")
    if row["category"] not in CATEGORIES or type(row["level"]) is not int or row["level"] not in (1, 2, 3):
        raise ValueError("invalid category or level")
    if row["source"] is not None and not bilingual(row["source"]):
        raise ValueError("source must be null or contain zh and en")
    if not isinstance(row["focus"], list) or not all(isinstance(p, str) and p.strip() for p in row["focus"]):
        raise ValueError("focus must be a list of phonemes")
    sample = row["sample"]
    if sample is not None and (not isinstance(sample, str) or not re.fullmatch(r'[^/\\:<>"|?*\x00-\x1f]+', sample)
                               or sample in (".", "..") or not (samples / sample).is_file()):
        raise ValueError(f"invalid or missing sample {sample!r}")
    if not isinstance(row["text"], str):
        raise ValueError("text must be a string")
    checked_reference({"reference": row["text"]})


def read_catalog(path=CATALOG, samples=ROOT / "samples"):
    rows, errors = [], []
    try:
        data = json.loads(path.read_text(encoding="utf-8-sig"))
        if (not isinstance(data, dict) or type(data.get("version")) is not int or data["version"] != 1
                or not isinstance(data.get("texts"), list)):
            raise ValueError("expected version 1 and a texts array")
    except (OSError, ValueError) as error:
        return [], [f"{path.name}: {error}"]
    seen = set()
    for number, row in enumerate(data["texts"], 1):
        try:
            validate_entry(row, samples)
            if row["id"] in seen:
                raise ValueError("duplicate id")
        except (ValueError, OSError) as error:
            label = row.get("id") if isinstance(row, dict) else None
            errors.append(f"{path.name}[{number}] {label!r}: {error}")
            continue
        seen.add(row["id"])
        rows.append(row)
    return rows, errors


def suggested_level(sentences, words):
    return 1 if words <= 10 * sentences else 2 if words <= 15 * sentences else 3


def preview(body):
    body = body if isinstance(body, str) else ""
    sentences = split_reference(body)
    words = TOKEN.findall(body.translate(PUNCT))
    try:
        checked_reference({"reference": body})
        valid = True
    except InputError:
        valid = False
    return dict(sentenceCount=len(sentences), wordCount=len(words), firstSentence=next(iter(sentences), ""), valid=valid)


def phone_counts(body):
    lexicon = gb_reference._lexicon()
    # Unknown spellings (including unlisted numbers) must never trigger G2P or speech synthesis here.
    known = [word for word in TOKEN.findall(body.translate(PUNCT)) if word in lexicon or word.casefold() in lexicon]
    _, groups = gb_reference.phones_by_word(" ".join(known))
    counts = Counter(PHONE_KEYS.get(phone) for group in groups for phone in group)
    return {phone: counts[phone] for phone in RP_PHONES}


class Library:
    def __init__(self, store, db):
        self.store = store
        self.path = CATALOG
        self.samples = ROOT / "samples"
        self._phone_cache = {}
        self._cache_lock = threading.Lock()
        db.execute("""CREATE TABLE IF NOT EXISTS texts (
            id TEXT PRIMARY KEY, title TEXT NOT NULL, body TEXT NOT NULL, level INTEGER NOT NULL,
            created TEXT NOT NULL, updated TEXT NOT NULL, deleted INTEGER NOT NULL DEFAULT 0)""")
        db.execute("CREATE UNIQUE INDEX IF NOT EXISTS active_text_body ON texts(body) WHERE deleted=0")

    def builtins(self):
        rows, errors = read_catalog(self.path, self.samples)
        for error in errors:
            logging.warning("%s", error)
        return rows

    def snapshot(self):
        entries = [dict(id=row["id"], title=row["title"], body=row["text"], category=row["category"],
                        level=row["level"], source=row["source"], sourceType="builtin", sample=row["sample"], focus=row["focus"])
                   for row in self.builtins()]
        with self.store._transaction() as db:
            db.execute("BEGIN")
            entries.extend(dict(id=i, title=dict(zh=t, en=t), body=b, level=l, category="mine", source=None,
                                sourceType="user", sample=None, focus=[])
                           for i, t, b, l in db.execute("SELECT id,title,body,level FROM texts WHERE deleted=0 ORDER BY created,id"))
            recordings = {example_key(row[0]) for row in db.execute("SELECT DISTINCT reference FROM example_tracks")}
            db.create_function("example_key", 1, example_key, deterministic=True)
            practice = {key: (best, latest) for key, best, latest in db.execute(f"""
                SELECT example_key(reference), max(json_extract(result_json,'$.scores.total')), max(created)
                FROM ({self.store._results}) WHERE json_extract(result_json,'$.reliable')=1
                GROUP BY example_key(reference)""", (gb_reference.PROFILE,))}
        with self._cache_lock:
            active = {}
            for entry in entries:
                body = entry["body"]
                key = example_key(body)
                digest = hashlib.sha256(body.encode("utf-8")).digest()
                if digest not in self._phone_cache:
                    self._phone_cache[digest] = phone_counts(body)
                active[digest] = self._phone_cache[digest]
                best, latest = practice.get(key, (None, None))
                metrics = preview(body)
                entry.update(sentenceCount=metrics["sentenceCount"], wordCount=metrics["wordCount"],
                             firstSentence=metrics["firstSentence"], phoneCounts=active[digest],
                             demo="recording" if entry["sample"] or key in recordings else "synthetic",
                             bestTotal=best, lastPracticed=latest)
            self._phone_cache = active
        return entries

    def save(self, request):
        if not isinstance(request.get("body"), str):
            raise InputError("请输入英文正文。")
        body = example_key(checked_reference({"reference": request["body"]}))
        title = request.get("title")
        if title is not None and not isinstance(title, str):
            raise InputError("标题格式无效。")
        words = TOKEN.findall(body.translate(PUNCT))
        title = (title or "").strip() or " ".join(words[:6])
        level = suggested_level(len(split_reference(body)), len(words))
        identifier = request.get("id")
        if identifier is not None and (not isinstance(identifier, str) or not identifier.startswith("user:")):
            raise InputError("内置文本由作者维护。")
        builtins = {example_key(r["text"]): r["id"] for r in self.builtins()}
        now = datetime.now(timezone.utc).isoformat()
        with self.store._transaction() as db:
            db.execute("BEGIN IMMEDIATE")
            existing = db.execute("SELECT id FROM texts WHERE body=? AND deleted=0", (body,)).fetchone()
            same = builtins.get(body) or (existing[0] if existing else None)
            if identifier is None:
                if same:
                    return {"id": same}
                identifier = "user:" + str(uuid.uuid4())
                db.execute("INSERT INTO texts(id,title,body,level,created,updated) VALUES(?,?,?,?,?,?)",
                           (identifier, title, body, level, now, now))
            else:
                if same and same != identifier:
                    raise InputError("文本库中已有相同的原文。")
                if not db.execute("UPDATE texts SET title=?,body=?,level=?,updated=? WHERE id=? AND deleted=0",
                                  (title, body, level, now, identifier)).rowcount:
                    raise InputError("找不到这篇用户文本。")
        return {"id": identifier}

    def remove(self, identifier):
        if not identifier.startswith("user:"):
            raise InputError("内置文本由作者维护。")
        with self.store._transaction() as db:
            if not db.execute("UPDATE texts SET deleted=1,updated=? WHERE id=?",
                              (datetime.now(timezone.utc).isoformat(), identifier)).rowcount:
                raise InputError("找不到这篇用户文本。")
        return {"id": identifier}
