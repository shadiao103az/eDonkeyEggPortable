using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using MiniGet.Core.Ed2k;

namespace MiniGet.Core
{
    /// <summary>把 BT / 磁力 / eD2k 三套引擎收拢到一个任务列表里。</summary>
    public sealed class DownloadService : IDisposable
    {
        private readonly ObservableCollection<IDownloadTask> _tasks = new ObservableCollection<IDownloadTask>();
        private readonly TorrentService _torrents;
        private readonly Ed2kService _ed2k;
        private string _saveDir;
        private bool _disposed;

        public DownloadService()
        {
            AppPaths.Ensure();
            _saveDir = AppPaths.LoadSaveDir();
            _torrents = new TorrentService(_tasks, _saveDir);
            _ed2k = new Ed2kService(_tasks, _saveDir);
        }

        public ObservableCollection<IDownloadTask> Tasks
        {
            get { return _tasks; }
        }

        public TorrentService Torrents
        {
            get { return _torrents; }
        }

        public Ed2kService Ed2k
        {
            get { return _ed2k; }
        }

        public string SaveDir
        {
            get { return _saveDir; }
        }

        public void SetSaveDir(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return;
            try
            {
                Directory.CreateDirectory(dir);
            }
            catch
            {
                return;
            }
            _saveDir = dir;
            AppPaths.SaveSaveDir(dir);
            _ed2k.SaveDir = dir;
        }

        public Task InitializeAsync()
        {
            _ed2k.StartAsync();
            return _torrents.InitializeAsync();
        }

        public async Task ShutdownAsync()
        {
            try
            {
                await _torrents.ShutdownAsync();
            }
            catch (Exception ex)
            {
                Log.Error("关闭 BT 引擎失败", ex);
            }
            try
            {
                await _ed2k.ShutdownAsync();
            }
            catch (Exception ex)
            {
                Log.Error("关闭 eD2k 引擎失败", ex);
            }
        }

        public async Task<string> AddAsync(string text)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0) return "请先输入磁力链接或 eD2k 链接。";

            if (text.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase))
                return await _torrents.AddMagnetAsync(text, _saveDir);

            if (Ed2kLink.IsEd2k(text))
                return await _ed2k.AddLinkAsync(text);

            if (text.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase) && File.Exists(text))
                return await _torrents.AddTorrentFileAsync(text, _saveDir);

            // 用户直接粘贴 40 位 info hash 时，自动补成磁力链接。
            if (Regex.IsMatch(text, "^[0-9a-fA-F]{40}$"))
                return await _torrents.AddMagnetAsync("magnet:?xt=urn:btih:" + text + "&dn=BT-" + text.Substring(0, 8), _saveDir);

            if (text.StartsWith("ed2k", StringComparison.OrdinalIgnoreCase))
                return "eD2k 链接格式不正确。";

            return "无法识别的链接。支持 magnet:、ed2k:// 或选择 .torrent 种子文件。";
        }

        public Task<string> AddTorrentFileAsync(string path)
        {
            return _torrents.AddTorrentFileAsync(path, _saveDir);
        }

        public async Task TogglePauseAsync(IDownloadTask task)
        {
            TorrentTask torrentTask = task as TorrentTask;
            if (torrentTask != null)
            {
                await _torrents.TogglePauseAsync(torrentTask);
                return;
            }
            Ed2kTask ed2kTask = task as Ed2kTask;
            if (ed2kTask != null)
            {
                await _ed2k.TogglePauseAsync(ed2kTask);
            }
        }

        public async Task CancelAsync(IDownloadTask task)
        {
            TorrentTask torrentTask = task as TorrentTask;
            if (torrentTask != null)
            {
                await _torrents.CancelAsync(torrentTask);
                return;
            }
            Ed2kTask ed2kTask = task as Ed2kTask;
            if (ed2kTask != null)
            {
                await _ed2k.CancelAsync(ed2kTask);
            }
        }

        public double TotalDownloadSpeed
        {
            get
            {
                double total = 0;
                foreach (IDownloadTask task in _tasks) total += Math.Max(0, task.DownloadRate);
                return total;
            }
        }

        public double TotalUploadSpeed
        {
            get
            {
                double total = 0;
                foreach (IDownloadTask task in _tasks) total += Math.Max(0, task.UploadRate);
                return total;
            }
        }

        public int ActiveCount
        {
            get
            {
                int count = 0;
                foreach (IDownloadTask task in _tasks)
                {
                    if (!task.IsComplete && !task.IsPaused) count++;
                }
                return count;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                ShutdownAsync().Wait(8000);
            }
            catch
            {
            }
        }
    }
}
