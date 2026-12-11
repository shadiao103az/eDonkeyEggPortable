using System;
using System.ComponentModel;
using System.IO;

namespace MiniGet.Core.Ed2k
{
    public sealed class Ed2kTask : IDownloadTask
    {
        private string _name;
        private long _completedBytes;
        private long _totalBytes;
        private double _percent;
        private int _sources;
        private bool _complete;
        private bool _paused;
        private bool _error;
        private string _rawState = "";
        private string _statusText = "";

        private DateTime _lastTick = DateTime.MinValue;
        private long _lastCompleted;
        private double _rate;

        private DownloadHashes _hashes;
        private bool _hashing;
        private double _hashProgress;
        private string _hashMessage = "";
        private string _hashError = "";
        private bool _cancelling;

        private long _linkSize;

        public Ed2kTask(TaskInfo info, string savePath)
        {
            Hash = info.Hash;
            Link = info.Link;
            SavePath = savePath;
            _linkSize = Ed2kLink.Size(info.Link);
            _name = info.Name;
            Apply(info, false);
        }

        public string Hash { get; private set; }
        public string Link { get; private set; }

        public string Name
        {
            get { return _name; }
        }

        public TaskProtocol Protocol
        {
            get { return TaskProtocol.Ed2k; }
        }

        public string ProtocolText
        {
            get { return "eD2k"; }
        }

        public double Progress
        {
            get { return _percent; }
        }

        public string ProgressText
        {
            get { return Format.Percent(_percent); }
        }

        public string StatusText
        {
            get
            {
                if (_hashError.Length > 0) return "校验失败：" + _hashError;
                if (_hashing) return _hashProgress < 0 ? "校验中…" : "校验中 " + Format.Percent(_hashProgress);
                if (_error) return "下载出错";
                if (_complete) return _paused ? "已完成 · 暂停共享" : "已完成 · 共享中";
                if (_paused) return "已暂停";
                if (_rawState == "downloading") return "下载中";
                if (_rawState == "stalled" || _rawState == "connecting") return "连接中";
                if (_rawState == "hashing" || _rawState == "waitinghash") return "校验中";
                if (_rawState == "completing") return "收尾中";
                return "等待中";
            }
        }

        public string SpeedText
        {
            get
            {
                if (_hashing) return "—";
                if (_complete || _paused || _error) return "—";
                return "↓ " + Format.Speed(_rate);
            }
        }

        public string VisualState
        {
            get
            {
                if (_cancelling) return "waiting";
                if (_hashError.Length > 0 || _error) return "error";
                if (_hashing) return "hashing";
                if (_complete) return _paused ? "paused" : "seed";
                if (_paused) return "paused";
                if (_rawState == "downloading") return "download";
                return "waiting";
            }
        }

        public bool IsPaused
        {
            get { return _paused; }
        }

        public bool IsCancelling
        {
            get { return _cancelling; }
        }

        public bool CanInteract
        {
            get { return !_cancelling && !_hashing; }
        }

        public bool ShowHashButton
        {
            get { return _complete && !_hashing && _hashes != null; }
        }

        public bool ShowRatio
        {
            get { return !_complete && !_hashing && _hashError.Length == 0; }
        }

        public string RatioText
        {
            get { return ShowRatio ? "来源 " + _sources : ""; }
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
            get { return _linkSize > 0 ? _linkSize : _totalBytes; }
        }

        public string SavePath { get; private set; }

        public bool IsComplete
        {
            get { return _complete; }
        }

        public DownloadHashes HashDetail
        {
            get { return _hashes; }
        }

        public double DownloadRate
        {
            get { return _rate; }
        }

        public double UploadRate
        {
            get { return 0; }
        }

        public string HashMessage
        {
            get { return _hashMessage; }
        }

        public void Update(TaskInfo info)
        {
            Apply(info, true);
        }

        private void Apply(TaskInfo info, bool measureRate)
        {
            DateTime now = DateTime.UtcNow;
            if (measureRate && _lastTick != DateTime.MinValue)
            {
                double seconds = (now - _lastTick).TotalSeconds;
                if (seconds > 0.2)
                {
                    double instant = Math.Max(0, (info.CompletedBytes - _lastCompleted) / seconds);
                    _rate = _rate <= 0 ? instant : _rate * 0.55 + instant * 0.45;
                }
            }
            _lastTick = now;
            _lastCompleted = info.CompletedBytes;

            _name = info.Name;
            _completedBytes = info.CompletedBytes;
            _totalBytes = info.TotalBytes;
            _percent = info.Complete ? 100 : info.Percent;
            _sources = info.Sources;
            _complete = info.Complete;
            _paused = info.Paused;
            _error = info.Error;
            _rawState = info.RawState ?? "";
            _statusText = info.StatusText ?? "";
            if (_complete) _rate = 0;

            RaiseAll();
        }

        public void MarkHashing()
        {
            _hashing = true;
            _hashError = "";
            _hashProgress = -1;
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

        public void MarkCancelling()
        {
            _cancelling = true;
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
