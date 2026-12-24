using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace AudioCut
{
    internal struct Edit
    {
        internal long Start, End, FadeIn, FadeOut;
        internal int InShape, OutShape;

        internal Edit(long frames)
        {
            End = frames;
            Start = FadeIn = FadeOut = 0;
            InShape = 1;
            OutShape = 7;
        }

        internal static readonly string[] Names = {
            "对数（底数 3）", "正弦（恒功率淡入）", "对数（底数 1.41）",
            "反 S 形曲线", "线性", "S 形曲线", "指数（底数 1.41）",
            "正弦（恒功率淡出）", "指数（底数 3）"
        };

        internal static double Rise(double x, int shape)
        {
            if (x <= 0 || x >= 1) return x <= 0 ? 0 : 1;
            switch (shape)
            {
                case 0: return Math.Log(1 + 2*x) / Math.Log(3);
                case 1: return Math.Sin(x * Math.PI / 2);
                case 2: return Math.Log(1 + .41*x) / Math.Log(1.41);
                case 3: return Math.Acos(1 - 2*x) / Math.PI;
                case 5: return (1 - Math.Cos(x * Math.PI)) / 2;
                case 6: return (Math.Pow(1.41, x) - 1) / .41;
                case 7: return 1 - Math.Cos(x * Math.PI / 2);
                case 8: return (Math.Pow(3, x) - 1) / 2;
                default: return x;
            }
        }

        internal double Gain(long frame)
        {
            long fromStart = frame - Start, toEnd = End - 1 - frame;
            double gain = fromStart < FadeIn ? Rise((double)fromStart / Math.Max(1, FadeIn-1), InShape) : 1;
            if (toEnd < FadeOut) gain *= 1 - Rise(1 - (double)toEnd / Math.Max(1, FadeOut-1), OutShape);
            return gain;
        }
    }

    internal static class Snd
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true, SetLastError = true)]
        static extern IntPtr GetProcAddress(IntPtr module, string name);

        static T Import<T>(IntPtr module, string name) where T : class
        {
            IntPtr fn = GetProcAddress(module,name);
            if (fn == IntPtr.Zero) throw new EntryPointNotFoundException(name);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(fn,typeof(T));
        }

        // Bind to this specific module without a second process-lifetime P/Invoke
        // reference. The loader can then unload and remove both DLLs on exit.
        internal static void Bind(IntPtr module)
        {
            sf_wchar_open = Import<Open>(module,"sf_wchar_open");
            sf_readf_float = Import<Read>(module,"sf_readf_float");
            sf_writef_float = Import<Write>(module,"sf_writef_float");
            sf_command = Import<Command>(module,"sf_command");
            sf_close = Import<Status>(module,"sf_close");
            sf_error = Import<Status>(module,"sf_error");
            sf_strerror = Import<Description>(module,"sf_strerror");
        }
        [StructLayout(LayoutKind.Sequential)]
        internal struct Info
        {
            public long Frames;
            public int Rate, Channels, Format, Sections, Seekable;
        }
        internal delegate IntPtr Open([MarshalAs(UnmanagedType.LPWStr)] string path, int mode, ref Info info);
        internal delegate long Read(IntPtr f, [Out] float[] data, long frames);
        internal delegate long Write(IntPtr f, float[] data, long frames);
        internal delegate int Command(IntPtr f, int command, ref double data, int size);
        internal delegate int Status(IntPtr f);
        delegate IntPtr Description(IntPtr f);
        internal static Open sf_wchar_open;
        internal static Read sf_readf_float;
        internal static Write sf_writef_float;
        internal static Command sf_command;
        internal static Status sf_close, sf_error;
        static Description sf_strerror;
        internal static Exception Error(IntPtr f)
        {
            return new InvalidDataException(Marshal.PtrToStringAnsi(sf_strerror(f)));
        }
    }

    // Keep one decoded stream on disk. Playback, seeking and export are independent
    // readers of the same frames. Windows deletes the cache after the last close.
    internal sealed class AudioFile : IDisposable
    {
        internal const int PeakStep = 256;
        internal readonly List<float> Peaks = new List<float>();
        internal readonly string Source, Extension;
        internal int Rate, Channels, Subtype;
        internal long Frames;
        readonly FileStream cache;
        const FileShare Sharing = FileShare.ReadWrite | FileShare.Delete;
        byte[] bytes = new byte[0];

        AudioFile(string path)
        {
            Source = Path.GetFullPath(path);
            Extension = Path.GetExtension(path).ToLowerInvariant();
            if (Extension == ".aif") Extension = ".aiff";
            if (Extension == ".wave") Extension = ".wav";
            cache = new FileStream(Path.Combine(Path.GetTempPath(), "AudioCut-" + Guid.NewGuid().ToString("N") + ".pcm"),
                FileMode.CreateNew, FileAccess.ReadWrite, Sharing, 65536, FileOptions.DeleteOnClose | FileOptions.SequentialScan);
        }

        internal static AudioFile Open(string path)
        {
            if (!File.Exists(path)) throw new FileNotFoundException("找不到该音频文件。", path);
            AudioFile a = new AudioFile(path);
            try
            {
                if (a.Extension == ".m4a" || a.Extension == ".aac") a.ReadWindows();
                else if (Array.IndexOf(Formats, a.Extension) >= 0) a.ReadNative();
                else throw new InvalidDataException("便携版不支持此格式，请选择常规音频文件。");
                if (a.Frames == 0) throw new InvalidDataException("文件中没有可播放的音频。");
                a.cache.Flush();
                a.bytes = null;
                return a;
            }
            catch { a.Dispose(); throw; }
        }

        void SetFormat(int rate, int channels)
        {
            if (rate < 1 || rate > 768000 || channels < 1 || channels > 32)
                throw new InvalidDataException("不支持此采样率或声道数。");
            Channels = channels;
            Rate = rate;
        }

        void ReadNative()
        {
            Snd.Info info = new Snd.Info();
            IntPtr f = Snd.sf_wchar_open(Source, 0x10, ref info);
            if (f == IntPtr.Zero) throw Snd.Error(f);
            try
            {
                SetFormat(info.Rate, info.Channels);
                Subtype = info.Format & 0xffff;
                float[] buf = new float[8192 * Channels];
                int read;
                while ((read = (int)Snd.sf_readf_float(f, buf, 8192)) > 0) Add(buf, read * Channels);
                if (Snd.sf_error(f) != 0) throw Snd.Error(f);
            }
            finally { Snd.sf_close(f); }
        }

        void ReadWindows()
        {
            NAudio.MediaFoundation.MediaFoundationApi.Startup();
            string raw = null;
            try
            {
                // Windows' ADTS reader needs the first bytes to be the AAC frame.
                // Skip the ID3v2 header for decoding only. Tags stay on the source.
                if (Extension == ".aac")
                using (var src = File.OpenRead(Source))
                {
                    byte[] header = new byte[10];
                    if (src.Read(header, 0, 10) == 10 && header[0] == 'I' && header[1] == 'D' && header[2] == '3')
                    {
                        int size = 0;
                        for (int i = 6; i < 10; i++) size = size * 128 + (header[i] & 127);
                        src.Position = 10 + size + ((header[5] & 16) != 0 ? 10 : 0);
                        raw = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".aac");
                        using (var dest = new FileStream(raw, FileMode.CreateNew)) src.CopyTo(dest);
                    }
                }
                DecodeWindows(raw ?? Source);
            }
            finally { if (raw != null) File.Delete(raw); }
        }

        void DecodeWindows(string path)
        {
            using (var audio = new MediaFoundationReader(path))
            {
                SetFormat(audio.WaveFormat.SampleRate, audio.WaveFormat.Channels);
                ISampleProvider input = audio.ToSampleProvider();
                float[] buf = new float[8192 * Channels];
                int read;
                while ((read = input.Read(buf, 0, buf.Length)) > 0) Add(buf, read);
            }
        }

        void Add(float[] data, int count)
        {
            int size = count * 4;
            if (bytes.Length < size) bytes = new byte[size];
            Buffer.BlockCopy(data, 0, bytes, 0, size);
            cache.Write(bytes, 0, size);
            for (int i = 0; i < count; )
            {
                int n = (int)Math.Min(PeakStep - Frames % PeakStep, (count - i) / Channels);
                if (n == 0) throw new InvalidDataException("音频帧不完整。");
                if (Frames % PeakStep == 0) Peaks.Add(0);
                float peak = Peaks[Peaks.Count - 1];
                int end = i + n * Channels;
                while (i < end) peak = Math.Max(peak, Math.Abs(data[i++]));
                Peaks[Peaks.Count - 1] = float.IsNaN(peak) ? 0 : Math.Min(1, peak);
                Frames += n;
            }
        }

        internal sealed class Segment : ISampleProvider, IDisposable
        {
            public WaveFormat WaveFormat { get; private set; }
            readonly FileStream stream;
            readonly Edit edit;
            long position;
            byte[] buffer = new byte[0];
            internal volatile float Volume = 1;

            internal Segment(AudioFile file, Edit cut, long start)
            {
                if (cut.Start < 0 || start < cut.Start || start >= cut.End || cut.End > file.Frames)
                    throw new ArgumentOutOfRangeException("start");
                edit = cut;
                position = start;
                WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(file.Rate, file.Channels);
                stream = new FileStream(file.cache.Name, FileMode.Open, FileAccess.Read, Sharing, 65536);
                stream.Position = start * file.Channels * 4;
            }

            public int Read(float[] samples, int offset, int count)
            {
                int channels = WaveFormat.Channels;
                int frames = (int)Math.Min(edit.End - position, count / channels);
                int size = frames * channels * 4;
                if (size == 0) return 0;
                if (buffer.Length < size) buffer = new byte[size];
                for (int done = 0; done < size; )
                {
                    int got = stream.Read(buffer, done, size - done);
                    if (got == 0) throw new EndOfStreamException();
                    done += got;
                }
                Buffer.BlockCopy(buffer, 0, samples, offset * 4, size);
                float volume = Volume;
                if (volume != 1 || position < edit.Start + edit.FadeIn || position + frames > edit.End - edit.FadeOut)
                    for (int i = 0; i < frames; ++i)
                    {
                        float gain = volume * (float)edit.Gain(position + i);
                        for (int c = 0; c < channels; ++c) samples[offset++] *= gain;
                    }
                position += frames;
                return frames * channels;
            }

            public void Dispose() { stream.Dispose(); }
        }

        internal static readonly string[] Formats = { ".wav", ".mp3", ".flac", ".m4a", ".aac", ".ogg", ".opus", ".aiff" };

        internal void Export(Edit edit, string path, bool metadata, bool replace)
        {
            path = Path.GetFullPath(path);
            string ext = Path.GetExtension(path).ToLowerInvariant();
            string temp = Path.Combine(Path.GetDirectoryName(path), ".audiocut-" + Guid.NewGuid().ToString("N") + ext);
            if (Channels > 2 && (ext == ".mp3" || ext == ".m4a" || ext == ".aac"))
                throw new InvalidDataException("此格式仅支持单声道和立体声，请改用 WAV 或 FLAC。");
            try
            {
                using (var part = new Segment(this, edit, edit.Start))
                {
                    ISampleProvider input = part;
                    int rate = Rate;
                    if (ext == ".opus") rate = 48000;
                    if (ext == ".mp3" && Array.IndexOf(new[] {8000,11025,12000,16000,22050,24000,32000,44100,48000}, Rate) < 0)
                        rate = 48000;
                    if (ext == ".m4a" || ext == ".aac") rate = Rate == 44100 ? Rate : 48000;
                    if (rate != Rate) input = new WdlResamplingSampleProvider(part, rate);
                    if (ext == ".m4a" || ext == ".aac")
                    {
                        NAudio.MediaFoundation.MediaFoundationApi.Startup();
                        MediaFoundationEncoder.EncodeToAac(new SampleToWaveProvider16(input), temp, Channels == 1 ? 96000 : 192000);
                    }
                    else WriteNative(temp, ext, input);
                }
                if (metadata) CopyTags(temp);
                if (replace && File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        void WriteNative(string path, string ext, ISampleProvider input)
        {
            int bits = Subtype == 3 || Subtype == 4 || Subtype == 6 || Subtype == 7 ? Subtype : 2;
            int format;
            switch (ext)
            {
                case ".wav": format = 0x010000 | bits; break;
                case ".aiff": format = 0x020000 | bits; break;
                case ".flac": format = 0x170000 | Math.Min(bits, 3); break;
                case ".ogg": format = 0x200060; break;
                case ".opus": format = 0x200064; break;
                case ".mp3": format = 0x230082; break;
                default: throw new InvalidDataException("不支持此输出格式。");
            }
            var info = new Snd.Info { Rate = input.WaveFormat.SampleRate, Channels = Channels, Format = format };
            IntPtr f = Snd.sf_wchar_open(path, 0x20, ref info);
            if (f == IntPtr.Zero) throw Snd.Error(f);
            int result;
            try
            {
                double quality = .85;
                if (ext == ".ogg" || ext == ".mp3" || ext == ".opus")
                    Snd.sf_command(f, 0x1300, ref quality, 8); // SFC_SET_VBR_ENCODING_QUALITY
                float[] data = new float[8192 * Channels];
                int n;
                while ((n = input.Read(data, 0, data.Length)) > 0)
                {
                    if (ext == ".flac" || ((ext == ".wav" || ext == ".aiff") && bits <= 4))
                        for (int i=0; i<n; i++) data[i] = Math.Min(1f, Math.Max(-1f, data[i]));
                    if (Snd.sf_writef_float(f, data, n / Channels) != n / Channels) throw Snd.Error(f);
                }
            }
            finally { result = Snd.sf_close(f); }
            if (result != 0) throw new IOException("编码文件写入失败，请检查磁盘空间。");
        }

        void CopyTags(string path)
        {
            using (var from = TagLib.File.Create(Source))
            {
                if (from.Tag.IsEmpty) return;
                using (var to = TagLib.File.Create(path))
                {
                    TagLib.Tag src = from.Tag, dest = to.Tag;
                    dest.Title = src.Title;
                    dest.Performers = src.Performers;
                    dest.AlbumArtists = src.AlbumArtists;
                    dest.Album = src.Album;
                    dest.Composers = src.Composers;
                    dest.Genres = src.Genres;
                    dest.Track = src.Track;
                    dest.TrackCount = src.TrackCount;
                    dest.Disc = src.Disc;
                    dest.DiscCount = src.DiscCount;
                    dest.Year = src.Year;
                    dest.Comment = src.Comment;
                    dest.Copyright = src.Copyright;
                    string ext = Path.GetExtension(path);
                    if (ext == ".mp3" || ext == ".flac" || ext == ".m4a" || ext == ".aiff")
                        to.Tag.Pictures = from.Tag.Pictures;
                    to.Save();
                }
            }
        }

        public void Dispose() { cache.Dispose(); }
    }
}
