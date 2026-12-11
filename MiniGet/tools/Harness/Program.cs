using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using MiniGet.Core;
using MiniGet.Core.Ed2k;
using MonoTorrent;

namespace MiniGet.Harness
{
    internal static class Program
    {
        private static int _failures;
        private static readonly string Root = Path.Combine(Path.GetTempPath(), "MiniGetHarness");
        private static readonly string ContentDir = Path.Combine(Root, "content");
        private static readonly string SaveDir = Path.Combine(Root, "save");
        private static readonly string TorrentPath = Path.Combine(Root, "sample.torrent");

        private static async Task<int> Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            if (args != null && args.Length > 0 && args[0] == "magnet") return await MagnetProbe();
            if (args != null && args.Length > 0 && args[0] == "ed2k") return await Ed2kProbe();
            if (Directory.Exists(Root)) Directory.Delete(Root, true);
            Directory.CreateDirectory(ContentDir);
            Directory.CreateDirectory(SaveDir);
            AppPaths.Ensure();
            try { if (File.Exists(AppPaths.StateFile)) File.Delete(AppPaths.StateFile); } catch { }
            try { if (Directory.Exists(AppPaths.TorrentCache)) Directory.Delete(AppPaths.TorrentCache, true); } catch { }

            Section("1. 生成本地种子");
            Torrent torrent;
            string contentBase;
            try
            {
                WriteSampleFiles();
                TorrentCreator creator = new TorrentCreator();
                creator.Create(new TorrentFileSource(ContentDir), TorrentPath);
                torrent = Torrent.Load(TorrentPath);
                contentBase = ResolveBaseDir(torrent, ContentDir);
                Check("种子创建", torrent != null);
                Check("种子文件数 = 2", torrent.Files.Length == 2);
                Console.WriteLine("    种子名 = " + torrent.Name + "，内容根 = " + contentBase);
                foreach (TorrentFile file in torrent.Files) Console.WriteLine("    文件：" + file.Path);
            }
            catch (Exception ex)
            {
                Fail("种子创建异常：" + ex);
                return 1;
            }

            Section("2. 哈希计算（HashCalculator）");
            try
            {
                DownloadHashes hashes = await HashCalculator.ComputeAsync(torrent, contentBase, null, CancellationToken.None);
                Check("SHA1 正确", string.Equals(hashes.Sha1, ExpectedSha1(torrent, contentBase), StringComparison.OrdinalIgnoreCase));
                Check("MD5 正确", string.Equals(hashes.Md5, ExpectedMd5(torrent, contentBase), StringComparison.OrdinalIgnoreCase));
                Check("文件条目数 = 2", hashes.Files.Count == 2);
                Check("每文件 SHA1 为 40 位", hashes.Files.All(f => f.Sha1.Length == 40));
            }
            catch (Exception ex)
            {
                Fail("哈希计算异常：" + ex);
            }

            Section("3. BT 任务：数据已完整 -> 自动做种并计算哈希");
            ObservableCollection<IDownloadTask> tasks = new ObservableCollection<IDownloadTask>();
            TorrentService bt = new TorrentService(tasks, SaveDir);
            try
            {
                await bt.InitializeAsync();
                Check("BT 引擎就绪", bt.Ready);

                foreach (TorrentFile file in torrent.Files)
                {
                    string src = Path.Combine(contentBase, file.Path.Replace('/', Path.DirectorySeparatorChar));
                    string sub = torrent.Files.Length > 1 ? torrent.Name : "";
                    string dst = Path.Combine(SaveDir, sub, file.Path.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(dst));
                    File.Copy(src, dst, true);
                }

                string error = await bt.AddTorrentFileAsync(TorrentPath, SaveDir);
                Check("添加种子无错误", string.IsNullOrEmpty(error));
                TorrentTask task = tasks.OfType<TorrentTask>().FirstOrDefault();
                Check("任务已加入", task != null);

                if (task != null)
                {
                    Check("识别为已完成（做种）", await WaitUntil(() => task.IsComplete, 90));
                    Check("完成状态触发哈希计算", await WaitUntil(() => task.HasHashes, 90));
                    if (task.HashDetail != null)
                    {
                        Check("任务 SHA1 与直接计算一致",
                            string.Equals(task.HashDetail.Sha1, ExpectedSha1(torrent, contentBase), StringComparison.OrdinalIgnoreCase));
                        Check("完成后显示哈希按钮", task.ShowHashButton);
                        Check("完成后 VisualState = seed", task.VisualState == "seed");
                    }
                }
            }
            catch (Exception ex)
            {
                Fail("BT 任务异常：" + ex);
            }

            Section("4. 磁力任务：解析 + 元数据获取");
            try
            {
                const string magnet = "magnet:?xt=urn:btih:08ada5a7a6183aae1e09d831df6748d566095a10&dn=Sintel&tr=udp%3A%2F%2Fexplodie.org%3A6969&tr=udp%3A%2F%2Ftracker.coppersurfer.tk%3A6969&tr=udp%3A%2F%2Ftracker.empire-js.us%3A1337&tr=udp%3A%2F%2Ftracker.opentrackr.org%3A1337";
                string error = await bt.AddMagnetAsync(magnet, SaveDir);
                Check("添加磁力无错误", string.IsNullOrEmpty(error));
                TorrentTask magnetTask = tasks.OfType<TorrentTask>().FirstOrDefault(t => t.Protocol == TaskProtocol.Magnet);
                Check("磁力任务已加入", magnetTask != null);
                if (magnetTask != null)
                {
                    Check("获取到元数据（大小已知）", await WaitUntil(() => magnetTask.TotalSize > 0, 240));
                    Console.WriteLine("    名称 = " + magnetTask.Name + "，大小 = " + Format.Bytes(magnetTask.TotalSize));
                    Check("名称解析为 Sintel", magnetTask.Name.IndexOf("Sintel", StringComparison.OrdinalIgnoreCase) >= 0);
                    await bt.CancelAsync(magnetTask);
                    Check("取消后任务移除", !tasks.Contains(magnetTask));
                }
            }
            catch (Exception ex)
            {
                Fail("磁力任务异常：" + ex);
            }

            Section("5. eD2k：引擎启动、添加、暂停、继续、取消");
            Ed2kService ed2k = new Ed2kService(tasks, SaveDir);
            try
            {
                await ed2k.StartAsync();
                bool ready = await WaitUntil(() => ed2k.Ready, 150);
                Check("eD2k 引擎就绪", ready);
                if (ready)
                {
                    Console.WriteLine("    引擎状态：" + ed2k.Status + "，下载目录：" + ed2k.IncomingDir);
                    const string link = "ed2k://|file|SC_MSDOS622sc.exe|10020288|0B2B0878B8BBD2233D23022EE5339637|/";
                    string error = await ed2k.AddLinkAsync(link);
                    Check("添加 eD2k 链接无错误", string.IsNullOrEmpty(error));
                    Ed2kTask ed2kTask = tasks.OfType<Ed2kTask>().FirstOrDefault();
                    Check("eD2k 任务已加入", ed2kTask != null);
                    if (ed2kTask != null)
                    {
                        Console.WriteLine("    任务名 = " + ed2kTask.Name + "，状态 = " + ed2kTask.StatusText + "，大小 = " + Format.Bytes(ed2kTask.TotalSize));
                        Check("任务名正确", ed2kTask.Name == "SC_MSDOS622sc.exe");
                        Check("总大小正确", ed2kTask.TotalSize == 10020288);
                        Check("协议标记 eD2k", ed2kTask.ProtocolText == "eD2k");
                        await ed2k.TogglePauseAsync(ed2kTask);
                        Check("暂停生效", await WaitUntil(() => ed2kTask.IsPaused, 30));
                        await ed2k.TogglePauseAsync(ed2kTask);
                        Check("继续生效", await WaitUntil(() => !ed2kTask.IsPaused, 30));
                        await ed2k.CancelAsync(ed2kTask);
                        Check("取消后任务移除", !tasks.Contains(ed2kTask));
                    }
                }
            }
            catch (Exception ex)
            {
                Fail("eD2k 任务异常：" + ex);
            }

            Section("6. 关闭引擎");
            try
            {
                await bt.ShutdownAsync();
                await ed2k.ShutdownAsync();
                Check("BT 引擎已关闭", !bt.Ready);
                Check("eD2k 引擎已关闭", !ed2k.Ready);
            }
            catch (Exception ex)
            {
                Fail("关闭异常：" + ex);
            }

            Console.WriteLine();
            Console.WriteLine(_failures == 0 ? "全部通过" : ("失败 " + _failures + " 项"));
            return _failures == 0 ? 0 : 1;
        }

        private static async Task<int> MagnetProbe()
        {
            Directory.CreateDirectory(SaveDir);
            AppPaths.Ensure();
            ObservableCollection<IDownloadTask> tasks = new ObservableCollection<IDownloadTask>();
            TorrentService bt = new TorrentService(tasks, SaveDir);
            await bt.InitializeAsync();
            Console.WriteLine("BT ready = " + bt.Ready + " status = " + bt.Status);
            const string magnet = "magnet:?xt=urn:btih:08ada5a7a6183aae1e09d831df6748d566095a10&dn=Sintel&tr=udp%3A%2F%2Fexplodie.org%3A6969&tr=udp%3A%2F%2Ftracker.coppersurfer.tk%3A6969&tr=udp%3A%2F%2Ftracker.empire-js.us%3A1337&tr=udp%3A%2F%2Ftracker.opentrackr.org%3A1337";
            string error = await bt.AddMagnetAsync(magnet, SaveDir);
            Console.WriteLine("add = " + (error ?? "ok"));
            Console.WriteLine("tasks = " + tasks.Count);
            TorrentTask task = tasks.OfType<TorrentTask>().FirstOrDefault(t => t.Protocol == TaskProtocol.Magnet);
            if (task == null)
            {
                Console.WriteLine("没有磁力任务");
                await bt.ShutdownAsync();
                return 1;
            }
            for (int i = 0; i < 60; i++)
            {
                await Task.Delay(5000);
                MonoTorrent.Client.TorrentManager manager = task.Manager;
                Console.WriteLine((i + 1) * 5 + "s state=" + manager.State + " meta=" + (manager.Torrent != null)
                    + " open=" + manager.OpenConnections + " progress=" + manager.Progress.ToString("0.000"));
                if (task.TotalSize > 0)
                {
                    Console.WriteLine("METADATA OK name=" + task.Name + " size=" + task.TotalSize);
                    break;
                }
            }
            await bt.ShutdownAsync();
            return 0;
        }

        private static async Task<int> Ed2kProbe()
        {
            Directory.CreateDirectory(SaveDir);
            AppPaths.Ensure();
            ObservableCollection<IDownloadTask> tasks = new ObservableCollection<IDownloadTask>();
            Ed2kService ed2k = new Ed2kService(tasks, SaveDir);
            await ed2k.StartAsync();
            Check("eD2k 引擎就绪", await WaitUntil(() => ed2k.Ready, 150));
            if (!ed2k.Ready)
            {
                await ed2k.ShutdownAsync();
                return 1;
            }
            const string link = "ed2k://|file|SC_MSDOS622sc.exe|10020288|0B2B0878B8BBD2233D23022EE5339637|/";
            Console.WriteLine("link.Size = " + Ed2kLink.Size(link) + " link.Hash = " + Ed2kLink.Hash(link));
            Check("链接大小解析正确", Ed2kLink.Size(link) == 10020288);
            Check("链接哈希解析正确", Ed2kLink.Hash(link) == "0B2B0878B8BBD2233D23022EE5339637");
            string error = await ed2k.AddLinkAsync(link);
            Check("添加链接无错误", string.IsNullOrEmpty(error));
            Ed2kTask task = tasks.OfType<Ed2kTask>().FirstOrDefault();
            Check("任务已加入", task != null);
            if (task != null)
            {
                Console.WriteLine("    名称=" + task.Name + " 大小=" + task.TotalSize + " 状态=" + task.StatusText);
                Check("任务名正确", task.Name == "SC_MSDOS622sc.exe");
                Check("总大小正确", task.TotalSize == 10020288);
                Check("协议标记 eD2k", task.ProtocolText == "eD2k");
                await ed2k.TogglePauseAsync(task);
                Check("暂停生效", await WaitUntil(() => task.IsPaused, 30));
                await ed2k.TogglePauseAsync(task);
                Check("继续生效", await WaitUntil(() => !task.IsPaused, 30));
                await ed2k.CancelAsync(task);
                Check("取消后任务移除", !tasks.Contains(task));
            }
            await ed2k.ShutdownAsync();
            return _failures == 0 ? 0 : 1;
        }

        private static void WriteSampleFiles()
        {
            byte[] big = new byte[3 * 1024 * 1024];
            new Random(42).NextBytes(big);
            File.WriteAllBytes(Path.Combine(ContentDir, "sample-a.bin"), big);

            byte[] small = new byte[700 * 1024];
            new Random(7).NextBytes(small);
            File.WriteAllBytes(Path.Combine(ContentDir, "sample-b.bin"), small);
        }

        private static string ResolveBaseDir(Torrent torrent, string contentDir)
        {
            TorrentFile first = torrent.Files[0];
            string[] candidates = { contentDir, Path.GetDirectoryName(contentDir), Root };
            foreach (string candidate in candidates)
            {
                if (candidate == null) continue;
                string path = Path.Combine(candidate, first.Path.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(path)) return candidate;
            }
            return contentDir;
        }

        private static string ExpectedSha1(Torrent torrent, string baseDir)
        {
            using (SHA1 sha = SHA1.Create())
            {
                FeedFiles(torrent, baseDir, sha, null);
                return BitConverter.ToString(sha.Hash).Replace("-", "").ToLowerInvariant();
            }
        }

        private static string ExpectedMd5(Torrent torrent, string baseDir)
        {
            using (MD5 md5 = MD5.Create())
            {
                FeedFiles(torrent, baseDir, null, md5);
                return BitConverter.ToString(md5.Hash).Replace("-", "").ToLowerInvariant();
            }
        }

        private static void FeedFiles(Torrent torrent, string baseDir, HashAlgorithm sha, HashAlgorithm md5)
        {
            byte[] buffer = new byte[1024 * 1024];
            foreach (TorrentFile file in torrent.Files)
            {
                string path = Path.Combine(baseDir, file.Path.Replace('/', Path.DirectorySeparatorChar));
                using (FileStream stream = File.OpenRead(path))
                {
                    int read;
                    while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        if (sha != null) sha.TransformBlock(buffer, 0, read, null, 0);
                        if (md5 != null) md5.TransformBlock(buffer, 0, read, null, 0);
                    }
                }
            }
            if (sha != null) sha.TransformFinalBlock(buffer, 0, 0);
            if (md5 != null) md5.TransformFinalBlock(buffer, 0, 0);
        }

        private static async Task<bool> WaitUntil(Func<bool> condition, int seconds)
        {
            DateTime end = DateTime.UtcNow.AddSeconds(seconds);
            while (DateTime.UtcNow < end)
            {
                try
                {
                    if (condition()) return true;
                }
                catch
                {
                }
                await Task.Delay(300);
            }
            return false;
        }

        private static void Section(string title)
        {
            Console.WriteLine();
            Console.WriteLine("== " + title + " ==");
        }

        private static void Check(string name, bool ok)
        {
            Console.WriteLine((ok ? "  [OK]   " : "  [FAIL] ") + name);
            if (!ok) _failures++;
        }

        private static void Fail(string message)
        {
            _failures++;
            Console.WriteLine("  [FAIL] " + message);
        }
    }
}
