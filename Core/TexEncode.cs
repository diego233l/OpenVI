// Codificadores sencillos (rápidos, calidad correcta) para volver a meter texturas: RGBA -> BC1/BC3/BC4/BC5/BC7, RGBA, BGRA, L8, A8
namespace OpenVI.Core
{
    public static class TexEncode
    {
        public static bool CanEncode(string fmt) => fmt is "BC1" or "BC2" or "BC3" or "BC4" or "BC5" or "BC7" or "RGBA" or "BGRA" or "L8" or "A8";

        // Mip siguiente (media 2x2)
        public static byte[] Half(byte[] src, int w, int h, out int nw, out int nh)
        {
            nw = Math.Max(1, w / 2); nh = Math.Max(1, h / 2); var o = new byte[nw * nh * 4];
            for (int y = 0; y < nh; y++)
                for (int x = 0; x < nw; x++)
                    for (int c = 0; c < 4; c++)
                    {
                        int s = 0, n = 0;
                        for (int dy = 0; dy < 2; dy++) for (int dx = 0; dx < 2; dx++) { int sx = Math.Min(w - 1, 2 * x + dx), sy = Math.Min(h - 1, 2 * y + dy); s += src[(sy * w + sx) * 4 + c]; n++; }
                        o[(y * nw + x) * 4 + c] = (byte)((s + n / 2) / n);
                    }
            return o;
        }

        // Codifica un nivel; devuelve los bloques/píxeles en orden lineal (filas de bloques)
        public static byte[] Encode(string fmt, byte[] rgba, int w, int h)
        {
            switch (fmt)
            {
                case "RGBA": return (byte[])rgba.Clone();
                case "BGRA": { var o = (byte[])rgba.Clone(); for (int i = 0; i < o.Length; i += 4) (o[i], o[i + 2]) = (o[i + 2], o[i]); return o; }
                case "L8": { var o = new byte[w * h]; for (int i = 0; i < o.Length; i++) o[i] = (byte)((rgba[4 * i] * 77 + rgba[4 * i + 1] * 150 + rgba[4 * i + 2] * 29) >> 8); return o; }
                case "A8": { var o = new byte[w * h]; for (int i = 0; i < o.Length; i++) o[i] = rgba[4 * i + 3]; return o; }
            }
            int bw = (w + 3) / 4, bh = (h + 3) / 4; int bs = fmt is "BC1" or "BC4" ? 8 : 16;
            var outb = new byte[bw * bh * bs]; var blk = new byte[64];
            for (int by = 0; by < bh; by++)
                for (int bx = 0; bx < bw; bx++)
                {
                    for (int y = 0; y < 4; y++) for (int x = 0; x < 4; x++)
                        { int sx = Math.Min(w - 1, bx * 4 + x), sy = Math.Min(h - 1, by * 4 + y); Buffer.BlockCopy(rgba, (sy * w + sx) * 4, blk, (y * 4 + x) * 4, 4); }
                    int o = (by * bw + bx) * bs;
                    switch (fmt)
                    {
                        case "BC1": Bc1(blk, outb, o); break;
                        case "BC2": Bc2Alpha(blk, outb, o); Bc1(blk, outb, o + 8, true); break;
                        case "BC3": Bc4(blk, 3, outb, o); Bc1(blk, outb, o + 8, true); break;
                        case "BC4": Bc4(blk, 0, outb, o); break;
                        case "BC5": Bc4(blk, 0, outb, o); Bc4(blk, 1, outb, o + 8); break;
                        case "BC7": Bc7Mode6(blk, outb, o); break;
                        default: throw new GtaException("No se puede codificar a " + fmt + ".");
                    }
                }
            return outb;
        }

        static int To565(int r, int g, int b) => ((r * 31 + 127) / 255) << 11 | ((g * 63 + 127) / 255) << 5 | ((b * 31 + 127) / 255);
        static (int r, int g, int b) From565(int c) { int r = (c >> 11) & 31, g = (c >> 5) & 63, b = c & 31; return ((r << 3) | (r >> 2), (g << 2) | (g >> 4), (b << 3) | (b >> 2)); }

        // BC1: extremos en el eje principal (por bounding box en el canal de mayor rango), 4 colores
        static void Bc1(byte[] p, byte[] o, int at, bool noAlpha = false)
        {
            bool transp = false; if (!noAlpha) for (int i = 0; i < 16; i++) if (p[i * 4 + 3] < 128) transp = true;
            // eje principal por covarianza aproximada
            double mr = 0, mg = 0, mb = 0; for (int i = 0; i < 16; i++) { mr += p[4 * i]; mg += p[4 * i + 1]; mb += p[4 * i + 2]; }
            mr /= 16; mg /= 16; mb /= 16;
            double crr = 0, cgg = 0, cbb = 0, crg = 0, crb = 0, cgb = 0;
            for (int i = 0; i < 16; i++) { double r = p[4 * i] - mr, g = p[4 * i + 1] - mg, b = p[4 * i + 2] - mb; crr += r * r; cgg += g * g; cbb += b * b; crg += r * g; crb += r * b; cgb += g * b; }
            double vr = 1, vg = 1, vb = 1;
            for (int k = 0; k < 8; k++) { double nr = crr * vr + crg * vg + crb * vb, ng = crg * vr + cgg * vg + cgb * vb, nb = crb * vr + cgb * vg + cbb * vb; double l = Math.Max(Math.Abs(nr), Math.Max(Math.Abs(ng), Math.Abs(nb))); if (l < 1e-9) break; vr = nr / l; vg = ng / l; vb = nb / l; }
            double mn = double.MaxValue, mx = double.MinValue; int imn = 0, imx = 0;
            for (int i = 0; i < 16; i++) { double t = (p[4 * i] - mr) * vr + (p[4 * i + 1] - mg) * vg + (p[4 * i + 2] - mb) * vb; if (t < mn) { mn = t; imn = i; } if (t > mx) { mx = t; imx = i; } }
            int c0 = To565(p[4 * imx], p[4 * imx + 1], p[4 * imx + 2]), c1 = To565(p[4 * imn], p[4 * imn + 1], p[4 * imn + 2]);
            if (transp) { if (c0 > c1) (c0, c1) = (c1, c0); } // modo de 3 colores + transparente
            else { if (c0 < c1) (c0, c1) = (c1, c0); if (c0 == c1) { if (c1 > 0) c1--; else c0++; } }
            var e0 = From565(c0); var e1 = From565(c1); var pal = new (int r, int g, int b)[4]; pal[0] = e0; pal[1] = e1;
            if (c0 > c1) { pal[2] = ((2 * e0.r + e1.r) / 3, (2 * e0.g + e1.g) / 3, (2 * e0.b + e1.b) / 3); pal[3] = ((e0.r + 2 * e1.r) / 3, (e0.g + 2 * e1.g) / 3, (e0.b + 2 * e1.b) / 3); }
            else { pal[2] = ((e0.r + e1.r) / 2, (e0.g + e1.g) / 2, (e0.b + e1.b) / 2); pal[3] = (0, 0, 0); }
            uint idx = 0;
            for (int i = 0; i < 16; i++)
            {
                int best = 0;
                if (transp && p[4 * i + 3] < 128) best = 3;
                else
                {
                    long bd = long.MaxValue; int n = c0 > c1 ? 4 : 3;
                    for (int k = 0; k < n; k++) { long dr = p[4 * i] - pal[k].r, dg = p[4 * i + 1] - pal[k].g, db = p[4 * i + 2] - pal[k].b, d = dr * dr + dg * dg + db * db; if (d < bd) { bd = d; best = k; } }
                }
                idx |= (uint)best << (2 * i);
            }
            o[at] = (byte)c0; o[at + 1] = (byte)(c0 >> 8); o[at + 2] = (byte)c1; o[at + 3] = (byte)(c1 >> 8);
            BitConverter.TryWriteBytes(o.AsSpan(at + 4, 4), idx);
        }

        static void Bc2Alpha(byte[] p, byte[] o, int at)
        {
            ulong v = 0; for (int i = 0; i < 16; i++) v |= (ulong)((p[4 * i + 3] * 15 + 127) / 255) << (4 * i);
            BitConverter.TryWriteBytes(o.AsSpan(at, 8), v);
        }

        // BC4 (un canal): 8 niveles entre mínimo y máximo
        static void Bc4(byte[] p, int ch, byte[] o, int at)
        {
            int mn = 255, mx = 0; for (int i = 0; i < 16; i++) { int v = p[4 * i + ch]; mn = Math.Min(mn, v); mx = Math.Max(mx, v); }
            if (mx == mn) { if (mx < 255) mx++; else mn--; }
            var pal = new int[8]; pal[0] = mx; pal[1] = mn; for (int k = 1; k < 7; k++) pal[k + 1] = ((7 - k) * mx + k * mn) / 7;
            ulong v2 = (ulong)mx | (ulong)mn << 8;
            for (int i = 0; i < 16; i++)
            {
                int val = p[4 * i + ch], best = 0, bd = int.MaxValue;
                for (int k = 0; k < 8; k++) { int d = Math.Abs(val - pal[k]); if (d < bd) { bd = d; best = k; } }
                v2 |= (ulong)best << (16 + 3 * i);
            }
            BitConverter.TryWriteBytes(o.AsSpan(at, 8), v2);
        }

        // BC7 modo 6: RGBA 7 bits + bit p por extremo, índices de 4 bits
        static void Bc7Mode6(byte[] p, byte[] o, int at)
        {
            double[] mean = new double[4]; for (int i = 0; i < 16; i++) for (int c = 0; c < 4; c++) mean[c] += p[4 * i + c] / 16.0;
            double[] axis = new double[4]; for (int c = 0; c < 4; c++) { double mn2 = 255, mx2 = 0; for (int i = 0; i < 16; i++) { mn2 = Math.Min(mn2, p[4 * i + c]); mx2 = Math.Max(mx2, p[4 * i + c]); } axis[c] = mx2 - mn2; }
            // refinar eje con iteraciones de potencia sobre la covarianza
            var cov = new double[4, 4];
            for (int i = 0; i < 16; i++) for (int a = 0; a < 4; a++) for (int b = 0; b < 4; b++) cov[a, b] += (p[4 * i + a] - mean[a]) * (p[4 * i + b] - mean[b]);
            for (int k = 0; k < 8; k++) { var nv = new double[4]; for (int a = 0; a < 4; a++) for (int b = 0; b < 4; b++) nv[a] += cov[a, b] * axis[b]; double l = nv.Max(x => Math.Abs(x)); if (l < 1e-9) break; for (int a = 0; a < 4; a++) axis[a] = nv[a] / l; }
            double tmn = double.MaxValue, tmx = double.MinValue;
            for (int i = 0; i < 16; i++) { double t = 0; for (int c = 0; c < 4; c++) t += (p[4 * i + c] - mean[c]) * axis[c]; tmn = Math.Min(tmn, t); tmx = Math.Max(tmx, t); }
            double al = 0; for (int c = 0; c < 4; c++) al += axis[c] * axis[c]; if (al < 1e-9) al = 1;
            int[] e0 = new int[4], e1 = new int[4];
            for (int c = 0; c < 4; c++) { e0[c] = (int)Math.Clamp(Math.Round(mean[c] + axis[c] * tmn / al), 0, 255); e1[c] = (int)Math.Clamp(Math.Round(mean[c] + axis[c] * tmx / al), 0, 255); }
            // cuantización a 7 bits + p (el bit p común a los 4 canales de cada extremo)
            int[] q0 = new int[4], q1 = new int[4]; int p0 = 0, p1 = 0; long best = long.MaxValue;
            for (int pp0 = 0; pp0 < 2; pp0++) for (int pp1 = 0; pp1 < 2; pp1++)
                {
                    int[] a0 = new int[4], a1 = new int[4];
                    for (int c = 0; c < 4; c++) { a0[c] = Math.Clamp((e0[c] - pp0 + 1) >> 1, 0, 127); a1[c] = Math.Clamp((e1[c] - pp1 + 1) >> 1, 0, 127); }
                    long err = 0; for (int c = 0; c < 4; c++) { int r0 = a0[c] << 1 | pp0, r1 = a1[c] << 1 | pp1; err += (r0 - e0[c]) * (r0 - e0[c]) + (r1 - e1[c]) * (r1 - e1[c]); }
                    if (err < best) { best = err; q0 = a0; q1 = a1; p0 = pp0; p1 = pp1; }
                }
            int[] r0e = new int[4], r1e = new int[4]; for (int c = 0; c < 4; c++) { r0e[c] = q0[c] << 1 | p0; r1e[c] = q1[c] << 1 | p1; }
            int[] w4 = { 0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64 };
            var idx = new int[16];
            for (int i = 0; i < 16; i++)
            {
                long bd = long.MaxValue;
                for (int k = 0; k < 16; k++) { long d = 0; for (int c = 0; c < 4; c++) { int v = (r0e[c] * (64 - w4[k]) + r1e[c] * w4[k] + 32) >> 6; long df = v - p[4 * i + c]; d += df * df; } if (d < bd) { bd = d; idx[i] = k; } }
            }
            // el índice 0 (ancla) debe tener el bit alto a 0: si no, intercambiar extremos
            if ((idx[0] & 8) != 0) { (q0, q1) = (q1, q0); (p0, p1) = (p1, p0); for (int i = 0; i < 16; i++) idx[i] = 15 - idx[i]; }
            UInt128 v128 = 0; int pos = 0;
            void Put(int val, int n) { v128 |= ((UInt128)(uint)val & (((UInt128)1 << n) - 1)) << pos; pos += n; }
            Put(1 << 6, 7);
            for (int c = 0; c < 4; c++) { Put(q0[c], 7); Put(q1[c], 7); }
            Put(p0, 1); Put(p1, 1);
            Put(idx[0], 3); for (int i = 1; i < 16; i++) Put(idx[i], 4);
            BitConverter.TryWriteBytes(o.AsSpan(at, 8), (ulong)v128); BitConverter.TryWriteBytes(o.AsSpan(at + 8, 8), (ulong)(v128 >> 64));
        }
    }
}
