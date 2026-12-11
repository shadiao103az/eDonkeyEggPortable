using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MiniGet.Core.Ed2k
{
    /// <summary>驱动随包 eMule 引擎，并把传输列表合并成统一的 Ed2kTask。</summary>
    public sealed class Ed2kService : IDisposable
    {
        private readonly ObservableCollection<IDownloadTask> _tasks;
        private readonly SynchronizationContext _ui;
        private readonly Dictionary<string, Ed2kTask> _byHash;
        private readonly Dictionary<string, int> _missing;
        private readonly object _sync = new object();

        private EngineClient _client;
        private string _saveDir;
        private Timer _timer;
        private Task _startTask;
        private int _syncing;
        private string _status = "未启动";

        public Ed2kService(ObservableCollection<IDownloadTask> tasks, string saveDir)
        {
            _tasks = tasks;
            _saveDir = saveDir;
            _ui = SynchronizationContext.Current;
            _byHash = new Dictionary<string, Ed2kTask>(StringComparer.OrdinalIgnoreCase);
            _missing = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        }

        public event Action StatusChanged;

        public string Status
        {
            get { return _status; }
        }

        public string SaveDir
        {
            get { return _saveDir; }
            set { _saveDir = value; }
        }

        public bool Ready
        {
            get
            {
                EngineClient client = _client;
                return client != null && client.IsReady;
            }
        }

        public string IncomingDir
        {
            get
            {
                EngineClient client = _client;
                return client == null ? _saveDir : client.IncomingDir;
            }
        }

        public Task StartAsync()
        {
            lock (_sync)
            {
                if (_startTask == null)
                    _startTask = Task.Run(() => StartCoreAsync());
                return _startTask;
            }
        }

        private async Task StartCoreAsync()
        {
            try
            {
                SetStatus("启动 eD2k 引擎");
                EngineClient client = new EngineClient(_saveDir);
                _client = client;
                await client.StartAsync();
                SetStatus("eD2k 已连接");
                try
                {
                    await client.ConnectAsync();
                }
                catch (Exception ex)
                {
                    Log.Error("eD2k 连接网络失败", ex);
                }
                _timer = new Timer(OnTick, null, 2000, 1300);
            }
            catch (Exception ex)
            {
                Log.Error("eD2k 引擎启动失败", ex);
                _client = null;
                SetStatus("eD2k 不可用");
            }
        }

        public async Task<bool> EnsureReadyAsync()
        {
            Task start = StartAsync();
            try
            {
                await start;
            }
            catch
            {
            }
            return Ready;
        }

        private async void OnTick(object state)
        {
            EngineClient client = _client;
            if (client == null || !client.IsReady) return;
            if (Interlocked.CompareExchange(ref _syncing, 1, 0) != 0) return;
            try
            {
                List<TaskInfo> infos = await client.GetTasksAsync();
                Post(() => Merge(infos));
            }
            catch (Exception ex)
            {
                Log.Error("eD2k 轮询失败", ex);
            }
            finally
            {
                Interlocked.Exchange(ref _syncing, 0);
            }
        }

        public async Task SyncNowAsync()
        {
            EngineClient client = _client;
            if (client == null || !client.IsReady) return;
            try
            {
                List<TaskInfo> infos = await client.GetTasksAsync();
                Post(() => Merge(infos));
            }
            catch (Exception ex)
            {
                Log.Error("eD2k 同步失败", ex);
            }
        }

        private void Merge(List<TaskInfo> infos)
        {
            if (infos == null) return;
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (TaskInfo info in infos)
            {
                seen.Add(info.Hash);
                Ed2kTask task;
                if (!_byHash.TryGetValue(info.Hash, out task))
                {
                    task = new Ed2kTask(info, IncomingDir);
                    _byHash[info.Hash] = task;
                    _tasks.Add(task);
                }
                else
                {
                    task.Update(info);
                }
                _missing.Remove(info.Hash);
                if (task.IsComplete && !task.HasHashes && !task.IsHashRunning && !task.HashFailed)
                    StartHash(task);
            }

            List<string> gone = new List<string>();
            foreach (KeyValuePair<string, Ed2kTask> pair in _byHash)
            {
                if (seen.Contains(pair.Key)) continue;
                int count;
                _missing.TryGetValue(pair.Key, out count);
                count++;
                _missing[pair.Key] = count;
                if (count >= 2) gone.Add(pair.Key);
            }
            foreach (string hash in gone)
            {
                Ed2kTask task;
                if (_byHash.TryGetValue(hash, out task))
                {
                    _byHash.Remove(hash);
                    _missing.Remove(hash);
                    _tasks.Remove(task);
                }
            }
        }

        private void StartHash(Ed2kTask task)
        {
            task.MarkHashing();
            string incoming = task.SavePath;
            string name = task.Name;
            string link = task.Link;
            Task.Run(() =>
            {
                try
                {
                    string path = Path.Combine(incoming, name);
                    if (!File.Exists(path))
                    {
                        Post(() => task.SetHashError("找不到已完成的文件"));
                        return;
                    }
                    FileHashes raw = Hasher.Compute(path);
                    DownloadHashes hashes = new DownloadHashes();
                    hashes.TotalSize = raw.Size;
                    hashes.Sha1 = raw.Sha1.ToLowerInvariant();
                    hashes.Md5 = raw.Md5.ToLowerInvariant();
                    hashes.Md4 = raw.Md4.ToLowerInvariant();
                    hashes.Files.Add(new HashFileEntry
                    {
                        RelativePath = name,
                        Size = raw.Size,
                        Sha1 = hashes.Sha1,
                        Md5 = hashes.Md5
                    });
                    string linkHash = Ed2kLink.Hash(link);
                    raw.Ed2kMatch = !string.IsNullOrEmpty(linkHash) && string.Equals(raw.Md4, linkHash, StringComparison.OrdinalIgnoreCase);
                    hashes.Ed2kMatch = !string.IsNullOrEmpty(linkHash) &&
                        string.Equals(raw.Md4, linkHash, StringComparison.OrdinalIgnoreCase);
                    Post(() => task.SetHashes(hashes));
                }
                catch (Exception ex)
                {
                    Log.Error("eD2k 哈希计算失败", ex);
                    Post(() => task.SetHashError(ex.Message));
                }
            });
        }

        public async Task<string> AddLinkAsync(string link)
        {
            if (!await EnsureReadyAsync())
                return "eD2k 引擎没有就绪，请稍后再试。";
            try
            {
                await _client.AddLinkAsync(link);
            }
            catch (Exception ex)
            {
                Log.Error("添加 eD2k 链接失败", ex);
                return "添加 eD2k 链接失败：" + ex.Message;
            }
            await Task.Delay(350);
            await SyncNowAsync();
            return null;
        }

        public async Task TogglePauseAsync(Ed2kTask task)
        {
            if (!Ready)
            {
                if (!await EnsureReadyAsync()) return;
            }
            try
            {
                if (task.IsPaused) await _client.ResumeAsync(task.Hash);
                else await _client.PauseAsync(task.Hash);
            }
            catch (Exception ex)
            {
                Log.Error("eD2k 暂停/继续失败", ex);
            }
            await Task.Delay(300);
            await SyncNowAsync();
        }

        public async Task CancelAsync(Ed2kTask task)
        {
            task.MarkCancelling();
            try
            {
                if (Ready) await _client.CancelAsync(task.Hash);
            }
            catch (Exception ex)
            {
                Log.Error("eD2k 取消任务失败", ex);
            }
            Post(() =>
            {
                _byHash.Remove(task.Hash);
                _missing.Remove(task.Hash);
                _tasks.Remove(task);
            });
            await Task.CompletedTask;
        }

        public async Task ShutdownAsync()
        {
            Timer timer = _timer;
            _timer = null;
            if (timer != null) timer.Dispose();
            EngineClient client = _client;
            _client = null;
            if (client != null)
            {
                try
                {
                    await client.StopAsync();
                }
                catch (Exception ex)
                {
                    Log.Error("关闭 eD2k 引擎失败", ex);
                }
                try
                {
                    client.Dispose();
                }
                catch
                {
                }
            }
            SetStatus("已关闭");
        }

        private void Post(Action action)
        {
            if (action == null) return;
            if (_ui != null) _ui.Post(_ => action(), null);
            else action();
        }

        private void SetStatus(string text)
        {
            _status = text;
            Action handler = StatusChanged;
            if (handler != null)
            {
                if (_ui != null) _ui.Post(_ => handler(), null);
                else handler();
            }
        }

        public void Dispose()
        {
            try
            {
                ShutdownAsync().Wait(6000);
            }
            catch
            {
            }
        }
    }

    internal static class Ed2kLink
    {
        public static bool IsEd2k(string text)
        {
            return !string.IsNullOrEmpty(text) && text.TrimStart().StartsWith("ed2k://", StringComparison.OrdinalIgnoreCase);
        }

        public static string Hash(string link)
        {
            if (string.IsNullOrEmpty(link)) return "";
            string[] parts = link.Split('|');
            // ed2k://|file|<name>|<size>|<hash>|/
            if (parts.Length >= 5) return parts[4].Trim();
            return "";
        }

        public static long Size(string link)
        {
            if (string.IsNullOrEmpty(link)) return 0;
            string[] parts = link.Split('|');
            if (parts.Length >= 4)
            {
                long size;
                if (long.TryParse(parts[3].Trim(), out size) && size > 0) return size;
            }
            return 0;
        }
    }
}
