using Concentus;
using Concentus.Enums;

namespace OpenVI.Core
{
    // Sustituir sonidos de un AWC de GTA VI (Opus, códec 0x0B). Port de vicerpf src/awc.rs (import, paged,
    // music_data; Ethan Aldrich, MIT). Un sonido nuevo se escribe al final del archivo y sus etiquetas apuntan allí;
    // un canal de música hace que su flujo se reparta otra vez en bloques. El audio entra como WAV (se codifica a Opus
    // con Concentus) o como Ogg Opus (sus paquetes tal cual).
    public static class AwcImport
    {
        const int PAGE = 0x800;
        const int PRE_SKIP = 312;   // muestras que el codificador pone delante (libopus a 48 kHz)

        struct Tag { public byte Type; public int Size, Off, At; }

        static uint U32(byte[] d, int o) => o >= 0 && o + 4 <= d.Length ? BitConverter.ToUInt32(d, o) : throw new GtaException("AWC: lectura fuera del archivo.");

        static List<(uint hash, List<Tag> tags)> Tags(byte[] d)
        {
            if (!Awc.Is(d)) throw new GtaException("No es un archivo AWC.");
            uint flags = U32(d, 4); if ((flags & 0xFF00FFFF) != 0xFF000001) throw new GtaException("AWC con marcas 0x" + flags.ToString("X8") + " desconocidas.");
            int n = (int)U32(d, 8), end = (int)U32(d, 12);
            if (n >= 4096 || end > d.Length) throw new GtaException("Cabecera AWC fuera de rango.");
            Tag T(int o) { ulong v = BitConverter.ToUInt64(d, o); return new Tag { Type = (byte)(v >> 56), Size = (int)((v >> 28) & 0xFFFFFFF), Off = (int)(v & 0xFFFFFFF), At = o }; }
            var outl = new List<(uint, List<Tag>)>();
            if ((flags & 0x10000) == 0)
            {
                int t = 0x10 + 4 * n;
                for (int i = 0; i < n; i++) { uint v = U32(d, 0x10 + 4 * i); var l = new List<Tag>(); for (uint k = 0; k < v >> 29; k++, t += 8) l.Add(T(t)); outl.Add((v & 0x1FFFFFFF, l)); }
            }
            else
            {
                int at = 0x10 + ((flags & 0x400000) != 0 ? 4 : 0);
                var starts = Enumerable.Range(0, n).Select(i => (int)BitConverter.ToUInt16(d, at + 2 * i)).ToList();
                int hashes = at + 2 * n, first = hashes + 4 * (2 * n + 1); if (first > end) throw new GtaException("Etiquetas AWC fuera de rango.");
                int count = (end - first) / 8;
                for (int i = 0; i < n; i++)
                {
                    int stop = i + 1 < n ? starts[i + 1] : count; if (starts[i] > stop || stop > count) throw new GtaException("Etiquetas AWC desordenadas.");
                    outl.Add((U32(d, hashes + 4 * i), Enumerable.Range(starts[i], stop - starts[i]).Select(k => T(first + 8 * k)).ToList()));
                }
            }
            return outl;
        }

        static long Units(byte[] p) => (Awc.PacketSamples(p) ?? 0) * ((p[0] & 4) != 0 ? 2 : 1);

        static (byte[] data, List<uint> table) Paged(List<byte[]> packets)
        {
            var data = new MemoryStream(); var table = new List<uint>(); long at = 0; int used = PAGE;
            foreach (var p in packets)
            {
                if (p.Length == 0 || p.Length + 4 > PAGE) throw new GtaException("Un paquete Opus de " + p.Length + " bytes no cabe en una página.");
                if (used + 2 + p.Length + 2 > PAGE) { Pad(data, PAGE); table.Add((uint)at); used = 0; }
                data.Write(BitConverter.GetBytes((ushort)p.Length)); data.Write(p); used += 2 + p.Length;
                at += Awc.PacketSamples(p) ?? throw new GtaException("Paquete Opus mal formado.");
            }
            Pad(data, PAGE); table.Add((uint)(at - (Awc.PacketSamples(packets[^1]) ?? 0)));
            return (data.ToArray(), table);
        }
        static void Pad(MemoryStream m, int a) { long n = (m.Length + a - 1) / a * a; while (m.Length < n) m.WriteByte(0); }

        static List<(byte[] page, long first)> Pages(IList<byte[]> packets)
        {
            var outl = new List<(MemoryStream, long)>(); long at = 0;
            foreach (var p in packets)
            {
                if (p.Length == 0 || p.Length + 4 > PAGE) throw new GtaException("Un paquete Opus de " + p.Length + " bytes no cabe en una página.");
                if (outl.Count == 0 || outl[^1].Item1.Length + 2 + p.Length + 2 > PAGE) outl.Add((new MemoryStream(PAGE), at));
                var pg = outl[^1].Item1; pg.Write(BitConverter.GetBytes((ushort)p.Length)); pg.Write(p); at += Units(p);
            }
            return outl.Select(x => { var b = new byte[PAGE]; x.Item1.ToArray().CopyTo(b, 0); return (b, x.Item2); }).ToList();
        }

        static (byte[] data, List<uint> a3) MusicData(List<List<byte[]>> chans, int block)
        {
            int ch = chans.Count; var pos = new int[ch]; var at = new long[ch]; var data = new MemoryStream(); var a3 = new List<uint>();
            List<List<(byte[], long)>> Layout(int k) => Enumerable.Range(0, ch).Select(c => Pages(chans[c].Skip(pos[c]).Take(Math.Min(k, chans[c].Count - pos[c])).ToList())).ToList();
            int Size(List<List<(byte[], long)>> l) { int n = l.Sum(x => x.Count); return (0x18 * ch + 4 * n + PAGE - 1) / PAGE * PAGE + n * PAGE; }
            while (Enumerable.Range(0, ch).Any(c => pos[c] < chans[c].Count))
            {
                int most = Enumerable.Range(0, ch).Max(c => chans[c].Count - pos[c]);
                if (Size(Layout(1)) >= block) throw new GtaException("Un paquete por canal no cabe en un bloque de " + block + " bytes.");
                int lo = 1, hi = most;
                while (lo < hi) { int mid = (lo + hi + 1) / 2; if (Size(Layout(mid)) < block) lo = mid; else hi = mid - 1; }
                var l = Layout(lo); var blk = new MemoryStream(block);
                for (int c = 0; c < ch; c++)
                {
                    int n = Math.Min(pos[c] + lo, chans[c].Count) - pos[c];
                    long u = chans[c].Skip(pos[c]).Take(n).Sum(Units);
                    if (n > 0 && pos[c] + n == chans[c].Count) u -= Units(chans[c][pos[c] + n - 1]);
                    foreach (var v in new uint[] { uint.MaxValue, (uint)l[c].Count, 0, (uint)u, 0, 0 }) blk.Write(BitConverter.GetBytes(v));
                }
                for (int c = 0; c < ch; c++) foreach (var (_, first) in l[c]) blk.Write(BitConverter.GetBytes((uint)(at[c] + first)));
                Pad(blk, PAGE);
                foreach (var ps in l) foreach (var (pg, _) in ps) blk.Write(pg);
                a3.Add((uint)at[0]);
                for (int c = 0; c < ch; c++) { int n = Math.Min(pos[c] + lo, chans[c].Count) - pos[c]; at[c] += chans[c].Skip(pos[c]).Take(n).Sum(Units); pos[c] += n; }
                if (Enumerable.Range(0, ch).Any(c => pos[c] < chans[c].Count)) while (blk.Length < block) blk.WriteByte(0);
                blk.Position = 0; blk.CopyTo(data);
            }
            return (data.ToArray(), a3);
        }

        static void PutTag(List<byte> outb, Tag t, byte[] bytes)
        {
            while (outb.Count % 16 != 0) outb.Add(0);
            int size = bytes.Length, off = outb.Count;
            if (size >= 1 << 28 || off >= 1 << 28) throw new GtaException("El AWC pasaría de 256 MiB.");
            outb.AddRange(bytes);
            ulong v = (ulong)t.Type << 56 | (ulong)size << 28 | (ulong)off;
            var b = BitConverter.GetBytes(v); for (int i = 0; i < 8; i++) outb[t.At + i] = b[i];
        }

        /// <summary><paramref name="d"/> con flujos sustituidos: (índice en <see cref="Awc.Streams"/>, paquetes Opus,
        /// muestras por canal).</summary>
        public static byte[] Import(byte[] d, IList<(int index, List<byte[]> packets, long samples)> edits)
        {
            var all = Tags(d); var ss = Awc.Streams(d); var outb = new List<byte>(d);
            var music = new SortedDictionary<int, List<(int c, List<byte[]> p, long s)>>();
            bool Stereo(List<byte[]> p) => p.Count > 0 && (p[0][0] & 4) != 0;
            foreach (var (i, packets, samples) in edits)
            {
                if (i < 0 || i >= ss.Count) throw new GtaException("No existe la pista " + i + ".");
                var s = ss[i];
                if (!s.IsOpus) throw new GtaException("La pista «" + s.Name + "» es PCM: solo se pueden sustituir pistas Opus.");
                if (Stereo(packets) != (s.Channels == 2)) throw new GtaException("La pista «" + s.Name + "» es " + (s.Channels == 2 ? "estéreo" : "mono") + " y el audio nuevo no.");
                if (s.MusicStream >= 0) { if (!music.TryGetValue(s.MusicStream, out var l)) music[s.MusicStream] = l = new(); l.Add((s.MusicChannel, packets, samples)); continue; }
                if (samples > uint.MaxValue) throw new GtaException("El audio es demasiado largo.");
                var list = all[s.Source].tags; Tag? Find(byte ty) { foreach (var t in list) if (t.Type == ty) return t; return null; }
                var (data, table) = Paged(packets);
                PutTag(outb, Find(0x55) ?? throw new GtaException("Pista sin datos."), data);
                if (Find(0xA3) is Tag ta) PutTag(outb, ta, table.SelectMany(BitConverter.GetBytes).ToArray());
                if (Find(0x36) is Tag tp)
                {
                    var old = Enumerable.Range(0, tp.Size / 2).Select(k => BitConverter.ToUInt16(d, tp.Off + 2 * k)).ToList();
                    int n = (int)Math.Max(samples / 4096 - 1, 0);
                    PutTag(outb, tp, Enumerable.Range(0, n).SelectMany(j => BitConverter.GetBytes(j < old.Count ? old[j] : old.Count > 0 ? old[^1] : (ushort)0x7FFF)).ToArray());
                }
                if (Find(0x76) is Tag th) { var sb = BitConverter.GetBytes((uint)samples); for (int k = 0; k < 4; k++) { outb[th.Off + k] = sb[k]; outb[th.Off + 0xC + k] = sb[k]; } }
            }
            foreach (var (k, ed) in music)
            {
                var list = all[k].tags; Tag? Find(byte ty) { foreach (var t in list) if (t.Type == ty) return t; return null; }
                var m = Find(0x48).Value; int block = (int)U32(d, m.Off + 4);
                var chans = ss.Where(s => s.MusicStream == k).OrderBy(s => s.MusicChannel).Select(s => s.Packets).ToList();
                foreach (var (c, p, _) in ed) chans[c] = p;
                var (data, a3) = MusicData(chans, block);
                PutTag(outb, Find(0x55).Value, data);
                if (Find(0xA3) is Tag ta) PutTag(outb, ta, a3.SelectMany(BitConverter.GetBytes).ToArray());
                var nb = BitConverter.GetBytes((uint)a3.Count); for (int i = 0; i < 4; i++) outb[m.Off + i] = nb[i];
                foreach (var (c, p, smp) in ed)
                {
                    long u = smp * (Stereo(p) ? 2 : 1); if (u > uint.MaxValue) throw new GtaException("El canal " + c + " es demasiado largo.");
                    var ub = BitConverter.GetBytes((uint)u); int r = m.Off + 0xC + 0x10 * c + 4; for (int i = 0; i < 4; i++) outb[r + i] = ub[i];
                }
            }
            return outb.ToArray();
        }

        // ---------- audio de entrada ----------

        /// <summary>PCM de 16 bits a paquetes Opus de 20 ms a 48 kHz.</summary>
        public static (List<byte[]> packets, long samples) Encode(short[] pcm, int channels, int rate, int targetChannels)
        {
            var s = Resample(Remix(pcm, channels, targetChannels), targetChannels, rate, 48000);
            long samples = s.Length / targetChannels;
            var enc = OpusCodecFactory.CreateEncoder(48000, targetChannels, OpusApplication.OPUS_APPLICATION_AUDIO, null);
            enc.Bitrate = targetChannels == 2 ? 128000 : 96000; enc.Complexity = 10; enc.UseVBR = true;
            const int F = 960; long total = samples + PRE_SKIP; int frames = (int)((total + F - 1) / F);
            var buf = new short[frames * F * targetChannels]; Array.Copy(s, buf, s.Length);
            var outb = new byte[1275]; var packets = new List<byte[]>();
            for (int f = 0; f < frames; f++)
            {
                int n = enc.Encode(new ReadOnlySpan<short>(buf, f * F * targetChannels, F * targetChannels), F, outb, outb.Length);
                if (n <= 0) throw new GtaException("Error al codificar a Opus.");
                packets.Add(outb.AsSpan(0, n).ToArray());
            }
            return (packets, samples);
        }

        static short[] Remix(short[] pcm, int from, int to)
        {
            if (from == to) return pcm;
            int n = pcm.Length / from; var o = new short[n * to];
            for (int i = 0; i < n; i++)
            {
                if (to == 1) { int sum = 0; for (int c = 0; c < from; c++) sum += pcm[i * from + c]; o[i] = (short)(sum / from); }
                else for (int c = 0; c < to; c++) o[i * to + c] = pcm[i * from + Math.Min(c, from - 1)];
            }
            return o;
        }

        static short[] Resample(short[] pcm, int ch, int from, int to)
        {
            if (from == to) return pcm;
            int n = pcm.Length / ch; long m = (long)n * to / from; var o = new short[m * ch];
            for (long i = 0; i < m; i++)
            {
                double x = (double)i * from / to; int a = (int)x; double t = x - a; int b = Math.Min(a + 1, n - 1);
                for (int c = 0; c < ch; c++) o[i * ch + c] = (short)Math.Round(pcm[a * ch + c] * (1 - t) + pcm[b * ch + c] * t);
            }
            return o;
        }

        /// <summary>Un WAV PCM (8, 16, 24 o 32 bits, o float de 32 bits): muestras de 16 bits, canales y frecuencia.</summary>
        public static (short[] pcm, int channels, int rate) ReadWav(byte[] b)
        {
            if (b.Length < 12 || Encoding.ASCII.GetString(b, 0, 4) != "RIFF" || Encoding.ASCII.GetString(b, 8, 4) != "WAVE") throw new GtaException("No es un archivo WAV.");
            int fmt = 0, ch = 0, rate = 0, bits = 0; int p = 12;
            while (p + 8 <= b.Length)
            {
                string id = Encoding.ASCII.GetString(b, p, 4); int len = BitConverter.ToInt32(b, p + 4); int body = p + 8;
                if (id == "fmt ") { fmt = BitConverter.ToUInt16(b, body); ch = BitConverter.ToUInt16(b, body + 2); rate = BitConverter.ToInt32(b, body + 4); bits = BitConverter.ToUInt16(b, body + 14); if (fmt == 0xFFFE && len >= 26) fmt = BitConverter.ToUInt16(b, body + 24); }
                else if (id == "data")
                {
                    if (ch <= 0 || rate <= 0) throw new GtaException("WAV sin formato.");
                    int n = Math.Min(len, b.Length - body), bps = bits / 8, cnt = n / bps; var o = new short[cnt];
                    for (int i = 0; i < cnt; i++)
                    {
                        int q = body + i * bps;
                        o[i] = (fmt, bits) switch
                        {
                            (1, 8) => (short)((b[q] - 128) << 8),
                            (1, 16) => BitConverter.ToInt16(b, q),
                            (1, 24) => (short)(b[q + 1] | b[q + 2] << 8),
                            (1, 32) => (short)(BitConverter.ToInt32(b, q) >> 16),
                            (3, 32) => (short)Math.Clamp(BitConverter.ToSingle(b, q) * 32767f, -32768f, 32767f),
                            _ => throw new GtaException("Formato WAV no soportado (" + fmt + ", " + bits + " bits): usa PCM o float."),
                        };
                    }
                    return (o, ch, rate);
                }
                p = body + len + (len & 1);
            }
            throw new GtaException("WAV sin datos.");
        }

        /// <summary>Paquetes de un Ogg Opus, muestras por canal (quitado el pre-skip) y canales.</summary>
        public static (List<byte[]> packets, long samples, int channels) ReadOggOpus(byte[] b)
        {
            var packets = new List<byte[]>(); var cur = new MemoryStream(); long gp = 0; int p = 0;
            while (p + 27 <= b.Length && Encoding.ASCII.GetString(b, p, 4) == "OggS")
            {
                long g = BitConverter.ToInt64(b, p + 6); int segs = b[p + 26]; int q = p + 27 + segs;
                for (int i = 0; i < segs; i++) { int l = b[p + 27 + i]; cur.Write(b, q, l); q += l; if (l < 255) { packets.Add(cur.ToArray()); cur.SetLength(0); } }
                if (g != -1) gp = g; p = q;
            }
            if (packets.Count < 3 || Encoding.ASCII.GetString(packets[0], 0, 8) != "OpusHead") throw new GtaException("No es un archivo Ogg Opus.");
            int ch = packets[0][9], pre = BitConverter.ToUInt16(packets[0], 10);
            return (packets.Skip(2).ToList(), Math.Max(gp - pre, 0), ch);
        }
    }
}
