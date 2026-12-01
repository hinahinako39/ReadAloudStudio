"""Regression cases for online tracking and independent transcript evidence."""
import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "engine"))
from live_reader import locate_cursor
from transcript_evidence import compare


def tokens(words, start=0):
    return [(word, start + i*.25, start + i*.25 + .2) for i, word in enumerate(words.split())]


class FollowTests(unittest.TestCase):
    def test_recover_after_skipping_words(self):
        ref = "We closed the door and went outside. By the time I got there the sun was shining."
        got = locate_cursor(ref, tokens("got there the sun", 4), 1, .5)
        self.assertEqual(got["cursor"], 14)

    def test_join_asr_tokens(self):
        ref = "Please pick up a notebook from the desk."
        got = locate_cursor(ref, tokens("a note book from"), 2, -.1)
        self.assertEqual(got["cursor"], 5)

    def test_old_audio_cannot_advance_a_repeated_phrase(self):
        ref = "Go now. Go now."
        heard = tokens("go now")
        self.assertEqual(locate_cursor(ref, heard, 1, heard[-1][2])["cursor"], 1)
        self.assertEqual(locate_cursor(ref, tokens("go now", 1), 1, .45)["cursor"], 3)
        self.assertEqual(locate_cursor(ref, [], 1, .45), {"cursor": 1, "end": .45})

    def test_identical_refrains_do_not_trigger_a_distant_seek(self):
        ref = "The story starts with a quiet room. Take me back home. We pass the school. Take me back home."
        self.assertLess(locate_cursor(ref, tokens("take me back home"), 0, -.1)["cursor"], 7)


class EvidenceTests(unittest.TestCase):
    def test_sentence_keeps_alternate_word_divisions_together(self):
        data = compare("I asked for an ice cream.", "I ASKED FOR A NICE CREAM", True)
        self.assertEqual(len(data["changes"]), 1)
        span = data["changes"][0]
        self.assertEqual((span["reference"], span["transcript"], span["first"], span["count"]),
                         ("an ice", "A NICE", 3, 2))
        self.assertTrue(span["sameSounds"] and span["resegmented"])
        self.assertEqual(span["boundarySounds"], "n")
        self.assertEqual([w.lower() for w in span["boundaryWords"]], ["an", "nice"])

    def test_sentence_preserves_missing_inserted_and_separate_changes(self):
        spans = compare("Please put the blue bag there.", "PLEASE JUST PUT BLUE BACK THERE", True)["changes"]
        self.assertEqual([(s["id"], s["reference"], s["transcript"]) for s in spans],
                         [(1, "", "JUST"), (2, "the", ""), (3, "bag", "BACK")])
        matched = compare("I’ll bring 22 pens.", "I'LL BRING TWENTY TWO PENS", True)
        self.assertEqual(matched["changes"], [])
        numeric = compare("I’ll bring 22 pens.", "I'LL BRING TWENTY THREE PENS", True)["changes"]
        self.assertEqual((numeric[0]["reference"], numeric[0]["transcript"]), ("22", "TWENTY THREE"))
        spelling = compare("Turn right.", "TURN WRITE", True)["changes"][0]
        self.assertTrue(spelling["sameSounds"])
        self.assertFalse(spelling["resegmented"])

    def test_case_and_punctuation_are_not_sound_differences(self):
        self.assertEqual(compare("Be gentle.", "BE GENTLE"), [])
        self.assertEqual(compare("I’ll sing.", "I'LL SING"), [])

    def test_citation_forms_and_homophones(self):
        had = compare("We had time.", "WE HAVE TIME")[0]
        self.assertEqual((had["kind"], had["position"], had["target"], had["alternative"]),
                         ("contrast", "final", "d", "v"))
        self.assertEqual(compare("Turn right.", "TURN WRITE")[0]["kind"], "homophone")
        self.assertEqual(compare("We walked home.", "WE WALK HOME")[0]["kind"], "ending")


if __name__ == "__main__":
    unittest.main()
