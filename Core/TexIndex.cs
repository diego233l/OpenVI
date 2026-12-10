// Índice global de texturas de GTA VI (todos los .ttpf del juego), para dar texturas a los modelos
namespace OpenVI.Core
{
    public static class TexIndex
    {
        static readonly object gate = new object();
        static Dictionary<ulong, (TtpfStore store, TtpfStore.Tex tex)> map; static string builtFor;
        public static int Stores { get; private set; }

        public static void Build(string gameDir, Action<string> progress = null)
        {
            lock (gate)
            {
                if (builtFor == gameDir && map != null) return;
                var m = new Dictionary<ulong, (TtpfStore, TtpfStore.Tex)>(); int n = 0;
                var dirs = new List<string> { Path.Combine(gameDir, "data", "ttdb") };
                var pack = Path.Combine(gameDir, "pack");
                if (Directory.Exists(pack)) dirs.AddRange(Directory.GetDirectories(pack).Select(d => Path.Combine(d, "data", "ttdb")));
                foreach (var d in dirs.Where(Directory.Exists))
                    foreach (var f in Directory.EnumerateFiles(d, "*.ttpf", SearchOption.AllDirectories).OrderBy(x => x))
                    {
                        progress?.Invoke(Path.GetFileName(f));
                        try { var st = new TtpfStore(new FileSource(f)); n++; foreach (var t in st.Textures) m.TryAdd(t.Hash, (st, t)); } catch (Exception) { }
                    }
                map = m; builtFor = gameDir; Stores = n;
            }
        }
        public static bool Ready(string gameDir) => builtFor == gameDir && map != null;

        // RGBA de la textura con el nivel de mip más grande que no pase de maxSize
        public static (byte[] rgba, int w, int h)? Get(ulong hash, int maxSize = 512)
        {
            if (map == null || !map.TryGetValue(hash, out var e)) return null;
            try
            {
                var it = e.store.Item(e.tex, null); int lv = 0;
                while (lv < it.Levels - 1 && Math.Max(it.W >> lv, it.H >> lv) > maxSize) lv++;
                return it.Decode(lv);
            }
            catch (Exception) { return null; }
        }
    }
}
