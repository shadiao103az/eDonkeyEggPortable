using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MiniGet.Core.Ed2k
{
    public sealed class TaskInfo
    {
        public string Hash = "";
        public string Name = "";
        public string Link = "";
        public string RawState = "";
        public string StatusText = "";
        public long CompletedBytes;
        public long TotalBytes;
        public double Percent;
        public int Sources;
        public bool Complete;
        public bool Paused;
        public bool Error;

        public string DisplayState
        {
            get
            {
                if (Complete) return "已完成";
                if (RawState == "paused") return "已暂停";
                if (RawState == "stopped") return "已停止";
                if (Error) return "出错";
                if (RawState == "downloading") return "下载中";
                if (RawState == "stalled") return "连接中";
                if (RawState == "waiting") return "等待中";
                if (RawState == "hashing" || RawState == "waitinghash") return "校验中";
                if (RawState == "connecting") return "连接中";
                if (RawState == "completing") return "收尾中";
                return string.IsNullOrEmpty(RawState) ? "等待中" : RawState;
            }
        }
    }

    internal sealed class FileHashes
    {
        public string Sha1 = "";
        public string Md5 = "";
        public string Md4 = "";
        public long Size;
        public bool Ed2kMatch;
    }

    internal static class TransferParser
    {
        private static readonly Regex RowRegex = new Regex(
            @"downmenu\(event,'admin','(?<info>(?:\\.|[^'])*)','(?<link>ed2k://[^']*)','(?<state>[^']*)','(?<dl>[^']*)','(?<name>(?:\\.|[^'])*)','(?<ses>\d+)','(?<hash>[0-9A-Fa-f]{32})'",
            RegexOptions.Singleline | RegexOptions.CultureInvariant);

        private static readonly Dictionary<string, string> StateMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "downloading", "下载中" },
            { "waiting", "等待中" },
            { "stalled", "连接中" },
            { "connecting", "连接中" },
            { "paused", "已暂停" },
            { "stopped", "已停止" },
            { "completed", "已完成" },
            { "hashing", "校验中" },
            { "waitinghash", "校验中" },
            { "completing", "收尾中" },
            { "error", "出错" }
        };

        public static List<TaskInfo> Parse(string html)
        {
            List<TaskInfo> result = new List<TaskInfo>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match match in RowRegex.Matches(html ?? ""))
            {
                string hash = match.Groups["hash"].Value.ToUpperInvariant();
                if (!seen.Add(hash)) continue;

                string info = UnescapeJs(match.Groups["info"].Value);
                string name = UnescapeJs(match.Groups["name"].Value);
                string state = match.Groups["state"].Value;

                TaskInfo task = new TaskInfo();
                task.Hash = hash;
                task.Link = match.Groups["link"].Value;
                task.RawState = state;
                task.Name = string.IsNullOrEmpty(name) ? ("ed2k-" + hash.Substring(0, 8)) : name;
                task.Complete = state.Equals("completed", StringComparison.OrdinalIgnoreCase);
                task.Paused = state.Equals("paused", StringComparison.OrdinalIgnoreCase) || state.Equals("stopped", StringComparison.OrdinalIgnoreCase);
                task.Error = state.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0;

                Match status = Regex.Match(info, @"Status:\s*([^\r\n]+)");
                if (status.Success)
                {
                    task.StatusText = status.Groups[1].Value.Trim();
                }

                Match completed = Regex.Match(info, @"Completed:\s*([^/\r\n]+)/([^(\r\n]+)\s*\(([\d.]+)%\)");
                if (completed.Success)
                {
                    task.CompletedBytes = ParseSize(completed.Groups[1].Value);
                    task.TotalBytes = ParseSize(completed.Groups[2].Value);
                    double percent;
                    if (double.TryParse(completed.Groups[3].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out percent))
                    {
                        task.Percent = Math.Max(0, Math.Min(100, percent));
                    }
                }
                else if (task.Complete)
                {
                    task.Percent = 100;
                }

                Match size = Regex.Match(info, @"Size:\s*([^\r\n]+)");
                if (size.Success && task.TotalBytes <= 0)
                {
                    string sizeValue = size.Groups[1].Value;
                    int bracket = sizeValue.IndexOf('(');
                    if (bracket > 0) sizeValue = sizeValue.Substring(0, bracket);
                    task.TotalBytes = ParseSize(sizeValue);
                }

                Match sources = Regex.Match(info, @"Sources:\s*(\d+)");
                if (sources.Success)
                {
                    int value;
                    if (int.TryParse(sources.Groups[1].Value, out value)) task.Sources = value;
                }

                if (task.Complete) task.Percent = 100;
                result.Add(task);
            }
            return result;
        }

        public static long ParseSize(string text)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            Match match = Regex.Match(text, @"([\d.,]+)\s*([A-Za-z]+)?");
            if (!match.Success) return 0;
            double number;
            if (!double.TryParse(match.Groups[1].Value.Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out number))
            {
                return 0;
            }
            string unit = (match.Groups[2].Value ?? "").ToLowerInvariant();
            double factor = 1;
            if (unit.StartsWith("k")) factor = 1024d;
            else if (unit.StartsWith("m")) factor = 1024d * 1024d;
            else if (unit.StartsWith("g")) factor = 1024d * 1024d * 1024d;
            else if (unit.StartsWith("t")) factor = 1024d * 1024d * 1024d * 1024d;
            return (long)Math.Round(number * factor);
        }

        public static string FormatBytes(long bytes)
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

        public static string FormatSpeed(double bytesPerSecond)
        {
            if (bytesPerSecond < 0.5) return "0 B/s";
            return FormatBytes((long)Math.Round(bytesPerSecond)) + "/s";
        }

        private static string UnescapeJs(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            return value
                .Replace("\\r", "\r")
                .Replace("\\n", "\n")
                .Replace("\\t", "\t")
                .Replace("\\'", "'")
                .Replace("\\\\", "\\");
        }
    }
}
