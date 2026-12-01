using System;
using System.IO;
using System.Text;

namespace GeminiVoiceType
{
    public static class AppLogger
    {
        private static readonly object _sync = new object();

        public static string LogPath
        {
            get { return Path.Combine(AppSettings.SettingsDirectory, "app.log"); }
        }

        public static void Log(string message)
        {
            try
            {
                lock (_sync)
                {
                    if (!Directory.Exists(AppSettings.SettingsDirectory))
                    {
                        Directory.CreateDirectory(AppSettings.SettingsDirectory);
                    }

                    // Keep log file compact (~100 KB max)
                    if (File.Exists(LogPath))
                    {
                        FileInfo fi = new FileInfo(LogPath);
                        if (fi.Length > 120 * 1024)
                        {
                            File.Delete(LogPath);
                        }
                    }

                    string line = string.Format(
                        "[{0:yyyy-MM-dd HH:mm:ss.fff}] {1}{2}",
                        DateTime.Now,
                        message,
                        Environment.NewLine);
                    File.AppendAllText(LogPath, line, Encoding.UTF8);
                }
            }
            catch
            {
                // Never crash on logging
            }
        }
    }
}
