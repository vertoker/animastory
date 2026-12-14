"""Local Piper smoke test; run with the installed Piper Python interpreter."""
import importlib.util
import os
from pathlib import Path
import tempfile
import unittest
import wave


helper = Path(__file__).resolve().parents[1] / "tools" / "narrate.py"
spec = importlib.util.spec_from_file_location("animastory_narrate", helper)
narrate = importlib.util.module_from_spec(spec)
spec.loader.exec_module(narrate)


class NarrationTests(unittest.TestCase):
    def test_cleanup_preserves_stress_and_ellipsis(self):
        text = "# **за\u0301мок**… [замо\u0301к](https://example.invalid)"
        self.assertEqual("за\u0301мок… замо\u0301к", narrate.clean_text(text))
        self.assertEqual([("за\u0301мок", True), ("замо\u0301к", True)],
                         list(narrate.chunks(narrate.clean_text(text))))

    def test_local_voice_distinguishes_stress_and_writes_ellipsis_pause(self):
        local = os.environ.get("LOCALAPPDATA")
        model = Path(local or "") / "Animastory" / "voices" / "ru_RU-irina-medium.onnx"
        if not local or not model.is_file() or not Path(str(model) + ".json").is_file():
            self.skipTest("Local Piper Irina voice is unavailable")
        try:
            from piper_tts import PiperVoice
        except ImportError:
            try:
                from piper import PiperVoice
            except ImportError:
                self.skipTest("Piper Python package is unavailable")
        voice = PiperVoice.load(str(model), use_cuda=False)
        first = voice.phonemize("за\u0301мок")
        second = voice.phonemize("замо\u0301к")
        self.assertNotEqual(first, second)
        self.assertIn("ˈ", first[0])
        self.assertIn("ˈ", second[0])
        joined = voice.phonemize("за\u0301мок… замо\u0301к")
        self.assertEqual(2, sum(sentence.count("ˈ") for sentence in joined))
        with tempfile.TemporaryDirectory(prefix="animastory-narrate-test-") as temp:
            source = Path(temp) / "input.txt"
            target = Path(temp) / "output.wav"
            source.write_text("за\u0301мок… замо\u0301к", encoding="utf-8")
            narrate.main(["narrate.py", str(source), str(target)])
            with wave.open(str(target), "rb") as audio:
                self.assertEqual((1, 2), (audio.getnchannels(), audio.getsampwidth()))
                rate = audio.getframerate()
                frames = audio.readframes(audio.getnframes())
                self.assertIn(b"\0\0" * (rate // 2), frames)


if __name__ == "__main__":
    unittest.main()
