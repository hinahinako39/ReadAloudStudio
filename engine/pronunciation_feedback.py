"""Interpret word and phone evidence for reading feedback, including saved assessments."""
from functools import lru_cache

import drills
import transcript_evidence


@lru_cache(maxsize=1)
def _minimal_contrasts():
    contrasts = set()
    for group in drills.catalog():
        for pair in group["pairs"]:
            left, right = drills.units(pair["targetIpa"]), drills.units(pair["contrastIpa"])
            if len(left) != len(right):
                continue
            pos = drills.position(pair)
            contrasts.add((pair["target"], left, pos, right[pos]))
            contrasts.add((pair["contrast"], right, pos, left[pos]))
    return contrasts


def _aligned(word, phone):
    start, end = word.get("start"), word.get("end")
    first, last = phone.get("start"), phone.get("end")
    return None not in (start, end, first, last) and 0 <= start <= first < last <= end


def _goat_variant(phone):
    return (phone.get("expected"), phone.get("heard")) == ("əʊ", "oʊ")


def _sounds_present(word, phones):
    supported = False
    for phone in phones:
        if not _aligned(word, phone):
            return False
        if _goat_variant(phone):
            continue
        if not phone.get("heard") or phone["heard"] != phone.get("expected"):
            return False
        supported |= (phone.get("risk") or 0) < .5
    return supported


def _classify(word, contrast, matches_transcript):
    phones = [dict(p) for p in word.get("phones") or ()]
    model_missing = bool(word.get("missing"))
    # An independent word match and a complete set of compatible, timed sounds
    # contradict an omission. ASR alone cannot clear a suspected skipped word.
    omission = model_missing and not (matches_transcript and _sounds_present(word, phones))
    flagged = bool(word.get("flagged") and not model_missing)
    review = False
    has_accent_hint = False
    usable = not word.get("guessed") and not model_missing
    form = tuple("e" if p.get("expected") == "ɛ" else p.get("expected") for p in phones)
    spelling = (word.get("text") or "").casefold()
    for index, phone in enumerate(phones):
        expected, heard = phone.get("expected"), phone.get("heard")
        risk = phone.get("risk") or 0
        suspect = risk >= .5
        # The UK and US GOAT vowels occur in the same words. Both bundled English
        # voices can trigger this substitution even on an intelligible model reading.
        accent = suspect and _goat_variant(phone)
        has_accent_hint |= accent
        corroborated = contrast == (expected, heard, transcript_evidence.phone_position(index, len(phones)))
        # A clearly aligned substitution that turns this exact word into its
        # practised minimal pair can survive an otherwise correct transcript.
        pair = (risk >= .65 and heard and _aligned(word,phone) and
                (spelling, form, index, "e" if heard == "ɛ" else heard) in _minimal_contrasts())
        phone["problem"] = bool(usable and expected and suspect and not accent and heard != expected and
                                (flagged or corroborated or pair))
        review |= phone["problem"]
    review = bool(not word.get("guessed") and (omission or review or
                  (flagged and not has_accent_hint and not matches_transcript)))
    return dict(word, phones=phones, review=review, omission=bool(omission))


def annotate(result):
    """Derive feedback from stored evidence without changing the original assessment."""
    words = result.get("words") or []
    contrasts = {}
    matched = set()
    sections = result.get("sections") or [result]
    for section in sections:
        heard = section.get("transcript")
        reference = section.get("reference")
        if not section.get("reliable") or not heard or not reference:
            continue
        offset = section.get("firstWord", 0)
        matched.update(range(offset, offset + section.get("wordCount", len(words))))
        for fact in transcript_evidence.compare(reference, heard):
            first = offset + fact["index"]
            if fact["kind"] != "homophone":
                matched.difference_update(range(first, first + fact["count"]))
            if fact["kind"] in ("contrast", "ending"):
                contrasts[first] = (fact["target"], fact["alternative"], fact["position"])
    reviewed = []
    for index, word in enumerate(words):
        position = word.get("index", index)
        reviewed.append(_classify(word, contrasts.get(position), position in matched))
    return dict(result, words=reviewed)
