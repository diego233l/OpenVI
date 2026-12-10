using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenVI.Core;

namespace OpenVI
{
    public partial class MainForm : Form
    {
        public static Icon AppIco;
        public static readonly string DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OpenVI");
        static readonly string KeysPath = Path.Combine(DataDir, "rpf9_claves.bin"), NamesPath = Path.Combine(DataDir, "nombres.txt"), GamePath = Path.Combine(DataDir, "juego.txt"), VvNamesPath = Path.Combine(DataDir, "nombres_viceviewervi.txt.gz");
        Task namesTask = Task.CompletedTask;
        static readonly HashSet<string> GtaExt = new HashSet<string>("rpf ytd ydr ydd yft ymap ytyp ymt ybn ycd ynv ypt ysc yvr ywr yld yed awc gxt2 meta xml dat dds png jpg txt ini cfg lua oiv rel nametable psin ttpf".Split(' '));

        readonly VNode root = new VNode { IsDir = true, Name = "Archivos abiertos", Path = "Archivos abiertos", Children = new List<VNode>(), Loaded = true };
        VNode current;
        readonly List<VNode> back = new List<VNode>(), fwd = new List<VNode>();
        string game = "GTA VI";

        readonly MenuStrip menu = new MenuStrip();
        readonly ToolStrip nav = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(6, 3, 6, 3), Stretch = true };
        readonly ToolStrip tools = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(6, 2, 6, 2) };
        readonly ToolStripButton bBack = new ToolStripButton("◀") { ToolTipText = "Atrás (Alt+Izquierda)" }, bFwd = new ToolStripButton("▶") { ToolTipText = "Adelante (Alt+Derecha)" }, bUp = new ToolStripButton("▲") { ToolTipText = "Subir (Retroceso)" };
        readonly ToolStripTextBox address = new ToolStripTextBox { AutoSize = false, Width = 600, ReadOnly = true };
        readonly ToolStripTextBox search = new ToolStripTextBox { AutoSize = false, Width = 220, ToolTipText = "Buscar en la carpeta actual y sus subcarpetas (Intro)" };
        readonly TreeView tree = new TreeView { Dock = DockStyle.Fill, HideSelection = false, BorderStyle = BorderStyle.None, ShowLines = false, ItemHeight = 22, FullRowSelect = true };
        readonly ListView list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, BorderStyle = BorderStyle.None, AllowDrop = true };
        readonly Panel preview = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(10) };
        readonly SplitContainer split = new SplitContainer { Dock = DockStyle.Fill, SplitterWidth = 5 };
        readonly SplitContainer split2 = new SplitContainer { Dock = DockStyle.Fill, SplitterWidth = 5, FixedPanel = FixedPanel.Panel2 };
        readonly StatusStrip status = new StatusStrip();
        readonly ToolStripStatusLabel sCount = new ToolStripStatusLabel(), sSel = new ToolStripStatusLabel { Spring = true, TextAlign = ContentAlignment.MiddleLeft },
            sKeys = new ToolStripStatusLabel { BorderSides = ToolStripStatusLabelBorderSides.Left }, sGame = new ToolStripStatusLabel { BorderSides = ToolStripStatusLabelBorderSides.Left };
        readonly ToolStripProgressBar sProg = new ToolStripProgressBar { Visible = false, Width = 160 };
        ToolStripMenuItem mPreview, mDetails, mIcons, mList;
        int sortCol = 0; bool sortAsc = true; int previewVersion;
        bool searching;

        public MainForm(string[] args)
        {
            AppIco = Icons.AppIcon(); Icons.Init();
            Icon = AppIco; Font = new Font("Segoe UI", 9f); Size = new Size(1280, 800); StartPosition = FormStartPosition.CenterScreen; AllowDrop = true;
            KeyPreview = true;
            LoadSettings();
            BuildMenu(); BuildBars(); BuildBody();
            status.Items.AddRange(new ToolStripItem[] { sCount, sSel, sProg, sEdit, sKeys, sGame });
            Controls.Add(split); Controls.Add(tools); Controls.Add(nav); Controls.Add(status); Controls.Add(menu); MainMenuStrip = menu;
            DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop) && !dragOut) e.Effect = DragDropEffects.Copy; };
            DragDrop += (s, e) => { if (!dragOut) DropFiles((string[])e.Data.GetData(DataFormats.FileDrop)); };
            list.DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop) && !dragOut) e.Effect = DragDropEffects.Copy; };
            list.DragDrop += (s, e) => { if (!dragOut) DropFiles((string[])e.Data.GetData(DataFormats.FileDrop)); };
            KeyDown += OnKey;
            Rpf9.KeysChanged += () => { try { Rpf9.Keys?.Save(KeysPath); } catch (Exception) { } };
            Shown += (s, e) =>
            {
                split.SplitterDistance = 300; split2.SplitterDistance = Math.Max(200, split2.Width - 340);
                if (!File.Exists(GamePath)) ChooseGame(true);
                Navigate(root, false); UpdateTitle();
                if (args.Length > 0) OpenPaths(args); else AutoOpenGame();
                HarvestFieldNames(false);
            };
        }

        // ---------- Ajustes ----------
        void LoadSettings()
        {
            try { if (File.Exists(GamePath)) game = File.ReadAllText(GamePath).Trim(); } catch (Exception) { }
            Rpf9.Keys = Rpf9Keys.Load(KeysPath);
            namesTask = Task.Run(() =>
            {
                try { if (File.Exists(VvNamesPath)) NameDb.LoadFile(VvNamesPath); } catch (Exception) { }
                try { if (File.Exists(NamesPath)) NameDb.LoadFile(NamesPath); } catch (Exception) { }
                LoadFieldFiles();
            });
        }
        void UpdateTitle()
        {
            Text = "OpenVI — " + (game == "GTA V" ? "Grand Theft Auto V" : "Grand Theft Auto VI") + (current != null && current != root ? " — " + current.Path : "");
            sGame.Text = game == "GTA V" ? "Grand Theft Auto V" : "Grand Theft Auto VI";
            sKeys.Text = Rpf9.Keys != null ? "Claves GTA VI: cargadas" : "Claves GTA VI: no cargadas";
            sKeys.ForeColor = Rpf9.Keys != null ? Color.FromArgb(20, 120, 60) : Color.FromArgb(170, 60, 40);
        }

        // ---------- Menús y barras ----------
        ToolStripMenuItem Item(string text, Action a, Keys keys = Keys.None)
        {
            var m = new ToolStripMenuItem(text) { ShortcutKeys = keys }; m.Click += (s, e) => Safe(a); return m;
        }
        void BuildMenu()
        {
            var file = new ToolStripMenuItem("&Archivo");
            file.DropDownItems.AddRange(new ToolStripItem[] {
                Item("Abrir archivos…", OpenFilesDialog, Keys.Control | Keys.O), Item("Abrir carpeta…", OpenFolderDialog, Keys.Control | Keys.Shift | Keys.O),
                new ToolStripSeparator(), Item("Abrir la carpeta del juego", OpenGameFolder, Keys.Control | Keys.G), Item("Elegir la carpeta del juego…", PickGameFolder),
                new ToolStripSeparator(), Item("Cambiar de juego…", () => ChooseGame(false)), Item("Cerrar todo", CloseAll),
                new ToolStripSeparator(), Item("Salir", Close, Keys.Alt | Keys.F4) });
            var edit = new ToolStripMenuItem("&Editar");
            edit.DropDownItems.AddRange(new ToolStripItem[] {
                Item("Seleccionar todo", () => { foreach (ListViewItem i in list.Items) i.Selected = true; }, Keys.Control | Keys.A),
                Item("Copiar nombre", () => CopyText(Selected().Select(n => n.Name))), Item("Copiar ruta", () => CopyText(Selected().Select(n => n.Path)), Keys.Control | Keys.Shift | Keys.C),
                Item("Copiar hash", () => CopyText(Selected().Where(n => n.Hash != "").Select(n => n.Hash))),
                new ToolStripSeparator(), Item("Buscar", () => search.Focus(), Keys.Control | Keys.F) });
            AddEditMenu(edit);
            var view = new ToolStripMenuItem("&Ver");
            mDetails = Item("Detalles", () => SetView(View.Details)); mIcons = Item("Iconos grandes", () => SetView(View.LargeIcon)); mList = Item("Lista", () => SetView(View.List));
            mPreview = Item("Panel de vista previa", () => { split2.Panel2Collapsed = !split2.Panel2Collapsed; mPreview.Checked = !split2.Panel2Collapsed; }, Keys.Alt | Keys.P);
            mPreview.Checked = true; mDetails.Checked = true;
            view.DropDownItems.AddRange(new ToolStripItem[] { mDetails, mIcons, mList, new ToolStripSeparator(), mPreview, Item("Actualizar", Refresh2, Keys.F5) });
            var toolsM = new ToolStripMenuItem("&Herramientas");
            toolsM.DropDownItems.AddRange(new ToolStripItem[] {
                Item("Cargar claves de GTA VI desde el ejecutable…", LoadKeysDialog), Item("Olvidar claves de GTA VI", ForgetKeys),
                new ToolStripSeparator(), Item("Descargar lista de nombres de GTA VI (ViceViewerVI)…", DownloadNames), Item("Cargar lista de nombres…", LoadNamesDialog),
                Item("Cargar lista de nombres de campos (datos PSO)…", LoadFieldNamesDialog), Item("Volver a sacar nombres de campos del juego", () => HarvestFieldNames(true)),
                new ToolStripSeparator(), Item("Gestor de plugins ASI…", () => new AsiManager(GameDir).ShowDialog(this)), Item("Instalar paquete .oiv…", InstallOiv), Item("Generador de hashes…", () => new HashTool().Show(this)),
                new ToolStripSeparator(), Item("Extraer todo lo de la carpeta actual…", () => ExtractAll(current)),
                Item("Abrir carpeta de datos de OpenVI", () => { Directory.CreateDirectory(DataDir); System.Diagnostics.Process.Start("explorer.exe", DataDir); }) });
            var help = new ToolStripMenuItem("A&yuda");
            help.DropDownItems.Add(Item("Acerca de OpenVI", About));
            menu.Items.AddRange(new ToolStripItem[] { file, edit, view, toolsM, help });
        }

        void BuildBars()
        {
            bBack.Click += (s, e) => GoBack(); bFwd.Click += (s, e) => GoForward(); bUp.Click += (s, e) => GoUp();
            foreach (var b in new[] { bBack, bFwd, bUp }) b.Font = new Font("Segoe UI Symbol", 10f);
            nav.Items.AddRange(new ToolStripItem[] { bBack, bFwd, bUp, new ToolStripSeparator(), address, new ToolStripSeparator(), new ToolStripLabel("Buscar:"), search });
            nav.Resize += (s, e) =>
            {
                int fixedW = bBack.Width + bFwd.Width + bUp.Width + search.Width + 130;
                int w = Math.Max(200, nav.ClientSize.Width - fixedW);
                if (address.Width != w) address.Width = w;
            };
            search.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; DoSearch(search.Text.Trim()); }
                if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; search.Text = ""; if (searching) Navigate(current, false); }
            };
            ToolStripButton T(string t, string tip, Action a) { var b = new ToolStripButton(t) { ToolTipText = tip }; b.Click += (s, e) => Safe(a); tools.Items.Add(b); return b; }
            T("Abrir archivos", "Abrir archivos sueltos (.rpf, .ytd, .meta…)", OpenFilesDialog);
            T("Abrir carpeta", "Abrir una carpeta con archivos del juego", OpenFolderDialog);
            tools.Items.Add(new ToolStripSeparator());
            T("Abrir", "Abrir el elemento seleccionado (Intro)", OpenSelected);
            T("Exportar…", "Exportar lo seleccionado a una carpeta de Windows", ExportSelected);
            T("Exportar texturas PNG…", "Convertir las texturas seleccionadas a PNG", ExportTexturesSelected);
            T("Extraer todo…", "Extraer todo el contenido de la carpeta o RPF actual", () => ExtractAll(current));
            tools.Items.Add(new ToolStripSeparator());
            T("Claves GTA VI…", "Cargar las claves de RPF9 desde tu ejecutable de GTA VI", LoadKeysDialog);
        }

        void BuildBody()
        {
            tree.ImageList = Icons.Small; list.SmallImageList = Icons.Small; list.LargeImageList = Icons.Large;
            list.Columns.Add("Nombre", 320); list.Columns.Add("Tipo", 190); list.Columns.Add("Tamaño", 90, HorizontalAlignment.Right);
            list.Columns.Add("Guardado", 90, HorizontalAlignment.Right); list.Columns.Add("Atributos", 140); list.Columns.Add("Hash", 120);
            list.ColumnClick += (s, e) => { if (sortCol == e.Column) sortAsc = !sortAsc; else { sortCol = e.Column; sortAsc = true; } SortList(); };
            list.DoubleClick += (s, e) => OpenSelected();
            list.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; OpenSelected(); }
                if (e.KeyCode == Keys.Back) { e.SuppressKeyPress = true; GoUp(); }
                if (e.KeyCode == Keys.Delete && editMode) { e.SuppressKeyPress = true; Safe(DeleteSelected); }
            };
            list.SelectedIndexChanged += (s, e) => OnSelection();
            list.ItemDrag += OnItemDrag;
            list.ContextMenuStrip = BuildContext();

            tree.BeforeExpand += (s, e) =>
            {
                var n = (VNode)e.Node.Tag;
                if (e.Node.Nodes.Count == 1 && e.Node.Nodes[0].Tag == null)
                {
                    if (n.Children != null) FillTreeChildren(e.Node, n);
                    else { e.Cancel = true; _ = LoadAndExpand(e.Node, n); }
                }
            };
            tree.NodeMouseClick += (s, e) => { if (e.Button == MouseButtons.Left && e.Node.Tag is VNode n && n != current && !syncingTree) Navigate(n); };
            tree.AfterSelect += (s, e) => { if (e.Action == TreeViewAction.ByKeyboard && e.Node.Tag is VNode n) Navigate(n); };

            split2.Panel1.Controls.Add(list); split2.Panel2.Controls.Add(preview);
            split.Panel1.Controls.Add(tree); split.Panel2.Controls.Add(split2);
            var rootNode = new TreeNode(root.Name) { Tag = root, ImageKey = "root", SelectedImageKey = "root" };
            tree.Nodes.Add(rootNode);
        }

        ContextMenuStrip BuildContext()
        {
            var c = new ContextMenuStrip();
            var open = Item("Abrir", OpenSelected); open.Font = new Font(open.Font, FontStyle.Bold);
            var exp = Item("Exportar…", ExportSelected);
            var png = Item("Exportar texturas como PNG…", ExportTexturesSelected);
            var all = Item("Extraer todo el contenido…", () => { var s = Selected().FirstOrDefault(); if (s != null) ExtractAll(s); });
            var hex = Item("Ver en hexadecimal", () => { var s = Selected().FirstOrDefault(n => !n.IsDir); if (s != null) OpenHex(s); });
            var close = Item("Cerrar", () => { foreach (var n in Selected().Where(x => x.Parent == root).ToList()) root.Children.Remove(n); Navigate(root, false); RebuildTree(); });
            c.Items.AddRange(new ToolStripItem[] { open, new ToolStripSeparator(), exp, png, all, hex, new ToolStripSeparator(),
                Item("Copiar nombre", () => CopyText(Selected().Select(n => n.Name))), Item("Copiar ruta", () => CopyText(Selected().Select(n => n.Path))),
                Item("Copiar hash", () => CopyText(Selected().Where(n => n.Hash != "").Select(n => n.Hash))), new ToolStripSeparator(), close, Item("Propiedades", Properties) });
            AddEditContext(c);
            c.Opening += (s, e) =>
            {
                var sel = Selected().ToList();
                if (sel.Count == 0) { e.Cancel = true; return; }
                png.Visible = sel.Any(n => IsTextureFile(n)); all.Visible = sel.Count == 1 && sel[0].IsContainer;
                hex.Visible = sel.Count == 1 && !sel[0].IsDir; close.Visible = sel.All(n => n.Parent == root);
            };
            return c;
        }

        // ---------- Utilidades ----------
        void Safe(Action a) { try { a(); } catch (Exception ex) { if (!(ex is GtaException)) Program.Log(ex); Error(ex.Message); } }
        void Error(string msg) => MessageBox.Show(this, msg, "OpenVI", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        void CopyText(IEnumerable<string> lines) { var t = string.Join(Environment.NewLine, lines); if (t.Length > 0) Clipboard.SetText(t); }
        IEnumerable<VNode> Selected() => list.SelectedItems.Cast<ListViewItem>().Select(i => (VNode)i.Tag);
        static bool IsTextureFile(VNode n) => Analyze.IsTextureFile(n);
        void Busy(string text) { Cursor = Cursors.WaitCursor; sSel.Text = text; }
        void Idle() { Cursor = Cursors.Default; sProg.Visible = false; }

        static string TypeName(VNode n)
        {
            if (n.IsDir) return "Carpeta";
            switch (n.Ext)
            {
                case "rpf": return "Archivo RPF";
                case "ytd": case "ztd": return "Diccionario de texturas";
                case "ydr": case "zdr": return "Modelo (drawable)";
                case "ydd": case "zdd": return "Diccionario de modelos";
                case "yft": case "zft": return "Fragmento / vehículo";
                case "ymap": case "zmf": return "Mapa";
                case "ytyp": return "Arquetipos";
                case "ybn": case "zbn": return "Colisiones";
                case "ycd": return "Animaciones";
                case "ysc": case "zsc": return "Script";
                case "awc": return "Audio";
                case "gxt2": return "Textos del juego";
                case "meta": return "Archivo meta (XML)";
                case "xml": return "Documento XML";
                case "dat": return "Datos";
                case "dds": return "Textura DDS";
                case "ttpf": return "Textura de GTA VI (TTPF)";
                case "psin": return "Script de GTA VI (PSIN)";
                case "": return "Archivo";
            }
            return "Archivo " + n.Ext.ToUpperInvariant();
        }

        // ---------- Navegación ----------
        async Task<bool> EnsureLoaded(VNode n)
        {
            if (!n.IsContainer || n.Children != null) return n.Error == null || n.Children != null;
            try
            {
                if (!namesTask.IsCompleted) { Busy("Cargando la lista de nombres…"); await namesTask; }
                Busy("Abriendo " + n.Name + "…");
                var kids = await Task.Run(() => Archives.Open(n));
                n.Children = kids; foreach (var k in kids) k.Parent = n; n.Error = null; n.Loaded = true;
                return true;
            }
            catch (Exception ex)
            {
                n.Error = ex.Message; n.NeedKeys = ex is GtaException g && g.NeedKeys;
                ShowError(n);
                return false;
            }
            finally { Idle(); }
        }

        void ShowError(VNode n)
        {
            if (n.NeedKeys)
            {
                if (MessageBox.Show(this, n.Error + "\n\n¿Quieres cargar ahora las claves desde tu ejecutable de GTA VI?", "OpenVI", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                    LoadKeysDialog();
            }
            else Error(n.Name + "\n\n" + n.Error);
        }

        async void Navigate(VNode n, bool record = true)
        {
            if (n == null) return;
            if (!n.IsContainer) { await OpenFile(n); return; }
            if (!await EnsureLoaded(n)) return;
            if (record && current != null && current != n) { back.Add(current); fwd.Clear(); }
            current = n; searching = false; searchCts?.Cancel();
            FillList(n.Children);
            address.Text = n == root ? "Archivos abiertos" : n.Path.Replace('/', '\\');
            UpdateNavButtons(); UpdateTitle(); SyncTree(n);
        }

        void UpdateNavButtons() { bBack.Enabled = back.Count > 0; bFwd.Enabled = fwd.Count > 0; bUp.Enabled = current != null && current != root; }
        void GoBack() { if (back.Count == 0) return; var n = back[^1]; back.RemoveAt(back.Count - 1); fwd.Add(current); Navigate(n, false); }
        void GoForward() { if (fwd.Count == 0) return; var n = fwd[^1]; fwd.RemoveAt(fwd.Count - 1); back.Add(current); Navigate(n, false); }
        void GoUp() { if (current == null || current == root) return; Navigate(current.Parent ?? root); }

        void Refresh2()
        {
            if (current == null) return;
            if (current.IsArchive) { current.Children = null; current.Error = null; }
            RebuildTree(); Navigate(current, false);
        }

        void OnKey(object s, KeyEventArgs e)
        {
            if (e.Alt && e.KeyCode == Keys.Left) { GoBack(); e.Handled = true; }
            else if (e.Alt && e.KeyCode == Keys.Right) { GoForward(); e.Handled = true; }
            else if (e.Alt && e.KeyCode == Keys.Up) { GoUp(); e.Handled = true; }
        }

        // ---------- Árbol ----------
        bool syncingTree;
        void FillTreeChildren(TreeNode tn, VNode n)
        {
            tree.BeginUpdate(); tn.Nodes.Clear();
            foreach (var c in (n.Children ?? new List<VNode>()).Where(c => c.IsContainer))
            {
                string key = Icons.KindOf(c.Ext, c.IsDir);
                var t = new TreeNode(c.Name) { Tag = c, ImageKey = key, SelectedImageKey = key };
                if (c.Children == null || c.Children.Any(x => x.IsContainer)) t.Nodes.Add(new TreeNode("…"));
                tn.Nodes.Add(t);
            }
            tree.EndUpdate();
        }
        async Task LoadAndExpand(TreeNode tn, VNode n) { if (await EnsureLoaded(n)) { FillTreeChildren(tn, n); tn.Expand(); } }
        void RebuildTree() { var r = tree.Nodes[0]; FillTreeChildren(r, root); r.Expand(); }

        TreeNode FindTreeNode(VNode n)
        {
            var chain = new List<VNode>(); for (var x = n; x != null && x != root; x = x.Parent) chain.Insert(0, x);
            var tn = tree.Nodes[0];
            foreach (var x in chain)
            {
                if (tn.Nodes.Count == 1 && tn.Nodes[0].Tag == null) FillTreeChildren(tn, (VNode)tn.Tag);
                var next = tn.Nodes.Cast<TreeNode>().FirstOrDefault(t => t.Tag == x);
                if (next == null) return tn;
                tn = next;
            }
            return tn;
        }
        void SyncTree(VNode n)
        {
            syncingTree = true;
            try { var tn = FindTreeNode(n); tn.Parent?.Expand(); tree.SelectedNode = tn; tn.EnsureVisible(); }
            finally { syncingTree = false; }
        }

        // ---------- Lista ----------
        ListViewItem MakeItem(VNode c, bool withPath)
        {
            var it = new ListViewItem(withPath ? c.Path : c.Name) { Tag = c, ImageKey = Icons.KindOf(c.Ext, c.IsDir) };
            it.SubItems.Add(TypeName(c));
            it.SubItems.Add(c.IsDir ? "" : Bin.FmtSize(c.Size));
            it.SubItems.Add(c.IsDir || c.Stored == 0 ? "" : Bin.FmtSize(c.Stored));
            it.SubItems.Add(c.Error != null ? "Error" : c.Attrs);
            it.SubItems.Add(c.Hash);
            if (c.Error != null) it.ForeColor = Color.FromArgb(190, 50, 30);
            return it;
        }
        void FillList(IEnumerable<VNode> items, bool withPath = false)
        {
            list.BeginUpdate(); list.Items.Clear();
            list.Items.AddRange(items.Select(c => MakeItem(c, withPath)).ToArray());
            SortList(); list.EndUpdate();
            int files = list.Items.Cast<ListViewItem>().Count(i => !((VNode)i.Tag).IsDir);
            sCount.Text = list.Items.Count + " elementos";
            sSel.Text = current == root && list.Items.Count == 0 ? "Arrastra aquí archivos o carpetas, o usa Archivo › Abrir" : "";
            ShowPreview(null);
        }
        void SortList()
        {
            list.ListViewItemSorter = Comparer<ListViewItem>.Create((a, b) =>
            {
                var x = (VNode)a.Tag; var y = (VNode)b.Tag;
                if (x.IsDir != y.IsDir) return x.IsDir ? -1 : 1;
                int r = sortCol switch
                {
                    2 => x.Size.CompareTo(y.Size), 3 => x.Stored.CompareTo(y.Stored),
                    _ => string.Compare(a.SubItems[sortCol].Text, b.SubItems[sortCol].Text, StringComparison.OrdinalIgnoreCase)
                };
                if (r == 0) r = string.Compare(x.Name, y.Name, StringComparison.OrdinalIgnoreCase);
                return sortAsc ? r : -r;
            });
        }
        void SetView(View v) { list.View = v; mDetails.Checked = v == View.Details; mIcons.Checked = v == View.LargeIcon; mList.Checked = v == View.List; }

        System.Threading.CancellationTokenSource searchCts;
        async void DoSearch(string q)
        {
            searchCts?.Cancel();
            if (q.Length == 0) { Navigate(current, false); return; }
            var cts = searchCts = new System.Threading.CancellationTokenSource(); var tok = cts.Token;
            var rx = new System.Text.RegularExpressions.Regex(q.Contains('*') || q.Contains('?') ? "^" + System.Text.RegularExpressions.Regex.Escape(q).Replace("\\*", ".*").Replace("\\?", ".") + "$" : System.Text.RegularExpressions.Regex.Escape(q), System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            bool Match(VNode c) => rx.IsMatch(c.Name) || c.Hash.Equals(q, StringComparison.OrdinalIgnoreCase);
            var hits = new List<VNode>(); var start = current; int opened = 0, failed = 0;
            searching = true; FillList(hits, true);
            void Show(bool done) { if (tok.IsCancellationRequested) return; List<VNode> snap; lock (hits) snap = hits.ToList(); FillList(snap, true); sSel.Text = hits.Count + " resultados para «" + q + "»" + (done ? "" : " · buscando dentro de los .rpf (" + opened + " abiertos)…") + (failed > 0 ? " · " + failed + " sin abrir" : "") + " · Esc para volver"; }
            var last = DateTime.Now;
            await Task.Run(() =>
            {
                var st = new Stack<VNode>(); st.Push(start);
                while (st.Count > 0 && !tok.IsCancellationRequested)
                {
                    var n = st.Pop();
                    if (n.IsArchive && n.Children == null && n != root)
                    {
                        try { var kids = Archives.Open(n); foreach (var k in kids) k.Parent = n; n.Children = kids; n.Loaded = true; opened++; }
                        catch (Exception) { failed++; continue; }
                    }
                    if (n.Children == null) continue;
                    foreach (var c in n.Children)
                    {
                        if (Match(c)) lock (hits) hits.Add(c);
                        if (c.IsDir || c.IsArchive) st.Push(c);
                    }
                    if ((DateTime.Now - last).TotalSeconds > 1) { last = DateTime.Now; try { BeginInvoke((Action)(() => Show(false))); } catch (Exception) { } }
                }
            });
            if (!tok.IsCancellationRequested && searching) { Show(true); RebuildTreeKeep(); }
        }

        void RebuildTreeKeep() { try { SyncTree(current); } catch (Exception) { } }

        // ---------- Vista previa ----------
        void OnSelection()
        {
            var sel = Selected().ToList();
            long total = sel.Where(n => !n.IsDir).Sum(n => n.Size);
            sSel.Text = sel.Count == 0 ? "" : sel.Count == 1 ? sel[0].Path : sel.Count + " seleccionados · " + Bin.FmtSize(total);
            ShowPreview(sel.Count == 1 ? sel[0] : null);
        }

        async void ShowPreview(VNode n)
        {
            int ver = ++previewVersion;
            preview.Controls.Clear();
            if (n == null || split2.Panel2Collapsed) return;
            var info = new Label { Dock = DockStyle.Top, AutoSize = false, Height = 112, Font = new Font("Segoe UI", 9f) };
            var title = new Label { Dock = DockStyle.Top, AutoSize = false, Height = 30, Font = new Font("Segoe UI Semibold", 12f), Text = n.Name, AutoEllipsis = true };
            var sb = new StringBuilder();
            sb.AppendLine(TypeName(n));
            if (!n.IsDir) sb.AppendLine("Tamaño: " + Bin.FmtSize(n.Size) + (n.Stored > 0 && n.Stored != n.Size ? "  (guardado " + Bin.FmtSize(n.Stored) + ")" : ""));
            if (n.Attrs != "") sb.AppendLine("Atributos: " + n.Attrs);
            if (n.Hash != "") sb.AppendLine("Hash: " + n.Hash);
            if (n.IsContainer && n.Children != null) sb.AppendLine(n.Children.Count + " elementos");
            if (n.Error != null) sb.AppendLine("Error: " + n.Error);
            info.Text = sb.ToString();
            preview.Controls.Add(info); preview.Controls.Add(title);
            if (n.IsContainer || (n.Size > (64 << 20) && n.Ext != "ttpf")) return;
            try
            {
                var (bmp, text) = await Task.Run(() => QuickPreview(n));
                if (ver != previewVersion) { bmp?.Dispose(); return; }
                if (bmp != null)
                {
                    var c = new Canvas { Dock = DockStyle.Fill }; preview.Controls.Add(c); c.BringToFront(); c.Image = bmp;
                }
                else if (text != null)
                {
                    var t = new TextBox { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Font = new Font("Consolas", 8.5f), Text = text, BackColor = Color.White };
                    preview.Controls.Add(t); t.BringToFront();
                }
            }
            catch (Exception ex) { if (ver == previewVersion) info.Text += "\n" + ex.Message; }
        }

        static (Bitmap, string) QuickPreview(VNode n)
        {
            var o = Analyze.Open(n, true);
            switch (o.Kind)
            {
                case "textures":
                    foreach (var t in o.Textures.Take(8))
                    {
                        try { int lv = 0; while (lv < t.Levels - 1 && Math.Max(t.W >> lv, t.H >> lv) > 512) lv++; if (Math.Max(t.W >> lv, t.H >> lv) > 4096) continue; var (px, w, h) = t.Decode(lv); return (Img.FromRgba(px, w, h), null); }
                        catch (Exception) { }
                    }
                    return (null, o.Textures.Count + " texturas. Doble clic para abrir el visor.");
                case "image": return (o.Image, null);
                case "text": { var t = o.Text.Length > 16384 ? o.Text.Substring(0, 16384) + "\n…" : o.Text; return (null, t.Replace("\r\n", "\n").Replace("\n", "\r\n")); }
                case "table": return (null, string.Join("\r\n", o.Rows.Take(300).Select(r => r.Hash + "  " + r.Text)));
                case "model": return (null, "Modelo 3D: " + o.Model.Drawables.Count + " piezas, " + o.Model.Vertices.ToString("N0") + " vértices, " + o.Model.Triangles.ToString("N0") + " triángulos.\r\n\r\nDoble clic para abrir el visor 3D (y exportar a OBJ).");
                case "audio": return (null, "Audio AWC: " + o.Audio.Count + " pistas Opus, " + TimeSpan.FromSeconds(o.Audio.Sum(a => a.Seconds)).ToString(@"m\:ss") + " en total.\r\n\r\n" + string.Join("\r\n", o.Audio.Take(200).Select(a => a.Name + "  " + TimeSpan.FromSeconds(a.Seconds).ToString(@"m\:ss\.f") + (a.Channels == 2 ? "  estéreo" : "  mono"))) + "\r\n\r\nDoble clic para escuchar.");
                default: return (null, (o.Note != "" ? o.Note + "\r\n\r\n" : "") + TextForm.Hex(o.Bytes, 1024));
            }
        }

        // ---------- Abrir archivos ----------
        void OpenSelected()
        {
            var sel = Selected().ToList(); if (sel.Count == 0) return;
            if (sel[0].IsContainer) { Navigate(sel[0]); return; }
            foreach (var n in sel.Take(8)) _ = OpenFile(n);
        }

        async Task OpenFile(VNode n)
        {
            Opened o;
            try { Busy("Abriendo " + n.Name + "…"); o = await Task.Run(() => Analyze.Open(n)); }
            catch (Exception ex) { Idle(); n.Error = ex.Message; n.NeedKeys = ex is GtaException g && g.NeedKeys; ShowError(n); return; }
            Idle(); sSel.Text = "";
            try
            {
                switch (o.Kind)
                {
                    case "textures":
                        if (o.Textures.Count == 0) { Error(n.Name + "\n\nNo contiene texturas legibles."); return; }
                        new TextureForm(n, o.Textures, o.Title) { Saver = n.Tag is Rpf9EntryRef ? TextSaver(n) : null, StoreSaver = n.DiskPath != null ? StoreSaver(n) : null }.Show(this); break;
                    case "text": new TextForm(n, o.Text, o.Title, o.Title == "Editor de texto" ? TextSaver(n) : o.Psin ? PsinSaver(n, o.Bytes, o.Virt) : null).Show(this); break;
                    case "table": { var tf = new TableForm(n, o.Rows, o.Title) { Saver = o.Bytes != null ? TextSaver(n) : null, Original = o.Bytes }; if (o.Gxt2) tf.Applier = (d, e) => Core.Gxt2.Apply(d, e); tf.Show(this); break; }
                    case "image": new ImageForm(n, o.Image).Show(this); break;
                    case "audio": new AudioForm(n.Name, o.Audio) { Saver = TextSaver(n), Original = o.Bytes }.Show(this); break;
                    case "model": new ModelForm(n.Name, o.Model, GameDir) { Saver = TextSaver(n), Original = o.Bytes, Virt = n.Virt }.Show(this); break;
                    default: new TextForm(n, (o.Note != "" ? o.Note + "\r\n\r\n" : "") + TextForm.Hex(o.Bytes, 256 << 10), o.Title).Show(this); break;
                }
            }
            catch (Exception ex) { Error(n.Name + "\n\n" + ex.Message); }
        }

        async void OpenHex(VNode n, byte[] b = null)
        {
            try { b ??= await Task.Run(() => n.GetBytes()); new TextForm(n, TextForm.Hex(b, 256 << 10), "Visor hexadecimal").Show(this); }
            catch (Exception ex) { Error(ex.Message); }
        }

        void OpenFilesDialog()
        {
            using var d = new OpenFileDialog { Multiselect = true, Title = "Abrir archivos de GTA",
                Filter = "Archivos de GTA|*.rpf;*.ytd;*.ydr;*.ydd;*.yft;*.ymap;*.ytyp;*.ymt;*.ybn;*.awc;*.gxt2;*.meta;*.xml;*.dat;*.dds|Todos los archivos|*.*" };
            if (d.ShowDialog(this) == DialogResult.OK) OpenPaths(d.FileNames);
        }
        void OpenFolderDialog()
        {
            using var d = new FolderBrowserDialog { Description = "Carpeta con archivos de GTA", UseDescriptionForTitle = true };
            if (d.ShowDialog(this) == DialogResult.OK) OpenPaths(new[] { d.SelectedPath });
        }

        void OpenPaths(string[] paths)
        {
            VNode first = null;
            foreach (var p in paths)
            {
                try
                {
                    VNode n = Directory.Exists(p) ? FolderNode(p) : File.Exists(p) ? VNode.Loose(p) : null;
                    if (n == null) continue;
                    n.Parent = root; root.Children.Add(n); first ??= n;
                }
                catch (Exception ex) { Error(p + "\n\n" + ex.Message); }
            }
            RebuildTree();
            if (first == null) return;
            if (first.IsContainer) Navigate(first); else { Navigate(root, current != root); SelectInList(first); _ = OpenFile(first); }
        }

        void SelectInList(VNode n) { foreach (ListViewItem i in list.Items) if (i.Tag == n) { i.Selected = true; i.EnsureVisible(); } }

        VNode FolderNode(string dir)
        {
            var top = new VNode { IsDir = true, Name = Path.GetFileName(dir.TrimEnd('\\', '/')), Children = new List<VNode>(), Loaded = true, DiskPath = dir };
            top.Path = top.Name;
            int count = 0;
            void Walk(string d, VNode into)
            {
                IEnumerable<string> files = Array.Empty<string>(), subs = Array.Empty<string>();
                try { files = Directory.EnumerateFiles(d); subs = Directory.EnumerateDirectories(d); } catch (Exception) { return; }
                foreach (var f in files)
                {
                    var ext = Path.GetExtension(f).TrimStart('.').ToLowerInvariant();
                    if (!ShowAllFiles && !GtaExt.Contains(ext)) continue;
                    var n = VNode.Loose(f); n.Path = into.Path + "/" + n.Name; n.Parent = into; into.Children.Add(n); count++;
                }
                foreach (var s in subs)
                {
                    var sub = new VNode { IsDir = true, Name = Path.GetFileName(s), Path = into.Path + "/" + Path.GetFileName(s), Children = new List<VNode>(), Loaded = true, DiskPath = s, Parent = into };
                    Walk(s, sub);
                    if (sub.Children.Count > 0 || ShowAllFiles) into.Children.Add(sub);
                }
            }
            Walk(dir, top); top.SortChildren();
            if (count == 0 && !ShowAllFiles) throw new GtaException("En esa carpeta no hay archivos de GTA reconocibles.");
            return top;
        }

        void CloseAll() { root.Children.Clear(); back.Clear(); fwd.Clear(); RebuildTree(); Navigate(root, false); }

        // ---------- Exportar ----------
        void ExportSelected()
        {
            var sel = Selected().ToList(); if (sel.Count == 0) return;
            if (sel.Count == 1 && !sel[0].IsDir && !sel[0].IsArchive)
            {
                using var d = new SaveFileDialog { FileName = sel[0].Name, Filter = "Todos los archivos|*.*" };
                if (d.ShowDialog(this) != DialogResult.OK) return;
                var n = sel[0]; RunExport(new List<(VNode, string)> { (n, d.FileName) });
                return;
            }
            using var fd = new FolderBrowserDialog { Description = "Carpeta donde exportar", UseDescriptionForTitle = true };
            if (fd.ShowDialog(this) != DialogResult.OK) return;
            var jobs = new List<(VNode, string)>();
            foreach (var n in sel)
            {
                if (n.IsDir && n.Children != null) foreach (var f in n.AllFiles()) jobs.Add((f, Path.Combine(fd.SelectedPath, n.Name, Rel(n, f))));
                else jobs.Add((n, Path.Combine(fd.SelectedPath, Img.SafeName(n.Name))));
            }
            RunExport(jobs);
        }

        static string Rel(VNode top, VNode f)
        {
            var parts = new List<string>(); for (var x = f; x != null && x != top; x = x.Parent) parts.Insert(0, Img.SafeName(x.Name));
            return Path.Combine(parts.ToArray());
        }

        async void ExtractAll(VNode n)
        {
            if (n == null || n == root) { Error("Abre primero una carpeta o un RPF."); return; }
            if (!await EnsureLoaded(n)) return;
            using var fd = new FolderBrowserDialog { Description = "Carpeta donde extraer «" + n.Name + "»", UseDescriptionForTitle = true };
            if (fd.ShowDialog(this) != DialogResult.OK) return;
            var dest = Path.Combine(fd.SelectedPath, Img.SafeName(Path.GetFileNameWithoutExtension(n.Name)));
            RunExport(n.AllFiles().Select(f => (f, Path.Combine(dest, Rel(n, f)))).ToList(), dest);
        }

        async void RunExport(List<(VNode node, string path)> jobs, string openAfter = null)
        {
            int ok = 0; var fails = new List<string>();
            sProg.Visible = true; sProg.Maximum = Math.Max(1, jobs.Count); sProg.Value = 0; Cursor = Cursors.WaitCursor;
            for (int i = 0; i < jobs.Count; i++)
            {
                var (n, p) = jobs[i];
                sSel.Text = "Exportando " + (i + 1) + " / " + jobs.Count + ": " + n.Name;
                try { await Task.Run(() => { Directory.CreateDirectory(Path.GetDirectoryName(p)); File.WriteAllBytes(p, n.GetBytes()); }); ok++; }
                catch (Exception ex) { fails.Add(n.Name + ": " + ex.Message); }
                sProg.Value = i + 1;
            }
            Idle();
            sSel.Text = ok + " archivos exportados" + (fails.Count > 0 ? ", " + fails.Count + " con errores" : "");
            if (fails.Count > 0) Error("No se pudieron exportar " + fails.Count + " archivos:\n\n" + string.Join("\n", fails.Take(15)));
            else if (openAfter != null && Directory.Exists(openAfter)) System.Diagnostics.Process.Start("explorer.exe", openAfter);
        }

        async void ExportTexturesSelected()
        {
            var sel = Selected().Where(IsTextureFile).ToList();
            if (sel.Count == 0) { Error("Selecciona archivos de texturas (.ytd, .ztd, .ttpf, .dds, .ydr, .ydd o .yft)."); return; }
            using var fd = new FolderBrowserDialog { Description = "Carpeta donde guardar los PNG", UseDescriptionForTitle = true };
            if (fd.ShowDialog(this) != DialogResult.OK) return;
            int n = 0; Cursor = Cursors.WaitCursor;
            foreach (var f in sel)
            {
                sSel.Text = "Convirtiendo " + f.Name + "…";
                try
                {
                    n += await Task.Run(() =>
                    {
                        var o = Analyze.Open(f); var tex = o.Textures ?? new List<TexItem>(); int c = 0;
                        var dir = sel.Count > 1 ? Path.Combine(fd.SelectedPath, Img.SafeName(Path.GetFileNameWithoutExtension(f.Name))) : fd.SelectedPath;
                        Directory.CreateDirectory(dir);
                        foreach (var t in tex) { try { var (px, w, h) = t.Decode(0); using var b = Img.FromRgba(px, w, h); b.Save(Path.Combine(dir, Img.SafeName(t.Name) + ".png"), System.Drawing.Imaging.ImageFormat.Png); c++; } catch (Exception) { } }
                        return c;
                    });
                }
                catch (Exception ex) { Error(f.Name + "\n\n" + ex.Message); }
            }
            Idle(); sSel.Text = n + " texturas exportadas como PNG";
            System.Diagnostics.Process.Start("explorer.exe", fd.SelectedPath);
        }

        // Arrastrar archivos desde OpenVI al Explorador de Windows
        bool dragOut;
        void OnItemDrag(object sender, ItemDragEventArgs e)
        {
            var sel = Selected().Where(n => !n.IsDir).ToList();
            if (sel.Count == 0 || sel.Sum(n => n.Size) > (512L << 20)) return;
            try
            {
                var tmp = Path.Combine(Path.GetTempPath(), "OpenVI", Guid.NewGuid().ToString("N").Substring(0, 8));
                Directory.CreateDirectory(tmp);
                var paths = new List<string>();
                Cursor = Cursors.WaitCursor;
                foreach (var n in sel) { var p = Path.Combine(tmp, Img.SafeName(n.Name)); File.WriteAllBytes(p, n.GetBytes()); paths.Add(p); }
                Cursor = Cursors.Default;
                dragOut = true;
                list.DoDragDrop(new DataObject(DataFormats.FileDrop, paths.ToArray()), DragDropEffects.Copy);
            }
            catch (Exception ex) { Cursor = Cursors.Default; Error(ex.Message); }
            finally { dragOut = false; }
        }

        // ---------- Claves y nombres ----------
        async void LoadKeysDialog()
        {
            using var d = new OpenFileDialog { Title = "Elige tu ejecutable de GTA VI", Filter = "Ejecutables|*.exe|Todos los archivos|*.*" };
            if (d.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                Busy("Buscando claves en " + Path.GetFileName(d.FileName) + "…");
                var path = d.FileName;
                var k = await Task.Run(() => Rpf9Keys.FromExecutable(File.ReadAllBytes(path), Path.GetFileName(path)));
                Rpf9.Keys = k; k.Save(KeysPath);
                Idle(); UpdateTitle();
                MessageBox.Show(this, "Claves cargadas desde " + k.Source + ": " + k.Keys.Count + " del índice y " + k.EncKeys.Count + " de archivos.\n\nSe guardan en " + DataDir + " para no tener que volver a cargarlas.", "OpenVI", MessageBoxButtons.OK, MessageBoxIcon.Information);
                ResetFailedArchives(); HarvestFieldNames(false);
            }
            catch (Exception ex) { Idle(); Error(ex.Message); }
        }

        void ForgetKeys()
        {
            Rpf9.Keys = null; try { File.Delete(KeysPath); } catch (Exception) { }
            UpdateTitle(); sSel.Text = "Claves de GTA VI olvidadas";
        }

        void ResetFailedArchives()
        {
            void R(VNode n) { foreach (var c in n.Children ?? new List<VNode>()) { if (c.IsArchive && c.Error != null) { c.Error = null; c.Children = null; } if (c.Children != null) R(c); } }
            R(root); RebuildTree(); Navigate(current ?? root, false);
        }

        async void DownloadNames()
        {
            const string url = "https://raw.githubusercontent.com/rpfexplorer/ViceViewerVI/main/src/names.txt.gz";
            if (MessageBox.Show(this, "Se descargará la lista pública de nombres de archivos de GTA VI del proyecto ViceViewerVI (licencia MIT, unos 8 MB) desde:\n\n" + url +
                "\n\nSirve para que los archivos de los RPF aparezcan con su nombre real en lugar de un código. ¿Continuar?", "OpenVI", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try
            {
                Busy("Descargando la lista de nombres…");
                using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromMinutes(5) };
                var data = await http.GetByteArrayAsync(url);
                Directory.CreateDirectory(DataDir); File.WriteAllBytes(VvNamesPath, data);
                Busy("Cargando la lista de nombres…");
                int n = await Task.Run(() => NameDb.LoadFile(VvNamesPath));
                Idle(); sSel.Text = n.ToString("N0") + " nombres cargados";
                void R(VNode x) { foreach (var c in x.Children ?? new List<VNode>()) { if (c.IsArchive && c.Children != null) c.Children = null; else if (c.Children != null) R(c); } }
                R(root); RebuildTree(); Navigate(root, false);
            }
            catch (Exception ex) { Idle(); Error("No se pudo descargar la lista de nombres:\n\n" + ex.Message); }
        }

        void LoadNamesDialog()
        {
            using var d = new OpenFileDialog { Title = "Lista de nombres (hash + nombre, o un nombre por línea)", Filter = "Listas|*.txt;*.tsv;*.csv|Todos los archivos|*.*" };
            if (d.ShowDialog(this) != DialogResult.OK) return;
            var text = File.ReadAllText(d.FileName);
            int n = NameDb.LoadText(new StringReader(text));
            try { Directory.CreateDirectory(DataDir); File.AppendAllText(NamesPath, text + "\n"); } catch (Exception) { }
            void R(VNode x) { foreach (var c in x.Children ?? new List<VNode>()) { if (c.IsArchive && c.Children != null) { c.Children = null; } else if (c.Children != null) R(c); } }
            R(root);
            var cur = current; RebuildTree(); Navigate(cur != null && cur.IsDir && cur.Parent == null ? cur : root, false);
            sSel.Text = n + " nombres cargados. Los RPF abiertos se han vuelto a leer.";
        }

        // ---------- Selección de juego ----------
        void ChooseGame(bool first)
        {
            using var f = new GameForm(game, Rpf9.Keys != null);
            if (f.ShowDialog(this) != DialogResult.OK) { if (first) SaveGame(); return; }
            game = f.Game; SaveGame(); UpdateTitle();
            if (game == "GTA VI" && Rpf9.Keys == null && f.WantKeys) LoadKeysDialog();
        }
        void SaveGame() { try { Directory.CreateDirectory(DataDir); File.WriteAllText(GamePath, game); } catch (Exception) { } }

        void Properties()
        {
            var n = Selected().FirstOrDefault(); if (n == null) return;
            var sb = new StringBuilder();
            sb.AppendLine("Nombre: " + n.Name); sb.AppendLine("Ruta: " + n.Path.Replace('/', '\\')); sb.AppendLine("Tipo: " + TypeName(n));
            if (!n.IsDir) { sb.AppendLine("Tamaño: " + Bin.FmtSize(n.Size) + " (" + n.Size.ToString("N0") + " bytes)"); if (n.Stored > 0) sb.AppendLine("Guardado: " + Bin.FmtSize(n.Stored)); }
            if (n.Attrs != "") sb.AppendLine("Atributos: " + n.Attrs);
            if (n.Hash != "") sb.AppendLine("Hash del nombre: " + n.Hash);
            if (n.DiskPath != null) sb.AppendLine("En disco: " + n.DiskPath);
            MessageBox.Show(this, sb.ToString(), "Propiedades", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        void About()
        {
            MessageBox.Show(this,
                "OpenVI 1.0\nExplorador de archivos de GTA VI y GTA V.\n\n" +
                "• RPF9 (GTA VI): las claves se sacan de tu propio ejecutable; OpenVI no incluye ninguna.\n" +
                "• RPF7 de mods (GTA V), texturas YTD/DDS, modelos con texturas, GXT2, meta y XML.\n\n" +
                "Créditos: lector RPF9 basado en la librería rpf9 (nineforge0, licencia MIT); " +
                "decodificador BC7 basado en bcdec (Sergii Kudlai, licencia MIT); formatos de GTA V documentados por CodeWalker.\n\n" +
                "Proyecto no oficial: no está afiliado con Rockstar Games ni con el equipo de OpenIV.",
                "Acerca de OpenVI", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    public class GameForm : Form
    {
        public string Game; public bool WantKeys;
        public GameForm(string current, bool haveKeys)
        {
            Text = "OpenVI — Elige el juego"; Icon = MainForm.AppIco; Font = new Font("Segoe UI", 9.5f);
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(620, 330); BackColor = Color.White; Game = current;
            var h = new Label { Text = "¿Con qué juego vas a trabajar?", Font = new Font("Segoe UI Semibold", 15f), AutoSize = true, Location = new Point(24, 20) };
            var sub = new Label { Text = "Puedes cambiarlo cuando quieras en Archivo › Cambiar de juego.", ForeColor = Color.DimGray, AutoSize = true, Location = new Point(26, 56) };
            Controls.Add(h); Controls.Add(sub);
            Button Card(string title, string desc, Color c1, int x, string g)
            {
                var b = new Button { Location = new Point(x, 96), Size = new Size(274, 170), FlatStyle = FlatStyle.Flat, BackColor = c1, ForeColor = Color.White, Cursor = Cursors.Hand,
                    Text = title + "\n\n" + desc, Font = new Font("Segoe UI", 10f), TextAlign = ContentAlignment.MiddleCenter };
                b.FlatAppearance.BorderSize = g == current ? 3 : 0; b.FlatAppearance.BorderColor = Color.FromArgb(30, 30, 30);
                b.Click += (s, e) => { Game = g; WantKeys = g == "GTA VI" && !haveKeys; DialogResult = DialogResult.OK; };
                Controls.Add(b); return b;
            }
            Card("Grand Theft Auto VI", "Archivos RPF9\n" + (haveKeys ? "Claves cargadas" : "Te pediré tu ejecutable para sacar las claves"), Color.FromArgb(214, 64, 118), 24, "GTA VI");
            Card("Grand Theft Auto V", "RPF7 de mods, YTD, YDR, YFT, meta…\nSin claves", Color.FromArgb(24, 70, 52), 322, "GTA V");
            var skip = new LinkLabel { Text = "Solo quiero abrir archivos sueltos", AutoSize = true, Location = new Point(24, 288) };
            skip.Click += (s, e) => { DialogResult = DialogResult.Cancel; };
            Controls.Add(skip);
        }
    }
}
