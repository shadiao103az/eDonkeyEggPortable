using System;
using System.Collections.Generic;

namespace MiniGet.Core
{
    public sealed class HashFileEntry
    {
        public string RelativePath = "";
        public long Size;
        public string Sha1 = "";
        public string Md5 = "";
    }

    /// <summary>一次哈希计算的结果，BT 与 eD2k 共用同一份展示结构。</summary>
    public sealed class DownloadHashes
    {
        public List<HashFileEntry> Files = new List<HashFileEntry>();
        public string Sha1 = "";
        public string Md5 = "";
        public string Md4 = "";
        public bool? Ed2kMatch;
        public long TotalSize;
        public DateTime CreatedAt = DateTime.Now;

        public bool HasEd2k
        {
            get { return !string.IsNullOrEmpty(Md4); }
        }
    }

    public sealed class HashProgressInfo
    {
        public double Percent;
        public string Message = "";

        public HashProgressInfo(double percent, string message)
        {
            Percent = percent;
            Message = message;
        }
    }
}
