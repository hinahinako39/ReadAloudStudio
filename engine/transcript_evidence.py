"""Lexical evidence from the independent transcript and the British dictionaries."""
from difflib import SequenceMatcher
from bisect import bisect_right
from itertools import accumulate, chain, islice, product

import gb_reference
from passages import PUNCT, TOKEN, spoken_tokens


def phone_position(index, length):
    if length == 1:
        return "whole"
    return "initial" if index == 0 else "final" if index == length-1 else "middle"


def _changes(matcher, expanded):
    for kind, a, b, c, d in matcher.get_opcodes():
        if kind == "equal":
            continue
        # Adjacent one-for-one changes (e.g. "words had" / "wards have") can
        # each have a different acoustic explanation. Keep expanded numbers together.
        if kind == "replace" and b-a == d-c and b-a > 1 and expanded[b-1][1]-expanded[a][1]+1 == b-a:
            for i in range(b-a):
                yield kind,a+i,a+i+1,c+i,c+i+1
        else:
            yield kind,a,b,c,d


def compare(reference, transcript, include_sentence=False):
    written = TOKEN.findall(reference.translate(PUNCT))
    expanded = [(part.casefold().replace("'", ""), index) for index, token in enumerate(written)
                for part in spoken_tokens(token)]
    heard_written = TOKEN.findall(transcript.translate(PUNCT))
    heard_expanded = [(part, index) for index, word in enumerate(heard_written) for part in spoken_tokens(word)]
    heard = [part for part, _ in heard_expanded]
    matcher = SequenceMatcher(None, [w for w, _ in expanded],
                              [w.casefold().replace("'", "") for w in heard], autojunk=False)
    facts = []
    for kind, a, b, c, d in _changes(matcher, expanded):
        first = expanded[a][1] if a < len(expanded) else len(written)
        last = expanded[b-1][1] + 1 if b > a else first
        left, right = " ".join(written[first:last]), " ".join(heard[c:d]).lower()
        # A tied alignment in a repeated phrase can place an unchanged spelling
        # inside a replacement block. Case and apostrophe differences carry no phone evidence.
        if left and right and left.casefold().replace("'", "") == right.casefold().replace("'", ""):
            continue
        target = alternative = ""
        position = ""
        if kind == "replace" and b-a == d-c == last-first == 1 and not (
                gb_reference.is_guessed(left) or gb_reference.is_guessed(right)):
            known, other = gb_reference._options(left), gb_reference._options(right)
            if set(known).intersection(other):
                kind = "homophone"
            else:
                # Citation forms suggest a contrast. They do not identify sounds in a recording.
                lhs, rhs = known[0], other[0]
                if len(lhs) == len(rhs):
                    differences = [(i, p, q) for i,(p,q) in enumerate(zip(lhs, rhs)) if p != q]
                    if len(differences) == 1:
                        at,target,alternative = differences[0]
                        kind,position = "contrast",phone_position(at,len(lhs))
                elif len(lhs) == len(rhs) + 1 and lhs[:-1] == rhs:
                    kind, target, position = "ending", lhs[-1], "final"
        facts.append(dict(kind=kind, index=first, reference=left, heard=right,
                          target=target, alternative=alternative, position=position, count=last-first))
    if not include_sentence:
        return facts

    # Keep adjacent edits together. A moved word boundary (e.g. "an ice" / "a nice")
    # can explain several changed words in the same stretch of speech.
    spans = []
    for a, b, c, d in _written_spans(matcher, expanded, heard_expanded):
        first = expanded[a][1] if a < len(expanded) else len(written)
        last = expanded[b-1][1] + 1 if b > a else first
        start = heard_expanded[c][1] if c < len(heard) else len(heard_written)
        stop = heard_expanded[d-1][1] + 1 if d > c else start
        source_parts = spoken_tokens(" ".join(written[first:last]))
        source_forms, heard_forms, same_sounds, resegmented, moved, owners = _span_forms(source_parts, heard[c:d])
        spans.append(dict(id=len(spans)+1, first=first, count=last-first,
                          reference=" ".join(written[first:last]), transcript=" ".join(heard_written[start:stop]),
                          sourceForms=source_forms, heardForms=heard_forms, sameSounds=same_sounds,
                          resegmented=resegmented, boundarySounds=moved, boundaryWords=owners))
    return dict(words=facts, changes=spans)


def _written_spans(matcher, left, right):
    # A partial edit to "22" / "twenty three" must quote the whole written numeral and
    # its whole ASR counterpart. Only split where both original spellings have a word edge.
    def edge(tokens, pos):
        return pos == 0 or pos == len(tokens) or tokens[pos-1][1] != tokens[pos][1]

    start_l = start_r = 0
    changed = False
    pending = None
    for tag, a, b, c, d in matcher.get_opcodes():
        ends = zip(range(a+1, b+1), range(c+1, d+1)) if tag == "equal" else [(b, d)]
        changed |= tag != "equal"
        for end_l, end_r in ends:
            if not (edge(left, end_l) and edge(right, end_r)):
                continue
            if changed:
                pending = (pending[0] if pending else start_l, end_l,
                           pending[2] if pending else start_r, end_r)
            elif pending:
                yield pending
                pending = None
            start_l, start_r, changed = end_l, end_r, False
    if pending:
        yield pending


def _span_forms(written, heard):
    def options(words):
        return [((),) if gb_reference.is_guessed(w) else gb_reference._options(w) for w in words]

    def variants(forms):
        # Check common weak forms on short stretches; keep the cost bounded for long replacements.
        return islice(product(*forms), 64)

    left, right = options(written), options(heard)
    a, b = [x[0] for x in left], [x[0] for x in right]
    match = False
    resegmented = False
    boundary = []
    owners = []
    if a and b and all(a + b):
        readings = {tuple(chain.from_iterable(row)): row for row in variants(left)}
        for row in variants(right):
            sounds = tuple(chain.from_iterable(row))
            if sounds not in readings:
                continue
            a, b, match = readings[sounds], row, True
            left_edges = list(accumulate(map(len, a)))[:-1]
            right_edges = list(accumulate(map(len, b)))[:-1]
            resegmented = left_edges != right_edges
            if len(left_edges) == len(right_edges):
                for p, q in zip(left_edges, right_edges):
                    if p != q:
                        boundary.extend(sounds[min(p, q):max(p, q)])
                        for index in range(min(p, q), max(p, q)):
                            pair = (written[bisect_right(left_edges, index)], heard[bisect_right(right_edges, index)])
                            if pair not in owners:
                                owners.append(pair)
            break
    return (["".join(v) for v in a], ["".join(v) for v in b], match, resegmented,
            "".join(boundary), list(owners[0]) if len(owners) == 1 else [])
