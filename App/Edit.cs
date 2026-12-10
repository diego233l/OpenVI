using System.Threading.Tasks;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.VisualBasic.FileIO;
using OpenVI.Core;

namespace OpenVI
{
    // Modo edición, carpeta del juego y carpeta "mods" (al estilo de OpenIV)
    public partial class MainForm
    {
        static string GameDirPath => Path.Combine(DataDir, "carpeta_juego.txt");
        static bool ShowAllFiles = true;
        bool editMode;
        string gameDir;
        readonly ToolStripStatusLabel sEdit = new ToolStripStatusLabel { Text = "Modo edición: no", ForeColor = Color.DimGray };
        ToolStripMenuItem mEdit;

        // ---------- carpeta del juego ----------
        string GameDir
        {
            get
            {
                if (gameDir != null) return gameDir;
                try { if (File.Exists(GameDirPath)) { var d = File.ReadAllText(GameDirPath).Trim(); if (Directory.Exists(d)) return gameDir = d; } } catch (Exception) { }
                foreach (var c in GameDirCandidates()) if (Directory.Exists(c) && Directory.EnumerateFiles(c, "*.rpf").Any()) return gameDir = c;
                return null;
            }
            set { gameDir = value; try { Directory.CreateDirectory(DataDir); File.WriteAllText(GameDirPath, value ?? ""); } catch (Exception) { } }
        }

        static IEnumerable<string> GameDirCandidates()
        {
            var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            // Larp guarda la carpeta del juego en game-dir.txt
            string larp = Path.Combine(docs, "Larp", "game-dir.txt");
            if (File.Exists(larp)) { string d = null; try { d = File.ReadAllText(larp).Trim().Trim('"'); } catch (Exception) { } if (!string.IsNullOrEmpty(d)) yield return d; }
            yield return Path.Combine(docs, "Grand Theft Auto 6");
            yield return Path.Combine(docs, "Grand Theft Auto VI");
        }

        void AutoOpenGame()
        {
            if (game != "GTA VI") return;
            var d = GameDir; if (d == null) return;
            if (root.Children.Any(c => c.DiskPath != null && SamePath(c.DiskPath, d))) return;
            try { OpenPaths(new[] { d }); } catch (Exception) { }
        }
        void OpenGameFolder()
        {
            var d = GameDir; if (d == null) { PickGameFolder(); return; }
            var have = root.Children.FirstOrDefault(c => c.DiskPath != null && SamePath(c.DiskPath, d));
            if (have != null) Navigate(have); else OpenPaths(new[] { d });
        }
        void PickGameFolder()
        {
            using var f = new FolderBrowserDialog { Description = "Carpeta del juego (donde están los .rpf)", UseDescriptionForTitle = true, SelectedPath = GameDir ?? "" };
            if (f.ShowDialog(this) != DialogResult.OK) return;
            GameDir = f.SelectedPath; OpenGameFolder();
        }
        static bool SamePath(string a, string b) => string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

        // ---------- menús ----------
        void AddEditMenu(ToolStripMenuItem edit)
        {
            mEdit = Item("Modo edición", ToggleEdit, Keys.Control | Keys.E);
            edit.DropDownItems.AddRange(new ToolStripItem[] { new ToolStripSeparator(), mEdit,
                Item("Nueva carpeta", NewFolder, Keys.Control | Keys.Shift | Keys.N), Item("Importar archivos…", ImportDialog, Keys.Control | Keys.I),
                Item("Reemplazar…", ReplaceSelected, Keys.Control | Keys.R), Item("Renombrar", RenameSelected, Keys.F2), Item("Eliminar (Supr)", DeleteSelected),
                new ToolStripSeparator(), Item("Copiar a la carpeta «mods»", () => CopyToMods(false), Keys.Control | Keys.M),
                Item("Copiar a los mods de VIctory (vicerpf)", () => CopyToMods(true)), Item("Abrir la carpeta «mods»", OpenModsFolder) });
            var b = new ToolStripButton("Modo edición") { CheckOnClick = false, ToolTipText = "Activa o desactiva el modo edición (Ctrl+E)" };
            b.Click += (s, e) => Safe(ToggleEdit);
            tools.Items.Add(new ToolStripSeparator()); tools.Items.Add(b);
            editButton = b;
        }
        ToolStripButton editButton;

        void AddEditContext(ContextMenuStrip c)
        {
            var sep = new ToolStripSeparator();
            var mods = Item("Copiar a la carpeta «mods»", () => CopyToMods(false));
            var vic = Item("Copiar a los mods de VIctory (vicerpf)", () => CopyToMods(true));
            var ren = Item("Renombrar", RenameSelected); var del = Item("Eliminar", DeleteSelected); var repl = Item("Reemplazar…", ReplaceSelected);
            var show = Item("Mostrar en el Explorador", ShowInExplorer);
            c.Items.AddRange(new ToolStripItem[] { sep, mods, vic, show, repl, ren, del });
            c.Opening += (s, e) =>
            {
                var sel = Selected().ToList();
                bool onDisk = sel.All(n => n.DiskPath != null);
                vic.Visible = sel.All(n => n.IsArchive && n.Ext == "rpf");
                bool inArc = sel.Count > 0 && sel.All(n => n.DiskPath == null && (n.Tag is Rpf9EntryRef || n.IsDir));
                ren.Visible = editMode && onDisk && sel.All(n => n.Parent != root);
                del.Visible = editMode && ((onDisk && sel.All(n => n.Parent != root)) || inArc);
                repl.Visible = editMode && sel.Count == 1 && sel[0].Tag is Rpf9EntryRef && !sel[0].IsDir;
                ren.Enabled = sel.Count == 1;
                show.Visible = sel.Count == 1 && (sel[0].DiskPath != null);
            };
        }

        void ToggleEdit()
        {
            if (!editMode && MessageBox.Show(this,
                "En el modo edición puedes importar, reemplazar y eliminar archivos, tanto sueltos como dentro de los .rpf de GTA VI, y crear o renombrar carpetas del disco.\n\n" +
                "Los .rpf originales del juego no se tocan: al editar uno se guarda una copia en la carpeta de mods (la de VIctory si está instalado).\n\n" +
                "Consejo (como en OpenIV): no toques los archivos originales del juego. Copia antes lo que quieras cambiar a la carpeta «mods» " +
                "(clic derecho → Copiar a la carpeta «mods») y edita allí.\n\n¿Activar el modo edición?",
                "Modo edición", MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes) return;
            SetEdit(!editMode);
        }
        void SetEdit(bool on)
        {
            editMode = on;
            mEdit.Checked = editMode; if (editButton != null) editButton.Checked = editMode;
            sEdit.Text = "Modo edición: " + (editMode ? "SÍ" : "no"); sEdit.ForeColor = editMode ? Color.FromArgb(190, 60, 20) : Color.DimGray;
            sEdit.Font = new Font(sEdit.Font, editMode ? FontStyle.Bold : FontStyle.Regular);
        }

        bool RequireEdit()
        {
            if (editMode) return true;
            if (MessageBox.Show(this, "Esta acción necesita el modo edición (los .rpf originales del juego no se tocan: se guarda una copia en la carpeta de mods). ¿Activarlo?", "OpenVI", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) SetEdit(true);
            return editMode;
        }

        bool InArchiveView => current != null && current != root && ((current.IsArchive && current.Children != null) || (current.DiskPath == null && ArchiveOf(current) != null));

        string CurrentDiskFolder()
        {
            if (current?.DiskPath != null && current.IsDir) return current.DiskPath;
            if (InArchiveView)
                throw new GtaException("Dentro de un .rpf no hay carpetas reales: usa «Importar archivos…» o arrastra archivos aquí (se guardan con su ruta).");
            throw new GtaException("Abre primero una carpeta del disco (por ejemplo, la del juego con Ctrl+G).");
        }

        // ---------- operaciones en disco ----------
        void NewFolder()
        {
            if (!RequireEdit()) return;
            var dir = CurrentDiskFolder();
            string name = Prompt("Nueva carpeta", "Nombre de la carpeta:", "Nueva carpeta"); if (string.IsNullOrWhiteSpace(name)) return;
            var p = Path.Combine(dir, name.Trim());
            if (Directory.Exists(p) || File.Exists(p)) throw new GtaException("Ya existe «" + name + "».");
            Directory.CreateDirectory(p); ReloadDisk(name.Trim());
        }

        async void ImportDialog()
        {
            if (!RequireEdit()) return;
            if (InArchiveView)
            {
                using var d2 = new OpenFileDialog { Multiselect = true, Title = "Importar archivos a " + current.Name };
                if (d2.ShowDialog(this) == DialogResult.OK) await ImportIntoArchive(current, d2.FileNames);
                return;
            }
            var dir = CurrentDiskFolder();
            using var d = new OpenFileDialog { Multiselect = true, Title = "Importar archivos a " + dir };
            if (d.ShowDialog(this) != DialogResult.OK) return;
            ImportInto(dir, d.FileNames);
        }

        async void DropFiles(string[] paths)
        {
            if (editMode && InArchiveView)
            { try { await ImportIntoArchive(current, paths); } catch (Exception ex) { Error(ex.Message); } return; }
            if (editMode && current?.DiskPath != null && current.IsDir) ImportInto(current.DiskPath, paths);
            else OpenPaths(paths);
        }

        void ImportInto(string dir, string[] paths)
        {
            int n = 0;
            foreach (var p in paths)
            {
                var target = Path.Combine(dir, Path.GetFileName(p.TrimEnd('\\', '/')));
                if (SamePath(p, target)) continue;
                if ((File.Exists(target) || Directory.Exists(target)) &&
                    MessageBox.Show(this, "Ya existe «" + Path.GetFileName(target) + "». ¿Reemplazarlo?", "Importar", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) continue;
                if (Directory.Exists(p)) FileSystem.CopyDirectory(p, target, UIOption.AllDialogs);
                else FileSystem.CopyFile(p, target, UIOption.AllDialogs);
                n++;
            }
            ReloadDisk(null); sSel.Text = n + " elementos importados";
        }

        void RenameSelected()
        {
            var sel = Selected().ToList(); if (sel.Count != 1) return;
            var n = sel[0]; if (n.DiskPath == null) throw new GtaException("Solo se pueden renombrar archivos y carpetas del disco.");
            if (!RequireEdit()) return;
            string name = Prompt("Renombrar", "Nuevo nombre:", n.Name); if (string.IsNullOrWhiteSpace(name) || name == n.Name) return;
            if (n.IsDir) FileSystem.RenameDirectory(n.DiskPath, name.Trim()); else FileSystem.RenameFile(n.DiskPath, name.Trim());
            ReloadDisk(name.Trim());
        }

        async void DeleteSelected()
        {
            var inArc = Selected().Where(n => n.DiskPath == null && (n.Tag is Rpf9EntryRef || n.IsDir) && n.Parent != root).ToList();
            if (inArc.Count > 0) { if (!RequireEdit()) return; try { await DeleteInArchive(inArc); } catch (Exception ex) { Error(ex.Message); } return; }
            var sel = Selected().Where(n => n.DiskPath != null && n.Parent != root).ToList(); if (sel.Count == 0) return;
            if (!RequireEdit()) return;
            var gd = GameDir;
            bool original = gd != null && sel.Any(n => IsUnder(n.DiskPath, gd) && !IsUnder(n.DiskPath, Path.Combine(gd, "mods")));
            string msg = (sel.Count == 1 ? "¿Enviar «" + sel[0].Name + "» a la papelera?" : "¿Enviar " + sel.Count + " elementos a la papelera?") +
                (original ? "\n\nCuidado: son archivos originales del juego, no de la carpeta «mods»." : "");
            if (MessageBox.Show(this, msg, "Eliminar", MessageBoxButtons.YesNo, original ? MessageBoxIcon.Warning : MessageBoxIcon.Question) != DialogResult.Yes) return;
            foreach (var n in sel)
            {
                if (n.IsDir) FileSystem.DeleteDirectory(n.DiskPath, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                else FileSystem.DeleteFile(n.DiskPath, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
            }
            ReloadDisk(null);
        }

        static bool IsUnder(string path, string dir)
        {
            var a = Path.GetFullPath(path).TrimEnd('\\') + "\\"; var b = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
            return a.StartsWith(b, StringComparison.OrdinalIgnoreCase);
        }

        void ShowInExplorer()
        {
            var n = Selected().FirstOrDefault(); if (n?.DiskPath == null) return;
            System.Diagnostics.Process.Start("explorer.exe", n.IsDir ? "\"" + n.DiskPath + "\"" : "/select,\"" + n.DiskPath + "\"");
        }

        // Vuelve a leer del disco la carpeta abierta que contiene la vista actual
        void ReloadDisk(string selectName)
        {
            var top = current; while (top != null && top.Parent != root && top.Parent != null) top = top.Parent;
            if (top == null || top.DiskPath == null || !top.IsDir) { Refresh2(); return; }
            string rel = current.Path; int idx = root.Children.IndexOf(top);
            var fresh = FolderNode(top.DiskPath); fresh.Parent = root;
            if (idx >= 0) root.Children[idx] = fresh; else root.Children.Add(fresh);
            VNode Find(VNode n, string path)
            {
                if (n.Path == path) return n;
                foreach (var c in n.Children ?? new List<VNode>()) if (c.IsDir && (path == c.Path || path.StartsWith(c.Path + "/"))) { var r = Find(c, path); if (r != null) return r; }
                return null;
            }
            var target = Find(fresh, rel) ?? fresh;
            back.Clear(); fwd.Clear(); RebuildTree(); Navigate(target, false);
            if (selectName != null) foreach (ListViewItem i in list.Items) if (((VNode)i.Tag).Name == selectName) { i.Selected = true; i.EnsureVisible(); }
        }

        // ---------- carpeta mods ----------
        string ModsDir => Directory.Exists(Path.GetDirectoryName(LarpModsDir)) ? LarpModsDir : GameDir == null ? null : Path.Combine(GameDir, "mods");

        // Instala (o actualiza) el cargador openvi_mods.dll en Larp\mods: quita la firma de los .rpf y carga los de Larp\mods\rpf
        static void EnsureLarpLoader()
        {
            try
            {
                var dir = Path.GetDirectoryName(LarpModsDir); if (!Directory.Exists(dir)) return;
                Directory.CreateDirectory(LarpModsDir);
                using var s = typeof(MainForm).Assembly.GetManifestResourceStream("OpenVI.openvi_mods.dll"); if (s == null) return;
                var ms = new MemoryStream(); s.CopyTo(ms); var bytes = ms.ToArray();
                var dst = Path.Combine(dir, "openvi_mods.dll");
                if (File.Exists(dst + ".disabled")) return;  // desactivado por el usuario en el gestor de plugins
                if (!File.Exists(dst) || !File.ReadAllBytes(dst).AsSpan().SequenceEqual(bytes)) File.WriteAllBytes(dst, bytes);
            }
            catch (Exception e) { Program.Log(new Exception("cargador Larp: " + e.Message, e)); }
        }
        static string LarpModsDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Larp", "mods", "rpf");
        static string VictoryModsDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory", "mods", "rpf");

        void OpenModsFolder()
        {
            var m = ModsDir ?? throw new GtaException("Elige primero la carpeta del juego (Archivo → Elegir la carpeta del juego).");
            Directory.CreateDirectory(m); System.Diagnostics.Process.Start("explorer.exe", "\"" + m + "\"");
        }

        // Ruta relativa a la carpeta del juego de un nodo (los .rpf se tratan como carpetas)
        string GameRelative(VNode n)
        {
            var gd = GameDir ?? throw new GtaException("Elige primero la carpeta del juego (Archivo → Elegir la carpeta del juego).");
            if (n.DiskPath != null)
            {
                if (!IsUnder(n.DiskPath, gd)) throw new GtaException("«" + n.Name + "» no está dentro de la carpeta del juego:\n" + gd);
                return Path.GetRelativePath(gd, n.DiskPath);
            }
            var top = n; while (top.Parent != null && top.Parent != root) top = top.Parent;
            if (top.DiskPath == null || !SamePath(top.DiskPath, gd) && !IsUnder(top.DiskPath, gd)) throw new GtaException("«" + n.Name + "» no viene de la carpeta del juego. Ábrela con Archivo → Abrir la carpeta del juego.");
            string inner = n.Path.Substring(top.Path.Length).TrimStart('/');
            string baseRel = SamePath(top.DiskPath, gd) ? "" : Path.GetRelativePath(gd, top.DiskPath);
            return Path.Combine(baseRel, inner.Replace('/', '\\'));
        }

        async void CopyToMods(bool victory)
        {
            var sel = Selected().ToList(); if (sel.Count == 0) return;
            string dest = victory ? VictoryModsDir : ModsDir ?? throw new GtaException("Elige primero la carpeta del juego.");
            var jobs = new List<(VNode node, string path)>(); var copies = new List<(string src, string dst)>();
            foreach (var n in sel)
            {
                string rel = GameRelative(n);
                if (rel.StartsWith("mods\\", StringComparison.OrdinalIgnoreCase) || rel.Equals("mods", StringComparison.OrdinalIgnoreCase)) throw new GtaException("«" + n.Name + "» ya está en la carpeta «mods».");
                if (victory && !(n.IsArchive && n.Ext == "rpf")) throw new GtaException("A los mods de VIctory solo se copian archivos .rpf completos.");
                string target = Path.Combine(dest, rel);
                if (n.DiskPath != null && !n.IsDir) copies.Add((n.DiskPath, target));
                else if (n.DiskPath != null && n.IsDir) foreach (var f in Directory.EnumerateFiles(n.DiskPath, "*", System.IO.SearchOption.AllDirectories)) copies.Add((f, Path.Combine(target, Path.GetRelativePath(n.DiskPath, f))));
                else if (n.IsDir) { if (!await EnsureLoaded(n)) return; foreach (var f in n.AllFiles()) jobs.Add((f, Path.Combine(dest, GameRelative(f)))); }
                else jobs.Add((n, target));
            }
            var exist = copies.Select(c => c.dst).Concat(jobs.Select(j => j.path)).Where(File.Exists).ToList();
            if (exist.Count > 0 && MessageBox.Show(this, exist.Count + " archivos ya existen en la carpeta de destino y se reemplazarán. ¿Seguir?", "OpenVI", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            Cursor = Cursors.WaitCursor; sProg.Visible = true; sProg.Maximum = Math.Max(1, copies.Count + jobs.Count); sProg.Value = 0;
            var fails = new List<string>(); int ok = 0;
            foreach (var (s, d) in copies)
            {
                sSel.Text = "Copiando " + Path.GetFileName(s) + "…";
                try { await Task.Run(() => { Directory.CreateDirectory(Path.GetDirectoryName(d)); File.Copy(s, d, true); }); ok++; } catch (Exception ex) { fails.Add(Path.GetFileName(s) + ": " + ex.Message); }
                sProg.Value++;
            }
            foreach (var (n, p) in jobs)
            {
                sSel.Text = "Extrayendo " + n.Name + "…";
                try { await Task.Run(() => { Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllBytes(p, n.GetBytes()); }); ok++; } catch (Exception ex) { fails.Add(n.Name + ": " + ex.Message); }
                sProg.Value++;
            }
            Idle();
            sSel.Text = ok + " archivos copiados a " + dest;
            if (fails.Count > 0) Error("No se pudieron copiar " + fails.Count + " archivos:\n\n" + string.Join("\n", fails.Take(15)));
            else
            {
                string extra = victory ? "\n\nEl modloader de VIctory (vicerpf_mods.dll) carga esos .rpf en lugar de los originales."
                    : jobs.Count > 0 ? "\n\nLos archivos de dentro de un .rpf se guardan como carpetas con la misma ruta (por ejemplo «mods\\textures.rpf\\…»)." : "";
                if (MessageBox.Show(this, ok + " archivos copiados a:\n" + dest + extra + "\n\n¿Abrir la carpeta?", "Copiar a mods", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                { Directory.CreateDirectory(dest); System.Diagnostics.Process.Start("explorer.exe", "\"" + dest + "\""); }
            }
            var gdTop = root.Children.FirstOrDefault(c => c.DiskPath != null && GameDir != null && SamePath(c.DiskPath, GameDir));
            if (!victory && gdTop != null && current != null) { var top = current; while (top.Parent != null && top.Parent != root) top = top.Parent; if (top == gdTop && current.DiskPath != null) ReloadDisk(null); }
        }

        string Prompt(string title, string label, string value)
        {
            using var f = new Form { Text = title, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, ClientSize = new Size(420, 110), Font = Font, ShowInTaskbar = false };
            var l = new Label { Text = label, Left = 12, Top = 12, AutoSize = true };
            var t = new TextBox { Left = 12, Top = 34, Width = 396, Text = value };
            var ok = new Button { Text = "Aceptar", DialogResult = DialogResult.OK, Left = 238, Top = 72, Width = 80 };
            var cancel = new Button { Text = "Cancelar", DialogResult = DialogResult.Cancel, Left = 328, Top = 72, Width = 80 };
            f.Controls.AddRange(new Control[] { l, t, ok, cancel }); f.AcceptButton = ok; f.CancelButton = cancel;
            f.Shown += (s, e) => { t.Focus(); int dot = t.Text.LastIndexOf('.'); t.Select(0, dot > 0 ? dot : t.Text.Length); };
            return f.ShowDialog(this) == DialogResult.OK ? t.Text : null;
        }
    }
}
