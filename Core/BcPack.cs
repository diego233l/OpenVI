// Descompresor BCPack (códec rANS del MDU de Xbox Series para texturas BC1-BC7).
// Port a C# de bcpack-rs de Ahmet Dedeler (https://github.com/Ahmet-Dedeler/bcpack-rs),
// licencia MIT OR Apache-2.0; tablas rANS: MIT, Copyright (c) Microsoft Corporation.
using System.Reflection;
using System.Text.Json;
using OpenVI.Core.BcPackTables;

namespace OpenVI.Core
{
    public static class BcPack
    {
        public enum Mode { Bc1, Bc3, Bc4, Bc5, Bc6h, Bc7 }
        public static Mode? FromCodec(int codec) => codec switch { 0x04 => Mode.Bc1, 0x0C => Mode.Bc3, 0x10 => Mode.Bc4, 0x14 => Mode.Bc5, 0x18 => Mode.Bc6h, 0x1C => Mode.Bc7, _ => null };
        public static int BlockBytes(Mode m) => m == Mode.Bc1 || m == Mode.Bc4 ? 8 : 16;
        static readonly byte[] AB1 = { 7, 7, 4, 5, 4, 4, 5, 4, 7, 7, 7, 7 }, AB3 = { 3, 3, 7, 5, 5, 5, 5, 4, 5, 4, 7, 7 },
            AB4 = { 7, 7, 7, 7, 5, 5, 5, 5, 5, 5, 5, 5 }, AB5 = { 3, 3, 7, 7, 5, 5, 5, 5, 5, 5, 5, 5 },
            AB7 = { 3, 3, 7, 7, 7, 7, 7, 6, 6, 4, 5, 7, 7, 7, 7, 4 };
        static byte[] Alphabet(Mode m) => m switch { Mode.Bc1 => AB1, Mode.Bc3 => AB3, Mode.Bc4 => AB4, Mode.Bc5 => AB5, Mode.Bc7 => AB7, _ => throw new GtaException("BCPack BC6H todavía no se descomprime.") };

        /// <summary>Descomprime un chunk (con su relleno) a bloques BC en el orden guardado.</summary>
        public static byte[] Decode(Mode mode, byte[] chunk, int vlen)
        {
            int bb = BlockBytes(mode);
            if (vlen <= 0 || vlen % bb != 0) throw new GtaException("Chunk BCPack de tamaño no válido.");
            int blocks = vlen / bb, target = blocks * (bb / 8);
            var lanes = Rans.Decode(chunk, Alphabet(mode), target);
            return mode switch
            {
                Mode.Bc1 => Bc1(lanes, blocks),
                Mode.Bc7 => Bc7(lanes, blocks),
                _ => Bcn(lanes, mode, blocks),
            };
        }

        // ---------- utilidades de formato ----------
        static int Unzig(int v) => (v & 1) != 0 ? -((v + 1) >> 1) : v >> 1;
        static byte Residual(int v, int bits) => (byte)(Unzig(v) & ((1 << bits) - 1));
        static (int e, int x) Refs(int d, int x) => ((x + Unzig(d)) & 0xFF, x);
        static byte Interleave(int even, int odd) { int o = 0; for (int k = 0; k < 4; k++) { o |= ((even >> k) & 1) << (2 * k); o |= ((odd >> k) & 1) << (2 * k + 1); } return (byte)o; }
        static (int, int) Deinterleave(int b) { int e = 0, o = 0; for (int k = 0; k < 4; k++) { e |= ((b >> (2 * k)) & 1) << k; o |= ((b >> (2 * k + 1)) & 1) << k; } return (e, o); }
        // fuente: -1 cero, >=0 bloque, <= -2 diccionario (-2 - k)
        static int Source(int i, int r) => r == 0 ? -1 : r <= i ? i - r : -2 - (r - i - 1);

        static JsonDocument Json(string name)
        {
            var asm = Assembly.GetExecutingAssembly();
            var res = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(name, StringComparison.OrdinalIgnoreCase)) ?? throw new GtaException("Falta la tabla BCPack " + name);
            using var s = asm.GetManifestResourceStream(res)!; return JsonDocument.Parse(s);
        }

        // ---------- BC1 ----------
        static readonly int[] EW = { 5, 6, 5, 5, 6, 5 };
        static byte[][] win; static uint[][] quadMask; static uint[] histLines;
        static void LoadBc1()
        {
            if (win != null) return;
            lock (typeof(BcPack))
            {
                if (win != null) return;
                var w = new byte[256][];
                using (var j = Json("bc1_window.json"))
                {
                    int s = 0; foreach (var e in j.RootElement.GetProperty("slots").EnumerateArray())
                    { w[s] = new byte[6]; if (e.ValueKind != JsonValueKind.Null) { int k = 0; foreach (var v in e.GetProperty("value").EnumerateArray()) w[s][k++] = (byte)v.GetInt32(); } s++; }
                }
                var codes = new byte[256][]; for (int i = 0; i < 256; i++) codes[i] = new byte[4];
                using (var j = Json("bc1_quad_table.json"))
                    foreach (var e in j.RootElement.GetProperty("entries").EnumerateArray())
                    { int s = e.GetProperty("sym").GetInt32(); var c = e.GetProperty("codes"); if (c.ValueKind == JsonValueKind.Null) continue; int k = 0; foreach (var v in c.EnumerateArray()) codes[s][k++] = (byte)v.GetInt32(); }
                (int, int)[] qo = { (0, 0), (2, 0), (0, 2), (2, 2) }, gp = { (0, 0), (1, 0), (0, 1), (1, 1) };
                var masks = new uint[4][];
                for (int q = 0; q < 4; q++) { masks[q] = new uint[256]; for (int s = 0; s < 256; s++) { uint m = 0; for (int k = 0; k < 4; k++) { int x = qo[q].Item1 + gp[k].Item1, y = qo[q].Item2 + gp[k].Item2; m |= (uint)(codes[s][k] & 3) << (2 * (4 * y + x)); } masks[q][s] = m; } }
                var hl = new uint[256];
                using (var j = Json("bc1_index_history.json"))
                {
                    int i = 0; foreach (var row in j.RootElement.GetProperty("slots").EnumerateArray())
                    { if (row.ValueKind != JsonValueKind.Null) { int p = 0; foreach (var v in row.EnumerateArray()) { hl[i] |= (uint)v.GetInt32() << (2 * p); p++; } } i++; }
                }
                quadMask = masks; histLines = hl; win = w;
            }
        }
        static readonly uint[] C2L = { 0, 3, 1, 2 }, L2C = { 0, 2, 3, 1 };
        static uint CodesToLines(uint w) { uint a = 0; for (int p = 0; p < 16; p++) a |= C2L[(w >> (2 * p)) & 3] << (2 * p); return a; }
        static uint LinesToCodes(uint l) { uint a = 0; for (int p = 0; p < 16; p++) a |= L2C[(l >> (2 * p)) & 3] << (2 * p); return a; }
        static uint AddLines(uint a, uint b) { uint r = 0; for (int p = 0; p < 16; p++) r |= (((a >> (2 * p)) + (b >> (2 * p))) & 3) << (2 * p); return r; }

        static byte[] Bc1(Rans.Output L, int n)
        {
            LoadBc1();
            var fields = new byte[256][]; for (int i = 0; i < 256; i++) fields[i] = new byte[6];
            var lines = new uint[256]; var outb = new byte[n * 8]; var zero = new byte[6];
            for (int i = 0; i < n; i++)
            {
                var (d, x) = Refs(L.Get(0, i) & 0xFF, L.Get(1, i) & 0xFF);
                byte[] pred = d == 0 ? zero : d <= i ? fields[(i - d) & 255] : win[(((i - d) % 256) + 256) % 256];
                var e = new byte[6];
                for (int k = 0; k < 6; k++) e[k] = (byte)((pred[k] + Unzig(L.Get(2 + k, i))) & ((1 << EW[k]) - 1));
                fields[i & 255] = e;
                int c0 = e[0] << 11 | e[1] << 5 | e[2], c1 = e[3] << 11 | e[4] << 5 | e[5];
                uint res = quadMask[0][L.Get(8, i) & 0xFF] | quadMask[1][L.Get(9, i) & 0xFF] | quadMask[2][L.Get(10, i) & 0xFF] | quadMask[3][L.Get(11, i) & 0xFF];
                uint refl = x == 0 ? 0 : x <= i ? lines[(i - x) & 255] : histLines[(((i - x) % 256) + 256) % 256];
                uint line = AddLines(CodesToLines(res), refl); lines[i & 255] = line;
                uint w = LinesToCodes(line); int o = i * 8;
                outb[o] = (byte)c0; outb[o + 1] = (byte)(c0 >> 8); outb[o + 2] = (byte)c1; outb[o + 3] = (byte)(c1 >> 8);
                outb[o + 4] = (byte)w; outb[o + 5] = (byte)(w >> 8); outb[o + 6] = (byte)(w >> 16); outb[o + 7] = (byte)(w >> 24);
            }
            return outb;
        }

        // ---------- BC3 / BC4 / BC5 ----------
        static readonly byte[] ALPHA_CODE = { 0, 2, 3, 4, 5, 6, 7, 1 }, COLOUR_CODE = { 0, 2, 3, 1 };
        sealed class NState { public byte[] ep = new byte[8]; public byte[] ix = new byte[32]; }
        sealed class NTables { public byte[][] pairs; public byte[][] quads; public NState[] dict; public int[] epBits; public int alphaIx, colourIx; }
        static readonly Dictionary<Mode, NTables> ntab = new();
        static NTables Tab(Mode m)
        {
            lock (ntab)
            {
                if (ntab.TryGetValue(m, out var t)) return t;
                t = new NTables();
                (t.epBits, t.alphaIx, t.colourIx) = m switch
                {
                    Mode.Bc3 => (new[] { 8, 8, 5, 6, 5, 5, 6, 5 }, 16, 16),
                    Mode.Bc4 => (new[] { 8, 8, 0, 0, 0, 0, 0, 0 }, 16, 0),
                    _ => (new[] { 8, 8, 8, 8, 0, 0, 0, 0 }, 32, 0),
                };
                using var j = Json(m.ToString().ToLowerInvariant() + ".json"); var r = j.RootElement;
                t.pairs = new byte[64][]; int s = 0;
                foreach (var e in r.GetProperty("pairs").EnumerateArray()) { t.pairs[s] = new byte[2]; if (e.ValueKind != JsonValueKind.Null) { t.pairs[s][0] = (byte)e[0].GetInt32(); t.pairs[s][1] = (byte)e[1].GetInt32(); } s++; }
                t.quads = new byte[256][]; for (int i = 0; i < 256; i++) t.quads[i] = new byte[4];
                if (t.colourIx != 0) { s = 0; foreach (var e in r.GetProperty("quads").EnumerateArray()) { if (e.ValueKind != JsonValueKind.Null) for (int k = 0; k < 4; k++) t.quads[s][k] = (byte)e[k].GetInt32(); s++; } }
                t.dict = new NState[255]; s = 0;
                foreach (var e in r.GetProperty("dictionary").EnumerateArray())
                {
                    var st = new NState();
                    if (e.ValueKind != JsonValueKind.Null)
                    {
                        int k = 0; foreach (var v in e.GetProperty("ep").EnumerateArray()) { if (v.ValueKind != JsonValueKind.Null) st.ep[k] = (byte)v.GetInt32(); k++; }
                        k = 0; foreach (var v in e.GetProperty("ix").EnumerateArray()) { if (v.ValueKind != JsonValueKind.Null) st.ix[k] = (byte)v.GetInt32(); k++; }
                    }
                    t.dict[s++] = st;
                }
                ntab[m] = t; return t;
            }
        }
        static void PackAlpha(byte e0, byte e1, byte[] ix, int ixo, byte[] o, int oo)
        {
            ulong v = (ulong)(byte)(e0 ^ 0x80) | (ulong)(byte)(e1 ^ 0x80) << 8;
            for (int p = 0; p < 16; p++) v |= (ulong)ALPHA_CODE[ix[ixo + p] & 7] << (16 + 3 * p);
            BitConverter.TryWriteBytes(new Span<byte>(o, oo, 8), v);
        }
        static byte[] Bcn(Rans.Output L, Mode mode, int n)
        {
            var t = Tab(mode); int bb = BlockBytes(mode);
            int ne = t.epBits.Count(b => b != 0), ni = t.alphaIx + t.colourIx;
            var outb = new byte[n * bb]; var hist = new NState[256]; var zero = new NState();
            for (int i = 0; i < 256; i++) hist[i] = zero;
            for (int i = 0; i < n; i++)
            {
                var st = new NState(); int er, xr;
                void Pair(int b, int k, int sym) { var pp = t.pairs[sym & 63]; st.ix[b + 2 * k] = pp[0]; st.ix[b + 2 * k + 1] = pp[1]; }
                if (mode == Mode.Bc4)
                {
                    (er, xr) = Refs(L.Get(0, i) & 0xFF, L.Get(1, i) & 0xFF);
                    st.ep[0] = Residual(L.Get(2, i), 8); st.ep[1] = Residual(L.Get(3, i), 8);
                    for (int k = 0; k < 8; k++) Pair(0, k, L.Get(4 + k, i));
                }
                else
                {
                    (int, int) Eo(int lane) => (L.Get(lane, 2 * i), L.Get(lane, 2 * i + 1));
                    var (d0, d1) = Eo(0); var (x0, x1) = Eo(1);
                    (er, xr) = Refs(Interleave(d0, d1), Interleave(x0, x1));
                    if (mode == Mode.Bc5)
                    {
                        for (int c = 0; c < 2; c++)
                        {
                            var (a, b) = Eo(2 + c); st.ep[2 * c] = Residual(a, 8); st.ep[2 * c + 1] = Residual(b, 8);
                            for (int l = 0; l < 4; l++) { var (a2, b2) = Eo(4 + 4 * c + l); Pair(16 * c, 2 * l, a2); Pair(16 * c, 2 * l + 1, b2); }
                        }
                    }
                    else
                    {
                        var (a, b) = Eo(2); st.ep[0] = Residual(a, 8); st.ep[1] = Residual(b, 8);
                        for (int l = 0; l < 4; l++) { var (a2, b2) = Eo(3 + l); Pair(0, 2 * l, a2); Pair(0, 2 * l + 1, b2); }
                        for (int c = 0; c < 3; c++) { var (a2, b2) = Eo(7 + c); st.ep[2 + c] = Residual(a2, t.epBits[2 + c]); st.ep[5 + c] = Residual(b2, t.epBits[5 + c]); }
                        var (tl, tr) = Eo(10); var (bl, br) = Eo(11); int[] qs = { tl, tr, bl, br };
                        (int, int)[] gp = { (0, 0), (1, 0), (0, 1), (1, 1) };
                        for (int q = 0; q < 4; q++)
                        {
                            int ox = (q & 1) * 2, oy = (q >> 1) * 2;
                            for (int k = 0; k < 4; k++) st.ix[16 + 4 * (oy + gp[k].Item2) + ox + gp[k].Item1] = t.quads[qs[q] & 255][k];
                        }
                    }
                }
                NState Get(int src) => src == -1 ? zero : src >= 0 ? hist[src & 255] : t.dict[-2 - src];
                var e = Get(Source(i, er));
                for (int k = 0; k < ne; k++) st.ep[k] = (byte)((st.ep[k] + e.ep[k]) & ((1 << t.epBits[k]) - 1));
                var x = Get(Source(i, xr));
                for (int p = 0; p < ni; p++) st.ix[p] = (byte)((st.ix[p] + x.ix[p]) & (p < t.alphaIx ? 7 : 3));
                int o = i * bb;
                if (mode == Mode.Bc4) PackAlpha(st.ep[0], st.ep[1], st.ix, 0, outb, o);
                else if (mode == Mode.Bc5) { PackAlpha(st.ep[0], st.ep[1], st.ix, 0, outb, o); PackAlpha(st.ep[2], st.ep[3], st.ix, 16, outb, o + 8); }
                else
                {
                    PackAlpha(st.ep[0], st.ep[1], st.ix, 0, outb, o);
                    int c0 = st.ep[2] << 11 | st.ep[3] << 5 | st.ep[4], c1 = st.ep[5] << 11 | st.ep[6] << 5 | st.ep[7]; uint w = 0;
                    for (int p = 0; p < 16; p++) w |= (uint)COLOUR_CODE[st.ix[16 + p] & 3] << (2 * p);
                    outb[o + 8] = (byte)c0; outb[o + 9] = (byte)(c0 >> 8); outb[o + 10] = (byte)c1; outb[o + 11] = (byte)(c1 >> 8);
                    BitConverter.TryWriteBytes(new Span<byte>(outb, o + 12, 4), w);
                }
                hist[i & 255] = st;
            }
            return outb;
        }

        // ---------- BC7 ----------
        static readonly byte[] SUBSETS = { 3, 2, 3, 2, 1, 1, 1, 2 }, PARTITION_BITS = { 4, 6, 6, 6, 0, 0, 0, 6 };
        static readonly byte[,] CHANNEL_BITS = { { 4, 4, 4, 0 }, { 6, 6, 6, 0 }, { 5, 5, 5, 0 }, { 7, 7, 7, 0 }, { 5, 5, 5, 6 }, { 7, 7, 7, 8 }, { 7, 7, 7, 7 }, { 5, 5, 5, 5 } };
        static readonly byte[,] INDEX_BITS = { { 3, 0 }, { 3, 0 }, { 2, 0 }, { 2, 0 }, { 3, 2 }, { 2, 2 }, { 4, 0 }, { 2, 0 } };
        static readonly byte[] ANCHOR_2 = { 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 2, 8, 2, 2, 8, 8, 15, 2, 8, 2, 2, 8, 8, 2, 2, 15, 15, 6, 8, 2, 8, 15, 15, 2, 8, 2, 2, 2, 15, 15, 6, 6, 2, 6, 8, 15, 15, 2, 2, 15, 15, 15, 15, 15, 2, 2, 15 };
        static readonly byte[] ANCHOR_3A = { 3, 3, 15, 15, 8, 3, 15, 15, 8, 8, 6, 6, 6, 5, 3, 3, 3, 3, 8, 15, 3, 3, 6, 10, 5, 8, 8, 6, 8, 5, 15, 15, 8, 15, 3, 5, 6, 10, 8, 15, 15, 3, 15, 5, 15, 15, 15, 15, 3, 15, 5, 5, 5, 8, 5, 10, 5, 10, 8, 13, 15, 12, 3, 3 };
        static readonly byte[] ANCHOR_3B = { 15, 8, 8, 3, 15, 15, 3, 8, 15, 15, 15, 15, 15, 15, 15, 8, 15, 8, 15, 3, 15, 8, 15, 8, 3, 15, 6, 10, 15, 15, 10, 8, 15, 3, 15, 10, 10, 8, 9, 10, 6, 15, 8, 15, 3, 6, 6, 8, 15, 3, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 3, 15, 15, 8 };
        static readonly int[,] INDEX_LANES = { { 11, 12, 13, 14 }, { 6, 7, 8, 10 } };
        struct Ctl { public byte mode, partition, rotation, sel; public bool ok; }
        sealed class S7 { public byte subsets; public byte[,] ep = new byte[3, 8]; public byte[,] ix = new byte[2, 16]; }
        static Ctl[] ctl7; static S7[] dict7;
        static void LoadBc7()
        {
            if (ctl7 != null) return;
            lock (typeof(BcPack))
            {
                if (ctl7 != null) return;
                using var j = Json("bc7.json"); var r = j.RootElement;
                var c = new Ctl[512];
                foreach (var e in r.GetProperty("control").EnumerateArray())
                { int code = (e[1].GetInt32() & 15) << 5 | (e[0].GetInt32() & 31); c[code] = new Ctl { mode = (byte)e[2].GetInt32(), partition = (byte)e[3].GetInt32(), rotation = (byte)e[4].GetInt32(), sel = (byte)e[5].GetInt32(), ok = true }; }
                var d = new S7[255]; int k = 0;
                foreach (var e in r.GetProperty("dictionary").EnumerateArray())
                {
                    var st = new S7();
                    if (e.ValueKind != JsonValueKind.Null)
                    {
                        if (e.TryGetProperty("subsets", out var sv) && sv.ValueKind != JsonValueKind.Null) st.subsets = (byte)sv.GetInt32();
                        int q = 0; foreach (var v in e.GetProperty("ep").EnumerateArray()) { if (v.ValueKind != JsonValueKind.Null) st.ep[q / 8, q % 8] = (byte)v.GetInt32(); q++; }
                        q = 0; foreach (var v in e.GetProperty("ix").EnumerateArray()) { if (v.ValueKind != JsonValueKind.Null) st.ix[q / 16, q % 16] = (byte)v.GetInt32(); q++; }
                    }
                    d[k++] = st;
                }
                dict7 = d; ctl7 = c;
            }
        }
        static bool HasP(int m) => m == 0 || m == 1 || m == 3 || m == 6 || m == 7;
        static int[] Prec(Ctl c)
        {
            var p = new int[4]; for (int i = 0; i < 4; i++) p[i] = CHANNEL_BITS[c.mode, i];
            if (c.rotation != 0) (p[3], p[c.rotation - 1]) = (p[c.rotation - 1], p[3]); else if (HasP(c.mode)) p[0]++;
            return p;
        }
        static int Anchors(Ctl c)
        {
            int part = c.partition & 63;
            return SUBSETS[c.mode] switch { 2 => 1 | 1 << ANCHOR_2[part], 3 => 1 | 1 << ANCHOR_3A[part] | 1 << ANCHOR_3B[part], _ => 1 };
        }
        static int EndpointLane(int subsets, int row, int ch)
        {
            if ((row == 0 || row == 1) && ch == 3 && subsets == 3) return -1;
            if (row == 0) return 2 + ch; if (row == 1) return 6 + ch;
            if (row == 2) { if (ch == 0) return 10; if (subsets == 3 && ch == 1) return 5; if (subsets == 3 && ch == 2) return 9; }
            return -1;
        }
        static byte[] Bc7(Rans.Output L, int n)
        {
            LoadBc7();
            var outb = new byte[n * 16]; var hist = new S7[256]; var zero = new S7();
            for (int i = 0; i < 256; i++) hist[i] = zero;
            for (int i = 0; i < n; i++)
            {
                var (er, xr) = Refs(Interleave(L.Get(0, 2 * i), L.Get(0, 2 * i + 1)), Interleave(L.Get(1, 2 * i), L.Get(1, 2 * i + 1)));
                int code = (L.Get(15, 2 * i + 1) & 15) << 5 | (L.Get(15, 2 * i) & 31);
                var c = ctl7[code];
                if (!c.ok) { hist[i & 255] = zero; continue; }
                S7 Pick(int s) => s == -1 ? zero : s >= 0 ? hist[s & 255] : dict7[-2 - s];
                var e = Pick(Source(i, er)); var x = Pick(Source(i, xr));
                int subsets = SUBSETS[c.mode]; var prec = Prec(c);
                var st = new S7 { subsets = (byte)subsets };
                int common = Math.Min(subsets, (int)e.subsets);
                for (int ch = 0; ch < 4; ch++)
                {
                    int p = prec[ch]; if (p == 0) continue;
                    for (int row = 0; row < subsets; row++)
                    {
                        int from = row < common ? row : 0, lane = EndpointLane(subsets, row, ch);
                        for (int k = 0; k < 2; k++)
                        {
                            int col = 2 * ch + k, res = lane >= 0 ? Residual(L.Get(lane, 2 * i + k), p) : 0;
                            int bas = e.ep[from, col] >> (8 - p);
                            st.ep[row, col] = (byte)(((bas + res) & (0xFF >> (8 - p))) << (8 - p));
                        }
                    }
                }
                for (int set = 0; set < 2; set++)
                {
                    int b = INDEX_BITS[c.mode, set]; if (b == 0) continue;
                    for (int row = 0; row < 4; row++)
                        for (int half = 0; half < 2; half++)
                        {
                            var (ev, od) = Deinterleave(L.Get(INDEX_LANES[set, row], 2 * i + half) & 0xFF);
                            int l = row < 3 ? od : ev, r = row < 3 ? ev : od;
                            for (int h = 0; h < 2; h++)
                            {
                                int pos = 4 * row + 2 * half + h, res = Residual(h == 0 ? l : r, b), bas = x.ix[set, pos] >> (4 - b);
                                st.ix[set, pos] = (byte)(((bas + res) & (0xF >> (4 - b))) << (4 - b));
                            }
                        }
                }
                Pack7(c, st, outb, i * 16);
                hist[i & 255] = st;
            }
            return outb;
        }
        static void Pack7(Ctl c, S7 st, byte[] o, int oo)
        {
            UInt128 v = 0; int at = 0;
            void Put(uint value, int nb) { if (nb > 0 && at < 128) v |= ((UInt128)value & (((UInt128)1 << nb) - 1)) << at; at += nb; }
            int mode = c.mode, subsets = SUBSETS[mode]; var prec = Prec(c);
            Put(1u << mode, mode + 1); Put(c.partition, PARTITION_BITS[mode]);
            if (mode == 4 || mode == 5) Put(c.rotation, 2);
            if (mode == 4) Put(c.sel, 1);
            uint Field(int row, int col, int p) => (uint)(st.ep[row, col] >> (8 - p));
            int[] order = { 0, 1, 2, 3 }; if (c.rotation != 0) (order[3], order[c.rotation - 1]) = (order[c.rotation - 1], order[3]);
            foreach (int ch in order)
            {
                int p = prec[ch]; if (p == 0) continue;
                int drop = ch == 0 && HasP(mode) ? 1 : 0;
                for (int e = 0; e < 2 * subsets; e++) Put(Field(e / 2, 2 * ch + e % 2, p) >> drop, p - drop);
            }
            if (mode == 1) { for (int row = 0; row < subsets; row++) Put(Field(row, 0, prec[0]) & 1, 1); }
            else if (HasP(mode)) for (int e = 0; e < 2 * subsets; e++) Put(Field(e / 2, e % 2, prec[0]) & 1, 1);
            int anchors = Anchors(c);
            void Set(int s) { int b = INDEX_BITS[mode, s]; for (int p = 0; p < 16; p++) { int nb = b - ((anchors >> p) & 1); Put((uint)(st.ix[s, p] >> (4 - b)), nb); } }
            if (mode == 4) { Set(1); Set(0); } else if (mode == 5) { Set(0); Set(1); } else Set(0);
            ulong lo = (ulong)v, hi = (ulong)(v >> 64);
            BitConverter.TryWriteBytes(new Span<byte>(o, oo, 8), lo); BitConverter.TryWriteBytes(new Span<byte>(o, oo + 8, 8), hi);
        }
    }

    // ---------- capa rANS: simulador por ciclos del decodificador del MDU ----------
    static class Rans
    {
        const uint L = 1u << 24; const int FEED = 8;
        public sealed class Output { public int Target; public ushort[] Sym; public int Consumed; public int Get(int lane, int i) => Sym[lane * Target + i]; }
        sealed class Model
        {
            public int eab; public ushort[] bas = new ushort[10], freq = new ushort[10], rn = new ushort[10]; public uint[] rf = new uint[10]; public byte[] rs = new byte[10]; public int nseg;
            ushort[] lut;
            public Model(int e, int q) { eab = e; nseg = e + 2; int o = (e * 16 + q) * 10; for (int k = 0; k < 10; k++) { bas[k] = RansTab.BASE[o + k]; freq[k] = RansTab.FREQ[o + k]; rf[k] = RansTab.RF[o + k]; rs[k] = RansTab.RS[o + k]; rn[k] = RansTab.RN[o + k]; } }
            public ushort InverseExact(uint cf)
            {
                int seg = 0; for (int k = nseg - 1; k > 0; k--) if (cf >= bas[k]) { seg = k; break; }
                uint baseX = seg == 0 ? 0 : 1u << (seg - 1);
                uint dist = (cf - bas[seg] + rn[seg]) & 0xFFFF;
                uint steps = ((dist * rf[seg] >> 15) >> rs[seg]) & 0x1FF;
                return (ushort)((baseX + steps) & 0x1FF);
            }
            public (uint f, uint cf) Forward(int s)
            {
                int seg = 32 - System.Numerics.BitOperations.LeadingZeroCount((uint)s);
                uint st = seg == 0 ? 0 : 1u << (seg - 1); uint fa = freq[seg];
                uint cfa = (bas[seg] + fa * ((uint)s - st)) & 0xFFFF;
                return cfa == 0 ? ((fa - 1) & 0xFFFF, 1u) : (fa, cfa);
            }
            public ushort Inverse(uint cf)
            {
                if (lut == null)
                {
                    var t = new ushort[65536];
                    for (int s = 0; s < 1 << (eab + 1); s++) { var (f, c) = Forward(s); uint end = Math.Min(c + f, 65536); for (uint v = c; v < end; v++) t[v] = (ushort)s; }
                    t[0] = InverseExact(0); lut = t;
                }
                return lut[cf & 0xFFFF];
            }
            public uint Advance(uint x, ushort sym) { var (f, cf) = Forward(sym); return f * (x >> 16) + (x & 0xFFFF) - cf; }
        }
        static readonly Model[] models = new Model[144];
        static Model Get(int e, int q) { var m = models[e * 16 + q]; if (m == null) { m = new Model(e, q); models[e * 16 + q] = m; } return m; }
        static bool Legal(uint x) => x == L || x == L >> 8 || x == L >> 16;

        const byte IDLE = 0, HDR0 = 1, HDR1 = 2, HDR2 = 3, PROC = 4, DRAIN = 5;
        sealed class Lane
        {
            public byte ab, state, ib, q, eab; public bool ibFull, symFull, hdr3, flush, done, go = true, stall;
            public ushort sym; public uint inRem, outRem, p0, p1, finalState; public int nsyms; public Model model;
            public bool NeedByte => !ibFull && (state == HDR0 || state == HDR1 || state == HDR2 || (state == PROC && inRem > 0));
        }

        public static Output Decode(byte[] data, byte[] ab, int target)
        {
            int n = ab.Length; var sym = new ushort[n * target];
            var lanes = new Lane[n]; for (int i = 0; i < n; i++) lanes[i] = new Lane { ab = ab[i], model = Get(0, 0) };
            uint slots = 0; int pos = 0; long cycle = 0, maxCycles = 64L * ((long)n * target + data.Length) + 1000;
            long totalSyms = 0; (int, long, uint) lastProg = (-1, -1, uint.MaxValue); long lastChange = 0;
            while (cycle < maxCycles)
            {
                int served = 0;
                for (int i = 0; i < n; i++)
                {
                    var ln = lanes[i]; uint bit = 1u << i;
                    bool blocked = ln.symFull && (slots & bit) != 0, need = ln.NeedByte, valid = false; byte by = 0;
                    if (need && !blocked && served < FEED && pos < data.Length) { valid = true; by = data[pos]; }
                    ln.stall = (need && !valid) || blocked;
                    if (ln.stall) continue;
                    if (ln.state == PROC || ln.state == DRAIN) ln.p0 = ln.symFull ? ln.model.Advance(ln.p1, ln.sym) : ln.p1;
                    if (valid) { ln.ib = by; ln.ibFull = true; pos++; served++; }
                    if (ln.symFull)
                    {
                        slots |= bit;
                        if (ln.nsyms >= target) throw new GtaException("BCPack: demasiados símbolos.");
                        sym[i * target + ln.nsyms++] = ln.sym; totalSyms++; ln.symFull = false;
                    }
                }
                uint active = 0; bool finished = true; uint stateSum = 0;
                for (int i = 0; i < n; i++)
                {
                    var ln = lanes[i];
                    if (!ln.stall) Phase1(ln, target);
                    uint bit = 1u << i;
                    if (!(ln.done && !ln.symFull && (slots & bit) == 0)) active |= bit;
                    finished &= ln.done && !ln.symFull; stateSum += ln.state;
                }
                if (slots != 0 && (slots & active) == active) slots = 0;
                cycle++;
                if (finished)
                {
                    for (int i = 0; i < n; i++) if (!Legal(lanes[i].finalState)) throw new GtaException("BCPack: estado final no válido (datos dañados o formato distinto).");
                    return new Output { Target = target, Sym = sym, Consumed = pos };
                }
                var prog = (pos, totalSyms, stateSum);
                if (prog != lastProg) { lastProg = prog; lastChange = cycle; }
                else if (cycle - lastChange > 64) throw new GtaException("BCPack: el flujo no avanza (datos dañados).");
            }
            throw new GtaException("BCPack: límite de ciclos.");
        }

        static void Phase1(Lane ln, int target)
        {
            switch (ln.state)
            {
                case IDLE:
                    if (ln.go) { ln.go = false; ln.state = HDR0; ln.outRem = (uint)target; ln.p0 = 0; ln.p1 = 0; }
                    break;
                case HDR0:
                    if (ln.ibFull)
                    {
                        byte b = ln.ib; ln.ibFull = false; ln.inRem = 0; ln.state = HDR1;
                        ln.q = (byte)(b & 15); ln.hdr3 = (b & 0x20) != 0; ln.flush = (b & 0x10) != 0;
                        int e = (ln.ab - (b >> 6)) & 15; ln.eab = (byte)(e < 10 ? e : 9);
                        if (ln.eab > 8) throw new GtaException("BCPack: cabecera de carril no válida.");
                    }
                    break;
                case HDR1:
                    if (ln.ibFull)
                    {
                        ln.ibFull = false; ln.model = Get(ln.eab, ln.q);
                        if (ln.hdr3) { ln.inRem = ln.ib; ln.state = HDR2; } else { ln.inRem = (uint)ln.ib + 1; ln.state = PROC; }
                    }
                    break;
                case HDR2:
                    if (ln.ibFull) { ln.ibFull = false; ln.inRem = ((uint)ln.ib << 8 | (ln.inRem & 0xFF)) + 257; ln.state = PROC; }
                    break;
                default:
                    {
                        byte st = ln.state;
                        bool will = st == PROC && ln.p0 < L && ln.inRem > 0 && ln.ibFull;
                        uint x = will ? ((ln.p0 & 0xFFFFFF) << 8) | ln.ib : ln.p0;
                        bool nsf = x > L && ln.outRem > 0;
                        if (nsf) { ln.outRem--; ln.sym = ln.model.Inverse(x & 0xFFFF); }
                        uint newOut = ln.outRem; ln.p1 = x; ln.symFull = nsf;
                        if (st == PROC)
                        {
                            if (will) { ln.inRem--; ln.ibFull = false; }
                            if (ln.inRem == 0)
                            {
                                if (newOut > 0) { if (x == L) { ln.state = HDR0; if (ln.flush) ln.p1 = 0; } else ln.state = DRAIN; }
                                else { ln.done = true; ln.state = IDLE; ln.finalState = nsf ? ln.model.Advance(x, ln.sym) : x; }
                            }
                        }
                        else if (x <= L)
                        {
                            if (ln.flush && !Legal(x)) throw new GtaException("BCPack: estado no válido en un carril.");
                            if (newOut > 0) { ln.state = HDR0; if (ln.flush) { ln.p0 = 0; ln.p1 = 0; } }
                            else { ln.state = IDLE; ln.done = true; ln.finalState = nsf ? ln.model.Advance(x, ln.sym) : x; }
                        }
                        break;
                    }
            }
        }
    }
}
