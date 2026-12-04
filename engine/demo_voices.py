"""Offline British demonstration voices and their spoken word transcriptions."""
from base64 import b64encode
from functools import lru_cache
from pathlib import Path
import os
import re
import threading
import unicodedata


VOICES = {"gb-cori": "cori", "gb-northern": "northern_english_male"}
_CACHE = Path(__file__).parent / "models" / "hub" / "models--rhasspy--piper-voices"
# Both bundled model configs specify this English pronunciation dictionary.
_GB_PHONES = "en-gb-x-rp"
# eSpeak uses the weak article even when "the" is the entire utterance.
_CITATION = {"the": "ðˈiː"}
# The first CMUdict entry for each of these is a reduced form in running speech.
US_CITATION = {"a": ("EY1",), "and": ("AE1","N","D"), "the": ("DH","IY1")}
_VOWELS = re.compile(r"eɪ|aɪ|ɔɪ|əʊ|aʊ|ɪə|eə|ʊə|[aeiouɑɐɒæɔəɛɜɪʊʌ̩]")
_lock = threading.Lock()  # eSpeak has process-wide voice selection.


@lru_cache(maxsize=1)
def _phonemizer():
    from piper.phonemize_espeak import EspeakPhonemizer
    return EspeakPhonemizer()


@lru_cache(maxsize=4096)
def british_ipa(word):
    if word.casefold() in _CITATION:
        return _CITATION[word.casefold()].replace("ˈ", "")
    with _lock:
        groups = _phonemizer().phonemize(_GB_PHONES, word)
    ipa = unicodedata.normalize("NFC", " ".join("".join(group) for group in groups)).strip()
    if len(_VOWELS.findall(ipa)) == 1:
        ipa = ipa.replace("ˈ", "").replace("ˌ", "")
    return ipa


def model_path(voice_id):
    name = VOICES[voice_id]
    for ref in (name, "main"):  # Older installations share one revision for both voices.
        try:
            revision = (_CACHE / "refs" / ref).read_text(encoding="utf-8").strip()
        except FileNotFoundError:
            continue
        if not re.fullmatch(r"[a-fA-F0-9]{40}", revision):
            continue
        folder = _CACHE / "snapshots" / revision / "en" / "en_GB" / name / "medium"
        model = folder / f"en_GB-{name}-medium.onnx"
        if os.name == "nt" and len(str(model)) + len(".json") >= 260:
            path = str(model.absolute())
            model = Path("\\\\?\\UNC\\" + path[2:] if path.startswith("\\\\") else "\\\\?\\" + path)
        if model.is_file() and Path(str(model) + ".json").is_file():
            return model
    return None


@lru_cache(maxsize=len(VOICES))
def _load(voice_id):
    from piper import PiperVoice
    model = model_path(voice_id)
    if model is None:
        raise FileNotFoundError("The selected British voice has not been downloaded.")
    return PiperVoice.load(model)


def synthesize(voice_id, text, *, isolated=False):
    # Practice text is plain English. Brackets in an article are literal punctuation.
    text = text.replace("[[", " ").replace("]]", " ")
    if isolated and text.casefold() in _CITATION:
        text = "[[" + _CITATION[text.casefold()] + "]]"
    with _lock:
        voice = _load(voice_id)
        sample_rate = voice.config.sample_rate
        gap = bytes(2 * round(sample_rate * .22))
        pcm = gap.join(chunk.audio_int16_bytes for chunk in voice.synthesize(text))
    if not pcm:
        raise ValueError("这段文字没有生成可播放的声音。")
    return {"pcm": b64encode(pcm).decode("ascii"), "sampleRate": sample_rate}
