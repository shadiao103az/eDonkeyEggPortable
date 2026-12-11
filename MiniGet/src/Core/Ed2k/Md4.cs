using System;
using System.IO;

namespace MiniGet.Core.Ed2k
{
    /// <summary>MD4, needed to verify the eD2k file hash (not the SHA1 shown to the user).</summary>
    internal static class Md4
    {
        public static byte[] Compute(Stream stream)
        {
            uint[] state = { 0x67452301, 0xefcdab89, 0x98badcfe, 0x10325476 };
            byte[] block = new byte[64];
            long total = 0;

            while (true)
            {
                int read = ReadFull(stream, block, 0, 64);
                if (read == 64)
                {
                    Transform(state, block);
                    total += 64;
                    continue;
                }

                total += read;
                byte[] tail = new byte[read + 1 + 8 <= 64 ? 64 : 128];
                Buffer.BlockCopy(block, 0, tail, 0, read);
                tail[read] = 0x80;
                long bits = total * 8;
                for (int i = 0; i < 8; i++)
                {
                    tail[tail.Length - 8 + i] = (byte)(bits >> (8 * i));
                }
                Transform(state, tail);
                if (tail.Length == 128)
                {
                    byte[] second = new byte[64];
                    Buffer.BlockCopy(tail, 64, second, 0, 64);
                    Transform(state, second);
                }
                break;
            }

            byte[] result = new byte[16];
            for (int i = 0; i < 4; i++)
            {
                result[i * 4] = (byte)state[i];
                result[i * 4 + 1] = (byte)(state[i] >> 8);
                result[i * 4 + 2] = (byte)(state[i] >> 16);
                result[i * 4 + 3] = (byte)(state[i] >> 24);
            }
            return result;
        }

        private static int ReadFull(Stream stream, byte[] buffer, int offset, int count)
        {
            int total = 0;
            while (total < count)
            {
                int read = stream.Read(buffer, offset + total, count - total);
                if (read <= 0)
                {
                    break;
                }
                total += read;
            }
            return total;
        }

        private static uint Rotate(uint value, int bits)
        {
            return (value << bits) | (value >> (32 - bits));
        }

        private static void Transform(uint[] state, byte[] block)
        {
            uint[] x = new uint[16];
            for (int i = 0; i < 16; i++)
            {
                x[i] = BitConverter.ToUInt32(block, i * 4);
            }

            uint a = state[0];
            uint b = state[1];
            uint c = state[2];
            uint d = state[3];

            int[] r1 = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15 };
            int[] s1 = { 3, 7, 11, 19 };
            for (int i = 0; i < 16; i++)
            {
                uint f = (b & c) | (~b & d);
                a = Rotate(a + f + x[r1[i]], s1[i % 4]);
                uint t = d; d = c; c = b; b = a; a = t;
            }

            int[] r2 = { 0, 4, 8, 12, 1, 5, 9, 13, 2, 6, 10, 14, 3, 7, 11, 15 };
            int[] s2 = { 3, 5, 9, 13 };
            for (int i = 0; i < 16; i++)
            {
                uint g = (b & c) | (b & d) | (c & d);
                a = Rotate(a + g + x[r2[i]] + 0x5A827999, s2[i % 4]);
                uint t = d; d = c; c = b; b = a; a = t;
            }

            int[] r3 = { 0, 8, 4, 12, 2, 10, 6, 14, 1, 9, 5, 13, 3, 11, 7, 15 };
            int[] s3 = { 3, 9, 11, 15 };
            for (int i = 0; i < 16; i++)
            {
                uint h = b ^ c ^ d;
                a = Rotate(a + h + x[r3[i]] + 0x6ED9EBA1, s3[i % 4]);
                uint t = d; d = c; c = b; b = a; a = t;
            }

            state[0] += a;
            state[1] += b;
            state[2] += c;
            state[3] += d;
        }
    }
}
