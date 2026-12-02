"""Reading cues use the shipped RP lexicons and never need a speech model."""
from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "engine"))
import gb_reference
import reading_hints
from passages import PUNCT, TOKEN


def hints(sentence):
    words = TOKEN.findall(sentence.translate(PUNCT))
    entries = gb_reference._lexicon()
    groups = [entries.get(w, entries.get(w.casefold(), ((),)))[0] for w in words]
    return reading_hints.sentence_hints(sentence, groups, map(gb_reference.stress_ipa, words), gb_reference._FORMS)


class ReadingHintsTests(unittest.TestCase):
    def test_roles_and_weak_inventory(self):
        self.assertLessEqual(set(gb_reference._FORMS), reading_hints.FUNCTION_WORDS)
        for word in gb_reference._FORMS:
            with self.subTest(word=word):
                cue = hints(word + " home.")[0]
                self.assertEqual((cue["role"], cue["weak"]), ("function", True))
        rows = hints("I think it’s worth it.")
        self.assertEqual([r["role"] for r in rows], ["function", "content", "function", "content", "function"])
        self.assertEqual([r["weak"] for r in rows], [False, False, True, False, False])
        self.assertEqual(rows[3]["linkNext"], "consonant")
        self.assertIsNone(rows[-1]["linkNext"])

    def test_weak_forms_stop_at_pauses(self):
        self.assertFalse(hints("What are you looking at?")[-1]["weak"])
        self.assertFalse(hints("You, and I.")[0]["weak"])
        self.assertFalse(hints("You. And I.")[0]["weak"])
        self.assertFalse(hints("It’s.")[-1]["weak"])

    def test_link_depends_on_sounds_and_punctuation(self):
        self.assertEqual(hints("an hour")[0]["linkNext"], "consonant")
        for text in ("a university", "an apple, actually", "worth—it", "worth, it", "worth (it)", "worth. It"):
            index = 1 if text == "an apple, actually" else 0
            with self.subTest(text=text):
                self.assertIsNone(hints(text)[index]["linkNext"])
        self.assertEqual(hints("worth   it")[0]["linkNext"], "consonant")

    def test_non_rhotic_link(self):
        for text in ("far away", "There is a car outside.", "car outside"):
            self.assertEqual(hints(text)[0]["linkNext"], "r")
        self.assertEqual(hints("There is a car outside.")[3]["linkNext"], "r")
        for text in ("far, away", "far north", "far", "more — apples"):
            self.assertIsNone(hints(text)[0]["linkNext"])
        self.assertIn(("f", "ɑː", "ɹ"), gb_reference._reference("far away")[1][0])
        self.assertNotIn(("f", "ɑː", "ɹ"), gb_reference._reference("far north")[1][0])

    def test_stress_is_from_the_dictionaries(self):
        self.assertEqual(hints("worth")[0]["stressIpa"], "wˈɜːθ")
        self.assertIn("ˌ", hints("university")[0]["stressIpa"])
        self.assertEqual(hints("aa")[0]["stressIpa"], "ˈɑːˌɑː")  # gb_gold only
        self.assertEqual(hints("zzqxvnonezz")[0]["stressIpa"], "")
        self.assertEqual(hints(""), [])
