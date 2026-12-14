#!/usr/bin/env python3
"""Synthesize UTF-8 text with the locally installed Piper Russian voice.

Usage: %LOCALAPPDATA%/Animastory/voices/piper/Scripts/python.exe tools/narrate.py text.txt output.wav
The Irina model and its configuration must be in %LOCALAPPDATA%/Animastory/voices.
"""
import os
import re
import sys
import wave
from pathlib import Path


def clean_text(text):
    # Keep the words of links and images while discarding their destinations.
    text = re.sub(r"!?\[([^\]]+)\]\([^)]*\)", r"\1", text)
    text = re.sub(r"<[^>]+>", " ", text)
    text = re.sub(r"(?m)^\s{0,3}(?:#{1,6}\s+|>\s*|[-*+]\s+|\d+[.)]\s+)", "", text)
    text = re.sub(r"(?m)^\s*\[[ xX]\]\s*", "", text)
    text = re.sub(r"(?m)^\s*```[^\n]*$", "", text)
    text = re.sub(r"(?<!\w)[*_~`]+|[*_~`]+(?!\w)", "", text)
    text = text.replace("==", "")
    return re.sub(r"\s+", " ", text).strip()


def chunks(text, limit=700):
    # Ellipses become explicit silence, avoiding unsupported punctuation in the model.
    for section in re.split(r"(?:\.{3,}|…)", text):
        section = section.strip()
        if not section:
            continue
        while len(section) > limit:
            stop = max(section.rfind(mark, 0, limit) for mark in (". ", "! ", "? ", "; ", ", ", " "))
            if stop < 1:
                stop = limit
            yield section[:stop + 1].strip(), False
            section = section[stop + 1:].strip()
        if section:
            yield section, True


def main(argv):
    if len(argv) != 3:
        raise ValueError("Usage: python tools/narrate.py text.txt output.wav")
    local = os.environ.get("LOCALAPPDATA")
    if not local:
        raise RuntimeError("LOCALAPPDATA is not set; the local Piper voice cannot be found.")
    model_path = Path(local) / "Animastory" / "voices" / "ru_RU-irina-medium.onnx"
    if not model_path.is_file():
        raise FileNotFoundError(f"Piper voice not found: {model_path}")
    if not Path(str(model_path) + ".json").is_file():
        raise FileNotFoundError(f"Piper voice configuration not found: {model_path}.json")
    text = clean_text(Path(argv[1]).read_text(encoding="utf-8-sig"))
    if not text:
        raise ValueError("There is no text to narrate.")
    try:
        from piper_tts import PiperVoice
    except ImportError:
        from piper import PiperVoice
    model = PiperVoice.load(str(model_path), use_cuda=False)
    with wave.open(str(argv[2]), "wb") as output:
        sections = list(chunks(text))
        output_format = None
        for index, (part, pause_after) in enumerate(sections):
            for audio in model.synthesize(part):
                current_format = (audio.sample_channels, audio.sample_width, audio.sample_rate)
                if output_format is None:
                    output_format = current_format
                    output.setnchannels(audio.sample_channels)
                    output.setsampwidth(audio.sample_width)
                    output.setframerate(audio.sample_rate)
                if current_format != output_format:
                    raise ValueError("Piper returned inconsistent audio formats.")
                output.writeframes(audio.audio_int16_bytes)
            if pause_after and index + 1 < len(sections):
                if output_format is None:
                    raise ValueError("Piper returned no audio.")
                channels, width, rate = output_format
                output.writeframes(b"\0" * (channels * width * (rate // 2)))
        if output_format is None:
            raise ValueError("Piper returned no audio.")


if __name__ == "__main__":
    try:
        main(sys.argv)
    except Exception as error:
        print(str(error), file=sys.stderr)
        sys.exit(1)
