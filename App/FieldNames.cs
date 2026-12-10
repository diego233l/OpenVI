using System.Threading.Tasks;
using System.Windows.Forms;
using OpenVI.Core;

namespace OpenVI
{
    // Nombres de estructuras y campos de los datos PSO/PSIN (.zmt...): el juego guarda solo sus hashes (joaat).
    // Se sacan del ejecutable y de los .xml / .meta de common.rpf, y se pueden cargar listas de nombres.
    public partial class MainForm
    {
        static string FieldsGamePath => Path.Combine(DataDir, "nombres_campos_juego.txt");
        static string FieldsUserPath => Path.Combine(DataDir, "nombres_campos.txt");
        Task fieldsTask;

        static void LoadFieldFiles()
        {
            foreach (var f in new[] { FieldsGamePath, FieldsUserPath })
                try { if (File.Exists(f)) using (var r = new StreamReader(f)) NameDb.LoadFields(r); } catch (Exception) { }
        }

        // Saca los nombres del juego una vez (se guardan en %APPDATA%\OpenVI) o cuando se pide otra vez
        void HarvestFieldNames(bool force)
        {
            if (fieldsTask != null && !fieldsTask.IsCompleted) return;
            var gd = GameDir; if (gd == null) { if (force) Error("Elige primero la carpeta del juego (Archivo → Elegir la carpeta del juego)."); return; }
            if (!force && File.Exists(FieldsGamePath)) return;
            if (force) sSel.Text = "Sacando nombres de campos del juego…";
            fieldsTask = Task.Run(() =>
            {
                var names = new HashSet<string>(StringComparer.Ordinal);
                try
                {
                    var exe = Directory.EnumerateFiles(gd, "*.exe").FirstOrDefault(f => Path.GetFileName(f).StartsWith("game_", StringComparison.OrdinalIgnoreCase));
                    if (exe != null) foreach (var t in NameDb.BinaryTokens(File.ReadAllBytes(exe))) names.Add(t);
                }
                catch (Exception e) { Program.Log(e); }
                try
                {
                    var common = Path.Combine(gd, "common.rpf");
                    if (Rpf9.Keys != null && File.Exists(common))
                    {
                        using var src = new FileSource(common);
                        var st = new Stack<VNode>(Rpf9.Parse(src, "common.rpf"));
                        while (st.Count > 0)
                        {
                            var n = st.Pop(); if (n.IsDir) { foreach (var c in n.Children) st.Push(c); continue; }
                            if (n.Ext is not ("xml" or "meta" or "dat" or "txt") || n.Size > (8 << 20)) continue;
                            try { foreach (var t in NameDb.XmlTokens(Encoding.UTF8.GetString(n.GetBytes()))) names.Add(t); } catch (Exception) { }
                        }
                    }
                }
                catch (Exception e) { Program.Log(e); }
                int before = NameDb.FieldCount;
                foreach (var t in names) NameDb.AddField(t);
                try { Directory.CreateDirectory(DataDir); File.WriteAllLines(FieldsGamePath, new[] { "# Nombres sacados del juego por OpenVI (ejecutable y .xml/.meta de common.rpf)" }.Concat(names.OrderBy(x => x, StringComparer.Ordinal))); } catch (Exception) { }
                return NameDb.FieldCount - before;
            }).ContinueWith(t =>
            {
                if (IsDisposed) return;
                BeginInvoke((Action)(() => { if (force) sSel.Text = (t.IsCompletedSuccessfully ? t.Result.ToString("N0") : "0") + " nombres de campos nuevos. Vuelve a abrir los archivos de datos para verlos."; }));
            });
        }

        void LoadFieldNamesDialog()
        {
            using var d = new OpenFileDialog { Title = "Lista de nombres de campos PSO (un nombre por línea, o «0xHASH nombre»)", Filter = "Listas|*.txt;*.tsv;*.csv|Todos los archivos|*.*" };
            if (d.ShowDialog(this) != DialogResult.OK) return;
            var text = File.ReadAllText(d.FileName);
            int n = NameDb.LoadFields(new StringReader(text));
            try { Directory.CreateDirectory(DataDir); File.AppendAllText(FieldsUserPath, text + "\n"); } catch (Exception) { }
            sSel.Text = n.ToString("N0") + " nombres de campos nuevos. Vuelve a abrir los archivos de datos para verlos.";
        }
    }
}
