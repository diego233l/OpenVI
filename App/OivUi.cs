using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenVI.Core;

namespace OpenVI
{
    public partial class MainForm
    {
        async void InstallOiv()
        {
            var gd = GameDir ?? throw new GtaException("Elige primero la carpeta del juego (Archivo → Elegir la carpeta del juego).");
            using var d = new OpenFileDialog { Title = "Instalar paquete .oiv", Filter = "Paquetes de OpenIV|*.oiv|Todos los archivos|*.*" };
            if (d.ShowDialog(this) != DialogResult.OK) return;
            using var pkg = new PkgHolder(OivPackage.Open(d.FileName));
            var p = pkg.P;
            string msg = (p.Name != "" ? p.Name : Path.GetFileName(d.FileName)) + (p.Version != "" ? "  (versión " + p.Version + ")" : "") +
                (p.Author != "" ? "\nAutor: " + p.Author : "") + (p.Description != "" ? "\n\n" + p.Description : "") +
                "\n\n" + p.CountFiles() + " operaciones." +
                (p.Target != "" && !p.Target.Contains("VI", StringComparison.OrdinalIgnoreCase) && !p.Target.Contains("Six", StringComparison.OrdinalIgnoreCase) ? "\n\n⚠ Este paquete es para «" + p.Target + "» (GTA V). Sus .rpf no son de GTA VI y fallará." : "") +
                (p.Unsupported.Count > 0 ? "\n\nNo se aplicarán (todavía no soportado): " + string.Join(", ", p.Unsupported.Take(5)) + (p.Unsupported.Count > 5 ? "…" : "") : "") +
                "\n\nLos archivos originales no se tocan: todo se instala en la carpeta de mods." +
                "\n\nSi el paquete trae plugins (.asi o .dll), se ejecutarán con el juego: instala solo paquetes de fuentes de confianza.\n\n¿Instalar?";
            if (MessageBox.Show(this, msg, "Instalar paquete .oiv", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            var larp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Larp");
            (string, string) Resolve(string rel)
            {
                var original = Path.Combine(gd, rel); var write = EditTarget(VNode.Loose(original), out bool inPlace);
                return (File.Exists(write) ? write : original, write);
            }
            string Loose(string rel)
            {
                var ext = Path.GetExtension(rel).ToLowerInvariant();
                if ((ext == ".asi" || ext == ".dll") && Directory.Exists(Path.Combine(larp, "vicehook"))) return Path.Combine(larp, "vicehook", Path.GetFileName(rel));
                return Path.Combine(gd, "mods", rel);
            }
            Busy("Instalando " + p.Name + "…"); Cursor = Cursors.WaitCursor; List<string> log;
            try { log = await Task.Run(() => p.Install(gd, Resolve, Loose, s => BeginInvoke((Action)(() => sSel.Text = "Instalando: " + s)))); }
            finally { Idle(); Cursor = Cursors.Default; }
            ReloadDisk(null);
            new TextForm(new VNode { Name = Path.GetFileName(d.FileName) }, "Paquete instalado.\r\n\r\n" + string.Join("\r\n", log), "Instalación de paquete").Show(this);
        }

        sealed class PkgHolder : IDisposable { public OivPackage P; public PkgHolder(OivPackage p) { P = p; } public void Dispose() => P.Zip.Dispose(); }
    }
}
