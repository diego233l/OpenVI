using System;

namespace OpenVI.Core
{
    // Decodificadores de texturas. BC7 portado de bcdec (c) 2022 Sergii Kudlai, MIT.
    // Salida: RGBA de 8 bits.
    public static partial class Bc
    {
        public static bool IsBlock(string f) => f.StartsWith("BC");
        public static int BlockBytes(string f) => (f == "BC1" || f == "BC4") ? 8 : 16;
        public static int Bpp(string f) => f switch { "RGBA" or "BGRA" or "R32F" or "RGB10A2" or "RG16F" => 4, "RGBA16F" => 8, "BGR5A1" or "R16F" or "R16" or "RG8" => 2, _ => 1 };

        public static int MipSize(string f, int w, int h)
        {
            if (IsBlock(f)) return Math.Max(1, (w + 3) >> 2) * Math.Max(1, (h + 3) >> 2) * BlockBytes(f);
            return w * h * Bpp(f);
        }

        static void Rgb565(int c, int[] o)
        {
            int r = (c >> 11) & 31, g = (c >> 5) & 63, b = c & 31;
            o[0] = (r << 3) | (r >> 2); o[1] = (g << 2) | (g >> 4); o[2] = (b << 3) | (b >> 2);
        }

        static void ColorBlock(byte[] s, int o, byte[] blk, bool four)
        {
            int c0 = s[o] | (s[o + 1] << 8), c1 = s[o + 2] | (s[o + 3] << 8);
            var p = new int[4][]; for (int i = 0; i < 4; i++) p[i] = new[] { 0, 0, 0, 255 };
            Rgb565(c0, p[0]); Rgb565(c1, p[1]);
            if (c0 > c1 || four)
                for (int k = 0; k < 3; k++) { p[2][k] = (2 * p[0][k] + p[1][k]) / 3; p[3][k] = (p[0][k] + 2 * p[1][k]) / 3; }
            else { for (int k = 0; k < 3; k++) p[2][k] = (p[0][k] + p[1][k]) / 2; p[3] = new[] { 0, 0, 0, 0 }; }
            for (int i = 0; i < 16; i++)
            {
                int idx = (s[o + 4 + (i >> 2)] >> ((i & 3) * 2)) & 3; var c = p[idx];
                blk[i * 4] = (byte)c[0]; blk[i * 4 + 1] = (byte)c[1]; blk[i * 4 + 2] = (byte)c[2]; blk[i * 4 + 3] = (byte)c[3];
            }
        }

        static void AlphaBlock(byte[] s, int o, byte[] outb, int chan)
        {
            int a0 = s[o], a1 = s[o + 1]; var pal = new int[8]; pal[0] = a0; pal[1] = a1;
            if (a0 > a1) for (int i = 2; i < 8; i++) pal[i] = ((8 - i) * a0 + (i - 1) * a1) / 7;
            else { for (int i = 2; i < 6; i++) pal[i] = ((6 - i) * a0 + (i - 1) * a1) / 5; pal[6] = 0; pal[7] = 255; }
            int lo = s[o + 2] | (s[o + 3] << 8) | (s[o + 4] << 16), hi = s[o + 5] | (s[o + 6] << 8) | (s[o + 7] << 16);
            for (int i = 0; i < 16; i++) { int v = i < 8 ? (lo >> (3 * i)) & 7 : (hi >> (3 * (i - 8))) & 7; outb[i * 4 + chan] = (byte)pal[v]; }
        }

        static readonly int[][] W = { null, null, new[] { 0, 21, 43, 64 }, new[] { 0, 9, 18, 27, 37, 46, 55, 64 },
            new[] { 0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64 } };
        static readonly int[] CB = { 4, 6, 5, 7, 5, 7, 7, 5 }, AB = { 0, 0, 0, 0, 6, 8, 7, 5 };

        static void Bc7Block(byte[] s, int o, byte[] blk)
        {
            int pos = 0;
            int Bit() { int v = (s[o + (pos >> 3)] >> (pos & 7)) & 1; pos++; return v; }
            int Bits(int n) { int v = 0; for (int i = 0; i < n; i++) v |= Bit() << i; return v; }
            int mode = 0; while (mode < 8 && Bit() == 0) mode++;
            if (mode >= 8) { Array.Clear(blk, 0, 64); return; }
            int partition = 0, np = 1, rotation = 0, isb = 0;
            if (mode == 0 || mode == 1 || mode == 2 || mode == 3 || mode == 7) { np = (mode == 0 || mode == 2) ? 3 : 2; partition = Bits(mode == 0 ? 4 : 6); }
            int ne = np * 2;
            if (mode == 4 || mode == 5) { rotation = Bits(2); if (mode == 4) isb = Bit(); }
            var ep = new int[ne, 4];
            for (int c = 0; c < 3; c++) for (int j = 0; j < ne; j++) ep[j, c] = Bits(CB[mode]);
            if (AB[mode] > 0) for (int j = 0; j < ne; j++) ep[j, 3] = Bits(AB[mode]);
            int hasP = (0b11001011 >> mode) & 1;
            if (hasP == 1)
            {
                for (int i = 0; i < ne; i++) for (int k = 0; k < 4; k++) ep[i, k] <<= 1;
                if (mode == 1) { int a = Bit(), b = Bit(); for (int k = 0; k < 3; k++) { ep[0, k] |= a; ep[1, k] |= a; ep[2, k] |= b; ep[3, k] |= b; } }
                else for (int i = 0; i < ne; i++) { int p = Bit(); for (int k = 0; k < 4; k++) ep[i, k] |= p; }
            }
            for (int i = 0; i < ne; i++)
            {
                int j = CB[mode] + hasP;
                for (int k = 0; k < 3; k++) { ep[i, k] = (ep[i, k] << (8 - j)) & 0xFF; ep[i, k] |= ep[i, k] >> j; }
                if (AB[mode] > 0) { j = AB[mode] + hasP; ep[i, 3] = (ep[i, 3] << (8 - j)) & 0xFF; ep[i, 3] |= ep[i, 3] >> j; }
                else ep[i, 3] = 255;
            }
            int ib = (mode == 0 || mode == 1) ? 3 : (mode == 6 ? 4 : 2), ib2 = mode == 4 ? 3 : (mode == 5 ? 2 : 0);
            int[] w1 = W[ib], w2 = ib2 > 0 ? W[ib2] : null;
            int Pset(int i) => np == 1 ? (i == 0 ? 128 : 0) : P[(np - 2) * 1024 + partition * 16 + i];
            var idx = new int[16];
            for (int i = 0; i < 16; i++) { int n = ib; if ((Pset(i) & 0x80) != 0) n--; idx[i] = Bits(n); }
            static int Ip(int a, int b, int[] w, int x) => (a * (64 - w[x]) + b * w[x] + 32) >> 6;
            for (int i = 0; i < 16; i++)
            {
                int sb = Pset(i) & 3, e0 = sb * 2, e1 = sb * 2 + 1, x = idx[i]; int r, g, b, a;
                if (ib2 == 0) { r = Ip(ep[e0, 0], ep[e1, 0], w1, x); g = Ip(ep[e0, 1], ep[e1, 1], w1, x); b = Ip(ep[e0, 2], ep[e1, 2], w1, x); a = Ip(ep[e0, 3], ep[e1, 3], w1, x); }
                else
                {
                    int x2 = Bits(i != 0 ? ib2 : ib2 - 1);
                    if (isb == 0) { r = Ip(ep[e0, 0], ep[e1, 0], w1, x); g = Ip(ep[e0, 1], ep[e1, 1], w1, x); b = Ip(ep[e0, 2], ep[e1, 2], w1, x); a = Ip(ep[e0, 3], ep[e1, 3], w2, x2); }
                    else { r = Ip(ep[e0, 0], ep[e1, 0], w2, x2); g = Ip(ep[e0, 1], ep[e1, 1], w2, x2); b = Ip(ep[e0, 2], ep[e1, 2], w2, x2); a = Ip(ep[e0, 3], ep[e1, 3], w1, x); }
                }
                if (rotation == 1) (a, r) = (r, a); else if (rotation == 2) (a, g) = (g, a); else if (rotation == 3) (a, b) = (b, a);
                blk[i * 4] = (byte)r; blk[i * 4 + 1] = (byte)g; blk[i * 4 + 2] = (byte)b; blk[i * 4 + 3] = (byte)a;
            }
        }

        public static byte[] Decode(string fmt, byte[] src, int off, int w, int h, int rowPitch = 0)
        {
            var img = new byte[w * h * 4];
            if (IsBlock(fmt))
            {
                int bw = Math.Max(1, (w + 3) >> 2), bh = Math.Max(1, (h + 3) >> 2), bs = BlockBytes(fmt), o = off;
                var blk = new byte[64]; var h6 = new ushort[48];
                for (int by = 0; by < bh; by++)
                    for (int bx = 0; bx < bw; bx++)
                    {
                        if (o + bs > src.Length) return img;
                        switch (fmt)
                        {
                            case "BC1": ColorBlock(src, o, blk, false); break;
                            case "BC2":
                                ColorBlock(src, o + 8, blk, true);
                                for (int i = 0; i < 16; i++) blk[i * 4 + 3] = (byte)(((src[o + (i >> 1)] >> ((i & 1) * 4)) & 15) * 17);
                                break;
                            case "BC3": ColorBlock(src, o + 8, blk, true); AlphaBlock(src, o, blk, 3); break;
                            case "BC4":
                                AlphaBlock(src, o, blk, 0);
                                for (int i = 0; i < 16; i++) { blk[i * 4 + 1] = blk[i * 4 + 2] = blk[i * 4]; blk[i * 4 + 3] = 255; }
                                break;
                            case "BC5":
                                AlphaBlock(src, o, blk, 0); AlphaBlock(src, o + 8, blk, 1);
                                for (int i = 0; i < 16; i++)
                                {
                                    double nx = blk[i * 4] / 127.5 - 1, ny = blk[i * 4 + 1] / 127.5 - 1;
                                    blk[i * 4 + 2] = (byte)Math.Round((Math.Sqrt(Math.Max(0, 1 - nx * nx - ny * ny)) + 1) * 127.5); blk[i * 4 + 3] = 255;
                                }
                                break;
                            case "BC7": Bc7Block(src, o, blk); break;
                            case "BC6H": case "BC6HS":
                                {
                                    Bc6h.Block(src, o, h6, fmt == "BC6HS" ? 1 : 0);
                                    for (int i = 0; i < 16; i++)
                                        for (int c = 0; c < 3; c++)
                                        {
                                            float v = Math.Max(0, Bc6h.Half(h6[i * 3 + c])); v = v / (1 + v); // tonemap Reinhard
                                            blk[i * 4 + c] = (byte)Math.Min(255, (int)(MathF.Pow(v, 1 / 2.2f) * 255 + 0.5f));
                                        }
                                    for (int i = 0; i < 16; i++) blk[i * 4 + 3] = 255;
                                    break;
                                }
                        }
                        for (int y = 0; y < 4; y++)
                        {
                            int py = by * 4 + y; if (py >= h) break;
                            for (int x = 0; x < 4; x++)
                            {
                                int px = bx * 4 + x; if (px >= w) continue;
                                Buffer.BlockCopy(blk, (y * 4 + x) * 4, img, (py * w + px) * 4, 4);
                            }
                        }
                        o += bs;
                    }
                return img;
            }
            int bpp = Bpp(fmt), pitch = rowPitch >= w * bpp ? rowPitch : w * bpp;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int s = off + y * pitch + x * bpp, d = (y * w + x) * 4;
                    if (s + bpp > src.Length) return img;
                    switch (fmt)
                    {
                        case "RGBA": img[d] = src[s]; img[d + 1] = src[s + 1]; img[d + 2] = src[s + 2]; img[d + 3] = src[s + 3]; break;
                        case "BGRA": img[d] = src[s + 2]; img[d + 1] = src[s + 1]; img[d + 2] = src[s]; img[d + 3] = src[s + 3]; break;
                        case "L8": img[d] = img[d + 1] = img[d + 2] = src[s]; img[d + 3] = 255; break;
                        case "A8": img[d] = img[d + 1] = img[d + 2] = 255; img[d + 3] = src[s]; break;
                        case "RGBA16F":
                            for (int c = 0; c < 4; c++) { float f = (float)BitConverter.UInt16BitsToHalf((ushort)(src[s + 2 * c] | src[s + 2 * c + 1] << 8)); if (c < 3) f = f / (1 + f); img[d + c] = (byte)Math.Clamp(MathF.Pow(Math.Max(f, 0), c < 3 ? 1 / 2.2f : 1) * 255 + 0.5f, 0, 255); }
                            break;
                        case "R16F": { float f = (float)BitConverter.UInt16BitsToHalf((ushort)(src[s] | src[s + 1] << 8)); img[d] = img[d + 1] = img[d + 2] = (byte)Math.Clamp(f * 255 + 0.5f, 0, 255); img[d + 3] = 255; break; }
                        case "RG16F": { for (int c = 0; c < 2; c++) { float f = (float)BitConverter.UInt16BitsToHalf((ushort)(src[s + 2 * c] | src[s + 2 * c + 1] << 8)); img[d + c] = (byte)Math.Clamp((f * 0.5f + 0.5f) * 255 + 0.5f, 0, 255); } img[d + 2] = 0; img[d + 3] = 255; break; }
                        case "R16": img[d] = img[d + 1] = img[d + 2] = src[s + 1]; img[d + 3] = 255; break;
                        case "RG8": img[d] = src[s]; img[d + 1] = src[s + 1]; img[d + 2] = 0; img[d + 3] = 255; break;
                        case "R32F": { float f = BitConverter.ToSingle(src, s); img[d] = img[d + 1] = img[d + 2] = (byte)Math.Clamp(f * 255 + 0.5f, 0, 255); img[d + 3] = 255; break; }
                        case "RGB10A2": { uint v = BitConverter.ToUInt32(src, s); img[d] = (byte)((v & 1023) >> 2); img[d + 1] = (byte)(((v >> 10) & 1023) >> 2); img[d + 2] = (byte)(((v >> 20) & 1023) >> 2); img[d + 3] = (byte)((v >> 30) * 85); break; }
                        case "BGR5A1":
                            {
                                int v = src[s] | (src[s + 1] << 8); int r = (v >> 10) & 31, g = (v >> 5) & 31, b = v & 31;
                                img[d] = (byte)((r << 3) | (r >> 2)); img[d + 1] = (byte)((g << 3) | (g >> 2)); img[d + 2] = (byte)((b << 3) | (b >> 2));
                                img[d + 3] = (byte)((v >> 15) != 0 ? 255 : 0); break;
                            }
                    }
                }
            return img;
        }
    }
}
