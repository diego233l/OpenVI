using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace OpenVI.Core
{
    public class GtaException : Exception
    {
        public bool NeedKeys;
        public GtaException(string msg, bool needKeys = false) : base(msg) { NeedKeys = needKeys; }
    }

    // ---- Fuentes de datos (lectura por trozos) ----
    public interface ISource
    {
        long Length { get; }
        byte[] Read(long offset, int count);
    }

    public sealed class FileSource : ISource, IDisposable
    {
        // Se puede cerrar desde fuera (para reescribir el archivo) y se vuelve a abrir sola al leer
        static readonly List<WeakReference<FileSource>> all = new();
        readonly string path; FileStream fs; readonly object gate = new object(); long len;
        public FileSource(string path)
        {
            this.path = path; fs = Open(); len = fs.Length;
            lock (all) { all.RemoveAll(w => !w.TryGetTarget(out _)); all.Add(new WeakReference<FileSource>(this)); }
        }
        FileStream Open() => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        public static void CloseAll(string path)
        {
            var full = Path.GetFullPath(path);
            lock (all) foreach (var w in all) if (w.TryGetTarget(out var f) && string.Equals(Path.GetFullPath(f.path), full, StringComparison.OrdinalIgnoreCase)) lock (f.gate) { f.fs?.Dispose(); f.fs = null; }
        }
        public long Length { get { lock (gate) { if (fs == null) { fs = Open(); len = fs.Length; } return len; } } }
        public void Dispose() { lock (gate) { fs?.Dispose(); fs = null; } }
        public byte[] Read(long offset, int count)
        {
            long L = Length;
            if (offset < 0 || offset > L) return Array.Empty<byte>();
            count = (int)Math.Min(count, len - offset);
            var b = new byte[count];
            lock (gate) { if (fs == null) { fs = Open(); len = fs.Length; } fs.Position = offset; int r = 0; while (r < count) { int n = fs.Read(b, r, count - r); if (n <= 0) break; r += n; } }
            return b;
        }
    }

    public sealed class MemSource : ISource
    {
        readonly byte[] d; public MemSource(byte[] data) { d = data; }
        public long Length => d.Length;
        public byte[] Read(long offset, int count)
        {
            if (offset < 0 || offset > d.Length) return Array.Empty<byte>();
            count = (int)Math.Min(count, d.Length - offset);
            var b = new byte[count]; Buffer.BlockCopy(d, (int)offset, b, 0, count); return b;
        }
    }

    public sealed class SubSource : ISource
    {
        readonly ISource s; readonly long off, len;
        public SubSource(ISource src, long offset, long length) { s = src; off = offset; len = length; }
        public long Length => len;
        public byte[] Read(long offset, int count) => s.Read(off + offset, (int)Math.Min(count, Math.Max(0, len - offset)));
    }

    public static class Bin
    {
        public static uint U32(byte[] b, int o) => (uint)(b[o] | (b[o + 1] << 8) | (b[o + 2] << 16) | (b[o + 3] << 24));
        public static ushort U16(byte[] b, int o) => (ushort)(b[o] | (b[o + 1] << 8));
        public static ulong U64(byte[] b, int o) => U32(b, o) | ((ulong)U32(b, o + 4) << 32);
        public static void W32(byte[] b, int o, uint v) { b[o] = (byte)v; b[o + 1] = (byte)(v >> 8); b[o + 2] = (byte)(v >> 16); b[o + 3] = (byte)(v >> 24); }
        public static long Align(long x, long a) => a == 0 ? x : (x + a - 1) / a * a;

        public static string CString(byte[] b, int o, int max = 256)
        {
            if (o < 0 || o >= b.Length) return "";
            int e = o; while (e < b.Length && b[e] != 0 && e - o < max) e++;
            return Encoding.UTF8.GetString(b, o, e - o);
        }

        public static bool LooksText(byte[] b)
        {
            int n = Math.Min(b.Length, 4096); if (n == 0) return false;
            int bad = 0;
            for (int i = 0; i < n; i++) { byte c = b[i]; if (c == 0) return false; if (c < 9 || (c > 13 && c < 32)) bad++; }
            return bad / (double)n < 0.02;
        }

        public static string Sniff(byte[] b)
        {
            if (b.Length < 4) return "";
            string s = Encoding.ASCII.GetString(b, 0, Math.Min(5, b.Length));
            string h4 = s.Substring(0, 4);
            switch (h4)
            {
                case "9FPR": return "rpf";
                case "RPF7": return "rpf";
                case "RSC7": return "rsc";
                case "PSIN": return "psin";
                case "RBF0": return "rbf";
                case "ADAT": return "awc";
                case "SGD5": return "sgd5";
                case "RDS5": return "rds5";
                case "GFX\0": case "CFX\0": return "gfx";
                case "0DRP": return "ydr";
                case "TTPF": case "ETPF": return "ttpf";
                case "DDS ": return "dds";
                case "2TXG": case "GXT2": return "gxt2";
            }
            if (b[0] == 0x89 && b[1] == (byte)'P') return "png";
            if (h4 == "RIFF") return "riff";
            if (s.StartsWith("KB2")) return "bk2";
            if (s == "<?xml" || (b.Length > 4 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF && b[3] == (byte)'<')) return "xml";
            return "";
        }

        public static string FmtSize(long n)
        {
            if (n < 1024) return n + " B";
            if (n < 1048576) return (n / 1024.0).ToString("0.0") + " KB";
            if (n < 1073741824) return (n / 1048576.0).ToString("0.0") + " MB";
            return (n / 1073741824.0).ToString("0.00") + " GB";
        }
    }
}
