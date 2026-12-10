namespace OpenVI.Core
{
    // Colisiones de GTA VI (.zbn): recurso con un «bound» en la posición 0, con la misma disposición básica que los
    // phBound de GTA V. Se leen la geometría (tipos 4 y 5: vértices i16 × cuanto + centro, polígonos de 16 bytes
    // { u16 marcas, u16, u16 v1, v2, v3, i16 vecinos ×3 }) y los compuestos (tipo 6: hijos con su matriz).
    // Formato estudiado para OpenVI con los archivos del juego; los campos que no se entienden se ignoran.
    public static class Bounds
    {
        sealed class R
        {
            public byte[] d; public int virt;
            public uint U32(int o) => o >= 0 && o + 4 <= d.Length ? Bin.U32(d, o) : throw new GtaException("Colisión: lectura fuera del archivo.");
            public ushort U16(int o) => o >= 0 && o + 2 <= d.Length ? Bin.U16(d, o) : throw new GtaException("Colisión: lectura fuera del archivo.");
            public float F(int o) => BitConverter.Int32BitsToSingle((int)U32(o));
            public int? V(int o) { if (o < 0 || o + 8 > d.Length) return null; ulong p = Bin.U64(d, o); return p >= 0x50000000 && p < 0x50000000 + (ulong)virt ? (int)(p - 0x50000000) : null; }
        }

        public static readonly string[] TypeNames = { "esfera", "cápsula", "?", "caja", "geometría", "geometría BVH", "compuesto", "?", "disco", "cilindro" };

        public static ModelData Read(byte[] d, long virt)
        {
            if (virt <= 0 || virt > d.Length) throw new GtaException("La colisión no tiene bloque virtual.");
            var r = new R { d = d, virt = (int)virt }; var outm = new ModelData();
            Bound(r, 0, null, outm, 0);
            if (outm.Drawables.Count == 0) throw new GtaException("No se encontró geometría de colisión (tipo " + d[0x10] + ").");
            return outm;
        }

        static void Bound(R r, int o, float[] m, ModelData outm, int depth)
        {
            if (depth > 8 || o + 0x80 > r.virt) return;
            byte type = r.d[o + 0x10];
            if (type == 6)
            {
                var kids = r.V(o + 0x70); var mats = r.V(o + 0x78); int n = r.U16(o + 0x98);
                if (kids == null || n == 0 || n > 65535) return;
                for (int i = 0; i < n; i++)
                {
                    var c = r.V(kids.Value + 8 * i); if (c == null) continue;
                    float[] cm = null;
                    if (mats != null && mats.Value + 64 * (i + 1) <= r.virt)
                    {
                        cm = new float[16]; for (int k = 0; k < 16; k++) cm[k] = r.F(mats.Value + 64 * i + 4 * k);
                        cm[3] = cm[7] = cm[11] = 0; cm[15] = 1;   // la 4.ª columna no es parte de la transformación
                    }
                    Bound(r, c.Value, Mul(cm, m), outm, depth + 1);
                }
            }
            else if (type == 4 || type == 5) Geometry(r, o, m, outm);
        }

        static float[] Mul(float[] a, float[] b) // filas: p' = p·a·b
        {
            if (a == null) return b; if (b == null) return a;
            var c = new float[16];
            for (int i = 0; i < 4; i++) for (int j = 0; j < 4; j++) { float s = 0; for (int k = 0; k < 4; k++) s += a[4 * i + k] * b[4 * k + j]; c[4 * i + j] = s; }
            return c;
        }

        static void Geometry(R r, int o, float[] m, ModelData outm)
        {
            var pp = r.V(o + 0x88); var vp = r.V(o + 0xB0); int nv = (int)r.U32(o + 0xD0), np = (int)r.U32(o + 0xD4);
            if (pp == null || vp == null || nv <= 0 || np <= 0 || vp.Value + 6L * nv > r.virt || pp.Value + 16L * np > r.virt) throw new GtaException("Geometría de colisión con punteros no válidos.");
            float qx = r.F(o + 0x90), qy = r.F(o + 0x94), qz = r.F(o + 0x98), cx = r.F(o + 0xA0), cy = r.F(o + 0xA4), cz = r.F(o + 0xA8);
            var pos = new float[3 * nv];
            for (int i = 0; i < nv; i++)
            {
                int v = vp.Value + 6 * i;
                float x = (short)r.U16(v) * qx + cx, y = (short)r.U16(v + 2) * qy + cy, z = (short)r.U16(v + 4) * qz + cz;
                if (m != null) { float x2 = x * m[0] + y * m[4] + z * m[8] + m[12], y2 = x * m[1] + y * m[5] + z * m[9] + m[13], z2 = x * m[2] + y * m[6] + z * m[10] + m[14]; x = x2; y = y2; z = z2; }
                pos[3 * i] = x; pos[3 * i + 1] = y; pos[3 * i + 2] = z;
            }
            var idx = new List<int>(3 * np);
            for (int i = 0; i < np; i++)
            {
                int p = pp.Value + 16 * i; int a = r.U16(p + 4) & 0x7FFF, b = r.U16(p + 6) & 0x7FFF, c = r.U16(p + 8) & 0x7FFF;
                if (a < nv && b < nv && c < nv && a != b && b != c && a != c) { idx.Add(a); idx.Add(b); idx.Add(c); }
            }
            outm.Drawables.Add(new List<Mesh> { new Mesh { Pos = pos, Idx = idx.ToArray(), Shader = -1 } }); outm.Diffuse.Add(new List<ulong?>());
        }
    }
}
