using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace AudioCut
{
    internal sealed partial class Player
    {
        const float LeftX = 60, TopY = 191, Grip = 12;
        float RightX { get { return W - 60; } }
        float BottomY { get { return H - 222; } }
        float WidthX { get { return RightX - LeftX; } }
        float HeightY { get { return BottomY - TopY; } }
        AudioFile peakSource;
        float[] barsCache;

        float[] Peaks(int count)
        {
            if (file == peakSource && barsCache.Length == count) return barsCache;
            peakSource = file;
            barsCache = new float[count];
            for (int i = 0; i < count; ++i)
            {
                int first = (int)((long)i * file.Peaks.Count / count);
                int end = (int)((long)(i+1) * file.Peaks.Count / count);
                float peak = file.Peaks[first];
                for (int j=first+1; j<end; j++) peak = Math.Max(peak,file.Peaks[j]);
                barsCache[i] = peak;
            }
            return barsCache;
        }
        float X(long frame) { return LeftX + (float)((double)frame / file.Frames * WidthX); }
        long Frame(float x) { return (long)Math.Round(Math.Max(0,Math.Min(1,(x-LeftX)/(double)WidthX))*file.Frames); }
        string Time(long frames, bool precise)
        {
            long ms = frames * 1000 / file.Rate;
            return String.Format("{0:00}:{1:00}", ms/60000, ms/1000%60) + (precise ? "." + (ms%1000).ToString("000") : "");
        }

        void DrawContent(Graphics g)
        {
            g.ScaleTransform(ui.Scale,ui.Scale);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            Style.Label(g,"AudioCut",ui.Text,22,32,44,160,StringAlignment.Near,true);
            Style.Round(g,new RectangleF(32,147,W-64,H-323),16,ui.Surface,ui.Border);
            if (recording != null) { DrawRecording(g); return; }
            if (file != null)
            {
                Style.Label(g,Path.GetFileName(file.Source),ui.Text,19,32,95,W-128,StringAlignment.Near,true);
                string channels = file.Channels == 1 ? "单声道" : file.Channels == 2 ? "立体声" : file.Channels + " 声道";
                string depth = file.Subtype == 2 ? "  ·  16 bit" : file.Subtype == 3 ? "  ·  24 bit" :
                    file.Subtype == 4 || file.Subtype == 6 ? "  ·  32 bit" : "";
                Style.Label(g,file.Extension.Substring(1).ToUpperInvariant()+"  ·  "+
                    (file.Rate/1000.0).ToString("0.###")+" kHz  ·  "+channels+depth,ui.Muted,13,32,121,W-128);
                Wave(g);
            }
            else
            {
                float mid = (H-29)/2;
                Style.Round(g,new RectangleF(W/2-25,mid-58,50,50),15,ui.Area,Color.Transparent);
                Style.Icon(g,"note",W/2,mid-33,ui.Accent);
                Style.Label(g,busy ? "正在读取音频…" : "打开音频，开始聆听",ui.Text,17,32,mid+20,W-64,StringAlignment.Center);
                Style.Label(g,"WAV · MP3 · FLAC · M4A · AAC · OGG · OPUS · AIFF",ui.Muted,12,32,mid+52,W-64,StringAlignment.Center);
            }
            float y = H-133;
            string clock = file == null ? "00:00  /  00:00" : Time(position-edit.Start,false)+"  /  "+Time(edit.End-edit.Start,false);
            Style.Label(g,clock,ui.Muted,14,182,y,180);
            Style.Label(g,file == null ? "打开文件后自动播放" : editing ? "试听编辑效果" : "",
                ui.Muted,13,360,y,W-560,StringAlignment.Far);
            Style.Icon(g,volume == 0 ? "mute" : "volume",W-154,y,ui.Text);
            float vx = W-126 + volume*94;
            using (var p = new Pen(ui.Border,4)) g.DrawLine(p,W-126,y,W-32,y);
            using (var p = new Pen(ui.Accent,4)) g.DrawLine(p,W-126,y,vx,y);
            Style.Round(g,new RectangleF(vx-6,y-5,12,10),1,ui.Surface,ui.Accent);
            if (editing)
            {
                Style.Round(g,new RectangleF(32,H-90,W-64,36),14,ui.Surface,ui.Border);
                Style.Label(g,"淡入  "+(edit.FadeIn/(double)file.Rate).ToString("F3")+" s",ui.Text,13,51,H-72,150);
                Style.Label(g,"淡出  "+(edit.FadeOut/(double)file.Rate).ToString("F3")+" s",ui.Text,13,209,H-72,170);
            }
            Style.Label(g,message,ui.Muted,12,32,H-28,W-215);
            Style.Label(g,"空格 播放 / 暂停",ui.Muted,12,W-182,H-28,150,StringAlignment.Far);
        }

        void Wave(Graphics g)
        {
            float a = X(edit.Start), b = X(edit.End);
            Style.Label(g,editing ? "底部裁剪 · 顶部淡化 · 右键选曲线 · 拖出选区导出 WAV" : "点击波形定位",ui.Muted,12,LeftX,168,WidthX-160);
            Style.Label(g,"已选 "+Time(edit.End-edit.Start,true),ui.Muted,12,RightX-160,168,160,StringAlignment.Far);
            using (var fill = new SolidBrush(ui.Area)) g.FillRectangle(fill,a,TopY,b-a,HeightY);
            float center = (TopY+BottomY)/2;
            int bars = (int)(WidthX/3);
            float[] peaks = Peaks(bars);
            using (var normal = new Pen(ui.Accent,1.6f))
            using (var muted = new Pen(ui.Low,1.4f))
            {
                normal.StartCap = normal.EndCap = LineCap.Round;
                for (int i=0; i<bars; i++)
                {
                    float x = LeftX + WidthX*(i+.5f)/bars;
                    float h = Math.Max(1, peaks[i]*HeightY*.43f);
                    g.DrawLine(x >= a && x <= b ? normal : muted,x,center-h,x,center+h);
                }
            }
            if (editing)
            {
                using (var p = new Pen(ui.Accent,1.6f))
                using (var brush = new SolidBrush(ui.Surface))
                {
                    g.DrawLine(p,a,TopY,a,BottomY);
                    g.DrawLine(p,b,TopY,b,BottomY);
                    DrawFade(g,true);
                    DrawFade(g,false);
                    foreach (float x in new[] {a,b-Grip})
                    {
                        g.FillRectangle(brush,x,BottomY-Grip,Grip,Grip);
                        g.DrawRectangle(p,x,BottomY-Grip,Grip,Grip);
                    }
                }
            }
            float head = X(Math.Max(edit.Start,Math.Min(edit.End,position)));
            using (var line = new Pen(ui.Text,1.45f))
            {
                g.DrawLine(line,head,TopY,head,BottomY);
                g.DrawLine(line,head-3,TopY,head+3,TopY);
                g.DrawLine(line,head-3,BottomY,head+3,BottomY);
            }
            int ticks = Math.Max(3, Math.Min(12,(int)(WidthX/110)));
            using (var tick = new Pen(ui.Muted))
            for (int i=0; i<=ticks; i++)
            {
                float x = LeftX + WidthX*i/ticks;
                g.DrawLine(tick,x,BottomY+7,x,BottomY+11);
                float tx = i == 0 ? x : i == ticks ? x-96 : x-48;
                Style.Label(g,Time(file.Frames*i/ticks,true),ui.Muted,11,tx,BottomY+24,96,
                    i == 0 ? StringAlignment.Near : i == ticks ? StringAlignment.Far : StringAlignment.Center);
            }
        }

        float FadeTip(bool left) { return X(left ? edit.Start+edit.FadeIn : edit.End-edit.FadeOut); }

        PointF[] Curve(bool left)
        {
            float start = left ? X(edit.Start) : FadeTip(false);
            float end = left ? FadeTip(true) : X(edit.End);
            int count = Math.Max(80,(int)(end-start));
            var points = new PointF[count+1];
            for (int i=0; i<=count; ++i)
            {
                double f = i/(double)count;
                double y = left ? 1-Edit.Rise(f,edit.InShape) : Edit.Rise(f,edit.OutShape);
                points[i] = new PointF(start+(end-start)*(float)f, TopY+HeightY*(float)y);
            }
            return points;
        }

        void DrawFade(Graphics g, bool left)
        {
            float x = FadeTip(left);
            using (var p = new Pen(ui.Fade,1.65f))
            using (var fill = new SolidBrush(ui.Surface))
            {
                p.LineJoin = LineJoin.Round;
                if ((left ? edit.FadeIn : edit.FadeOut) > 0) g.DrawLines(p,Curve(left));
                var points = new[] {new PointF(x,TopY), new PointF(x+(left ? Grip : -Grip),TopY),
                                    new PointF(x,TopY+Grip)};
                g.FillPolygon(fill,points);
                g.DrawPolygon(p,points);
            }
        }

        enum Drag { None, Start, End, In, Out, Volume, Clip, Preparing }
        Drag drag;
        Point clipPress;
        float offsetX;

        Drag Hit(float x, float y)
        {
            if (Math.Abs(y-H+133) <= 13 && x >= W-135 && x <= W-24) return Drag.Volume;
            if (busy || !editing || file == null) return Drag.None;
            if (y >= TopY-8 && y <= TopY+19)
            {
                float left = Math.Abs(x-FadeTip(true)-6), right = Math.Abs(x-FadeTip(false)+6);
                if (Math.Min(left,right) <= 14) return left <= right ? Drag.In : Drag.Out;
            }
            if (y >= BottomY-20 && y <= BottomY+8)
            {
                float left = Math.Abs(x-X(edit.Start)-6), right = Math.Abs(x-X(edit.End)+6);
                if (Math.Min(left,right) <= 14) return left <= right ? Drag.Start : Drag.End;
            }
            if (y >= TopY && y <= BottomY && x >= X(edit.Start) && x <= X(edit.End))
                return Drag.Clip;
            return Drag.None;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            float x = e.X/ui.Scale, y = e.Y/ui.Scale;
            if (busy) return;
            if (e.Button == MouseButtons.Right && editing)
            {
                bool left = true;
                double best = 12*12;
                foreach (bool side in new[] { true,false })
                {
                    if ((side ? edit.FadeIn : edit.FadeOut) == 0) continue;
                    foreach (PointF p in Curve(side))
                    {
                        double d = (x-p.X)*(x-p.X)+(y-p.Y)*(y-p.Y);
                        if (d < best) { best = d; left = side; }
                    }
                }
                if (best < 12*12) CurveMenu(left,e.Location);
                return;
            }
            if (e.Button != MouseButtons.Left) return;
            if (Math.Abs(y-H+133) <= 15 && Math.Abs(x-W+154) < 14)
            {
                if (volume > 0) { lastVolume = volume; SetVolume(0); } else SetVolume(lastVolume);
                return;
            }
            drag = Hit(x,y);
            if (drag != Drag.None)
            {
                Capture = true;
                if (drag == Drag.Clip) { clipPress = e.Location; return; }
                if (drag == Drag.Volume) { SetVolume((x-W+126)/94); return; }
                if (output != null) { position = CurrentPosition(); Stop(); }
                offsetX = x - (drag == Drag.Start ? X(edit.Start) : drag == Drag.End ? X(edit.End) : FadeTip(drag == Drag.In));
                return;
            }
            if (x > 32 && x < W-32 && y > 147 && y < H-176)
            {
                if (file == null) Browse();
                else Seek(Frame(x));
            }
        }

        void SetVolume(float value)
        {
            volume = Math.Max(0,Math.Min(1,value));
            if (monitor != null) monitor.Volume = volume;
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            float x = e.X/ui.Scale, y = e.Y/ui.Scale;
            if (busy) return;
            if (drag == Drag.Clip)
            {
                if ((e.Button & MouseButtons.Left) == 0) { drag = Drag.None; Capture = false; return; }
                if (OutsideDragBox(e.Location)) BeginClipDrag();
                return;
            }
            Drag hit = drag == Drag.None ? Hit(x,y) : drag;
            Cursor = hit == Drag.Clip ? Cursors.Hand : hit != Drag.None && hit != Drag.Volume ? Cursors.SizeWE :
                hit == Drag.Volume || (x>32 && x<W-32 && y>147 && y<H-176) ? Cursors.Hand : Cursors.Default;
            if (drag == Drag.None) return;
            if (drag == Drag.Volume) { SetVolume((x-W+126)/94); return; }
            long at = Frame(x-offsetX);
            switch (drag)
            {
                case Drag.Start: edit.Start = Math.Min(at,edit.End-1); break;
                case Drag.End: edit.End = Math.Max(at,edit.Start+1); break;
                case Drag.In: edit.FadeIn = Math.Max(0,at-edit.Start); break;
                case Drag.Out: edit.FadeOut = Math.Max(0,edit.End-at); break;
            }
            edit.FadeIn = Math.Min(edit.FadeIn,edit.End-edit.Start);
            edit.FadeOut = Math.Min(edit.FadeOut,edit.End-edit.Start);
            position = Math.Max(edit.Start,Math.Min(position,edit.End));
            message = "按空格试听裁剪与淡入淡出";
            Invalidate();
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture) drag = Drag.None;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            bool click = drag == Drag.Clip && !busy && !OutsideDragBox(e.Location);
            drag = Drag.None;
            Capture = false;
            if (click) Seek(Frame(clipPress.X / ui.Scale));
        }

        void CurveMenu(bool left, Point point)
        {
            var menu = new ContextMenuStrip { BackColor = ui.Surface, ForeColor = ui.Text,
                ShowCheckMargin = false, ShowImageMargin = true, Renderer = new MenuColors(ui) };
            for (int i=0; i<Edit.Names.Length; ++i)
            {
                int index = i;
                var image = new Bitmap(20,20);
                using (Graphics g = Graphics.FromImage(image))
                using (Pen pen = new Pen(ui.Fade,1.5f))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    var points = new PointF[41];
                    for (int j=0; j<=40; j++)
                    {
                        double y = Edit.Rise(j/40.0,i);
                        points[j] = new PointF(2+j*.4f,(float)(left ? 18-16*y : 2+16*y));
                    }
                    g.DrawLines(pen,points);
                }
                var item = new ToolStripMenuItem(Edit.Names[i]+((left ? edit.InShape : edit.OutShape) == i ? "   ✓" : ""),image);
                item.Padding = new Padding(4,5,8,5);
                item.Click += delegate {
                    bool playing = output != null;
                    if (playing) { position = CurrentPosition(); Stop(); }
                    if (left) edit.InShape = index; else edit.OutShape = index;
                    message = (left ? "淡入  " : "淡出  ") + Edit.Names[index];
                    if (playing) Toggle();
                    Invalidate();
                };
                item.Disposed += delegate { image.Dispose(); };
                menu.Items.Add(item);
            }
            menu.Closed += delegate { BeginInvoke(new Action(menu.Dispose)); };
            menu.Show(this,point);
        }

        sealed class MenuColors : ToolStripProfessionalRenderer
        {
            readonly Style ui;
            internal MenuColors(Style style) { ui = style; }
            protected override void OnRenderImageMargin(ToolStripRenderEventArgs e) { }
            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                using (Brush b = new SolidBrush(e.Item.Selected ? ui.Hover : ui.Surface))
                    e.Graphics.FillRectangle(b,new Rectangle(Point.Empty,e.Item.Size));
            }
        }
    }
}
