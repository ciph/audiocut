using System;
using System.IO;
using System.Windows.Forms;

namespace AudioCut
{
    class Check
    {
        [STAThread]
        static int Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            try { Program.Run(Test); return 0; }
            catch (Exception e) { Console.WriteLine(e); return 1; }
        }

        static void Assert(bool ok, string purpose)
        {
            if (!ok) throw new Exception(purpose);
        }

        static void Test()
        {
            const string name = "静音 测试.wav";
            using (var tag = TagLib.File.Create(name))
            {
                tag.Tag.Title = "轻剪测试";
                tag.Tag.Performers = new[] {"AudioCut"};
                tag.Save();
            }
            int errors = 0;
            using (AudioFile source = AudioFile.Open(name))
            {
                Assert(source.Frames == source.Rate * 2, "wave duration");
                var edit = new Edit(source.Frames) { Start = source.Rate/2, End = source.Rate*3/2,
                    FadeIn = source.Rate / 4, FadeOut = source.Rate / 4 };
                for (int i = 0; i < Edit.Names.Length; i++)
                {
                    double last = -1;
                    for (int j = 0; j <= 1000; j++)
                    {
                        double v = Edit.Rise(j / 1000.0, i);
                        Assert(v >= last && v >= 0 && v <= 1, "shape");
                        last = v;
                    }
                }
                Assert(edit.Gain(edit.Start) == 0 && edit.Gain(edit.End - 1) == 0 &&
                       edit.Gain(source.Rate) == 1, "gain endpoints");
                foreach (string ext in AudioFile.Formats)
                {
                    foreach (bool keep in new[] {false, true})
                    try
                    {
                        string path = "output-" + keep + ext;
                        source.Export(edit, path, keep, true);
                        using (AudioFile result = AudioFile.Open(path))
                        {
                            Console.WriteLine("{0} {1} {2} frames @ {3} Hz", ext, keep, result.Frames, result.Rate);
                            Assert(result.Channels == source.Channels && Math.Abs(result.Frames/(double)result.Rate - 1) < .10, "duration");
                            string next = "再次编辑 " + keep + ext;
                            result.Export(new Edit(result.Frames), next, true, false);
                            using (var readback = AudioFile.Open(next))
                                Assert(readback.Frames > 0,"re-edit");
                            using (var tag = TagLib.File.Create(next))
                                Assert((tag.Tag.Title == "轻剪测试") == keep, "re-edit tags");
                        }
                        using (var tag = TagLib.File.Create(path))
                            Assert((tag.Tag.Title == "轻剪测试") == keep, "text tags");
                    }
                    catch (Exception e)
                    {
                        Console.WriteLine(ext + " " + keep + " " + e);
                        errors++;
                    }
                }
                const string locked = "已有文件.wav";
                File.WriteAllText(locked,"unchanged");
                try { source.Export(edit,locked,false,false); throw new Exception("missing overwrite guard"); }
                catch (IOException) { Assert(File.ReadAllText(locked) == "unchanged","overwrite guard"); }
                source.Export(edit,locked,false,true);
                using (AudioFile result = AudioFile.Open(locked))
                    Assert(result.Frames == edit.End - edit.Start,"confirmed overwrite");
                Assert(Directory.GetFiles(".", ".audiocut-*").Length == 0,"temporary outputs");
            }
            Assert(errors == 0, "format failures: " + errors);
            Player.CheckWindow(name);
        }
    }
}
