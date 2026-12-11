using System;
using System.IO;
using System.Security.Cryptography;

namespace MiniGet.Core.Ed2k
{
    internal static class Hasher
    {
        public static FileHashes Compute(string path)
        {
            FileHashes result = new FileHashes();
            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1024 * 1024, FileOptions.SequentialScan))
            {
                result.Size = stream.Length;
                using (SHA1 sha1 = SHA1.Create())
                using (MD5 md5 = MD5.Create())
                {
                    byte[] buffer = new byte[1024 * 1024];
                    int read;
                    while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        sha1.TransformBlock(buffer, 0, read, null, 0);
                        md5.TransformBlock(buffer, 0, read, null, 0);
                    }
                    sha1.TransformFinalBlock(buffer, 0, 0);
                    md5.TransformFinalBlock(buffer, 0, 0);
                    result.Sha1 = ToHex(sha1.Hash);
                    result.Md5 = ToHex(md5.Hash);
                }
            }

            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1024 * 1024, FileOptions.SequentialScan))
            {
                result.Md4 = ToHex(Md4.Compute(stream));
            }
            return result;
        }

        public static string ToHex(byte[] bytes)
        {
            if (bytes == null) return "";
            char[] chars = new char[bytes.Length * 2];
            const string alphabet = "0123456789ABCDEF";
            for (int i = 0; i < bytes.Length; i++)
            {
                chars[i * 2] = alphabet[bytes[i] >> 4];
                chars[i * 2 + 1] = alphabet[bytes[i] & 0x0F];
            }
            return new string(chars);
        }
    }
}
