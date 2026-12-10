// Instalador de paquetes .oiv (formato de OpenIV) para GTA VI: archivos sueltos y cambios dentro de .rpf (RPF9).
using System.IO.Compression;
using System.Xml.Linq;

namespace OpenVI.Core
{
    public sealed class OivPackage
    {
        public string Name = "", Version = "", Author = "", Description = "", Target = "", Version2 = "";
        public ZipArchive Zip; public XElement Content;
        public List<string> Unsupported = new();
        public byte[] Icon;

        public static OivPackage Open(string path)
        {
            var z = ZipFile.OpenRead(path);
            var asm = z.Entries.FirstOrDefault(e => e.FullName.Equals("assembly.xml", StringComparison.OrdinalIgnoreCase)) ?? throw new GtaException("No es un paquete .oiv: falta assembly.xml.");
            XDocument x; using (var s = asm.Open()) x = XDocument.Load(s);
            var pkg = x.Root ?? throw new GtaException("assembly.xml vacío.");
            string V(XElement e, string n) => e?.Element(n)?.Value?.Trim() ?? "";
            var meta = pkg.Element("metadata");
            var p = new OivPackage
            {
                Zip = z, Content = pkg.Element("content") ?? new XElement("content"), Target = (string)pkg.Attribute("target") ?? "",
                Name = V(meta, "name"), Version = V(meta?.Element("version"), "major") is string mj && mj != "" ? mj + "." + V(meta.Element("version"), "minor") + (V(meta.Element("version"), "tag") is string tg && tg != "" ? " " + tg : "") : V(meta, "version"),
                Author = V(meta?.Element("author"), "displayName"), Description = V(meta, "description"), Version2 = (string)pkg.Attribute("version") ?? ""
            };
            var icon = z.Entries.FirstOrDefault(e => e.FullName.Equals("icon.png", StringComparison.OrdinalIgnoreCase));
            if (icon != null) using (var s = icon.Open()) { var ms = new MemoryStream(); s.CopyTo(ms); p.Icon = ms.ToArray(); }
            foreach (var e in p.Content.Descendants()) if (e.Name.LocalName is "fileDelete" or "defragmentation") p.Unsupported.Add(e.Name.LocalName + " " + ((string)e.Attribute("path") ?? e.Value));
            return p;
        }

        public byte[] Source(string src)
        {
            src = src.Replace('\\', '/').TrimStart('/');
            var e = Zip.Entries.FirstOrDefault(x => x.FullName.Replace('\\', '/').Equals("content/" + src, StringComparison.OrdinalIgnoreCase))
                 ?? Zip.Entries.FirstOrDefault(x => x.FullName.Replace('\\', '/').Equals(src, StringComparison.OrdinalIgnoreCase))
                 ?? throw new GtaException("Falta en el paquete: " + src);
            using var s = e.Open(); var ms = new MemoryStream(); s.CopyTo(ms); return ms.ToArray();
        }

        public int CountFiles() => Content.Descendants("add").Count() + Content.Descendants("delete").Count();

        /// <summary>Instala el paquete. resolveArchive(ruta relativa al juego) devuelve (archivo a leer, archivo a escribir).</summary>
        public List<string> Install(string gameDir, Func<string, (string read, string write)> resolveArchive, Func<string, string> looseTarget, Action<string> progress)
        {
            var log = new List<string>();
            foreach (var e in Content.Elements())
            {
                switch (e.Name.LocalName)
                {
                    case "add":
                        {
                            string rel = SafeRel(e.Value.Trim()); var t = looseTarget(rel);
                            progress?.Invoke(rel); Directory.CreateDirectory(Path.GetDirectoryName(t)); File.WriteAllBytes(t, Source((string)e.Attribute("source")));
                            log.Add("Copiado " + rel + " → " + t); break;
                        }
                    case "archive":
                        {
                            string rel = SafeRel((string)e.Attribute("path") ?? "");
                            var (read, write) = resolveArchive(rel);
                            if (!File.Exists(read)) throw new GtaException("No existe el archivo " + rel + " en la carpeta del juego.");
                            progress?.Invoke(rel);
                            Directory.CreateDirectory(Path.GetDirectoryName(write));
                            var tmp = write + ".openvi_tmp";
                            using (var src = new FileSource(read)) using (var f = File.Create(tmp)) Apply(src, e, rel, log, progress, f);
                            FileSource.CloseAll(write); File.Move(tmp, write, true);
                            log.Add("Guardado " + rel + " → " + write); break;
                        }
                    case "text":
                    case "xml":
                        {
                            string rel = SafeRel((string)e.Attribute("path") ?? ""); var t = looseTarget(rel);
                            var orig = Path.Combine(gameDir, rel);
                            byte[] cur = File.Exists(t) ? File.ReadAllBytes(t) : File.Exists(orig) ? File.ReadAllBytes(orig) : ((string)e.Attribute("createIfNotExist") == "True" ? Array.Empty<byte>() : throw new GtaException("No existe " + rel + "."));
                            var nb = e.Name.LocalName == "text" ? EditText(cur, e) : EditXml(cur, e);
                            Directory.CreateDirectory(Path.GetDirectoryName(t)); File.WriteAllBytes(t, nb); log.Add("Editado " + rel + " → " + t); break;
                        }
                    default: break;
                }
            }
            return log;
        }

        /// <summary>Ruta relativa del paquete, sin unidades, rutas absolutas ni «..»: un .oiv no puede escribir fuera
        /// de la carpeta del juego o de la de mods.</summary>
        public static string SafeRel(string rel)
        {
            var r = (rel ?? "").Trim().Replace('/', '\\').TrimStart('\\');
            if (r.Length == 0 || r.Contains(':') || r.StartsWith("\\") || Path.IsPathRooted(r) || r.Split('\\').Any(p => p == ".." || p == "." || p.Trim().Length == 0 && p.Length > 0)
                || r.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
                throw new GtaException("El paquete tiene una ruta no válida o que sale de la carpeta del juego: «" + rel + "». No se instala.");
            return r;
        }

        void Apply(ISource src, XElement arch, string label, List<string> log, Action<string> progress, Stream outp)
        {
            if (Bin.U32(src.Read(0, 4), 0) != Rpf9.MAGIC) throw new GtaException(label + " no es un RPF9 de GTA VI (los paquetes de GTA V no se pueden instalar en GTA VI).");
            var changes = new List<Rpf9Change>();
            List<VNode> files = null;
            VNode FindInner(string path)
            {
                files ??= Flatten(Rpf9.Parse(src, "x"));
                var lower = path.Replace('\\', '/').ToLowerInvariant(); var stem = lower.EndsWith(".rpf") ? lower[..^4] : lower;
                ulong h = NameDb.Murmur(stem);
                return files.FirstOrDefault(n => n.Tag is Rpf9EntryRef r && r.Name == h) ?? throw new GtaException("No está " + path + " dentro de " + label + ".");
            }
            var adds = new Dictionary<string, (string path, byte[] bytes, VNode existing)>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in arch.Elements())
            {
                string path = e.Name.LocalName == "archive" ? (string)e.Attribute("path") : e.Name.LocalName is "text" or "xml" ? (string)e.Attribute("path") : e.Value.Trim();
                path = (path ?? "").Replace('\\', '/');
                switch (e.Name.LocalName)
                {
                    case "add": adds[path] = (path, Source((string)e.Attribute("source")), null); NameDb.Add(path); log.Add("  + " + label + "/" + path); break;
                    case "delete": { adds.Remove(path); var c = Rpf9Change.Add(path, Array.Empty<byte>()); c.Delete = true; c.Bytes = null; changes.Add(c); log.Add("  − " + label + "/" + path); break; }
                    case "text":
                    case "xml":
                        {
                            byte[] cur; VNode ex = null;
                            if (adds.TryGetValue(path, out var prev)) { cur = prev.bytes; ex = prev.existing; }
                            else { ex = FindInner(path); cur = ex.GetBytes(); }
                            var nb = e.Name.LocalName == "text" ? EditText(cur, e) : EditXml(cur, e);
                            adds[path] = (path, nb, ex); log.Add("  ~ " + label + "/" + path); break;
                        }
                    case "archive":
                        {
                            var inner = FindInner(path); progress?.Invoke(label + "/" + path);
                            var nb = new MemoryStream(); Apply(inner.GetSource(), e, label + "/" + path, log, progress, nb);
                            changes.Add(Rpf9Change.Replace((Rpf9EntryRef)inner.Tag, nb.ToArray())); break;
                        }
                }
            }
            foreach (var a in adds.Values) changes.Add(a.existing != null ? Rpf9Change.Replace((Rpf9EntryRef)a.existing.Tag, a.bytes) : Rpf9Change.Add(a.path, a.bytes));
            Rpf9.Rebuild(src, changes, outp);
        }

        // <text>: <add>, <insert where="Before|After" line="…">, <replace line="…">, <delete>
        static byte[] EditText(byte[] cur, XElement e)
        {
            bool bom = cur.Length >= 3 && cur[0] == 0xEF && cur[1] == 0xBB && cur[2] == 0xBF;
            var text = Encoding.UTF8.GetString(cur, bom ? 3 : 0, cur.Length - (bom ? 3 : 0)); bool crlf = text.Contains("\r\n");
            var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
            if (lines.Count > 0 && lines[^1] == "") lines.RemoveAt(lines.Count - 1);
            int Find(string l) => lines.FindIndex(x => x.Trim() == l.Trim());
            foreach (var op in e.Elements())
            {
                string v = op.Value, line = (string)op.Attribute("line") ?? "";
                switch (op.Name.LocalName)
                {
                    case "add": lines.Add(v); break;
                    case "insert": { int i = Find(line); if (i < 0) throw new GtaException("No se encuentra la línea «" + line + "»."); lines.Insert((string)op.Attribute("where") == "Before" ? i : i + 1, v); break; }
                    case "replace": { int i = Find(line); if (i < 0) throw new GtaException("No se encuentra la línea «" + line + "»."); lines[i] = v; break; }
                    case "delete": { int i = Find(v); if (i >= 0) lines.RemoveAt(i); break; }
                }
            }
            var outText = string.Join(crlf ? "\r\n" : "\n", lines) + (crlf ? "\r\n" : "\n");
            var b = Encoding.UTF8.GetBytes(outText);
            return bom ? new byte[] { 0xEF, 0xBB, 0xBF }.Concat(b).ToArray() : b;
        }

        // <xml>: <add xpath append="First|Last">, <replace xpath>, <remove xpath>
        static byte[] EditXml(byte[] cur, XElement e)
        {
            var doc = cur.Length == 0 ? new XDocument() : XDocument.Load(new MemoryStream(cur), LoadOptions.PreserveWhitespace);
            foreach (var op in e.Elements())
            {
                var xp = (string)op.Attribute("xpath") ?? throw new GtaException("Falta xpath en <" + op.Name.LocalName + ">.");
                var targets = System.Xml.XPath.Extensions.XPathSelectElements(doc, xp).ToList();
                if (targets.Count == 0) throw new GtaException("El xpath «" + xp + "» no encuentra nada.");
                var frag = op.Elements().Select(x => new XElement(x)).ToList();
                foreach (var t in targets)
                    switch (op.Name.LocalName)
                    {
                        case "add": if ((string)op.Attribute("append") == "First") t.AddFirst(frag.Select(x => new XElement(x))); else t.Add(frag.Select(x => new XElement(x))); break;
                        case "replace": t.ReplaceWith(frag.Select(x => new XElement(x))); break;
                        case "remove": t.Remove(); break;
                    }
            }
            var ms = new MemoryStream(); doc.Save(ms, SaveOptions.DisableFormatting); return ms.ToArray();
        }

        static List<VNode> Flatten(List<VNode> kids)
        {
            var o = new List<VNode>(); var st = new Stack<VNode>(kids);
            while (st.Count > 0) { var n = st.Pop(); if (n.IsDir) foreach (var c in n.Children) st.Push(c); else o.Add(n); }
            return o;
        }
    }
}
