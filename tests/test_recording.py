"""Offline tests by default. Real system capture requires explicit opt-in."""
import os
import struct
import tempfile
import time
import unittest
import wave
from pathlib import Path
from unittest.mock import Mock, patch

os.environ.setdefault("QT_QPA_PLATFORM", "offscreen")
from PySide6.QtCore import Qt
from PySide6.QtMultimedia import QMediaPlayer
from PySide6.QtTest import QTest
from PySide6.QtWidgets import QApplication, QMessageBox

from app import MainWindow
from core import Edit, export_audio, probe
from recording import SystemRecording
from theme import apply_theme


class RecordingTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.qt = QApplication.instance() or QApplication([])
        apply_theme(cls.qt)

    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)

    def test_silence_and_unique_names(self):
        session = SystemRecording(self.root)
        path, f = session._create()
        with f:
            f.write(b"untouched")
        other, f = session._create()
        f.close()
        self.assertNotEqual(path, other)
        self.assertEqual(path.read_bytes(), b"untouched")
        session.stop.set()
        session._packets.put((time.monotonic(), bytes(1024)))
        self.assertIsNone(session._record(Mock(), 48000, 2, "test"))
        self.assertEqual(set(self.root.iterdir()), {path, other})

    def test_stereo_and_gap(self):
        session = SystemRecording(self.root)
        session.stop.set()
        session._packets.put((1.01, struct.pack("<ii", 1 << 27, -(1 << 29)) * 480))
        session._packets.put((1.51, struct.pack("<ii", 0, 1 << 28) * 480))
        with patch("recording.time.monotonic", side_effect=[1, 2]):
            info = session._record(Mock(), 48000, 2, "test")
        self.assertEqual(info.duration, 1)
        self.assertEqual(session.peaks[0], .25)
        self.assertEqual(session.peaks[10], 0)
        with wave.open(str(info.path)) as stream:
            self.assertEqual((stream.getnchannels(), stream.getnframes()), (2, 48000))
            self.assertEqual(struct.unpack("<ii", stream.readframes(1)), (1 << 27, -(1 << 29)))
            stream.setpos(24000-1)
            self.assertEqual(struct.unpack("<iiii", stream.readframes(2)), (0, 0, 0, 1 << 28))

    def wait(self, condition):
        deadline = time.monotonic() + 12
        while not condition():
            QTest.qWait(20)
            self.assertLess(time.monotonic(), deadline)

    def open_window(self):
        w = MainWindow()
        w.audio.setMuted(True)
        w.show()
        QTest.qWait(40)
        def close():
            if w.recording:
                w.toggle_recording()
            self.wait(lambda: not w.busy and not w.jobs)
            w.saved_edit = w.edit
            w.close()
        self.addCleanup(close)
        music = patch("app.QStandardPaths.writableLocation", return_value=str(self.root))
        warning = patch.object(QMessageBox, "warning")
        music.start()
        self.addCleanup(music.stop)
        self.warning = warning.start()
        self.addCleanup(warning.stop)
        return w

    def test_controls_stop_and_error(self):
        w = self.open_window()
        def no_signal(session):
            session.stop.wait(5)
        with patch.object(SystemRecording, "run", no_signal):
            w.record_button.click()
            self.assertTrue(w.busy and w.record_button.isEnabled())
            self.assertFalse(w.open_button.isEnabled() or w.play_button.isEnabled())
            w.close()
            self.assertFalse(w.closed)
            self.wait(lambda: not w.busy)
        self.assertIn("未检测到声音", w.status.text())
        self.assertIsNone(w.wave.live)
        self.assertEqual(w.windowTitle(), "AudioCut")
        with patch.object(SystemRecording, "run", side_effect=OSError("Device unavailable")), self.assertLogs():
            w.record_button.click()
            self.wait(lambda: not w.busy)
        self.warning.assert_called_once()
        self.assertTrue(w.open_button.isEnabled() and w.record_button.isEnabled())

    @unittest.skipUnless(os.getenv("AUDIOCUT_TEST_LOOPBACK") == "1", "requires real system output")
    def test_live_capture(self):
        w = self.open_window()
        QTest.keyClick(w, Qt.Key.Key_R, Qt.KeyboardModifier.ControlModifier)
        self.wait(lambda: self.warning.called or (w.recording and w.recording.device))
        self.assertFalse(self.warning.called, self.warning.call_args)
        print("LOOPBACK READY", flush=True)
        QTest.qWait(1100)
        self.assertTrue(any(w.wave.live))
        w.theme_button.click()
        QTest.qWait(700)
        start = time.monotonic()
        w.record_button.click()
        self.wait(lambda: not w.busy and not w.jobs)
        print("Qt stop to editor", round(time.monotonic() - start, 3), "seconds")
        self.assertFalse(self.warning.called, self.warning.call_args)
        self.assertTrue(w.editing and w.info and w.wave.peaks, w.status.text())
        self.assertEqual(w.info.path.parent, self.root / "AudioCut" / "Recordings")
        self.assertNotEqual(w.player.playbackState(), QMediaPlayer.PlaybackState.PlayingState)
        self.assertAlmostEqual(w.info.duration, 1.8, delta=.35)
        path = export_audio(w.info, Edit(.1, 1.1, .1, .2), self.root / "clip.wav", "wav")
        self.assertAlmostEqual(probe(path).duration, 1, places=3)
        print("PASS Qt loopback, stop, edit and export", w.info.duration, w.info.sample_rate)
