using System.Drawing;
using System.Windows.Forms;
using OpenVI.Core;

namespace OpenVI
{
    // Generador de hashes (como el de OpenIV): joaat y el hash de 64 bits de rutas de GTA VI, y búsqueda inversa
    public class HashTool : Form
    {
        public HashTool()
        {
            Text = "Generador de hashes — OpenVI"; Size = new Size(640, 300); StartPosition = FormStartPosition.CenterParent; Font = new Font("Segoe UI", 9f); Icon = MainForm.AppIco;
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            var input = new TextBox { Left = 12, Top = 30, Width = 600, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top };
            var outp = new TextBox { Left = 12, Top = 66, Width = 600, Height = 180, Multiline = true, ReadOnly = true, Font = new Font("Consolas", 10f), Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top | AnchorStyles.Bottom, BackColor = Color.White };
            Controls.Add(new Label { Left = 12, Top = 8, AutoSize = true, Text = "Texto (nombre o ruta) o hash (0x…) para buscar su nombre:" });
            Controls.Add(input); Controls.Add(outp);
            input.TextChanged += (s, e) =>
            {
                var t = input.Text.Trim(); if (t == "") { outp.Text = ""; return; }
                var sb = new System.Text.StringBuilder();
                if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && ulong.TryParse(t[2..], System.Globalization.NumberStyles.HexNumber, null, out var h))
                {
                    var n64 = NameDb.Path64(h); var n32 = h <= uint.MaxValue ? NameDb.Parser((uint)h) : null;
                    sb.AppendLine("Nombre (hash de ruta de 64 bits): " + (string.IsNullOrEmpty(n64) ? "desconocido" : n64));
                    if (h <= uint.MaxValue) sb.AppendLine("Nombre (joaat):                   " + (string.IsNullOrEmpty(n32) ? "desconocido" : n32));
                }
                else
                {
                    var lower = t.Replace('\\', '/').ToLowerInvariant(); int dot = lower.LastIndexOf('.'); var stem = dot > lower.LastIndexOf('/') ? lower[..dot] : lower;
                    uint j = NameDb.Joaat(t); ulong m = NameDb.Murmur(lower), ms = NameDb.Murmur(stem);
                    sb.AppendLine("joaat (minúsculas):   0x" + j.ToString("X8") + "   (" + j + ", con signo " + unchecked((int)j) + ")");
                    sb.AppendLine("joaat (exacto):       0x" + NameDb.JoaatExact(t).ToString("X8"));
                    sb.AppendLine("Ruta GTA VI (64 bits): 0x" + m.ToString("x16"));
                    if (stem != lower) sb.AppendLine("Ruta sin extensión:    0x" + ms.ToString("x16") + "   (la que usan los .rpf de GTA VI)");
                }
                outp.Text = sb.ToString();
            };
            Shown += (s, e) => input.Focus();
        }
    }
}
