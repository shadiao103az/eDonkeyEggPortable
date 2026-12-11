using System.ComponentModel;

namespace MiniGet.Core
{
    public enum TaskProtocol
    {
        Torrent,
        Magnet,
        Ed2k
    }

    /// <summary>统一的下载任务视图模型，BT / 磁力 / eD2k 都实现它。</summary>
    public interface IDownloadTask : INotifyPropertyChanged
    {
        string Name { get; }
        TaskProtocol Protocol { get; }
        string ProtocolText { get; }
        double Progress { get; }
        string ProgressText { get; }
        string StatusText { get; }
        string SpeedText { get; }
        string VisualState { get; }
        bool IsPaused { get; }
        bool IsCancelling { get; }
        bool CanInteract { get; }
        bool ShowHashButton { get; }
        bool ShowRatio { get; }
        string RatioText { get; }
        bool HasHashes { get; }
        bool IsHashRunning { get; }
        long TotalSize { get; }
        string SavePath { get; }
        bool IsComplete { get; }
        DownloadHashes HashDetail { get; }
        double DownloadRate { get; }
        double UploadRate { get; }
    }
}
