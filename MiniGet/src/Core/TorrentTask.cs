using System;
using System.ComponentModel;
using MonoTorrent.Client;

namespace MiniGet.Core
{
    public sealed class TorrentTask : IDownloadTask
    {
        private readonly TorrentManager _manager;
        private readonly TaskProtocol _protocol;
        private string _magnetText;
        private string _name;
        private long _totalSize;
        private int _fileCount;
        private bool _metadataApplied;

        private bool _hashing;
        private double _hashProgress;
        private string _hashMessage = "";
        private string _hashError = "";
        private bool _cancelling;
        private DownloadHashes _hashes;

        public TorrentTask(TorrentManager manager, TaskProtocol protocol, string name, long totalSize, string savePath, string magnetText, bool metadataApplied)
        {
            _manager = manager;
            _protocol = protocol;
            _name = name;
            _totalSize = totalSize;
            _magnetText = magnetText ?? "";
            SavePath = savePath;
            _metadataApplied = metadataApplied;
            InfoHash = manager.InfoHash.ToHex().ToUpperInvariant();
            if (metadataApplied && manager.Torrent != null)
                _fileCount = manager.Torrent.Files.Length;
        }

        public TorrentManager Manager
        {
            get { return _manager; }
        }

        public string InfoHash { get; private set; }

        public string MagnetText
        {
            get { return _magnetText; }
        }

        public string Name
        {
            get { return _name; }
        }

        public TaskProtocol Protocol
        {
            get { return _protocol; }
        }

        public string ProtocolText
        {
            get { return _protocol == TaskProtocol.Magnet ? "磁力" : "BT"; }
        }

        public double Progress
        {
            get
            {
                if (!_metadataApplied) return 0;
                // MonoTorrent 的 TorrentManager.Progress 已经是 0-100 的百分比，不能再乘 100。
                return Math.Max(0, Math.Min(100, _manager.Progress));
            }
        }

        public string ProgressText
        {
            get
            {
                if (!_metadataApplied) return "元数据";
                if (_manager.Complete) return "100%";
                return Format.Percent(Progress);
            }
        }

        public string StatusText
        {
            get
            {
                if (_cancelling) return "正在取消";
                if (_hashError.Length > 0) return "校验失败：" + _hashError;
                if (_hashing) return _hashProgress < 0 ? "校验中…" : "校验中 " + Format.Percent(_hashProgress);
                switch (_manager.State)
                {
                    case TorrentState.Error:
                        return "下载出错";
                    case TorrentState.Metadata:
                        return "获取元数据…";
                    case TorrentState.Hashing:
                    case TorrentState.HashingPaused:
                        return "校验中";
                    case TorrentState.Seeding:
                        return "做种中";
                    case TorrentState.Downloading:
                        return "下载中";
                    case TorrentState.Paused:
                        return "已暂停";
                    case TorrentState.Stopped:
                        return "已停止";
                    case TorrentState.Starting:
                        return "连接中";
                    case TorrentState.Stopping:
                        return "正在停止";
                    default:
                        return "等待中";
                }
            }
        }

        public string SpeedText
        {
            get
            {
                if (_hashing || _cancelling) return "—";
                if (_manager.State == TorrentState.Paused || _manager.State == TorrentState.Stopped) return "—";
                if (_manager.State == TorrentState.Seeding)
                    return "↑ " + Format.Speed(_manager.Monitor.UploadSpeed);
                return "↓ " + Format.Speed(_manager.Monitor.DownloadSpeed);
            }
        }

        public string VisualState
        {
            get
            {
                if (_cancelling) return "waiting";
                if (_hashError.Length > 0) return "error";
                if (_manager.State == TorrentState.Error) return "error";
                if (_hashing) return "hashing";
                if (_manager.Complete) return IsPaused ? "paused" : "seed";
                if (IsPaused) return "paused";
                if (_manager.State == TorrentState.Downloading) return "download";
                return "waiting";
            }
        }

        public bool IsPaused
        {
            get { return _manager.State == TorrentState.Paused; }
        }

        public bool IsCancelling
        {
            get { return _cancelling; }
        }

        public bool CanInteract
        {
            get
            {
                return !_cancelling && !_hashing && _manager.State != TorrentState.Stopping;
            }
        }

        public bool ShowHashButton
        {
            get { return _manager.Complete && !_hashing && _hashes != null; }
        }

        public bool ShowRatio
        {
            get { return _manager.Complete && !_hashing && _hashError.Length == 0; }
        }

        public string RatioText
        {
            get
            {
                if (!ShowRatio) return "";
                double downloaded = _manager.Monitor.DataBytesDownloaded;
                double uploaded = _manager.Monitor.DataBytesUploaded;
                return Format.Ratio(downloaded <= 0 ? 0 : uploaded / downloaded);
            }
        }

        public bool HasHashes
        {
            get { return _hashes != null; }
        }

        public bool HashFailed
        {
            get { return _hashError.Length > 0; }
        }

        public bool IsHashRunning
        {
            get { return _hashing; }
        }

        public long TotalSize
        {
            get { return _totalSize; }
        }

        public string SavePath { get; private set; }

        public bool IsComplete
        {
            get { return _manager.Complete; }
        }

        public DownloadHashes HashDetail
        {
            get { return _hashes; }
        }

        public double DownloadRate
        {
            get { return _manager.State == TorrentState.Seeding ? 0 : _manager.Monitor.DownloadSpeed; }
        }

        public double UploadRate
        {
            get { return _manager.Monitor.UploadSpeed; }
        }

        public int FileCount
        {
            get { return _fileCount; }
        }

        public void Refresh()
        {
            if (!_metadataApplied && _manager.Torrent != null)
            {
                MonoTorrent.Torrent torrent = _manager.Torrent;
                _name = torrent.Name;
                _totalSize = torrent.Size;
                _fileCount = torrent.Files.Length;
                _metadataApplied = true;
            }
            RaiseAll();
        }

        public void MarkCancelling()
        {
            _cancelling = true;
            RaiseAll();
        }

        public void MarkHashing()
        {
            _hashing = true;
            _hashProgress = -1;
            _hashError = "";
            _hashMessage = "准备校验";
            RaiseAll();
        }

        public void UpdateHashProgress(double percent, string message)
        {
            _hashProgress = percent;
            _hashMessage = message ?? "";
            OnPropertyChanged("StatusText");
        }

        public void SetHashes(DownloadHashes hashes)
        {
            _hashes = hashes;
            _hashing = false;
            _hashError = "";
            _hashMessage = "校验完成";
            RaiseAll();
        }

        public void SetHashError(string message)
        {
            _hashing = false;
            _hashError = message ?? "未知错误";
            RaiseAll();
        }

        private void RaiseAll()
        {
            OnPropertyChanged(null);
        }

        public event PropertyChangedEventHandler PropertyChanged;

        private void OnPropertyChanged(string name)
        {
            PropertyChangedEventHandler handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs(name));
        }
    }
}
