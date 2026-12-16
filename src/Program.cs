using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace MS2133Studio
{
    internal static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        private static int Main(string[] args)
        {
            // Enable crisp Per-Monitor V2 DPI scaling
            try { SetProcessDpiAwarenessContext(new IntPtr(-4)); }
            catch
            {
                try { SetProcessDPIAware(); } catch { }
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Theme.InitDpi();

            bool launchLatencyBench = false;
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (string.Equals(args[i], "--latency-bench", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(args[i], "/latency", StringComparison.OrdinalIgnoreCase))
                    {
                        launchLatencyBench = true;
                        break;
                    }
                }
            }
            if (launchLatencyBench)
            {
                Application.Run(new LatencyBenchForm(-1, -1));
            }
            else
            {
                Application.Run(new MainForm());
            }
            return 0;
        }
    }
}
