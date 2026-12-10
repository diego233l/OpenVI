using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenVI.Core;

namespace OpenVI
{
    // Visor de texturas al estilo OpenIV: lista con miniaturas a la izquierda, vista grande a la derecha.
    public class TextureForm : EditorForm
    {
        readonly List<TexItem> all; List<TexItem> shown;
        readonly ListView list = new ListView { View = View.Details, FullRowSelect = true, HideSelection = false, Dock = DockStyle.Fill, MultiSelect = true, VirtualMode = true, OwnerDraw = true };
        readonly Canvas canvas = new Canvas { Dock = DockStyle.Fill };
        readonly ToolStripComboBox mip = new ToolStripComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140 };
        readonly ToolStripTextBox filter = new ToolStripTextBox { Width = 160 };
        readonly ToolStripButton[] chans = new ToolStripButton[4];
        readonly ToolStripLabel zoomLbl = new ToolStripLabel("");
        readonly Label info = new Label { Dock = DockStyle.Bottom, Height = 64, Padding = new Padding(8, 6, 8, 6), BackColor = Color.FromArgb(245, 245, 245), Font = new Font("Segoe UI", 9f) };
        readonly ConcurrentDictionary<int, Bitmap> thumbs = new ConcurrentDictionary<int, Bitmap>();
        readonly ConcurrentDictionary<int, string> thumbErr = new ConcurrentDictionary<int, string>();
        readonly BlockingCollection<int> queue = new BlockingCollection<int>(new ConcurrentStack<int>());
        readonly HashSet<int> queued = new HashSet<int>();
        readonly CancellationTokenSource cts = new CancellationTokenSource();
        TexItem cur; byte[] curRgba; int curW, curH; int loadVersion;
        const int TH = 40;

        public TextureForm(VNode node, List<TexItem> items, string title = "Diccionario de texturas") : base(title, node)
        {
            all = items; shown = items;
            Size = new Size(1200, 780);
            list.Columns.Add("Textura", 260); list.Columns.Add("Tamaño", 90); list.Columns.Add("Formato", 70); list.Columns.Add("Mips", 45);
            list.SmallImageList = new ImageList { ImageSize = new Size(1, TH + 4) }; // altura de fila
            list.VirtualListSize = shown.Count;
            list.RetrieveVirtualItem += (s, e) =>
            {
                var t = shown[e.ItemIndex];
                e.Item = new ListViewItem(new[] { t.Name, t.W + " × " + t.H, t.Fmt, t.Levels.ToString() }) { Tag = t };
            };
            list.DrawColumnHeader += (s, e) => e.DrawDefault = true;
            list.DrawItem += (s, e) => { };
            list.DrawSubItem += DrawSub;
            list.SelectedIndexChanged += (s, e) => { if (list.SelectedIndices.Count > 0) Select(shown[list.SelectedIndices[0]]); };
            list.KeyDown += (s, e) => { if (e.Control && e.KeyCode == Keys.A) { for (int i = 0; i < shown.Count; i++) list.SelectedIndices.Add(i); } };

            var right = new Panel { Dock = DockStyle.Fill };
            right.Controls.Add(canvas); right.Controls.Add(info);
            var split = new SplitContainer { Dock = DockStyle.Fill, FixedPanel = FixedPanel.Panel1, SplitterWidth = 5 };
            split.Panel1.Controls.Add(list); split.Panel2.Controls.Add(right);
            Controls.Add(split); split.BringToFront();
            Load += (s, e) => { split.SplitterDistance = 480; if (shown.Count > 0) list.SelectedIndices.Add(0); };

            Btn("Exportar PNG…", ExportPng);
            Btn("Exportar DDS…", ExportDds);
            Btn("Exportar todas…", () => ExportMany(all));
            Btn("Exportar seleccionadas…", () => ExportMany(list.SelectedIndices.Cast<int>().Select(i => shown[i]).ToList()));
            Bar.Items.Add(new ToolStripSeparator());
            var rep = Btn("Reemplazar…", ReplaceTexture); rep.Font = new Font(rep.Font, FontStyle.Bold); rep.ToolTipText = "Sustituye la textura por una imagen (PNG, JPG, BMP, TGA o DDS)";
            Bar.Items.Add(new ToolStripSeparator());
            Bar.Items.Add(new ToolStripLabel("Mip")); Bar.Items.Add(mip); mip.SelectedIndexChanged += (s, e) => LoadLevel();
            Bar.Items.Add(new ToolStripSeparator());
            string[] cn = { "R", "G", "B", "A" }; Color[] cc = { Color.FromArgb(200, 40, 40), Color.FromArgb(30, 140, 50), Color.FromArgb(40, 80, 200), Color.DimGray };
            for (int i = 0; i < 4; i++)
            {
                int k = i; chans[i] = new ToolStripButton(cn[i]) { Checked = true, CheckOnClick = true, ForeColor = cc[i], Font = new Font("Segoe UI", 9f, FontStyle.Bold), ToolTipText = "Mostrar el canal " + cn[i] };
                chans[i].CheckedChanged += (s, e) => Repaint();
                Bar.Items.Add(chans[i]);
            }
            Bar.Items.Add(new ToolStripSeparator());
            Btn("Ajustar", () => { canvas.Fit(); UpdZoom(); }); Btn("100 %", () => { canvas.Actual(); UpdZoom(); });
            var bg = new ToolStripDropDownButton("Fondo");
            foreach (var (k, l) in new[] { ("checker", "Cuadros"), ("dark", "Oscuro"), ("light", "Claro") })
                bg.DropDownItems.Add(l, null, (s, e) => { canvas.Background = k; canvas.Invalidate(); });
            Bar.Items.Add(bg); Bar.Items.Add(zoomLbl);
            Bar.Items.Add(new ToolStripSeparator()); Bar.Items.Add(new ToolStripLabel("Filtrar")); Bar.Items.Add(filter);
            filter.TextChanged += (s, e) =>
            {
                var q = filter.Text.Trim();
                shown = q == "" ? all : all.Where(t => t.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || t.Fmt.Equals(q, StringComparison.OrdinalIgnoreCase)).ToList();
                list.SelectedIndices.Clear(); list.VirtualListSize = shown.Count; list.Invalidate();
                StatusText.Text = shown.Count + " de " + all.Count + " texturas";
            };
            canvas.MouseWheel += (s, e) => UpdZoom();
            StatusText.Text = all.Count + " texturas";
            for (int w = 0; w < Math.Max(1, Environment.ProcessorCount / 2); w++) new Thread(Worker) { IsBackground = true }.Start();
            FormClosed += (s, e) => { cts.Cancel(); queue.CompleteAdding(); };
        }

        public Func<byte[], System.Threading.Tasks.Task<bool>> Saver;
        public Func<TtpfStore, System.Threading.Tasks.Task<bool>> StoreSaver;

        async void ReplaceTexture()
        {
            var t = cur; if (t == null) return;
            if (t.Replace == null || (Saver == null && StoreSaver == null))
                throw new GtaException("Esta textura todavía no se puede reemplazar desde OpenVI (formato " + t.Fmt + ").");
            using var d = new OpenFileDialog { Title = "Reemplazar " + t.Name + " (" + t.W + " × " + t.H + ", " + t.Fmt + ")", Filter = "Imágenes|*.png;*.jpg;*.jpeg;*.bmp;*.tga;*.dds|Todos los archivos|*.*" };
            if (d.ShowDialog(this) != DialogResult.OK) return;
            byte[] rgba; int w, h;
            if (d.FileName.EndsWith(".dds", StringComparison.OrdinalIgnoreCase))
            {
                var tx = Dds.Parse(File.ReadAllBytes(d.FileName), Path.GetFileName(d.FileName)) ?? throw new GtaException("No es un DDS válido.");
                rgba = tx.DecodeMip(0, out w, out h);
            }
            else { using var bmp = new Bitmap(d.FileName); (rgba, w, h) = Img.ToRgba(bmp); }
            if (w != t.W || h != t.H)
            {
                if (MessageBox.Show(this, "La imagen mide " + w + " × " + h + " y la textura " + t.W + " × " + t.H + ". ¿Redimensionarla?", "Reemplazar", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                using var src = Img.FromRgba(rgba, w, h); using var dst = new Bitmap(t.W, t.H);
                using (var g = Graphics.FromImage(dst)) { g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic; g.DrawImage(src, 0, 0, t.W, t.H); }
                (rgba, w, h) = Img.ToRgba(dst);
            }
            StatusText.Text = "Codificando " + t.Name + " en " + t.Fmt + "…"; Cursor = Cursors.WaitCursor;
            byte[] file;
            try { file = await System.Threading.Tasks.Task.Run(() => t.Replace(rgba)); } finally { Cursor = Cursors.Default; }
            bool ok = file != null ? await Saver(file) : await StoreSaver(t.Store);
            if (!ok) { StatusText.Text = "No se guardó."; return; }
            thumbs.TryRemove(t.Index, out _); thumbErr.TryRemove(t.Index, out _); lock (queued) queued.Remove(t.Index);
            list.Invalidate(); Select(t); LoadLevel(); StatusText.Text = t.Name + " reemplazada y guardada.";
        }

        void UpdZoom() => zoomLbl.Text = "  " + (int)Math.Round(canvas.Zoom * 100) + " %";

        void DrawSub(object s, DrawListViewSubItemEventArgs e)
        {
            if (e.ColumnIndex != 0) { e.DrawDefault = true; return; }
            var t = (TexItem)e.Item.Tag; var g = e.Graphics; var r = e.Bounds;
            bool sel = e.Item.Selected;
            using (var bgb = new SolidBrush(sel ? SystemColors.Highlight : list.BackColor)) g.FillRectangle(bgb, r);
            var box = new Rectangle(r.X + 3, r.Y + 2, TH, TH);
            if (thumbs.TryGetValue(t.Index, out var bmp))
            {
                using (var cb = new System.Drawing.Drawing2D.HatchBrush(System.Drawing.Drawing2D.HatchStyle.LargeCheckerBoard, Color.FromArgb(210, 210, 210), Color.White)) g.FillRectangle(cb, box);
                float k = Math.Min((float)TH / bmp.Width, (float)TH / bmp.Height);
                int w = Math.Max(1, (int)(bmp.Width * k)), h = Math.Max(1, (int)(bmp.Height * k));
                g.DrawImage(bmp, box.X + (TH - w) / 2, box.Y + (TH - h) / 2, w, h);
            }
            else
            {
                using var p = new Pen(Color.FromArgb(200, 200, 200)); g.DrawRectangle(p, box);
                if (thumbErr.ContainsKey(t.Index)) TextRenderer.DrawText(g, "?", Font, box, Color.Gray, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                else Request(t.Index);
            }
            TextRenderer.DrawText(g, t.Name, list.Font, new Rectangle(r.X + TH + 10, r.Y, r.Width - TH - 12, r.Height), sel ? SystemColors.HighlightText : list.ForeColor,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        void Request(int idx) { lock (queued) { if (!queued.Add(idx)) return; } try { queue.Add(idx); } catch (InvalidOperationException) { } }

        void Worker()
        {
            try
            {
                foreach (var idx in queue.GetConsumingEnumerable(cts.Token))
                {
                    var t = all.FirstOrDefault(x => x.Index == idx); if (t == null) continue;
                    try
                    {
                        int lv = 0; while (lv < t.Levels - 1 && Math.Max(t.W >> lv, t.H >> lv) > 128) lv++;
                        if (Math.Max(t.W >> lv, t.H >> lv) > 2048) throw new Exception("demasiado grande para miniatura");
                        var (px, w, h) = t.Decode(lv);
                        using var full = Img.FromRgba(px, w, h);
                        float k = Math.Min(1f, Math.Min((float)TH * 2 / w, (float)TH * 2 / h));
                        var th = new Bitmap(Math.Max(1, (int)(w * k)), Math.Max(1, (int)(h * k)));
                        using (var g = Graphics.FromImage(th)) { g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear; g.DrawImage(full, 0, 0, th.Width, th.Height); }
                        thumbs[idx] = th;
                    }
                    catch (Exception ex) { thumbErr[idx] = ex.Message; }
                    try { BeginInvoke((Action)(() => list.Invalidate())); } catch (Exception) { }
                }
            }
            catch (OperationCanceledException) { }
        }

        void Select(TexItem t)
        {
            cur = t;
            mip.Items.Clear();
            for (int k = 0; k < t.Levels; k++) mip.Items.Add(k + "  (" + Math.Max(1, t.W >> k) + " × " + Math.Max(1, t.H >> k) + ")");
            mip.SelectedIndex = 0;
        }

        async void LoadLevel()
        {
            var t = cur; if (t == null) return;
            int lv = Math.Max(0, mip.SelectedIndex), ver = ++loadVersion;
            info.Text = t.Name + "\n" + t.W + " × " + t.H + " · " + t.Fmt + " · " + t.Levels + " mips · " + t.Gen + "\nCargando…";
            try
            {
                var (px, w, h) = await Task.Run(() => t.Decode(lv));
                if (ver != loadVersion) return;
                curRgba = px; curW = w; curH = h; Repaint(true);
                info.Text = t.Name + "\n" + t.W + " × " + t.H + " · " + t.Fmt + " · " + t.Levels + " mips · " + t.Gen + (t.Note != "" ? "\n" + t.Note : "");
            }
            catch (Exception ex)
            {
                if (ver != loadVersion) return;
                curRgba = null; canvas.Image = null;
                info.Text = t.Name + "\n" + t.W + " × " + t.H + " · " + t.Fmt + " · " + t.Gen + "\nNo se puede mostrar: " + ex.Message;
            }
        }

        void Repaint(bool fit = false)
        {
            if (curRgba == null) return;
            bool r = chans[0].Checked, g = chans[1].Checked, b = chans[2].Checked, a = chans[3].Checked;
            byte[] px = curRgba;
            if (!(r && g && b && a))
            {
                px = new byte[curRgba.Length]; int on = (r ? 1 : 0) + (g ? 1 : 0) + (b ? 1 : 0);
                for (int i = 0; i < px.Length; i += 4)
                {
                    if (on == 0 && a) { px[i] = px[i + 1] = px[i + 2] = curRgba[i + 3]; px[i + 3] = 255; continue; }
                    if (on == 1) { byte v = r ? curRgba[i] : g ? curRgba[i + 1] : curRgba[i + 2]; px[i] = px[i + 1] = px[i + 2] = v; }
                    else { px[i] = r ? curRgba[i] : (byte)0; px[i + 1] = g ? curRgba[i + 1] : (byte)0; px[i + 2] = b ? curRgba[i + 2] : (byte)0; }
                    px[i + 3] = a ? curRgba[i + 3] : (byte)255;
                }
            }
            var old = canvas.Image; var bmp = Img.FromRgba(px, curW, curH);
            if (fit || old == null) canvas.Image = bmp; else canvas.Swap(bmp);
            old?.Dispose(); UpdZoom();
        }

        void ExportPng()
        {
            if (cur == null) return;
            SaveBytes(Img.SafeName(cur.Name) + ".png", "Imagen PNG|*.png", () =>
            {
                var (px, w, h) = cur.Decode(Math.Max(0, mip.SelectedIndex));
                using var b = Img.FromRgba(px, w, h); using var ms = new MemoryStream(); b.Save(ms, ImageFormat.Png); return ms.ToArray();
            });
        }
        void ExportDds() { if (cur?.Dds != null) SaveBytes(Img.SafeName(cur.Name) + ".dds", "Textura DDS|*.dds", cur.Dds); }

        async void ExportMany(List<TexItem> items)
        {
            if (items.Count == 0) return;
            using var d = new FolderBrowserDialog { Description = "Carpeta donde guardar " + items.Count + " texturas", UseDescriptionForTitle = true };
            if (d.ShowDialog(this) != DialogResult.OK) return;
            var r = MessageBox.Show(this, "¿En qué formato?\n\nSí = PNG\nNo = DDS\nCancelar = los dos", "Exportar texturas", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            bool png = r != DialogResult.No, dds = r != DialogResult.Yes;
            int ok = 0, bad = 0; string dir = d.SelectedPath;
            foreach (var t in items)
            {
                StatusText.Text = "Exportando " + (ok + bad + 1) + " / " + items.Count + "…";
                try
                {
                    await Task.Run(() =>
                    {
                        string bn = Path.Combine(dir, Img.SafeName(t.Name));
                        if (png) { var (px, w, h) = t.Decode(0); using var b = Img.FromRgba(px, w, h); b.Save(bn + ".png", ImageFormat.Png); }
                        if (dds && t.Dds != null) File.WriteAllBytes(bn + ".dds", t.Dds());
                    });
                    ok++;
                }
                catch (Exception) { bad++; }
            }
            StatusText.Text = ok + " texturas exportadas" + (bad > 0 ? ", " + bad + " no se pudieron convertir" : "") + " en " + dir;
        }

        // Adaptadores
        public static List<TexItem> FromTextures(List<Texture> tex)
        {
            int i = 0;
            return tex.Select(t => new TexItem
            {
                Index = i++, Name = string.IsNullOrEmpty(t.Name) ? "(sin nombre)" : t.Name, W = t.W, H = t.H, Levels = t.Levels, Fmt = t.Fmt, Gen = t.Gen,
                Decode = lv => { var px = t.DecodeMip(lv, out int w, out int h); return (px, w, h); },
                Dds = () => Dds.Build(t)
            }).ToList();
        }
    }
}
