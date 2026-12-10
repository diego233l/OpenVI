using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace OpenVI.Core
{
    // Almacenes de texturas RDS5/ETPF (.ttpf) de GTA VI y diccionarios .ztd.
    // Diseño de mips y destilado Gfx10 portados de bcpack-rs (Ahmet Dedeler, MIT/Apache-2.0)
    // y vicerpf (Ethan Aldrich, MIT).

    // Una textura lista para mostrar, venga de donde venga
    public class TexItem
    {
        public string Name = "", Fmt = "", Gen = "", Note = "";
        public int W, H, Levels = 1, Index;
        public uint Dxgi;
        public Func<int, (byte[] rgba, int w, int h)> Decode;   // nivel -> RGBA
        public Func<byte[]> Dds;                                 // DDS del nivel 0 (o de todos)
        public Func<byte[], byte[]> Replace;                     // RGBA nuevo (W x H) -> bytes nuevos del archivo que la contiene (null: queda pendiente en Store)
        public TtpfStore Store;
    }

    public static class Gfx10
    {
        public static int ElemBytes(uint dxgi) => dxgi switch
        {
            70 or 71 or 72 or 79 or 80 or 81 => 8,
            >= 73 and <= 78 or >= 82 and <= 84 or >= 94 and <= 99 => 16,
            >= 27 and <= 32 or >= 87 and <= 93 => 4,
            >= 53 and <= 57 or 85 or 86 => 2,
            60 or 61 or 62 or 63 or 64 or 65 => 1,
            >= 9 and <= 14 => 8, >= 23 and <= 26 or >= 33 and <= 38 or >= 39 and <= 47 => 4, >= 48 and <= 52 => 2,
            _ => 0
        };
        public static bool IsBlock(uint dxgi) => (dxgi >= 70 && dxgi <= 84) || (dxgi >= 94 && dxgi <= 99);
        public static string FmtName(uint dxgi) => dxgi switch
        {
            28 or 29 => "RGBA", 87 or 88 or 91 => "BGRA", 71 or 72 => "BC1", 74 or 75 => "BC2", 77 or 78 => "BC3", 80 or 81 => "BC4",
            83 or 84 => "BC5", 95 or 96 => "BC6H", 98 or 99 => "BC7", 61 => "L8", 65 => "A8", 10 => "RGBA16F", 54 => "R16F", 56 => "R16", 49 => "RG8", 41 => "R32F", 34 => "RG16F", 24 => "RGB10A2", _ => "DXGI " + dxgi
        };
        // Formato interno de Bc.Decode (null si no se puede previsualizar)
        public static string Decoder(uint dxgi) => dxgi switch
        {
            28 or 29 => "RGBA", 87 or 88 or 91 => "BGRA", 71 or 72 => "BC1", 74 or 75 => "BC2", 77 or 78 => "BC3", 80 or 81 => "BC4",
            83 or 84 => "BC5", 98 or 99 => "BC7", 95 => "BC6H", 96 => "BC6HS", 94 => "BC6H", 61 => "L8", 65 => "A8",
            10 => "RGBA16F", 54 => "R16F", 56 => "R16", 49 => "RG8", 41 => "R32F", 34 => "RG16F", 24 => "RGB10A2", 60 or 62 or 63 or 64 => "L8", _ => null
        };

        public static string Pattern(int elem, bool block, int tileMode)
        {
            // El patrón de Gfx10 depende solo del tamaño del elemento (bloque BC o píxel).
            bool k64 = tileMode == 0;
            if (elem == 8) return k64 ? "xyxxyyxyxyxyx" : "xyyxxyxyx";
            if (elem == 16) return k64 ? "xyxyyxyxyxyx" : "yyxxyxyx";
            if (elem == 4) return k64 ? "xxyyyxyxyxyxyx" : "xxyyyxyxyx";
            if (elem == 2) return k64 ? "xxxyyyxyxyxyxyx" : "xxxyyyxyxyx";
            if (elem == 1) return k64 ? "xxxxyyyyxyxyxyxy" : "xxxxyyyyxyxy";
            return null;
        }

        static (int[] lx, int[] ly, int tw, int th) Lut(string p)
        {
            int n = p.Length; var lx = new int[1 << n]; var ly = new int[1 << n];
            for (int j = 0; j < (1 << n); j++)
            {
                int x = 0, y = 0, xi = 0, yi = 0;
                for (int b = 0; b < n; b++) { int bit = (j >> b) & 1; if (p[b] == 'x') x |= bit << xi++; else y |= bit << yi++; }
                lx[j] = x; ly[j] = y;
            }
            int xs = p.Count(c => c == 'x');
            return (lx, ly, 1 << xs, 1 << (n - xs));
        }

        public class Place { public int W, H, Pw, Ph, Ox, Oy; public long Off, Len; }

        // Cadena de mips en elementos (bloques 4x4 o píxeles)
        public static List<Place> MipChain(string pat, int elem, int bd, int tileMode, int w, int h, int mips, int nonTail, out long total, bool tailForSingle = true)
        {
            total = 0;
            if (w <= 0 || h <= 0 || mips <= 0 || mips > 32 || nonTail > mips) return null;
            var (_, _, bw, bh) = Lut(pat);
            long tileBytes = (long)bw * bh * elem;
            int maxInTail = tileMode == 0 ? 12 : 8;
            (int, int) El(int i) => ((Math.Max(1, w >> i) + bd - 1) / bd, (Math.Max(1, h >> i) + bd - 1) / bd);
            int tail = mips;
            if (mips > 1 || tailForSingle) for (int i = nonTail; i < mips; i++) { var e = El(i); if (e.Item1 <= bw / 2 && e.Item2 <= bh && mips - i <= maxInTail) { tail = i; break; } }
            // micro-bloque de 256 bytes: sus dimensiones y el orden del resto de bits salen del patrón
            int mbits = 0; while ((elem << (mbits + 1)) <= 256) mbits++;
            mbits = Math.Min(mbits, pat.Length);
            int mxs = pat.Take(mbits).Count(c => c == 'x'); int mw = 1 << mxs, mh = 1 << (mbits - mxs);
            string rest = pat.Substring(mbits);
            var lv = new Place[mips]; long pos = 0;
            if (tail < mips)
            {
                pos = tileBytes;
                for (int i = tail; i < mips; i++)
                {
                    int slot = maxInTail - 1 - (i - tail);
                    int at = slot > 6 ? 16 << slot : slot << 8; int morton = at >> 8, mx = 0, my = 0;
                    { int xi = 0, yi = 0; for (int bit = 0; bit < rest.Length && bit < 16; bit++) { int v = (morton >> bit) & 1; if (rest[bit] == 'x') mx |= v << xi++; else my |= v << yi++; } }
                    int ox = mx * mw, oy = my * mh; var e = El(i);
                    if (ox + e.Item1 > bw || oy + e.Item2 > bh) return null;
                    lv[i] = new Place { W = e.Item1, H = e.Item2, Off = 0, Len = tileBytes, Pw = bw, Ph = bh, Ox = ox, Oy = oy };
                }
            }
            for (int i = tail - 1; i >= 0; i--)
            {
                var e = El(i); int nx = (e.Item1 + bw - 1) / bw, ny = (e.Item2 + bh - 1) / bh;
                long len = (long)nx * ny * tileBytes;
                lv[i] = new Place { W = e.Item1, H = e.Item2, Off = pos, Len = len, Pw = nx * bw, Ph = ny * bh };
                pos += len;
            }
            total = pos; return lv.ToList();
        }

        public static byte[] Detile(byte[] data, Place p, string pat, int elem)
        {
            int n = data.Length / elem;
            int bits = 0; while ((2L << bits) <= Math.Max(1, n)) bits++;
            string t = pat.Substring(0, Math.Min(pat.Length, bits));
            var (lx, ly, tw, th) = Lut(t); int tl = t.Length, mask = (1 << tl) - 1, tpr = Math.Max(1, (p.Pw + tw - 1) / tw);
            var lin = new byte[(long)p.Pw * p.Ph * elem];
            for (int i = 0; i < n; i++)
            {
                int k = i >> tl, x = (k % tpr) * tw + lx[i & mask], y = (k / tpr) * th + ly[i & mask];
                if (x < p.Pw && y < p.Ph) Buffer.BlockCopy(data, i * elem, lin, (y * p.Pw + x) * elem, elem);
            }
            var outb = new byte[(long)p.W * p.H * elem];
            for (int y = 0; y < p.H; y++) Buffer.BlockCopy(lin, ((p.Oy + y) * p.Pw + p.Ox) * elem, outb, y * p.W * elem, p.W * elem);
            return outb;
        }

        // Inverso de Detile: escribe un nivel lineal en su sitio dentro de los datos en mosaico
        public static void Retile(byte[] tiled, int at, Place p, string pat, int elem, byte[] lin)
        {
            int n = (int)(p.Len / elem);
            int bits = 0; while ((2L << bits) <= Math.Max(1, n)) bits++;
            string t = pat.Substring(0, Math.Min(pat.Length, bits));
            var (lx, ly, tw, th) = Lut(t); int tl = t.Length, mask = (1 << tl) - 1, tpr = Math.Max(1, (p.Pw + tw - 1) / tw);
            for (int i = 0; i < n; i++)
            {
                int k = i >> tl, x = (k % tpr) * tw + lx[i & mask] - p.Ox, y = (k / tpr) * th + ly[i & mask] - p.Oy;
                if (x >= 0 && y >= 0 && x < p.W && y < p.H) Buffer.BlockCopy(lin, (y * p.W + x) * elem, tiled, at + i * elem, elem);
            }
        }

        public static byte[] DdsDx10(byte[] body, int w, int h, uint dxgi, int mips = 1)
        {
            var d = new byte[148];
            void S(int o, uint v) => Bin.W32(d, o, v);
            bool block = IsBlock(dxgi);
            S(0, 0x20534444); S(4, 124); S(8, 0x1 | 0x2 | 0x4 | 0x1000 | (block ? 0x80000u : 0x8u) | (mips > 1 ? 0x20000u : 0));
            S(12, (uint)h); S(16, (uint)w); S(20, (uint)(block ? body.Length : w * ElemBytes(dxgi))); S(28, (uint)mips);
            S(76, 32); S(80, 4); S(84, 0x30315844); S(108, 0x1000 | (mips > 1 ? 0x400008u : 0));
            S(128, dxgi); S(132, 3); S(136, 0); S(140, 1); S(144, 0);
            var o = new byte[148 + body.Length]; Buffer.BlockCopy(d, 0, o, 0, 148); Buffer.BlockCopy(body, 0, o, 148, body.Length); return o;
        }
    }

    public class TtpfStore
    {
        public const int CODEC_STORED = 0x00, CODEC_ZLIB = 0x20;
        public class Chunk { public long FileOff, FileLen, Pad, VStart, VLen; public int Codec; }
        public class Tex { public int Index, W, H, Mips, NonTail, Dimension, ArraySize, TileMode; public uint Dxgi; public ulong Hash; public long VStart; }

        readonly ISource src;
        public long VSize, EtpfOff;
        public List<Chunk> Chunks = new List<Chunk>();
        public List<Tex> Textures = new List<Tex>();
        readonly Dictionary<int, byte[]> cache = new Dictionary<int, byte[]>(); readonly LinkedList<int> lru = new LinkedList<int>(); long cached;
        readonly object gate = new object();

        public TtpfStore(ISource s) { src = s; Load(); }

        /// <summary>Vuelve a leer la tabla del archivo (tras guardarlo).</summary>
        public void Reload()
        {
            lock (gate) { Chunks.Clear(); Textures.Clear(); cache.Clear(); lru.Clear(); cached = 0; pending.Clear(); }
            Load();
        }

        void Load()
        {
            var s = src;
            var h = s.Read(0, 0x18);
            if (h.Length < 0x18 || h[0] != 'R' || h[1] != 'D' || h[2] != 'S' || h[3] != '5') throw new GtaException("No es un almacén de texturas RDS5.");
            int n = (int)Bin.U32(h, 4);
            VSize = Bin.U32(h, 8) | ((long)(Bin.U32(h, 12) & 0xFFFFFF) << 32);
            EtpfOff = (long)Bin.U32(h, 16) << 8;
            long tblEnd = 0x18 + (long)n * 8;
            if (EtpfOff != 0 && tblEnd > EtpfOff) { n -= 1; tblEnd = EtpfOff; }
            var t = s.Read(0x18, n * 8);
            (uint a, uint b) Ent(int i) => (Bin.U32(t, 8 * i), Bin.U32(t, 8 * i + 4));
            if (n >= 3 && Ent(n - 1) == (0u, 0u)) n--;
            long VAt(uint a, uint b) => (((long)(a >> 30)) | ((long)(b & 0xFFFFF) << 2)) << 12;
            for (int i = 0; i < n - 1; i++)
            {
                var (a, b) = Ent(i); var (a2, b2) = Ent(i + 1);
                long off = (long)(a & 0x3FFFFFF) << 8, end = (long)(a2 & 0x3FFFFFF) << 8, vs = VAt(a, b), ve = VAt(a2, b2);
                if (end < off || ve < vs) throw new GtaException("Tabla de bloques RDS5 dañada.");
                Chunks.Add(new Chunk { FileOff = off, FileLen = end - off, Pad = b >> 20, VStart = vs, VLen = ve - vs, Codec = (int)((a >> 24) & 0x3C) });
            }
            var eh = s.Read(EtpfOff, 16);
            if (eh.Length < 16 || eh[0] != 'E' || eh[1] != 'T' || eh[2] != 'P' || eh[3] != 'F') throw new GtaException("Falta el índice ETPF.");
            int tc = (int)Bin.U32(eh, 8);
            var d = s.Read(EtpfOff + 16, tc * 24);
            for (int i = 0; i < tc; i++)
            {
                int o = 16 * i; uint d0 = Bin.U32(d, o), d1 = Bin.U32(d, o + 4), d2 = Bin.U32(d, o + 8);
                Textures.Add(new Tex
                {
                    Index = i, Hash = Bin.U64(d, tc * 16 + 8 * i), W = (int)(d0 & 0x3FFF) + 1, H = (int)((d0 >> 14) & 0x3FFF) + 1,
                    Mips = (int)Math.Max(1, (d0 >> 28) + (d1 & 7)), NonTail = (int)(d1 & 7), Dimension = (int)((d1 >> 21) & 3),
                    Dxgi = (d1 & 0x3FF) >> 3, ArraySize = (int)((d1 >> 10) & 0x7FF) + 1, TileMode = (int)((d1 >> 24) & 0xF), VStart = (long)(d2 & 0x1FFFFF) << 12
                });
            }
        }

        public static string CodecName(int c) => c switch { 0 => "sin comprimir", 0x20 => "zlib", 0x04 => "BCPack BC1", 0x0C => "BCPack BC3", 0x10 => "BCPack BC4", 0x14 => "BCPack BC5", 0x18 => "BCPack BC6H", 0x1C => "BCPack BC7", _ => "códec " + c };

        // bloques modificados (sin guardar): índice -> contenido plano nuevo
        readonly Dictionary<int, byte[]> pending = new Dictionary<int, byte[]>();
        public bool Modified => pending.Count > 0;

        byte[] Plain(int ci)
        {
            lock (gate)
            {
                if (pending.TryGetValue(ci, out var pnd)) return pnd;
                if (cache.TryGetValue(ci, out var hit)) { lru.Remove(ci); lru.AddLast(ci); return hit; }
            }
            var c = Chunks[ci];
            byte[] outb;
            if (c.Codec == CODEC_ZLIB)
            {
                var raw = src.Read(c.FileOff, (int)(c.FileLen - c.Pad));
                using var ms = new MemoryStream(raw); using var z = new ZLibStream(ms, CompressionMode.Decompress); using var o = new MemoryStream((int)c.VLen);
                z.CopyTo(o); outb = o.ToArray();
            }
            else if (c.Codec == CODEC_STORED) outb = src.Read(c.FileOff, (int)c.VLen);
            else if (BcPack.FromCodec(c.Codec) is BcPack.Mode m && m != BcPack.Mode.Bc6h)
            {
                try { outb = BcPack.Decode(m, src.Read(c.FileOff, (int)c.FileLen), (int)c.VLen); }
                catch (GtaException e) { throw new GtaException("No se pudo descomprimir " + CodecName(c.Codec) + ": " + e.Message); }
            }
            else throw new GtaException("Esta textura está comprimida con " + CodecName(c.Codec) + ", un formato de Xbox que OpenVI todavía no descomprime.");
            lock (gate)
            {
                cache[ci] = outb; lru.AddLast(ci); cached += outb.Length;
                while (cached > (96L << 20) && lru.Count > 1) { int k = lru.First.Value; lru.RemoveFirst(); cached -= cache[k].Length; cache.Remove(k); }
            }
            return outb;
        }

        byte[] Gather(long a, long len)
        {
            var outb = new byte[len]; long pos = a, end = a + len, w = 0;
            while (pos < end)
            {
                int lo = 0, hi = Chunks.Count; while (lo < hi) { int m = (lo + hi) / 2; if (Chunks[m].VStart <= pos) lo = m + 1; else hi = m; }
                if (lo == 0) throw new GtaException("Rango virtual fuera del almacén.");
                var c = Chunks[lo - 1]; long cend = c.VStart + c.VLen;
                if (c.VLen == 0 || pos >= cend) throw new GtaException("Rango virtual sin datos.");
                long e = Math.Min(end, cend); var bytes = Plain(lo - 1);
                Buffer.BlockCopy(bytes, (int)(pos - c.VStart), outb, (int)w, (int)(e - pos)); w += e - pos; pos = e;
            }
            return outb;
        }

        // Escribe bytes en el espacio virtual (en memoria hasta Save)
        void Patch(long a, byte[] data)
        {
            long pos = a, end = a + data.Length, r = 0;
            while (pos < end)
            {
                int lo = 0, hi = Chunks.Count; while (lo < hi) { int m = (lo + hi) / 2; if (Chunks[m].VStart <= pos) lo = m + 1; else hi = m; }
                if (lo == 0) throw new GtaException("Rango virtual fuera del almacén.");
                int ci = lo - 1; var c = Chunks[ci]; long cend = c.VStart + c.VLen; if (pos >= cend) throw new GtaException("Rango virtual sin datos.");
                byte[] pl; lock (gate) { if (!pending.TryGetValue(ci, out pl)) { pl = (byte[])Plain(ci).Clone(); pending[ci] = pl; } }
                long e = Math.Min(end, cend);
                Buffer.BlockCopy(data, (int)r, pl, (int)(pos - c.VStart), (int)(e - pos)); r += e - pos; pos = e;
            }
        }

        static void ChunkGeom(Tex t, out string pat, out int elem, out bool block, out List<Gfx10.Place> lv, out int slices)
        {
            elem = Gfx10.ElemBytes(t.Dxgi); block = Gfx10.IsBlock(t.Dxgi);
            bool cube = t.TileMode >= 9 && t.TileMode <= 12; int tm = cube ? (t.TileMode == 9 ? 1 : -1) : t.TileMode; slices = Math.Max(1, t.ArraySize);
            if (elem == 0 || tm < 0 || tm > 3) throw new GtaException("Esta textura no se puede reemplazar (disposición no soportada).");
            pat = Gfx10.Pattern(elem, block, tm) ?? throw new GtaException("Formato no soportado.");
            lv = Gfx10.MipChain(pat, elem, block ? 4 : 1, tm, t.W, t.H, t.Mips, t.NonTail, out _, block) ?? throw new GtaException("Disposición de mips no soportada.");
        }

        public void ReplaceTexture(Tex t, byte[] rgba)
        {
            var fmt = Gfx10.Decoder(t.Dxgi);
            if (fmt == null || !TexEncode.CanEncode(fmt)) throw new GtaException("Todavía no se puede codificar el formato " + Gfx10.FmtName(t.Dxgi) + ".");
            ChunkGeom(t, out var pat, out int elem, out _, out var lv, out int slices);
            byte[] cur = rgba; int cw = t.W, ch = t.H;
            for (int l = 0; l < Math.Min(t.Mips, lv.Count); l++)
            {
                if (l > 0) cur = TexEncode.Half(cur, cw, ch, out cw, out ch);
                var p = lv[l]; var enc = TexEncode.Encode(fmt, cur, cw, ch);
                long at = t.VStart + p.Off * slices;
                var tiled = Gather(at, p.Len);
                Gfx10.Retile(tiled, 0, p, pat, elem, enc);
                Patch(at, tiled);
            }
        }

        /// <summary>Escribe el almacén con los bloques modificados (comprimidos con zlib).</summary>
        public void Save(Stream o)
        {
            var h = src.Read(0, 0x18); int n = (int)Bin.U32(h, 4);
            var table = src.Read(0x18, n * 8);
            long first = Chunks[0].FileOff, lastEnd = Chunks[^1].FileOff + Chunks[^1].FileLen;
            bool etpfFirst = EtpfOff < first;
            if (!etpfFirst && EtpfOff < lastEnd) throw new GtaException("Estructura RDS5 inesperada: el índice está entre los datos.");
            var head = src.Read(0, (int)first);
            long pos = first; var newOff = new long[Chunks.Count + 1]; var bodies = new List<(byte[] data, int codec, int pad, int ci)>();
            for (int ci = 0; ci < Chunks.Count; ci++)
            {
                newOff[ci] = pos;
                if (pending.TryGetValue(ci, out var pl))
                {
                    var z = new MemoryStream(); using (var zz = new ZLibStream(z, CompressionLevel.SmallestSize, true)) zz.Write(pl);
                    var d = z.ToArray(); int total = (d.Length + 255) / 256 * 256; Array.Resize(ref d, total);
                    bodies.Add((d, CODEC_ZLIB, total - (int)z.Length, ci)); pos += total;
                }
                else { bodies.Add((null, -1, 0, ci)); pos += Chunks[ci].FileLen; }
            }
            newOff[Chunks.Count] = pos;
            long newEtpf = etpfFirst ? EtpfOff : pos + (EtpfOff - lastEnd);
            // tabla
            for (int i = 0; i <= Chunks.Count; i++)
            {
                uint a = Bin.U32(table, 8 * i), b = Bin.U32(table, 8 * i + 4);
                a = (a & ~0x3FFFFFFu) | (uint)(newOff[i] >> 8);
                if (i < Chunks.Count && bodies[i].codec >= 0) { a = (a & ~(0x3Cu << 24)) | ((uint)bodies[i].codec << 24); b = (b & 0xFFFFF) | ((uint)bodies[i].pad << 20); }
                Bin.W32(table, 8 * i, a); Bin.W32(table, 8 * i + 4, b);
            }
            Array.Copy(table, 0, head, 0x18, Math.Min(table.Length, head.Length - 0x18));
            Bin.W32(head, 16, (Bin.U32(head, 16) & 0) | (uint)(newEtpf >> 8));
            o.Write(head);
            foreach (var (data, codec, pad, ci) in bodies)
            {
                if (data != null) o.Write(data);
                else for (long q = 0; q < Chunks[ci].FileLen;) { int k = (int)Math.Min(1 << 22, Chunks[ci].FileLen - q); o.Write(src.Read(Chunks[ci].FileOff + q, k)); q += k; }
            }
            for (long q = lastEnd; q < src.Length;) { int k = (int)Math.Min(1 << 22, src.Length - q); o.Write(src.Read(q, k)); q += k; }
        }

        public byte[] LevelElements(Tex t, int level, out int ew, out int eh, out int elem)
        {
            elem = Gfx10.ElemBytes(t.Dxgi); bool block = Gfx10.IsBlock(t.Dxgi);
            if (elem == 0) throw new GtaException("Formato DXGI " + t.Dxgi + " no soportado.");
            bool cube = t.TileMode >= 9 && t.TileMode <= 12;
            int tm = cube ? (t.TileMode == 9 ? 1 : -1) : t.TileMode, slices = Math.Max(1, t.ArraySize);
            if (tm < 0 || tm > 3) throw new GtaException(cube ? "Mapa cúbico con disposición " + t.TileMode + ": todavía sin vista previa (puedes exportarlo a DDS)." : "Modo de mosaico " + t.TileMode + " no soportado.");
            var pat = Gfx10.Pattern(elem, block, tm) ?? throw new GtaException("Formato DXGI " + t.Dxgi + " no soportado.");
            var lv = Gfx10.MipChain(pat, elem, block ? 4 : 1, tm, t.W, t.H, t.Mips, t.NonTail, out _, block) ?? throw new GtaException("Disposición de mips no soportada.");
            var p = lv[Math.Min(level, lv.Count - 1)];
            long off = p.Off * slices; // capa / cara 0
            var tiled = Gather(t.VStart + off, p.Len);
            ew = p.W; eh = p.H;
            return Gfx10.Detile(tiled, p, pat, elem);
        }

        public static int CubeBase = 1;
        public TexItem Item(Tex t, Func<ulong, string> namer)
        {
            var dec = Gfx10.Decoder(t.Dxgi);
            var it = new TexItem
            {
                Index = t.Index, Name = namer?.Invoke(t.Hash) ?? t.Hash.ToString("x16"), W = t.W, H = t.H, Levels = t.Mips, Dxgi = t.Dxgi,
                Fmt = Gfx10.FmtName(t.Dxgi), Gen = "GTA VI (TTPF)" + (t.TileMode >= 9 && t.TileMode <= 12 ? ", mapa cúbico (cara 1 de 6)" : "") + (t.ArraySize > 1 && !(t.TileMode >= 9 && t.TileMode <= 12) ? ", " + t.ArraySize + " capas (se muestra la 1)" : "")
            };
            it.Decode = lvl =>
            {
                if (dec == null) throw new GtaException("El formato " + it.Fmt + " no tiene vista previa (puedes exportarlo a DDS).");
                var blocks = LevelElements(t, lvl, out int ew, out int eh, out _);
                int w = Math.Max(1, t.W >> lvl), h = Math.Max(1, t.H >> lvl);
                return (Bc.Decode(dec, blocks, 0, w, h), w, h);
            };
            it.Dds = () => { var b = LevelElements(t, 0, out _, out _, out _); return Gfx10.DdsDx10(b, t.W, t.H, t.Dxgi); };
            if (dec != null && TexEncode.CanEncode(dec)) it.Replace = rgba => { ReplaceTexture(t, rgba); return null; };
            it.Store = this;
            return it;
        }

        public List<TexItem> Items(Func<ulong, string> namer) => Textures.Select(t => Item(t, namer)).ToList();
    }

    // Diccionarios de texturas .ztd de GTA VI (recurso dentro de un RPF9)
    public static class Ztd
    {
        public static List<TexItem> Parse(byte[] d, long virt)
        {
            int V(ulong p) { if (p < 0x50000000 || p >= 0x50000000 + (ulong)virt) throw new GtaException("Puntero fuera del bloque virtual."); return (int)(p - 0x50000000); }
            int n = Bin.U16(d, 0x38); var list = new List<TexItem>();
            if (n == 0) return list;
            int texs = V(Bin.U64(d, 0x30));
            for (int i = 0; i < n; i++)
            {
                int t = V(Bin.U64(d, texs + 8 * i));
                int w = Bin.U16(d, t + 0x38), h = Bin.U16(d, t + 0x3A); uint dxgi = d[t + 0x3F];
                int elems = (int)Bin.U32(d, t + 8), eb = Gfx10.ElemBytes(dxgi); if (eb == 0) eb = 16;
                ulong data = Bin.U64(d, t + 0x18); if (data < 0x60000000) continue;
                long at = virt + (long)(data - 0x60000000); long size = (long)elems * eb;
                ulong np = Bin.U64(d, t + 0x30);
                string name = np == 0 ? "" : Bin.CString(d, V(np) + 8);
                if (name == "") name = "0x" + Bin.U32(d, V(Bin.U64(d, 0x20)) + 4 * i).ToString("x8");
                int depth = Math.Max(1, (int)Bin.U16(d, t + 0x3C)), levels = Math.Max(1, d[t + 0x42] & 0x1F), tile = d[t + 0x40];
                if (at + size > d.Length) continue;
                var dec = Gfx10.Decoder(dxgi);
                var it = new TexItem { Index = i, Name = name, W = w, H = h, Levels = levels, Dxgi = dxgi, Fmt = Gfx10.FmtName(dxgi), Gen = "GTA VI (.ztd)" + (depth > 1 ? ", " + depth + " capas (se muestra la 1)" : "") };
                byte[] Level(int lvl, out int ew, out int eh)
                {
                    bool block = Gfx10.IsBlock(dxgi); int elem = Gfx10.ElemBytes(dxgi);
                    if (tile != 5) throw new GtaException("Modo de mosaico " + tile + " no soportado.");
                    var pat = Gfx10.Pattern(elem, block, 1) ?? throw new GtaException("Formato DXGI " + dxgi + " no soportado.");
                    var lv = Gfx10.MipChain(pat, elem, block ? 4 : 1, 1, w, h, levels, 0, out long total, block) ?? throw new GtaException("Disposición de mips no soportada.");
                    var p = lv[Math.Min(lvl, lv.Count - 1)];
                    ew = p.W; eh = p.H;
                    long o = p.Off * depth; if (o + p.Len > size) o = p.Off;
                    return Gfx10.Detile(d.AsSpan((int)(at + o), (int)p.Len).ToArray(), p, pat, elem);
                }
                it.Decode = lvl =>
                {
                    if (dec == null) throw new GtaException("El formato " + it.Fmt + " no tiene vista previa (puedes exportarlo a DDS).");
                    var b = Level(lvl, out _, out _); int ww = Math.Max(1, w >> lvl), hh = Math.Max(1, h >> lvl);
                    return (Bc.Decode(dec, b, 0, ww, hh), ww, hh);
                };
                it.Dds = () => Gfx10.DdsDx10(Level(0, out _, out _), w, h, dxgi);
                string encFmt = dec;
                if (encFmt != null && TexEncode.CanEncode(encFmt) && tile == 5)
                {
                    long atc = at;
                    it.Replace = rgba =>
                    {
                        bool block = Gfx10.IsBlock(dxgi); int elem = Gfx10.ElemBytes(dxgi);
                        var pat = Gfx10.Pattern(elem, block, 1); var lv = Gfx10.MipChain(pat, elem, block ? 4 : 1, 1, w, h, levels, 0, out _, block);
                        byte[] cur = rgba; int cw = w, ch = h;
                        for (int l = 0; l < Math.Min(levels, lv.Count); l++)
                        {
                            if (l > 0) cur = TexEncode.Half(cur, cw, ch, out cw, out ch);
                            var p = lv[l]; var enc = TexEncode.Encode(encFmt, cur, cw, ch);
                            if (enc.Length < (long)p.W * p.H * elem) throw new GtaException("Tamaño de nivel inesperado al codificar.");
                            long o = p.Off * depth; if (o + p.Len > size) o = p.Off;
                            Gfx10.Retile(d, (int)(atc + o), p, pat, elem, enc);
                        }
                        return d;
                    };
                }
                list.Add(it);
            }
            return list;
        }
    }
}
