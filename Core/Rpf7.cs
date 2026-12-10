using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace OpenVI.Core
{
    public class VNode
    {
        public string Name = "", Path = "", Attrs = "", Hash = "", Error;
        public bool IsDir, NeedKeys, Loaded;
        public long Size, Stored, Virt;
        public VNode Parent;
        public List<VNode> Children;
        public Func<byte[]> GetBytes;
        public Func<ISource> GetSource;
        public string DiskPath;
        public object Tag;

        public string Ext { get { int i = Name.LastIndexOf('.'); return i < 0 ? "" : Name.Substring(i + 1).ToLowerInvariant(); } }
        public bool IsArchive => !IsDir && Ext == "rpf";
        public bool IsContainer => IsDir || IsArchive;

        public void SortChildren()
        {
            if (Children == null) return;
            Children.Sort((a, b) => a.IsDir != b.IsDir ? (a.IsDir ? -1 : 1) : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
            foreach (var c in Children) { c.Parent = this; if (c.IsDir) c.SortChildren(); }
        }

        public IEnumerable<VNode> AllFiles()
        {
            if (Children == null) yield break;
            foreach (var c in Children) { if (c.IsDir) foreach (var x in c.AllFiles()) yield return x; else yield return c; }
        }

        public static VNode Loose(string path)
        {
            var fi = new FileInfo(path);
            return new VNode
            {
                Name = fi.Name, Path = fi.Name, Size = fi.Length, DiskPath = path,
                GetBytes = () => File.ReadAllBytes(path), GetSource = () => new FileSource(path)
            };
        }
    }

    public static class Archives
    {
        // Carga el contenido de un .rpf (RPF7 de GTA V o RPF9 de GTA VI)
        public static List<VNode> Open(VNode n)
        {
            var src = n.GetSource();
            var h = src.Read(0, 16);
            if (h.Length >= 4 && Bin.U32(h, 0) == Rpf9.MAGIC) return Rpf9.Parse(src, n.Path);
            return Rpf7.Parse(src, n.Path, h);
        }
    }

    public static class Rpf7
    {
        public const uint MAGIC = 0x52504637, ENC_OPEN = 0x4E45504F, ENC_AES = 0x0FFFFFF9;

        public static string Describe(byte[] h)
        {
            string tag = new string(h.Take(4).Select(c => c >= 32 && c < 127 ? (char)c : '·').ToArray());
            string hex = string.Join(" ", h.Take(16).Select(x => x.ToString("x2")));
            var known = new Dictionary<string, string> {
                { "RPF0", "Rockstar Table Tennis" }, { "RPF2", "GTA IV" }, { "RPF3", "GTA IV: Episodes from Liberty City o Midnight Club LA" },
                { "RPF4", "Max Payne 3" }, { "RPF6", "Red Dead Redemption" }, { "RPF8", "Red Dead Redemption 2" }, { "7FPR", "GTA V de consola antigua (PS3 / Xbox 360)" } };
            string why = known.TryGetValue(tag, out var g) ? "Es un RPF de " + g + " y usa otro formato."
                : h.Length > 1 && h[0] == 0x50 && h[1] == 0x4B ? "En realidad es un ZIP (por ejemplo, un paquete .oiv renombrado)."
                : h.All(x => x == 0) ? "Los primeros bytes están a cero: el archivo está vacío o dañado."
                : "No tiene la cabecera de un RPF conocido.";
            return why + " Cabecera: «" + tag + "» (" + hex + ").";
        }

        public static List<VNode> Parse(ISource src, string name, byte[] h = null)
        {
            h ??= src.Read(0, 16);
            if (h.Length < 16 || Bin.U32(h, 0) != MAGIC) throw new GtaException(Describe(h));
            uint count = Bin.U32(h, 4), nlen = Bin.U32(h, 8), enc = Bin.U32(h, 12);
            if (enc != 0 && enc != ENC_OPEN)
                throw new GtaException("Este RPF está cifrado con las claves de GTA V (" + (enc == ENC_AES ? "AES" : "NG") +
                    "). Son los archivos originales de Rockstar y no se abren sin el juego. Los RPF de mods (formato OpenIV) sí se abren.");
            if (count == 0 || count > 2000000) throw new GtaException("RPF dañado: número de entradas inválido.");
            var t = src.Read(16, (int)(count * 16 + nlen));
            int nb = (int)count * 16;
            string NameAt(uint o) { int s = nb + (int)o, e = s; while (e < t.Length && t[e] != 0) e++; return Encoding.UTF8.GetString(t, s, Math.Max(0, e - s)); }
            var E = new List<Dictionary<string, object>>();
            var dirs = new List<(bool dir, string name, uint idx, uint cnt, VNode node)>();
            for (int i = 0; i < count; i++)
            {
                int o = i * 16; uint lo = Bin.U32(t, o), hi = Bin.U32(t, o + 4);
                if (hi == 0x7FFFFF00) { dirs.Add((true, NameAt(lo), Bin.U32(t, o + 8), Bin.U32(t, o + 12), null)); continue; }
                VNode node;
                if ((hi & 0x80000000) == 0)
                {
                    uint size = (lo >> 16) | ((hi & 0xFF) << 16); long offset = (long)((hi >> 8) & 0xFFFFFF) * 512;
                    uint usize = Bin.U32(t, o + 8); bool encrypted = Bin.U32(t, o + 12) == 1;
                    node = new VNode { Name = NameAt(lo & 0xFFFF), Size = usize != 0 ? usize : size, Stored = size != 0 ? size : usize, Attrs = size > 0 ? "Comprimido" : "" };
                    if (encrypted) node.Attrs = "Cifrado";
                    node.GetBytes = () =>
                    {
                        if (encrypted) throw new GtaException("Este archivo está cifrado con las claves de GTA V y no se puede leer sin el juego.");
                        if (size == 0) return src.Read(offset, (int)usize);
                        var raw = src.Read(offset, (int)size); return Inflate.RawFast(raw, 0, raw.Length);
                    };
                    var nn = node;
                    node.GetSource = () => (size == 0 && !encrypted) ? new SubSource(src, offset, usize) : (ISource)new MemSource(nn.GetBytes());
                }
                else
                {
                    uint size = (uint)(t[o + 2] | (t[o + 3] << 8) | (t[o + 4] << 16));
                    long offset = (long)((t[o + 5] | (t[o + 6] << 8) | (t[o + 7] << 16)) & 0x7FFFFF) * 512;
                    uint sf = Bin.U32(t, o + 8), gf = Bin.U32(t, o + 12);
                    string nm = NameAt(Bin.U16(t, o));
                    bool encrypted = nm.EndsWith(".ysc", StringComparison.OrdinalIgnoreCase);
                    if (size == 0xFFFFFF) { var b = src.Read(offset, 16); size = (uint)(b[7] | (b[14] << 8) | (b[5] << 16) | (b[2] << 24)); }
                    node = new VNode { Name = nm, Size = Rsc.FlagsSize(sf) + Rsc.FlagsSize(gf), Stored = size, Attrs = encrypted ? "Recurso, cifrado" : "Recurso v" + Rsc.FlagsVersion(sf, gf) };
                    node.GetBytes = () =>
                    {
                        if (encrypted) throw new GtaException("Este script está cifrado con las claves de GTA V.");
                        var raw = src.Read(offset, (int)size);
                        Bin.W32(raw, 0, Rsc.MAGIC); Bin.W32(raw, 4, Rsc.FlagsVersion(sf, gf)); Bin.W32(raw, 8, sf); Bin.W32(raw, 12, gf);
                        return raw;
                    };
                    var nn = node; node.GetSource = () => new MemSource(nn.GetBytes());
                }
                dirs.Add((false, node.Name, 0, 0, node));
            }
            if (dirs.Count == 0 || !dirs[0].dir) throw new GtaException("RPF dañado: falta la carpeta raíz.");
            List<VNode> Build(int di, string path)
            {
                var d = dirs[di]; var kids = new List<VNode>();
                for (uint i = d.idx; i < d.idx + d.cnt && i < dirs.Count; i++)
                {
                    var e = dirs[(int)i]; string p = path + "/" + e.name;
                    if (e.dir) kids.Add(new VNode { IsDir = true, Name = e.name, Path = p, Children = Build((int)i, p), Loaded = true });
                    else { e.node.Path = p; kids.Add(e.node); }
                }
                return kids;
            }
            var root = new VNode { Children = Build(0, name) }; root.SortChildren();
            foreach (var c in root.Children) c.Parent = null;
            return root.Children;
        }
    }
}
