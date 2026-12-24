using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace AudioCut
{
    internal sealed partial class Player
    {
        WindowSurface surface;
        bool pendingFrame;

        protected override CreateParams CreateParams
        {
            get
            {
                var parameters = base.CreateParams;
                parameters.ExStyle |= 0x80000; // WS_EX_LAYERED
                return parameters;
            }
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            pendingFrame = false;
            if (surface != null) { surface.Dispose(); surface = null; }
            base.OnHandleDestroyed(e);
        }

        // A per-pixel layered window must present its own first frame. Windows
        // can skip WM_PAINT entirely, e.g. when a window starts offscreen.
        protected override void OnShown(EventArgs e)
        {
            RenderFrame();
            base.OnShown(e);
        }

        protected override void OnInvalidated(InvalidateEventArgs e)
        {
            base.OnInvalidated(e);
            if (pendingFrame || !IsHandleCreated || !Visible || Disposing) return;
            pendingFrame = true;
            BeginInvoke(new Action(delegate {
                pendingFrame = false;
                if (Visible && IsHandleCreated) RenderFrame();
            }));
        }

        void RenderFrame()
        {
            if (reset == null || WindowState == FormWindowState.Minimized || ClientSize.IsEmpty) return;
            if (surface == null || surface.Pixels.Size != ClientSize)
            {
                if (surface != null) surface.Dispose();
                surface = new WindowSurface(ClientSize);
            }
            using (var g = Graphics.FromImage(surface.Pixels))
            {
                if (WindowState == FormWindowState.Maximized) g.Clear(ui.Background);
                else
                {
                    // Paint the outer silhouette just once, preserving fractional coverage.
                    g.Clear(Color.Transparent);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    int radius = ui.Px(CornerRadius);
                    Style.Round(g,ClientRectangle,radius,ui.Border,Color.Transparent);
                    Style.Round(g,Rectangle.Inflate(ClientRectangle,-1,-1),radius-1,ui.Background,Color.Transparent);
                    g.PixelOffsetMode = PixelOffsetMode.Default;
                }
                DrawContent(g);
                g.ResetTransform();
                foreach (ActionButton button in Controls)
                {
                    if (!button.Visible) continue;
                    GraphicsState state = g.Save();
                    g.TranslateTransform(button.Left,button.Top);
                    button.PaintFace(g);
                    g.Restore(state);
                }
            }
            surface.Present(Handle);
        }
    }

    // The bitmap and the Windows memory DC share a single premultiplied BGRA
    // buffer. Playback updates reuse the allocation until the window resizes.
    internal sealed class WindowSurface : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        struct BitmapInfo
        {
            public int Size, Width, Height;
            public ushort Planes, Bits;
            public int Compression, ImageSize, X, Y, Colors, Important;
        }

        [DllImport("gdi32.dll", SetLastError = true)]
        static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll", SetLastError = true)]
        static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfo info, uint usage, out IntPtr pixels, IntPtr file, uint offset);
        [DllImport("gdi32.dll")]
        static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")]
        static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")]
        static extern bool DeleteDC(IntPtr dc);
        [DllImport("user32.dll", SetLastError = true)]
        static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screen, IntPtr destination,
            ref Size size, IntPtr dc, ref Point origin, uint key, ref uint blend, uint flags);

        IntPtr dc, bitmap, previous;
        internal readonly Bitmap Pixels;

        internal WindowSurface(Size size)
        {
            try
            {
                var info = new BitmapInfo { Size = Marshal.SizeOf(typeof(BitmapInfo)), Width = size.Width,
                    Height = -size.Height, Planes = 1, Bits = 32 };
                dc = CreateCompatibleDC(IntPtr.Zero);
                if (dc == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
                IntPtr bits;
                bitmap = CreateDIBSection(dc,ref info,0,out bits,IntPtr.Zero,0);
                if (bitmap == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
                previous = SelectObject(dc,bitmap);
                if (previous == IntPtr.Zero) throw new Win32Exception();
                Pixels = new Bitmap(size.Width,size.Height,size.Width*4,PixelFormat.Format32bppPArgb,bits);
            }
            catch { Dispose(); throw; }
        }

        internal void Present(IntPtr window)
        {
            Size size = Pixels.Size;
            var origin = Point.Empty;
            uint blend = 0x01ff0000; // AC_SRC_OVER, constant alpha 255, AC_SRC_ALPHA
            if (!UpdateLayeredWindow(window,IntPtr.Zero,IntPtr.Zero,ref size,dc,ref origin,0,ref blend,2))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        public void Dispose()
        {
            if (dc == IntPtr.Zero) return;
            if (Pixels != null) Pixels.Dispose();
            if (previous != IntPtr.Zero) SelectObject(dc,previous);
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            DeleteDC(dc);
            dc = IntPtr.Zero;
        }
    }
}
