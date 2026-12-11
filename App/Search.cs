using System.Drawing;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenVI.Core;

namespace OpenVI
{
    // Buscadores: por nombre (barra de direcciones) y de texto dentro de los archivos (ventana aparte, Ctrl+Mayús+F)
    public partial class MainForm
    {
        // opciones del buscador de nombres
        static bool SearchInside = true, SearchHere = false;
        readonly Dictionary<VNode, string> matchInfo = new();
        CancellationTokenSource searchCts;

        /// <summary>Recorre los nodos desde <paramref name="start"/>, abriendo todos los .rpf (también los anidados).
        /// <paramref name="onFile"/> recibe cada archivo que no es un .rpf.</summary>
        internal void WalkAll(VNode start, CancellationToken tok, Action<VNode> onNode, Action<int, int> progress)
        {
            int opened = 0, failed = 0; var st = new Stack<VNode>(); st.Push(start); var last = DateTime.Now;
            while (st.Count > 0 && !tok.IsCancellationRequested)
            {
                var n = st.Pop();
                if (n.IsArchive && n.Children == null && n != root)
                {
                    try { var kids = Archives.Open(n); foreach (var k in kids) k.Parent = n; n.Children = kids; n.Loaded = true; opened++; }
                    catch (Exception) { failed++; }
                }
                if (n != start) onNode(n);
                if (n.Children != null) for (int i = n.Children.Count - 1; i >= 0; i--) st.Push(n.Children[i]);
                if ((DateTime.Now - last).TotalMilliseconds > 500) { last = DateTime.Now; progress?.Invoke(opened, failed); }
            }
            progress?.Invoke(opened, failed);
        }

        static Regex WildcardRegex(string q, bool anchored)
        {
            bool wild = q.Contains('*') || q.Contains('?');
            var body = Regex.Escape(q).Replace("\\*", ".*").Replace("\\?", ".");
            return new Regex(wild && anchored ? "^" + body + "$" : body, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        // Buscador de nombres: en todo lo abierto (o en la carpeta actual), dentro de todos los .rpf, y en los nombres
        // de las texturas de los .ttpf / .ztd
        async void DoSearch(string q)
        {
            searchCts?.Cancel();
            if (q.Length == 0) { Navigate(current, false); return; }
            var cts = searchCts = new CancellationTokenSource(); var tok = cts.Token;
            var rx = WildcardRegex(q, true); bool byPath = q.Contains('/') || q.Contains('\\');
            var rxPath = byPath ? WildcardRegex(q.Replace('\\', '/'), false) : null;
            bool Match(VNode c) => rx.IsMatch(c.Name) || (byPath && rxPath.IsMatch(c.Path)) || (c.Hash != "" && c.Hash.Equals(q, StringComparison.OrdinalIgnoreCase));
            var hits = new List<VNode>(); var start = SearchHere && current != null ? current : root; int seen = 0, inner = 0, opened = 0, failed = 0;
            lock (matchInfo) matchInfo.Clear();
            searching = true; list.Columns[4].Text = "Coincidencia"; FillList(hits, true);
            void Show(bool done)
            {
                if (tok.IsCancellationRequested) return; List<VNode> snap; lock (hits) snap = hits.ToList(); FillList(snap, true);
                sSel.Text = hits.Count.ToString("N0") + " resultados para «" + q + "» en " + seen.ToString("N0") + " archivos" + (SearchInside ? " y " + inner.ToString("N0") + " texturas" : "") +
                    (done ? "" : " · buscando (" + opened + " .rpf abiertos)…") + (failed > 0 ? " · " + failed + " .rpf sin abrir" : "") + " · Esc para volver";
            }
            var last = DateTime.Now;
            await Task.Run(() => WalkAll(start, tok, n =>
            {
                if (!n.IsDir) seen++;
                if (Match(n)) lock (hits) hits.Add(n);
                if (!SearchInside || n.IsDir) return;
                // nombres de texturas dentro de bancos y diccionarios
                List<string> names = null;
                try
                {
                    if (n.Ext == "ttpf") names = new TtpfStore(n.GetSource()).Items(h => NameDb.Path64(h) is string p ? Path.GetFileName(p) : h.ToString("x16")).Select(t => t.Name).ToList();
                    else if (n.Ext == "ztd" && n.Virt > 0) names = Ztd.Parse(n.GetBytes(), n.Virt).Select(t => t.Name).ToList();
                    else if (n.Ext is "ytd" && n.Size < (64 << 20)) { var r = Rsc.Parse(n.GetBytes()); names = Rsc.FindTextures(r, n.Ext).Select(t => t.Name).ToList(); }
                }
                catch (Exception) { }
                if (names == null) return;
                inner += names.Count;
                var m = names.Where(x => rx.IsMatch(x)).ToList();
                if (m.Count == 0) return;
                lock (hits) { if (!hits.Contains(n)) hits.Add(n); }
                lock (matchInfo) matchInfo[n] = "textura: " + string.Join(", ", m.Take(4)) + (m.Count > 4 ? " (+" + (m.Count - 4) + ")" : "");
            }, (o, f) => { opened = o; failed = f; if ((DateTime.Now - last).TotalSeconds > 1) { last = DateTime.Now; try { BeginInvoke((Action)(() => Show(false))); } catch (Exception) { } } }), tok);
            if (!tok.IsCancellationRequested && searching) { Show(true); RebuildTreeKeep(); }
        }

        void RebuildTreeKeep() { try { SyncTree(current); } catch (Exception) { } }

        FindInFilesForm findForm;
        void ShowFindInFiles()
        {
            if (findForm == null || findForm.IsDisposed) findForm = new FindInFilesForm(this);
            findForm.Show(); findForm.Activate(); findForm.FocusQuery();
        }

        // Abre un archivo en una línea (o fila) del buscador de texto
        internal async void OpenAt(VNode n, int line, Regex rx)
        {
            var f = await OpenFile(n);
            if (f is TextForm tf) tf.GoToLine(line, rx);
            else if (f is TableForm tb) tb.GoToRow(line);
        }
    }

    // Buscador de texto dentro de los archivos, al estilo de «Buscar en archivos» de Visual Studio Code
    public class FindInFilesForm : Form
    {
        readonly MainForm main;
        readonly TextBox query = new TextBox { Dock = DockStyle.Fill, Font = new Font("Segoe UI", 10.5f), PlaceholderText = "Buscar texto en los archivos (Intro)" };
        readonly CheckBox matchCase = new CheckBox { Text = "Aa", AutoSize = true, Appearance = Appearance.Button }, whole = new CheckBox { Text = "Palabra", AutoSize = true, Appearance = Appearance.Button }, regex = new CheckBox { Text = ".*", AutoSize = true, Appearance = Appearance.Button };
        readonly TextBox include = new TextBox { Dock = DockStyle.Fill, PlaceholderText = "archivos a incluir (p. ej. *.meta, *.xml, *.zmt)" }, exclude = new TextBox { Dock = DockStyle.Fill, PlaceholderText = "archivos a excluir" };
        readonly CheckBox here = new CheckBox { Text = "Solo en la carpeta actual", AutoSize = true };
        readonly Button go = new Button { Text = "Buscar", AutoSize = true }, stop = new Button { Text = "Detener", AutoSize = true, Enabled = false };
        readonly TreeView tree = new TreeView { Dock = DockStyle.Fill, Font = new Font("Consolas", 9.5f), HideSelection = false, ShowLines = false, FullRowSelect = true };
        readonly Label status = new Label { Dock = DockStyle.Bottom, Height = 24, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(6, 0, 0, 0) };
        CancellationTokenSource cts;
        const int MaxPerFile = 500, MaxTotal = 20000;

        public FindInFilesForm(MainForm m)
        {
            main = m; Text = "Buscar en archivos — OpenVI"; Size = new Size(900, 640); StartPosition = FormStartPosition.CenterParent; Font = new Font("Segoe UI", 9f); Icon = MainForm.AppIco;
            var top = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 6, Padding = new Padding(6) };
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            for (int i = 0; i < 5; i++) top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.Controls.Add(query, 0, 0); top.Controls.Add(matchCase, 1, 0); top.Controls.Add(whole, 2, 0); top.Controls.Add(regex, 3, 0); top.Controls.Add(go, 4, 0); top.Controls.Add(stop, 5, 0);
            top.Controls.Add(include, 0, 1); top.SetColumnSpan(include, 6);
            top.Controls.Add(exclude, 0, 2); top.SetColumnSpan(exclude, 6);
            top.Controls.Add(here, 0, 3);
            var tip = new ToolTip(); tip.SetToolTip(matchCase, "Distinguir mayúsculas y minúsculas"); tip.SetToolTip(whole, "Solo palabras completas"); tip.SetToolTip(regex, "Expresión regular");
            Controls.Add(tree); Controls.Add(top); Controls.Add(status);
            query.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Run(); } if (e.KeyCode == Keys.Escape) cts?.Cancel(); };
            foreach (var t in new[] { include, exclude }) t.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Run(); } };
            go.Click += (s, e) => Run(); stop.Click += (s, e) => cts?.Cancel();
            tree.NodeMouseDoubleClick += (s, e) => OpenNode(e.Node);
            tree.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter && tree.SelectedNode != null) { e.SuppressKeyPress = true; OpenNode(tree.SelectedNode); } };
            status.Text = "Busca en el texto de todos los archivos abiertos: texto, XML, .meta, datos PSIN/PSO (como XML), tablas de textos y GXT2.";
            FormClosing += (s, e) => cts?.Cancel();
        }
        public void FocusQuery() { query.Focus(); query.SelectAll(); }

        static Func<string, bool> Globs(string text)
        {
            var parts = text.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
            if (parts.Count == 0) return null;
            var rx = parts.Select(p => new Regex("^" + Regex.Escape(p.Contains('*') || p.Contains('?') ? p : "*" + p + "*").Replace("\\*", ".*").Replace("\\?", ".") + "$", RegexOptions.IgnoreCase)).ToList();
            return name => rx.Any(r => r.IsMatch(name));
        }

        Regex lastRx;
        async void Run()
        {
            cts?.Cancel();
            var q = query.Text; if (q.Length == 0) return;
            Regex rx;
            try
            {
                var pat = regex.Checked ? q : Regex.Escape(q);
                if (whole.Checked) pat = @"\b" + pat + @"\b";
                rx = new Regex(pat, (matchCase.Checked ? RegexOptions.None : RegexOptions.IgnoreCase) | RegexOptions.CultureInvariant);
            }
            catch (ArgumentException e) { status.Text = "Expresión regular no válida: " + e.Message; return; }
            lastRx = rx;
            var inc = Globs(include.Text); var exc = Globs(exclude.Text);
            var c = cts = new CancellationTokenSource(); var tok = c.Token;
            tree.Nodes.Clear(); go.Enabled = false; stop.Enabled = true;
            var start = here.Checked && main.CurrentNode != null ? main.CurrentNode : main.RootNode;
            int files = 0, scanned = 0, matchedFiles = 0, total = 0, opened = 0; var sw = System.Diagnostics.Stopwatch.StartNew();
            var pending = new List<(VNode n, List<(int line, string text)> hits)>();
            void Flush()
            {
                List<(VNode, List<(int, string)>)> batch; lock (pending) { batch = pending.ToList(); pending.Clear(); }
                if (batch.Count == 0) return;
                tree.BeginUpdate();
                foreach (var (n, hs) in batch)
                {
                    var fn = new TreeNode(n.Name + "   " + n.Path + "   (" + hs.Count + (hs.Count >= MaxPerFile ? "+" : "") + ")") { Tag = (n, -1), NodeFont = new Font("Segoe UI Semibold", 9f) };
                    foreach (var (line, text) in hs) fn.Nodes.Add(new TreeNode((line + 1).ToString().PadLeft(6) + ":  " + text) { Tag = (n, line) });
                    tree.Nodes.Add(fn); if (tree.Nodes.Count <= 30) fn.Expand();
                }
                tree.EndUpdate();
            }
            void Status(bool done) => status.Text = total.ToString("N0") + " coincidencias en " + matchedFiles.ToString("N0") + " archivos · " + scanned.ToString("N0") + " archivos de texto leídos de " + files.ToString("N0") +
                " · " + opened + " .rpf abiertos · " + sw.Elapsed.ToString(@"m\:ss") + (done ? (tok.IsCancellationRequested ? " · detenido" : " · terminado") : " · buscando… (Esc para detener)") + (total >= MaxTotal ? " · demasiadas coincidencias: afina la búsqueda" : "");
            var timer = new System.Windows.Forms.Timer { Interval = 400 }; timer.Tick += (s, e) => { Flush(); Status(false); }; timer.Start();
            try
            {
                await Task.Run(() => main.WalkAll(start, tok, n =>
                {
                    if (n.IsDir) return; files++;
                    if (total >= MaxTotal) { c.Cancel(); return; }
                    if (!ContentText.Candidate(n)) return;
                    if (inc != null && !inc(n.Name) && !inc(n.Path)) return;
                    if (exc != null && (exc(n.Name) || exc(n.Path))) return;
                    string text;
                    try { text = ContentText.Get(n, n.GetBytes(), NameDb.Parser, NameDb.Path64); } catch (Exception) { return; }
                    if (text == null) return; scanned++;
                    if (!rx.IsMatch(text)) return;
                    var hs = new List<(int, string)>(); int ln = 0;
                    foreach (var raw in text.Split('\n'))
                    {
                        if (rx.IsMatch(raw)) { var t = raw.Trim(); hs.Add((ln, t.Length > 220 ? t.Substring(0, 220) + "…" : t)); if (hs.Count >= MaxPerFile) break; }
                        ln++;
                    }
                    if (hs.Count == 0) return;
                    matchedFiles++; total += hs.Count; lock (pending) pending.Add((n, hs));
                }, (o, f) => opened = o), tok);
            }
            finally { timer.Stop(); Flush(); Status(true); go.Enabled = true; stop.Enabled = false; }
        }

        void OpenNode(TreeNode t)
        {
            if (t?.Tag is not (VNode n, int line)) return;
            main.OpenAt(n, Math.Max(line, 0), lastRx);
        }
    }
}
