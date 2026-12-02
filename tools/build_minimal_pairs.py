"""Build Stefn's bundled RP contrast sets. Development dependency: wordfreq==3.1.1."""
from dataclasses import dataclass
import json
from pathlib import Path
import re
import sys

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "engine"))
from gb_reference import _lexicon

GROUPS = [("th-s", "θ", "s"), ("th-f", "θ", "f"), ("dh-z", "ð", "z"), ("dh-d", "ð", "d"),
          ("v-w", "v", "w"), ("l-n", "l", "n"), ("r-l", "ɹ", "l"), ("long-i", "iː", "ɪ"),
          ("trap-dress", "æ", "e"), ("foot-goose", "ʊ", "uː"), ("sh-s", "ʃ", "s"),
          ("final-td", "t/d", "∅")]
MIN_PAIRS, MAX_PAIRS, COMMON_ZIPF = 6, 20, 3.5
BLOCKED = set("""ass asses arse arses bitch bitches cock cocks cunt cunts dick dicks fuck fucking fucks
                piss pissed shit shits slut sluts tits twat wank whore whores nigga nigger fag fags
                porn porno penis semen cum dildo shitty""".split())
# en_UK also stores some names and abbreviations in lower case.
BLOCKED.update("ruth sri matt ben ken brad heather shaw de tho dis si rep zee wiz sous".split())
BLOCKED.update("thy phi lathe wan kook kooky math".split())
# Human review identified alternative vowels missing from all three bundled sources.
REVIEWED_AMBIGUOUS = {"shall", "been"}
SUPPLEMENTS = {
    "th-f": (("thaw", "four"), ("thrill", "frill"), ("oath", "oaf"), ("sheath", "sheaf")),
    "dh-d": (("those", "doze"), ("worthy", "wordy"), ("breathes", "breeds"), ("loathe", "load")),
}
REVIEWED_PAIRS = {
    "dh-z": (("seethe", "seize"), ("teething", "teasing"), ("writhe", "rise")),
    "foot-goose": (("would", "wooed"), ("should", "shooed"), ("could", "cooed")),
}


@dataclass(frozen=True)
class Word:
    text: str
    zipf: float


@dataclass(frozen=True)
class Pair:
    target: Word
    contrast: Word
    left: tuple[str, ...]
    right: tuple[str, ...]

    @property
    def min_zipf(self):
        return min(self.target.zipf, self.contrast.zipf)

    def export(self):
        return {"target": self.target.text, "contrast": self.contrast.text,
                "targetIpa": "".join(self.left), "contrastIpa": "".join(self.right), "minZipf": self.min_zipf}


def word_index():
    from wordfreq import zipf_frequency

    merged = _lexicon()  # en_UK + decoded Misaki gold + strong/weak forms, already tokenised without stress.
    by_word, by_sound = {}, {}
    with (ROOT / "engine/lexicons/en_UK.txt").open(encoding="utf-8") as source:
        for line in source:
            text = line.partition("\t")[0]
            if not re.fullmatch("[a-z]{2,}", text) or text in BLOCKED or text in REVIEWED_AMBIGUOUS:
                continue
            forms = {tuple("e" if phone == "ɛ" else phone for phone in form) for form in merged[text]}
            if len(forms) != 1:
                continue
            frequency = zipf_frequency(text, "en")
            if frequency == 0:
                continue
            form, = forms
            by_word[text] = form
            # Choose a spelling by its own Zipf, before the other word can cap the pair's frequency.
            previous = by_sound.get(form)
            if previous is None or (-frequency, text) < (-previous.zipf, previous.text):
                by_sound[form] = Word(text, frequency)
    return by_word, by_sound


def contrasts(form, target, contrast):
    if contrast == "∅":
        if form and form[-1] in ("t", "d"):
            yield form[:-1]
    else:
        for pos, phone in enumerate(form):
            if phone == target:
                yield form[:pos] + (contrast,) + form[pos + 1:]


def choose_pairs(key, target, contrast, by_word, by_sound):
    preferred = set()
    for first, second in REVIEWED_PAIRS.get(key, ()):
        left, right = by_word.get(first), by_word.get(second)
        if left and right and right in contrasts(left, target, contrast):
            preferred.add((left, right))

    candidates = [Pair(word, by_sound[right], left, right)
                  for left, word in by_sound.items()
                  for right in contrasts(left, target, contrast) if right in by_sound]

    def rank(pair):
        return -pair.min_zipf, pair.target.text, pair.contrast.text

    def priority(pair):
        if pair.min_zipf >= COMMON_ZIPF:
            return 0
        return 1 if (pair.left, pair.right) in preferred else 2

    selected = []
    used_left, used_right = set(), set()
    for pair in sorted(candidates, key=lambda p: (priority(p), rank(p))):
        if len(selected) == MAX_PAIRS or (pair.min_zipf < COMMON_ZIPF and len(selected) >= MIN_PAIRS):
            break
        if pair.left not in used_left and pair.right not in used_right:
            selected.append(pair)
            used_left.add(pair.left)
            used_right.add(pair.right)
    if len(selected) < MIN_PAIRS:
        raise ValueError(f"{key}: only {len(selected)} distinct minimal pairs")
    # Append the author's reviewed spellings after choosing the original frequency-based set.
    from wordfreq import zipf_frequency
    for first, second in SUPPLEMENTS.get(key, ()):
        if any(p.target.text == first and p.contrast.text == second for p in selected):
            continue
        left, right = by_word[first], by_word[second]
        if right not in contrasts(left, target, contrast) or left in used_left or right in used_right:
            raise ValueError(f"{key}: conflicting reviewed pair {first}–{second}")
        selected.append(Pair(Word(first, zipf_frequency(first, "en")), Word(second, zipf_frequency(second, "en")), left, right))
        used_left.add(left)
        used_right.add(right)
    return [pair.export() for pair in sorted(selected, key=rank)]


def build():
    by_word, by_sound = word_index()
    return {"sets": [{"id": key, "target": target, "contrast": contrast,
                      "pairs": choose_pairs(key, target, contrast, by_word, by_sound)}
                     for key, target, contrast in GROUPS]}


if __name__ == "__main__":
    data = build()
    dest = ROOT / "engine/data/minimal_pairs.json"
    dest.parent.mkdir(exist_ok=True)
    dest.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    for group in data["sets"]:
        labels = [p["target"] + "–" + p["contrast"] + ("†" if p["minZipf"] < COMMON_ZIPF else "")
                  for p in group["pairs"]]
        print(group["id"], len(labels), ", ".join(labels))
