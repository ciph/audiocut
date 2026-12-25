using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AudioCut
{
    partial class Player
    {
        static void Require(bool value, string what)
        {
            if (!value) throw new Exception(what);
        }

        void Snapshot(string filename)
        {
            CheckCorners();
            surface.Pixels.Save(Path.Combine(Application.StartupPath,filename),System.Drawing.Imaging.ImageFormat.Png);
        }

        void CheckCorners()
        {
            RenderFrame();
            Require(Region == null && surface != null && surface.Pixels.Size == ClientSize,
                "layered surface expected " + ClientSize + ", got " + (surface == null ? "null" : surface.Pixels.Size.ToString()));
            var pixels = surface.Pixels;
            Require(pixels.GetPixel(Width/2, Height/2).A == 255, "opaque center");
            Require(pixels.GetPixel(Width/2,ui.Px(5)).ToArgb() == ui.Background.ToArgb(), "theme background");
            foreach (int x in new[] { 0, Width-1 })
            foreach (int y in new[] { 0, Height-1 })
            {
                Require(pixels.GetPixel(x,y).A == 0, "outside rounded corner");
                int partial = 0;
                for (int i=0; i<ui.Px(CornerRadius); i++)
                for (int j=0; j<ui.Px(CornerRadius); j++)
                {
                    int alpha = pixels.GetPixel(x == 0 ? i : x-i, y == 0 ? j : y-j).A;
                    if (alpha > 0 && alpha < 255) partial++;
                }
                Require(partial >= ui.Px(12), "corner must have intermediate alpha values");
                int dx = x == 0 ? ui.Px(8) : -ui.Px(8);
                int dy = y == 0 ? ui.Px(8) : -ui.Px(8);
                Require(pixels.GetPixel(x+dx,y+dy).A == 255, "inside resize corner");
                Point p = PointToScreen(new Point(x+dx, y+dy));
                Message hit = Message.Create(Handle,0x84,IntPtr.Zero,(IntPtr)((p.X & 0xffff) | (p.Y << 16)));
                WndProc(ref hit);
                Require(hit.Result.ToInt32() == (y == 0 ? 13 : 16) + (x == 0 ? 0 : 1), "diagonal resize");
            }
        }

        void MoveGrip(float x, float y, float delta)
        {
            OnMouseDown(new MouseEventArgs(MouseButtons.Left,1,ui.Px(x),ui.Px(y),0));
            OnMouseMove(new MouseEventArgs(MouseButtons.Left,1,ui.Px(x+delta),ui.Px(y),0));
            OnMouseUp(new MouseEventArgs(MouseButtons.Left,1,ui.Px(x+delta),ui.Px(y),0));
        }

        internal static void CheckWindow(string name)
        {
            using (var player = new Player(Path.GetFullPath(name)))
            {
                Exception error = null;
                player.StartPosition = FormStartPosition.Manual;
                player.Location = new Point(-16000,-16000);
                player.ShowInTaskbar = false;
                player.Shown += async delegate {
                    try { await player.Exercise(); }
                    catch (Exception ex) { error = new Exception("window exercise",ex); }
                    finally { player.saved = player.edit; player.Close(); }
                };
                Application.Run(player);
                if (error != null) throw error;
            }
            string[] clips = Directory.GetFiles("素材库","*.wav");
            Require(clips.Length == 2,"accepted clips persist after closing");
            foreach (string clip in clips)
                using (AudioFile opened = AudioFile.Open(clip))
                    Require(opened.Frames > 0,"late DAW reference");
        }

        async Task WaitForClip()
        {
            for (int n=0; n<200 && busy; ++n) await Task.Delay(20);
            Require(!busy && drag == Drag.None && !Capture,"drag completion");
        }

        async Task ExerciseClip()
        {
            clipFolder = Path.GetFullPath("素材库");
            long middle = (edit.Start+edit.End)/2;
            float x = X(middle), y = (TopY+BottomY)/2;
            MoveGrip(x,y,0);
            Require(position == Frame(ui.Px(x)/ui.Scale) && !busy,"click still seeks");
            var before = edit;
            long cursor = position;
            string sent = null;
            bool copyOnly = false;
            sendClip = delegate(object data, DragDropEffects effects) {
                var ole = (IDataObject)data;
                string[] paths = (string[])ole.GetData(DataFormats.FileDrop);
                sent = paths[0];
                copyOnly = paths.Length == 1 && effects == DragDropEffects.Copy && File.Exists(sent);
                var self = new DragEventArgs(ole,1,0,0,effects,DragDropEffects.None);
                OnDragEnter(self);
                copyOnly = copyOnly && self.Effect == DragDropEffects.None;
                return ShellDrop.Copy(data,effects);
            };
            var press = new MouseEventArgs(MouseButtons.Left,1,ui.Px(x),ui.Px(y),0);
            var move = new MouseEventArgs(MouseButtons.Left,1,ui.Px(x+50),ui.Px(y),0);
            OnMouseDown(press);
            OnMouseMove(move);
            await WaitForClip();
            Require(copyOnly && sent != null && File.Exists(sent),"shell accepted file: " + message);
            string dest = Path.Combine("接收文件夹",Path.GetFileName(sent));
            for (int i=0; i<100 && !File.Exists(dest); i++) await Task.Delay(20);
            Require(File.Exists(dest) && File.Exists(sent) && saved.Equals(before),"folder received copy");
            using (var check = AudioFile.Open(dest))
                Require(check.Frames == edit.End - edit.Start && check.Rate == file.Rate && check.Channels == file.Channels,
                        "dragged range and format");
            string other = null;
            sendClip = delegate(object data, DragDropEffects effects) {
                other = ((string[])((IDataObject)data).GetData(DataFormats.FileDrop))[0];
                return effects;
            };
            OnMouseDown(press);
            OnMouseMove(move);
            await WaitForClip();
            Require(other != sent && other.EndsWith("_02.wav") && File.Exists(sent) && File.Exists(other),"repeat preserves first file");
            sendClip = delegate { return DragDropEffects.None; };
            edit.InShape = 5;
            OnMouseDown(press);
            OnMouseMove(move);
            await WaitForClip();
            Require(saved.Equals(before) && !edit.Equals(saved) && position == cursor,"cancel preserves unsaved edits and position");
            OnMouseDown(press);
            OnMouseMove(move);
            OnMouseUp(move);
            await WaitForClip();
            Require(Directory.GetFiles(clipFolder).Length == 2,"no cancelled files");
            edit = before;
            Console.WriteLine("PASS shell copy, repeat, cancel, early release, seek, self-drop rejection");
        }

        async Task Exercise()
        {
            for (int n=0; n<100 && busy; n++) await Task.Delay(50);
            Require(file != null && output != null,"autoplay");
            await Task.Delay(300);
            Require(CurrentPosition() > edit.Start, "playback did not advance");
            play.PerformClick();
            Require(output == null, "pause");
            Require(Text == Path.GetFileName(file.Source) + "  ·  AudioCut", "title");
            Require(surface != null, "initial frame presented without WM_PAINT");
            CheckCorners();
            Size previous = ClientSize;
            ClientSize = MinimumSize;
            CheckCorners();
            ClientSize = previous;
            Maximize();
            RenderFrame();
            Require(WindowState == FormWindowState.Maximized && surface.Pixels.GetPixel(0,0).A == 255, "square maximized window");
            Maximize();
            CheckCorners();
            Console.WriteLine("PASS AudioCut title, rounded corners, resize hit testing, maximize and restore");
            mode.PerformClick();
            Require(editing, "mode");
            MoveGrip(LeftX+6,BottomY-5,WidthX/8);
            MoveGrip(RightX-6,BottomY-5,-WidthX/8);
            MoveGrip(X(edit.Start)+6,TopY+5,WidthX/6);
            MoveGrip(X(edit.End)-6,TopY+5,-WidthX/6);
            Require(edit.Start > 0 && edit.End < file.Frames && edit.FadeIn > 0 && edit.FadeOut > 0, "grips");
            Seek(edit.Start);
            play.PerformClick();
            await Task.Delay(240);
            Require(CurrentPosition() > edit.Start,"preview");
            theme.PerformClick();
            await Task.Delay(75);
            Require(surface.Pixels.GetPixel(Width/2,ui.Px(5)).ToArgb() == ui.Background.ToArgb(), "live dark frame");
            Snapshot("editor-dark.png");
            play.PerformClick();
            await Task.Delay(75);
            theme.PerformClick();
            await Task.Delay(75);
            Require(surface.Pixels.GetPixel(Width/2,ui.Px(5)).ToArgb() == ui.Background.ToArgb(), "paused light frame");
            Snapshot("editor-light.png");
            await ExerciseClip();
            using (var dlg = new SaveAudioDialog(ui,file))
            {
                dlg.StartPosition = FormStartPosition.Manual;
                dlg.Location = new Point(-16000,-16000);
                dlg.Shown += delegate {
                    using (var bmp = new Bitmap(dlg.Width,dlg.Height))
                    {
                        dlg.DrawToBitmap(bmp,new Rectangle(Point.Empty,dlg.Size));
                        bmp.Save(Path.Combine(Application.StartupPath,"save.png"));
                    }
                    dlg.AcceptButton.PerformClick();
                };
                Require(dlg.ShowDialog(this) == DialogResult.OK && dlg.Keep && !dlg.Replace, "save defaults");
                Require(dlg.Target == Path.Combine(Environment.CurrentDirectory,"静音 测试_edit.wav"),"save path");
                file.Export(edit,dlg.Target,dlg.Keep,dlg.Replace);
                using (var check = AudioFile.Open(dlg.Target))
                    Require(check.Frames == edit.End - edit.Start,"export range");
            }
            reset.PerformClick();
            Require(edit.Equals(new Edit(file.Frames)), "reset");
            Console.WriteLine("PASS autoplay, position, pause, edit, handles, preview, themes, save, reset");
            await ExerciseRecording();
        }
    }
}
