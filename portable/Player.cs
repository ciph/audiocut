using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace AudioCut
{
    internal sealed partial class Player : Form
    {
        const int CornerRadius = 16;
        readonly Style ui = new Style();
        readonly ToolTip hints = new ToolTip();
        readonly Timer timer = new Timer { Interval = 30 };
        readonly ActionButton theme, open, record, save, minimize, maximize, close, mode, back, play, reset;
        AudioFile file;
        Edit edit, saved;
        WaveOutEvent output;
        AudioFile.Segment monitor;
        long position, started;
        float volume = .78f, lastVolume = .78f;
        bool editing, busy;
        string message = "拖入一个音频文件，或按 Ctrl+O 打开";
        float W { get { return ClientSize.Width / ui.Scale; } }
        float H { get { return ClientSize.Height / ui.Scale; } }

        internal Player(string path)
        {
            Text = "AudioCut";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            using (Graphics g = CreateGraphics()) ui.Scale = g.DpiX / 96;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            AutoScaleMode = AutoScaleMode.None;
            SetStyle(ControlStyles.ResizeRedraw | ControlStyles.Opaque, true);
            AllowDrop = true;
            sendClip = DoDragDrop;
            BackColor = ui.Background;
            MinimumSize = new Size(ui.Px(690), ui.Px(460));
            Rectangle screen = Screen.FromControl(this).WorkingArea;
            ClientSize = new Size(Math.Min(screen.Width, ui.Px(980)), Math.Min(screen.Height, ui.Px(590)));

            theme = Button("moon", "", "切换明暗主题", delegate {
                ui.Dark = !ui.Dark; BackColor = ui.Background;
                theme.Symbol = ui.Dark ? "sun" : "moon"; Invalidate(true);
            });
            open = Button("open", "打开音频", "打开音频  Ctrl+O", delegate { Browse(); });
            record = Button("record", "内录", "录制系统声音，不使用麦克风  Ctrl+R", delegate { ToggleRecording(); });
            save = Button("save", "保存", "保存音频  Ctrl+S", delegate { SaveAudio(); });
            save.Primary = true;
            minimize = Button("min", "", "最小化", delegate { WindowState = FormWindowState.Minimized; });
            maximize = Button("max", "", "最大化 / 还原", delegate { Maximize(); });
            close = Button("close", "", "关闭", delegate { Close(); });
            minimize.Flat = maximize.Flat = close.Flat = true;
            mode = Button("edit", "", "切换编辑模式  Ctrl+E", delegate { editing = !editing; UpdateState(); });
            back = Button("back", "", "回到起点  Home", delegate { Seek(edit.Start); });
            play = Button("play", "", "播放 / 暂停  空格", delegate { Toggle(); });
            play.Primary = play.Circle = true;
            reset = Button("", "重置编辑", "重置编辑", delegate {
                Stop(); edit = new Edit(file.Frames); position = 0; message = "已重置编辑"; UpdateState();
            });
            reset.Flat = true;
            timer.Tick += delegate {
                if (recording != null) { UpdateRecording(); return; }
                if (output == null) return;
                position = CurrentPosition();
                if (output.PlaybackState == PlaybackState.Stopped) { position = edit.End; Stop(); }
                Invalidate();
            };
            DragEnter += delegate(object sender, DragEventArgs e) {
                if (!busy && e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
            };
            DragDrop += delegate(object sender, DragEventArgs e) {
                if (busy) { e.Effect = DragDropEffects.None; return; }
                var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (paths != null && paths.Length > 0) LoadAudio(paths[0]);
            };
            Shown += delegate { if (!String.IsNullOrWhiteSpace(path)) LoadAudio(path); };
            FormClosing += delegate(object sender, FormClosingEventArgs e) {
                if (recording != null) { e.Cancel = true; EndRecording(); return; }
                if (busy || !CanDiscard()) { e.Cancel = true; return; }
                Stop();
                timer.Dispose(); hints.Dispose();
                if (file != null) file.Dispose();
            };
            LayoutButtons();
            UpdateState();
        }

        ActionButton Button(string icon, string text, string tip, EventHandler action)
        {
            var b = new ActionButton(ui, icon, text, action) { AccessibleName = tip };
            // The layered surface includes button faces. Keep native buttons for input.
            b.Invalidated += delegate { if (Visible) Invalidate(); };
            hints.SetToolTip(b, tip);
            Controls.Add(b);
            return b;
        }

        void Place(Control b, float x, float y, float width, float height)
        {
            b.SetBounds(ui.Px(x),ui.Px(y),ui.Px(width),ui.Px(height));
        }

        void LayoutButtons()
        {
            if (reset == null || WindowState == FormWindowState.Minimized) return;
            Place(theme,W-498,24,40,40);
            Place(open,W-448,25,104,38);
            Place(record,W-334,25,78,38);
            Place(save,W-246,25,78,38);
            Place(minimize,W-152,24,40,40);
            Place(maximize,W-110,24,40,40);
            Place(close,W-68,24,40,40);
            Place(mode,W-72,85,40,40);
            Place(back,32,H-152,52,38);
            Place(play,102,H-158,50,50);
            Place(reset,W-120,H-86,80,28);
            maximize.Symbol = WindowState == FormWindowState.Maximized ? "restore" : "max";
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (ui == null || ui.Scale <= 0 || WindowState == FormWindowState.Minimized) return;
            LayoutButtons();
        }

        void Maximize()
        {
            MaximizedBounds = new Rectangle(Point.Empty, Screen.FromControl(this).WorkingArea.Size);
            WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0xA3 && m.WParam == (IntPtr)2) { Maximize(); return; }
            base.WndProc(ref m);
            if (m.Msg != 0x84 || ui == null || ui.Scale <= 0 || drag != Drag.None) return;
            Point p = PointToClient(new Point(unchecked((int)m.LParam.ToInt64())));
            int edge = ui.Px(6);
            int hit = 1;
            if (WindowState == FormWindowState.Normal)
            {
                // Leave enough room to resize diagonally inside the rounded corners.
                int corner = ui.Px(12);
                if ((p.X < corner || p.X >= Width-corner) && (p.Y < corner || p.Y >= Height-corner))
                    edge = corner;
                bool left = p.X < edge, right = p.X >= Width-edge;
                if (p.Y < edge) hit = left ? 13 : right ? 14 : 12;
                else if (p.Y >= Height-edge) hit = left ? 16 : right ? 17 : 15;
                else if (left || right) hit = left ? 10 : 11;
            }
            if (hit == 1 && p.Y < ui.Px(74) && GetChildAtPoint(p) == null) hit = 2;
            m.Result = (IntPtr)hit;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            if (key == Keys.Escape && (drag == Drag.Clip || drag == Drag.Preparing))
            {
                drag = Drag.None;
                Capture = false;
                return true;
            }
            if (key == (Keys.Control | Keys.O)) { Browse(); return true; }
            if (key == (Keys.Control | Keys.R))
            {
                if ((msg.LParam.ToInt64() & (1L << 30)) == 0) ToggleRecording();
                return true;
            }
            if (key == Keys.F1)
            {
                using (var dlg = new Form { Text = "AudioCut · 第三方组件和许可", StartPosition = FormStartPosition.CenterParent,
                    ClientSize = new Size(ui.Px(680),ui.Px(430)), MinimizeBox = false })
                {
                    dlg.Controls.Add(new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true,
                        ScrollBars = ScrollBars.Vertical, ForeColor = ui.Text, BackColor = ui.Surface,
                        Text = System.Text.Encoding.UTF8.GetString(Program.Unpack("Notices.txt")).Replace("\r","").Replace("\n","\r\n") });
                    dlg.ShowDialog(this);
                }
                return true;
            }
            if (!busy && file != null && drag == Drag.None)
            {
                switch (key)
                {
                    case Keys.Control | Keys.S: SaveAudio(); return true;
                    case Keys.Control | Keys.E: mode.PerformClick(); return true;
                    case Keys.Space: Toggle(); return true;
                    case Keys.Home: Seek(edit.Start); return true;
                    case Keys.Left: Seek(position - file.Rate * 5L); return true;
                    case Keys.Right: Seek(position + file.Rate * 5L); return true;
                }
            }
            return base.ProcessCmdKey(ref msg, key);
        }

        void UpdateState()
        {
            open.Enabled = !busy;
            record.Enabled = !busy || (recording != null && !recording.Stopping);
            record.Text = recording == null ? "内录" : "停止";
            record.Symbol = recording == null ? "record" : "stop";
            record.AccessibleName = recording == null ? "录制系统声音，不使用麦克风  Ctrl+R" : "停止并保存内录  Ctrl+R";
            hints.SetToolTip(record, record.AccessibleName);
            play.Enabled = mode.Enabled = back.Enabled = save.Enabled = file != null && !busy;
            mode.Primary = editing;
            play.Symbol = output == null ? "play" : "pause";
            reset.Visible = editing && recording == null;
            reset.Enabled = !busy;
            Invalidate(true);
        }

        bool CanDiscard()
        {
            return file == null || saved.Equals(edit) ||
                MessageBox.Show(this,"有尚未保存的编辑，确定放弃吗？","AudioCut",MessageBoxButtons.YesNo,
                                MessageBoxIcon.Question,MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        void Browse()
        {
            if (busy) return;
            using (var dlg = new OpenFileDialog { Title = "打开音频",
                Filter = "音频文件|*.wav;*.wave;*.mp3;*.flac;*.m4a;*.aac;*.ogg;*.opus;*.aif;*.aiff|所有文件|*.*" })
            {
                if (file != null) dlg.InitialDirectory = Path.GetDirectoryName(file.Source);
                if (dlg.ShowDialog(this) == DialogResult.OK) LoadAudio(dlg.FileName);
            }
        }

        void Error(string title, Exception e)
        {
            message = title;
            string detail = e.GetBaseException().Message;
            if (e is DllNotFoundException || e is EntryPointNotFoundException || e is COMException)
                detail += "\n\nM4A / AAC 需要 Windows 媒体功能。Windows N 版请检查媒体功能包。";
            MessageBox.Show(this, detail, "AudioCut · " + title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        void SetFile(AudioFile next, bool recorded)
        {
            if (file != null) file.Dispose();
            file = next;
            Text = Path.GetFileName(file.Source) + "  ·  AudioCut";
            edit = saved = new Edit(file.Frames);
            editing = recorded;
            position = 0;
            message = recorded ? "原始录音已保存到  " + file.Source : "点击波形跳转，点击剪刀开始编辑";
        }

        async void LoadAudio(string path)
        {
            if (busy || !CanDiscard()) return;
            Stop();
            busy = true;
            message = "正在读取音频…";
            UpdateState();
            try
            {
                SetFile(await Task.Run(() => AudioFile.Open(path)),false);
            }
            catch (Exception ex) { Error("打开失败",ex); return; }
            finally { busy = false; UpdateState(); }
            Toggle();
        }

        async void SaveAudio()
        {
            if (file == null || busy) return;
            using (var dlg = new SaveAudioDialog(ui,file))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                string path = dlg.Target;
                bool tags = dlg.Keep, replace = dlg.Replace;
                busy = true;
                message = "正在导出…";
                UpdateState();
                try
                {
                    await Task.Run(() => file.Export(edit,path,tags,replace));
                    saved = edit;
                    message = "已保存到  " + path;
                }
                catch (Exception ex) { Error("保存失败", ex); }
                finally { busy = false; UpdateState(); }
            }
        }

        long CurrentPosition()
        {
            if (output == null) return position;
            try { return Math.Min(edit.End, started + output.GetPosition() / output.OutputWaveFormat.BlockAlign); }
            catch (NAudio.MmException) { return position; }
        }

        void Stop()
        {
            if (output == null) return;
            timer.Stop();
            WaveOutEvent old = output;
            output = null;
            old.Stop();
            old.Dispose();
            monitor.Dispose();
            monitor = null;
            UpdateState();
        }

        void Toggle()
        {
            if (file == null || busy) return;
            if (output != null) { position = CurrentPosition(); Stop(); return; }
            if (position >= edit.End || position < edit.Start) position = edit.Start;
            started = position;
            try
            {
                monitor = new AudioFile.Segment(file,edit,started) { Volume = volume };
                var device = new WaveOutEvent { DesiredLatency = 180, NumberOfBuffers = 3 };
                output = device;
                device.PlaybackStopped += delegate(object s, StoppedEventArgs e) {
                    if (device != output) return;
                    position = edit.End;
                    Stop();
                    if (e.Exception != null) Error("音频输出中断",e.Exception);
                };
                device.Init(new SampleToWaveProvider16(monitor));
                device.Play();
                timer.Start();
                UpdateState();
            }
            catch (Exception ex)
            {
                Stop();
                if (monitor != null) { monitor.Dispose(); monitor = null; }
                Error("无法播放，请检查输出设备",ex);
            }
        }

        void Seek(long frame)
        {
            bool resume = output != null;
            Stop();
            position = Math.Min(edit.End,Math.Max(edit.Start,frame));
            if (resume && position < edit.End) Toggle();
            Invalidate();
        }
    }
}
