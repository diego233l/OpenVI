using System;
using System.Collections.Generic;
using System.IO;

namespace OpenVI.Core
{
    public class Texture
    {
        public string Name = "", Fmt = "", Gen = "";
        public int W, H, Levels, Stride;
        public byte[] Data = Array.Empty<byte>(); public int DataOffset;

        public int MipOffset(int level)
        {
            int o = 0;
            for (int i = 0; i < level; i++) o += Bc.MipSize(Fmt, Math.Max(1, W >> i), Math.Max(1, H >> i));
            return o;
        }
        public byte[] DecodeMip(int level, out int w, out int h)
        {
            w = Math.Max(1, W >> level); h = Math.Max(1, H >> level);
            int pitch = level == 0 && Stride > 0 && !Bc.IsBlock(Fmt) ? Stride : 0;
            return Bc.Decode(Fmt, Data, DataOffset + MipOffset(level), w, h, pitch);
        }
    }

    public class Resource
    {
        public uint Version; public int SysSize, GfxSize; public byte[] Data = Array.Empty<byte>();
        public int Resolve(uint p)
        {
            uint seg = p >> 28, off = p & 0x0FFFFFFF;
            if (seg == 5) return (int)off;
            if (seg == 6) return SysSize + (int)off;
            return -1;
        }
        public int PtrAt(int o) => (o >= 0 && o + 8 <= Data.Length) ? Resolve(Bin.U32(Data, o)) : -1;
    }

    public static class Rsc
    {
        public const uint MAGIC = 0x37435352;
        public static int FlagsSize(uint f)
        {
            uint s = ((f >> 27) & 1) + (((f >> 26) & 1) << 1) + (((f >> 25) & 1) << 2) + (((f >> 24) & 1) << 3) +
                (((f >> 17) & 0x7F) << 4) + (((f >> 11) & 0x3F) << 5) + (((f >> 7) & 0xF) << 6) + (((f >> 5) & 3) << 7) + (((f >> 4) & 1) << 8);
            return (int)((0x200u << (int)(f & 0xF)) * s);
        }
        public static uint FlagsVersion(uint s, uint g) => (((s >> 28) & 0xF) << 4) | ((g >> 28) & 0xF);

        public static Resource Parse(byte[] b)
        {
            if (b.Length < 16 || Bin.U32(b, 0) != MAGIC) throw new GtaException("No es un recurso RSC7.");
            uint sf = Bin.U32(b, 8), gf = Bin.U32(b, 12);
            byte[] data;
            try { data = Inflate.RawFast(b, 16, b.Length - 16); }
            catch (Exception) { throw new GtaException("No se pudo descomprimir el recurso. Puede estar cifrado o dañado."); }
            return new Resource { Version = Bin.U32(b, 4), SysSize = FlagsSize(sf), GfxSize = FlagsSize(gf), Data = data };
        }

        static readonly Dictionary<uint, string> Legacy = new Dictionary<uint, string> {
            { 21, "BGRA" }, { 22, "BGRA" }, { 25, "BGR5A1" }, { 28, "A8" }, { 32, "RGBA" }, { 50, "L8" },
            { 0x31545844, "BC1" }, { 0x33545844, "BC2" }, { 0x35545844, "BC3" }, { 0x31495441, "BC4" }, { 0x32495441, "BC5" }, { 0x20374342, "BC7" } };
        public static readonly Dictionary<int, string> Dxgi = new Dictionary<int, string> {
            { 28, "RGBA" }, { 29, "RGBA" }, { 61, "L8" }, { 65, "A8" }, { 71, "BC1" }, { 72, "BC1" }, { 74, "BC2" }, { 75, "BC2" }, { 77, "BC3" }, { 78, "BC3" },
            { 80, "BC4" }, { 83, "BC5" }, { 86, "BGR5A1" }, { 87, "BGRA" }, { 91, "BGRA" }, { 98, "BC7" }, { 99, "BC7" } };

        static Texture TexData(Resource r, int ptr, Texture t)
        {
            int total = 0;
            for (int i = 0; i < t.Levels; i++) total += Bc.MipSize(t.Fmt, Math.Max(1, t.W >> i), Math.Max(1, t.H >> i));
            t.Data = r.Data; t.DataOffset = ptr; return t;
        }

        static Texture ReadTexture(Resource r, int t)
        {
            var d = r.Data;
            bool Ok(int w, int h, int l) => w > 0 && h > 0 && w <= 16384 && h <= 16384 && l > 0 && l <= 16;
            if (t + 0x78 <= d.Length)
            {
                int w = Bin.U16(d, t + 0x50), h = Bin.U16(d, t + 0x52), lv = d[t + 0x5D];
                if (Legacy.TryGetValue(Bin.U32(d, t + 0x58), out var fmt) && Ok(w, h, lv))
                {
                    int dp = r.PtrAt(t + 0x70);
                    if (dp >= r.SysSize)
                        return TexData(r, dp, new Texture { Name = Bin.CString(d, r.PtrAt(t + 0x28)), W = w, H = h, Fmt = fmt, Levels = lv, Stride = Bin.U16(d, t + 0x56), Gen = "Legacy" });
                }
            }
            if (t + 0x40 <= d.Length)
            {
                int w = Bin.U16(d, t + 0x18), h = Bin.U16(d, t + 0x1A), lv = d[t + 0x22];
                if (Dxgi.TryGetValue(d[t + 0x1F], out var fmt) && Ok(w, h, lv))
                {
                    int dp = r.PtrAt(t + 0x38);
                    if (dp >= 0)
                        return TexData(r, dp, new Texture { Name = Bin.CString(d, r.PtrAt(t + 0x28)), W = w, H = h, Fmt = fmt, Levels = lv, Gen = "Enhanced" });
                }
            }
            return null;
        }

        static List<Texture> ReadDict(Resource r, int o)
        {
            var list = new List<Texture>();
            if (o < 0 || o + 0x40 > r.Data.Length) return list;
            int arr = r.PtrAt(o + 0x30), n = Bin.U16(r.Data, o + 0x38);
            if (arr < 0 || n > 4096) return list;
            for (int i = 0; i < n; i++) { int t = r.PtrAt(arr + i * 8); if (t < 0) continue; var tex = ReadTexture(r, t); if (tex != null) list.Add(tex); }
            return list;
        }

        public static List<Texture> FindTextures(Resource r, string ext)
        {
            List<Texture> Sg(int drawable) => drawable < 0 ? new List<Texture>() : ReadDict(r, r.PtrAt(r.PtrAt(drawable + 0x10) + 0x08));
            try
            {
                switch (ext)
                {
                    case "ytd": return ReadDict(r, 0);
                    case "ydr": return Sg(0);
                    case "yft": return Sg(r.PtrAt(0x30));
                    case "ydd":
                        {
                            var all = new List<Texture>(); int arr = r.PtrAt(0x30), n = Bin.U16(r.Data, 0x38);
                            for (int i = 0; i < n && i < 512 && arr >= 0; i++) all.AddRange(Sg(r.PtrAt(arr + i * 8)));
                            return all;
                        }
                }
            }
            catch (Exception) { }
            return new List<Texture>();
        }
    }

    public static class Dds
    {
        public static Texture Parse(byte[] b, string name)
        {
            if (b.Length < 128 || Bin.U32(b, 0) != 0x20534444) return null;
            int h = (int)Bin.U32(b, 12), w = (int)Bin.U32(b, 16), mips = Math.Max(1, (int)Bin.U32(b, 28));
            uint pff = Bin.U32(b, 80), cc = Bin.U32(b, 84), bits = Bin.U32(b, 88), rm = Bin.U32(b, 92);
            string fmt = null; int off = 128;
            if (cc == 0x30315844) { Rsc.Dxgi.TryGetValue((int)Bin.U32(b, 128), out fmt); off = 148; }
            else if (cc != 0)
                fmt = cc switch
                {
                    0x31545844 => "BC1", 0x32545844 => "BC2", 0x33545844 => "BC2", 0x34545844 => "BC3", 0x35545844 => "BC3",
                    0x31495441 => "BC4", 0x55344342 => "BC4", 0x32495441 => "BC5", 0x55354342 => "BC5", _ => null
                };
            else if (bits == 32) fmt = rm == 0xFF ? "RGBA" : "BGRA";
            else if (bits == 16 && rm == 0x7C00) fmt = "BGR5A1";
            else if (bits == 8) fmt = (pff & 2) != 0 && (pff & 0x20000) == 0 ? "A8" : "L8";
            if (fmt == null) return null;
            return new Texture { Name = name, W = w, H = h, Fmt = fmt, Levels = mips, Gen = "DDS", Data = b, DataOffset = off };
        }

        public static byte[] Build(Texture t)
        {
            int lv = t.Levels, bodyLen = Math.Min(t.MipOffset(lv), t.Data.Length - t.DataOffset);
            bool dx10 = t.Fmt == "BC7", block = Bc.IsBlock(t.Fmt);
            var head = new byte[128 + (dx10 ? 20 : 0)];
            void S(int o, uint v) => Bin.W32(head, o, v);
            S(0, 0x20534444); S(4, 124); S(8, 0x1 | 0x2 | 0x4 | 0x1000 | (lv > 1 ? 0x20000u : 0) | (block ? 0x80000u : 0x8u));
            S(12, (uint)t.H); S(16, (uint)t.W); S(20, (uint)(block ? Bc.MipSize(t.Fmt, t.W, t.H) : t.W * Bc.Bpp(t.Fmt))); S(28, (uint)lv);
            S(76, 32);
            uint cc = t.Fmt switch { "BC1" => 0x31545844, "BC2" => 0x33545844, "BC3" => 0x35545844, "BC4" => 0x31495441, "BC5" => 0x32495441, "BC7" => 0x30315844, _ => 0 };
            if (cc != 0) { S(80, 4); S(84, cc); }
            else
            {
                uint[] m = t.Fmt switch
                {
                    "RGBA" => new uint[] { 0x41, 32, 0xFF, 0xFF00, 0xFF0000, 0xFF000000 },
                    "BGRA" => new uint[] { 0x41, 32, 0xFF0000, 0xFF00, 0xFF, 0xFF000000 },
                    "L8" => new uint[] { 0x20000, 8, 0xFF, 0, 0, 0 },
                    "A8" => new uint[] { 0x2, 8, 0, 0, 0, 0xFF },
                    _ => new uint[] { 0x41, 16, 0x7C00, 0x3E0, 0x1F, 0x8000 }
                };
                S(80, m[0]); S(88, m[1]); S(92, m[2]); S(96, m[3]); S(100, m[4]); S(104, m[5]);
            }
            S(108, 0x1000 | (lv > 1 ? 0x400008u : 0));
            if (dx10) { S(128, 98); S(132, 3); S(136, 0); S(140, 1); S(144, 0); }
            var outb = new byte[head.Length + bodyLen];
            Buffer.BlockCopy(head, 0, outb, 0, head.Length); Buffer.BlockCopy(t.Data, t.DataOffset, outb, head.Length, bodyLen);
            return outb;
        }
    }

    public static class Gxt2
    {
        public static List<(string Hash, string Text)> Parse(byte[] b)
        {
            if (b.Length < 8 || Bin.U32(b, 0) != 0x47585432) return null;
            uint n = Bin.U32(b, 4); var list = new List<(string, string)>();
            for (int i = 0; i < n && 8 + i * 8 + 8 <= b.Length; i++)
            {
                uint hash = Bin.U32(b, 8 + i * 8); int off = (int)Bin.U32(b, 12 + i * 8);
                list.Add(("0x" + hash.ToString("X8"), Bin.CString(b, off, 1 << 20)));
            }
            return list;
        }

        /// <summary>La tabla GXT2 con los textos de <paramref name="edits"/> cambiados, reescrita entera:
        /// «2TXG», número, { hash, posición } ordenados por hash, «2TXG», tamaño total, textos UTF-8 terminados en 0.</summary>
        public static byte[] Apply(byte[] b, IEnumerable<(uint Key, string Text)> edits)
        {
            var rows = Parse(b) ?? throw new GtaException("No es una tabla GXT2.");
            var map = new SortedDictionary<uint, string>();
            foreach (var (h, t) in rows) map[Convert.ToUInt32(h.Substring(2), 16)] = t;
            foreach (var (k, t) in edits)
            {
                if (!map.ContainsKey(k)) throw new GtaException("La clave 0x" + k.ToString("X8") + " no está en esta tabla.");
                if (t.Contains('\0')) throw new GtaException("El texto de 0x" + k.ToString("X8") + " contiene un carácter nulo.");
                map[k] = t;
            }
            var texts = map.Select(e => Encoding.UTF8.GetBytes(e.Value)).ToList();
            var ms = new MemoryStream(); var w = new BinaryWriter(ms);
            w.Write(0x47585432u); w.Write((uint)map.Count);
            uint off = (uint)(8 + map.Count * 8 + 8); int i = 0;
            foreach (var k in map.Keys) { w.Write(k); w.Write(off); off += (uint)texts[i++].Length + 1; }
            w.Write(0x47585432u); w.Write(off);
            foreach (var t in texts) { w.Write(t); w.Write((byte)0); }
            return ms.ToArray();
        }
    }
}
