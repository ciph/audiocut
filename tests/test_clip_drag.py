"""Offscreen Qt clip drag with a silent input and an isolated Music folder."""
import os
from pathlib import Path
import sys
import time
import unittest
from unittest.mock import patch
import uuid
import wave

os.environ.setdefault("QT_QPA_PLATFORM", "offscreen")
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from PySide6.QtCore import QPoint, Qt
from PySide6.QtTest import QTest
from PySide6.QtWidgets import QApplication

from app import MainWindow
from core import Edit, probe


class ClipTest(unittest.TestCase):
    def wait(self):
        deadline = time.monotonic() + 12
        while self.window.busy or self.window.jobs:
            QTest.qWait(20)
            self.assertLess(time.monotonic(), deadline, self.window.status.text())

    def test_drag_selection(self):
        app = QApplication.instance() or QApplication([])
        root = Path(__file__).resolve().parent / ("ui-tmp-" + uuid.uuid4().hex)
        root.mkdir()
        source = root / "静音 测试.wav"
        with wave.open(str(source), "wb") as f:
            f.setparams((1, 2, 48000, 0, "NONE", "not compressed"))
            f.writeframes(bytes(48000 * 2 * 2))
        w = self.window = MainWindow()
        w.audio.setMuted(True)
        w.show()
        folder = root / "AudioCut" / "Clips"
        try:
            w.open_path(source)
            self.wait()
            w.player.pause()
            w.set_editing(True)
            w.update_edit(Edit(.25, 1.75, .1, .2))
            mid = w.wave._plot().center().toPoint()
            dest = mid + QPoint(app.startDragDistance()+10, 0)
            button = Qt.MouseButton.LeftButton
            with patch.object(w, "prepare_preview") as seek:
                QTest.mouseClick(w.wave, button, pos=mid)
                seek.assert_called_once()
                with patch("app.QStandardPaths.writableLocation", return_value=str(root)), patch("app.QDrag") as drag:
                    for accepted in (True, True, False):
                        drag.return_value.exec.return_value = (Qt.DropAction.CopyAction if accepted
                                                              else Qt.DropAction.IgnoreAction)
                        QTest.mousePress(w.wave, button, pos=mid)
                        QTest.mouseMove(w.wave, dest)
                        self.assertTrue(w.busy)
                        self.wait()
                        QTest.mouseRelease(w.wave, button, pos=dest)
                        data = drag.return_value.setMimeData.call_args.args[0]
                        path = Path(data.urls()[0].toLocalFile())
                        self.assertEqual(path.exists(), accepted)
                        self.assertEqual(path.parent, folder)
                        if accepted:
                            self.assertEqual(probe(path).duration, 1.5)
                    self.assertEqual(drag.return_value.exec.call_count, 3)
                    seek.assert_called_once()
            self.assertEqual(w.saved_edit, w.edit)
            self.assertEqual(sorted(f.name for f in folder.glob("*.wav")), [
                "静音 测试_00m00s250-00m01s750.wav", "静音 测试_00m00s250-00m01s750_02.wav"])
            self.assertTrue(w.close())
            self.assertEqual(len(list(folder.glob("*.wav"))), 2)
        finally:
            w.saved_edit = w.edit
            w.close()
            QTest.qWait(30)
            if folder.is_dir():
                for path in folder.glob("*.wav"):
                    path.unlink()
                folder.rmdir()
                folder.parent.rmdir()
            source.unlink()
            root.rmdir()


if __name__ == "__main__":
    unittest.main()
