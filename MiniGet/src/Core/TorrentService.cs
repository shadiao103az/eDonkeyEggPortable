using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Serialization;
using MonoTorrent;
using MonoTorrent.BEncoding;
using MonoTorrent.Client;
using MonoTorrent.Dht;

namespace MiniGet.Core
{
    /// <summary>BT / 磁力引擎：负责 ClientEngine、DHT、任务注册与完成后的哈希计算。</summary>
    public sealed class TorrentService : IDisposable
    {
        private const int PreferredPort = 52138;

        private readonly ObservableCollection<IDownloadTask> _tasks;
        private readonly SynchronizationContext _ui;
        private readonly SemaphoreSlim _hashGate = new SemaphoreSlim(1, 1);
        private readonly object _stateLock = new object();

        private ClientEngine _engine;
        private DhtEngine _dht;
        private Timer _timer;
        private string _saveDir;
        private string _status = "启动中";
        private bool _disposed;
        private bool _dhtReady;
        private DateTime _lastDhtSave = DateTime.UtcNow;

        public TorrentService(ObservableCollection<IDownloadTask> tasks, string saveDir)
        {
            _tasks = tasks;
            _saveDir = saveDir;
            _ui = SynchronizationContext.Current;
        }

        public event Action StatusChanged;

        public string Status
        {
            get { return _status; }
        }

        public bool Ready
        {
            get { return _engine != null; }
        }

        public async Task InitializeAsync()
        {
            AppPaths.Ensure();
            try
            {
                EngineSettings settings = null;
                for (int attempt = 0; attempt < 6; attempt++)
                {
                    int port = FindFreePort(PreferredPort + attempt * 7);
                    if (port == 0) continue;
                    try
                    {
                        settings = new EngineSettings
                        {
                            SavePath = _saveDir,
                            ListenPort = port,
                            // 连接上限放大：默认 150 在多个任务同时跑时会被单任务独占。
                            MaximumConnections = 220,
                            // 默认只有 8 个半开连接，冷门种子爬升非常慢。
                            MaximumHalfOpenConnections = 60,
                            MaximumOpenFiles = 0,
                            // 20 秒的握手超时会让一个不响应的 peer 卡住一个连接名额，12 秒换下一个更快。
                            ConnectionTimeout = TimeSpan.FromSeconds(12),
                            // 只把 Have 发给还没有该分片的 peer，降低大种子多连接时的消息开销。
                            AllowHaveSuppression = true
                        };
                        _engine = new ClientEngine(settings);
                        break;
                    }
                    catch (Exception ex)
                    {
                        Log.Error("创建 BT 引擎失败（端口 " + port + "）", ex);
                        _engine = null;
                    }
                }
                if (_engine == null)
                {
                    SetStatus("BT 不可用");
                    return;
                }

                _dht = new DhtEngine(new IPEndPoint(IPAddress.Any, settings.ListenPort));
                _dht.StateChanged += OnDhtStateChanged;
                await _engine.RegisterDhtAsync(_dht);
                try
                {
                    // 上次运行保存的节点能让 DHT 立刻可用；没有缓存时才走 router.bittorrent.com 引导。
                    byte[] nodes = null;
                    try
                    {
                        if (File.Exists(AppPaths.DhtNodesFile)) nodes = File.ReadAllBytes(AppPaths.DhtNodesFile);
                    }
                    catch (Exception ex)
                    {
                        Log.Error("读取 DHT 节点缓存失败", ex);
                    }
                    await _dht.StartAsync(nodes ?? Array.Empty<byte>());
                }
                catch (Exception ex)
                {
                    Log.Error("DHT 启动失败", ex);
                }

                await RestoreAsync();
                _timer = new Timer(OnTick, null, 900, 800);
                SetStatus("BT 已就绪");
            }
            catch (Exception ex)
            {
                Log.Error("BT 引擎初始化失败", ex);
                SetStatus("BT 不可用");
            }
        }

        private static int FindFreePort(int start)
        {
            for (int port = start; port < start + 7; port++)
            {
                try
                {
                    TcpListener listener = new TcpListener(IPAddress.Any, port);
                    listener.Start();
                    listener.Stop();
                    return port;
                }
                catch
                {
                }
            }
            return 0;
        }

        public async Task<string> AddMagnetAsync(string magnetText, string saveDir)
        {
            if (_engine == null) return "BT 引擎还没有就绪，请稍后再试。";
            MagnetLink link;
            try
            {
                link = MagnetLink.Parse(magnetText.Trim());
            }
            catch (Exception ex)
            {
                return "磁力链接格式不正确：" + ex.Message;
            }

            string hash = link.InfoHash.ToHex().ToUpperInvariant();
            if (FindTask(hash) != null) return "这个磁力任务已经在列表里了。";

            // 磁力链经常只带一个甚至不带 tracker；补上公共 tracker 后，拿元数据和找 peer 都会快很多。
            MagnetLink effective = MergeMagnetTrackers(link);

            string cache = Path.Combine(AppPaths.TorrentCache, hash + ".torrent");
            try
            {
                Directory.CreateDirectory(AppPaths.TorrentCache);
            }
            catch (Exception ex)
            {
                Log.Error("创建种子缓存目录失败", ex);
            }
            TorrentSettings settings = BuildSettings(null);
            TorrentTask task;
            try
            {
                Torrent cached = LoadTorrentFile(cache);
                if (cached != null)
                {
                    AddFallbackTrackers(cached);
                    TorrentManager manager = new TorrentManager(cached, saveDir, settings);
                    task = new TorrentTask(manager, TaskProtocol.Magnet, cached.Name, cached.Size, saveDir, magnetText, true);
                }
                else
                {
                    TorrentManager manager = new TorrentManager(effective, saveDir, settings, cache);
                    string name = string.IsNullOrEmpty(effective.Name) ? ("磁力任务 " + hash.Substring(0, 8)) : effective.Name;
                    task = new TorrentTask(manager, TaskProtocol.Magnet, name, effective.Size ?? 0, saveDir, magnetText, false);
                }
            }
            catch (Exception ex)
            {
                Log.Error("解析磁力链接失败", ex);
                return "无法创建磁力任务：" + ex.Message;
            }

            await RegisterAsync(task, false);
            return null;
        }

        public async Task<string> AddTorrentFileAsync(string path, string saveDir)
        {
            if (_engine == null) return "BT 引擎还没有就绪，请稍后再试。";
            Torrent torrent;
            try
            {
                torrent = LoadTorrentFile(path);
            }
            catch (Exception ex)
            {
                return "无法读取种子文件：" + ex.Message;
            }
            if (torrent == null) return "无法读取种子文件。";

            string hash = torrent.InfoHash.ToHex().ToUpperInvariant();
            if (FindTask(hash) != null) return "这个种子已经在列表里了。";

            string cache = Path.Combine(AppPaths.TorrentCache, hash + ".torrent");
            try
            {
                Directory.CreateDirectory(AppPaths.TorrentCache);
                if (!File.Exists(cache)) File.Copy(path, cache, true);
            }
            catch (Exception ex)
            {
                Log.Error("缓存种子文件失败", ex);
            }

            AddFallbackTrackers(torrent);
            TorrentManager manager = new TorrentManager(torrent, saveDir, BuildSettings(torrent));
            TorrentTask task = new TorrentTask(manager, TaskProtocol.Torrent, torrent.Name, torrent.Size, saveDir, "", true);
            await RegisterAsync(task, false);
            return null;
        }

        private async Task RegisterAsync(TorrentTask task, bool paused)
        {
            task.Manager.TorrentStateChanged += (sender, args) =>
            {
                Post(() =>
                {
                    task.Refresh();
                    SafeSaveState();
                });
            };
            _tasks.Add(task);
            try
            {
                await _engine.Register(task.Manager);
                await task.Manager.StartAsync();
                try
                {
                    // 磁力任务靠 DHT 找节点拿元数据，主动播报一次能明显加快首连。
                    await task.Manager.DhtAnnounceAsync();
                }
                catch (Exception ex)
                {
                    Log.Error("DHT 播报失败", ex);
                }
                if (paused)
                {
                    await Task.Delay(600);
                    await task.Manager.PauseAsync();
                }
            }
            catch (Exception ex)
            {
                Log.Error("注册 BT 任务失败", ex);
            }
            task.Refresh();
            SafeSaveState();
        }

        private TorrentTask FindTask(string hash)
        {
            foreach (IDownloadTask item in _tasks)
            {
                TorrentTask task = item as TorrentTask;
                if (task != null && string.Equals(task.InfoHash, hash, StringComparison.OrdinalIgnoreCase))
                    return task;
            }
            return null;
        }

        /// <summary>公开的公共 tracker：磁力链/种子只带一两个 tracker 甚至没带时，用它们补足 peer 来源。</summary>
        private static readonly string[] FallbackTrackers = new string[]
        {
            "udp://tracker.opentrackr.org:1337/announce",
            "udp://open.demonii.com:1337/announce",
            "udp://open.tracker.cl:1337/announce",
            "udp://tracker.openbittorrent.com:6969/announce",
            "udp://exodus.desync.com:6969/announce",
            "udp://tracker.torrent.eu.org:451/announce",
            "udp://tracker1.bt.moack.co.kr:80/announce",
            "udp://tracker.qu.ax:6969/announce",
            "udp://explodie.org:6969/announce",
            "udp://tracker.ololosh.space:6969/announce",
            "https://tracker.tamersunion.org:443/announce"
        };

        private static List<string> MergeTrackers(IEnumerable<string> existing)
        {
            List<string> result = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (existing != null)
            {
                foreach (string tracker in existing)
                {
                    string value = (tracker ?? "").Trim();
                    if (value.Length > 0 && seen.Add(value)) result.Add(value);
                }
            }
            foreach (string tracker in FallbackTrackers)
            {
                if (seen.Add(tracker)) result.Add(tracker);
            }
            return result;
        }

        private static MagnetLink MergeMagnetTrackers(MagnetLink link)
        {
            try
            {
                List<string> merged = MergeTrackers(link.AnnounceUrls);
                if (merged.Count == link.AnnounceUrls.Count) return link;
                return new MagnetLink(link.InfoHash, link.Name, merged, link.Webseeds, link.Size);
            }
            catch (Exception ex)
            {
                Log.Error("合并磁力链 tracker 失败，改用原始链接", ex);
                return link;
            }
        }

        private static void AddFallbackTrackers(Torrent torrent)
        {
            if (torrent == null || torrent.IsPrivate) return;
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (RawTrackerTier tier in torrent.AnnounceUrls)
            {
                foreach (string tracker in tier)
                {
                    if (!string.IsNullOrEmpty(tracker)) seen.Add(tracker.Trim());
                }
            }
            RawTrackerTier extra = new RawTrackerTier();
            foreach (string tracker in FallbackTrackers)
            {
                if (seen.Add(tracker)) extra.Add(tracker);
            }
            if (extra.Count > 0) torrent.AnnounceUrls.Add(extra);
        }

        private static TorrentSettings BuildSettings(Torrent torrent)
        {
            bool isPrivate = torrent != null && torrent.IsPrivate;
            return new TorrentSettings
            {
                AllowDht = !isPrivate,
                AllowPeerExchange = !isPrivate,
                AllowInitialSeeding = true,
                // 多做上传换排队位置，同时也让单任务能连到更多 peer。
                UploadSlots = 20,
                MaximumConnections = 120,
                MaximumDownloadSpeed = 0,
                MaximumUploadSpeed = 0
            };
        }

        private static Torrent LoadTorrentFile(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
                using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    return Torrent.Load(stream);
                }
            }
            catch
            {
                return null;
            }
        }

        public async Task TogglePauseAsync(TorrentTask task)
        {
            try
            {
                if (task.IsPaused)
                    await task.Manager.StartAsync();
                else
                    await task.Manager.PauseAsync();
            }
            catch (Exception ex)
            {
                Log.Error("BT 暂停/继续失败", ex);
            }
            SaveFastResume(task);
            task.Refresh();
            SafeSaveState();
        }

        public async Task CancelAsync(TorrentTask task)
        {
            task.MarkCancelling();
            try
            {
                await task.Manager.StopAsync();
            }
            catch
            {
            }
            try
            {
                if (_engine != null) await _engine.Unregister(task.Manager);
            }
            catch (Exception ex)
            {
                Log.Error("注销 BT 任务失败", ex);
            }
            try
            {
                task.Manager.Dispose();
            }
            catch
            {
            }
            _tasks.Remove(task);
            DeleteFastResume(task.InfoHash);
            try
            {
                string hashFile = Path.Combine(AppPaths.Hashes, task.InfoHash + ".xml");
                if (File.Exists(hashFile)) File.Delete(hashFile);
            }
            catch
            {
            }
            try
            {
                string cache = Path.Combine(AppPaths.TorrentCache, task.InfoHash + ".torrent");
                if (File.Exists(cache)) File.Delete(cache);
            }
            catch
            {
            }
            SafeSaveState();
        }

        private void OnDhtStateChanged(object sender, EventArgs e)
        {
            if (_dhtReady) return;
            try
            {
                if (_dht == null || _dht.State != DhtState.Ready) return;
            }
            catch
            {
                return;
            }
            _dhtReady = true;
            Log.Info("DHT 已就绪，重新为现有任务查找 peer。");
            Post(() =>
            {
                foreach (TorrentTask task in _tasks.OfType<TorrentTask>().ToList())
                {
                    try
                    {
                        _ = task.Manager.DhtAnnounceAsync();
                    }
                    catch (Exception ex)
                    {
                        Log.Error("DHT 就绪后播报失败", ex);
                    }
                }
            });
        }

        private async Task SaveDhtNodesAsync()
        {
            try
            {
                DhtEngine dht = _dht;
                if (dht == null) return;
                byte[] nodes = await dht.SaveNodesAsync();
                if (nodes != null && nodes.Length > 20) File.WriteAllBytes(AppPaths.DhtNodesFile, nodes);
            }
            catch (Exception ex)
            {
                Log.Error("保存 DHT 节点缓存失败", ex);
            }
        }

        /// <summary>把断点数据（分片位图）存到磁盘，重启后不用整盘重新校验。</summary>
        private void SaveFastResume(TorrentTask task)
        {
            try
            {
                if (task == null || task.Manager == null || task.Manager.Torrent == null) return;
                if (!task.Manager.HashChecked) return;
                FastResume data = task.Manager.SaveFastResume();
                Directory.CreateDirectory(AppPaths.FastResume);
                string file = Path.Combine(AppPaths.FastResume, task.InfoHash + ".bin");
                string tmp = file + ".tmp";
                using (FileStream stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    data.Encode(stream);
                }
                if (File.Exists(file)) File.Delete(file);
                File.Move(tmp, file);
                Log.Info("已保存断点信息：" + task.InfoHash);
            }
            catch (Exception ex)
            {
                Log.Error("保存断点信息失败：" + (task == null ? "" : task.Name), ex);
            }
        }

        private static void DeleteFastResume(string hash)
        {
            try
            {
                string file = Path.Combine(AppPaths.FastResume, hash + ".bin");
                if (File.Exists(file)) File.Delete(file);
            }
            catch
            {
            }
        }

        private static bool FastResumeFilesPresent(Torrent torrent, string saveDir, DateTime resumeTime)
        {
            if (torrent == null) return false;
            string basePath = torrent.Files.Length > 1 ? Path.Combine(saveDir, torrent.Name) : saveDir;
            foreach (TorrentFile file in torrent.Files)
            {
                try
                {
                    string full = Path.Combine(basePath, file.Path.Replace('/', Path.DirectorySeparatorChar));
                    FileInfo info = new FileInfo(full);
                    if (!info.Exists) return false;
                    // MonoTorrent 按需增长文件，未下完的文件会比种子里的长度短，这是正常情况。
                    if (info.Length > file.Length) return false;
                    // 断点保存之后文件又被改动过，就不能再相信这份位图，交给引擎重新校验。
                    if (info.LastWriteTimeUtc > resumeTime.AddSeconds(2)) return false;
                }
                catch
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>恢复任务前加载断点数据；数据文件不完整就放弃，交给引擎自己重新校验。</summary>
        private static bool TryLoadFastResume(TorrentManager manager, string hash, string saveDir)
        {
            string file = Path.Combine(AppPaths.FastResume, hash + ".bin");
            if (!File.Exists(file)) return false;
            try
            {
                if (!FastResumeFilesPresent(manager.Torrent, saveDir, File.GetLastWriteTimeUtc(file))) return false;
                using (FileStream stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    BEncodedDictionary dict = BEncodedValue.Decode<BEncodedDictionary>(stream);
                    manager.LoadFastResume(new FastResume(dict));
                }
                Log.Info("已加载断点信息：" + hash);
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("加载断点信息失败：" + hash, ex);
                DeleteFastResume(hash);
                return false;
            }
        }

        private static List<PersistedFileStamp> BuildStamps(Torrent torrent, string saveDir)
        {
            List<PersistedFileStamp> stamps = new List<PersistedFileStamp>();
            string basePath = torrent.Files.Length > 1 ? Path.Combine(saveDir, torrent.Name) : saveDir;
            foreach (TorrentFile file in torrent.Files)
            {
                string full = Path.Combine(basePath, file.Path.Replace('/', Path.DirectorySeparatorChar));
                FileInfo info = new FileInfo(full);
                PersistedFileStamp stamp = new PersistedFileStamp();
                stamp.Path = file.Path;
                stamp.Size = info.Exists ? info.Length : -1;
                stamp.Ticks = info.Exists ? info.LastWriteTimeUtc.Ticks : 0;
                stamps.Add(stamp);
            }
            return stamps;
        }

        /// <summary>缓存 SHA1/MD5 结果，重启后已完成的文件不用再算一遍。</summary>
        private static void SaveHashes(TorrentTask task, DownloadHashes hashes)
        {
            try
            {
                if (task == null || task.Manager.Torrent == null || hashes == null) return;
                PersistedHashCache cache = new PersistedHashCache();
                cache.Hash = task.InfoHash;
                cache.Stamps = BuildStamps(task.Manager.Torrent, task.SavePath);
                cache.Hashes = hashes;
                Directory.CreateDirectory(AppPaths.Hashes);
                string file = Path.Combine(AppPaths.Hashes, task.InfoHash + ".xml");
                string tmp = file + ".tmp";
                using (FileStream stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    new XmlSerializer(typeof(PersistedHashCache)).Serialize(stream, cache);
                }
                if (File.Exists(file)) File.Delete(file);
                File.Move(tmp, file);
            }
            catch (Exception ex)
            {
                Log.Error("保存哈希结果失败", ex);
            }
        }

        private static bool TryLoadHashes(TorrentTask task)
        {
            try
            {
                if (task == null || task.Manager.Torrent == null) return false;
                string file = Path.Combine(AppPaths.Hashes, task.InfoHash + ".xml");
                if (!File.Exists(file)) return false;
                PersistedHashCache cache;
                using (FileStream stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    cache = (PersistedHashCache)new XmlSerializer(typeof(PersistedHashCache)).Deserialize(stream);
                }
                if (cache == null || cache.Hashes == null || cache.Stamps == null) return false;

                List<PersistedFileStamp> now = BuildStamps(task.Manager.Torrent, task.SavePath);
                if (now.Count != cache.Stamps.Count) return false;
                for (int i = 0; i < now.Count; i++)
                {
                    if (!string.Equals(now[i].Path, cache.Stamps[i].Path, StringComparison.Ordinal) ||
                        now[i].Size != cache.Stamps[i].Size ||
                        now[i].Ticks != cache.Stamps[i].Ticks)
                    {
                        return false;
                    }
                }

                task.SetHashes(cache.Hashes);
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("读取哈希结果失败", ex);
                return false;
            }
        }

        private void OnTick(object state)
        {
            Post(RefreshStats);
        }

        private void RefreshStats()
        {
            if (_disposed) return;
            if ((DateTime.UtcNow - _lastDhtSave).TotalMinutes >= 2)
            {
                _lastDhtSave = DateTime.UtcNow;
                _ = SaveDhtNodesAsync();
            }
            List<TorrentTask> torrentTasks = new List<TorrentTask>();
            foreach (IDownloadTask item in _tasks)
            {
                TorrentTask task = item as TorrentTask;
                if (task == null) continue;
                task.Refresh();
                torrentTasks.Add(task);
            }
            foreach (TorrentTask task in torrentTasks)
            {
                if (task.IsComplete && !task.HasHashes && !task.IsHashRunning && !task.HashFailed && task.Manager.Torrent != null)
                    StartHash(task);
            }
        }

        private async void StartHash(TorrentTask task)
        {
            task.MarkHashing();
            try
            {
                await _hashGate.WaitAsync();
            }
            catch
            {
                task.SetHashError("校验被取消");
                return;
            }
            try
            {
                Torrent torrent = task.Manager.Torrent;
                if (torrent == null)
                {
                    task.SetHashError("缺少种子元数据");
                    return;
                }
                Progress<HashProgressInfo> progress = new Progress<HashProgressInfo>(info =>
                {
                    task.UpdateHashProgress(info.Percent, info.Message);
                });
                // MonoTorrent 会把多文件种子放进 <保存目录>\<种子名>\ 子目录。
                string basePath = torrent.Files.Length > 1 ? Path.Combine(task.SavePath, torrent.Name) : task.SavePath;
                DownloadHashes hashes = await HashCalculator.ComputeAsync(torrent, basePath, progress, CancellationToken.None);
                task.SetHashes(hashes);
                SaveHashes(task, hashes);
                Log.Info("完成哈希计算：" + task.Name);
            }
            catch (Exception ex)
            {
                Log.Error("哈希计算失败", ex);
                task.SetHashError(ex.Message);
            }
            finally
            {
                try
                {
                    _hashGate.Release();
                }
                catch
                {
                }
            }
        }

        public async Task ShutdownAsync()
        {
            _disposed = true;
            Timer timer = _timer;
            _timer = null;
            if (timer != null) timer.Dispose();

            SaveStateCore();
            foreach (TorrentTask task in _tasks.OfType<TorrentTask>().ToList())
            {
                try
                {
                    await task.Manager.StopAsync();
                }
                catch
                {
                }
                // 停止之后再存位图，保证数据文件的修改时间早于断点文件。
                SaveFastResume(task);
                try
                {
                    if (_engine != null) await _engine.Unregister(task.Manager);
                }
                catch
                {
                }
                try
                {
                    task.Manager.Dispose();
                }
                catch
                {
                }
            }
            if (_dht != null)
            {
                try
                {
                    await SaveDhtNodesAsync();
                }
                catch
                {
                }
                try
                {
                    await _dht.StopAsync();
                }
                catch
                {
                }
            }
            if (_engine != null)
            {
                try
                {
                    await _engine.StopAllAsync(TimeSpan.FromSeconds(6));
                }
                catch
                {
                }
                try
                {
                    _engine.Dispose();
                }
                catch
                {
                }
            }
            _engine = null;
            SetStatus("已停止");
        }

        private void SafeSaveState()
        {
            Task.Run(() =>
            {
                try
                {
                    SaveStateCore();
                }
                catch (Exception ex)
                {
                    Log.Error("保存任务状态失败", ex);
                }
            });
        }

        private void SaveStateCore()
        {
            lock (_stateLock)
            {
                PersistedState state = new PersistedState();
                foreach (TorrentTask task in _tasks.OfType<TorrentTask>())
                {
                    PersistedTask item = new PersistedTask();
                    item.Hash = task.InfoHash;
                    item.SavePath = task.SavePath;
                    item.Paused = task.IsPaused;
                    item.Magnet = task.MagnetText;
                    item.Protocol = task.Protocol.ToString();
                    string cache = Path.Combine(AppPaths.TorrentCache, task.InfoHash + ".torrent");
                    item.TorrentFile = File.Exists(cache) ? cache : "";
                    state.Tasks.Add(item);
                }

                string tmp = AppPaths.StateFile + ".tmp";
                using (FileStream stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    XmlSerializer serializer = new XmlSerializer(typeof(PersistedState));
                    serializer.Serialize(stream, state);
                }
                if (File.Exists(AppPaths.StateFile)) File.Delete(AppPaths.StateFile);
                File.Move(tmp, AppPaths.StateFile);
            }
        }

        private async Task RestoreAsync()
        {
            PersistedState state = null;
            try
            {
                if (File.Exists(AppPaths.StateFile))
                {
                    using (FileStream stream = new FileStream(AppPaths.StateFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    {
                        XmlSerializer serializer = new XmlSerializer(typeof(PersistedState));
                        state = (PersistedState)serializer.Deserialize(stream);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error("读取任务状态失败", ex);
            }
            if (state == null) return;

            foreach (PersistedTask item in state.Tasks)
            {
                try
                {
                    if (FindTask(item.Hash) != null) continue;
                    Torrent torrent = LoadTorrentFile(item.TorrentFile);
                    if (torrent != null)
                    {
                        AddFallbackTrackers(torrent);
                        TorrentManager manager = new TorrentManager(torrent, item.SavePath, BuildSettings(torrent));
                        TryLoadFastResume(manager, item.Hash, item.SavePath);
                        TaskProtocol restoredProtocol = string.IsNullOrEmpty(item.Magnet) ? TaskProtocol.Torrent : TaskProtocol.Magnet;
                        TorrentTask restored = new TorrentTask(manager, restoredProtocol, torrent.Name, torrent.Size, item.SavePath, item.Magnet, true);
                        TryLoadHashes(restored);
                        await RegisterAsync(restored, item.Paused);
                        continue;
                    }
                    if (!string.IsNullOrEmpty(item.Magnet))
                    {
                        string cache = Path.Combine(AppPaths.TorrentCache, item.Hash + ".torrent");
                        MagnetLink link = MergeMagnetTrackers(MagnetLink.Parse(item.Magnet));
                        TorrentManager manager = new TorrentManager(link, item.SavePath, BuildSettings(null), cache);
                        TryLoadFastResume(manager, item.Hash, item.SavePath);
                        string name = string.IsNullOrEmpty(link.Name) ? ("磁力任务 " + item.Hash.Substring(0, 8)) : link.Name;
                        TorrentTask restored = new TorrentTask(manager, TaskProtocol.Magnet, name, link.Size ?? 0, item.SavePath, item.Magnet, false);
                        TryLoadHashes(restored);
                        await RegisterAsync(restored, item.Paused);
                    }
                }
                catch (Exception ex)
                {
                    Log.Error("恢复任务失败：" + item.Hash, ex);
                }
            }
        }

        private void SetStatus(string text)
        {
            _status = text;
            Action handler = StatusChanged;
            if (handler != null)
            {
                Post(() => handler());
            }
        }

        private void Post(Action action)
        {
            if (action == null) return;
            if (_ui != null) _ui.Post(_ => action(), null);
            else action();
        }

        public void Dispose()
        {
            try
            {
                ShutdownAsync().Wait(8000);
            }
            catch
            {
            }
        }
    }

    /// <summary>已完成任务的哈希缓存：记录数据文件的指纹，文件没变就不用重新算 SHA1/MD5。</summary>
    [XmlRoot("MiniGetHashCache")]
    public sealed class PersistedHashCache
    {
        [XmlAttribute]
        public string Hash = "";
        [XmlElement("file")]
        public List<PersistedFileStamp> Stamps = new List<PersistedFileStamp>();
        [XmlElement("hashes")]
        public DownloadHashes Hashes = new DownloadHashes();
    }

    public sealed class PersistedFileStamp
    {
        [XmlAttribute]
        public string Path = "";
        [XmlAttribute]
        public long Size;
        [XmlAttribute]
        public long Ticks;
    }

    [XmlRoot("MiniGetTasks")]
    public sealed class PersistedState    {
        [XmlElement("task")]
        public List<PersistedTask> Tasks = new List<PersistedTask>();
    }

    public sealed class PersistedTask
    {
        [XmlAttribute]
        public string Hash = "";
        [XmlAttribute]
        public string TorrentFile = "";
        [XmlAttribute]
        public string SavePath = "";
        [XmlAttribute]
        public bool Paused;
        [XmlAttribute]
        public string Magnet = "";
        [XmlAttribute]
        public string Protocol = "Torrent";
    }
}
