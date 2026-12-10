using System.Drawing;
using System.Windows.Forms;
using Microsoft.VisualBasic.FileIO;
using OpenVI.Core;

namespace OpenVI
{
    // Gestor de plugins .asi / .dll (como el «ASI Manager» de OpenIV), para Larp (ViceHook / ViceLoader)
    public class AsiManager : Form
    {
        readonly ListView list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false };
        readonly Label info = new Label { Dock = DockStyle.Bottom, Height = 46, Padding = new Padding(8, 4, 8, 4) };
        readonly List<(string name, string dir)> folders;
        static readonly string[] Core = { "vicehook.dll", "viceloader.dll" };

        public AsiManager(string gameDir)
        {
            Text = "Gestor de plugins ASI — OpenVI"; Size = new Size(860, 520); StartPosition = FormStartPosition.CenterParent; Font = new Font("Segoe UI", 9f); Icon = MainForm.AppIco;
            var larp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Larp");
            folders = new List<(string, string)> { ("Larp\\vicehook (ViceHook)", Path.Combine(larp, "vicehook")), ("Larp\\mods (ViceLoader)", Path.Combine(larp, "mods")) };
            if (gameDir != null) folders.Add(("Juego\\mods", Path.Combine(gameDir, "mods")));
            list.Columns.Add("Plugin", 260); list.Columns.Add("Carpeta", 190); list.Columns.Add("Estado", 90); list.Columns.Add("Tamaño", 80, HorizontalAlignment.Right); list.Columns.Add("Fecha", 130);
            list.DoubleClick += (s, e) => { if (list.SelectedItems.Count > 0) try { Toggle(list.SelectedItems[0]); } catch (Exception ex) { MessageBox.Show(this, ex.Message, "OpenVI"); } };
            var bar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden };
            void B(string t, Action a) { var b = new ToolStripButton(t); b.Click += (s, e) => { try { a(); } catch (Exception ex) { MessageBox.Show(this, ex.Message, "OpenVI", MessageBoxButtons.OK, MessageBoxIcon.Warning); } }; bar.Items.Add(b); }
            B("Instalar plugin…", Install); B("Activar / desactivar", () => { foreach (var it in list.SelectedItems.Cast<ListViewItem>().ToList()) Toggle(it); }); B("Eliminar", Remove); B("Abrir carpeta", OpenFolder); bar.Items.Add(new ToolStripSeparator()); B("Actualizar", Fill);
            Controls.Add(list); Controls.Add(info); Controls.Add(bar);
            info.Text = "Doble clic (o «Activar / desactivar») para activar o desactivar un plugin (se renombra a «.disabled», como hace OpenIV). Los cambios se aplican al reiniciar el juego.\nViceHook carga los .asi de Larp\\vicehook.";
            Fill();
        }

        void Fill()
        {
            list.Items.Clear();
            foreach (var (label, dir) in folders)
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var f in Directory.EnumerateFiles(dir).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                {
                    var n = Path.GetFileName(f).ToLowerInvariant();
                    bool disabled = n.EndsWith(".asi.disabled") || n.EndsWith(".dll.disabled");
                    if (!(n.EndsWith(".asi") || n.EndsWith(".dll") || disabled)) continue;
                    bool core = Core.Contains(n);
                    var fi = new FileInfo(f);
                    var it = new ListViewItem(new[] { disabled ? Path.GetFileName(f)[..^".disabled".Length] : Path.GetFileName(f), label, core ? "núcleo" : disabled ? "desactivado" : "activado", Bin.FmtSize(fi.Length), fi.LastWriteTime.ToString("dd/MM/yyyy HH:mm") })
                    { Tag = f, ForeColor = core ? Color.DimGray : disabled ? Color.Gray : list.ForeColor };
                    list.Items.Add(it);
                }
            }
        }

        void Toggle(ListViewItem it)
        {
            var f = (string)it.Tag; var n = Path.GetFileName(f).ToLowerInvariant();
            if (Core.Contains(n)) { MessageBox.Show(this, "Es el cargador de plugins de Larp: si se desactiva, no se carga ningún plugin.", "OpenVI"); return; }
            bool disabled = f.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);
            string target = disabled ? f[..^".disabled".Length] : f + ".disabled";
            if (File.Exists(target)) throw new GtaException("Ya existe " + Path.GetFileName(target) + ".");
            File.Move(f, target); Fill();
        }

        void Install()
        {
            using var d = new OpenFileDialog { Title = "Instalar plugin", Filter = "Plugins|*.asi;*.dll|Todos los archivos|*.*", Multiselect = true };
            if (d.ShowDialog(this) != DialogResult.OK) return;
            var dir = folders[0].dir; Directory.CreateDirectory(dir);
            foreach (var f in d.FileNames)
            {
                var t = Path.Combine(dir, Path.GetFileName(f));
                if (File.Exists(t) && MessageBox.Show(this, Path.GetFileName(f) + " ya está instalado. ¿Reemplazarlo?", "OpenVI", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) continue;
                File.Copy(f, t, true);
                // los archivos de configuración que lo acompañan (.ini con el mismo nombre)
                var ini = Path.ChangeExtension(f, ".ini"); if (File.Exists(ini) && !File.Exists(Path.Combine(dir, Path.GetFileName(ini)))) File.Copy(ini, Path.Combine(dir, Path.GetFileName(ini)));
            }
            Fill();
        }

        void Remove()
        {
            var sel = list.SelectedItems.Cast<ListViewItem>().Select(i => (string)i.Tag).ToList(); if (sel.Count == 0) return;
            if (sel.Any(f => Core.Contains(Path.GetFileName(f).ToLowerInvariant()))) throw new GtaException("El cargador de plugins de Larp no se elimina desde aquí.");
            if (MessageBox.Show(this, "¿Enviar a la papelera " + string.Join(", ", sel.Select(Path.GetFileName)) + "?", "Eliminar", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            foreach (var f in sel) FileSystem.DeleteFile(f, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
            Fill();
        }

        void OpenFolder()
        {
            var f = list.SelectedItems.Count > 0 ? Path.GetDirectoryName((string)list.SelectedItems[0].Tag) : folders[0].dir;
            Directory.CreateDirectory(f); System.Diagnostics.Process.Start("explorer.exe", "\"" + f + "\"");
        }
    }
}
