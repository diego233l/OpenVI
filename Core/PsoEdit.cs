using System.Globalization;
using System.Xml;

namespace OpenVI.Core
{
    // Datos PSIN de GTA VI (los de esquema LSCH: data.rpf, .zmt...) a XML y vuelta, para editarlos como en OpenIV.
    // Port de vicerpf src/pso.rs (Ethan Aldrich, MIT). El XML tiene un elemento por valor, en orden; al guardar se
    // recorre igual y solo se escriben, en su sitio, los valores cuyo texto cambió, así que un XML sin editar da los
    // mismos bytes. No se pueden cambiar tamaños de arrays ni referencias.
    public static class PsoEdit
    {
        struct Member { public uint Name, Off, Extra; public byte Ty, Sub; public ushort Ref; }
        struct Leaf { public int At, Len; public byte Ty; public uint Extra; }

        sealed class Doc
        {
            public byte[] D;
            public readonly Dictionary<uint, (uint size, List<Member> mems)> Structs = new();
            public readonly Dictionary<uint, List<(long v, uint name)>> Enums = new();
            public readonly List<(uint type, int at, int len)> Blocks = new();
            // el bloque raíz: el de la estructura raíz 0xDE396FE2 si está; si no, el primero que sea una estructura
            public int Root()
            {
                int i = Blocks.FindIndex(b => b.type == 0xDE396FE2 && Structs.ContainsKey(b.type));
                return i >= 0 ? i : Blocks.FindIndex(b => Structs.ContainsKey(b.type));
            }
        }

        static uint U32(byte[] d, int o) => o + 4 <= d.Length ? BitConverter.ToUInt32(d, o) : throw new GtaException("PSIN: lectura fuera del archivo.");
        static uint BE32(byte[] d, int o) => o + 4 <= d.Length ? (uint)(d[o] << 24 | d[o + 1] << 16 | d[o + 2] << 8 | d[o + 3]) : throw new GtaException("PSIN: lectura fuera del archivo.");
        static ulong U64(byte[] d, int o) => o + 8 <= d.Length ? BitConverter.ToUInt64(d, o) : throw new GtaException("PSIN: lectura fuera del archivo.");
        static bool AllBytes(byte[] d, int o, int n, byte v) { if (o + n > d.Length) return false; for (int i = 0; i < n; i++) if (d[o + i] != v) return false; return true; }

        static int? Size(byte ty) => ty switch
        {
            1 or 16 or 17 or 96 => 1,
            18 or 19 or 32 or 97 => 2,
            20 or 21 or 33 or 74 or 75 or 98 => 4,
            22 or 23 or 48 or 50 or 7 or NAME64 => 8,
            49 or 51 or 52 or 82 or 92 => 16,
            53 => 48,
            54 => 64,
            _ => null,
        };

        // PSO en forma de recurso (.zmt, tablas de textos...): «0DRP» en +0x10, esquemas de estructuras en +0x28
        // (32 bytes cada uno: nombre, firma, ?, puntero a miembros, tamaño, número de miembros; cuántos en u16 +0x48) y
        // regiones en +0x38 ({ tipo, tamaño, puntero }; cuántas en u16 +0x4C). Las referencias son como las de PSIN, con
        // las regiones en lugar de los bloques. Los punteros del recurso son 0x50000000 + posición.
        public static bool IsResourcePso(byte[] d) => d.Length > 0x50 && d[0x10] == '0' && d[0x11] == 'D' && d[0x12] == 'R' && d[0x13] == 'P';

        static Doc ParseResource(byte[] d, long virt)
        {
            // 0x5xxxxxxx: bloque virtual (al principio); 0x6xxxxxxx: bloque físico (detrás del virtual)
            int P(ulong p)
            {
                if (p >= 0x50000000 && p - 0x50000000 < (ulong)(virt > 0 ? virt : d.Length)) return (int)(p - 0x50000000);
                if (virt > 0 && p >= 0x60000000 && (ulong)virt + (p - 0x60000000) < (ulong)d.Length) return (int)(virt + (long)(p - 0x60000000));
                throw new GtaException("Recurso PSO: puntero fuera de rango (0x" + p.ToString("X") + ").");
            }
            var doc = new Doc { D = d };
            int ns = BitConverter.ToUInt16(d, 0x48), nr = BitConverter.ToUInt16(d, 0x4C);
            if (ns == 0 || nr == 0 || ns > 4096 || nr > 4096) return null;
            int s = P(U64(d, 0x28));
            for (int i = 0; i < ns; i++)
            {
                int o = s + 32 * i; uint name = U32(d, o), size = U32(d, o + 24); int cnt = BitConverter.ToUInt16(d, o + 30);
                int mp = cnt > 0 ? P(U64(d, o + 16)) : 0; var mems = new List<Member>();
                for (int j = 0; j < cnt; j++, mp += 16) mems.Add(new Member { Name = U32(d, mp), Off = U32(d, mp + 4), Ty = d[mp + 8], Sub = d[mp + 9], Ref = BitConverter.ToUInt16(d, mp + 10), Extra = U32(d, mp + 12) });
                doc.Structs[name] = (size, mems);
            }
            int r = P(U64(d, 0x38));
            for (int i = 0; i < nr; i++)
            {
                int o = r + 16 * i; uint kind = U32(d, o); int len = (int)U32(d, o + 4); ulong rp = U64(d, o + 8); int at = len == 0 && (rp < 0x50000000 || rp >= 0x70000000) ? 0 : P(rp);
                if (at + len > d.Length) throw new GtaException("Recurso PSO: región fuera del archivo.");
                doc.Blocks.Add((kind, at, len));
            }
            return doc.Root() >= 0 ? doc : null;
        }

        static Doc Parse(byte[] d, long virt = 0)
        {
            if (IsResourcePso(d)) return ParseResource(d, virt);
            if (d.Length < 8 || d[0] != 'P' || d[1] != 'S' || d[2] != 'I' || d[3] != 'N') return null;
            var secs = new Dictionary<string, (int o, int n)>();
            for (int p = 0; p + 8 <= d.Length;)
            {
                int n = (int)BE32(d, p + 4); if (n < 8 || p + n > d.Length) break;
                secs[Encoding.ASCII.GetString(d, p, 4)] = (p, n); p += n;
            }
            if (!secs.TryGetValue("LSCH", out var ls)) return null;
            var doc = new Doc { D = d };
            int bo = ls.o + 8, be = ls.o + ls.n, q = bo; var hdrs = new List<(uint name, uint size, ushort cnt)>();
            while (q + 32 <= be && AllBytes(d, q + 16, 8, 0xAA)) { hdrs.Add((U32(d, q), U32(d, q + 24), BitConverter.ToUInt16(d, q + 30))); q += 32; }
            foreach (var (name, sz, cnt) in hdrs)
            {
                var mems = new List<Member>();
                for (int i = 0; i < cnt; i++)
                {
                    if (q + 16 > be) throw new GtaException("PSIN: esquema LSCH incompleto.");
                    mems.Add(new Member { Name = U32(d, q), Off = U32(d, q + 4), Ty = d[q + 8], Sub = d[q + 9], Ref = BitConverter.ToUInt16(d, q + 10), Extra = U32(d, q + 12) }); q += 16;
                }
                doc.Structs[name] = (sz, mems);
            }
            if (secs.TryGetValue("LENM", out var le))
            {
                int p = le.o + 8, e = le.o + le.n; var eh = new List<(uint name, int count)>();
                while (p + 24 <= e && AllBytes(d, p + 8, 8, 0xEE)) { eh.Add((U32(d, p), (int)U32(d, p + 16))); p += 24; }
                foreach (var (name, count) in eh)
                {
                    var vals = new List<(long, uint)>();
                    for (int i = 0; i < count && p + 16 <= e; i++, p += 16) vals.Add((BitConverter.ToInt64(d, p), (uint)U64(d, p + 8)));
                    doc.Enums[name] = vals;
                }
            }
            var hs = new List<(uint t, int n)>();
            for (int p = 8; p + 16 <= d.Length && AllBytes(d, p + 8, 8, 0xAA); p += 16) hs.Add((U32(d, p), (int)U32(d, p + 4)));
            int at = (8 + 16 * hs.Count + 15) & ~15;
            foreach (var (t, n) in hs)
            {
                if (at + n > d.Length) throw new GtaException("PSIN: bloque fuera del archivo.");
                doc.Blocks.Add((t, at, n)); at = (at + n + 15) & ~15;
            }
            return doc.Root() >= 0 ? doc : null;
        }

        static (uint type, int at)? Reference(Doc doc, ulong r)
        {
            if (r == 0) return null;
            int bi = (int)(r & 0xFFF), off = (int)(r >> 20);
            if (bi < 1 || bi > doc.Blocks.Count) throw new GtaException("PSIN: referencia 0x" + r.ToString("x") + " a un bloque que no existe.");
            var (t, at, n) = doc.Blocks[bi - 1]; if (off > n) throw new GtaException("PSIN: referencia fuera de su bloque.");
            return (t, at + off);
        }

        sealed class Out { public StringBuilder X; public Func<uint, string> Names; public Func<ulong, string> Names64; public readonly List<Leaf> Leaves = new(); }
        const byte NAME64 = 200;   // seudotipo: hash de 64 bits de una ruta (elementos de 8 bytes de tipo 79)

        static string XmlName(Out o, uint h)
        {
            var n = o.Names?.Invoke(h);
            if (n != null && n.Length > 0 && (char.IsAsciiLetter(n[0]) || n[0] == '_') && n.All(c => char.IsAsciiLetterOrDigit(c) || c == '_' || c == '.' || c == '-')) return n;
            return "_0x" + h.ToString("X8");
        }
        static string Esc(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        static void Line(Out o, int depth, string s) { if (o.X != null) o.X.Append(' ', 2 * depth).Append(s).Append('\n'); }

        static void WalkStruct(Doc doc, uint name, int at, int depth, Out o)
        {
            if (depth >= 64) throw new GtaException("PSIN: anidado demasiado profundo.");
            if (!doc.Structs.TryGetValue(name, out var s)) throw new GtaException("PSIN: estructura que no está en el esquema.");
            if (at + s.size > doc.D.Length) throw new GtaException("PSIN: estructura fuera del archivo.");
            var real = s.mems.Where(m => m.Name != 0x100).Select(m => m.Off).ToList();
            foreach (var m in s.mems.Where(m => m.Name != 0x100))
            {
                uint next = real.Where(x => x > m.Off).DefaultIfEmpty(s.size).Min();
                WalkValue(doc, m, s.mems, at + (int)m.Off, (int)(next - m.Off), o.X != null ? XmlName(o, m.Name) : "", depth, o);
            }
        }

        static int? Stride(Doc doc, Member m) => m.Ty switch
        {
            5 => doc.Structs.TryGetValue(m.Extra, out var s) ? (int)s.size : null,
            79 when m.Sub is 5 or 15 => 8,   // elementos de 8 bytes (visto en los .zmt)
            _ => Size(m.Ty),
        };

        static void LeafOut(Doc doc, Out o, int depth, string tag, int at, byte ty, int len, uint extra)
        {
            if (o.X != null) Line(o, depth, "<" + tag + (Size(ty) == null ? " hex=\"1\"" : "") + ">" + Esc(Show(doc, at, ty, len, extra, o.Names, o.Names64)) + "</" + tag + ">");
            o.Leaves.Add(new Leaf { At = at, Ty = ty, Len = len, Extra = extra });
        }

        static void WalkValue(Doc doc, Member m, List<Member> mems, int at, int room, string tag, int depth, Out o)
        {
            int d = depth + 1;
            switch (m.Ty)
            {
                case 5 when doc.Structs.ContainsKey(m.Extra):
                    Line(o, d, "<" + tag + " type=\"" + (o.X != null ? XmlName(o, m.Extra) : "") + "\">");
                    WalkStruct(doc, m.Extra, at, d, o); Line(o, d, "</" + tag + ">"); return;
                case 7:
                    {
                        var r = Reference(doc, U64(doc.D, at));
                        if (r == null) { Line(o, d, "<" + tag + " null=\"1\" />"); return; }
                        if (doc.Structs.ContainsKey(r.Value.type))
                        {
                            Line(o, d, "<" + tag + " type=\"" + (o.X != null ? XmlName(o, r.Value.type) : "") + "\">");
                            WalkStruct(doc, r.Value.type, r.Value.at, d, o); Line(o, d, "</" + tag + ">");
                        }
                        else LeafOut(doc, o, d, tag, at, 0, 8, 0);
                        return;
                    }
                case 80: case 82: case 92:
                    {
                        Member? el = m.Ref < mems.Count && mems[m.Ref].Name == 0x100 ? mems[m.Ref] : null;
                        int count; int? bas;
                        if (m.Ty == 80) { count = (int)m.Extra; bas = at; }
                        else if (m.Ty == 82) { count = BitConverter.ToUInt16(doc.D, at + 8); bas = Reference(doc, U64(doc.D, at))?.at; }
                        else { count = (int)U32(doc.D, at); bas = Reference(doc, U64(doc.D, at + 8))?.at; }
                        int? stride = el != null ? Stride(doc, el.Value) : null;
                        if (el != null && stride != null && bas != null && count > 0)
                        {
                            if (bas.Value + (long)count * stride.Value > doc.D.Length) throw new GtaException("PSIN: array fuera del archivo.");
                            Line(o, d, "<" + tag + " n=\"" + count + "\">");
                            for (int i = 0; i < count; i++) WalkValue(doc, el.Value, mems, bas.Value + i * stride.Value, stride.Value, "Item", d, o);
                            Line(o, d, "</" + tag + ">");
                        }
                        else if (count == 0) Line(o, d, "<" + tag + " n=\"0\" />");
                        else LeafOut(doc, o, d, tag, at, 0, m.Ty == 80 ? room : 16, 0);
                        return;
                    }
            }
            if (m.Ty == 79 && Stride(doc, m) == 8) { LeafOut(doc, o, d, tag, at, NAME64, 8, 0); return; }
            if (Size(m.Ty) is int sz) LeafOut(doc, o, d, tag, at, m.Ty, sz, m.Extra);
            else LeafOut(doc, o, d, tag, at, 0, Math.Min(room, doc.D.Length - at), 0);
        }

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static string F(float f) => f.ToString("R", Inv);

        static string Show(Doc doc, int at, byte ty, int len, uint extra, Func<uint, string> names, Func<ulong, string> names64 = null)
        {
            var b = doc.D;
            string Floats(int n) => string.Join(", ", Enumerable.Range(0, n).Select(i => F(BitConverter.ToSingle(b, at + 4 * i))));
            switch (ty)
            {
                case 1: return b[at] != 0 ? "true" : "false";
                case 16: return ((sbyte)b[at]).ToString(Inv);
                case 17: return b[at].ToString(Inv);
                case 18: return BitConverter.ToInt16(b, at).ToString(Inv);
                case 19: return BitConverter.ToUInt16(b, at).ToString(Inv);
                case 20: return BitConverter.ToInt32(b, at).ToString(Inv);
                case 21: return BitConverter.ToUInt32(b, at).ToString(Inv);
                case 22: return BitConverter.ToInt64(b, at).ToString(Inv);
                case 23: return BitConverter.ToUInt64(b, at).ToString(Inv);
                case 32: return F((float)BitConverter.ToHalf(b, at));
                case 33: return F(BitConverter.ToSingle(b, at));
                case 48: return BitConverter.ToDouble(b, at).ToString("R", Inv);
                case 49: return Floats(3);
                case 50: return Floats(2);
                case 51: case 52: return Floats(4);
                case 53: return Floats(12);
                case 54: return Floats(16);
                case 74: case 75:
                    {
                        uint h = BitConverter.ToUInt32(b, at);
                        var n = h != 0 ? names?.Invoke(h) : null; return n ?? "0x" + h.ToString("X8");
                    }
                case 96: case 97: case 98:
                    {
                        long v = len == 1 ? (sbyte)b[at] : len == 2 ? BitConverter.ToInt16(b, at) : BitConverter.ToInt32(b, at);
                        if (names != null && doc.Enums.TryGetValue(extra, out var vals)) foreach (var e in vals) if (e.v == v) { var n = names(e.name); if (n != null) return n; break; }
                        return v.ToString(Inv);
                    }
                case NAME64:
                    {
                        ulong h = BitConverter.ToUInt64(b, at);
                        var n = h != 0 ? names64?.Invoke(h) : null; return n ?? "0x" + h.ToString("X16");
                    }
                default: return Convert.ToHexString(b, at, len).ToLowerInvariant();
            }
        }

        static byte[] ParseValue(Doc doc, string text, Leaf l)
        {
            var t = text.Trim(); var d = doc.D;
            byte[] Floats(int n, int len)
            {
                var parts = t.Split(',');
                if (parts.Length != n) throw new GtaException("«" + t + "»: hacen falta " + n + " números.");
                var outb = new byte[len]; Buffer.BlockCopy(d, l.At, outb, 0, len);
                for (int i = 0; i < n; i++) BitConverter.GetBytes(PF(parts[i])).CopyTo(outb, 4 * i);
                return outb;
            }
            float PF(string s) => float.TryParse(s.Trim(), NumberStyles.Float, Inv, out var f) ? f : throw new GtaException("«" + s.Trim() + "» no es un número.");
            byte[] Int(bool signed)
            {
                if (!Int128.TryParse(t, NumberStyles.Integer, Inv, out var v)) throw new GtaException("«" + t + "» no es un número entero.");
                int bits = 8 * l.Len;
                Int128 lo = signed ? -(Int128.One << (bits - 1)) : 0, hi = signed ? (Int128.One << (bits - 1)) - 1 : (bits == 64 ? (Int128)ulong.MaxValue : (Int128.One << bits) - 1);
                if (v < lo || v > hi) throw new GtaException("«" + t + "» está fuera del rango de un entero " + (signed ? "con" : "sin") + " signo de " + bits + " bits.");
                var outb = new byte[l.Len]; var u = (UInt128)v; for (int i = 0; i < l.Len; i++) outb[i] = (byte)(u >> (8 * i)); return outb;
            }
            switch (l.Ty)
            {
                case 1: return t is "true" or "1" ? new byte[] { 1 } : t is "false" or "0" ? new byte[] { 0 } : throw new GtaException("«" + t + "»: debe ser true o false.");
                case 16: case 18: case 20: case 22: return Int(true);
                case 17: case 19: case 21: case 23: return Int(false);
                case 32: return BitConverter.GetBytes((Half)PF(t));
                case 33: return BitConverter.GetBytes(PF(t));
                case 48: return BitConverter.GetBytes(double.TryParse(t, NumberStyles.Float, Inv, out var dd) ? dd : throw new GtaException("«" + t + "» no es un número."));
                case 49: return Floats(3, 16);
                case 50: return Floats(2, 8);
                case 51: case 52: return Floats(4, 16);
                case 53: return Floats(12, 48);
                case 54: return Floats(16, 64);
                case 74: case 75:
                    return BitConverter.GetBytes(t.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && uint.TryParse(t.AsSpan(2), NumberStyles.HexNumber, Inv, out var h) ? h : NameDb.Joaat(t));
                case 96: case 97: case 98:
                    {
                        long v;
                        if (!long.TryParse(t, NumberStyles.Integer, Inv, out v))
                        {
                            uint hh = NameDb.Joaat(t);
                            if (!doc.Enums.TryGetValue(l.Extra, out var vals) || !vals.Any(e => e.name == hh)) throw new GtaException("«" + t + "» no es un valor de esta enumeración.");
                            v = vals.First(e => e.name == hh).v;
                        }
                        var b = BitConverter.GetBytes(v); return b.Take(l.Len).ToArray();
                    }
                case NAME64:
                    return BitConverter.GetBytes(t.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && ulong.TryParse(t.AsSpan(2), NumberStyles.HexNumber, Inv, out var h64) ? h64 : NameDb.Murmur(t));
                default:
                    if (t.Length != 2 * l.Len) throw new GtaException("«" + (t.Length > 40 ? t[..40] + "…" : t) + "»: se esperaban " + 2 * l.Len + " cifras hexadecimales.");
                    try { return Convert.FromHexString(t); } catch (FormatException) { throw new GtaException("«" + t + "» no es hexadecimal."); }
            }
        }

        /// <summary>Los datos de un PSIN como XML editable; null si no es del tipo que se convierte (esquema LSCH).</summary>
        public static string ToXml(byte[] d, Func<uint, string> names, Func<ulong, string> names64 = null, long virt = 0)
        {
            var doc = Parse(d, virt); if (doc == null) return null;
            var o = new Out { X = new StringBuilder(), Names = names, Names64 = names64 };
            var rb = doc.Blocks[doc.Root()]; uint root = rb.type; var t = XmlName(o, root);
            o.X.Append("<?xml version=\"1.0\"?>\n<!-- Datos PSO (OpenVI): se pueden cambiar los valores, no el tamaño de los arrays ni las referencias -->\n");
            o.X.Append('<').Append(t).Append(" type=\"").Append(t).Append("\">\n");
            WalkStruct(doc, root, rb.at, 0, o);
            o.X.Append("</").Append(t).Append(">\n");
            return o.X.ToString();
        }

        /// <summary><paramref name="d"/> con los valores de <paramref name="xml"/> (el de <see cref="ToXml"/>, editado).</summary>
        public static byte[] Apply(byte[] d, string xml, Func<uint, string> names = null, Func<ulong, string> names64 = null, long virt = 0)
        {
            var doc = Parse(d, virt) ?? throw new GtaException("Este PSIN no es del tipo que se puede editar.");
            var o = new Out(); var rb = doc.Blocks[doc.Root()]; WalkStruct(doc, rb.type, rb.at, 0, o);
            var x = new XmlDocument { PreserveWhitespace = false, XmlResolver = null };
            try { using var rd = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }); x.Load(rd); }
            catch (XmlException e) { throw new GtaException("El XML no es válido (línea " + e.LineNumber + "): " + e.Message); }
            var texts = new List<XmlElement>();
            void Collect(XmlNode n)
            {
                foreach (XmlNode c in n.ChildNodes)
                {
                    if (c is not XmlElement e) continue;
                    bool leaf = !e.ChildNodes.OfType<XmlElement>().Any() && !e.HasAttribute("n") && !e.HasAttribute("type") && !e.HasAttribute("null");
                    if (leaf) texts.Add(e); else Collect(e);
                }
            }
            Collect(x.DocumentElement);
            if (texts.Count != o.Leaves.Count) throw new GtaException("El XML tiene " + texts.Count + " valores y el archivo " + o.Leaves.Count + ": solo se pueden cambiar valores, no el tamaño de los arrays ni las referencias.");
            var res = (byte[])d.Clone(); bool changed = false;
            for (int i = 0; i < texts.Count; i++)
            {
                var l = o.Leaves[i]; var text = texts[i].InnerText;
                var tt = text.Trim();
                if (Show(doc, l.At, l.Ty, l.Len, l.Extra, null) == tt || (names != null || names64 != null) && Show(doc, l.At, l.Ty, l.Len, l.Extra, names, names64) == tt) continue;
                byte[] b;
                try { b = ParseValue(doc, text, l); }
                catch (GtaException e) { throw new GtaException("<" + texts[i].Name + "> (valor " + (i + 1) + "): " + e.Message); }
                if (!b.AsSpan().SequenceEqual(d.AsSpan(l.At, l.Len))) { b.CopyTo(res, l.At); changed = true; }
            }
            if (changed && !IsResourcePso(d)) Checksum(res);
            return changed ? res : d;
        }

        /// <summary>Reescribe CHKS: { u32 BE tamaño, u32 BE suma }, joaat con bytes con signo, semilla 0x3FAC7125.</summary>
        static void Checksum(byte[] d)
        {
            int i = -1; for (int p = d.Length - 4; p >= 0; p--) if (d[p] == 'C' && d[p + 1] == 'H' && d[p + 2] == 'K' && d[p + 3] == 'S') { i = p; break; }
            if (i < 0 || i + 16 > d.Length) return;
            Array.Clear(d, i + 8, 8);
            uint h = 0x3FAC7125;
            foreach (var c in d) { h += (uint)(int)(sbyte)c; h += h << 10; h ^= h >> 6; }
            h += h << 3; h ^= h >> 11; h += h << 15;
            uint len = (uint)d.Length;
            d[i + 8] = (byte)(len >> 24); d[i + 9] = (byte)(len >> 16); d[i + 10] = (byte)(len >> 8); d[i + 11] = (byte)len;
            d[i + 12] = (byte)(h >> 24); d[i + 13] = (byte)(h >> 16); d[i + 14] = (byte)(h >> 8); d[i + 15] = (byte)h;
        }
    }
}
