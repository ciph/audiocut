"""Windows output loopback for the Qt edition. Never select an input fallback."""
import queue
from array import array
import threading
import time
import wave
from datetime import datetime

from core import AudioInfo


class SystemRecording:
    def __init__(self, folder):
        self.folder = folder
        self.device = ""
        self.started = None
        self.stop = threading.Event()
        self.warning = ""
        self.peak = 0.0
        self.peaks = array("f")
        self._packets = queue.Queue(maxsize=256)

    def _create(self):
        self.folder.mkdir(parents=True, exist_ok=True)
        stem = datetime.now().strftime("AudioCut_%Y%m%d_%H%M%S")
        number = 1
        while True:
            suffix = "" if number == 1 else f"_{number:02d}"
            path = self.folder / f"{stem}{suffix}.wav"
            try:
                return path, path.open("xb")
            except FileExistsError:
                number += 1

    def run(self):
        try:
            import pyaudiowpatch as pa
        except ImportError as exc:
            raise RuntimeError("系统内录需要 Windows 和 PyAudioWPatch，请安装项目依赖。") from exc

        def packet(data, frames, timing, flags):
            if self.stop.is_set():
                return None, pa.paComplete
            try:
                self._packets.put_nowait((time.monotonic(), data))
            except queue.Full:
                self.warning = "写盘速度不足，录音提前结束"
                self.stop.set()
                return None, pa.paAbort
            return None, pa.paContinue

        with pa.PyAudio() as manager:
            try:
                device = manager.get_default_wasapi_loopback()
            except (OSError, LookupError) as exc:
                raise RuntimeError("找不到可内录的 Windows 默认播放设备。") from exc
            if not device.get("isLoopbackDevice"):
                raise RuntimeError("未找到系统回环设备。")
            rate = int(device["defaultSampleRate"])
            channels = int(device["maxInputChannels"])
            if self.stop.is_set():
                return None
            with manager.open(format=pa.paInt32, channels=channels, rate=rate, input=True,
                              input_device_index=device["index"], frames_per_buffer=1024,
                              stream_callback=packet, start=False) as stream:
                return self._record(stream, rate, channels, device["name"].removesuffix(" [Loopback]"))

    def _record(self, stream, rate, channels, name):
        path, raw = self._create()
        signal = False
        width = channels * 4
        block = 1024
        silence = bytes(width * block)

        def write(data, peak):
            first = output.getnframes() // block
            output.writeframesraw(data)
            last = (output.getnframes() - 1) // block
            while len(self.peaks) <= last:
                self.peaks.append(0.)
            if peak:
                for i in range(first, last + 1):
                    self.peaks[i] = max(self.peaks[i], peak)

        def pad_to(frame):
            missing = frame - output.getnframes()
            while missing > 0:
                write(silence[:missing * width], 0)
                missing -= block

        try:
            with raw, wave.open(raw, "wb") as output:
                output.setparams((channels, 4, rate, 0, "NONE", "not compressed"))
                self.started = time.monotonic()
                stream.start_stream()
                self.device = name
                try:
                    while not self.stop.is_set() or not self._packets.empty():
                        try:
                            stamp, data = self._packets.get(timeout=.04)
                        except queue.Empty:
                            if not self.stop.is_set() and not stream.is_active():
                                raise OSError("默认播放设备已断开")
                            if (time.monotonic() - self.started) * rate * width > 0xF0000000:
                                self.warning = "已达到单个 WAV 的容量上限"
                                break
                            continue
                        if not data:
                            continue
                        # A silent endpoint can stop sending packets. Restore long
                        # pauses, ignoring normal block scheduling jitter.
                        frame = round((stamp - self.started) * rate) - len(data) // width
                        if frame * width > 0xF0000000 or output.getnframes() * width > 0xF0000000:
                            self.warning = "已达到单个 WAV 的容量上限"
                            break
                        if frame - output.getnframes() > rate // 20:
                            pad_to(frame)
                        samples = memoryview(data).cast("i")
                        level = max(max(samples), -min(samples))
                        peak = level / 2147483648
                        self.peak = max(self.peak, peak)
                        write(data, peak)
                        signal |= level > 1
                except OSError as exc:
                    if not signal:
                        raise
                    self.warning = f"录音中断，已保留可用片段 · {exc}"
                finally:
                    self.stop.set()
                    elapsed = time.monotonic() - self.started
                    if stream.is_active():
                        stream.stop_stream()
                if signal and not self.warning:
                    pad_to(min(round(elapsed * rate), 0xF0000000 // width))
                frames = output.getnframes()
            return AudioInfo(path, frames / rate, rate, channels, "pcm_s32le", 32, {}) if signal else None
        finally:
            if not signal:
                path.unlink(missing_ok=True)
