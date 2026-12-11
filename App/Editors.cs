using System.Threading.Tasks;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using OpenVI.Core;

namespace OpenVI
{
    public static class Img
    {
        public static (byte[] rgba, int w, int h) ToRgba(Bitmap b)
        {
            int w = b.Width, h = b.Height; var o = new byte[w * h * 4];
            using var c = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(c)) g.DrawImage(b, 0, 0, w, h);
            var bd = c.LockBits(new Rectangle(0, 0, w, h), System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            var row = new byte[w * 4];
            for (int y = 0; y < h; y++)
            {
                System.Runtime.InteropServices.Marshal.Copy(bd.Scan0 + y * bd.Stride, row, 0, row.Length);
                for (int x = 0; x < w; x++) { o[(y * w + x) * 4] = row[x * 4 + 2]; o[(y * w + x) * 4 + 1] = row[x * 4 + 1]; o[(y * w + x) * 4 + 2] = row[x * 4]; o[(y * w + x) * 4 + 3] = row[x * 4 + 3]; }
            }
            c.UnlockBits(bd); return (o, w, h);
        }
        public static Bitmap FromRgba(byte[] rgba, int w, int h)
        {
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            var bgra = new byte[w * h * 4];
            for (int i = 0; i < bgra.Length; i += 4) { bgra[i] = rgba[i + 2]; bgra[i + 1] = rgba[i + 1]; bgra[i + 2] = rgba[i]; bgra[i + 3] = rgba[i + 3]; }
            for (int y = 0; y < h; y++) Marshal.Copy(bgra, y * w * 4, data.Scan0 + y * data.Stride, w * 4);
            bmp.UnlockBits(data); return bmp;
        }
        public static Bitmap TextureBitmap(Texture t, int level = 0) { var px = t.DecodeMip(level, out int w, out int h); return FromRgba(px, w, h); }

        public static string SafeName(string n)
        {
            foreach (var c in Path.GetInvalidFileNameChars()) n = n.Replace(c, '_');
            return string.IsNullOrWhiteSpace(n) ? "textura" : n;
        }
    }

    // Lienzo con fondo de cuadros, zoom con la rueda y arrastre
    public class Canvas : Control
    {
        Bitmap img; float zoom = 1; PointF pan; Point drag; bool dragging, userZoom;
        public string Background = "checker";
        public Canvas() { DoubleBuffered = true; ResizeRedraw = true; BackColor = Color.FromArgb(40, 40, 40); }
        public Bitmap Image { get => img; set { img = value; userZoom = false; Fit(); } }
        protected override void OnResize(EventArgs e) { base.OnResize(e); if (!userZoom) Fit(); }
        public void Fit()
        {
            if (img == null || Width < 30 || Height < 30) { Invalidate(); return; }
            zoom = Math.Min(1f * Math.Max(1, Width - 20) / img.Width, 1f * Math.Max(1, Height - 20) / img.Height);
            if (zoom > 1) zoom = (float)Math.Max(1, Math.Floor(zoom));
            pan = PointF.Empty; Invalidate();
        }
        public void Swap(Bitmap b) { img = b; Invalidate(); }
        public void Actual() { zoom = 1; pan = PointF.Empty; userZoom = true; Invalidate(); }
        protected override void OnMouseWheel(MouseEventArgs e) { userZoom = true; zoom = Math.Max(0.05f, Math.Min(32, zoom * (e.Delta > 0 ? 1.25f : 0.8f))); Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { dragging = true; drag = e.Location; Focus(); }
        protected override void OnMouseUp(MouseEventArgs e) { dragging = false; }
        protected override void OnMouseMove(MouseEventArgs e) { if (dragging) { userZoom = true; pan.X += e.X - drag.X; pan.Y += e.Y - drag.Y; drag = e.Location; Invalidate(); } }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            if (Background == "checker")
            {
                using var a = new SolidBrush(Color.FromArgb(204, 204, 204)); using var b = new SolidBrush(Color.FromArgb(255, 255, 255));
                for (int y = 0; y < Height; y += 12) for (int x = 0; x < Width; x += 12) g.FillRectangle(((x + y) / 12) % 2 == 0 ? a : b, x, y, 12, 12);
            }
            else g.Clear(Background == "dark" ? Color.FromArgb(24, 24, 24) : Color.White);
            if (img == null) return;
            g.InterpolationMode = zoom >= 2 ? System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor : System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
            float w = img.Width * zoom, h = img.Height * zoom;
            g.DrawImage(img, (Width - w) / 2 + pan.X, (Height - h) / 2 + pan.Y, w, h);
        }
        public float Zoom => zoom;
    }

    public class EditorForm : Form
    {
        protected readonly ToolStrip Bar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, Padding = new Padding(6, 2, 6, 2) };
        protected readonly StatusStrip Status = new StatusStrip();
        protected readonly ToolStripStatusLabel StatusText = new ToolStripStatusLabel { Spring = true, TextAlign = ContentAlignment.MiddleLeft };
        public EditorForm(string title, VNode node)
        {
            Text = title + " — " + node.Name + " — OpenVI";
            Icon = MainForm.AppIco; StartPosition = FormStartPosition.CenterParent; Size = new Size(1000, 700); Font = new Font("Segoe UI", 9f);
            Status.Items.Add(StatusText);
            Controls.Add(Status); Controls.Add(Bar);
            KeyPreview = true; KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Close(); };
        }
        protected ToolStripButton Btn(string text, Action a) { var b = new ToolStripButton(text); b.Click += (s, e) => Run(a); Bar.Items.Add(b); return b; }
        protected void Run(Action a) { try { a(); } catch (Exception ex) { MessageBox.Show(this, ex.Message, "OpenVI", MessageBoxButtons.OK, MessageBoxIcon.Warning); } }
        protected void SaveBytes(string suggested, string filter, Func<byte[]> make)
        {
            using var d = new SaveFileDialog { FileName = suggested, Filter = filter };
            if (d.ShowDialog(this) == DialogResult.OK) { File.WriteAllBytes(d.FileName, make()); StatusText.Text = "Guardado: " + d.FileName; }
        }
    }

    public class TextForm : EditorForm
    {
        readonly TextBox box = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Dock = DockStyle.Fill, Font = new Font("Consolas", 10f), BackColor = Color.White };
        readonly ToolStripTextBox find = new ToolStripTextBox { Width = 200 };
        public Func<byte[], Task<bool>> Saver;   // guardar en su sitio (disco o dentro del .rpf)
        bool dirty;
        /// <summary>Lleva el cursor a la línea <paramref name="line"/> (desde 0) y selecciona la primera coincidencia.</summary>
        public void GoToLine(int line, System.Text.RegularExpressions.Regex rx)
        {
            void Go()
            {
                if (box.Lines.Length == 0) return;
                line = Math.Clamp(line, 0, box.Lines.Length - 1);
                int at = box.GetFirstCharIndexFromLine(line); if (at < 0) return;
                int len = 0; var m = rx?.Match(box.Lines[line]);
                if (m != null && m.Success) { at += m.Index; len = m.Length; }
                box.Focus(); box.Select(at, len); box.ScrollToCaret();
                StatusText.Text = "Línea " + (line + 1);
            }
            if (IsHandleCreated) Go(); else Shown += (s, e) => Go();
        }

        public TextForm(VNode node, string text, string title = "Editor de texto", Func<byte[], Task<bool>> saver = null) : base(title, node)
        {
            box.Text = text.Replace("\r\n", "\n").Replace("\n", "\r\n");
            Controls.Add(box); box.BringToFront();
            Saver = saver;
            if (saver != null)
            {
                box.ReadOnly = false;
                bool crlf = text.Contains("\r\n");
                byte[] Bytes() { var t = box.Text.Replace("\r\n", "\n"); if (crlf) t = t.Replace("\n", "\r\n"); return Encoding.UTF8.GetBytes(t); }
                var save = Btn("Guardar", async () => { if (await saver(Bytes())) { dirty = false; Text = Text.TrimStart('*'); StatusText.Text = "Guardado"; } });
                save.Font = new Font(save.Font, FontStyle.Bold);
                box.TextChanged += (s, e) => { if (!dirty) { dirty = true; Text = "*" + Text; } };
                KeyDown += async (s, e) => { if (e.Control && e.KeyCode == Keys.S) { e.SuppressKeyPress = true; try { if (await saver(Bytes())) { dirty = false; Text = Text.TrimStart('*'); StatusText.Text = "Guardado"; } } catch (Exception ex) { MessageBox.Show(this, ex.Message, "OpenVI", MessageBoxButtons.OK, MessageBoxIcon.Warning); } } };
                FormClosing += (s, e) => { if (dirty && MessageBox.Show(this, "Hay cambios sin guardar. ¿Cerrar igualmente?", "OpenVI", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) e.Cancel = true; };
            }
            Btn("Guardar como…", () => SaveBytes(node.Name, "Todos los archivos|*.*", () => Encoding.UTF8.GetBytes(box.Text)));
            Btn("Copiar todo", () => Clipboard.SetText(text));
            Bar.Items.Add(new ToolStripSeparator()); Bar.Items.Add(new ToolStripLabel("Buscar")); Bar.Items.Add(find);
            find.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Next(); } };
            KeyDown += (s, e) => { if (e.Control && e.KeyCode == Keys.F) { find.Focus(); e.Handled = true; } if (e.KeyCode == Keys.F3) Next(); };
            StatusText.Text = box.Lines.Length + " líneas · " + Bin.FmtSize(text.Length);
        }
        void Next()
        {
            if (find.Text.Length == 0) return;
            int i = box.Text.IndexOf(find.Text, box.SelectionStart + box.SelectionLength, StringComparison.OrdinalIgnoreCase);
            if (i < 0) i = box.Text.IndexOf(find.Text, StringComparison.OrdinalIgnoreCase);
            if (i < 0) { StatusText.Text = "No encontrado: " + find.Text; return; }
            box.Focus(); box.Select(i, find.Text.Length); box.ScrollToCaret();
        }
        public static string Hex(byte[] b, int max = 1 << 20)
        {
            int n = Math.Min(b.Length, max); var sb = new StringBuilder();
            for (int o = 0; o < n; o += 16)
            {
                sb.Append(o.ToString("x8")).Append("  ");
                for (int i = 0; i < 16; i++) sb.Append(o + i < n ? b[o + i].ToString("x2") + " " : "   ");
                sb.Append(' ');
                for (int i = 0; i < 16 && o + i < n; i++) { byte c = b[o + i]; sb.Append(c > 31 && c < 127 ? (char)c : '.'); }
                sb.Append("\r\n");
            }
            if (b.Length > n) sb.Append("… (se muestran los primeros " + Bin.FmtSize(n) + ")\r\n");
            return sb.ToString();
        }
    }

    public class TableForm : EditorForm
    {
        // Editor de tablas de textos: GXT2 (GTA V, solo lectura) y tablas de GTA VI (editables y se guardan en el .rpf)
        readonly List<(string Hash, string Text)> rows; readonly Dictionary<string, string> edits = new();
        readonly ListView lv; readonly ToolStripTextBox filter;
        public Func<byte[], System.Threading.Tasks.Task<bool>> Saver; public byte[] Original;
        public Func<byte[], IEnumerable<(uint, string)>, byte[]> Applier = (d, e) => Core.TextTable.Apply(d, e);
        bool Editable => Saver != null && Original != null;

        public TableForm(VNode node, List<(string Hash, string Text)> rows, string title = "Editor de textos (GXT2)") : base(title, node)
        {
            this.rows = rows;
            lv = new ListView { View = View.Details, FullRowSelect = true, Dock = DockStyle.Fill, GridLines = true, VirtualMode = true, VirtualListSize = 0 };
            lv.Columns.Add("Hash", 110); lv.Columns.Add("Texto", 760);
            lv.RetrieveVirtualItem += (s, e) => { var r = view[e.ItemIndex]; var it = new ListViewItem(new[] { r.Hash, edits.TryGetValue(r.Hash, out var t) ? t : r.Text }); if (edits.ContainsKey(r.Hash)) it.ForeColor = Color.DarkOrange; e.Item = it; };
            lv.DoubleClick += (s, e) => Run(EditSelected);
            lv.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.F2) Run(EditSelected); };
            Controls.Add(lv); lv.BringToFront();
            Bar.Items.Add(new ToolStripLabel("Buscar:")); filter = new ToolStripTextBox { Width = 220 }; filter.TextChanged += (s, e) => Refill(); Bar.Items.Add(filter);
            Bar.Items.Add(new ToolStripSeparator());
            Btn("Editar…", EditSelected).ToolTipText = "Cambia el texto seleccionado (doble clic o F2)";
            Btn("Guardar", Save).ToolTipText = "Guarda la tabla en el archivo (Ctrl+S)";
            Btn("Importar TXT…", ImportTxt).ToolTipText = "Aplica un archivo «hash<TAB>texto» (como el que exporta OpenVI)";
            Btn("Exportar como TXT…", () => SaveBytes(Path.GetFileNameWithoutExtension(node.Name) + ".txt", "Texto|*.txt", () => Encoding.UTF8.GetBytes(string.Join("\r\n", rows.Select(r => r.Hash + "\t" + (edits.TryGetValue(r.Hash, out var t) ? t : r.Text).Replace("\r", "\\r").Replace("\n", "\\n"))))));
            KeyPreview = true; KeyDown += (s, e) => { if (e.Control && e.KeyCode == Keys.S) { e.SuppressKeyPress = true; Run(Save); } };
            FormClosing += (s, e) => { if (edits.Count > 0 && MessageBox.Show(this, "Hay " + edits.Count + " textos cambiados sin guardar. ¿Cerrar sin guardar?", "OpenVI", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) e.Cancel = true; };
            Shown += (s, e) => Refill();
        }

        List<(string Hash, string Text)> view = new();

        /// <summary>Selecciona la fila <paramref name="row"/> de la tabla completa (sin filtro).</summary>
        public void GoToRow(int row)
        {
            void Go()
            {
                filter.Text = ""; Refill();
                if (row < 0 || row >= view.Count) return;
                lv.SelectedIndices.Clear(); lv.SelectedIndices.Add(row); lv.EnsureVisible(row); lv.Focus();
            }
            if (IsHandleCreated) BeginInvoke((Action)Go); else Shown += (s, e) => BeginInvoke((Action)Go);
        }
        void Refill()
        {
            var q = filter.Text.Trim();
            view = q.Length == 0 ? rows : rows.Where(r => r.Hash.Contains(q, StringComparison.OrdinalIgnoreCase) || (edits.TryGetValue(r.Hash, out var t) ? t : r.Text).Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
            lv.VirtualListSize = view.Count; lv.Invalidate();
            StatusText.Text = (q.Length == 0 ? rows.Count + " textos" : view.Count + " de " + rows.Count + " textos") + (edits.Count > 0 ? " · " + edits.Count + " cambiados sin guardar" : "") + (Editable ? "" : " · solo lectura");
        }

        void EditSelected()
        {
            if (!Editable) throw new GtaException("Esta tabla solo se puede ver.");
            if (lv.SelectedIndices.Count == 0) return;
            var r = view[lv.SelectedIndices[0]]; var cur = edits.TryGetValue(r.Hash, out var t) ? t : r.Text;
            using var f = new Form { Text = "Texto " + r.Hash, Width = 640, Height = 300, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, ShowIcon = false };
            var tb = new TextBox { Multiline = true, Dock = DockStyle.Fill, Text = cur.Replace("\n", "\r\n"), ScrollBars = ScrollBars.Vertical, Font = new Font("Segoe UI", 10f) };
            var ok = new Button { Text = "Aceptar", DialogResult = DialogResult.OK, Dock = DockStyle.Bottom, Height = 32 };
            f.Controls.Add(tb); f.Controls.Add(ok); f.AcceptButton = null;
            if (f.ShowDialog(this) != DialogResult.OK) return;
            var nt = tb.Text.Replace("\r\n", "\n");
            if (nt == r.Text) edits.Remove(r.Hash); else edits[r.Hash] = nt;
            Refill();
        }

        void ImportTxt()
        {
            if (!Editable) throw new GtaException("Esta tabla solo se puede ver.");
            using var d = new OpenFileDialog { Filter = "Texto|*.txt|Todos|*.*" }; if (d.ShowDialog(this) != DialogResult.OK) return;
            var known = rows.ToDictionary(r => r.Hash, r => r.Text, StringComparer.OrdinalIgnoreCase); int n = 0, skip = 0;
            foreach (var line in File.ReadAllLines(d.FileName))
            {
                int tab = line.IndexOf('\t'); if (tab <= 0) continue;
                var h = line.Substring(0, tab).Trim(); var txt = line.Substring(tab + 1).Replace("\\n", "\n").Replace("\\r", "\r");
                if (!h.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) h = "0x" + Core.NameDb.Joaat(h).ToString("X8");
                var key = known.Keys.FirstOrDefault(k => k.Equals(h, StringComparison.OrdinalIgnoreCase));
                if (key == null) { skip++; continue; }
                if (txt == known[key]) edits.Remove(key); else { edits[key] = txt; n++; }
            }
            Refill(); MessageBox.Show(this, n + " textos cambiados" + (skip > 0 ? ", " + skip + " claves que no están en la tabla" : "") + ".\nPulsa Guardar para escribirlos.", "OpenVI");
        }

        async void Save()
        {
            if (!Editable) throw new GtaException("Esta tabla solo se puede ver.");
            if (edits.Count == 0) { StatusText.Text = "No hay cambios."; return; }
            var bytes = Applier(Original, edits.Select(e => (Convert.ToUInt32(e.Key.Substring(2), 16), e.Value)).ToList());
            Cursor = Cursors.WaitCursor;
            try
            {
                if (!await Saver(bytes)) return;
                Original = bytes;
                for (int i = 0; i < rows.Count; i++) if (edits.TryGetValue(rows[i].Hash, out var t)) rows[i] = (rows[i].Hash, t);
                int n = edits.Count; edits.Clear(); Refill(); StatusText.Text = "Guardado: " + n + " textos.";
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "OpenVI", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            finally { Cursor = Cursors.Default; }
        }
    }

    public class ImageForm : EditorForm
    {
        public ImageForm(VNode node, Bitmap bmp) : base("Visor de imágenes", node)
        {
            var c = new Canvas { Dock = DockStyle.Fill }; Controls.Add(c); c.BringToFront();
            Shown += (s, e) => c.Image = bmp;
            Btn("Ajustar", () => c.Fit()); Btn("100 %", () => c.Actual());
            StatusText.Text = bmp.Width + "×" + bmp.Height;
        }
    }
}
