import sys
import unittest
from copy import deepcopy
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "engine"))
from pronunciation_feedback import annotate


def phone(expected, heard=None, risk=0):
    return dict(expected=expected, heard=expected if heard is None else heard, risk=risk, start=.1, end=.2)


def word(text, phones, **fields):
    return dict(text=text, phones=phones, start=.1, end=.5, **fields)


def result(item, transcript):
    report = dict(reference=item["text"], transcript=transcript, words=[item], reliable=True)
    return annotate(report)["words"][0]


class FeedbackTests(unittest.TestCase):
    def test_accent_alone_and_supported_error_on_the_same_word(self):
        item = word("spoke", [phone("s"), phone("p"), phone("əʊ","oʊ",.95), phone("k")], flagged=True)
        original = deepcopy(item)
        self.assertFalse(result(item, "SPOKE")["review"])
        self.assertEqual(item, original)
        item["phones"][0] = phone("s","ʃ",.8)
        mixed = result(item,"SPOKE")
        self.assertTrue(mixed["review"])
        self.assertEqual([p["expected"] for p in mixed["phones"] if p["problem"]], ["s"])

    def test_dictionary_contrast_even_if_asr_recognises_the_target(self):
        sounds = [phone("θ","s",.69), phone("ɪ"), phone("ŋ"), phone("k")]
        self.assertTrue(result(word("Think", sounds), "THINK")["review"])
        sounds[0]["risk"] = .60
        self.assertFalse(result(word("think",sounds),"THINK")["review"])
        self.assertTrue(result(word("think",sounds),"SINK")["review"])
        self.assertFalse(result(word("think",sounds,guessed=True),"SINK")["review"])
        sounds[0] = phone("θ","f",.9)
        self.assertFalse(result(word("think",sounds),"SINK")["review"])

    def test_independent_evidence_is_scoped_to_the_occurrence_and_sound(self):
        sounds = [phone("h"),phone("æ"),phone("d","v",.62)]
        ws = [word("had",sounds), word("had",sounds)]
        sections = [dict(firstWord=i, wordCount=1, reference="Had.", transcript=t, reliable=True)
                    for i,t in enumerate(("HAD","HAVE"))]
        tagged = annotate(dict(words=ws, sections=sections))["words"]
        self.assertEqual([w["review"] for w in tagged], [False,True])
        self.assertIsNot(tagged[0]["phones"][2],tagged[1]["phones"][2])
        missing_ending = word("walked",[phone("w"),phone("ɔː"),phone("k"),phone("t","",.85)])
        self.assertTrue(result(missing_ending,"WALK")["review"])

    def test_omission_requires_review_when_only_the_transcript_agrees(self):
        item = word("so", [phone("s"),phone("əʊ","oʊ",.9)], missing=True, flagged=True)
        cleared = result(item,"SO")
        self.assertTrue(cleared["missing"])
        self.assertFalse(cleared["omission"] or cleared["review"])
        self.assertTrue(result(item,"")["omission"])
        item["phones"][0]["end"] = None
        self.assertTrue(result(item,"SO")["omission"])

    def test_whole_word_verdict_without_a_specific_sound(self):
        item = word("salt",[],flagged=True)
        self.assertTrue(result(item,"BACK")["review"])
        self.assertFalse(result(item,"SALT")["review"])
        self.assertFalse(result(word("salt",[]),"BACK")["review"])
