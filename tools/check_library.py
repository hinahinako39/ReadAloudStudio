"""Check the author's library before release. Run from any directory."""
import argparse
from collections import Counter
from pathlib import Path
import re
import sys

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "engine"))
import gb_reference
import library
from passages import PUNCT, TOKEN


def check(path, samples):
    rows, errors = library.read_catalog(path, samples)
    for error in errors:
        print("ERROR:", error)
    warnings = 0
    for row in rows:
        body = row["text"]
        metrics = library.preview(body)
        sentences, words = metrics["sentenceCount"], metrics["wordCount"]
        level = library.suggested_level(sentences, words)
        counts = Counter({phone: n for phone, n in library.phone_counts(body).items() if n})
        phones = ", ".join(f"/{p}/ × {n}" for p, n in counts.most_common(5))
        unknown = sorted({w.lower() for w in TOKEN.findall(body.translate(PUNCT)) if gb_reference.is_guessed(w)})
        digits = [f"{m.group()}@{m.start()+1}" for m in re.finditer(r"\d+", body)]
        print(f"{row['id']}  {sentences} 句 · {words} 词 · 平均 {words/sentences:.1f} 词/句 · "
              f"建议 {level} / 标注 {row['level']}（{'一致' if level == row['level'] else '不一致'}）")
        print(f"  音素 {phones or '—'} | 词典外 {', '.join(unknown) or '—'} | 数字@字符位置 {', '.join(digits) or '—'}")
        for condition, label in ((unknown, "词典外拼写"), (digits, "正文含数字"), (level != row["level"], "难度与建议不一致")):
            if condition:
                warnings += 1
                print("  WARNING:", label)
    print(f"{len(rows)} 段有效，{len(errors)} 项错误，{warnings} 项警告。")
    return int(bool(errors))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("catalog", type=Path, nargs="?", default=library.CATALOG)
    parser.add_argument("--samples", type=Path, default=ROOT / "samples")
    args = parser.parse_args()
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    sys.exit(check(args.catalog, args.samples))
