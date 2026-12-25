using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AudioCut
{
    internal sealed partial class Player
    {
        string recordingFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyMusic, Environment.SpecialFolderOption.DoNotVerify),
            "AudioCut", "Recordings");
        SystemRecording recording;
        readonly float[] livePeaks = new float[1024];
        int nextPeak;

        void EndRecording()
        {
            recording.Stop();
            UpdateState();
        }

        async void ToggleRecording()
        {
            if (recording != null) { EndRecording(); return; }
            if (busy || drag != Drag.None || !CanDiscard()) return;
            if (output != null) { position = CurrentPosition(); Stop(); }
            string oldTitle = Text;
            var session = new SystemRecording(recordingFolder);
            recording = session;
            Array.Clear(livePeaks,0,livePeaks.Length);
            nextPeak = 0;
            busy = true;
            Text = "正在内录  ·  AudioCut";
            UpdateState();
            timer.Start();
            string path = null;
            try
            {
                path = await Task.Run(() => session.Run());
                if (path == null)
                {
                    message = "未检测到声音，未生成文件。请确认网页或播放器使用默认输出设备";
                    Text = oldTitle;
                    return;
                }
                session.Stop();
                UpdateState();
                SetFile(await Task.Run(() => AudioFile.Open(path)), true);
                if (session.Warning != null) message = session.Warning + "  ·  " + path;
            }
            catch (Exception ex)
            {
                Text = oldTitle;
                message = path == null ? "内录失败，请检查默认播放设备与磁盘空间" : "录音已保存，无法打开  " + path;
                MessageBox.Show(this, message + "\n" + ex.GetBaseException().Message,
                    "AudioCut · 系统内录",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            }
            finally
            {
                recording = null;
                busy = false;
                timer.Stop();
                UpdateState();
            }
        }

        void UpdateRecording()
        {
            livePeaks[nextPeak] = recording.TakePeak();
            nextPeak = (nextPeak+1) % livePeaks.Length;
            Invalidate();
        }

        void DrawRecording(Graphics g)
        {
            string device = recording.Device;
            string title = recording.Stopping ? "正在保存录音…" : device == null ? "正在连接播放设备…" : "正在内录";
            Style.Icon(g,"record",42,95,ui.Recording);
            Style.Label(g,title,ui.Text,19,61,95,W-160,StringAlignment.Near,true);
            Style.Label(g,device ?? "Windows 默认输出设备",ui.Muted,13,32,121,W-128);
            Style.Label(g,"系统输出",ui.Muted,12,LeftX,168,120);
            TimeSpan elapsed = recording.Elapsed;
            string duration = String.Format("{0:00}:{1:00}:{2:00}.{3}",(int)elapsed.TotalHours,
                elapsed.Minutes,elapsed.Seconds,elapsed.Milliseconds/100);
            Style.Label(g,duration,ui.Text,15,RightX-155,168,155,StringAlignment.Far,true);
            int count = Math.Min(livePeaks.Length,(int)(WidthX/3));
            float mid = (TopY+BottomY)/2;
            using (var pen = new Pen(ui.Accent,1.7f))
            {
                pen.StartCap = pen.EndCap = LineCap.Round;
                for (int i=0; i<count; i++)
                {
                    float level = livePeaks[(nextPeak+livePeaks.Length-count+i)%livePeaks.Length];
                    float x = LeftX + WidthX*(i+.5f)/count;
                    float height = Math.Max(1,(float)Math.Sqrt(level)*HeightY*.44f);
                    g.DrawLine(pen,x,mid-height,x,mid+height);
                }
            }
            Style.Label(g,"只录制此设备的播放声音，不使用麦克风",ui.Muted,12,LeftX,BottomY+22,WidthX);
            Style.Label(g,"停止后自动保存 WAV 并进入编辑",ui.Muted,13,182,H-133,W-215);
            Style.Label(g,"音乐\\AudioCut\\Recordings",ui.Muted,12,32,H-28,W-215);
            Style.Label(g,"Ctrl+R  停止内录",ui.Muted,12,W-182,H-28,150,StringAlignment.Far);
        }
    }
}
