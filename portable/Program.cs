using System;
using System.ComponentModel;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

[assembly: AssemblyTitle("AudioCut")]
[assembly: AssemblyProduct("AudioCut")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace AudioCut
{
    internal static class Program
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);

        [DllImport("kernel32.dll")]
        static extern bool FreeLibrary(IntPtr handle);

        [DllImport("kernel32.dll")]
        static extern bool SetDefaultDllDirectories(uint flags);

        internal static byte[] Unpack(string name)
        {
            using (var raw = typeof(Program).Assembly.GetManifestResourceStream(name))
            using (var gzip = new GZipStream(raw, CompressionMode.Decompress))
            using (var bytes = new MemoryStream())
            {
                gzip.CopyTo(bytes);
                return bytes.ToArray();
            }
        }

        static Assembly Resolve(object sender, ResolveEventArgs args)
        {
            string name = new AssemblyName(args.Name).Name;
            if (name == "NAudio" || name == "TagLibSharp")
                return Assembly.Load(Unpack(name + ".dll"));
            return null;
        }

        // Load only the private native runtime and Windows system components.
        internal static void Run(Action action)
        {
            SetDefaultDllDirectories(0x800); // LOAD_LIBRARY_SEARCH_SYSTEM32
            AppDomain.CurrentDomain.AssemblyResolve += Resolve;
            string dir = Path.Combine(Path.GetTempPath(), "AudioCut-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string crt = Path.Combine(dir, "vcruntime140.dll");
            string codec = Path.Combine(dir, "libsndfile_x64.dll");
            IntPtr handle = IntPtr.Zero;
            try
            {
                File.WriteAllBytes(crt, Unpack("vcruntime140.dll"));
                File.WriteAllBytes(codec, Unpack("libsndfile_x64.dll"));
                handle = LoadLibraryEx(codec, IntPtr.Zero, 0x100 | 0x800);
                if (handle == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
                Snd.Bind(handle);
                action();
            }
            finally
            {
                if (handle != IntPtr.Zero) FreeLibrary(handle);
                try { File.Delete(codec); File.Delete(crt); Directory.Delete(dir); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                AppDomain.CurrentDomain.AssemblyResolve -= Resolve;
            }
        }

        [STAThread]
        static void Main(string[] args)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try
            {
                Run(delegate { Application.Run(new Player(args.Length > 0 ? args[0] : null)); });
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.GetBaseException().Message, "AudioCut · 启动失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
