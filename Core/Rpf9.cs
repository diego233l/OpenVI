using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace OpenVI.Core
{
    // RPF9 de GTA VI. Port a C# de la librería rpf9 (c) 2026 nineforge0, licencia MIT.
    // No contiene claves: se extraen del ejecutable del propio usuario.
    public class Rpf9Keys
    {
        public List<byte[]> Sets = new List<byte[]>();
        public List<byte[]> Keys = new List<byte[]>(), EncKeys = new List<byte[]>();
        public int TocSet, EncSet = -1;
        public string Source = "";

        const int BLOB = 0x10f4;
        static readonly byte[] KEY_MAGIC = { 0x8e, 0x9b, 0x3b, 0x4e }, ENC_MAGIC = { 0x5d, 0xce, 0x18, 0x27 };

        static bool IsPerm(byte[] b, int o, int[] seen, ref int gen)
        {
            gen++;
            for (int i = 0; i < 256; i++) { int v = b[o + i]; if (seen[v] == gen) return false; seen[v] = gen; }
            return true;
        }

        static List<byte[]> FindBlobs(byte[] b, byte[] magic)
        {
            var list = new List<byte[]>(); var seen = new int[256]; int gen = 0;
            for (int o = 0; o + BLOB <= b.Length; o += 16)
            {
                if (b[o] != magic[0] || b[o + 1] != magic[1] || b[o + 2] != magic[2] || b[o + 3] != magic[3]) continue;
                bool ok = true;
                for (int t = 0; t < 16 && ok; t++) ok = IsPerm(b, o + 4 + 0xf0 + t * 256, seen, ref gen);
                if (ok) list.Add(b.AsSpan(o, BLOB).ToArray());
            }
            return list;
        }

        static List<byte[]> FindTableSets(byte[] b)
        {
            var list = new List<byte[]>(); var seen = new int[256]; int gen = 0;
            for (int o = 0; o + 0x5000 <= b.Length; o += 16)
            {
                if (!IsPerm(b, o, seen, ref gen)) continue;
                int n = 1;
                while (n < 16 && IsPerm(b, o + n * 256, seen, ref gen)) n++;
                if (n == 16 && !IsPerm(b, o + 16 * 256, seen, ref gen)) { list.Add(b.AsSpan(o, 0x5000).ToArray()); o += 0x5000 - 16; }
            }
            return list;
        }

        public static Rpf9Keys FromExecutable(byte[] exe, string source)
        {
            var k = new Rpf9Keys { Keys = FindBlobs(exe, KEY_MAGIC), EncKeys = FindBlobs(exe, ENC_MAGIC), Sets = FindTableSets(exe), Source = source };
            if (k.Keys.Count < Rpf9.KEY_IDS.Length || k.Sets.Count == 0)
                throw new GtaException("No he encontrado las claves de RPF9 en ese ejecutable (claves: " + k.Keys.Count + ", tablas: " + k.Sets.Count +
                    "). Tiene que ser el ejecutable de GTA VI de la misma versión que tus archivos.");
            k.Keys = k.Keys.Take(Rpf9.KEY_IDS.Length).ToList();
            k.EncKeys = k.EncKeys.Take(Rpf9.ENC_IDS.Length).ToList();
            return k;
        }

        public void Save(string path)
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
            using var w = new BinaryWriter(File.Create(path));
            w.Write(0x4B395652); w.Write(TocSet); w.Write(EncSet); w.Write(Source);
            foreach (var l in new[] { Sets, Keys, EncKeys }) { w.Write(l.Count); foreach (var b in l) { w.Write(b.Length); w.Write(b); } }
        }

        public static Rpf9Keys Load(string path)
        {
            try
            {
                using var r = new BinaryReader(File.OpenRead(path));
                if (r.ReadInt32() != 0x4B395652) return null;
                var k = new Rpf9Keys { TocSet = r.ReadInt32(), EncSet = r.ReadInt32(), Source = r.ReadString() };
                foreach (var l in new[] { k.Sets, k.Keys, k.EncKeys }) { int n = r.ReadInt32(); for (int i = 0; i < n; i++) l.Add(r.ReadBytes(r.ReadInt32())); }
                return k.Keys.Count > 0 && k.Sets.Count > 0 ? k : null;
            }
            catch (Exception) { return null; }
        }
    }

    public static partial class Rpf9
    {
        public const uint MAGIC = 0x52504639;
        public static readonly uint[] KEY_IDS = { 0x00000001, 0x10000015, 0x10000016, 0x10000017, 0x10000018, 0x10000019, 0x1000001a, 0x10000001, 0x10000002 };
        public static readonly uint[] ENC_IDS = { 0x10000029, 0x1000002a, 0x1000002b, 0x1000002c, 0x1000002d, 0x1000002e, 0x1000002f, 0x10000030 };
        static readonly byte[] TOC_IV_KEY4 = { 0xfa, 0x0e, 0xd6, 0x53, 0x4c, 0xad, 0x7a, 0xc1, 0x0e, 0xc6, 0x5f, 0xba, 0xae, 0xd6, 0x01, 0xd6 };
        static readonly byte[] TOC_IV_KEY1 = { 0x27, 0xb3, 0xa6, 0xd5, 0x3f, 0x7d, 0xd6, 0xb1, 0x55, 0x24, 0xd8, 0x31, 0x8a, 0x33, 0x75, 0x82 };
        static readonly string[] TYPE_EXT = { "rpf", "zmf", "zdr", "zft", "zdd", "ztd", "zbn", "zbd", "zpd", "zbs", "zsd", "zmt", "zsc", "zcs", "zdatb", "zbdr", "zbdd", "zbft", "zvert" };

        public static Rpf9Keys Keys;
        public static event Action KeysChanged;
        public static void NotifyKeysChanged() => KeysChanged?.Invoke();

        // ---- Cifrado de la tabla de contenidos (CBC) ----
        sealed class TocCipher
        {
            readonly uint[] T = new uint[16 * 256], rk = new uint[60]; readonly byte[] S, fin = new byte[0x1000];
            public TocCipher(byte[] tables, byte[] blob)
            {
                S = tables;
                for (int i = 0; i < T.Length; i++) T[i] = Bin.U32(tables, 0x1000 + i * 4);
                for (int i = 0; i < 60; i++) rk[i] = Bin.U32(blob, 4 + i * 4);
                Buffer.BlockCopy(blob, 4 + 0xf0, fin, 0, 0x1000);
            }
            uint t(int n, uint v) => T[n * 256 + (int)v];
            void Dec(byte[] i, byte[] o)
            {
                uint w5 = (((uint)S[i[0]] << 24) | ((uint)S[256 + i[1]] << 16) | ((uint)S[512 + i[2]] << 8) | S[768 + i[3]]) ^ rk[0];
                uint w6 = (((uint)S[1024 + i[4]] << 24) | ((uint)S[1280 + i[5]] << 16) | ((uint)S[1536 + i[6]] << 8) | S[1792 + i[7]]) ^ rk[1];
                uint w13 = (((uint)S[2048 + i[8]] << 24) | ((uint)S[2304 + i[9]] << 16) | ((uint)S[2560 + i[10]] << 8) | S[2816 + i[11]]) ^ rk[2];
                uint w4 = (((uint)S[3072 + i[12]] << 24) | ((uint)S[3328 + i[13]] << 16) | ((uint)S[3584 + i[14]] << 8) | S[3840 + i[15]]) ^ rk[3];
                int k = 5, round = 0; uint w7, w9, w8, w10, b1, b2, b3;
                for (; ; )
                {
                    w7 = t(10, (w13 >> 8) & 255) ^ t(13, (w4 >> 16) & 255) ^ t(0, w5 >> 24) ^ t(7, w6 & 255) ^ rk[k - 1];
                    w9 = t(1, (w5 >> 16) & 255) ^ t(14, (w4 >> 8) & 255) ^ t(4, w6 >> 24) ^ t(11, w13 & 255) ^ rk[k];
                    w8 = t(5, (w6 >> 16) & 255) ^ t(2, (w5 >> 8) & 255) ^ t(8, w13 >> 24) ^ t(15, w4 & 255) ^ rk[k + 1];
                    w10 = t(9, (w13 >> 16) & 255) ^ t(6, (w6 >> 8) & 255) ^ t(12, w4 >> 24) ^ t(3, w5 & 255) ^ rk[k + 2];
                    b1 = (w7 >> 16) & 255; b2 = (w10 >> 8) & 255; b3 = (w9 >> 16) & 255;
                    if (round == 12) break;
                    round += 2;
                    w5 = t(10, (w8 >> 8) & 255) ^ t(13, (w10 >> 16) & 255) ^ t(0, w7 >> 24) ^ t(7, w9 & 255) ^ rk[k + 3];
                    w6 = t(1, b1) ^ t(14, b2) ^ t(4, w9 >> 24) ^ t(11, w8 & 255) ^ rk[k + 4];
                    w13 = t(2, (w7 >> 8) & 255) ^ t(5, b3) ^ t(8, w8 >> 24) ^ t(15, w10 & 255) ^ rk[k + 5];
                    w4 = t(6, (w9 >> 8) & 255) ^ t(9, (w8 >> 16) & 255) ^ t(12, w10 >> 24) ^ t(3, w7 & 255) ^ rk[k + 6];
                    k += 8;
                }
                uint[] idx = { w7 >> 24, (w10 >> 16) & 255, (w8 >> 8) & 255, w9 & 255, w9 >> 24, b1, b2, w8 & 255,
                    w8 >> 24, b3, (w7 >> 8) & 255, w10 & 255, w10 >> 24, (w8 >> 16) & 255, (w9 >> 8) & 255, w7 & 255 };
                for (int x = 0; x < 16; x++) o[x] = fin[x * 256 + (int)idx[x]];
            }
            public void DecryptCbc(byte[] d, int start, int end, byte[] iv)
            {
                var prev = (byte[])iv.Clone(); var cur = new byte[16]; var pl = new byte[16];
                for (int o = start; o + 16 <= end; o += 16)
                {
                    Buffer.BlockCopy(d, o, cur, 0, 16); Dec(cur, pl);
                    for (int i = 0; i < 16; i++) d[o + i] = (byte)(pl[i] ^ prev[i]);
                    Buffer.BlockCopy(cur, 0, prev, 0, 16);
                }
            }
        }

        // ---- Cifrado de archivos (CTR por franjas) ----
        sealed class FileCipher
        {
            readonly uint[] T = new uint[16 * 256], rk = new uint[60]; readonly byte[] tb, fin = new byte[0x1000];
            public FileCipher(byte[] tables, byte[] blob)
            {
                tb = tables;
                for (int i = 0; i < T.Length; i++) T[i] = Bin.U32(tables, 0x1000 + i * 4);
                for (int i = 0; i < 60; i++) rk[i] = Bin.U32(blob, 4 + i * 4);
                Buffer.BlockCopy(blob, 4 + 0xf0, fin, 0, 0x1000);
            }
            void Enc(byte[] inp, byte[] outp)
            {
                var s = new uint[4]; var n = new uint[4];
                for (int w = 0; w < 4; w++)
                    s[w] = (((uint)tb[(4 * w) * 256 + inp[4 * w]] << 24) | ((uint)tb[(4 * w + 1) * 256 + inp[4 * w + 1]] << 16) |
                        ((uint)tb[(4 * w + 2) * 256 + inp[4 * w + 2]] << 8) | tb[(4 * w + 3) * 256 + inp[4 * w + 3]]) ^ rk[w];
                int k = 4;
                for (int r0 = 0; r0 < 13; r0++)
                {
                    for (int c = 0; c < 4; c++)
                    {
                        uint acc = rk[k + c];
                        for (int r = 0; r < 4; r++) acc ^= T[((4 * c + 5 * r) % 16) * 256 + (int)((s[(c + r) % 4] >> (24 - 8 * r)) & 255)];
                        n[c] = acc;
                    }
                    Array.Copy(n, s, 4); k += 4;
                }
                for (int i = 0; i < 16; i++) { int c = i >> 2, r = i & 3; outp[i] = fin[i * 256 + (int)((s[(c + r) % 4] >> (24 - 8 * r)) & 255)]; }
            }
            public void CtrStripes(byte[] d, int start, byte[] iv, ulong[] st)
            {
                long len = d.Length - start;
                var ks = new byte[16]; var ctr = new byte[16];
                foreach (var (a, b) in Stripes(len, (long)st[0], (long)st[1], (long)st[2], (long)st[3]))
                {
                    long pos = a;
                    while (pos < b)
                    {
                        Buffer.BlockCopy(iv, 0, ctr, 0, 16); ulong add = (ulong)(pos / 16); int carry = 0;
                        for (int i = 15; i >= 0 && (add > 0 || carry > 0); i--) { int v = ctr[i] + (int)(add & 255) + carry; ctr[i] = (byte)v; carry = v >> 8; add >>= 8; }
                        Enc(ctr, ks);
                        long end = Math.Min(b, (pos / 16 + 1) * 16);
                        for (long p = pos; p < end; p++) d[start + p] ^= ks[p % 16];
                        pos = end;
                    }
                }
            }
        }

        static List<(long, long)> Stripes(long len, long head, long enc, long skip, long tail)
        {
            head = Math.Min(head, len); long se = Math.Max(len - Math.Min(tail, len), head); var o = new List<(long, long)>();
            if (head > 0) o.Add((0, head));
            long pos = head;
            while (enc > 0 && pos < se) { o.Add((pos, Math.Min(pos + enc, se))); pos += enc + skip; }
            if (se < len) o.Add((se, len));
            return o;
        }

        // ---- Cabecera y TOC ----
        class Header
        {
            public uint PayloadStart, Split, TrailerSize, GenWord, ChunkDataLen, EntryCount, DigestLen;
            public int Columns, TrailerColumns, IndexWidth, SectionFlags, Crypt;
        }
        static Header ReadHeader(byte[] h) => new Header
        {
            PayloadStart = Bin.U32(h, 4), Split = Bin.U32(h, 8), TrailerSize = Bin.U32(h, 12), GenWord = Bin.U32(h, 0x18), ChunkDataLen = Bin.U32(h, 0x1c),
            Columns = Bin.U16(h, 0x20), TrailerColumns = Bin.U16(h, 0x22), EntryCount = Bin.U32(h, 0x24), IndexWidth = h[0x2c], SectionFlags = h[0x2d], Crypt = h[0x2e], DigestLen = Bin.U32(h, 0x30)
        };

        static int KeyIndex(uint id) => Array.IndexOf(KEY_IDS, id == 3 ? 1u : id);

        static bool DecryptStreams(byte[] plain, Header H, byte[] tables)
        {
            if (H.Crypt == 0) return true;
            int sel = H.Crypt >> 1; uint kid; byte[] iv;
            if (sel == 4) { kid = 0x10000001; iv = TOC_IV_KEY4; } else if (sel == 1) { kid = 1; iv = TOC_IV_KEY1; } else return false;
            int ki = KeyIndex(kid); if (ki < 0 || ki >= Keys.Keys.Count) return false;
            var c1 = new TocCipher(tables, Keys.Keys[ki]);
            int dirLen = (int)(H.GenWord >> 16), aEnd = 0x40 + (int)Bin.Align(dirLen * 8, 16), bEnd = aEnd + (int)H.ChunkDataLen, abEnd = bEnd - (int)H.DigestLen, tocEnd = (int)H.Split;
            if (aEnd > tocEnd || abEnd > tocEnd || tocEnd > plain.Length || abEnd < 0x40) return false;
            c1.DecryptCbc(plain, 0x40, abEnd, iv);
            for (int i = 0; i < dirLen; i++)
            {
                int o = 0x40 + i * 8;
                if (Bin.U16(plain, o) != 1) continue;
                int at = aEnd + (int)Bin.U32(plain, o + 4);
                if (at + 22 > plain.Length) return false;
                uint key = Bin.U32(plain, at); int alg = Bin.U16(plain, at + 4); var civ = plain.AsSpan(at + 6, 16).ToArray();
                if (alg != 0x10) continue;
                int rk = KeyIndex(key); if (rk < 0 || rk >= Keys.Keys.Count) return false;
                var c2 = new TocCipher(tables, Keys.Keys[rk]);
                if (abEnd < tocEnd) c2.DecryptCbc(plain, abEnd, tocEnd, civ);
                if (tocEnd < plain.Length) c2.DecryptCbc(plain, tocEnd, plain.Length, civ);
                break;
            }
            return true;
        }

        class Chunk { public int Stored, Pad, Size, Codec; }
        class Cipher { public uint Key; public byte[] Iv; public ulong[] Stripes; }
        class Entry
        {
            public int Index, Lead; public long Offset, Size, Decoded, Virt; public int Type = -1; public bool Deflate;
            public List<Chunk> Chunks = new List<Chunk>(); public Cipher Cipher; public uint? Hash; public ulong? Hash64;
        }

        static readonly (uint lo, uint hi) LOC = (0xf2c50989, 0x33f70dfa), RSC = (0x232d1b4b, 0xba180afb), ALT = (0x829995bc, 0x4eaa16dd),
            NAME64 = (0xce74f11f, 0x73bcb72d), NAME32 = (0x45d35fb5, 0xb7076b62), CHUNKS = (0x5d4884c5, 0xe0c12d7a), CIPHER = (0x58a789fb, 0x286030a3);

        static Chunk ChunkDesc(uint lo, uint hi, int fmt)
        {
            uint top = hi >> 24;
            switch (fmt)
            {
                case 2: { uint pad = (hi >> 26) & 0xf, total = ((lo >> 28) | (hi << 4)) & 0xffffff0; return new Chunk { Stored = (int)(total - pad), Pad = (int)pad, Size = (int)((lo & 0xffffff) << 4), Codec = (int)(top >> 6) }; }
                case 3: return new Chunk { Stored = (int)(0x10000 - ((lo >> 16) & 0xffff)), Pad = (int)((lo >> 16) & 0xf), Size = (int)(0x10000 - (lo & 0xffff)), Codec = (int)((top >> 4) & 3) };
                case 4: { uint pad = (hi >> 20) & 0xf, total = ((lo >> 24) | (hi << 8)) & 0xffffff0; return new Chunk { Stored = (int)(total - pad), Pad = (int)pad, Size = (int)(lo & 0xfffffff), Codec = (int)(top & 3) }; }
            }
            throw new GtaException("Tabla de bloques desconocida");
        }

        static List<Entry> ParseColumns(byte[] p, Header H, long archiveLen)
        {
            int ncol = H.Columns, ntr = H.TrailerColumns, w = H.IndexWidth; long count = H.EntryCount;
            if (ncol == 0 || ntr > ncol || !(w == 1 || w == 2 || w == 4) || (H.SectionFlags & 1) == 0) return null;
            int tocEnd = (int)H.Split; if (tocEnd > p.Length) return null;
            long aEnd = 0x40 + Bin.Align((H.GenWord >> 16) * 8, 16), desc = Bin.Align(aEnd + H.ChunkDataLen, 16);
            long idx = Bin.Align(desc + ncol * 24, w), data = Bin.Align(idx + (ncol - ntr) * count * w, 8);
            if (desc + ncol * 24 > tocEnd || idx > tocEnd || data > tocEnd) return null;
            var cols = new List<(uint lo, uint hi, uint count, uint offset, int stride)>();
            for (int j = 0; j < ncol; j++)
            {
                int o = (int)desc + j * 24; int stride = Bin.U16(p, o + 16); if (stride == 0) return null;
                cols.Add((Bin.U32(p, o), Bin.U32(p, o + 4), Bin.U32(p, o + 8), Bin.U32(p, o + 12), stride));
            }
            int nmain = ncol - ntr; long nul = w == 4 ? 0xffffffffL : (1L << (8 * w)) - 1;
            int Find((uint lo, uint hi) id) => cols.FindIndex(c => c.lo == id.lo && c.hi == id.hi);
            long Rd(long at) => w == 1 ? p[at] : w == 2 ? Bin.U16(p, (int)at) : Bin.U32(p, (int)at);
            int Addr(long e, int j)
            {
                if (j < 0 || j >= nmain) return -1;
                long o = idx + (e * nmain + j) * w; if (o + w > p.Length) return -1;
                long i = Rd(o); if (i == nul || i >= cols[j].count) return -1;
                long at = data + cols[j].offset + i * cols[j].stride;
                return at + cols[j].stride <= tocEnd ? (int)at : -1;
            }
            int loc = Find(LOC), rsc = Find(RSC), alt = Find(ALT);
            if (loc < 0 && rsc < 0 && alt < 0) return null;
            int n32 = Find(NAME32), n64 = Find(NAME64), ch = Find(CHUNKS), ci = Find(CIPHER);
            var list = new List<Entry>();
            for (int index = 0; index < count; index++)
            {
                int col = -1, at = -1;
                foreach (var c in new[] { rsc, loc, alt }) { if (c < 0) continue; int a = Addr(index, c); if (a >= 0) { col = c; at = a; break; } }
                if (at < 0) continue;
                Entry e;
                if (col == rsc)
                {
                    long virt = Bin.U32(p, at) & 0x7ffffff0;
                    e = new Entry { Virt = virt, Offset = (long)Bin.U32(p, at + 12) * 16, Size = (long)Bin.U32(p, at + 8) * 16, Decoded = (Bin.U32(p, at + 4) & 0xfffffff0) + virt,
                        Type = p[at + 16] != 0xff ? p[at + 16] : -1, Deflate = p[at + 17] != 0, Lead = 16 };
                }
                else if (col == alt)
                {
                    e = new Entry { Offset = (long)Bin.U32(p, at + 4) * 16, Size = (long)Bin.U32(p, at) * 16, Decoded = (long)(Bin.U64(p, at + 8) & 0xffffffffffff),
                        Type = p[at + 14] != 0xff ? p[at + 14] : -1, Deflate = p[at + 15] != 0 };
                }
                else
                {
                    ulong locq = Bin.U64(p, at), su = Bin.U64(p, at + 8) & 0xffffffffff; ulong units = locq & 0xffffffffff;
                    if (units == 0 || su == 0) continue;
                    int ty = (int)((locq >> 40) & 0xff);
                    e = new Entry { Offset = (long)units * 16, Size = (long)su * 16, Decoded = (long)(Bin.U64(p, at + 16) & 0x000fffffffffffff),
                        Type = ty != 0xff ? ty : -1, Deflate = ((locq >> 48) & 0xff) != 0 };
                }
                if (e.Size == 0 || e.Offset < 0x40 || e.Offset + e.Size > archiveLen) continue;
                e.Index = index;
                if (ch >= 0)
                {
                    int v = Addr(index, ch);
                    if (v >= 0)
                    {
                        int table = v + (int)Bin.U32(p, v), cnt = Bin.U16(p, v + 4), fmt = p[v + 7];
                        if (table + cnt * 8 <= p.Length)
                            try { for (int k = 0; k < cnt; k++) e.Chunks.Add(ChunkDesc(Bin.U32(p, table + k * 8), Bin.U32(p, table + k * 8 + 4), fmt)); }
                            catch (GtaException) { e.Chunks.Clear(); }
                    }
                }
                if (ci >= 0)
                {
                    int v = Addr(index, ci);
                    if (v >= 0 && Bin.U16(p, v + 4) == 0x11)
                        e.Cipher = new Cipher { Key = Bin.U32(p, v), Iv = p.AsSpan(v + 6, 16).ToArray(), Stripes = Enumerable.Range(0, 4).Select(i => Bin.U64(p, v + 0x18 + i * 8)).ToArray() };
                }
                if (n32 >= 0) { int a = Addr(index, n32); if (a >= 0 && Bin.U32(p, a) != 0) e.Hash = Bin.U32(p, a); }
                if (n64 >= 0) { int a = Addr(index, n64); if (a >= 0 && Bin.U64(p, a) != 0) e.Hash64 = Bin.U64(p, a); }
                list.Add(e);
            }
            return list;
        }

        // ---- Lectura de entradas ----
        static byte[] DecodeChunks(Entry e, byte[] raw)
        {
            int total = e.Chunks.Sum(c => c.Stored + c.Pad), pos = raw.Length - total;
            if (pos < 0) throw new GtaException("Tabla de bloques mayor que la entrada");
            using var outm = new MemoryStream();
            foreach (var c in e.Chunks)
            {
                byte[] d;
                if (c.Codec == 0) d = raw.AsSpan(pos, c.Stored).ToArray();
                else if (c.Codec == 3) d = Inflate.Zlib(raw, pos, out _);
                else throw new GtaException("Esta entrada usa un compresor que todavía no está soportado.");
                if (d.Length != c.Size) throw new GtaException("Un bloque se descomprimió a otro tamaño");
                outm.Write(d, 0, d.Length); pos += c.Stored + c.Pad;
            }
            return outm.ToArray();
        }

        static byte[] DecodeEntry(Entry e, byte[] raw)
        {
            if (e.Chunks.Count > 0) return DecodeChunks(e, raw);
            if (Inflate.ZlibHead(raw, e.Lead)) return Inflate.ZlibChain(raw, e.Lead);
            if (e.Deflate) return Inflate.Raw(raw, e.Lead);
            long len = e.Decoded > 0 && Bin.Align(e.Decoded, 16) == e.Size ? e.Decoded : e.Size;
            return raw.AsSpan(e.Lead, (int)Math.Min(len, raw.Length - e.Lead)).ToArray();
        }

        static byte[] ReadEntry(Entry e, byte[] stored)
        {
            if (e.Cipher == null) return DecodeEntry(e, stored);
            var K = Keys;
            if (K == null || K.EncKeys.Count == 0) throw new GtaException("Faltan las claves de archivos del ejecutable.", true);
            int chunked = e.Chunks.Sum(c => c.Stored + c.Pad), pos = e.Chunks.Count > 0 ? stored.Length - chunked : 0;
            int pref = Array.IndexOf(ENC_IDS, e.Cipher.Key);
            var order = new List<int>(); if (pref >= 0 && pref < K.EncKeys.Count) order.Add(pref);
            order.AddRange(Enumerable.Range(0, K.EncKeys.Count).Where(i => i != pref));
            var sets = K.EncSet >= 0 ? new List<int> { K.EncSet } : Enumerable.Range(0, K.Sets.Count).ToList();
            foreach (int si in sets)
                foreach (int i in order)
                {
                    var trial = (byte[])stored.Clone();
                    new FileCipher(K.Sets[si], K.EncKeys[i]).CtrStripes(trial, pos, e.Cipher.Iv, e.Cipher.Stripes);
                    try
                    {
                        var outb = DecodeEntry(e, trial);
                        if (e.Chunks.Count > 0 || Inflate.ZlibHead(trial, e.Lead) || e.Deflate)
                        {
                            if (K.EncSet != si) { K.EncSet = si; NotifyKeysChanged(); }
                            return outb;
                        }
                    }
                    catch (Exception) { }
                }
            throw new GtaException("Ninguna clave de tu ejecutable descifra esta entrada.");
        }

        // ---- Nombres ----
        public static int LoadNameList(string text) => NameDb.LoadText(new StringReader(text));

        static readonly Regex PathRe = new Regex(@"[A-Za-z0-9_:/\\\.\-]{3,}\.[A-Za-z0-9]{2,6}", RegexOptions.Compiled);

        static void RecoverNames(List<(Entry e, VNode n, string ext)> items, Dictionary<VNode, byte[]> cache)
        {
            bool Known(Entry e) => NameDb.TryGet(e.Hash64, e.Hash, out _, out _);
            if (items.All(x => Known(x.e) || (!x.e.Hash.HasValue && !x.e.Hash64.HasValue))) return;
            var w32 = new HashSet<uint>(items.Where(x => x.e.Hash.HasValue).Select(x => x.e.Hash.Value));
            var w64 = new HashSet<ulong>(items.Where(x => x.e.Hash64.HasValue).Select(x => x.e.Hash64.Value));
            long budget = 96L << 20;
            foreach (var it in items)
            {
                if (it.ext == "rpf" || it.n.Size > (4 << 20) || budget <= 0) continue;
                byte[] b; try { b = it.n.GetBytes(); } catch (Exception) { continue; }
                budget -= b.Length;
                if (b.Length < (1 << 20)) cache[it.n] = b;
                if (!Bin.LooksText(b)) continue;
                var txt = Encoding.UTF8.GetString(b);
                foreach (Match m in PathRe.Matches(txt))
                {
                    string full = Regex.Replace(m.Value.Replace('\\', '/'), "^[a-z0-9_]+:/", "", RegexOptions.IgnoreCase).TrimStart('/');
                    uint h = NameDb.Joaat(full); ulong h64 = NameDb.Murmur(full);
                    if (w32.Contains(h) || w64.Contains(h64)) NameDb.Add(full);
                }
            }
        }

        static readonly object ParseLock = new object();
        public static List<VNode> Parse(ISource src, string name) { lock (ParseLock) return ParseCore(src, name); }
        static List<VNode> ParseCore(ISource src, string name)
        {
            if (Keys == null) throw new GtaException("Es un RPF9 de GTA VI. Para abrirlo, carga primero las claves desde tu ejecutable del juego (Herramientas › Claves de GTA VI).", true);
            var h = src.Read(0, 64); var H = ReadHeader(h);
            if (H.PayloadStart < 64 || H.PayloadStart > src.Length || H.Split < 64 || H.Split > H.PayloadStart) throw new GtaException("Cabecera RPF9 dañada.");
            var raw = src.Read(0, (int)H.PayloadStart);
            List<Entry> entries = null;
            var tries = new List<int> { Keys.TocSet }; tries.AddRange(Enumerable.Range(0, Keys.Sets.Count).Where(i => i != Keys.TocSet));
            foreach (int si in tries)
            {
                var p = (byte[])raw.Clone();
                if (DecryptStreams(p, H, Keys.Sets[si])) entries = ParseColumns(p, H, src.Length);
                if (entries != null && (entries.Count > 0 || H.EntryCount == 0)) { if (Keys.TocSet != si) { Keys.TocSet = si; NotifyKeysChanged(); } break; }
                entries = null;
            }
            if (entries == null) throw new GtaException("No se pudo descifrar el índice de este RPF9 con las claves cargadas. ¿Es el ejecutable de la misma versión del juego que tus archivos?", true);

            var cache = new Dictionary<VNode, byte[]>();
            var items = new List<(Entry e, VNode n, string ext)>();
            foreach (var e in entries)
            {
                string ext = e.Type >= 0 && e.Type < TYPE_EXT.Length ? TYPE_EXT[e.Type] : "";
                var node = new VNode { Virt = e.Virt, Size = e.Decoded > 0 ? e.Decoded : e.Size, Stored = e.Size,
                    Hash = e.Hash64.HasValue ? "0x" + e.Hash64.Value.ToString("x16") : e.Hash.HasValue ? "0x" + e.Hash.Value.ToString("x8") : "" };
                var attrs = new List<string>();
                if (e.Chunks.Count > 0 || e.Deflate) attrs.Add("Comprimido"); if (e.Cipher != null) attrs.Add("Cifrado");
                node.Attrs = string.Join(", ", attrs);
                node.Tag = new Rpf9EntryRef { Index = e.Index, Name = e.Hash64 ?? (ulong)e.Index, Type = e.Type, Virt = e.Virt };
                var ee = e; var nn = node;
                node.GetBytes = () => cache.TryGetValue(nn, out var c) ? c : ReadEntry(ee, src.Read(ee.Offset, (int)ee.Size));
                node.GetSource = () => (ee.Cipher == null && ee.Chunks.Count == 0 && ee.Lead == 0 && nn.Ext == "rpf") ? new SubSource(src, ee.Offset, ee.Size) : (ISource)new MemSource(nn.GetBytes());
                items.Add((e, node, ext));
            }
            var withExt = new List<(Entry e, VNode n, string ext)>();
            RecoverNames(items, cache);
            foreach (var it in items)
            {
                string ext = it.ext;
                if (ext == "" && cache.TryGetValue(it.n, out var b)) ext = Bin.Sniff(b);
                if (ext == "" && it.e.Cipher == null && it.e.Chunks.Count == 0) { try { ext = Bin.Sniff(src.Read(it.e.Offset + it.e.Lead, 16)); } catch (Exception) { } }
                withExt.Add((it.e, it.n, ext));
            }
            return BuildTree(withExt, name);
        }

        static List<VNode> BuildTree(List<(Entry e, VNode n, string ext)> items, string name)
        {
            var root = new VNode { IsDir = true, Children = new List<VNode>(), Loaded = true };
            var dirs = new Dictionary<string, VNode> { { "", root } };
            VNode DirOf(string p)
            {
                if (dirs.TryGetValue(p, out var d)) return d;
                int i = p.LastIndexOf('/'); var parent = DirOf(i < 0 ? "" : p.Substring(0, i));
                d = new VNode { IsDir = true, Name = p.Substring(i + 1), Path = name + "/" + p, Children = new List<VNode>(), Loaded = true };
                parent.Children.Add(d); dirs[p] = d; return d;
            }
            foreach (var (e, n, ext) in items)
            {
                string rel;
                if (NameDb.TryGet(e.Hash64, e.Hash, out var known, out bool stripped))
                {
                    known = NameDb.Display(known);
                    rel = known + (ext != "" && (stripped || !Regex.IsMatch(known, @"\.[a-z0-9#]{2,6}$", RegexOptions.IgnoreCase)) ? "." + ext : "");
                }
                else
                    rel = "(sin nombre)/" + (e.Hash64.HasValue ? e.Hash64.Value.ToString("x16") : e.Hash.HasValue ? e.Hash.Value.ToString("x8") : "entrada_" + e.Index) + (ext != "" ? "." + ext : "");
                int i = rel.LastIndexOf('/');
                n.Name = rel.Substring(i + 1); n.Path = name + "/" + rel;
                DirOf(i < 0 ? "" : rel.Substring(0, i)).Children.Add(n);
            }
            root.SortChildren();
            foreach (var c in root.Children) c.Parent = null;
            return root.Children;
        }
    }
}
