using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace AudioCut
{
    internal sealed class Style
    {
        internal bool Dark;
        internal float Scale;
        internal int Px(float x) { return (int)Math.Round(Scale * x); }

        Color Tone(int light, int dark)
        {
            return Color.FromArgb(unchecked((int)0xff000000) | (Dark ? dark : light));
        }

        internal Color Background { get { return Tone(0xf6f7f9, 0x151922); } }
        internal Color Surface { get { return Tone(0xffffff, 0x1e2430); } }
        internal Color Text { get { return Tone(0x26334d, 0xe6ebf4); } }
        internal Color Muted { get { return Tone(0x637390, 0xa5b3c8); } }
        internal Color Border { get { return Tone(0xdce3f0, 0x37445a); } }
        internal Color Accent { get { return Tone(0x4266ea, 0x8ca5ff); } }
        internal Color Recording { get { return Tone(0xd3384a, 0xff808d); } }
        internal Color OnAccent { get { return Tone(0xffffff, 0x151922); } }
        internal Color Area { get { return Tone(0xecf1ff, 0x29334e); } }
        internal Color Fade { get { return Tone(0x008b98, 0x3ad4de); } }
        internal Color Low { get { return Tone(0xc2cde5, 0x576783); } }
        internal Color Hover { get { return Tone(0xe7ecf7, 0x2d3749); } }

        internal static GraphicsPath RoundedPath(RectangleF r, float radius)
        {
            var path = new GraphicsPath();
            float d = radius*2;
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right-d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right-d, r.Bottom-d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom-d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        internal static void Round(Graphics g, RectangleF r, float radius, Color fill, Color stroke)
        {
            using (GraphicsPath path = RoundedPath(r,radius))
            using (Brush b = new SolidBrush(fill))
            using (Pen p = new Pen(stroke))
            {
                g.FillPath(b, path);
                if (stroke.A > 0) g.DrawPath(p, path);
            }
        }

        internal static void Label(Graphics g, string value, Color color, float size,
            float x, float y, float width, StringAlignment align = StringAlignment.Near, bool bold = false)
        {
            using (var font = new Font("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel))
            using (var brush = new SolidBrush(color))
            using (var fmt = new StringFormat(StringFormat.GenericTypographic))
            {
                fmt.Alignment = align;
                fmt.LineAlignment = StringAlignment.Center;
                fmt.FormatFlags |= StringFormatFlags.NoWrap;
                fmt.Trimming = StringTrimming.EllipsisCharacter;
                g.DrawString(value, font, brush, new RectangleF(x, y - size, width, 2*size), fmt);
            }
        }

        internal static void Icon(Graphics g, string name, float x, float y, Color color)
        {
            GraphicsState state = g.Save();
            g.TranslateTransform(x, y);
            using (var p = new Pen(color, 1.4f))
            using (var b = new SolidBrush(color))
            {
                p.LineJoin = LineJoin.Round;
                p.StartCap = p.EndCap = LineCap.Round;
                switch (name)
                {
                    case "open":
                        g.DrawLines(p, new Point[] { new Point(-6,5), new Point(-7,-5), new Point(-2,-5),
                            new Point(0,-3), new Point(6,-3), new Point(6,-1) });
                        g.DrawPolygon(p, new Point[] {new Point(-6,5),new Point(-5,-1),new Point(8,-1),new Point(6,5)});
                        break;
                    case "save":
                        g.DrawLine(p,0,-6,0,2);
                        g.DrawLines(p,new[] {new Point(-3,-1),new Point(0,2),new Point(3,-1)});
                        g.DrawLines(p,new[] {new Point(-6,2),new Point(-6,6),new Point(6,6),new Point(6,2)});
                        break;
                    case "sun":
                        g.DrawEllipse(p,-3,-3,6,6);
                        for (int i=0; i<8; i++) { g.DrawLine(p,0,-6,0,-8); g.RotateTransform(45); }
                        break;
                    case "moon":
                        g.DrawArc(p,-7,-7,14,14,12,248);
                        g.DrawArc(p,-2,-11,13,13,65,137);
                        break;
                    case "min": g.DrawLine(p,-5,0,5,0); break;
                    case "max": g.DrawRectangle(p,-5,-5,10,10); break;
                    case "restore":
                        g.DrawRectangle(p,-6,-3,9,9);
                        g.DrawLines(p,new[] {new Point(-3,-5),new Point(-3,-6),new Point(6,-6),new Point(6,3),new Point(5,3)});
                        break;
                    case "close": g.DrawLine(p,-4,-4,4,4); g.DrawLine(p,-4,4,4,-4); break;
                    case "edit":
                        g.DrawEllipse(p,-8,-8,5,5);
                        g.DrawEllipse(p,-8,3,5,5);
                        g.DrawLine(p,-3,-3,7,7); g.DrawLine(p,-3,3,7,-7);
                        break;
                    case "back":
                        g.DrawLine(p,-6,0,6,0); g.DrawLine(p,-6,0,-1,-5); g.DrawLine(p,-6,0,-1,5);
                        break;
                    case "record":
                        g.DrawEllipse(p,-7,-7,14,14);
                        g.FillEllipse(b,-3.8f,-3.8f,7.6f,7.6f);
                        break;
                    case "stop":
                        Round(g,new RectangleF(-6,-6,12,12),2.5f,color,Color.Transparent);
                        break;
                    case "play":
                        g.FillPolygon(b,new[] {new Point(-4,-7),new Point(7,0),new Point(-4,7)});
                        break;
                    case "pause":
                        g.FillRectangle(b,-5,-6,3.5f,12); g.FillRectangle(b,1.5f,-6,3.5f,12);
                        break;
                    case "note":
                        p.Width = 1.8f;
                        g.DrawEllipse(p,-10,4,7,5); g.DrawEllipse(p,3,1,7,5);
                        g.DrawLines(p, new[] {new Point(-3,6),new Point(-3,-7),new Point(10,-10),new Point(10,3)});
                        g.DrawLine(p,-3,-3,10,-6);
                        break;
                    case "volume":
                    case "mute":
                        g.DrawPolygon(p, new[] {new Point(-7,-2),new Point(-4,-2),new Point(-1,-5),
                            new Point(-1,5),new Point(-4,2),new Point(-7,2)});
                        if (name == "volume") { g.DrawArc(p,-5,-4,8,8,-48,96); g.DrawArc(p,-5,-6,12,12,-48,96); }
                        else { g.DrawLine(p,2,-2,6,2); g.DrawLine(p,2,2,6,-2); }
                        break;
                }
            }
            g.Restore(state);
        }
    }

    internal sealed class ActionButton : Button
    {
        internal string Symbol;
        internal bool Primary, Flat, Circle;
        readonly Style style;
        bool hover;

        internal ActionButton(Style style, string symbol, string text, EventHandler click)
        {
            this.style = style;
            Symbol = symbol;
            Text = text;
            Click += click;
            Cursor = Cursors.Hand;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (!(Parent is Player)) PaintFace(e.Graphics);
        }

        internal void PaintFace(Graphics g)
        {
            Color background = Flat && Text.Length > 0 ? style.Surface : Parent.BackColor;
            using (var brush = new SolidBrush(background)) g.FillRectangle(brush,ClientRectangle);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.ScaleTransform(style.Scale, style.Scale);
            float w = Width / style.Scale, h = Height / style.Scale;
            Color fg = !Enabled ? style.Muted : Primary ? style.OnAccent : style.Text;
            Color bg = Primary ? (Enabled ? style.Accent : style.Low) :
                hover && Enabled ? style.Hover : Flat ? background : style.Surface;
            if (Primary && hover && Enabled) bg = style.Dark ? ControlPaint.Light(bg, .15f) : ControlPaint.Dark(bg, .07f);
            Style.Round(g, new RectangleF(.6f,.6f,w-1.2f,h-1.2f), Circle ? (h-1.2f)/2 : Math.Min(9, h/2-1),
                bg, Primary || Flat ? Color.Transparent : style.Border);
            bool label = Text.Length > 0;
            Color symbolColor = Enabled && (Symbol == "record" || Symbol == "stop") ? style.Recording : fg;
            if (Symbol != "") Style.Icon(g, Symbol, label ? w/2 - Text.Length*6.5f-3 : w/2, h/2, symbolColor);
            if (label) Style.Label(g, Text, Flat ? style.Accent : fg, 13, Symbol != "" ? 10 : 0, h/2, w, StringAlignment.Center);
            if (Focused && ShowFocusCues && Enabled)
                Style.Round(g, new RectangleF(3,3,w-6,h-6), Circle ? (h-6)/2 : 7, Color.Transparent, fg);
        }
    }
}
