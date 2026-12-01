"""Locate read-aloud speech in the script. These positions never enter the saved assessment."""
from bisect import bisect_left
from functools import lru_cache

import numpy as np

from passages import TOKEN, PUNCT, spoken_tokens, timed_words


@lru_cache(maxsize=16)
def script(reference):
    return tuple((part.casefold().replace("'", ""), i)
                 for i, word in enumerate(TOKEN.findall(reference.translate(PUNCT)))
                 for part in spoken_tokens(word))


@lru_cache(maxsize=4096)
def units(word, phonetic):
    if not phonetic:
        return tuple(word)
    import gb_reference
    return gb_reference._options(word)[0] or tuple(word)


@lru_cache(maxsize=32)
def track(reference, phonetic):
    symbols, owners = [], []
    for word, index in script(reference):
        segment = units(word, phonetic)
        symbols.extend(segment)
        owners.extend([index]*len(segment))
    return np.asarray(symbols), np.asarray(owners), np.arange(len(owners), dtype=np.int32)


@lru_cache(maxsize=2048)
def unique_context(reference, first, last):
    words = [word for word,index in script(reference)]
    section = [word for word,index in script(reference) if first <= index <= last]
    n = len(section)
    return n>=3 and sum(words[i:i+n]==section for i in range(len(words)-n+1))==1


def matched_units(matrix, query, symbols, stop, pos):
    """Trace only exact unit pairs on the winning local alignment."""
    row, col = stop-1, pos
    matches = [(row,col)]
    while row and col and matrix[row,col]>0:
        value = matrix[row,col]
        equal = query[row-1] == symbols[col-1]
        if value == matrix[row-1,col-1] + (3 if equal else -2):
            row-=1
            col-=1
            if equal:
                matches.append((row,col))
        elif value == matrix[row-1,col]-2:
            row-=1
        else:
            col-=1
    return matches

def align_window(reference, heard, cursor, last_end, phonetic):
    """Local alignment over spelling or phones, ignoring ASR's potentially wrong word boundaries."""
    symbols, owners, ramp = track(reference, phonetic)
    left = bisect_left(owners, max(0, cursor-18))
    symbols, owners = symbols[left:], owners[left:]
    if not len(symbols):
        return []
    ramp = ramp[:len(symbols)] * 2
    query, boundaries = [], []
    for word, start, end in heard:
        begin = len(query)
        query.extend(units(word, phonetic))
        if len(query) > begin:
            boundaries.append((begin,len(query),start,end))
    # A semiglobal search with a free start can join/split ASR tokens and recover
    # after a skipped line. Horizontal gaps are a cumulative maximum with a linear penalty.
    matrix = np.zeros((len(query)+1,len(symbols)+1),dtype=np.int32)
    for i, char in enumerate(query,1):
        diag = matrix[i-1,:-1] + np.where(symbols==char,3,-2)
        base = np.maximum(np.maximum(diag,matrix[i-1,1:]-2),0)
        matrix[i,1:] = np.maximum.accumulate(base+ramp)-ramp

    proposals = []
    past_units = max((b for _,b,_,end in boundaries if end<=last_end+.025),default=0)
    fresh_count = sum(end > last_end+.045 and (start+end)/2 > last_end-.015 for _,_,start,end in boundaries)
    for begin,stop,start,end in boundaries[-4:]:
        if end <= last_end+.045 or (start+end)/2 <= last_end-.015:
            continue
        # A trailing recognition error may alter the last unit. Keep an endpoint
        # just before it too, but a new highlight must always have fresh matched speech.
        for i in {stop, max(begin+1,stop-1)}:
            ends = np.flatnonzero((symbols==query[i-1]) & (owners>=max(0,cursor-3)))
            if not len(ends):
                continue
            scores = matrix[i-1,ends]+3
            near = owners[ends] <= cursor+max(4,fresh_count+2)
            candidates = set()
            for mask in (near,~near):
                group = np.flatnonzero(mask)
                if len(group):
                    best = scores[group].max()
                    # Include the nearest equally credible occurrence in repeated lines.
                    top = group[scores[group]>=best-3]
                    candidates.update(sorted(top,key=lambda k:(-scores[k],abs(owners[ends[k]]-cursor-1)))[:4])
            for k in candidates:
                pos = int(ends[k])
                index = int(owners[pos])
                matches = matched_units(matrix,query,symbols,i,pos)
                current = sum(q>=begin and int(owners[p])==index for q,p in matches)
                width = int(np.searchsorted(owners,index,side="right")-np.searchsorted(owners,index))
                tail = min(stop-begin,width)
                if current < min(2,tail) and not (current and len(matches)>=6 and pos and owners[pos-1]!=index):
                    continue
                if len(matches)==1 and (max(stop-begin,width)>1 or index!=cursor+1):
                    continue
                covered = len({int(owners[p]) for _,p in matches})
                delta = index-cursor
                remote = delta > max(4,fresh_count+2)
                if remote and (covered<3 or len(matches)<7 or scores[k]<16):
                    continue
                if remote and not unique_context(reference,max(index-5,int(owners[matches[-1][1]])),index):
                    continue
                if delta>1 and covered<2 and (current<3 or current/max(1,tail)<.72):
                    continue
                if delta>fresh_count+1 and covered<2:
                    continue
                # Recent context spanning the last confirmed time should also span
                # that occurrence in the script. This breaks ties between repeated refrains.
                checkpoint = next((int(owners[p]) for q,p in matches if q<past_units),None)
                error = abs(checkpoint-cursor) if checkpoint is not None else 0
                rank = float(scores[k]) - min(8,error)*1.5 - min(8,abs(delta-fresh_count))*.65
                if remote: rank -= 4
                if i<stop: rank -= 1
                proposals.append((rank,index,end,remote))
    return proposals


def locate_cursor(reference, heard, cursor, last_end):
    unchanged = {"cursor":cursor,"end":last_end}
    heard = [(word.casefold().replace("'",""),a,b) for word,a,b in heard[-20:] if word and b>a]
    if not any(b>last_end+.045 and (a+b)/2>last_end-.015 for _,a,b in heard):
        return unchanged
    # A tiny newest token can be an unstable CTC fragment. Compare both independent
    # spellings and dictionary phone sequences, then use agreement to resolve close candidates.
    layers = [align_window(reference,heard,cursor,last_end,kind) for kind in (False,True)]
    choices = {}
    for number,layer in enumerate(layers):
        other = layers[1-number]
        for rank,index,end,remote in layer:
            agreement = any(j==index and abs(t-end)<.04 for _,j,t,_ in other)
            value = (rank + (2.5 if agreement else 0), end, index, remote)
            if index not in choices or value>choices[index]:
                choices[index]=value
    if not choices:
        return unchanged
    ranked=sorted(choices.values(),reverse=True)
    score,end,index,remote=ranked[0]
    if index<=cursor or score<1.5:
        return unchanged
    if remote and any(abs(j-index)>3 and score-s<3.5 for s,_,j,_ in ranked[1:]):
        return unchanged
    return {"cursor":index,"end":round(end,4)}


def follow(request, reference, store, inference):
    import base64
    import binascii
    import math
    sample_rate = 16000
    try:
        pcm = base64.b64decode(request["pcm"], validate=True)
        cursor, offset, end = int(request["cursor"]), float(request["offset"]), float(request["end"])
        if (not 0 < len(pcm) <= sample_rate * 2 * 4 or len(pcm) % 2 or
                not all(map(math.isfinite, (offset, end))) or not 0 <= offset <= 300 or
                not -.1 <= end <= 300 or not -1 <= cursor < len(TOKEN.findall(reference.translate(PUNCT)))):
            raise ValueError()
    except (KeyError, TypeError, ValueError, binascii.Error) as exc:
        raise ValueError("Invalid live reading window.") from exc
    unchanged = {"cursor": cursor, "end": end}
    samples = np.frombuffer(pcm, dtype="<i2").astype(np.float32) / 32768
    tail = samples[-int(.42*sample_rate):]
    if len(samples) < sample_rate // 5 or np.abs(tail).max() < .002 or np.sqrt(np.mean(tail**2)) < .0008:
        return unchanged
    if not store.assessment_lock.acquire(False):
        return dict(unchanged, waiting=True)
    try:
        words = inference().run(timed_words, samples, sample_rate)
    finally:
        store.assessment_lock.release()
    heard = []
    for word, a, b in words:
        region = samples[max(0, int((a-.04)*sample_rate)):int((b+.04)*sample_rate)]
        if region.size and np.sqrt(np.mean(region**2)) >= .0015:
            heard.append((word, a+offset, b+offset))
    result = locate_cursor(reference, heard, cursor, end)
    if result["cursor"]==cursor and heard and heard[-1][2]>end+1.5:
        result["searching"]=True
    return result
