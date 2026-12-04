"""Aggregate saved readings. The clock, local calendar and any older activity dates are inputs."""
from collections import Counter, defaultdict
from datetime import datetime, timedelta, timezone
from math import isfinite

import pronunciation_feedback


RP_PHONES = tuple("""iː ɪ e æ ɑː ɒ ɔː ʊ uː ʌ ɜː ə
                     eɪ aɪ ɔɪ əʊ aʊ ɪə eə ʊə
                     p b t d k ɡ f v θ ð s z ʃ ʒ h tʃ dʒ m n ŋ l ɹ j w""".split())
# Equivalent transcriptions used in the scoring dictionary and in older saved reports.
PHONE_KEYS = {phone: phone for phone in RP_PHONES} | {
    "ɛ": "e", "g": "ɡ", "r": "ɹ", "iə": "ɪə", "ɛə": "eə"}
MIN_OCCURRENCES = 10
DAY = timedelta(days=1)


def window_starts(today, days):
    current = today - (days - 1) * DAY
    return current, current - days * DAY


def _reliable_words(result):
    words = result.get("words") or ()
    if not words:
        return
    sections = result.get("sections")
    if not sections:
        if result.get("reliable"):
            yield from words
        return
    indices = set()
    for section in sections:
        if section.get("reliable") and "firstWord" in section and "wordCount" in section:
            first = section["firstWord"]
            indices.update(range(first, first + section["wordCount"]))
    yield from (word for word in words if word.get("index") in indices)


def _streak(active, today, previous_start, earlier_days):
    end = today if today in active else today - DAY
    day = end
    while day in active:
        day -= DAY
    # Only request older dates if the run reaches the boundary of the supplied reports.
    if day == previous_start - DAY:
        for older in earlier_days:
            if older != day:
                break
            day -= DAY
    return (end - day).days


def _top_counts(counts, field):
    return [{field: value, "count": count} for value, count in
            sorted(counts.items(), key=lambda item: (-item[1], item[0]))[:5]]


def _average(totals):
    return round(sum(totals) / len(totals), 1) if totals else None


def calculate_stats(results, days, now, local_date, *, earlier_days=()):
    """Use local_date(UTC instant) for historical zone rules. Earlier days are newest first."""
    today = local_date(now)
    current_start, previous_start = window_starts(today, days)
    dates = (current_start + i * DAY for i in range(days))
    daily = {day: {"date": day.isoformat(), "attempts": 0, "sentences": 0, "seconds": 0.0} for day in dates}
    active = set()
    current_totals, previous_totals = [], []
    occurrences, problems = Counter(), Counter()
    prev_occurrences, prev_problems = Counter(), Counter()
    confusions, examples = defaultdict(Counter), defaultdict(Counter)
    seen, flags, last_flagged = Counter(), Counter(), {}
    word_phones = defaultdict(Counter)

    for result in results:
        stamp = datetime.fromisoformat(result["created"])
        day = local_date(stamp if stamp.tzinfo else stamp.replace(tzinfo=timezone.utc))
        if day > today:
            continue
        active.add(day)
        if day < previous_start:
            continue
        current = day >= current_start
        if current:
            daily[day]["attempts"] += 1
            daily[day]["seconds"] += result.get("duration", 0)
            sections = result.get("sections")
            daily[day]["sentences"] += (sum(1 for section in sections if section.get("reliable"))
                                         if sections else int(bool(result.get("reliable"))))
        total = (result.get("scores") or {}).get("total")
        if result.get("reliable") and total is not None and isfinite(total):
            (current_totals if current else previous_totals).append(total)

        counts, errors = (occurrences, problems) if current else (prev_occurrences, prev_problems)
        for word in _reliable_words(pronunciation_feedback.annotate(result)):
            if word.get("guessed") or word["omission"]:
                continue
            text = word.get("text", "").lower()
            flagged = word["review"]
            if current and text:
                seen[text] += 1
            for phone in word.get("phones", ()):
                expected = phone.get("expected", "")
                key = PHONE_KEYS.get(expected, "other")
                counts[key] += 1
                if not phone["problem"]:
                    continue
                errors[key] += 1
                if not current:
                    continue
                heard = phone.get("heard")
                if heard and heard != expected:
                    confusions[key][heard] += 1
                if text:
                    examples[key][text] += 1
                    word_phones[text][key] += 1
            if current and text and flagged:
                flags[text] += 1
                last_flagged[text] = max(day, last_flagged.get(text, day))

    def phoneme(key):
        n, prior = occurrences[key], prev_occurrences[key]
        accuracy = (n - problems[key]) / n if n else None
        previous = (prior - prev_problems[key]) / prior if prior >= MIN_OCCURRENCES else None
        delta = accuracy - previous if accuracy is not None and previous is not None else None
        return {"phone": key, "occurrences": n, "problems": problems[key], "accuracy": accuracy,
                "previousAccuracy": previous, "delta": delta, "reliable": n >= MIN_OCCURRENCES,
                "confusions": _top_counts(confusions[key], "heard"), "words": _top_counts(examples[key], "word")}

    phonemes = sorted((phoneme(key) for key in RP_PHONES), key=lambda p: (
        p["accuracy"] if p["accuracy"] is not None else 2, -p["occurrences"], p["phone"]))
    weakest = [p["phone"] for p in phonemes if p["reliable"]][:5]
    if "other" in occurrences or "other" in prev_occurrences:
        phonemes.append(phoneme("other"))
    words = []
    for text in sorted(flags, key=lambda w: (-flags[w], -last_flagged[w].toordinal(), w)):
        sounds = word_phones[text]
        common = min(sounds, key=lambda sound: (-sounds[sound], sound)) if sounds else None
        words.append({"word": text, "seen": seen[text], "flagged": flags[text],
                      "lastFlagged": last_flagged[text].isoformat(), "phone": common})
    for entry in daily.values():
        entry["seconds"] = round(entry["seconds"], 4)
    practice = {"daily": list(daily.values()), "today": {key: daily[today][key] for key in ("attempts", "sentences")},
                "streak": _streak(active, today, previous_start, earlier_days),
                "attempts": sum(entry["attempts"] for entry in daily.values()),
                "averageTotal": _average(current_totals), "previousAverageTotal": _average(previous_totals)}
    return {"generated": now.astimezone(timezone.utc).isoformat(), "days": days, "practice": practice,
            "phonemes": phonemes, "weakest": weakest, "words": words}
