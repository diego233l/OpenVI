namespace OpenVI.Core
{
    // Tablas de textos de GTA VI (diálogos e interfaz, archivos data/lang/*.rpf).
    // Formato documentado por vicerpf (Ethan Aldrich, MIT).
    public static class TextTable
    {
        public static bool IsTable(byte[] d) => d.Length > 0x14 && d[0x10] == '0' && d[0x11] == 'D' && d[0x12] == 'R' && d[0x13] == 'P';

        /// <summary>Los textos (clave, texto); null si el recurso no es una tabla de textos (otros PSO en recurso
        /// también empiezan por «0DRP»).</summary>
        public static List<(string Hash, string Text)> Entries(byte[] d)
        {
            try { return EntriesCore(d); } catch (GtaException) { return null; } catch (ArgumentException) { return null; } catch (IndexOutOfRangeException) { return null; }
        }

        static List<(string Hash, string Text)> EntriesCore(byte[] d)
        {
            if (!IsTable(d)) return null;
            int Ptr(ulong p) { if (p < 0x50000000 || p - 0x50000000 >= (ulong)d.Length) throw new GtaException("Puntero fuera de rango en la tabla de textos."); return (int)(p - 0x50000000); }
            int regions = Ptr(Bin.U64(d, 0x38)); int n = Bin.U16(d, 0x4C);
            if (n >= 64) return null;
            var pages = new List<(int at, int len)>(); (int at, int len)? values = null, map = null;
            for (int i = 0; i < n; i++)
            {
                int o = regions + 16 * i; uint kind = Bin.U32(d, o); int size = (int)Bin.U32(d, o + 4), at = Ptr(Bin.U64(d, o + 8));
                if (at + size > d.Length) return null;
                if (kind == 0x10) pages.Add((at, size)); else if (kind == 0xA8478889) values = (at, size); else if (kind == 0x0101) map = (at, size);
            }
            if (pages.Count == 0 || values == null || map == null) return null;
            var outl = new List<(uint, string)>(); var seen = new HashSet<uint>();
            for (int o = map.Value.at; o + 16 <= map.Value.at + map.Value.len; o += 16)
            {
                uint key = Bin.U32(d, o), zero = Bin.U32(d, o + 4); ulong v = Bin.U64(d, o + 8);
                if (zero != 0 || (v & 0xFFFFFF) != 1 || (long)(v >> 24) >= values.Value.len / 16) continue;
                int w = values.Value.at + 16 * (int)(v >> 24) + 8; ulong word = Bin.U64(d, w);
                long page = (long)(word & 0xFFFFF) - 4; if (page < 0 || page >= pages.Count) continue;
                var (pat, plen) = pages[(int)page]; int s = pat + (int)(word >> 20); if (s >= pat + plen) continue;
                int e = s; while (e < pat + plen && d[e] != 0) e++;
                if (seen.Add(key)) outl.Add((key, Encoding.UTF8.GetString(d, s, e - s)));
            }
            return outl.OrderBy(x => x.Item1).Select(x => ("0x" + x.Item1.ToString("X8"), x.Item2)).ToList();
        }
            /// <summary>La tabla con los textos de <paramref name="edits"/> (clave, texto). Los textos nuevos van al final de la
        /// última página de cadenas, que se mueve al final del recurso; el resto de bytes no cambia (vicerpf texttable::apply).</summary>
        public static byte[] Apply(byte[] d, IEnumerable<(uint Key, string Text)> edits)
        {
            if (!IsTable(d)) throw new GtaException("No es una tabla de textos.");
            int Ptr(ulong p) { if (p < 0x50000000 || p - 0x50000000 >= (ulong)d.Length) throw new GtaException("Puntero fuera de rango en la tabla de textos."); return (int)(p - 0x50000000); }
            int regions = Ptr(Bin.U64(d, 0x38)); int n = Bin.U16(d, 0x4C);
            var pages = new List<(int rec, int at, int len)>(); (int at, int len)? values = null, map = null;
            for (int i = 0; i < n; i++)
            {
                int o = regions + 16 * i; uint kind = Bin.U32(d, o); int size = (int)Bin.U32(d, o + 4), at = Ptr(Bin.U64(d, o + 8));
                if (kind == 0x10) pages.Add((o, at, size)); else if (kind == 0xA8478889) values = (at, size); else if (kind == 0x0101) map = (at, size);
            }
            if (pages.Count == 0 || values == null || map == null) throw new GtaException("Esta tabla no tiene textos.");
            var slots = new Dictionary<uint, int>();
            for (int o = map.Value.at; o + 16 <= map.Value.at + map.Value.len; o += 16)
            {
                uint key = Bin.U32(d, o), zero = Bin.U32(d, o + 4); ulong v = Bin.U64(d, o + 8);
                if (zero == 0 && (v & 0xFFFFFF) == 1 && (long)(v >> 24) < values.Value.len / 16) slots.TryAdd(key, values.Value.at + 16 * (int)(v >> 24) + 8);
            }
            byte[] Text(ulong word)
            {
                long page = (long)(word & 0xFFFFF) - 4; if (page < 0 || page >= pages.Count) return null;
                var (_, pat, plen) = pages[(int)page]; int s = pat + (int)(word >> 20); if (s >= pat + plen) return null;
                int e = s; while (e < pat + plen && d[e] != 0) e++; return d.AsSpan(s, e - s).ToArray();
            }
            var last = new Dictionary<uint, string>();
            foreach (var (key, text) in edits)
            {
                if (!slots.TryGetValue(key, out int w)) throw new GtaException("La clave 0x" + key.ToString("X8") + " no está en esta tabla (no se pueden añadir textos nuevos).");
                if (text.Contains('\0')) throw new GtaException("El texto de 0x" + key.ToString("X8") + " contiene un carácter nulo.");
                var cur = Text(Bin.U64(d, w));
                if (cur != null && cur.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(text))) last.Remove(key); else last[key] = text;
            }
            if (last.Count == 0) return d;
            var (rec, lat, llen) = pages[^1]; ulong kindw = (ulong)(4 + pages.Count - 1);
            var page2 = new MemoryStream(); page2.Write(d, lat, llen); var words = new List<(int w, ulong word)>();
            foreach (var (key, text) in last)
            {
                words.Add((slots[key], (ulong)page2.Length << 20 | kindw));
                var b = Encoding.UTF8.GetBytes(text); page2.Write(b); page2.WriteByte(0);
            }
            if (page2.Length > 0x100000) throw new GtaException("La última página de textos pasaría de 1 MiB.");
            int at2 = (d.Length + 15) & ~15; long total = at2 + page2.Length; total = (total + 0xFFFF) & ~0xFFFFL;
            if (total >= 0x2000000) throw new GtaException("La tabla pasaría de 32 MiB.");
            var outb = new byte[total]; Buffer.BlockCopy(d, 0, outb, 0, d.Length); page2.ToArray().CopyTo(outb, at2);
            outb[0x4E] = 0; outb[0x4F] = 0;
            BitConverter.GetBytes((uint)page2.Length).CopyTo(outb, rec + 4); BitConverter.GetBytes(0x50000000UL + (ulong)at2).CopyTo(outb, rec + 8);
            foreach (var (w, word) in words) BitConverter.GetBytes(word).CopyTo(outb, w);
            return outb;
        }
    }
}
