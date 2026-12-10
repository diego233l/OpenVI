// Modelos de GTA VI (.zdr, .zdd, .zft). Port de la lectura de geometría de vicerpf (model.rs, MIT).
// Se leen posiciones, UV 0 y triángulos (meshlets); sin normales ni esqueleto.
namespace OpenVI.Core
{
    public sealed class Mesh { public float[] Pos; public float[] Uv; public int[] Idx; public int Shader; }
    public sealed class ModelData
    {
        public List<List<Mesh>> Drawables = new();
        public List<List<ulong?>> Diffuse = new();   // por pieza: textura difusa (hash) de cada shader
        public IEnumerable<Mesh> All => Drawables.SelectMany(d => d);
        public int Vertices => All.Sum(m => m.Pos.Length / 3);
        public int Triangles => All.Sum(m => m.Idx.Length / 3);

        public string ToObj(string name)
        {
            var sb = new StringBuilder(); sb.AppendLine("# Exportado con OpenVI"); int baseV = 1, k = 0;
            var ci = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var (dr, di) in Drawables.Select((d, i) => (d, i)))
                foreach (var m in dr)
                {
                    sb.AppendLine("o " + name + "_" + di + "_" + (k++));
                    for (int i = 0; i < m.Pos.Length; i += 3) sb.AppendLine(string.Format(ci, "v {0} {1} {2}", m.Pos[i], m.Pos[i + 2], -m.Pos[i + 1]));
                    if (m.Uv != null) for (int i = 0; i < m.Uv.Length; i += 2) sb.AppendLine(string.Format(ci, "vt {0} {1}", m.Uv[i], 1 - m.Uv[i + 1]));
                    for (int i = 0; i + 2 < m.Idx.Length; i += 3)
                    {
                        int a = m.Idx[i] + baseV, b = m.Idx[i + 1] + baseV, c = m.Idx[i + 2] + baseV;
                        sb.AppendLine(m.Uv != null ? $"f {a}/{a} {b}/{b} {c}/{c}" : $"f {a} {b} {c}");
                    }
                    baseV += m.Pos.Length / 3;
                }
            return sb.ToString();
        }
    }

    public static class Model
    {
        sealed class R
        {
            public byte[] d; public int virt;
            public ushort U16(int o) => o >= 0 && o + 2 <= d.Length ? Bin.U16(d, o) : throw new GtaException("Modelo: lectura fuera del archivo.");
            public uint U32(int o) => o >= 0 && o + 4 <= d.Length ? Bin.U32(d, o) : throw new GtaException("Modelo: lectura fuera del archivo.");
            public ulong U64(int o) => o >= 0 && o + 8 <= d.Length ? Bin.U64(d, o) : throw new GtaException("Modelo: lectura fuera del archivo.");
            public float F(int o) => BitConverter.Int32BitsToSingle((int)U32(o));
            public int? V(int o) { if (o < 0 || o + 8 > d.Length) return null; ulong p = Bin.U64(d, o); return p >= 0x50000000 && p < 0x50000000 + (ulong)virt ? (int)(p - 0x50000000) : null; }
            public int? P(int o) { if (o < 0 || o + 8 > d.Length) return null; ulong p = Bin.U64(d, o); return p >= 0x60000000 && p < 0x60000000 + (ulong)(d.Length - virt) ? virt + (int)(p - 0x60000000) : null; }
            public bool GeometryLike(int g)
            {
                var vb = V(g + 8); if (vb == null) return false; var pd = P(vb.Value + 0x18); if (pd == null || pd <= 0) return false;
                if (V(vb.Value + 0x40) == null) return false; var ml = V(g + 0x40); if (ml == null) return false; var mb = V(ml.Value); if (mb == null) return false;
                return P(mb.Value + 0x18) != null;
            }
            public List<int> Models(int l)
            {
                var a = V(l); if (a == null || l + 10 > d.Length) return null; int n = Bin.U16(d, l + 8);
                if (n == 0 || n > 64) return null;
                var ms = new List<int>();
                for (int i = 0; i < n; i++) { var m = V(a.Value + 8 * i); if (m == null) return null; ms.Add(m.Value); }
                foreach (var m in ms)
                {
                    var ga = V(m + 8); if (ga == null || m + 0x12 > d.Length) return null; int gn = Bin.U16(d, m + 0x10);
                    if (gn == 0 || gn > 1024) return null;
                    for (int i = 0; i < gn; i++) { var g = V(ga.Value + 8 * i); if (g == null || !GeometryLike(g.Value)) return null; }
                }
                return ms;
            }
        }

        public static bool IsModelExt(string ext) => ext is "zdr" or "zdd" or "zft" or "zvert";

        /// <summary>Un .zvert: diccionario de búferes de vértices sueltos (punteros en +0x10, cuántos en +0x18), sin
        /// triángulos propios; cada búfer sale como una nube de puntos (vicerpf model.rs, vertex_sets).</summary>
        public static ModelData ReadVertexSets(byte[] d, long virt)
        {
            if (virt <= 0 || virt > d.Length) throw new GtaException("El búfer de vértices no tiene bloque virtual.");
            var r = new R { d = d, virt = (int)virt }; var outm = new ModelData();
            var a = r.V(0x10); int n = r.U16(0x18);
            if (a == null || n == 0 || n > 65535) throw new GtaException("No es un diccionario de búferes de vértices.");
            for (int i = 0; i < n; i++)
            {
                var vb = r.V(a.Value + 8 * i) ?? throw new GtaException("Puntero de búfer de vértices no válido.");
                var vd = r.P(vb + 0x18) ?? throw new GtaException("Los vértices no están en el bloque físico.");
                var decl = r.V(vb + 0x40) ?? throw new GtaException("Búfer de vértices sin declaración.");
                if (decl + 0x138 > r.virt) throw new GtaException("Declaración de vértices fuera del bloque virtual.");
                int start = (int)r.U32(decl), bytes = (int)r.U32(vb + 8) * r.U16(vb + 0xC);
                int end = bytes;
                for (int st = 1; st < 52; st++) if (d[decl + 0xD0 + st] != 0) { int o = (int)r.U32(decl + 4 * st); if (o > start && o < end) end = o; }
                int size = Math.Max((int)d[decl + 0xD0], 1);
                var pos = Positions(r, vd, decl, Math.Max(end - start, 0) / size);
                outm.Drawables.Add(new List<Mesh> { new Mesh { Pos = pos, Idx = Array.Empty<int>(), Shader = -1 } }); outm.Diffuse.Add(new List<ulong?>());
            }
            return outm;
        }

        public static ModelData Read(byte[] d, long virt)
        {
            if (virt <= 0 || virt > d.Length) throw new GtaException("El modelo no tiene bloque virtual.");
            var r = new R { d = d, virt = (int)virt }; var outm = new ModelData(); string firstErr = null; List<ulong?> firstShaders = null;
            for (int o = 0; o + 0x60 < virt; o += 16)
            {
                var l = r.V(o + 0x50); if (l == null) continue;
                var models = r.Models(l.Value); if (models == null) continue;
                ulong sgp = r.U64(o + 0x10); List<ulong?> diffuse;
                if (r.V(o + 0x10) is int sg) { try { diffuse = Shaders(r, sg); } catch (GtaException) { diffuse = new(); } }
                else if (sgp == 0) diffuse = firstShaders ?? new();
                else continue;
                firstShaders ??= diffuse;
                var meshes = new List<Mesh>();
                foreach (var m in models)
                {
                    int ga = r.V(m + 8).Value, gn = r.U16(m + 0x10); var map = r.V(m + 0x20);
                    for (int i = 0; i < gn; i++)
                    {
                        int shader = map != null ? r.U16(map.Value + 2 * i) : 0;
                        try { meshes.Add(Geometry(r, r.V(ga + 8 * i).Value, shader)); } catch (GtaException e) { firstErr ??= e.Message; }
                    }
                }
                if (meshes.Count > 0) { outm.Drawables.Add(meshes); outm.Diffuse.Add(diffuse); }
            }
            if (outm.Drawables.Count == 0) throw new GtaException("No se encontró geometría en este modelo." + (firstErr != null ? " (" + firstErr + ")" : ""));
            return outm;
        }

        const uint DIFFUSE = 0xC8E8C282;
        static List<ulong?> Shaders(R r, int sg)
        {
            var a = r.V(sg + 0x10); int n = r.U16(sg + 0x18); var outl = new List<ulong?>();
            if (a == null) return outl;
            for (int i = 0; i < n; i++)
            {
                ulong? found = null;
                var sh = r.V(a.Value + 8 * i);
                if (sh != null && r.V(sh.Value + 0x10) is int texs && r.V(sh.Value + 0x20) is int prm && prm + 2 <= r.d.Length)
                {
                    int count = r.d[prm + 1];
                    for (int k = 0; k < count; k++)
                    {
                        int e = prm + 8 + 8 * k; if (e + 8 > r.d.Length || r.U32(e) != DIFFUSE) continue;
                        var t = r.V(texs + 8 * (int)(r.U32(e + 4) / 4)); if (t == null) continue;
                        var nm = r.V(t.Value + 0x30); if (nm == null) continue;
                        found = r.U64(nm.Value + 8); break;
                    }
                }
                outl.Add(found);
            }
            return outl;
        }

        static Mesh Geometry(R r, int g, int shader)
        {
            int vb = r.V(g + 8) ?? throw new GtaException("Sin búfer de vértices.");
            int vd = r.P(vb + 0x18) ?? throw new GtaException("Vértices fuera del bloque físico.");
            int decl = r.V(vb + 0x40) ?? throw new GtaException("Sin declaración de vértices.");
            int ml = r.V(r.V(g + 0x40) ?? throw new GtaException("Sin meshlets.")) ?? throw new GtaException("Sin búfer de meshlets.");
            int md = r.P(ml + 0x18) ?? throw new GtaException("Meshlets fuera del bloque físico.");
            long mdLen = (long)r.U32(ml + 8) * r.U16(ml + 0xC);
            int cnt = r.U16(md); int ntri = (int)r.U32(md + 4), nref = (int)r.U32(md + 8);
            int tris = md + 12 + 16 * cnt, refs = tris + 4 * ntri;
            bool wide = 12L + 16L * cnt + 4L * ntri + 2L * nref > Math.Max(1, mdLen) && mdLen > 0;
            int Rf(int i) => wide ? (int)r.U32(refs + 4 * i) : r.U16(refs + 2 * i);
            var starts = new (int v, int t)[cnt]; (int, int) last = (0, 0);
            for (int k = 0; k < cnt; k++)
            {
                int v = r.U16(md + 12 + 16 * k + 4), t = r.U16(md + 12 + 16 * k + 6);
                while (v < last.Item1) v += 1 << 16; while (t < last.Item2) t += 1 << 16;
                starts[k] = (v, t); last = (v, t);
            }
            var idx = new List<int>(3 * ntri);
            for (int k = 0; k < cnt; k++)
            {
                var (vb0, t0) = starts[k]; var (vb1, t1) = k + 1 < cnt ? starts[k + 1] : (nref, ntri);
                if (!(t0 <= t1 && t1 <= ntri && vb0 <= vb1 && vb1 <= nref)) throw new GtaException("Meshlet " + k + " fuera de rango.");
                for (int t = t0; t < t1; t++)
                {
                    uint w = r.U32(tris + 4 * t);
                    foreach (var l in new[] { w & 127, (w >> 7) & 127, (w >> 14) & 127 })
                    { if (l >= vb1 - vb0) throw new GtaException("Índice de meshlet fuera de rango."); idx.Add(Rf(vb0 + (int)l)); }
                }
            }
            int n = idx.Count == 0 ? 0 : idx.Max() + 1;
            var pos = Positions(r, vd, decl, n);
            byte us = r.d[decl + 0xD0 + 28], ut = r.d[decl + 0x104 + 28]; int uv0 = vd + (int)r.U32(decl + 4 * 28);
            float[] uv = null;
            if (us == 4 && ut == 0x26) { uv = new float[2 * n]; for (int i = 0; i < n; i++) { uv[2 * i] = (short)r.U16(uv0 + 4 * i) / 8192f; uv[2 * i + 1] = (short)r.U16(uv0 + 4 * i + 2) / 8192f; } }
            else if (us == 8 && ut == 0x10) { uv = new float[2 * n]; for (int i = 0; i < n; i++) { uv[2 * i] = r.F(uv0 + 8 * i); uv[2 * i + 1] = r.F(uv0 + 8 * i + 4); } }
            return new Mesh { Pos = pos, Uv = uv, Idx = idx.ToArray(), Shader = shader };
        }

        static float[] Positions(R r, int vd, int decl, int n)
        {
            if (decl + 0x138 > r.virt) throw new GtaException("Declaración de vértices fuera del bloque virtual.");
            byte ps = r.d[decl + 0xD0], pt = r.d[decl + 0x104]; int pos = vd + (int)r.U32(decl);
            var outp = new float[3 * n];
            if (ps == 8 && pt == 0x10)
            {
                float[] o = { r.F(vd + 0x60), r.F(vd + 0x64), r.F(vd + 0x68) }, s = { r.F(vd + 0x70), r.F(vd + 0x74), r.F(vd + 0x78) };
                int[] order = r.U32(vd + 0x6C) switch { 0 => new[] { 2, 1, 0 }, 1 => new[] { 1, 2, 0 }, 2 => new[] { 0, 1, 2 }, var m => throw new GtaException("Orden de ejes " + m + " desconocido.") };
                var v = new float[3];
                for (int i = 0; i < n; i++)
                {
                    ulong q = r.U64(pos + 8 * i);
                    float f0 = (q >> 8) & 0xFFFFFF, f1 = (((q >> 32) & 0xFFFF) << 8) | (q & 0xFF), f2 = q >> 48;
                    v[0] = f0 * s[0] + o[0]; v[1] = f1 * s[1] + o[1]; v[2] = f2 * s[2] + o[2];
                    outp[3 * i] = v[order[0]]; outp[3 * i + 1] = v[order[1]]; outp[3 * i + 2] = v[order[2]];
                }
            }
            else if (ps == 12 && pt == 6) { for (int i = 0; i < 3 * n; i++) outp[i] = r.F(pos + 4 * i); }
            else throw new GtaException("Posiciones de " + ps + " bytes con formato 0x" + pt.ToString("x") + ": desconocidas.");
            return outp;
        }
    }
}
