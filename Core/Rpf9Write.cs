// Reconstrucción de archivos RPF9 de GTA VI con entradas reemplazadas, añadidas o eliminadas.
// Port a C# de vicerpf core/src/write.rs (Ethan Aldrich, MIT). El índice reconstruido se escribe sin
// cifrar (cabecera +0x2E = 0) y sin el bloque 1; la firma antigua deja de valer, así que el juego solo
// lo carga con la comprobación de firma desactivada (cargador de mods de VIctory: vicerpf_mods.dll).
using System.IO.Compression;

namespace OpenVI.Core
{
    public sealed class Rpf9EntryRef { public int Index; public ulong Name; public int Type = -1; public long Virt; }

    public sealed class Rpf9Change
    {
        public ulong Name; public uint? Hash32; public int Type = -1; // -1: sin tipo
        public byte[] Bytes; public bool Delete; public bool Raw;
        /// <summary>Contenidos nuevos para la entrada <paramref name="r"/>.</summary>
        public static Rpf9Change Replace(Rpf9EntryRef r, byte[] bytes) => new Rpf9Change { Name = r.Name, Type = r.Type, Bytes = bytes };
        public static Rpf9Change Remove(Rpf9EntryRef r) => new Rpf9Change { Name = r.Name, Type = r.Type, Delete = true };
        /// <summary>Entrada nueva con la ruta <paramref name="path"/> dentro del archivo (p. ej. «data/x.meta»).</summary>
        public static Rpf9Change Add(string path, byte[] bytes)
        {
            var lower = path.Replace('\\', '/').ToLowerInvariant(); int ty = -1; string stem = lower;
            int dot = lower.LastIndexOf('.');
            if (dot > lower.LastIndexOf('/')) { int t = Rpf9.TypeOfExt(lower.Substring(dot + 1)); if (t >= 0) { ty = t; stem = lower.Substring(0, dot); } }
            return new Rpf9Change { Name = NameDb.Murmur(stem), Hash32 = NameDb.Joaat(stem), Type = ty, Bytes = bytes };
        }
    }

    public static partial class Rpf9
    {
        public static int TypeOfExt(string ext) => Array.IndexOf(TYPE_EXT, ext);

        const ulong COL_CIPHER = 0x286030A358A789FB, COL_LOC = 0x33F70DFAF2C50989, COL_LOC_RSC = 0xBA180AFB232D1B4B, COL_LOC_ALT = 0x4EAA16DD829995BC,
            COL_NAME = 0x73BCB72DCE74F11F, COL_HASH32 = 0xB7076B6245D35FB5, COL_CHUNKS = 0xE0C12D7A5D4884C5, COL_DIGEST = 0xB6F5BDB2C66DA2E9;
        static readonly ulong[] ARRAY_COLUMNS = { 0x14BB5EE5D9F29CA6, 0x14DCDA113546FB3E, 0x24555172AC4A2929, 0x97C27D974803FFEC, 0xD07A10F04686160D, 0xF87F70B45142A585 };
        static readonly ulong[] INLINE_COLUMNS = { 0x90456C0FBC4D5746, 0x354D34A2F99040D1, 0xEACDFB5A68C99445 };
        const int CHUNK = 0x10000, LEAD = 16;

        static int Al(long v, long a) => (int)((v + a - 1) / a * a);
        static ushort R16(byte[] b, long o) => Bin.U16(b, (int)o);
        static uint R32(byte[] b, long o) => Bin.U32(b, (int)o);
        static ulong R64(byte[] b, long o) => Bin.U64(b, (int)o);
        static void W16(byte[] b, int o, ushort v) => BitConverter.TryWriteBytes(b.AsSpan(o, 2), v);
        static void W32(byte[] b, int o, uint v) => BitConverter.TryWriteBytes(b.AsSpan(o, 4), v);
        static void W64(byte[] b, int o, ulong v) => BitConverter.TryWriteBytes(b.AsSpan(o, 8), v);

        sealed class RawToc
        {
            public byte[] Head = new byte[0x40]; public byte[] Toc;
            public int Ncol, Ntr, Count, W, DirLen; public long ChunkDataLen, TocEnd;
            public List<List<(ulong col, byte[] v)>> Raws = new();
        }

        // Índice descifrado y los valores de cada entrada tal como están guardados (parse_toc con keep_raw)
        static RawToc ReadRawToc(ISource src)
        {
            if (Keys == null) throw new GtaException("Carga primero las claves de GTA VI.", true);
            var h = src.Read(0, 64); var H = ReadHeader(h);
            if (H.PayloadStart < 64 || H.PayloadStart > src.Length || H.Split < 64 || H.Split > H.PayloadStart) throw new GtaException("Cabecera RPF9 dañada.");
            var raw = src.Read(0, (int)H.PayloadStart); byte[] p = null;
            var tries = new List<int> { Keys.TocSet }; tries.AddRange(Enumerable.Range(0, Keys.Sets.Count).Where(i => i != Keys.TocSet));
            foreach (int si in tries)
            {
                var q = (byte[])raw.Clone();
                if (DecryptStreams(q, H, Keys.Sets[si]) && ParseColumns(q, H, src.Length) is List<Entry> l && (l.Count > 0 || H.EntryCount == 0)) { p = q; break; }
            }
            if (p == null) throw new GtaException("No se pudo descifrar el índice de este RPF9.");
            var t = new RawToc { Toc = p, Ncol = H.Columns, Ntr = H.TrailerColumns, Count = (int)H.EntryCount, W = H.IndexWidth, DirLen = (int)(H.GenWord >> 16), ChunkDataLen = H.ChunkDataLen, TocEnd = H.Split };
            Array.Copy(raw, t.Head, 0x40);
            if ((h[0x2D] & 1) == 0) throw new GtaException("Este RPF9 usa una alineación de secciones no soportada.");
            var (desc, idx, data, tidx, tdata) = Sections(t);
            int nmain = t.Ncol - t.Ntr; long nul = t.W == 4 ? 0xFFFFFFFFL : (1L << (8 * t.W)) - 1;
            var cols = Enumerable.Range(0, t.Ncol).Select(j => { long o = desc + j * 24; return (hash: R64(p, o), off: R32(p, o + 12), stride: (int)R16(p, o + 16)); }).ToList();
            for (int e = 0; e < t.Count; e++)
            {
                var vals = new List<(ulong, byte[])>();
                for (int j = 0; j < t.Ncol; j++)
                {
                    long ib = j < nmain ? idx : tidx, vb = j < nmain ? data : tdata; int nc = j < nmain ? nmain : t.Ntr, jj = j < nmain ? j : j - nmain;
                    long o = ib + ((long)e * nc + jj) * t.W;
                    long i = t.W == 1 ? p[o] : t.W == 2 ? R16(p, o) : R32(p, o);
                    long at = vb + cols[j].off + i * cols[j].stride;
                    if (i == nul || at + cols[j].stride > p.Length) continue;
                    var v = p.AsSpan((int)at, cols[j].stride).ToArray();
                    if (cols[j].hash == COL_CHUNKS)
                    {
                        long rel = R32(p, at); int n = R16(p, at + 4);
                        if (at + rel + n * 8 > p.Length) continue;
                        v = v.Concat(p.AsSpan((int)(at + rel), n * 8).ToArray()).ToArray();
                    }
                    else if (ARRAY_COLUMNS.Contains(cols[j].hash)) W32(v, 0, unchecked((uint)at + R32(p, at)));
                    vals.Add((cols[j].hash, v));
                }
                t.Raws.Add(vals);
            }
            return t;
        }

        static (long desc, long idx, long data, long tidx, long tdata) Sections(RawToc t)
        {
            long desc = Al(0x40 + Al(t.DirLen * 8, 16) + t.ChunkDataLen, 16);
            long idx = Al(desc + t.Ncol * 24, t.W);
            long data = Al(idx + (long)(t.Ncol - t.Ntr) * t.Count * t.W, 8);
            long tidx = Al(t.TocEnd, t.W);
            return (desc, idx, data, tidx, Al(tidx + (long)t.Ntr * t.Count * t.W, 8));
        }

        static List<(ulong col, int start, int end)> ArrayRuns(RawToc t)
        {
            var p = t.Toc; var (desc, _, data, _, tdata) = Sections(t); int nmain = t.Ncol - t.Ntr;
            if (desc + t.Ncol * 24 > p.Length || t.TocEnd > p.Length) throw new GtaException("Secciones del índice fuera de rango.");
            for (int j = 0; j < t.Ncol; j++)
            {
                ulong col = R64(p, desc + j * 24);
                bool known = new[] { COL_CIPHER, COL_LOC, COL_LOC_RSC, COL_LOC_ALT, COL_NAME, COL_HASH32, COL_CHUNKS, COL_DIGEST }.Contains(col);
                if (!known && !ARRAY_COLUMNS.Contains(col) && !INLINE_COLUMNS.Contains(col)) throw new GtaException("Este RPF tiene una columna desconocida (" + col.ToString("X16") + ") y no se puede reescribir sin riesgo.");
            }
            var runs = new List<(ulong, int, int)>();
            foreach (var (from, to, bas, areaEnd) in new[] { (0, nmain, data, t.TocEnd), (nmain, t.Ncol, tdata, (long)p.Length) })
            {
                long rowsEnd = bas; var targets = new List<(ulong col, long t, long len)>();
                for (int j = from; j < to; j++)
                {
                    long o = desc + j * 24; ulong col = R64(p, o); long rows = R32(p, o + 8), at = bas + R32(p, o + 12); int stride = R16(p, o + 16);
                    rowsEnd = Math.Max(rowsEnd, at + rows * stride);
                    if (rowsEnd > areaEnd) throw new GtaException("Filas del índice fuera de su sección.");
                    if (col == COL_CHUNKS || ARRAY_COLUMNS.Contains(col))
                    {
                        if (stride != 8) throw new GtaException("Columna con un paso inesperado.");
                        for (long r = at; r < at + rows * stride; r += stride) targets.Add((col, r + R32(p, r), col == COL_CHUNKS ? R16(p, r + 4) * 8L : 0));
                    }
                }
                var starts = new List<(long start, ulong col)>();
                foreach (var g in targets.GroupBy(x => x.col)) starts.Add((g.Min(x => x.t), g.Key));
                starts.Sort((a, b) => a.start.CompareTo(b.start));
                long first = starts.Count > 0 ? starts[0].start : areaEnd;
                for (long k = rowsEnd; k < first && k < p.Length; k++) if (p[k] != 0) throw new GtaException("Datos sin identificar en el índice: no se puede reescribir sin riesgo.");
                for (int k = 0; k < starts.Count; k++)
                {
                    long start = starts[k].start, end = k + 1 < starts.Count ? starts[k + 1].start : areaEnd; ulong col = starts[k].col;
                    var mine = targets.Where(x => x.col == col).ToList();
                    if (mine.Any(x => x.t + x.len > end)) throw new GtaException("Una tabla del índice sale de su zona.");
                    if (col == COL_CHUNKS)
                    {
                        var seen = new bool[end - start]; foreach (var m in mine) for (long q = m.t; q < m.t + m.len; q++) seen[q - start] = true;
                        for (long q = start; q < end; q++) if (!seen[q - start] && p[q] != 0) throw new GtaException("Datos sin identificar entre las tablas de bloques.");
                    }
                    else runs.Add((col, (int)start, (int)end));
                }
            }
            return runs;
        }

        enum FormKind { Plain, Deflate, Chunks, Resource }
        sealed class Item
        {
            public List<(ulong col, byte[] v)> Raw; public long OldOff, OldStored; public byte[] New;
            public long Size; public int Ty; public long Align;
            public long Stored => New?.Length ?? OldStored;
        }
        static byte[] Val(List<(ulong col, byte[] v)> raw, ulong col) => raw.FirstOrDefault(r => r.col == col).v;

        static (long off, long stored, long size, int ty, int fmt) Info(List<(ulong col, byte[] v)> raw)
        {
            int fmt = Val(raw, COL_CHUNKS) is byte[] c ? c[7] : 0;
            if (Val(raw, COL_LOC_RSC) is byte[] r) { long virt = R32(r, 0) & 0x7FFFFFF0; return ((long)R32(r, 12) << 4, (long)R32(r, 8) << 4, (R32(r, 4) & 0xFFFFFFF0) + virt, r[0x10], fmt); }
            if (Val(raw, COL_LOC) is byte[] l) return ((long)(R64(l, 0) & 0xFFFFFFFFFF) << 4, (long)(R64(l, 8) & 0xFFFFFFFFFF) << 4, (long)(R64(l, 16) & 0xFFFFFFFFFFF), l[5], fmt);
            if (Val(raw, COL_LOC_ALT) is byte[] a) return ((long)R32(a, 4) << 4, (long)R32(a, 0) << 4, (long)(R64(a, 8) & 0xFFFFFFFFFFFF), a[0xE], fmt);
            throw new GtaException("Entrada sin ubicación.");
        }
        static (FormKind k, int fmt) FormOf(List<(ulong col, byte[] v)> raw, int fmt)
        {
            bool deflate = (Val(raw, COL_LOC) is byte[] l && l[6] == 1) || (Val(raw, COL_LOC_ALT) is byte[] a && a[0xF] == 1);
            if (Val(raw, COL_LOC_RSC) != null) return (FormKind.Resource, fmt);
            if (fmt != 0) return (FormKind.Chunks, fmt);
            return deflate ? (FormKind.Deflate, 0) : (FormKind.Plain, 0);
        }

        // ---- bloques ----
        static byte[] Zlib(ReadOnlySpan<byte> d)
        {
            var ms = new MemoryStream(); using (var z = new ZLibStream(ms, CompressionLevel.SmallestSize, true)) z.Write(d); return ms.ToArray();
        }
        static (int codec, byte[] data) Pack(ReadOnlySpan<byte> piece, bool compress)
        {
            if (compress) { var z = Zlib(piece); if (z.Length < piece.Length) return (3, z); }
            return (0, piece.ToArray());
        }
        static ulong ChunkWord(long stored, long pad, long size, int codec, int fmt, long at)
        {
            long total = stored + pad;
            if (stored <= 0 || pad >= 16 || total % 16 != 0) throw new GtaException("Bloque no válido.");
            switch (fmt)
            {
                case 2: if (size % 16 != 0 || size >= 1 << 28 || total >= 1 << 28) throw new GtaException("Bloque demasiado grande para la tabla de formato 2.");
                    return (ulong)codec << 62 | (ulong)pad << 58 | (ulong)(total >> 4) << 32 | (ulong)(size >> 4);
                case 3: if (size < 1 || size > 0x10000 || stored > 0x10000 || at % 16 != 0) throw new GtaException("Bloque no válido para la tabla de formato 3.");
                    return (ulong)codec << 60 | (ulong)(at >> 4) << 32 | (ulong)((0x10000 - stored) & 0xFFFF) << 16 | (ulong)((0x10000 - size) & 0xFFFF);
                case 4: if (size >= 1 << 28 || total >= 1 << 28) throw new GtaException("Bloque demasiado grande para la tabla de formato 4.");
                    return (ulong)codec << 56 | (ulong)pad << 52 | (ulong)(total >> 4) << 28 | (ulong)size;
            }
            throw new GtaException("Formato de tabla de bloques desconocido: " + fmt);
        }
        static void PushChunk(MemoryStream outp, int lead, List<ulong> table, byte[] data, long size, int codec, int fmt)
        {
            int pad = Al(data.Length, 16) - data.Length;
            table.Add(ChunkWord(data.Length, pad, size, codec, fmt, outp.Length - lead));
            outp.Write(data); outp.Write(new byte[pad]);
        }
        static void BlockChunks(long len, long cap, List<long> o)
        {
            while (len >= cap) { o.Add(cap); len -= cap; }
            foreach (var part in new[] { len & ~0xFFFFL, len & 0xFFFF }) if (part != 0) o.Add(part);
        }

        static Item NewItem(List<(ulong col, byte[] v)> raw, Rpf9Change c, (FormKind k, int fmt) form, Func<ulong, bool> has, long align)
        {
            raw = raw.Where(r => r.col != COL_CIPHER && r.col != COL_CHUNKS && r.col != COL_DIGEST).Select(r => (r.col, (byte[])r.v.Clone())).ToList();
            long size = c.Bytes.Length; List<ulong> table = null; int tfmt = 0; byte[] stored;
            switch (form.k)
            {
                case FormKind.Resource:
                    {
                        int ri = raw.FindIndex(r => r.col == COL_LOC_RSC); var r = raw[ri].v;
                        uint w0 = R32(r, 0); long phys = R32(r, 4) & 0xFFFFFFF0, old = (w0 & 0x7FFFFFF0) + phys;
                        if (phys != 0 && size != old) throw new GtaException("Un recurso con bloque físico solo admite contenidos de su mismo tamaño (" + old.ToString("N0") + " bytes), no " + size.ToString("N0") + ".");
                        long virt = size - phys;
                        if (virt % 16 != 0 || virt <= 0 || virt > 0x7FFFFFF0) throw new GtaException("El bloque virtual de un recurso debe ser múltiplo de 16 bytes.");
                        W32(r, 0, (w0 & 0x8000000F) | (uint)virt);
                        if (!has(COL_CHUNKS)) throw new GtaException("Recurso en un archivo sin tabla de bloques.");
                        long cap = form.fmt switch { 2 => 0x2000000, 4 => 0x800000, _ => throw new GtaException("Recurso con tabla de bloques de formato " + form.fmt + ".") };
                        var sizes = new List<long>(); BlockChunks(virt, cap, sizes); BlockChunks(size - virt, cap, sizes);
                        var ms = new MemoryStream(); ms.Write(new byte[LEAD]); table = new List<ulong>(); long at = 0;
                        foreach (var n in sizes) { var (codec, d) = Pack(c.Bytes.AsSpan((int)at, (int)n), !c.Raw); PushChunk(ms, LEAD, table, d, n, codec, form.fmt); at += n; }
                        stored = ms.ToArray(); tfmt = form.fmt; break;
                    }
                case FormKind.Chunks when has(COL_CHUNKS):
                    {
                        if (form.fmt != 3 && size > CHUNK) throw new GtaException("Un archivo de más de 64 KiB con tabla de formato " + form.fmt + " no se ha visto en el juego: no se escribe.");
                        var ms = new MemoryStream(); table = new List<ulong>();
                        for (int o = 0; o < size || (size == 0 && o == 0); o += CHUNK)
                        {
                            int n = (int)Math.Min(CHUNK, size - o); if (n <= 0) throw new GtaException("No se puede guardar un archivo vacío.");
                            var (codec, d) = Pack(c.Bytes.AsSpan(o, n), !c.Raw); PushChunk(ms, 0, table, d, n, codec, form.fmt);
                        }
                        stored = ms.ToArray(); tfmt = form.fmt; break;
                    }
                case FormKind.Deflate:
                    {
                        var ms = new MemoryStream(); using (var z = new DeflateStream(ms, CompressionLevel.SmallestSize, true)) z.Write(c.Bytes);
                        var z2 = ms.ToArray(); if (Al(z2.Length, 16) >= c.Bytes.Length) throw new GtaException("Estos contenidos no se comprimen lo bastante para esta entrada.");
                        Array.Resize(ref z2, Al(z2.Length, 16)); stored = z2; break;
                    }
                default: { var b = (byte[])c.Bytes.Clone(); Array.Resize(ref b, Al(b.Length, 16)); stored = b; break; }
            }
            if (table != null)
            {
                var v = new byte[8 + 8 * table.Count]; W16(v, 4, (ushort)table.Count); v[6] = 8; v[7] = (byte)tfmt;
                for (int k = 0; k < table.Count; k++) W64(v, 8 + 8 * k, table[k]);
                raw.Add((COL_CHUNKS, v));
            }
            return new Item { Raw = raw, New = stored, Size = size, Ty = c.Type, Align = align };
        }

        /// <summary>Escribe en <paramref name="outp"/> el archivo <paramref name="src"/> con los cambios aplicados.</summary>
        public static void Rebuild(ISource src, IList<Rpf9Change> changes, Stream outp)
        {
            var t = ReadRawToc(src); var runs = ArrayRuns(t); var p = t.Toc;
            var (desc0, _, _, _, _) = Sections(t);
            var cols = Enumerable.Range(0, t.Ncol).Select(j => { long o = desc0 + j * 24; return (hash: R64(p, o), stride: R16(p, o + 16), flag: R16(p, o + 18), x: R32(p, o + 20)); }).ToList();
            bool has(ulong c) => cols.Any(x => x.hash == c);
            if (!has(COL_NAME)) throw new GtaException("Este RPF no tiene columna de nombres.");
            var byName = new Dictionary<(ulong, int), Rpf9Change>();
            foreach (var c in changes) byName[(c.Name, c.Type)] = c;
            var items = new List<Item>(); var typed = new Dictionary<int, (FormKind k, int fmt)>();
            for (int e = 0; e < t.Count; e++)
            {
                var raw = t.Raws[e]; var (off, stored, size, ty, fmt) = Info(raw); if (ty == 0xFF) ty = -1;
                ulong name = Val(raw, COL_NAME) is byte[] nv ? R64(nv, 0) : (ulong)e;
                long align = Math.Max(16L, 1L << Math.Min(System.Numerics.BitOperations.TrailingZeroCount(off == 0 ? 1L << 16 : off), 16));
                var form = FormOf(raw, fmt);
                if (!typed.TryGetValue(ty, out var f) || f.k == FormKind.Resource) typed[ty] = form;
                if (byName.Remove((name, ty), out var c))
                {
                    if (c.Delete) continue;
                    items.Add(NewItem(raw, c, form, has, align));
                }
                else items.Add(new Item { Raw = raw, OldOff = off, OldStored = stored, Size = size, Ty = ty, Align = align });
            }
            int chunkedFmt = t.Raws.Any(r => Val(r, COL_CHUNKS) is byte[] v && v[7] == 4) ? 4 : 3;
            foreach (var c in byName.Values.Where(x => !x.Delete).OrderBy(x => x.Hash32 ?? 0).ThenBy(x => x.Name))
            {
                (FormKind k, int fmt) form;
                if (c.Type == 0 || !has(COL_CHUNKS)) form = (FormKind.Plain, 0);
                else if (typed.TryGetValue(c.Type, out var f) && f.k == FormKind.Resource) throw new GtaException("No se puede añadir un recurso nuevo (." + (c.Type >= 0 && c.Type < TYPE_EXT.Length ? TYPE_EXT[c.Type] : "?") + "): solo se pueden reemplazar los que ya existen.");
                else if (typed.TryGetValue(c.Type, out f) && f.k != FormKind.Deflate) form = f;
                else form = (FormKind.Chunks, chunkedFmt);
                var raw = new List<(ulong, byte[])> { (COL_NAME, BitConverter.GetBytes(c.Name)) };
                if (has(COL_HASH32) && c.Hash32 is uint h32) raw.Add((COL_HASH32, BitConverter.GetBytes(h32)));
                if (has(COL_LOC)) raw.Add((COL_LOC, new byte[24])); else if (has(COL_LOC_ALT)) raw.Add((COL_LOC_ALT, new byte[16]));
                else throw new GtaException("Este RPF solo tiene ubicaciones de recursos: no se le pueden añadir archivos.");
                items.Add(NewItem(raw, c, form, has, 0x1000));
            }
            if (byName.Values.Any(x => x.Delete)) throw new GtaException("No se encontró la entrada que había que eliminar.");

            // disposición: índice y después cada entrada con su alineación
            var zeros = new long[items.Count];
            var probe = Serialize(t, cols, items, zeros, runs);
            long at = Al(probe.Length, 16); var offs = new long[items.Count];
            foreach (int i in Enumerable.Range(0, items.Count).OrderBy(i => items[i].New == null ? 0 : 1).ThenBy(i => items[i].New == null ? items[i].OldOff : i))
            {
                long n = items[i].Stored; at = (at + items[i].Align - 1) / items[i].Align * items[i].Align;
                if (at % 0x1000 + n > 0x1000) at = (at + 0xFFF) / 0x1000 * 0x1000;
                offs[i] = at; at += n;
            }
            var toc = Serialize(t, cols, items, offs, runs);
            outp.Write(toc); long pos = toc.Length;
            var buf = new byte[1 << 20];
            foreach (int i in Enumerable.Range(0, items.Count).OrderBy(i => offs[i]))
            {
                if (offs[i] < pos) throw new GtaException("Error de disposición al escribir el RPF.");
                for (long z = pos; z < offs[i];) { int n = (int)Math.Min(buf.Length, offs[i] - z); outp.Write(new byte[n]); z += n; }
                if (items[i].New != null) outp.Write(items[i].New);
                else for (long o = 0; o < items[i].OldStored;) { int n = (int)Math.Min(buf.Length, items[i].OldStored - o); var d = src.Read(items[i].OldOff + o, n); outp.Write(d); o += n; }
                pos = offs[i] + items[i].Stored;
            }
        }

        static byte[] Section(byte[] toc, List<(ulong hash, ushort stride, ushort flag, uint x)> cols, List<List<byte[]>> rows, int from, int to, long bas, List<(ulong col, int start, int end)> runs, uint[] offs)
        {
            var vals = new List<byte>(); var at = new List<int>[cols.Count];
            void Pad(int a) { while (vals.Count % a != 0) vals.Add(0); }
            for (int j = from; j < to; j++)
            {
                Pad(8); offs[j] = (uint)vals.Count; at[j] = new List<int>();
                foreach (var r in rows[j]) { at[j].Add(vals.Count); vals.AddRange(r.Take(cols[j].stride)); }
            }
            var arr = vals; // se modifica en el sitio
            for (int j = from; j < to; j++)
            {
                if (cols[j].hash == COL_CHUNKS)
                {
                    for (int k = 0; k < rows[j].Count; k++)
                    {
                        Pad(8); int a = at[j][k]; uint rel = (uint)(arr.Count - a);
                        var rb = BitConverter.GetBytes(rel); for (int q = 0; q < 4; q++) arr[a + q] = rb[q];
                        arr.AddRange(rows[j][k].Skip(cols[j].stride));
                    }
                }
                else if (runs.FirstOrDefault(r => r.col == cols[j].hash) is var run && run.end > 0)
                {
                    int padn = (int)((run.start + 16 - (bas + arr.Count) % 16) % 16); for (int q = 0; q < padn; q++) arr.Add(0);
                    int nw = arr.Count; arr.AddRange(toc.AsSpan(run.start, run.end - run.start).ToArray());
                    for (int k = 0; k < rows[j].Count; k++)
                    {
                        long tt = (long)R32(rows[j][k], 0) - run.start; if (tt < 0 || tt > run.end - run.start) throw new GtaException("Una tabla queda fuera de su zona.");
                        int a = at[j][k]; var rb = BitConverter.GetBytes((uint)(nw + tt - a)); for (int q = 0; q < 4; q++) arr[a + q] = rb[q];
                    }
                }
            }
            return arr.ToArray();
        }

        static byte[] Serialize(RawToc T, List<(ulong hash, ushort stride, ushort flag, uint x)> cols, List<Item> items, long[] offsets, List<(ulong col, int start, int end)> runs)
        {
            var toc = T.Toc; int ncol = cols.Count, nmain = T.Ncol - T.Ntr, count = items.Count;
            int b0 = 0x40 + Al(T.DirLen * 8, 16);
            var dir = Enumerable.Range(0, T.DirLen).Select(i => (id: R16(toc, 0x40 + i * 8), off: (int)R32(toc, 0x40 + i * 8 + 4))).ToList();
            var kept = new List<(ushort id, byte[] d)>();
            foreach (var (id, off) in dir)
            {
                int cend = dir.Select(d => d.off).Where(o2 => o2 > off).DefaultIfEmpty((int)T.ChunkDataLen).Min();
                if (id != 1) kept.Add((id, toc.AsSpan(b0 + off, cend - off).ToArray()));
            }
            int c9 = kept.FindIndex(k => k.id == 9);
            if (c9 >= 0)
            {
                var types = items.Select(it => (byte)(it.Ty < 0 ? 0xFF : it.Ty)).Distinct().OrderBy(x => x).ToList();
                var v = new List<byte> { (byte)types.Count }; v.AddRange(types);
                var arr = new byte[Math.Max(kept[c9].d.Length, Al(v.Count, 8))]; v.CopyTo(arr); kept[c9] = (9, arr);
            }
            var b = new List<byte>(); var aDir = new List<byte>();
            foreach (var (id, d) in kept)
            {
                aDir.AddRange(BitConverter.GetBytes(id)); aDir.AddRange(new byte[2]); aDir.AddRange(BitConverter.GetBytes((uint)b.Count));
                b.AddRange(d); while (b.Count % 8 != 0) b.Add(0);
            }
            while (b.Count % 16 != 0) b.Add(0);

            var values = new byte[ncol][][]; for (int j = 0; j < ncol; j++) values[j] = new byte[count][];
            for (int i = 0; i < count; i++)
            {
                var it = items[i]; long off = offsets[i], stored = it.Stored, size = it.Size; ulong ty = (ulong)(it.Ty < 0 ? 0xFF : it.Ty);
                if (off >> 4 >= 1L << 40 || stored >> 4 >= 1L << 40) throw new GtaException("Entrada fuera del rango de ubicación.");
                foreach (var (col, v0) in it.Raw)
                {
                    int j = cols.FindIndex(c => c.hash == col); if (j < 0) continue;
                    var v = (byte[])v0.Clone();
                    if (col == COL_LOC)
                    {
                        ulong w0 = (R64(v, 0) & ~0xFFFFFFFFFFUL & ~(0xFFUL << 40)) | (ulong)(off >> 4) | ty << 40;
                        ulong w1 = (R64(v, 8) & ~0xFFFFFFFFFFUL) | (ulong)(stored >> 4);
                        ulong w2 = (R64(v, 16) & ~0xFFFFFFFFFFFUL) | (ulong)size;
                        W64(v, 0, w0); W64(v, 8, w1); W64(v, 16, w2);
                    }
                    else if (col == COL_LOC_ALT)
                    {
                        W32(v, 0, (uint)(stored >> 4)); W32(v, 4, (uint)(off >> 4));
                        W64(v, 8, (R64(v, 8) & ~0xFFFFFFFFFFFFUL & ~(0xFFUL << 48)) | (ulong)size | ty << 48);
                    }
                    else if (col == COL_LOC_RSC) { W32(v, 8, (uint)(stored >> 4)); W32(v, 12, (uint)(off >> 4)); }
                    values[j][i] = v;
                }
            }
            var rows = new List<List<byte[]>>(); var index = new int?[ncol][];
            for (int j = 0; j < ncol; j++)
            {
                rows.Add(new List<byte[]>()); index[j] = new int?[count]; int stride = cols[j].stride;
                var seen = new Dictionary<string, int>();
                bool unique = cols[j].hash is COL_CHUNKS or COL_LOC or COL_LOC_ALT or COL_LOC_RSC;
                for (int i = 0; i < count; i++)
                {
                    var v = values[j][i]; if (v == null) continue;
                    string key = Convert.ToHexString(v, 0, stride);
                    if (unique || !seen.TryGetValue(key, out int r)) { rows[j].Add(v); r = rows[j].Count - 1; if (!unique) seen[key] = r; }
                    index[j][i] = r;
                }
            }
            int maxRows = rows.Max(r => r.Count); int w = maxRows < 0xFF ? 1 : maxRows < 0xFFFF ? 2 : 4; long nul = w == 4 ? 0xFFFFFFFFL : (1L << (8 * w)) - 1;
            int desc = Al(0x40 + (aDir.Count + 15) / 16 * 16 + b.Count, 16);
            int idx = Al(desc + ncol * 24, w), data = Al(idx + nmain * count * w, 8);
            var offs = new uint[ncol];
            var vals = Section(toc, cols, rows, 0, nmain, data, runs, offs);
            int end = Al(data + vals.Length, 16), tidx = Al(end, w), tdata = Al(tidx + (ncol - nmain) * count * w, 8);
            var tvals = Section(toc, cols, rows, nmain, ncol, tdata, runs, offs);
            int size2 = Al(tdata + tvals.Length, 16);
            var o = new byte[size2];
            Array.Copy(T.Head, o, 0x40);
            W32(o, 4, (uint)size2); W32(o, 8, (uint)end); W32(o, 0x0C, 0);
            W16(o, 0x1A, (ushort)kept.Count); W32(o, 0x1C, (uint)b.Count); W32(o, 0x24, (uint)count);
            o[0x2C] = (byte)w; o[0x2E] = 0;
            aDir.CopyTo(o, 0x40);
            int bstart = 0x40 + (aDir.Count + 15) / 16 * 16; b.CopyTo(o, bstart);
            for (int j = 0; j < ncol; j++)
            {
                int q = desc + j * 24; W64(o, q, cols[j].hash); W32(o, q + 8, (uint)rows[j].Count); W32(o, q + 12, offs[j]);
                W16(o, q + 16, cols[j].stride); W16(o, q + 18, cols[j].flag); W32(o, q + 20, cols[j].x);
            }
            void Put(int a, long v) { if (w == 1) o[a] = (byte)v; else if (w == 2) W16(o, a, (ushort)v); else W32(o, a, (uint)v); }
            for (int i = 0; i < count; i++)
                for (int j = 0; j < ncol; j++)
                {
                    bool main = j < nmain; int bas = main ? idx : tidx, nc = main ? nmain : ncol - nmain, jj = main ? j : j - nmain;
                    Put(bas + (i * nc + jj) * w, index[j][i] ?? nul);
                }
            vals.CopyTo(o, data); tvals.CopyTo(o, tdata);
            return o;
        }
    }
}
