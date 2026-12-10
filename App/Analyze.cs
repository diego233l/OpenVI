using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using OpenVI.Core;

namespace OpenVI
{
    // Decide cómo se abre cada archivo (como OpenIV: cada tipo con su visor)
    public class Opened
    {
        public string Kind;          // textures, text, table, image, hex
        public string Title = "";
        public List<TexItem> Textures;
        public string Text;
        public List<(string Hash, string Text)> Rows;
        public Bitmap Image;
        public byte[] Bytes; public bool Psin, Gxt2; public long Virt;
        public string Note = "";
        public List<AwcStream> Audio;
        public ModelData Model;
    }

    public static class Analyze
    {
        static string Head4(byte[] b) => b.Length >= 4 ? Encoding.ASCII.GetString(b, 0, 4) : "";

        public static Opened Open(VNode n, bool preview = false)
        {
            var src = n.GetSource();
            var head = src.Read(0, 64);
            string h4 = Head4(head);
            if (h4 == "RDS5")
            {
                var st = new TtpfStore(src);
                var items = st.Items(h => NameDb.Path64(h) is string p ? Path.GetFileName(p) : h.ToString("x16"));
                return new Opened { Kind = "textures", Title = "Base de datos de texturas (TTPF)", Textures = items };
            }
            if (preview && n.Size > (96L << 20)) return new Opened { Kind = "hex", Bytes = head, Note = "Archivo grande: vista previa limitada." };
            var b = n.GetBytes();
            h4 = Head4(b);
            if (b.Length >= 4 && Bin.U32(b, 0) == Rsc.MAGIC)
            {
                var r = Rsc.Parse(b);
                var tex = Rsc.FindTextures(r, n.Ext);
                if (tex.Count > 0) return new Opened { Kind = "textures", Title = n.Ext == "ytd" ? "Diccionario de texturas" : "Texturas del modelo", Textures = TextureForm.FromTextures(tex) };
                return new Opened { Kind = "hex", Title = "Recurso de GTA V", Bytes = r.Data, Note = "Recurso v" + r.Version + " · sistema " + Bin.FmtSize(r.SysSize) + " · gráficos " + Bin.FmtSize(r.GfxSize) + ". Este tipo de recurso no tiene visor; se muestran sus datos descomprimidos." };
            }
            if (n.Ext == "ztd" && n.Virt > 0)
            {
                var items = Ztd.Parse(b, n.Virt);
                return new Opened { Kind = "textures", Title = "Diccionario de texturas (GTA VI)", Textures = items };
            }
            if (h4 == "DDS ")
            {
                var t = Dds.Parse(b, Path.GetFileNameWithoutExtension(n.Name));
                if (t != null) return new Opened { Kind = "textures", Title = "Textura DDS", Textures = TextureForm.FromTextures(new List<Texture> { t }) };
            }
            if (h4 == "PSIN")
            {
                string px = null; try { px = Core.PsoEdit.ToXml(b, NameDb.Parser, NameDb.Path64); } catch (GtaException) { }
                if (px != null) return new Opened { Kind = "text", Title = "Datos PSIN (XML)", Text = px, Bytes = b, Psin = true };
                return new Opened { Kind = "text", Title = "Datos PSO (XML)", Text = Core.VV.Rbf.ToXml(Core.VV.Pso.Parse(b, NameDb.Parser, NameDb.Path64)) };
            }
            if (h4 == "RBF0")
                return new Opened { Kind = "text", Title = "Datos RBF (XML)", Text = Core.VV.Rbf.ToXml(Core.VV.Rbf.Parse(b)) };
            if (n.Virt > 0 && Core.Model.IsModelExt(n.Ext))
            {
                try { return new Opened { Kind = "model", Title = n.Ext == "zvert" ? "Visor de modelos (búferes de vértices)" : "Visor de modelos", Model = n.Ext == "zvert" ? Core.Model.ReadVertexSets(b, n.Virt) : Core.Model.Read(b, n.Virt), Bytes = b }; }
                catch (GtaException e) { return new Opened { Kind = "hex", Title = "Visor hexadecimal", Bytes = b, Note = TypeNote(n.Ext) + " " + e.Message }; }
            }
            if (n.Virt > 0 && n.Ext is "zbn" or "zbd")
            {
                try { return new Opened { Kind = "model", Title = "Visor de colisiones", Model = Core.Bounds.Read(b, n.Virt), Bytes = b }; }
                catch (GtaException e) { return new Opened { Kind = "hex", Title = "Visor hexadecimal", Bytes = b, Note = TypeNote(n.Ext) + " " + e.Message }; }
            }
            if (Awc.Is(b))
            {
                try { var st = Awc.Streams(b); if (st.Count > 0) return new Opened { Kind = "audio", Title = "Audio AWC", Audio = st, Bytes = b }; }
                catch (GtaException e) { return new Opened { Kind = "hex", Title = "Visor hexadecimal", Bytes = b, Note = "Audio AWC: " + e.Message }; }
            }
            if (TextTable.IsTable(b)) { var rows = TextTable.Entries(b); if (rows != null) return new Opened { Kind = "table", Title = "Tabla de textos (GTA VI)", Rows = rows, Bytes = b }; }
            if (n.Virt > 0 && Core.PsoEdit.IsResourcePso(b))
            {
                string rx = null; try { rx = Core.PsoEdit.ToXml(b, NameDb.Parser, NameDb.Path64, n.Virt); } catch (GtaException) { }
                if (rx != null) return new Opened { Kind = "text", Title = "Datos PSO (XML)", Text = rx, Bytes = b, Psin = true, Virt = n.Virt };
            }
            var gx = Gxt2.Parse(b); if (gx != null) return new Opened { Kind = "table", Title = "Editor de textos (GXT2)", Rows = gx, Bytes = b, Gxt2 = true };
            if (n.Ext is "png" or "jpg" or "jpeg" or "bmp" || (b.Length > 4 && b[0] == 0x89 && b[1] == (byte)'P'))
                using (var ms = new MemoryStream(b)) return new Opened { Kind = "image", Title = "Visor de imágenes", Image = new Bitmap(new Bitmap(ms)) };
            if (Bin.LooksText(b)) return new Opened { Kind = "text", Title = "Editor de texto", Text = Encoding.UTF8.GetString(b) };
            string note = "";
            if (n.Virt > 0 || (n.Ext.StartsWith("z") && n.Ext.Length > 2)) note = TypeNote(n.Ext);
            else if (h4.StartsWith("KB2") || h4.StartsWith("BIK")) note = "Vídeo Bink. Puedes exportarlo y abrirlo con RAD Video Tools.";
            return new Opened { Kind = "hex", Title = "Visor hexadecimal", Bytes = b, Note = note };
        }

        static string TypeNote(string ext) => ext switch
        {
            "zdr" => "Modelo de GTA VI (drawable).",
            "zft" => "Modelo de GTA VI (fragmento / vehículo).",
            "zdd" => "Diccionario de modelos de GTA VI.",
            "zbn" or "zbd" => "Colisiones de GTA VI.",
            "zbdr" or "zbdd" or "zbft" => "Estructura BVH para el trazado de rayos de Xbox: una copia de la geometría de un modelo ya preparada para la GPU, en un formato propio del hardware. La geometría que se ve está en el .zdr / .zdd / .zft del mismo nombre.",
            "zmf" => "Manifiesto de GTA VI.",
            "zvert" => "Búfer de vértices de GTA VI.",
            "zsc" => "Script de GTA VI.",
            "zpd" => "Diccionario de partículas de GTA VI.",
            _ => "Recurso de GTA VI (." + ext + ")."
        } + " Todavía no tiene visor propio; se muestran sus bytes y puedes exportarlo.";

        public static bool IsTextureFile(VNode n) => !n.IsDir && n.Ext is "ytd" or "dds" or "ydr" or "ydd" or "yft" or "ztd" or "ttpf";
    }
}
