using System;

namespace OpenVI.Core
{
    // BC6H portado de bcdec (c) 2022 Sergii Kudlai, licencia MIT
    public static class Bc6h
    {
        static readonly byte[] P6 = { 128,0,1,1,0,0,1,1,0,0,1,1,0,0,1,129,128,0,0,1,0,0,0,1,0,0,0,1,0,0,0,129,128,1,1,1,0,1,1,1,0,1,1,1,0,1,1,129,128,0,0,1,0,0,1,1,0,0,1,1,0,1,1,129,128,0,0,0,0,0,0,1,0,0,0,1,0,0,1,129,128,0,1,1,0,1,1,1,0,1,1,1,1,1,1,129,128,0,0,1,0,0,1,1,0,1,1,1,1,1,1,129,128,0,0,0,0,0,0,1,0,0,1,1,0,1,1,129,128,0,0,0,0,0,0,0,0,0,0,1,0,0,1,129,128,0,1,1,0,1,1,1,1,1,1,1,1,1,1,129,128,0,0,0,0,0,0,1,0,1,1,1,1,1,1,129,128,0,0,0,0,0,0,0,0,0,0,1,0,1,1,129,128,0,0,1,0,1,1,1,1,1,1,1,1,1,1,129,128,0,0,0,0,0,0,0,1,1,1,1,1,1,1,129,128,0,0,0,1,1,1,1,1,1,1,1,1,1,1,129,128,0,0,0,0,0,0,0,0,0,0,0,1,1,1,129,128,0,0,0,1,0,0,0,1,1,1,0,1,1,1,129,128,1,129,1,0,0,0,1,0,0,0,0,0,0,0,0,128,0,0,0,0,0,0,0,129,0,0,0,1,1,1,0,128,1,129,1,0,0,1,1,0,0,0,1,0,0,0,0,128,0,129,1,0,0,0,1,0,0,0,0,0,0,0,0,128,0,0,0,1,0,0,0,129,1,0,0,1,1,1,0,128,0,0,0,0,0,0,0,129,0,0,0,1,1,0,0,128,1,1,1,0,0,1,1,0,0,1,1,0,0,0,129,128,0,129,1,0,0,0,1,0,0,0,1,0,0,0,0,128,0,0,0,1,0,0,0,129,0,0,0,1,1,0,0,128,1,129,0,0,1,1,0,0,1,1,0,0,1,1,0,128,0,129,1,0,1,1,0,0,1,1,0,1,1,0,0,128,0,0,1,0,1,1,1,129,1,1,0,1,0,0,0,128,0,0,0,1,1,1,1,129,1,1,1,0,0,0,0,128,1,129,1,0,0,0,1,1,0,0,0,1,1,1,0,128,0,129,1,1,0,0,1,1,0,0,1,1,1,0,0 };
        static readonly int[,] ABC = { { 10, 7, 11, 11, 11, 9, 8, 8, 8, 6, 10, 11, 12, 16 }, { 5, 6, 5, 4, 4, 5, 6, 5, 5, 6, 10, 9, 8, 4 },
            { 5, 6, 4, 5, 4, 5, 5, 6, 5, 6, 10, 9, 8, 4 }, { 5, 6, 4, 4, 5, 5, 5, 5, 6, 6, 10, 9, 8, 4 } };
        static readonly int[] aWeight3 = { 0, 9, 18, 27, 37, 46, 55, 64 }, aWeight4 = { 0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64 };
        static int ExtendSign(int val, int bits) => (val << (32 - bits)) >> (32 - bits);
        static int TransformInverse(int val, int a0, int bits, int isSigned) { val = (val + a0) & ((1 << bits) - 1); if (isSigned != 0) val = ExtendSign(val, bits); return val; }
        static int Unquantize(int val, int bits, int isSigned)
        {
            int unq, s = 0;
            if (isSigned == 0)
            {
                if (bits >= 15) unq = val; else if (val == 0) unq = 0; else if (val == ((1 << bits) - 1)) unq = 0xFFFF; else unq = ((val << 16) + 0x8000) >> bits;
            }
            else
            {
                if (bits >= 16) unq = val;
                else
                {
                    if (val < 0) { s = 1; val = -val; }
                    if (val == 0) unq = 0; else if (val >= ((1 << (bits - 1)) - 1)) unq = 0x7FFF; else unq = ((val << 15) + 0x4000) >> (bits - 1);
                    if (s != 0) unq = -unq;
                }
            }
            return unq;
        }
        static int Ip(int a, int b, int[] w, int i) => (a * (64 - w[i]) + b * w[i] + 32) >> 6;
        static ushort FinishUnquantize(int val, int isSigned)
        {
            if (isSigned == 0) return (ushort)((val * 31) >> 6);
            val = val < 0 ? -(((-val) * 31) >> 5) : (val * 31) >> 5;
            int s = 0; if (val < 0) { s = 0x8000; val = -val; }
            return (ushort)(s | val);
        }

        // Devuelve 16 píxeles x 3 canales en media precisión
        public static void Block(byte[] src, int o, ushort[] outp, int isSigned)
        {
            int pos = 0;
            int Bit() { int v = (src[o + (pos >> 3)] >> (pos & 7)) & 1; pos++; return v; }
            int Bits(int n) { int v = 0; for (int k = 0; k < n; k++) v |= Bit() << k; return v; }
            int BitsR(int n) { int bits = Bits(n), res = 0; while (n-- > 0) { res <<= 1; res |= bits & 1; bits >>= 1; } return res; }
            int mode, partition, numPartitions, i, j, partitionSet, indexBits, index, ep_i, actualBits0Mode;
            int[] r = new int[4], g = new int[4], b = new int[4]; int[] weights;
            mode = Bits(2);
            if (mode > 1) mode |= Bits(3) << 2;
            partition = 0;
    switch (mode) {
        
        case 0b00: {
            
            g[2] |= Bit() << 4;       
            b[2] |= Bit() << 4;       
            b[3] |= Bit() << 4;       
            r[0] |= Bits(10);       
            g[0] |= Bits(10);       
            b[0] |= Bits(10);       
            r[1] |= Bits(5);        
            g[3] |= Bit() << 4;       
            g[2] |= Bits(4);        
            g[1] |= Bits(5);        
            b[3] |= Bit();            
            g[3] |= Bits(4);        
            b[1] |= Bits(5);        
            b[3] |= Bit() << 1;       
            b[2] |= Bits(4);        
            r[2] |= Bits(5);        
            b[3] |= Bit() << 2;       
            r[3] |= Bits(5);        
            b[3] |= Bit() << 3;       
            partition = Bits(5);    
            mode = 0;
        } break;

        
        case 0b01: {
            
            g[2] |= Bit() << 5;       
            g[3] |= Bit() << 4;       
            g[3] |= Bit() << 5;       
            r[0] |= Bits(7);        
            b[3] |= Bit();            
            b[3] |= Bit() << 1;       
            b[2] |= Bit() << 4;       
            g[0] |= Bits(7);        
            b[2] |= Bit() << 5;       
            b[3] |= Bit() << 2;       
            g[2] |= Bit() << 4;       
            b[0] |= Bits(7);        
            b[3] |= Bit() << 3;       
            b[3] |= Bit() << 5;       
            b[3] |= Bit() << 4;       
            r[1] |= Bits(6);        
            g[2] |= Bits(4);        
            g[1] |= Bits(6);        
            g[3] |= Bits(4);        
            b[1] |= Bits(6);        
            b[2] |= Bits(4);        
            r[2] |= Bits(6);        
            r[3] |= Bits(6);        
            partition = Bits(5);    
            mode = 1;
        } break;

        
        case 0b00010: {
            
            r[0] |= Bits(10);       
            g[0] |= Bits(10);       
            b[0] |= Bits(10);       
            r[1] |= Bits(5);        
            r[0] |= Bit() << 10;      
            g[2] |= Bits(4);        
            g[1] |= Bits(4);        
            g[0] |= Bit() << 10;      
            b[3] |= Bit();            
            g[3] |= Bits(4);        
            b[1] |= Bits(4);        
            b[0] |= Bit() << 10;      
            b[3] |= Bit() << 1;       
            b[2] |= Bits(4);        
            r[2] |= Bits(5);        
            b[3] |= Bit() << 2;       
            r[3] |= Bits(5);        
            b[3] |= Bit() << 3;       
            partition = Bits(5);    
            mode = 2;
        } break;

        
        case 0b00110: {
            
            r[0] |= Bits(10);       
            g[0] |= Bits(10);       
            b[0] |= Bits(10);       
            r[1] |= Bits(4);        
            r[0] |= Bit() << 10;      
            g[3] |= Bit() << 4;       
            g[2] |= Bits(4);        
            g[1] |= Bits(5);        
            g[0] |= Bit() << 10;      
            g[3] |= Bits(4);        
            b[1] |= Bits(4);        
            b[0] |= Bit() << 10;      
            b[3] |= Bit() << 1;       
            b[2] |= Bits(4);        
            r[2] |= Bits(4);        
            b[3] |= Bit();            
            b[3] |= Bit() << 2;       
            r[3] |= Bits(4);        
            g[2] |= Bit() << 4;       
            b[3] |= Bit() << 3;       
            partition = Bits(5);    
            mode = 3;
        } break;

        
        case 0b01010: {
            
            r[0] |= Bits(10);       
            g[0] |= Bits(10);       
            b[0] |= Bits(10);       
            r[1] |= Bits(4);        
            r[0] |= Bit() << 10;      
            b[2] |= Bit() << 4;       
            g[2] |= Bits(4);        
            g[1] |= Bits(4);        
            g[0] |= Bit() << 10;      
            b[3] |= Bit();            
            g[3] |= Bits(4);        
            b[1] |= Bits(5);        
            b[0] |= Bit() << 10;      
            b[2] |= Bits(4);        
            r[2] |= Bits(4);        
            b[3] |= Bit() << 1;       
            b[3] |= Bit() << 2;       
            r[3] |= Bits(4);        
            b[3] |= Bit() << 4;        
            b[3] |= Bit() << 3;       
            partition = Bits(5);    
            mode = 4;
        } break;

        
        case 0b01110: {
            
            r[0] |= Bits(9);        
            b[2] |= Bit() << 4;       
            g[0] |= Bits(9);        
            g[2] |= Bit() << 4;       
            b[0] |= Bits(9);        
            b[3] |= Bit() << 4;       
            r[1] |= Bits(5);        
            g[3] |= Bit() << 4;       
            g[2] |= Bits(4);        
            g[1] |= Bits(5);        
            b[3] |= Bit();            
            g[3] |= Bits(4);        
            b[1] |= Bits(5);        
            b[3] |= Bit() << 1;       
            b[2] |= Bits(4);        
            r[2] |= Bits(5);        
            b[3] |= Bit() << 2;       
            r[3] |= Bits(5);        
            b[3] |= Bit() << 3;       
            partition = Bits(5);    
            mode = 5;
        } break;

        
        case 0b10010: {
            
            r[0] |= Bits(8);        
            g[3] |= Bit() << 4;       
            b[2] |= Bit() << 4;       
            g[0] |= Bits(8);        
            b[3] |= Bit() << 2;       
            g[2] |= Bit() << 4;       
            b[0] |= Bits(8);        
            b[3] |= Bit() << 3;       
            b[3] |= Bit() << 4;       
            r[1] |= Bits(6);        
            g[2] |= Bits(4);        
            g[1] |= Bits(5);        
            b[3] |= Bit();            
            g[3] |= Bits(4);        
            b[1] |= Bits(5);        
            b[3] |= Bit() << 1;       
            b[2] |= Bits(4);        
            r[2] |= Bits(6);        
            r[3] |= Bits(6);        
            partition = Bits(5);    
            mode = 6;
        } break;

        
        case 0b10110: {
            
            r[0] |= Bits(8);        
            b[3] |= Bit();            
            b[2] |= Bit() << 4;       
            g[0] |= Bits(8);        
            g[2] |= Bit() << 5;       
            g[2] |= Bit() << 4;       
            b[0] |= Bits(8);        
            g[3] |= Bit() << 5;       
            b[3] |= Bit() << 4;       
            r[1] |= Bits(5);        
            g[3] |= Bit() << 4;       
            g[2] |= Bits(4);        
            g[1] |= Bits(6);        
            g[3] |= Bits(4);        
            b[1] |= Bits(5);        
            b[3] |= Bit() << 1;       
            b[2] |= Bits(4);        
            r[2] |= Bits(5);        
            b[3] |= Bit() << 2;       
            r[3] |= Bits(5);        
            b[3] |= Bit() << 3;       
            partition = Bits(5);    
            mode = 7;
        } break;

        
        case 0b11010: {
            
            r[0] |= Bits(8);        
            b[3] |= Bit() << 1;       
            b[2] |= Bit() << 4;       
            g[0] |= Bits(8);        
            b[2] |= Bit() << 5;       
            g[2] |= Bit() << 4;       
            b[0] |= Bits(8);        
            b[3] |= Bit() << 5;       
            b[3] |= Bit() << 4;       
            r[1] |= Bits(5);        
            g[3] |= Bit() << 4;       
            g[2] |= Bits(4);        
            g[1] |= Bits(5);        
            b[3] |= Bit();            
            g[3] |= Bits(4);        
            b[1] |= Bits(6);        
            b[2] |= Bits(4);        
            r[2] |= Bits(5);        
            b[3] |= Bit() << 2;       
            r[3] |= Bits(5);        
            b[3] |= Bit() << 3;       
            partition = Bits(5);    
            mode = 8;
        } break;

        
        case 0b11110: {
            
            r[0] |= Bits(6);        
            g[3] |= Bit() << 4;       
            b[3] |= Bit();            
            b[3] |= Bit() << 1;       
            b[2] |= Bit() << 4;       
            g[0] |= Bits(6);        
            g[2] |= Bit() << 5;       
            b[2] |= Bit() << 5;       
            b[3] |= Bit() << 2;       
            g[2] |= Bit() << 4;       
            b[0] |= Bits(6);        
            g[3] |= Bit() << 5;       
            b[3] |= Bit() << 3;       
            b[3] |= Bit() << 5;       
            b[3] |= Bit() << 4;       
            r[1] |= Bits(6);        
            g[2] |= Bits(4);        
            g[1] |= Bits(6);        
            g[3] |= Bits(4);        
            b[1] |= Bits(6);        
            b[2] |= Bits(4);        
            r[2] |= Bits(6);        
            r[3] |= Bits(6);        
            partition = Bits(5);    
            mode = 9;
        } break;

        
        case 0b00011: {
            
            r[0] |= Bits(10);       
            g[0] |= Bits(10);       
            b[0] |= Bits(10);       
            r[1] |= Bits(10);       
            g[1] |= Bits(10);       
            b[1] |= Bits(10);       
            mode = 10;
        } break;

        
        case 0b00111: {
            
            r[0] |= Bits(10);       
            g[0] |= Bits(10);       
            b[0] |= Bits(10);       
            r[1] |= Bits(9);        
            r[0] |= Bit() << 10;      
            g[1] |= Bits(9);        
            g[0] |= Bit() << 10;      
            b[1] |= Bits(9);        
            b[0] |= Bit() << 10;      
            mode = 11;
        } break;

        
        case 0b01011: {
            
            r[0] |= Bits(10);       
            g[0] |= Bits(10);       
            b[0] |= Bits(10);       
            r[1] |= Bits(8);        
            r[0] |= BitsR(2) << 10;
            g[1] |= Bits(8);        
            g[0] |= BitsR(2) << 10;
            b[1] |= Bits(8);        
            b[0] |= BitsR(2) << 10;
            mode = 12;
        } break;

        
        case 0b01111: {
            
            r[0] |= Bits(10);       
            g[0] |= Bits(10);       
            b[0] |= Bits(10);       
            r[1] |= Bits(4);        
            r[0] |= BitsR(6) << 10;
            g[1] |= Bits(4);        
            g[0] |= BitsR(6) << 10;
            b[1] |= Bits(4);        
            b[0] |= BitsR(6) << 10;
            mode = 13;
        } break;

        default: { Array.Clear(outp, 0, 48); return; }
    }

    numPartitions = (mode >= 10) ? 0 : 1;

    actualBits0Mode = ABC[0, mode];
    if (isSigned != 0) {
        r[0] = ExtendSign(r[0], actualBits0Mode);
        g[0] = ExtendSign(g[0], actualBits0Mode);
        b[0] = ExtendSign(b[0], actualBits0Mode);
    }

    
    if ((mode != 9 && mode != 10) || isSigned != 0) {
        for (i = 1; i < (numPartitions + 1) * 2; ++i) {
            r[i] = ExtendSign(r[i], ABC[1, mode]);
            g[i] = ExtendSign(g[i], ABC[2, mode]);
            b[i] = ExtendSign(b[i], ABC[3, mode]);
        }
    }

    if (mode != 9 && mode != 10) {
        for (i = 1; i < (numPartitions + 1) * 2; ++i) {
            r[i] = TransformInverse(r[i], r[0], actualBits0Mode, isSigned);
            g[i] = TransformInverse(g[i], g[0], actualBits0Mode, isSigned);
            b[i] = TransformInverse(b[i], b[0], actualBits0Mode, isSigned);
        }
    }

    for (i = 0; i < (numPartitions + 1) * 2; ++i) {
        r[i] = Unquantize(r[i], actualBits0Mode, isSigned);
        g[i] = Unquantize(g[i], actualBits0Mode, isSigned);
        b[i] = Unquantize(b[i], actualBits0Mode, isSigned);
    }

    weights = (mode >= 10) ? aWeight4 : aWeight3;
    for (i = 0; i < 4; ++i) {
        for (j = 0; j < 4; ++j) {
            partitionSet = (mode >= 10) ? ((i|j) != 0 ? 0 : 128) : P6[partition * 16 + i * 4 + j];

            indexBits = (mode >= 10) ? 4 : 3;
            
            
            if ((partitionSet & 0x80) != 0) {
                indexBits--;
            }
            partitionSet &= 0x01;

            index = Bits(indexBits);

            ep_i = partitionSet * 2;
            outp[(i * 4 + j) * 3 + 0] = FinishUnquantize(
                                            Ip(r[ep_i], r[ep_i+1], weights, index), isSigned);
            outp[(i * 4 + j) * 3 + 1] = FinishUnquantize(
                                            Ip(g[ep_i], g[ep_i+1], weights, index), isSigned);
            outp[(i * 4 + j) * 3 + 2] = FinishUnquantize(
                                            Ip(b[ep_i], b[ep_i+1], weights, index), isSigned);
        }

    }
        }

        public static float Half(ushort h)
        {
            int s = (h >> 15) & 1, e = (h >> 10) & 0x1F, m = h & 0x3FF;
            float v = e == 0 ? m / 1024f / 16384f : e == 31 ? 65504f : (1 + m / 1024f) * MathF.Pow(2, e - 15);
            return s != 0 ? -v : v;
        }
    }
}
