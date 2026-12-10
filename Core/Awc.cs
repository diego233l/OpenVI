// Contenedores de audio .awc de GTA VI (Opus). Formato documentado por vicerpf (MIT).
namespace OpenVI.Core
{
    public sealed class AwcStream
    {
        public uint Hash; public List<byte[]> Packets = new(); public long? Samples; public string Kind = "sonido"; public int Channel = -1;
        public int Source = -1, MusicStream = -1;   // lista de etiquetas del sonido / del flujo de música
        public int MusicChannel => Channel;
        public short[] Pcm; public int Rate = 48000; // audio PCM sin comprimir (códecs 0x00 / 0x02)
        public bool IsOpus => Pcm == null;
        public int Channels => Pcm != null ? 1 : Packets.Count > 0 && (Packets[0][0] & 4) != 0 ? 2 : 1;
        public double Seconds => Pcm != null ? Pcm.Length / (double)Rate : (Samples ?? Packets.Sum(p => (long)(Awc.PacketSamples(p) ?? 0))) / 48000.0;
        public string Name => (NameDb.Parser(Hash) is string s && s != "" ? s : "0x" + Hash.ToString("X8")) + (Channel >= 0 ? " (canal " + (Channel + 1) + ")" : "");
    }

    public static class Awc
    {
        const int PAGE = 0x800;
        public static bool Is(byte[] d) => d.Length > 16 && d[0] == 'A' && d[1] == 'D' && d[2] == 'A' && d[3] == 'T';

        static void Page(byte[] d, int o, int len, List<byte[]> outl)
        {
            int e = Math.Min(d.Length, o + len);
            while (o + 2 <= e)
            {
                int n = d[o] | d[o + 1] << 8;
                if (n == 0 || o + 2 + n > e) break;
                outl.Add(d.AsSpan(o + 2, n).ToArray()); o += 2 + n;
            }
        }

        static List<(uint hash, List<(int type, int size, int off)> tags)> Tags(byte[] d)
        {
            if (!Is(d)) throw new GtaException("No es un archivo AWC.");
            uint flags = Bin.U32(d, 4);
            if ((flags & 0xFF00FFFF) != 0xFF000001) throw new GtaException("AWC con indicadores desconocidos (0x" + flags.ToString("X8") + ").");
            int n = (int)Bin.U32(d, 8), end = (int)Bin.U32(d, 12);
            if (n >= 4096 || end > d.Length) throw new GtaException("Cabecera AWC fuera de rango.");
            (int, int, int) Tag(int o) { ulong v = Bin.U64(d, o); return ((int)(v >> 56), (int)((v >> 28) & 0xFFFFFFF), (int)(v & 0xFFFFFFF)); }
            var outl = new List<(uint, List<(int, int, int)>)>();
            if ((flags & 0x10000) == 0)
            {
                int t = 0x10 + 4 * n;
                for (int i = 0; i < n; i++)
                {
                    uint v = Bin.U32(d, 0x10 + 4 * i); var list = new List<(int, int, int)>();
                    for (uint k = 0; k < v >> 29; k++) { list.Add(Tag(t)); t += 8; }
                    outl.Add((v & 0x1FFFFFFF, list));
                }
            }
            else
            {
                int at = 0x10 + ((flags & 0x400000) != 0 ? 4 : 0);
                var starts = Enumerable.Range(0, n).Select(i => (int)Bin.U16(d, at + 2 * i)).ToArray();
                int hashes = at + 2 * n, first = hashes + 4 * (2 * n + 1);
                if (first > end) throw new GtaException("Etiquetas AWC fuera de rango.");
                int count = (end - first) / 8;
                for (int i = 0; i < n; i++)
                {
                    int stop = i + 1 < n ? starts[i + 1] : count;
                    if (starts[i] > stop || stop > count) throw new GtaException("Etiquetas AWC desordenadas.");
                    outl.Add((Bin.U32(d, hashes + 4 * i), Enumerable.Range(starts[i], stop - starts[i]).Select(k => Tag(first + 8 * k)).ToList()));
                }
            }
            return outl;
        }

        public static List<AwcStream> Streams(byte[] d)
        {
            var outl = new List<AwcStream>(); int k = -1;
            foreach (var (hash, list) in Tags(d))
            {
                k++;
                var data = list.FirstOrDefault(t => t.type == 0x55); if (data.type == 0) continue;
                if (data.off + data.size > d.Length) throw new GtaException("Datos AWC fuera de rango.");
                var mh = list.FirstOrDefault(t => t.type == 0x48);
                if (mh.type != 0)
                {
                    int m = mh.off; int blocks = (int)Bin.U32(d, m), block = (int)Bin.U32(d, m + 4), channels = (int)Bin.U32(d, m + 8);
                    if (channels <= 0 || channels > 32 || block < PAGE) throw new GtaException("Cabecera de música AWC fuera de rango.");
                    int codec = d[m + 0xC + 0xC]; if (codec != 0x0B) throw new GtaException("Códec AWC 0x" + codec.ToString("X2") + " (no es Opus).");
                    var chans = Enumerable.Range(0, channels).Select(c => new AwcStream { Hash = Bin.U32(d, m + 0xC + 0x10 * c), Kind = "música", Channel = c, MusicStream = k }).ToList();
                    for (int b = 0; b < Math.Max(1, blocks); b++)
                    {
                        int blk = data.off + b * block; if (blk >= data.off + data.size) break;
                        var pages = Enumerable.Range(0, channels).Select(c => (int)Bin.U32(d, blk + 0x18 * c + 4)).ToArray();
                        int head = 0x18 * channels + 4 * pages.Sum(); int at = (head + PAGE - 1) / PAGE * PAGE;
                        for (int c = 0; c < channels; c++) { for (int p = 0; p < pages[c]; p++) Page(d, blk + at + p * PAGE, PAGE, chans[c].Packets); at += pages[c] * PAGE; }
                    }
                    for (int c = 0; c < channels; c++) { int per = chans[c].Channels; chans[c].Samples = Bin.U32(d, m + 0xC + 0x10 * c + 4) / per; }
                    outl.AddRange(chans);
                }
                else
                {
                    var s = new AwcStream { Hash = hash, Source = k };
                    var sh = list.FirstOrDefault(t => t.type == 0x76);
                    if (sh.type != 0)
                    {
                        int codec = d[sh.off + 0x1C];
                        if (codec == 0x00 || codec == 0x02)
                        {
                            s.Rate = Math.Max(1000, (int)Bin.U16(d, sh.off + 8)); s.Kind = "sonido PCM";
                            int ns = Math.Min(data.size / 2, (int)Math.Min(int.MaxValue, Bin.U32(d, sh.off)));
                            var le = new short[ns]; var be = new short[ns]; double dl = 0, db = 0;
                            for (int i = 0; i < ns; i++) { int o = data.off + 2 * i; le[i] = (short)(d[o] | d[o + 1] << 8); be[i] = (short)(d[o] << 8 | d[o + 1]); if (i > 0) { dl += Math.Abs(le[i] - le[i - 1]); db += Math.Abs(be[i] - be[i - 1]); } }
                            s.Pcm = dl <= db ? le : be; s.Samples = ns; outl.Add(s); continue;
                        }
                        if (codec != 0x0B) throw new GtaException("Códec AWC 0x" + codec.ToString("X2") + " todavía no soportado.");
                        s.Samples = Bin.U32(d, sh.off);
                    }
                    for (int o = 0; o < data.size; o += PAGE) Page(d, data.off + o, Math.Min(PAGE, data.size - o), s.Packets);
                    outl.Add(s);
                }
            }
            return outl;
        }

        public static int? PacketSamples(byte[] p)
        {
            if (p.Length == 0) return null; int toc = p[0], config = toc >> 3;
            int frame = config <= 11 ? new[] { 480, 960, 1920, 2880 }[config & 3] : config <= 15 ? new[] { 480, 960 }[config & 1] : new[] { 120, 240, 480, 960 }[config & 3];
            int frames = (toc & 3) switch { 0 => 1, 1 or 2 => 2, _ => p.Length > 1 ? p[1] & 0x3F : 0 };
            return frame * frames;
        }

        // Ogg Opus sin recodificar (se abre con VLC, Chrome, foobar2000…)
        public static byte[] OggOpus(AwcStream s)
        {
            if (!s.IsOpus) throw new GtaException("Esta pista es PCM; expórtala como WAV.");
            const int PRE = 312; int ch = s.Channels; uint serial = s.Hash;
            var head = new List<byte>(Encoding.ASCII.GetBytes("OpusHead")) { 1, (byte)ch }; head.AddRange(BitConverter.GetBytes((ushort)PRE)); head.AddRange(BitConverter.GetBytes(48000u)); head.AddRange(new byte[] { 0, 0, 0 });
            var tags = new List<byte>(Encoding.ASCII.GetBytes("OpusTags")); var vendor = Encoding.ASCII.GetBytes("OpenVI"); tags.AddRange(BitConverter.GetBytes(vendor.Length)); tags.AddRange(vendor); tags.AddRange(BitConverter.GetBytes(0));
            var ms = new MemoryStream(); uint seq = 0;
            void Write(List<byte[]> packets, long gp, byte flags)
            {
                var lace = new List<byte>(); foreach (var p in packets) { int n = p.Length; while (n >= 255) { lace.Add(255); n -= 255; } lace.Add((byte)n); }
                var pg = new List<byte>(Encoding.ASCII.GetBytes("OggS")) { 0, flags }; pg.AddRange(BitConverter.GetBytes(gp)); pg.AddRange(BitConverter.GetBytes(serial)); pg.AddRange(BitConverter.GetBytes(seq++)); pg.AddRange(new byte[4]); pg.Add((byte)lace.Count); pg.AddRange(lace);
                foreach (var p in packets) pg.AddRange(p);
                var arr = pg.ToArray(); uint crc = Crc(arr); BitConverter.TryWriteBytes(arr.AsSpan(22, 4), crc); ms.Write(arr);
            }
            Write(new List<byte[]> { head.ToArray() }, 0, 2); Write(new List<byte[]> { tags.ToArray() }, 0, 0);
            long total = s.Packets.Sum(p => (long)(PacketSamples(p) ?? 0));
            long end = PRE + (s.Samples is long n2 && n2 + PRE <= total ? n2 : Math.Max(0, total - PRE));
            long pos = 0; var cur = new List<byte[]>(); int lacing = 0;
            for (int i = 0; i < s.Packets.Count; i++)
            {
                var p = s.Packets[i]; int segs = p.Length / 255 + 1;
                if (lacing + segs > 255 && cur.Count > 0) { Write(cur, Math.Min(pos, end), 0); cur = new(); lacing = 0; }
                cur.Add(p); lacing += segs; pos += PacketSamples(p) ?? 0;
                bool last = i + 1 == s.Packets.Count;
                if (last) Write(cur, end, 4); else if (cur.Count >= 50) { Write(cur, Math.Min(pos, end), 0); cur = new(); lacing = 0; }
            }
            return ms.ToArray();
        }
        static uint[] crcTab;
        static uint Crc(byte[] d)
        {
            if (crcTab == null) { var t = new uint[256]; for (uint i = 0; i < 256; i++) { uint r = i << 24; for (int k = 0; k < 8; k++) r = (r & 0x80000000) != 0 ? (r << 1) ^ 0x04C11DB7 : r << 1; t[i] = r; } crcTab = t; }
            uint c = 0; foreach (var b in d) c = (c << 8) ^ crcTab[((c >> 24) ^ b) & 0xFF]; return c;
        }

        public static byte[] Wav(short[] pcm, int channels, int rate = 48000)
        {
            var ms = new MemoryStream(); var w = new BinaryWriter(ms);
            w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + pcm.Length * 2); w.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16); w.Write((short)1); w.Write((short)channels);
            w.Write(rate); w.Write(rate * channels * 2); w.Write((short)(channels * 2)); w.Write((short)16); w.Write(Encoding.ASCII.GetBytes("data")); w.Write(pcm.Length * 2);
            var bytes = new byte[pcm.Length * 2]; Buffer.BlockCopy(pcm, 0, bytes, 0, bytes.Length); w.Write(bytes); return ms.ToArray();
        }
    }
}
