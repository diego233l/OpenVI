using System.Threading.Tasks;
using System.Windows.Forms;
using OpenVI.Core;

namespace OpenVI
{
    // Edición dentro de archivos RPF9 de GTA VI (importar, reemplazar, eliminar), como el modo edición de OpenIV
    public partial class MainForm
    {
        // El .rpf (o carpeta) que contiene a n, subiendo hasta el archivo del disco
        static VNode ArchiveOf(VNode n) { var a = n; while (a != null && !(a.IsArchive && a.Children != null)) a = a.Parent; return a; }
        static List<VNode> Chain(VNode archive) { var l = new List<VNode>(); for (var a = archive; a != null; a = a.Parent) if (a.IsArchive) { l.Add(a); if (a.DiskPath != null) break; } return l; }
        static bool InArchive(VNode n) => n != null && n.DiskPath == null && n.Parent != null && ArchiveOf(n.IsArchive && n.Children != null && n.DiskPath == null ? n : n.Parent) != null;

        // ¿Dónde se guarda el .rpf editado? Los originales del juego nunca se tocan.
        string EditTarget(VNode disk, out bool inPlace)
        {
            inPlace = false; var p = disk.DiskPath;
            var gd = GameDir;
            bool underMods = (gd != null && IsUnder(p, Path.Combine(gd, "mods"))) || IsUnder(p, VictoryModsDir) || IsUnder(p, LarpModsDir);
            if (underMods || gd == null || !IsUnder(p, gd)) { inPlace = true; return p; }
            string rel = Path.GetRelativePath(gd, p);
            if (Directory.Exists(Path.GetDirectoryName(LarpModsDir))) { EnsureLarpLoader(); return Path.Combine(LarpModsDir, rel); }
            bool victory = Directory.Exists(Path.GetDirectoryName(Path.GetDirectoryName(VictoryModsDir)));
            return Path.Combine(victory ? VictoryModsDir : Path.Combine(gd, "mods"), rel);
        }

        async Task<bool> ApplyArchive(VNode archive, List<Rpf9Change> changes, string what)
        {
            if (!RequireEdit()) return false;
            var chain = Chain(archive); var disk = chain.Last();
            if (chain.Any(a => !(a.Tag is Rpf9EntryRef) && a.DiskPath == null) || Bin.U32(disk.GetSource().Read(0, 4), 0) != Rpf9.MAGIC)
                throw new GtaException("Por ahora OpenVI solo puede editar archivos RPF9 de GTA VI.");
            string target = EditTarget(disk, out bool inPlace);
            if (!inPlace && MessageBox.Show(this,
                "OpenVI no modifica los archivos originales del juego.\n\nEl archivo editado (" + Bin.FmtSize(new FileInfo(disk.DiskPath).Length) + ") se guardará en:\n" + target +
                (target.StartsWith(VictoryModsDir, StringComparison.OrdinalIgnoreCase) ? "\n\n(Carpeta del cargador de mods de VIctory: el juego lo carga en lugar del original.)" : "") +
                (target.StartsWith(LarpModsDir, StringComparison.OrdinalIgnoreCase) ? "\n\n(Carpeta de mods de Larp: con openvi_mods.dll en Larp\\mods, el juego lo carga en lugar del original." + (File.Exists(Path.Combine(Path.GetDirectoryName(LarpModsDir), "openvi_mods.dll")) ? ")" : " ¡Ojo! Falta openvi_mods.dll en Larp\\mods.)") : "") +
                (File.Exists(target) ? "\n\nYa existe una copia allí: se editará esa copia." : "") + "\n\n¿Seguir?",
                "Copiar a mods y editar", MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes) return false;

            // si ya hay una copia en mods, se edita esa copia (con la misma ruta interna)
            string innerPath = archive.Path.Substring(disk.Path.Length);
            VNode baseDisk = disk; List<VNode> baseChain = chain;
            if (!inPlace && File.Exists(target))
            {
                var copy = VNode.Loose(target); copy.Path = disk.Path; copy.Children = Archives.Open(copy); foreach (var k in copy.Children) k.Parent = copy;
                VNode Find(VNode n, string path) { if (n.Path == path) return n; foreach (var c in n.Children ?? new()) if (path == c.Path || path.StartsWith(c.Path + "/")) { if (c.IsArchive && c.Children == null) { c.Children = Archives.Open(c); foreach (var k in c.Children) k.Parent = c; } var r = Find(c, path); if (r != null) return r; } return null; }
                var a2 = Find(copy, archive.Path) ?? throw new GtaException("En la copia de mods no está " + archive.Path + ".");
                // traducir los cambios de reemplazo/eliminación no hace falta: se identifican por nombre y tipo
                baseChain = Chain(a2); baseDisk = copy;
            }
            Busy(what + "…"); Cursor = Cursors.WaitCursor;
            try
            {
                await Task.Run(() =>
                {
                    byte[] bytes = null;
                    for (int i = 0; i < baseChain.Count; i++)
                    {
                        var a = baseChain[i]; var src = a.GetSource();
                        var ch = i == 0 ? changes : new List<Rpf9Change> { Rpf9Change.Replace((Rpf9EntryRef)baseChain[i - 1].Tag, bytes) };
                        if (i < baseChain.Count - 1) { var ms = new MemoryStream(); Rpf9.Rebuild(src, ch, ms); bytes = ms.ToArray(); }
                        else
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(target));
                            var tmp = target + ".openvi_tmp";
                            using (var f = File.Create(tmp)) Rpf9.Rebuild(src, ch, f);
                            FileSource.CloseAll(target);
                            File.Move(tmp, target, true);
                        }
                    }
                });
            }
            finally { Idle(); Cursor = Cursors.Default; }

            // recargar y volver al mismo sitio
            string backTo = current?.Path ?? archive.Path;
            if (inPlace)
            {
                disk.Children = null; disk.Loaded = false;
                if (!await EnsureLoaded(disk)) return true;
                Navigate(FindPath(disk, backTo) ?? disk, false);
            }
            else
            {
                var top = root.Children.FirstOrDefault(c => c.DiskPath != null && IsUnder(target, c.DiskPath));
                VNode node;
                if (top != null) { ReloadDisk(null); node = FindDisk(target); }
                else { OpenPaths(new[] { target }); node = root.Children.LastOrDefault(c => c.DiskPath != null && SamePath(c.DiskPath, target)); }
                if (node != null && await EnsureLoaded(node))
                {
                    string suffix = backTo.StartsWith(disk.Path) ? backTo.Substring(disk.Path.Length) : "";
                    Navigate(FindPath(node, node.Path + suffix) ?? node, true);
                }
            }
            sSel.Text = what + ": guardado en " + target;
            return true;
        }

        VNode FindDisk(string path)
        {
            foreach (var top in root.Children)
            {
                var st = new Stack<VNode>(); st.Push(top);
                while (st.Count > 0) { var n = st.Pop(); if (n.DiskPath != null && SamePath(n.DiskPath, path)) return n; if (n.IsDir && n.DiskPath != null && n.Children != null && IsUnder(path, n.DiskPath)) foreach (var c in n.Children) st.Push(c); }
            }
            return null;
        }
        VNode FindPath(VNode from, string path)
        {
            if (from.Path == path) return from;
            foreach (var c in from.Children ?? new List<VNode>())
                if (path == c.Path || path.StartsWith(c.Path + "/"))
                {
                    if (c.IsArchive && c.Children == null) { try { c.Children = Archives.Open(c); foreach (var k in c.Children) k.Parent = c; c.Loaded = true; } catch (Exception) { return c; } }
                    var r = FindPath(c, path); if (r != null) return r;
                }
            return null;
        }

        // Ruta de una entrada dentro de su .rpf
        static string InnerPath(VNode archive, VNode folder, string name)
        {
            string rel = folder.Path.Length > archive.Path.Length ? folder.Path.Substring(archive.Path.Length + 1) + "/" : "";
            if (rel.StartsWith("(sin nombre)/")) rel = rel.Substring("(sin nombre)/".Length);
            return rel + name;
        }

        async Task ImportIntoArchive(VNode folder, string[] paths)
        {
            var archive = folder.IsArchive ? folder : ArchiveOf(folder.Parent);
            var changes = new List<Rpf9Change>(); int rep = 0, add = 0;
            foreach (var p in paths)
            {
                if (Directory.Exists(p)) { foreach (var f in Directory.EnumerateFiles(p, "*", SearchOption.AllDirectories)) AddOne(f, InnerPath(archive, folder, Path.GetFileName(p) + "/" + Path.GetRelativePath(p, f).Replace('\\', '/'))); }
                else AddOne(p, InnerPath(archive, folder, Path.GetFileName(p)));
            }
            void AddOne(string file, string inner)
            {
                var name = Path.GetFileName(file);
                var same = folder.Children?.FirstOrDefault(c => !c.IsDir && c.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && c.Tag is Rpf9EntryRef);
                var bytes = File.ReadAllBytes(file);
                if (same != null && !inner.Contains('/')) { changes.Add(Rpf9Change.Replace((Rpf9EntryRef)same.Tag, bytes)); rep++; }
                else { changes.Add(Rpf9Change.Add(inner, bytes)); NameDb.Add(inner); add++; }
            }
            if (changes.Count == 0) return;
            await ApplyArchive(archive, changes, "Importando " + (add > 0 ? add + " nuevos" : "") + (add > 0 && rep > 0 ? " y " : "") + (rep > 0 ? rep + " reemplazados" : ""));
        }

        async void ReplaceSelected()
        {
            var n = Selected().FirstOrDefault();
            if (n == null || n.IsDir || !(n.Tag is Rpf9EntryRef r)) throw new GtaException("Selecciona un archivo de dentro de un .rpf de GTA VI.");
            if (!RequireEdit()) return;
            using var d = new OpenFileDialog { Title = "Reemplazar " + n.Name, FileName = n.Name };
            if (d.ShowDialog(this) != DialogResult.OK) return;
            var bytes = File.ReadAllBytes(d.FileName);
            if (n.Virt > 0 && bytes.Length != n.Size && !(bytes.Length % 16 == 0))
                throw new GtaException("Para reemplazar un recurso (." + n.Ext + ") hace falta el recurso descomprimido, tal como lo exporta OpenVI.");
            await ApplyArchive(ArchiveOf(n.Parent), new List<Rpf9Change> { Rpf9Change.Replace(r, bytes) }, "Reemplazando " + n.Name);
        }

        // Guarda los cambios de un editor en el archivo original (disco) o dentro de su .rpf
        // Datos PSIN editados como XML: los valores se vuelven a escribir en el binario (misma estructura)
        Func<byte[], Task<bool>> PsinSaver(VNode n, byte[] original, long virt = 0)
        {
            var save = TextSaver(n); if (save == null) return null;
            var cur = original;
            return async xml =>
            {
                byte[] bin;
                try { bin = Core.PsoEdit.Apply(cur, Encoding.UTF8.GetString(xml), NameDb.Parser, NameDb.Path64, virt); }
                catch (GtaException e) { MessageBox.Show(this, e.Message, "No se puede guardar", MessageBoxButtons.OK, MessageBoxIcon.Warning); return false; }
                if (ReferenceEquals(bin, cur)) { MessageBox.Show(this, "No hay valores cambiados.", "OpenVI"); return true; }
                if (!await save(bin)) return false;
                cur = bin; return true;
            };
        }

        Func<byte[], Task<bool>> TextSaver(VNode n)
        {
            if (n.DiskPath != null) return async bytes =>
            {
                if (!RequireEdit()) return false;
                var gd = GameDir;
                if (gd != null && IsUnder(n.DiskPath, gd) && !IsUnder(n.DiskPath, Path.Combine(gd, "mods")) &&
                    MessageBox.Show(this, "«" + n.Name + "» es un archivo original del juego. ¿Sobrescribirlo?\n\n(Se guarda una copia de seguridad como " + n.Name + ".bak)", "Guardar", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return false;
                if (gd != null && IsUnder(n.DiskPath, gd) && !File.Exists(n.DiskPath + ".bak")) File.Copy(n.DiskPath, n.DiskPath + ".bak");
                await File.WriteAllBytesAsync(n.DiskPath, bytes); n.Size = bytes.Length; return true;
            };
            if (n.Tag is Rpf9EntryRef r) return async bytes => await ApplyArchive(ArchiveOf(n.Parent), new List<Rpf9Change> { Rpf9Change.Replace(r, bytes) }, "Guardando " + n.Name);
            return null;
        }

        // Guarda un almacén de texturas .ttpf modificado (sobre el original, con copia de seguridad .bak)
        Func<TtpfStore, Task<bool>> StoreSaver(VNode n) => async store =>
        {
            if (!RequireEdit()) return false;
            var path = n.DiskPath; var bak = path + ".bak";
            if (MessageBox.Show(this, "Los .ttpf no van dentro de un .rpf, así que el juego solo los lee de su carpeta: se sobrescribirá\n" + path +
                (File.Exists(bak) ? "\n\n(Ya hay una copia de seguridad del original: " + Path.GetFileName(bak) + ")" : "\n\nAntes se guarda una copia de seguridad del original (" + Path.GetFileName(bak) + ", " + Bin.FmtSize(new FileInfo(path).Length) + ").") +
                "\n\n¿Guardar?", "Guardar texturas", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return false;
            Busy("Guardando " + n.Name + "…"); Cursor = Cursors.WaitCursor;
            try
            {
                await Task.Run(() =>
                {
                    if (!File.Exists(bak)) File.Copy(path, bak);
                    var tmp = path + ".openvi_tmp";
                    using (var f = File.Create(tmp)) store.Save(f);
                    FileSource.CloseAll(path); File.Move(tmp, path, true);
                    store.Reload();
                });
            }
            finally { Idle(); Cursor = Cursors.Default; }
            sSel.Text = n.Name + " guardado (copia del original: " + Path.GetFileName(bak) + ")";
            return true;
        };

        async Task DeleteInArchive(List<VNode> sel)
        {
            var files = sel.SelectMany(n => n.IsDir ? (IEnumerable<VNode>)n.AllFiles() : new[] { n }).Where(n => n.Tag is Rpf9EntryRef).ToList();
            if (files.Count == 0) return;
            if (MessageBox.Show(this, (files.Count == 1 ? "¿Eliminar «" + files[0].Name + "» del archivo?" : "¿Eliminar " + files.Count + " archivos del archivo?") + "\n\nSe guardará una copia editada; el original no se toca.",
                "Eliminar", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            var archive = ArchiveOf(sel[0].Parent);
            await ApplyArchive(archive, files.Select(f => Rpf9Change.Remove((Rpf9EntryRef)f.Tag)).ToList(), "Eliminando " + files.Count + " archivos");
        }
    }
}
