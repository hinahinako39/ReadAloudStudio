"""Build Stefn's bundled RP contrast sets. Development dependency: wordfreq==3.1.1."""
from collections import defaultdict
from pathlib import Path
import json
import re
import sys

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "engine"))
from gb_reference import _tokens
from wordfreq import zipf_frequency

GROUPS = [("th-s", "θ", "s"), ("th-f", "θ", "f"), ("dh-z", "ð", "z"), ("dh-d", "ð", "d"),
          ("v-w", "v", "w"), ("l-n", "l", "n"), ("r-l", "ɹ", "l"), ("long-i", "iː", "ɪ"),
          ("trap-dress", "æ", "e"), ("foot-goose", "ʊ", "uː"), ("sh-s", "ʃ", "s"),
          ("final-td", "t/d", "∅")]
BLOCKED = set("""ass asses arse arses bitch bitches cock cocks cunt cunts dick dicks fuck fucking fucks
                piss pissed shit shits slut sluts tits twat wank whore whores nigga nigger fag fags
                porn porno penis semen cum dildo shitty""".split())
# en_UK also stores some names and abbreviations in lower case.
BLOCKED.update("ruth sri matt ben ken brad heather shaw de tho dis si rep zee wiz sous".split())


def build():
    lexicon = defaultdict(list)
    for line in (ROOT / "engine/lexicons/en_UK.txt").read_text(encoding="utf-8").splitlines():
        word, raw = line.split("\t")
        if not re.fullmatch("[a-z]{2,}", word) or word in BLOCKED:
            continue
        frequency = zipf_frequency(word, "en")
        if frequency == 0:
            continue
        for form in raw.strip("/").split(","):
            phones = tuple("e" if p == "ɛ" else p for p in _tokens(form))
            lexicon[phones].append((word, frequency))

    sets = []
    for key, target, contrast in GROUPS:
        pairs = {}
        for phones, entries in lexicon.items():
            if key == "final-td":
                alternatives = [phones[:-1]] if phones and phones[-1] in ("t", "d") else []
            else:
                alternatives = [phones[:i] + (contrast,) + phones[i+1:] for i, p in enumerate(phones) if p == target]
            for other in alternatives:
                for first, a in entries:
                    for second, b in lexicon.get(other, ()):
                        if first != second:
                            pairs[first, second] = (min(a,b), first, second, "".join(phones), "".join(other))
        ranked = sorted(pairs.values(), key=lambda pair: (-pair[0], pair[1], pair[2]))
        common = sum(pair[0] >= 3.5 for pair in ranked)
        ranked = ranked[:max(8, min(common, 20))]
        sets.append({"id": key, "target": target, "contrast": contrast, "pairs": [
            {"target": a, "contrast": b, "targetIpa": ipa, "contrastIpa": other, "minZipf": frequency}
            for frequency, a, b, ipa, other in ranked]})
    return {"sets": sets}


if __name__ == "__main__":
    data = build()
    dest = ROOT / "engine/data/minimal_pairs.json"
    dest.parent.mkdir(exist_ok=True)
    dest.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    for group in data["sets"]:
        print(group["id"], len(group["pairs"]), ", ".join(p["target"]+"–"+p["contrast"] for p in group["pairs"]))
