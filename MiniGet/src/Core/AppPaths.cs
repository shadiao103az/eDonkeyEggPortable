using System;
using System.IO;

namespace MiniGet.Core
{
    internal static class AppPaths
    {
        private static bool _ensured;
        private const string AppFolderName = "eDonkeyEggPortable";
        private const string LegacyFolderName = "MiniGet";

        public static string BaseDir
        {
            get { return AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'); }
        }

        public static string AppData
        {
            get
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrEmpty(local)) local = BaseDir;
                return Path.Combine(local, AppFolderName);
            }
        }

        public static string TorrentCache { get { return Path.Combine(AppData, "torrents"); } }
        public static string Logs { get { return Path.Combine(AppData, "logs"); } }
        public static string EngineData { get { return Path.Combine(AppData, "ed2k"); } }
        public static string EngineTemp { get { return Path.Combine(EngineData, "temp"); } }
        public static string StateFile { get { return Path.Combine(AppData, "tasks.xml"); } }
        public static string DhtNodesFile { get { return Path.Combine(AppData, "dht_nodes.bin"); } }
        public static string FastResume { get { return Path.Combine(AppData, "fastresume"); } }
        public static string Hashes { get { return Path.Combine(AppData, "hashes"); } }
        public static string SettingsFile { get { return Path.Combine(AppData, "settings.ini"); } }

        public static string DefaultDownload
        {
            get
            {
                string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (string.IsNullOrEmpty(profile)) profile = BaseDir;
                return Path.Combine(Path.Combine(profile, "Downloads"), "电驴蛋便携版");
            }
        }

        public static void Ensure()
        {
            if (_ensured) return;
            MigrateLegacyFolder();
            Directory.CreateDirectory(AppData);
            Directory.CreateDirectory(TorrentCache);
            Directory.CreateDirectory(Logs);
            Directory.CreateDirectory(FastResume);
            Directory.CreateDirectory(Hashes);
            Directory.CreateDirectory(EngineData);
            Directory.CreateDirectory(EngineTemp);
            Directory.CreateDirectory(DefaultDownload);
            _ensured = true;
        }

        /// <summary>旧版叫 MiniGet，第一次启动时把 %LOCALAPPDATA%\MiniGet 整体搬过来，任务和设置不丢。</summary>
        private static void MigrateLegacyFolder()
        {
            try
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                if (string.IsNullOrEmpty(local)) return;
                string legacy = Path.Combine(local, LegacyFolderName);
                string current = Path.Combine(local, AppFolderName);
                if (Directory.Exists(current) || !Directory.Exists(legacy)) return;
                Directory.Move(legacy, current);
            }
            catch
            {
                // 迁移失败不影响使用，后面会按新目录重新开始。
            }
        }

        public static string LoadSaveDir()
        {
            try
            {
                if (File.Exists(SettingsFile))
                {
                    string value = File.ReadAllText(SettingsFile).Trim();
                    if (!string.IsNullOrEmpty(value) && Directory.Exists(value))
                        return value;
                }
            }
            catch
            {
            }
            Directory.CreateDirectory(DefaultDownload);
            return DefaultDownload;
        }

        public static void SaveSaveDir(string path)
        {
            try
            {
                Ensure();
                File.WriteAllText(SettingsFile, path ?? "", System.Text.Encoding.UTF8);
            }
            catch
            {
            }
        }
    }
}
