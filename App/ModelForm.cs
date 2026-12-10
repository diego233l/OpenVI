using System.Threading.Tasks;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using OpenVI.Core;

namespace OpenVI
{
    // Visor 3D de modelos (rasterizador por software, sin dependencias)
    public class ModelForm : Form
    {
        ModelData model; readonly string name;
        readonly PictureBox view = new PictureBox { Dock = DockStyle.Fill, BackColor = Color.FromArgb(48, 52, 58) };
        readonly Label info = new Label { Dock = DockStyle.Bottom, Height = 22, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(6, 0, 0, 0) };
        float yaw = 0.6f, pitch = 0.35f, dist = 1, panX, panY; bool wire, upZ = true; Point last; MouseButtons drag;
        readonly float[] center = new float[3]; float radius = 1;
        readonly ToolStripComboBox pick = new ToolStripComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160 };

        readonly Dictionary<ulong, (int[] px, int w, int h)> texs = new();
        bool textured = true; readonly string gameDir;
        public Func<byte[], Task<bool>> Saver; public byte[] Original; public long Virt;   // para importar (guardar el modelo)

        public ModelForm(string title, ModelData m, string gameDir = null)
        {
            this.gameDir = gameDir;
            model = m; name = Path.GetFileNameWithoutExtension(title);
            Text = "Modelo — " + title + " — OpenVI"; Size = new Size(1000, 720); StartPosition = FormStartPosition.CenterParent; Font = new Font("Segoe UI", 9f); Icon = MainForm.AppIco;
            var bar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden };
            pick.Items.Add("Todas las piezas (" + m.Drawables.Count + ")"); for (int i = 0; i < m.Drawables.Count; i++) pick.Items.Add("Pieza " + (i + 1) + " (" + (m.Drawables[i].Sum(x => x.Idx.Length) > 0 ? m.Drawables[i].Sum(x => x.Idx.Length / 3).ToString("N0") + " triángulos" : m.Drawables[i].Sum(x => x.Pos.Length / 3).ToString("N0") + " puntos") + ")");
            pick.SelectedIndex = 0; pick.SelectedIndexChanged += (s, e) => { Fit(); Render(); };
            bar.Items.Add(pick);
            void B(string t, Action a) { var b = new ToolStripButton(t); b.Click += (s, e) => a(); bar.Items.Add(b); }
            B("Encuadrar", () => { yaw = 0.6f; pitch = 0.35f; panX = panY = 0; Fit(); Render(); });
            B("Malla", () => { wire = !wire; Render(); });
            B("Texturas", () => { textured = !textured; Render(); });
            B("Eje vertical Y/Z", () => { upZ = !upZ; Render(); });
            bar.Items.Add(new ToolStripSeparator());
            B("Exportar glTF (.glb, con texturas)…", ExportGlb);
            B("Exportar OBJ…", ExportObj);
            bar.Items.Add(new ToolStripSeparator());
            B("Importar OBJ…", ImportObj);
            Controls.Add(view); Controls.Add(info); Controls.Add(bar);
            view.MouseDown += (s, e) => { last = e.Location; drag = e.Button; };
            view.MouseUp += (s, e) => drag = MouseButtons.None;
            view.MouseMove += (s, e) =>
            {
                if (drag == MouseButtons.None) return;
                int dx = e.X - last.X, dy = e.Y - last.Y; last = e.Location;
                if (drag == MouseButtons.Left) { yaw += dx * 0.01f; pitch = Math.Clamp(pitch + dy * 0.01f, -1.55f, 1.55f); }
                else { panX += dx * radius * dist / 300f; panY -= dy * radius * dist / 300f; }
                Render();
            };
            view.MouseWheel += (s, e) => { dist *= e.Delta > 0 ? 0.87f : 1.15f; dist = Math.Clamp(dist, 0.05f, 20f); Render(); };
            view.Resize += (s, e) => Render();
            Shown += async (s, e) => { Fit(); Render(); view.Focus(); await LoadTextures(); };
            info.Text = m.Drawables.Count + " piezas · " + m.Vertices.ToString("N0") + " vértices · " + m.Triangles.ToString("N0") + " triángulos · botón izquierdo: girar · derecho: mover · rueda: zoom";
        }

        IEnumerable<Mesh> Shown2() => pick.SelectedIndex <= 0 ? model.All : model.Drawables[pick.SelectedIndex - 1];
        IEnumerable<(Mesh m, ulong? tex)> ShownTex()
        {
            for (int d = 0; d < model.Drawables.Count; d++)
            {
                if (pick.SelectedIndex > 0 && d != pick.SelectedIndex - 1) continue;
                var diff = d < model.Diffuse.Count ? model.Diffuse[d] : null;
                foreach (var m in model.Drawables[d]) yield return (m, diff != null && m.Shader < diff.Count ? diff[m.Shader] : null);
            }
        }

        async System.Threading.Tasks.Task LoadTextures()
        {
            var hashes = model.Diffuse.SelectMany(x => x).Where(h => h.HasValue).Select(h => h.Value).Distinct().ToList();
            if (hashes.Count == 0 || gameDir == null) return;
            string baseInfo = info.Text;
            if (!TexIndex.Ready(gameDir)) info.Text = "Buscando las texturas en los .ttpf del juego (solo la primera vez)…";
            int found = await System.Threading.Tasks.Task.Run(() =>
            {
                TexIndex.Build(gameDir); int n = 0;
                foreach (var h in hashes)
                {
                    var t = TexIndex.Get(h, 512); if (t == null) continue;
                    var (rgba, w, hh) = t.Value; var px = new int[w * hh];
                    for (int i = 0; i < px.Length; i++) px[i] = rgba[4 * i] << 16 | rgba[4 * i + 1] << 8 | rgba[4 * i + 2];
                    lock (texs) texs[h] = (px, w, hh); n++;
                }
                return n;
            });
            info.Text = baseInfo + " · texturas: " + found + " de " + hashes.Count;
            if (found > 0 && !IsDisposed) Render();
        }

        void Fit()
        {
            float[] mn = { float.MaxValue, float.MaxValue, float.MaxValue }, mx = { float.MinValue, float.MinValue, float.MinValue };
            foreach (var m in Shown2()) for (int i = 0; i < m.Pos.Length; i += 3) for (int k = 0; k < 3; k++) { float v = m.Pos[i + k]; if (float.IsFinite(v)) { mn[k] = Math.Min(mn[k], v); mx[k] = Math.Max(mx[k], v); } }
            if (mn[0] > mx[0]) return;
            for (int k = 0; k < 3; k++) center[k] = (mn[k] + mx[k]) / 2;
            radius = Math.Max(1e-3f, MathF.Sqrt((mx[0] - mn[0]) * (mx[0] - mn[0]) + (mx[1] - mn[1]) * (mx[1] - mn[1]) + (mx[2] - mn[2]) * (mx[2] - mn[2])) / 2);
            dist = 1; panX = panY = 0;
        }

        void Render()
        {
            int W = Math.Max(1, view.ClientSize.Width), H = Math.Max(1, view.ClientSize.Height);
            var px = new int[W * H]; var zb = new float[W * H];
            int bg0 = unchecked((int)0xFF30343A), bg1 = unchecked((int)0xFF1E2024);
            for (int y = 0; y < H; y++) { int c = Lerp(bg0, bg1, y / (float)H); for (int x = 0; x < W; x++) px[y * W + x] = c; }
            Array.Fill(zb, float.MaxValue);
            float cy = MathF.Cos(yaw), sy = MathF.Sin(yaw), cp = MathF.Cos(pitch), sp = MathF.Sin(pitch);
            float camD = radius * 2.6f * dist, f = Math.Min(W, H) * 0.9f;
            // luz fija respecto a la cámara
            float lx = -0.4f, ly = 0.5f, lz = -0.75f; float ll = MathF.Sqrt(lx * lx + ly * ly + lz * lz); lx /= ll; ly /= ll; lz /= ll;
            int colIdx = 0;
            foreach (var (m, texHash) in ShownTex())
            {
                (int[] px, int w, int h) tx = default; bool hasTex = false;
                if (textured && texHash.HasValue && m.Uv != null) lock (texs) hasTex = texs.TryGetValue(texHash.Value, out tx);
                int n = m.Pos.Length / 3; var sx = new float[n]; var syy = new float[n]; var sz = new float[n]; var cx3 = new float[n * 3];
                for (int i = 0; i < n; i++)
                {
                    float x = m.Pos[3 * i] - center[0], y = m.Pos[3 * i + 1] - center[1], z = m.Pos[3 * i + 2] - center[2];
                    if (upZ) { float t = y; y = z; z = -t; }
                    float x1 = cy * x + sy * z, z1 = -sy * x + cy * z;
                    float y2 = cp * y - sp * z1, z2 = sp * y + cp * z1;
                    x1 += panX; y2 += panY; float zc = z2 + camD;
                    cx3[3 * i] = x1; cx3[3 * i + 1] = y2; cx3[3 * i + 2] = zc;
                    sz[i] = zc; sx[i] = W / 2f + x1 / Math.Max(zc, 1e-4f) * f; syy[i] = H / 2f - y2 / Math.Max(zc, 1e-4f) * f;
                }
                var baseCol = Palette(colIdx++);
                if (m.Idx.Length == 0)   // nube de puntos (.zvert): un punto de 2×2 por vértice
                    for (int i = 0; i < n; i++)
                    {
                        if (sz[i] <= radius * 0.01f) continue; int x0 = (int)sx[i], y0 = (int)syy[i];
                        for (int dy = 0; dy < 2; dy++) for (int dx = 0; dx < 2; dx++)
                        {
                            int x = x0 + dx, y = y0 + dy; if (x < 0 || y < 0 || x >= W || y >= H) continue; int k = y * W + x;
                            if (sz[i] < zb[k]) { zb[k] = sz[i]; px[k] = unchecked((int)0xFF000000) | baseCol; }
                        }
                    }
                for (int t = 0; t + 2 < m.Idx.Length; t += 3)
                {
                    int a = m.Idx[t], b = m.Idx[t + 1], c = m.Idx[t + 2];
                    if (a >= n || b >= n || c >= n) continue;
                    if (sz[a] <= radius * 0.01f || sz[b] <= radius * 0.01f || sz[c] <= radius * 0.01f) continue;
                    float ux = cx3[3 * b] - cx3[3 * a], uy = cx3[3 * b + 1] - cx3[3 * a + 1], uz = cx3[3 * b + 2] - cx3[3 * a + 2];
                    float vx = cx3[3 * c] - cx3[3 * a], vy = cx3[3 * c + 1] - cx3[3 * a + 1], vz = cx3[3 * c + 2] - cx3[3 * a + 2];
                    float nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx; float nl = MathF.Sqrt(nx * nx + ny * ny + nz * nz); if (nl < 1e-12f) continue;
                    nx /= nl; ny /= nl; nz /= nl;
                    // a dos caras: orientar la normal hacia la cámara
                    float vdx = cx3[3 * a], vdy = cx3[3 * a + 1], vdz = cx3[3 * a + 2]; if (nx * vdx + ny * vdy + nz * vdz > 0) { nx = -nx; ny = -ny; nz = -nz; }
                    float lam = Math.Max(0, nx * lx + ny * ly + nz * lz) * 0.75f + 0.25f;
                    if (hasTex)
                        TriTex(px, zb, W, H, sx[a], syy[a], sz[a], sx[b], syy[b], sz[b], sx[c], syy[c], sz[c],
                            m.Uv[2 * a], m.Uv[2 * a + 1], m.Uv[2 * b], m.Uv[2 * b + 1], m.Uv[2 * c], m.Uv[2 * c + 1], tx, lam);
                    else Tri(px, zb, W, H, sx[a], syy[a], sz[a], sx[b], syy[b], sz[b], sx[c], syy[c], sz[c], Shade(baseCol, lam));
                    if (wire) { int wc = unchecked((int)0xFF101010); Line(px, W, H, sx[a], syy[a], sx[b], syy[b], wc); Line(px, W, H, sx[b], syy[b], sx[c], syy[c], wc); Line(px, W, H, sx[c], syy[c], sx[a], syy[a], wc); }
                }
            }
            var bmp = new Bitmap(W, H, PixelFormat.Format32bppArgb);
            var bd = bmp.LockBits(new Rectangle(0, 0, W, H), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            for (int y = 0; y < H; y++) Marshal.Copy(px, y * W, bd.Scan0 + y * bd.Stride, W);
            bmp.UnlockBits(bd);
            var old = view.Image; view.Image = bmp; old?.Dispose();
        }

        static int Palette(int i)
        {
            int[] p = { 0xC9B79C, 0x9FB4C7, 0xB7C99F, 0xC79FB4, 0xA9A9C9, 0xC9C29F, 0x9FC9C2, 0xC9A99F };
            return p[i % p.Length];
        }
        static int Shade(int rgb, float k) { int r = (int)(((rgb >> 16) & 255) * k), g = (int)(((rgb >> 8) & 255) * k), b = (int)((rgb & 255) * k); return unchecked((int)0xFF000000) | r << 16 | g << 8 | b; }
        static int Lerp(int a, int b, float t) { int R(int c, int s) => (c >> s) & 255; int r = (int)(R(a, 16) + (R(b, 16) - R(a, 16)) * t), g = (int)(R(a, 8) + (R(b, 8) - R(a, 8)) * t), bl = (int)(R(a, 0) + (R(b, 0) - R(a, 0)) * t); return unchecked((int)0xFF000000) | r << 16 | g << 8 | bl; }

        static void Tri(int[] px, float[] zb, int W, int H, float x0, float y0, float z0, float x1, float y1, float z1, float x2, float y2, float z2, int col)
        {
            int minX = Math.Max(0, (int)MathF.Floor(Math.Min(x0, Math.Min(x1, x2)))), maxX = Math.Min(W - 1, (int)MathF.Ceiling(Math.Max(x0, Math.Max(x1, x2))));
            int minY = Math.Max(0, (int)MathF.Floor(Math.Min(y0, Math.Min(y1, y2)))), maxY = Math.Min(H - 1, (int)MathF.Ceiling(Math.Max(y0, Math.Max(y1, y2))));
            if (minX > maxX || minY > maxY) return;
            float area = (x1 - x0) * (y2 - y0) - (x2 - x0) * (y1 - y0); if (MathF.Abs(area) < 1e-6f) return;
            float ia = 1 / area;
            for (int y = minY; y <= maxY; y++)
            {
                float py = y + 0.5f;
                for (int x = minX; x <= maxX; x++)
                {
                    float pxf = x + 0.5f;
                    float w0 = ((x1 - pxf) * (y2 - py) - (x2 - pxf) * (y1 - py)) * ia, w1 = ((x2 - pxf) * (y0 - py) - (x0 - pxf) * (y2 - py)) * ia, w2 = 1 - w0 - w1;
                    if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                    float z = w0 * z0 + w1 * z1 + w2 * z2; int i = y * W + x;
                    if (z < zb[i]) { zb[i] = z; px[i] = col; }
                }
            }
        }
        static void TriTex(int[] px, float[] zb, int W, int H, float x0, float y0, float z0, float x1, float y1, float z1, float x2, float y2, float z2,
            float u0, float v0, float u1, float v1, float u2, float v2, (int[] px, int w, int h) t, float lam)
        {
            int minX = Math.Max(0, (int)MathF.Floor(Math.Min(x0, Math.Min(x1, x2)))), maxX = Math.Min(W - 1, (int)MathF.Ceiling(Math.Max(x0, Math.Max(x1, x2))));
            int minY = Math.Max(0, (int)MathF.Floor(Math.Min(y0, Math.Min(y1, y2)))), maxY = Math.Min(H - 1, (int)MathF.Ceiling(Math.Max(y0, Math.Max(y1, y2))));
            if (minX > maxX || minY > maxY) return;
            float area = (x1 - x0) * (y2 - y0) - (x2 - x0) * (y1 - y0); if (MathF.Abs(area) < 1e-6f) return;
            float ia = 1 / area, q0 = 1 / z0, q1 = 1 / z1, q2 = 1 / z2;
            int k = (int)(lam * 256);
            for (int y = minY; y <= maxY; y++)
            {
                float py = y + 0.5f;
                for (int x = minX; x <= maxX; x++)
                {
                    float pxf = x + 0.5f;
                    float w0 = ((x1 - pxf) * (y2 - py) - (x2 - pxf) * (y1 - py)) * ia, w1 = ((x2 - pxf) * (y0 - py) - (x0 - pxf) * (y2 - py)) * ia, w2 = 1 - w0 - w1;
                    if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                    float z = w0 * z0 + w1 * z1 + w2 * z2; int i = y * W + x;
                    if (z >= zb[i]) continue;
                    float q = w0 * q0 + w1 * q1 + w2 * q2, uu = (w0 * u0 * q0 + w1 * u1 * q1 + w2 * u2 * q2) / q, vv = (w0 * v0 * q0 + w1 * v1 * q1 + w2 * v2 * q2) / q;
                    int tx = (int)MathF.Floor((uu - MathF.Floor(uu)) * t.w), ty = (int)MathF.Floor((vv - MathF.Floor(vv)) * t.h);
                    tx = Math.Clamp(tx, 0, t.w - 1); ty = Math.Clamp(ty, 0, t.h - 1);
                    int c = t.px[ty * t.w + tx];
                    int r = ((c >> 16) & 255) * k >> 8, g = ((c >> 8) & 255) * k >> 8, b = (c & 255) * k >> 8;
                    zb[i] = z; px[i] = unchecked((int)0xFF000000) | r << 16 | g << 8 | b;
                }
            }
        }

        static void Line(int[] px, int W, int H, float x0, float y0, float x1, float y1, int col)
        {
            int n = (int)Math.Min(4000, Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0))) + 1;
            for (int i = 0; i <= n; i++) { int x = (int)(x0 + (x1 - x0) * i / n), y = (int)(y0 + (y1 - y0) * i / n); if (x >= 0 && y >= 0 && x < W && y < H) px[y * W + x] = col; }
        }

        void ExportGlb()
        {
            using var d = new SaveFileDialog { FileName = name + ".glb", Filter = "glTF binario|*.glb" };
            if (d.ShowDialog(this) != DialogResult.OK) return;
            var bin = new MemoryStream(); var views = new List<object>(); var acc = new List<object>(); var meshes = new List<object>(); var nodes = new List<object>();
            var mats = new List<object>(); var texList = new List<object>(); var images = new List<object>(); var imgOf = new Dictionary<ulong, int?>();
            int View(byte[] b, int? target) { while (bin.Length % 4 != 0) bin.WriteByte(0); var v = new Dictionary<string, object> { ["buffer"] = 0, ["byteOffset"] = (int)bin.Length, ["byteLength"] = b.Length }; if (target != null) v["target"] = target; bin.Write(b); views.Add(v); return views.Count - 1; }
            for (int di = 0; di < model.Drawables.Count; di++)
            {
                var diff = di < model.Diffuse.Count ? model.Diffuse[di] : new List<ulong?>(); int matBase = mats.Count;
                for (int si = 0; si < diff.Count; si++)
                {
                    var pbr = new Dictionary<string, object> { ["metallicFactor"] = 0.0, ["roughnessFactor"] = 0.8 };
                    if (diff[si] is ulong h)
                    {
                        if (!imgOf.TryGetValue(h, out var ii))
                        {
                            ii = null; (int[] px, int w, int hh) t; bool ok; lock (texs) ok = texs.TryGetValue(h, out t);
                            if (ok)
                            {
                                using var bmp = new Bitmap(t.w, t.hh, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                                var bd = bmp.LockBits(new Rectangle(0, 0, t.w, t.hh), System.Drawing.Imaging.ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                                var row = new int[t.w]; for (int y = 0; y < t.hh; y++) { for (int x = 0; x < t.w; x++) row[x] = unchecked((int)0xFF000000) | t.px[y * t.w + x]; Marshal.Copy(row, 0, bd.Scan0 + y * bd.Stride, t.w); }
                                bmp.UnlockBits(bd); var ms = new MemoryStream(); bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                                images.Add(new Dictionary<string, object> { ["name"] = h.ToString("x16"), ["bufferView"] = View(ms.ToArray(), null), ["mimeType"] = "image/png" }); ii = images.Count - 1;
                            }
                            imgOf[h] = ii;
                        }
                        if (ii is int img) { texList.Add(new Dictionary<string, object> { ["source"] = img, ["sampler"] = 0 }); pbr["baseColorTexture"] = new Dictionary<string, object> { ["index"] = texList.Count - 1 }; }
                    }
                    mats.Add(new Dictionary<string, object> { ["name"] = "pieza" + di + "_shader" + si, ["doubleSided"] = true, ["pbrMetallicRoughness"] = pbr });
                }
                var prims = new List<object>();
                foreach (var m in model.Drawables[di])
                {
                    int n = m.Pos.Length / 3; if (n == 0) continue;
                    var pos = new float[3 * n]; float[] lo = { float.MaxValue, float.MaxValue, float.MaxValue }, hi = { float.MinValue, float.MinValue, float.MinValue };
                    for (int i = 0; i < n; i++) { pos[3 * i] = m.Pos[3 * i]; pos[3 * i + 1] = m.Pos[3 * i + 2]; pos[3 * i + 2] = -m.Pos[3 * i + 1]; for (int k = 0; k < 3; k++) { lo[k] = Math.Min(lo[k], pos[3 * i + k]); hi[k] = Math.Max(hi[k], pos[3 * i + k]); } }
                    byte[] F(float[] a) { var b = new byte[a.Length * 4]; Buffer.BlockCopy(a, 0, b, 0, b.Length); return b; }
                    acc.Add(new Dictionary<string, object> { ["bufferView"] = View(F(pos), 34962), ["componentType"] = 5126, ["count"] = n, ["type"] = "VEC3", ["min"] = lo, ["max"] = hi });
                    var attrs = new Dictionary<string, object> { ["POSITION"] = acc.Count - 1 };
                    if (m.Uv != null) { acc.Add(new Dictionary<string, object> { ["bufferView"] = View(F(m.Uv), 34962), ["componentType"] = 5126, ["count"] = n, ["type"] = "VEC2" }); attrs["TEXCOORD_0"] = acc.Count - 1; }
                    var prim = new Dictionary<string, object> { ["attributes"] = attrs };
                    if (m.Idx.Length > 0)
                    {
                        var ib = new byte[m.Idx.Length * 4]; Buffer.BlockCopy(m.Idx, 0, ib, 0, ib.Length);
                        acc.Add(new Dictionary<string, object> { ["bufferView"] = View(ib, 34963), ["componentType"] = 5125, ["count"] = m.Idx.Length, ["type"] = "SCALAR" });
                        prim["indices"] = acc.Count - 1;
                    }
                    else prim["mode"] = 0;   // puntos
                    if (m.Shader >= 0 && m.Shader < diff.Count) prim["material"] = matBase + m.Shader;
                    prims.Add(prim);
                }
                if (prims.Count == 0) continue;
                meshes.Add(new Dictionary<string, object> { ["name"] = name + "_" + di, ["primitives"] = prims });
                nodes.Add(new Dictionary<string, object> { ["name"] = name + "_" + di, ["mesh"] = meshes.Count - 1 });
            }
            while (bin.Length % 4 != 0) bin.WriteByte(0);
            var doc = new Dictionary<string, object>
            {
                ["asset"] = new Dictionary<string, object> { ["version"] = "2.0", ["generator"] = "OpenVI" }, ["scene"] = 0,
                ["scenes"] = new[] { new Dictionary<string, object> { ["nodes"] = Enumerable.Range(0, nodes.Count).ToArray() } },
                ["nodes"] = nodes, ["meshes"] = meshes, ["accessors"] = acc, ["bufferViews"] = views, ["buffers"] = new[] { new Dictionary<string, object> { ["byteLength"] = (int)bin.Length } }
            };
            if (mats.Count > 0) doc["materials"] = mats;
            if (images.Count > 0) { doc["images"] = images; doc["textures"] = texList; doc["samplers"] = new[] { new Dictionary<string, object> { ["wrapS"] = 10497, ["wrapT"] = 10497 } }; }
            var json = System.Text.Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(doc));
            int jl = (json.Length + 3) / 4 * 4; var bl = (int)bin.Length;
            using var f = File.Create(d.FileName); var w = new BinaryWriter(f);
            w.Write(0x46546C67u); w.Write(2u); w.Write((uint)(12 + 8 + jl + 8 + bl));
            w.Write((uint)jl); w.Write(0x4E4F534Au); w.Write(json); for (int i = json.Length; i < jl; i++) w.Write((byte)0x20);
            w.Write((uint)bl); w.Write(0x004E4942u); w.Write(bin.ToArray());
            info.Text = "Guardado: " + d.FileName + (images.Count > 0 ? " (" + images.Count + " texturas)" : "");
        }

        // Importar un OBJ exportado por OpenVI y editado (mover, escalar o deformar vértices, cambiar UV)
        async void ImportObj()
        {
            try
            {
                if (Saver == null || Original == null || Virt <= 0 || model.All.Any(m => m.Idx.Length == 0))
                    throw new GtaException("Este modelo no se puede guardar desde aquí (solo modelos .zdr, .zft y .zdd de GTA VI abiertos desde el juego o desde una carpeta).");
                using var d = new OpenFileDialog { Filter = "Wavefront OBJ|*.obj", Title = "OBJ editado de " + name };
                if (d.ShowDialog(this) != DialogResult.OK) return;
                var text = File.ReadAllText(d.FileName); var warn = new List<string>();
                Cursor = Cursors.WaitCursor; info.Text = "Importando…";
                var (bytes, edited) = await Task.Run(() => { var e = Model.ReadObj(text, model); return (Model.WriteVertices(Original, Virt, e, warn), e); });
                Cursor = Cursors.Default;
                if (MessageBox.Show(this, "Se cambiarán las posiciones" + (edited.All.Any(m => m.Uv != null) ? " y las coordenadas UV" : "") + " de los vértices de «" + name + "».\n\n" +
                    "Se pueden mover, escalar o deformar vértices, pero no añadir ni quitar: la malla tiene que tener los mismos vértices que la exportada." +
                    (warn.Count > 0 ? "\n\nAvisos:\n• " + string.Join("\n• ", warn) : "") + "\n\n¿Guardar?", "Importar OBJ", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) { info.Text = ""; return; }
                if (!await Saver(bytes)) { info.Text = "No se guardó."; return; }
                Original = bytes; model = Model.Read(bytes, Virt); Fit(); Render();
                info.Text = "Modelo importado y guardado.";
            }
            catch (GtaException ex) { Cursor = Cursors.Default; MessageBox.Show(this, ex.Message, "Importar OBJ", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        void ExportObj()
        {
            using var d = new SaveFileDialog { FileName = name + ".obj", Filter = "Wavefront OBJ|*.obj" };
            if (d.ShowDialog(this) != DialogResult.OK) return;
            File.WriteAllText(d.FileName, model.ToObj(name)); info.Text = "Guardado: " + d.FileName;
        }
    }
}
