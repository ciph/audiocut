using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace AudioCut
{
    // The endpoint and all its COM interfaces stay on the capture thread.
    internal sealed class SystemRecording
    {
        readonly string folder;
        readonly Stopwatch clock = new Stopwatch();
        volatile bool stopping;
        float peak;
        internal volatile string Device;
        internal string PathName, Warning;
        internal bool Stopping { get { return stopping; } }
        internal TimeSpan Elapsed { get { return clock.Elapsed; } }
        internal float TakePeak() { return Interlocked.Exchange(ref peak, 0); }
        internal void Stop() { stopping = true; }

        internal SystemRecording(string directory) { folder = directory; }

        FileStream CreateTake()
        {
            if (!Path.IsPathRooted(folder)) throw new IOException("找不到系统音乐目录。");
            Directory.CreateDirectory(folder);
            string stem = "AudioCut_" + DateTime.Now.ToString("yyyyMMdd_HHmmss");
            for (int i=1; ; i++)
            {
                string path = Path.Combine(folder, stem + (i == 1 ? "" : "_" + i.ToString("00")) + ".wav");
                try
                {
                    var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 65536);
                    PathName = path;
                    return stream;
                }
                catch (IOException) { if (!File.Exists(path) && !Directory.Exists(path)) throw; }
            }
        }

        internal string Run()
        {
            bool signal = false;
            try
            {
                using (var devices = new MMDeviceEnumerator())
                using (var endpoint = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
                using (var client = endpoint.AudioClient)
                {
                    var mix = client.MixFormat;
                    var format = WaveFormat.CreateIeeeFloatWaveFormat(mix.SampleRate, mix.Channels);
                    client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.Loopback,
                                      2500000, 0, mix, Guid.Empty);
                    var extended = mix as WaveFormatExtensible;
                    var standard = extended == null ? mix : extended.ToStandardWaveFormat();
                    if (standard.Encoding != WaveFormatEncoding.IeeeFloat || standard.BitsPerSample != 32)
                        throw new InvalidOperationException("此设备的共享混音格式不支持内录，请切换 Windows 默认播放设备。");
                    if (stopping) return null;
                    using (var stream = CreateTake())
                    using (var writer = new WaveFileWriter(stream, format))
                    {
                        var capture = client.AudioCaptureClient;
                        var target = new Timeline(writer);
                        string name = endpoint.FriendlyName;
                        client.Start();
                        clock.Start();
                        Device = name;
                        try
                        {
                            while (!stopping)
                            {
                                Drain(capture, target);
                                if (target.AtLimit(clock.Elapsed)) { Warning = "已达到单个 WAV 的容量上限"; break; }
                                Thread.Sleep(8);
                            }
                            clock.Stop();
                            client.Stop();
                            Drain(capture, target);
                            target.PadTo(clock.Elapsed);
                        }
                        catch (Exception ex)
                        {
                            if (!target.HasSignal) throw;
                            Warning = "录音中断，已保留可用片段 · " + ex.GetBaseException().Message;
                        }
                        finally { clock.Stop(); signal = target.HasSignal; }
                    }
                }
                return signal ? PathName : null;
            }
            finally
            {
                if (!signal && PathName != null) File.Delete(PathName);
            }
        }

        void Drain(AudioCaptureClient input, Timeline target)
        {
            while (input.GetNextPacketSize() > 0)
            {
                int frames;
                AudioClientBufferFlags flags;
                long position, timestamp;
                IntPtr data = input.GetBuffer(out frames, out flags, out position, out timestamp);
                if (frames == 0) break;
                try { target.Copy(data, frames, (flags & AudioClientBufferFlags.Silent) != 0); }
                finally { input.ReleaseBuffer(frames); }
                double seconds = clock.Elapsed.TotalSeconds;
                // WASAPI timestamps are in 100 ns units, relative to the performance counter.
                double age = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency - timestamp / 1e7;
                if ((flags & AudioClientBufferFlags.TimestampError) != 0 || age < 0 || age > 1)
                    age = frames / (double)target.Rate;
                float level = target.Append(frames, seconds - age);
                if (level > peak) Interlocked.Exchange(ref peak, level);
            }
        }

        // Loopback stops delivering packets when nobody is playing. Keep these
        // intervals on the recording timeline without adding gaps for scheduling jitter.
        internal sealed class Timeline
        {
            readonly WaveFileWriter writer;
            readonly int channels;
            readonly byte[] silence;
            float[] samples = new float[0];
            byte[] bytes = new byte[0];
            internal readonly int Rate;
            internal bool HasSignal { get; private set; }
            internal Timeline(WaveFileWriter output)
            {
                writer = output;
                Rate = output.WaveFormat.SampleRate;
                channels = output.WaveFormat.Channels;
                silence = new byte[4096 * channels * 4];
            }

            internal bool AtLimit(TimeSpan elapsed)
            {
                return Math.Max(elapsed.TotalSeconds * Rate * channels * 4, writer.Length) >= 0xF0000000L;
            }

            internal void Copy(IntPtr data, int frames, bool silent)
            {
                int count = frames * channels;
                if (samples.Length < count) { samples = new float[count]; bytes = new byte[count * 4]; }
                if (silent) Array.Clear(samples, 0, count);
                else Marshal.Copy(data, samples, 0, count);
            }

            internal void PadTo(TimeSpan time)
            {
                if (!HasSignal) return;
                Pad((long)(time.TotalSeconds * Rate));
            }

            void Pad(long frame)
            {
                long remaining = frame * channels * 4 - writer.Length;
                while (remaining > 0)
                {
                    int size = (int)Math.Min(silence.Length, remaining);
                    writer.Write(silence, 0, size);
                    remaining -= size;
                }
            }

            internal float Append(int frames, double start)
            {
                long frame = (long)Math.Round(start * Rate);
                if (frame - writer.Length / (4 * channels) > Rate / 50) Pad(frame);
                int count = frames * channels;
                float level = 0;
                for (int i=0; i<count; i++) level = Math.Max(level, Math.Abs(samples[i]));
                Buffer.BlockCopy(samples, 0, bytes, 0, count*4);
                writer.Write(bytes, 0, count*4);
                if (level > 0) HasSignal = true;
                return Math.Min(1, level);
            }
        }
    }
}
