using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace GeminiVoiceType
{
    internal static class Program
    {
        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [STAThread]
        private static void Main()
        {
            bool createdNew;
            using (Mutex mutex = new Mutex(true, "Local\\GeminiVoiceType_SingleInstance_v1", out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show(
                        "Программа GeminiVoiceType уже запущена в системном трее (возле часов).\nНажмите Ctrl + Alt + S для диктовки.",
                        "GeminiVoiceType",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                    return;
                }

                try { SetProcessDPIAware(); } catch { }

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayAppContext());
            }
        }
    }
}
