using System;
using System.Collections.Generic;

namespace OpenVI.Core
{
    // Inflate (RFC 1951) que informa de cuántos bytes ha consumido,
    // necesario para las cadenas de bloques zlib de RPF9.
    public static class Inflate
    {
        sealed class Huff { public ushort[] Counts = new ushort[16]; public ushort[] Sym; }

        static Huff Build(byte[] lens, int start, int n)
        {
            var h = new Huff { Sym = new ushort[n] }; var offs = new ushort[16];
            for (int i = 0; i < n; i++) h.Counts[lens[start + i]]++;
            h.Counts[0] = 0;
            for (int i = 1; i < 16; i++) offs[i] = (ushort)(offs[i - 1] + h.Counts[i - 1]);
            for (int i = 0; i < n; i++) if (lens[start + i] != 0) h.Sym[offs[lens[start + i]]++] = (ushort)i;
            return h;
        }

        static readonly int[] LB = { 3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258 };
        static readonly int[] LE = { 0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0 };
        static readonly int[] DB = { 1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193, 257, 385, 513, 769, 1025, 1537, 2049, 3073, 4097, 6145, 8193, 12289, 16385, 24577 };
        static readonly int[] DE = { 0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13 };
        static readonly int[] ORD = { 16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15 };
        static Huff fixedL, fixedD;

        public static byte[] Raw(byte[] src, int start, out int end)
        {
            int pos = start, bitbuf = 0, bitcnt = 0;
            var outb = new byte[Math.Max(1024, (src.Length - start) * 4)]; int olen = 0;
            void Need(int n) { if (olen + n > outb.Length) Array.Resize(ref outb, Math.Max(outb.Length * 2, olen + n)); }
            int GetBit()
            {
                if (bitcnt == 0) { if (pos >= src.Length) throw new GtaException("Datos comprimidos incompletos"); bitbuf = src[pos++]; bitcnt = 8; }
                int b = bitbuf & 1; bitbuf >>= 1; bitcnt--; return b;
            }
            int Bits(int n) { int v = 0; for (int i = 0; i < n; i++) v |= GetBit() << i; return v; }
            int Decode(Huff h)
            {
                int code = 0, first = 0, index = 0;
                for (int len = 1; len < 16; len++)
                {
                    code |= GetBit(); int c = h.Counts[len];
                    if (code - first < c) return h.Sym[index + code - first];
                    index += c; first += c; first <<= 1; code <<= 1;
                }
                throw new GtaException("Código Huffman inválido");
            }
            if (fixedL == null)
            {
                var l = new byte[288];
                for (int i = 0; i < 144; i++) l[i] = 8; for (int i = 144; i < 256; i++) l[i] = 9;
                for (int i = 256; i < 280; i++) l[i] = 7; for (int i = 280; i < 288; i++) l[i] = 8;
                var d = new byte[30]; for (int i = 0; i < 30; i++) d[i] = 5;
                fixedL = Build(l, 0, 288); fixedD = Build(d, 0, 30);
            }
            int final = 0;
            while (final == 0)
            {
                final = GetBit(); int type = Bits(2);
                if (type == 0)
                {
                    bitcnt = 0; if (pos + 4 > src.Length) throw new GtaException("Datos comprimidos incompletos");
                    int len = src[pos] | (src[pos + 1] << 8); pos += 4;
                    Need(len); Buffer.BlockCopy(src, pos, outb, olen, len); olen += len; pos += len; continue;
                }
                Huff lh, dh;
                if (type == 1) { lh = fixedL; dh = fixedD; }
                else if (type == 2)
                {
                    int hl = Bits(5) + 257, hd = Bits(5) + 1, hc = Bits(4) + 4;
                    var cl = new byte[19]; for (int i = 0; i < hc; i++) cl[ORD[i]] = (byte)Bits(3);
                    var ch = Build(cl, 0, 19); var lens = new byte[hl + hd];
                    for (int i = 0; i < hl + hd;)
                    {
                        int sy = Decode(ch);
                        if (sy < 16) lens[i++] = (byte)sy;
                        else
                        {
                            int r; byte v = 0;
                            if (sy == 16) { v = lens[i - 1]; r = 3 + Bits(2); } else if (sy == 17) r = 3 + Bits(3); else r = 11 + Bits(7);
                            while (r-- > 0) lens[i++] = v;
                        }
                    }
                    lh = Build(lens, 0, hl); dh = Build(lens, hl, hd);
                }
                else throw new GtaException("Bloque deflate inválido");
                for (; ; )
                {
                    int sy = Decode(lh);
                    if (sy < 256) { Need(1); outb[olen++] = (byte)sy; }
                    else if (sy == 256) break;
                    else
                    {
                        int li = sy - 257, len = LB[li] + Bits(LE[li]); int di = Decode(dh), dist = DB[di] + Bits(DE[di]);
                        if (dist > olen) throw new GtaException("Distancia inválida");
                        Need(len); for (int i = 0; i < len; i++) { outb[olen] = outb[olen - dist]; olen++; }
                    }
                }
            }
            end = pos;
            Array.Resize(ref outb, olen);
            return outb;
        }

        public static byte[] Raw(byte[] src, int start = 0) => Raw(src, start, out _);

        public static bool ZlibHead(byte[] b, int o) => o + 2 <= b.Length && b[o] == 0x78 && ((b[o] << 8) | b[o + 1]) % 31 == 0;

        public static byte[] Zlib(byte[] b, int o, out int end) { var r = Raw(b, o + 2, out end); end += 4; return r; }

        public static byte[] ZlibChain(byte[] b, int start)
        {
            var parts = new List<byte[]>(); int pos = start, total = 0;
            while (pos < b.Length && b[pos] == 0x78)
            {
                var r = Zlib(b, pos, out int end); if (end <= pos) break;
                parts.Add(r); total += r.Length; pos = (int)Bin.Align(end - start, 16) + start;
            }
            var outb = new byte[total]; int p = 0;
            foreach (var x in parts) { Buffer.BlockCopy(x, 0, outb, p, x.Length); p += x.Length; }
            return outb;
        }

        // Deflate usando el descompresor del sistema (más rápido) para RPF7/RSC7
        public static byte[] RawFast(byte[] src, int start, int count)
        {
            try
            {
                using var ms = new System.IO.MemoryStream(src, start, count);
                using var ds = new System.IO.Compression.DeflateStream(ms, System.IO.Compression.CompressionMode.Decompress);
                using var o = new System.IO.MemoryStream();
                ds.CopyTo(o); return o.ToArray();
            }
            catch (Exception) { var seg = new byte[count]; Buffer.BlockCopy(src, start, seg, 0, count); return Raw(seg, 0); }
        }
    }
}
