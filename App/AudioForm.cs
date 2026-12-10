using System.Drawing;
using System.Media;
using System.Threading.Tasks;
using System.Windows.Forms;
using Concentus;
using OpenVI.Core;

namespace OpenVI
{
    // Reproductor de audio .awc (Opus) al estilo del de OpenIV
    public class AudioForm : Form
    {
        List<AwcStream> streams; readonly string baseName;
        public Func<byte[], Task<bool>> Saver; public byte[] Original;   // para sustituir pistas (guardar el .awc)
        readonly ListView list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false };
        readonly Label info = new Label { Dock = DockStyle.Bottom, Height = 24, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(6, 0, 0, 0) };
        SoundPlayer player; MemoryStream playing;

        public AudioForm(string title, List<AwcStream> s)
        {
            streams = s; baseName = Path.GetFileNameWithoutExtension(title);
            Text = "Audio — " + title + " — OpenVI"; Size = new Size(720, 460); StartPosition = FormStartPosition.CenterParent; Font = new Font("Segoe UI", 9f);
            Icon = MainForm.AppIco;
            list.Columns.Add("Pista", 300); list.Columns.Add("Tipo", 90); list.Columns.Add("Canales", 70, HorizontalAlignment.Right); list.Columns.Add("Duración", 90, HorizontalAlignment.Right); list.Columns.Add("Paquetes Opus", 100, HorizontalAlignment.Right);
            foreach (var x in streams)
                list.Items.Add(new ListViewItem(new[] { x.Name, x.Kind, x.Channels == 2 ? "estéreo" : "mono", TimeSpan.FromSeconds(x.Seconds).ToString(@"m\:ss\.f"), x.Packets.Count.ToString("N0") }) { Tag = x });
            var bar = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden };
            void B(string t, Action a) { var b = new ToolStripButton(t); b.Click += async (s2, e) => { try { await Task.Yield(); a(); } catch (Exception ex) { MessageBox.Show(this, ex.Message, "OpenVI", MessageBoxButtons.OK, MessageBoxIcon.Warning); } }; bar.Items.Add(b); }
            B("▶ Reproducir", Play); B("■ Detener", Stop); bar.Items.Add(new ToolStripSeparator());
            B("Exportar WAV…", () => Export(false)); B("Exportar Ogg Opus (sin pérdida)…", () => Export(true)); bar.Items.Add(new ToolStripSeparator());
            B("Reemplazar pista…", Replace);
            list.DoubleClick += (s2, e) => Play();
            Controls.Add(list); Controls.Add(info); Controls.Add(bar);
            info.Text = streams.Count + " pistas · doble clic para escuchar";
            if (list.Items.Count > 0) list.Items[0].Selected = true;
            FormClosed += (s2, e) => Stop();
        }

        AwcStream Sel() => list.SelectedItems.Count > 0 ? (AwcStream)list.SelectedItems[0].Tag : null;

        // Sustituye la pista seleccionada por un WAV (se codifica a Opus) o un Ogg Opus, y guarda el .awc
        async void Replace()
        {
            var s = Sel(); if (s == null) return;
            if (Saver == null || Original == null) throw new GtaException("Este audio no se puede guardar desde aquí (ábrelo desde un .rpf de GTA VI o desde una carpeta).");
            if (!s.IsOpus) throw new GtaException("Esta pista es PCM: solo se pueden sustituir pistas Opus.");
            using var d = new OpenFileDialog { Filter = "Audio (WAV, Ogg Opus)|*.wav;*.opus;*.ogg|Todos|*.*", Title = "Audio nuevo para «" + s.Name + "»" };
            if (d.ShowDialog(this) != DialogResult.OK) return;
            int idx = streams.IndexOf(s); Stop(); Cursor = Cursors.WaitCursor; info.Text = "Codificando…";
            try
            {
                var file = File.ReadAllBytes(d.FileName); var orig = Original;
                var bytes = await Task.Run(() =>
                {
                    List<byte[]> pk; long smp;
                    if (file.Length > 4 && file[0] == 'O' && file[1] == 'g' && file[2] == 'g' && file[3] == 'S')
                    {
                        var (p, n, ch) = AwcImport.ReadOggOpus(file);
                        if (ch != s.Channels) throw new GtaException("El Ogg Opus tiene " + ch + " canal(es) y la pista " + s.Channels + ". Usa un WAV: se convierte solo.");
                        pk = p; smp = n;
                    }
                    else { var (pcm, ch, rate) = AwcImport.ReadWav(file); (pk, smp) = AwcImport.Encode(pcm, ch, rate, s.Channels); }
                    return AwcImport.Import(orig, new[] { (idx, pk, smp) });
                });
                info.Text = "Guardando…";
                if (!await Saver(bytes)) { info.Text = "No se guardó."; return; }
                Original = bytes; streams = Awc.Streams(bytes);
                list.BeginUpdate(); list.Items.Clear();
                foreach (var x in streams)
                    list.Items.Add(new ListViewItem(new[] { x.Name, x.Kind, x.Channels == 2 ? "estéreo" : "mono", TimeSpan.FromSeconds(x.Seconds).ToString(@"m\:ss\.f"), x.Packets.Count.ToString("N0") }) { Tag = x });
                list.EndUpdate(); if (idx < list.Items.Count) list.Items[idx].Selected = true;
                info.Text = "Pista sustituida y guardada: " + streams[idx].Name + " (" + TimeSpan.FromSeconds(streams[idx].Seconds).ToString(@"m\:ss") + ")";
            }
            catch (GtaException ex) { info.Text = ""; MessageBox.Show(this, ex.Message, "OpenVI", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            finally { Cursor = Cursors.Default; }
        }

        public static short[] Decode(AwcStream s)
        {
            if (!s.IsOpus) return s.Pcm;
            int ch = s.Channels; var dec = OpusCodecFactory.CreateDecoder(48000, ch);
            var pcm = new List<short>(); var buf = new short[5760 * ch];
            foreach (var p in s.Packets)
            {
                int n; try { n = dec.Decode(p, buf, 5760, false); } catch (Exception) { continue; }
                if (n > 0) pcm.AddRange(new ArraySegment<short>(buf, 0, n * ch));
            }
            int skip = Math.Min(pcm.Count, 312 * ch); long want = s.Samples is long sm ? sm * ch : pcm.Count - skip;
            int len = (int)Math.Max(0, Math.Min(pcm.Count - skip, want));
            return pcm.GetRange(skip, len).ToArray();
        }

        async void Play()
        {
            var s = Sel(); if (s == null) return; Stop();
            info.Text = "Decodificando " + s.Name + "…"; Cursor = Cursors.WaitCursor;
            var wav = await Task.Run(() => Awc.Wav(Decode(s), s.Channels, s.Rate));
            Cursor = Cursors.Default;
            playing = new MemoryStream(wav); player = new SoundPlayer(playing); player.Play();
            info.Text = "Reproduciendo " + s.Name + " (" + TimeSpan.FromSeconds(s.Seconds).ToString(@"m\:ss") + ")";
        }
        void Stop() { try { player?.Stop(); } catch (Exception) { } player?.Dispose(); player = null; playing?.Dispose(); playing = null; info.Text = streams.Count + " pistas"; }

        async void Export(bool ogg)
        {
            var sel = list.SelectedItems.Cast<ListViewItem>().Select(i => (AwcStream)i.Tag).ToList(); if (sel.Count == 0) sel = streams;
            string ext = ogg ? ".opus" : ".wav";
            if (sel.Count == 1)
            {
                using var d = new SaveFileDialog { FileName = MainFormSafe(baseName + "_" + sel[0].Name) + ext, Filter = ogg ? "Ogg Opus|*.opus;*.ogg" : "WAV|*.wav" };
                if (d.ShowDialog(this) != DialogResult.OK) return;
                var s = sel[0]; await Task.Run(() => File.WriteAllBytes(d.FileName, ogg ? Awc.OggOpus(s) : Awc.Wav(Decode(s), s.Channels, s.Rate)));
                info.Text = "Guardado: " + d.FileName; return;
            }
            using var fd = new FolderBrowserDialog { Description = "Carpeta para las " + sel.Count + " pistas", UseDescriptionForTitle = true };
            if (fd.ShowDialog(this) != DialogResult.OK) return;
            Cursor = Cursors.WaitCursor; int k = 0;
            foreach (var s in sel)
            {
                info.Text = "Exportando " + (++k) + " / " + sel.Count + "…";
                var p = Path.Combine(fd.SelectedPath, MainFormSafe(baseName + "_" + s.Name) + ext);
                await Task.Run(() => File.WriteAllBytes(p, ogg ? Awc.OggOpus(s) : Awc.Wav(Decode(s), s.Channels, s.Rate)));
            }
            Cursor = Cursors.Default; info.Text = sel.Count + " pistas exportadas a " + fd.SelectedPath;
        }
        static string MainFormSafe(string s) { foreach (var c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_'); return s.Replace(' ', '_').Replace("(", "").Replace(")", ""); }
    }
}
