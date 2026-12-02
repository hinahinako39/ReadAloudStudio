"""Word-level reading cues for a prepared British English sentence."""

from passages import PUNCT, TOKEN


FUNCTION_WORDS = frozenset("""
    a an the this that these those each either neither some any all both every no
    i me my mine myself we us our ours ourselves you your yours yourself yourselves
    he him his himself she her hers herself it its itself they them their theirs themselves
    who whom whose which what whoever whatever there
    about above across after against along among around as at before behind below beneath
    beside between beyond by despite down during except for from in inside into near of
    off on onto opposite out outside over past since through throughout till to toward
    towards under underneath until up upon via with within without
    and but or nor so yet although because if once than though unless when whenever
    where whereas wherever whether while how not
    am are is was were be been being have has had having do does did doing
    can could may might must shall should will would ought need dare
    i'm you're he's she's it's we're they're i've you've we've they've
    that's there's here's what's who's where's when's how's
    i'll you'll he'll she'll it'll we'll they'll i'd you'd he'd she'd we'd they'd
    isn't aren't wasn't weren't haven't hasn't hadn't don't doesn't didn't
    can't couldn't won't wouldn't shouldn't mustn't shan't mightn't needn't
""".split())
_VOWELS = frozenset("aeiouæɑɒɔəɛɜɪʊʌ")


def vowel(phone):
    return bool(phone) and phone[0] in _VOWELS


def can_link_r(spelling, phones):
    return spelling.casefold().endswith(("r", "re")) and bool(phones) and vowel(phones[-1])


def sentence_hints(sentence, groups, stressed_forms, weak_forms):
    """The caller supplies aligned phone groups and dictionary spellings, without inference."""
    tokens = list(TOKEN.finditer(sentence.translate(PUNCT)))
    hints = []
    for i, (token, phones, stress) in enumerate(zip(tokens, groups, stressed_forms, strict=True)):
        word = token.group().casefold()
        following = tokens[i + 1] if i + 1 < len(tokens) else None
        gap = sentence[token.end():following.start()] if following else ""
        # The contracted pronoun + be is unstressed in running text, independently of scoring variants.
        weak = (word in weak_forms or word == "it's") and following is not None and not gap.lstrip().startswith((",", ".", "，", "。"))
        link = None
        if following and gap.isspace() and phones and groups[i + 1] and vowel(groups[i + 1][0]):
            if can_link_r(word, phones):
                link = "r"
            elif not vowel(phones[-1]) and phones[-1][0].isalpha():
                link = "consonant"
        hints.append({"role": "function" if word in FUNCTION_WORDS else "content",
                      "weak": weak, "stressIpa": stress, "linkNext": link})
    return hints
