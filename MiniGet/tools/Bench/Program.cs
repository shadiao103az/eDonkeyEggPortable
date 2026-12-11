using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using MiniGet.Core;

namespace MiniGet.Bench
{
    internal static class Program
    {
        private static async Task<int> Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--diag")
            {
                Diag(args.Length > 1 ? args[1] : "C:\\bench\\debian.torrent", args.Length > 2 ? args[2] : "C:\\bench\\save");
                return 0;
            }

            if (args.Length == 0)
            {
                Console.WriteLine("用法：MiniGetBench <torrent文件|magnet> [保存目录] [秒数]");
                return 2;
            }

            string source = args[0];
            MiniGet.Core.Log.Info("bench start " + source);
            string dir = args.Length > 1 ? args[1] : Path.Combine(Path.GetTempPath(), "MiniGetBench");
            int seconds = args.Length > 2 ? int.Parse(args[2]) : 90;
            Directory.CreateDirectory(dir);

            ObservableCollection<IDownloadTask> tasks = new ObservableCollection<IDownloadTask>();
            TorrentService service = new TorrentService(tasks, dir);
            await service.InitializeAsync();
            Console.WriteLine("引擎：" + service.Status);

            TorrentTask task = tasks.OfType<TorrentTask>().FirstOrDefault();
            if (task == null)
            {
                string error = source.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase)
                    ? await service.AddMagnetAsync(source, dir)
                    : await service.AddTorrentFileAsync(source, dir);
                if (!string.IsNullOrEmpty(error))
                {
                    Console.WriteLine("添加失败：" + error);
                    await service.ShutdownAsync();
                    return 1;
                }
                task = tasks.OfType<TorrentTask>().FirstOrDefault();
            }
            else
            {
                Console.WriteLine("恢复已存在的任务：" + task.Name);
            }

            if (task == null)
            {
                Console.WriteLine("任务未加入");
                await service.ShutdownAsync();
                return 1;
            }

            Console.WriteLine("任务：" + task.Name + "  大小=" + Format.Bytes(task.TotalSize));
            string resumeFile = Path.Combine(AppPaths.FastResume, task.InfoHash + ".bin");
            Console.WriteLine("hashChecked=" + task.Manager.HashChecked + "  state=" + task.Manager.State +
                "  fastresume=" + (File.Exists(resumeFile) ? "有" : "无"));
            Console.WriteLine("时间   状态      连接  种子  下载者  候选   下载速度      上传速度      进度");
            double peak = 0;
            double sum = 0;
            int samples = 0;
            for (int i = 1; i <= seconds; i++)
            {
                await Task.Delay(1000);
                if (i % 5 != 0) continue;

                MonoTorrent.Client.TorrentManager manager = task.Manager;
                double down = manager.Monitor.DownloadSpeed;
                double up = manager.Monitor.UploadSpeed;
                peak = Math.Max(peak, down);
                sum += down;
                samples++;
                Console.WriteLine(string.Format(
                    "{0,4}s  {1,-8}  {2,3}  {3,4}  {4,5}  {5,4}  {6,12}  {7,12}  task={8,6:0.0}%  mgr={9,6:0.0}%",
                    i, manager.State, manager.OpenConnections, manager.Peers.Seeds, manager.Peers.Leechs,
                    manager.Peers.Available, Format.Speed(down), Format.Speed(up), task.Progress, manager.Progress));
            }

            Console.WriteLine("峰值下载：" + Format.Speed(peak) + "  平均：" + Format.Speed(samples == 0 ? 0 : sum / samples));
            Console.WriteLine("Tracker 状态：");
            foreach (var tier in task.Manager.TrackerManager.Tiers)
            {
                foreach (var tracker in tier.Trackers)
                {
                    Console.WriteLine("  " + tracker.Uri + "  status=" + tracker.Status +
                        (string.IsNullOrEmpty(tracker.FailureMessage) ? "" : "  " + tracker.FailureMessage));
                }
            }

            await service.ShutdownAsync();
            return 0;
        }

        private static void Diag(string torrentPath, string saveDir)
        {
            MonoTorrent.Torrent torrent = MonoTorrent.Torrent.Load(torrentPath);
            Console.WriteLine("size=" + torrent.Size + " pieces=" + torrent.Pieces.Count + " pieceLen=" + torrent.PieceLength + " files=" + torrent.Files.Length);
            foreach (MonoTorrent.TorrentFile file in torrent.Files)
            {
                string full = Path.Combine(saveDir, file.Path.Replace('/', Path.DirectorySeparatorChar));
                FileInfo info = new FileInfo(full);
                Console.WriteLine("  " + file.Path + " expect=" + file.Length + " actual=" + (info.Exists ? info.Length.ToString() : "missing"));
            }
            string resume = Path.Combine(AppPaths.FastResume, "E75A1A6B922815D64CFA9B8904208D3A85143495.bin");
            Console.WriteLine("resume exists=" + File.Exists(resume));
            try
            {
                using (FileStream stream = File.OpenRead(resume))
                {
                    MonoTorrent.BEncoding.BEncodedDictionary dict = MonoTorrent.BEncoding.BEncodedValue.Decode<MonoTorrent.BEncoding.BEncodedDictionary>(stream);
                    Console.WriteLine("resume keys=" + string.Join(",", dict.Keys.Select(k => k.Text)));
                    MonoTorrent.Client.FastResume data = new MonoTorrent.Client.FastResume(dict);
                    Console.WriteLine("fastresume bits=" + data.Bitfield.Length + " true=" + data.Bitfield.TrueCount);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("resume decode failed: " + ex.Message);
            }
        }
    }
}
