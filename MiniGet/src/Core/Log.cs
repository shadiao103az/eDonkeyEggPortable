using System;
using System.IO;
using System.Text;

namespace MiniGet.Core
{
    internal static class Log
    {
        private static readonly object Sync = new object();

        public static void Info(string message)
        {
            Write("INFO", message, null);
        }

        public static void Error(string message, Exception ex)
        {
            Write("ERROR", message, ex);
        }

        private static void Write(string level, string message, Exception ex)
        {
            try
            {
                AppPaths.Ensure();
                string file = Path.Combine(AppPaths.Logs, "edonkeyeggportable-" + DateTime.Now.ToString("yyyyMMdd") + ".log");
                StringBuilder sb = new StringBuilder();
                sb.Append(DateTime.Now.ToString("HH:mm:ss.fff")).Append(" [").Append(level).Append("] ").Append(message ?? "");
                if (ex != null)
                {
                    sb.AppendLine();
                    sb.Append(ex.ToString());
                }
                lock (Sync)
                {
                    File.AppendAllText(file, sb.ToString() + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch
            {
            }
        }
    }
}
