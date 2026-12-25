using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using NAudio.Wave;

namespace AudioCut
{
    partial class Player
    {
        static void TestTimeline()
        {
            const int rate = 48000;
            using (var writer = new WaveFileWriter("timeline.wav", WaveFormat.CreateIeeeFloatWaveFormat(rate,2)))
            {
                var timeline = new SystemRecording.Timeline(writer);
                float[] samples = new float[960];
                samples[0] = .25f; samples[1] = -.5f;
                var ptr = GCHandle.Alloc(samples, GCHandleType.Pinned);
                try
                {
                    timeline.Copy(IntPtr.Zero, 480, true);
                    Require(timeline.Append(480,0) == 0 && !timeline.HasSignal, "silent packet");
                    timeline.Copy(ptr.AddrOfPinnedObject(),480,false);
                    Require(timeline.Append(480,.011) == .5f, "peak on either channel");
                    timeline.Append(480,.5);
                    timeline.PadTo(TimeSpan.FromSeconds(1));
                }
                finally { ptr.Free(); }
            }
            using (var take = AudioFile.Open("timeline.wav"))
            using (var read = new AudioFile.Segment(take,new Edit(take.Frames),0))
            {
                float[] data = new float[rate*2];
                Require(take.Frames == rate && read.Read(data,0,data.Length) == data.Length,"take length");
                Require(data[960] == .25f && data[961] == -.5f && data[12000] == 0 &&
                        data[48000] == .25f && data[48001] == -.5f && data[90000] == 0, "gap timing and channel order");
            }
            Console.WriteLine("PASS recording silence, frame timing, stereo and levels");
        }

        async Task ExerciseRecording()
        {
            TestTimeline();
            Require(record.Enabled && record.Right < save.Left && open.Right < record.Left, "record button");
            if (Environment.GetEnvironmentVariable("AUDIOCUT_TEST_LOOPBACK") != "1") return;
            saved = edit;
            recordingFolder = Path.GetFullPath("recordings");
            var before = file;
            record.PerformClick();
            Require(busy && recording != null && record.Enabled && !save.Enabled && !play.Enabled &&
                    !open.Enabled && !mode.Enabled, "recording locks");
            record.PerformClick();
            for (int i=0; busy && i<250; i++) await Task.Delay(20);
            Require(!busy && file == before && record.Enabled && recording == null, "immediate stop");
            play.PerformClick();
            Message key = new Message();
            ProcessCmdKey(ref key,Keys.Control | Keys.R);
            Require(output == null && busy, "capture pauses AudioCut");
            for (int i=0; recording != null && recording.Device == null && i<200; i++) await Task.Delay(20);
            Require(recording != null && recording.Device != null,"loopback ready");
            Console.WriteLine("LOOPBACK READY");
            await Task.Delay(1100);
            Snapshot("recording.png");
            theme.PerformClick();
            Snapshot("recording-dark.png");
            await Task.Delay(750);
            record.PerformClick();
            for (int i=0; busy && i<500; i++) await Task.Delay(20);
            Require(!busy && file != before && recording == null && editing && output == null &&
                    save.Enabled && File.Exists(file.Source) && Path.GetDirectoryName(file.Source) == recordingFolder,
                    "take ready for editing: " + message);
            Require(file.Frames > file.Rate*1.7 && file.Frames < file.Rate*3, "capture duration");
            file.Export(new Edit(file.Rate) {FadeIn=200,FadeOut=100},"capture-edit.wav",true,false);
            using (var clip=AudioFile.Open("capture-edit.wav"))
                Require(clip.Frames == file.Rate && clip.Channels == file.Channels,"take crop and export");
            Console.WriteLine("PASS WASAPI capture, theme, stop, edit and export: {0} frames at {1} Hz",file.Frames,file.Rate);
        }
    }
}
