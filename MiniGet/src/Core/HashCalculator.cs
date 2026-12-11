using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using MonoTorrent;

namespace MiniGet.Core
{
    internal static class HashCalculator
    {
        private const int BufferSize = 1024 * 1024;

        public static Task<DownloadHashes> ComputeAsync(Torrent torrent, string basePath, IProgress<HashProgressInfo> progress, CancellationToken token)
        {
            return Task.Run(() => Compute(torrent, basePath, progress, token), token);
        }

        private static DownloadHashes Compute(Torrent torrent, string basePath, IProgress<HashProgressInfo> progress, CancellationToken token)
        {
            DownloadHashes result = new DownloadHashes();
            result.TotalSize = torrent.Size;

            long total = torrent.Size > 0 ? torrent.Size : 1;
            long processed = 0;
            int reported = -10;

            using (SHA1 overallSha1 = SHA1.Create())
            using (MD5 overallMd5 = MD5.Create())
            {
                byte[] buffer = new byte[BufferSize];
                foreach (TorrentFile file in torrent.Files)
                {
                    token.ThrowIfCancellationRequested();
                    string full = Path.Combine(basePath, file.Path.Replace('/', Path.DirectorySeparatorChar));
                    HashFileEntry entry = new HashFileEntry();
                    entry.RelativePath = file.Path;
                    entry.Size = SafeLength(full);

                    using (SHA1 fileSha1 = SHA1.Create())
                    using (MD5 fileMd5 = MD5.Create())
                    {
                        if (!File.Exists(full))
                        {
                            // 文件缺失时留空哈希并在进度里提示，最后一个文件条目也能看出来。
                            entry.Sha1 = "";
                            entry.Md5 = "";
                        }
                        else
                        {
                            using (FileStream stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, BufferSize, FileOptions.SequentialScan))
                            {
                                int read;
                                while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                                {
                                    token.ThrowIfCancellationRequested();
                                    fileSha1.TransformBlock(buffer, 0, read, null, 0);
                                    fileMd5.TransformBlock(buffer, 0, read, null, 0);
                                    overallSha1.TransformBlock(buffer, 0, read, null, 0);
                                    overallMd5.TransformBlock(buffer, 0, read, null, 0);
                                    processed += read;

                                    int percent = (int)Math.Min(100, processed * 100L / total);
                                    if (percent >= reported + 10)
                                    {
                                        reported = percent;
                                        if (progress != null)
                                            progress.Report(new HashProgressInfo(percent, "正在计算 " + Format.Shorten(Path.GetFileName(full), 28)));
                                    }
                                }
                            }
                            fileSha1.TransformFinalBlock(buffer, 0, 0);
                            fileMd5.TransformFinalBlock(buffer, 0, 0);
                            entry.Sha1 = ToHex(fileSha1.Hash);
                            entry.Md5 = ToHex(fileMd5.Hash);
                        }
                    }

                    result.Files.Add(entry);
                }

                overallSha1.TransformFinalBlock(buffer, 0, 0);
                overallMd5.TransformFinalBlock(buffer, 0, 0);
                result.Sha1 = ToHex(overallSha1.Hash);
                result.Md5 = ToHex(overallMd5.Hash);
            }

            if (progress != null)
                progress.Report(new HashProgressInfo(100, "校验完成"));
            return result;
        }

        private static long SafeLength(string path)
        {
            try
            {
                return new FileInfo(path).Length;
            }
            catch
            {
                return 0;
            }
        }

        public static string ToHex(byte[] bytes)
        {
            if (bytes == null) return "";
            return BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
        }
    }
}
