using System;
using System.Globalization;

namespace MiniGet.Core
{
    internal static class Format
    {
        public static string Bytes(long bytes)
        {
            if (bytes <= 0) return "0 B";
            double value = bytes;
            string[] units = { "B", "KB", "MB", "GB", "TB" };
            int index = 0;
            while (value >= 1024 && index < units.Length - 1)
            {
                value /= 1024;
                index++;
            }
            if (index == 0) return ((long)value).ToString(CultureInfo.InvariantCulture) + " B";
            return value.ToString(value >= 100 ? "0" : value >= 10 ? "0.0" : "0.00", CultureInfo.InvariantCulture) + " " + units[index];
        }

        public static string Speed(double bytesPerSecond)
        {
            if (bytesPerSecond < 0.5) return "0 B/s";
            return Bytes((long)Math.Round(bytesPerSecond)) + "/s";
        }

        public static string Percent(double percent)
        {
            if (percent <= 0) return "0%";
            if (percent >= 100) return "100%";
            return percent.ToString(percent >= 10 ? "0" : "0.0", CultureInfo.InvariantCulture) + "%";
        }

        public static string Ratio(double ratio)
        {
            if (double.IsNaN(ratio) || double.IsInfinity(ratio) || ratio < 0) ratio = 0;
            return "分享率 " + ratio.ToString("0.00", CultureInfo.InvariantCulture);
        }

        public static string Shorten(string text, int max)
        {
            if (string.IsNullOrEmpty(text)) return "";
            if (max <= 1) return text;
            return text.Length <= max ? text : text.Substring(0, max - 1) + "…";
        }

        public static string ShortPath(string path, int max)
        {
            if (string.IsNullOrEmpty(path)) return "";
            if (path.Length <= max) return path;
            int keep = Math.Max(8, max - 12);
            return "…" + path.Substring(path.Length - keep);
        }
    }
}
