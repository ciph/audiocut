using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AudioCut
{
    internal sealed partial class Player
    {
        // A DAW may reference the dropped file instead of copying it into its project.
        string clipFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyMusic, Environment.SpecialFolderOption.DoNotVerify),
            "AudioCut", "Clips");
        Func<object, DragDropEffects, DragDropEffects> sendClip;

        bool OutsideDragBox(Point p)
        {
            Size size = SystemInformation.DragSize;
            return !new Rectangle(clipPress.X - size.Width/2, clipPress.Y - size.Height/2,
                                  size.Width, size.Height).Contains(p);
        }

        static string Stamp(long frame, int rate)
        {
            long ms = frame * 1000 / rate;
            return String.Format(CultureInfo.InvariantCulture, "{0:00}m{1:00}s{2:000}", ms/60000, ms/1000%60, ms%1000);
        }

        static string RenderClip(AudioFile audio, Edit selection, string folder)
        {
            if (!Path.IsPathRooted(folder)) throw new IOException("找不到系统音乐目录。");
            Directory.CreateDirectory(folder);
            string stem = Path.GetFileNameWithoutExtension(audio.Source);
            int limit = Math.Min(90, 220 - folder.Length);
            if (limit < 1) throw new PathTooLongException("音乐目录的路径过长。");
            if (stem.Length > limit)
                stem = stem.Substring(0, Char.IsHighSurrogate(stem[limit-1]) ? limit-1 : limit);
            string prefix = stem + "_" + Stamp(selection.Start,audio.Rate) + "-" + Stamp(selection.End,audio.Rate);
            for (int n=1; ; ++n)
            {
                string path = Path.Combine(folder, prefix + (n == 1 ? "" : "_" + n.ToString("00")) + ".wav");
                if (File.Exists(path) || Directory.Exists(path)) continue;
                try
                {
                    audio.Export(selection, path, false, false);
                    return path;
                }
                // Export commits via File.Move. Two concurrent drags can race for the same name.
                catch (IOException) { if (!File.Exists(path)) throw; }
            }
        }

        async void BeginClipDrag()
        {
            drag = Drag.Preparing;
            busy = true;
            message = "正在生成 WAV，按住鼠标拖到文件夹或 DAW…";
            UpdateState();
            Edit selection = edit;
            AudioFile audio = file;
            string path = null;
            bool accepted = false;
            try
            {
                path = await Task.Run(() => RenderClip(audio,selection,clipFolder));
                if (drag != Drag.Preparing || !Capture)
                {
                    message = "已取消拖出，请按住鼠标直到文件准备好";
                    return;
                }
                drag = Drag.None;
                Capture = false;
                var data = new DataObject(DataFormats.FileDrop, new[] { path });
                message = "松开放置 WAV · Esc 取消";
                Invalidate();
                accepted = sendClip(data, DragDropEffects.Copy) != DragDropEffects.None;
                if (accepted)
                {
                    saved = selection;
                    message = "已拖出  " + Path.GetFileName(path) + "  ·  音乐\\AudioCut\\Clips";
                }
                else message = "已取消拖出";
            }
            catch (Exception ex) { Error("无法拖出选区",ex); }
            finally
            {
                drag = Drag.None;
                Capture = false;
                if (!accepted && path != null)
                {
                    try { File.Delete(path); }
                    catch (IOException) { message = "取消后未能移除文件  " + path; }
                    catch (UnauthorizedAccessException) { message = "取消后未能移除文件  " + path; }
                }
                busy = false;
                UpdateState();
            }
        }
    }
}
