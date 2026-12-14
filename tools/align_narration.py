"""Offline Russian speech alignment. Read a UTF-8 JSON batch of audio paths and scripts."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import tempfile

from faster_whisper import WhisperModel
from faster_whisper.audio import decode_audio
from faster_whisper.audio import pad_or_trim
from faster_whisper.tokenizer import Tokenizer


def word_starts(model, tokenizer, path, words):
    audio = decode_audio(str(path), sampling_rate=16000)
    if len(audio) > 30 * 16000:
        return None
    ids, boundaries = [], []
    for word in words:
        boundaries.append(len(ids))
        ids.extend(tokenizer.encode(" " + word))
    if not ids or len(ids) > 430:
        return None
    features = model.feature_extractor(audio)
    encoded = model.encode(pad_or_trim(features))
    alignment = model.model.align(encoded, tokenizer.sot_sequence, [ids], min(3000, features.shape[-1]))[0]
    starts = {}
    for token_index, frame in alignment.alignments:
        starts.setdefault(token_index, round(1000 * frame / model.tokens_per_second))
    return [starts[i] for i in boundaries]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("batch", type=Path)
    parser.add_argument("cache", type=Path)
    options = parser.parse_args()
    entries = json.loads(options.batch.read_text(encoding="utf-8-sig"))
    model = WhisperModel("medium", device="cpu", compute_type="int8", cpu_threads=4, local_files_only=True)
    tokenizer = Tokenizer(model.hf_tokenizer, model.model.is_multilingual, task="transcribe", language="ru")
    options.cache.mkdir(parents=True, exist_ok=True)
    for entry in entries:
        path = Path(entry["path"])
        words = re.findall(r"[^\W_]+", entry["text"].replace("\u0301", ""))
        marks = word_starts(model, tokenizer, path, words)
        if not marks:
            continue
        digest = hashlib.sha256()
        with path.open("rb") as stream:
            for chunk in iter(lambda: stream.read(1024 * 1024), b""):
                digest.update(chunk)
        destination = options.cache / (digest.hexdigest() + ".json")
        with tempfile.NamedTemporaryFile("w", dir=options.cache, encoding="utf-8", delete=False) as temp:
            json.dump({"words": words, "starts": marks}, temp, ensure_ascii=False)
        os.replace(temp.name, destination)
        print(f"{len(words)} words, last at {marks[-1]} ms")


if __name__ == "__main__":
    main()
