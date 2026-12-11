namespace OpenVI.Core
{
    // Texto buscable de un archivo, como lo muestra OpenVI al abrirlo: texto tal cual, datos PSIN/PSO como XML,
    // tablas de textos y GXT2 como «hash  texto». null para lo que no es texto (modelos, texturas, audio...).
    public static class ContentText
    {
        static readonly HashSet<string> Binary = new(StringComparer.OrdinalIgnoreCase)
        {
            "awc", "bk2", "bik", "ttpf", "ztd", "zdr", "zft", "zdd", "zbn", "zbd", "zbdr", "zbdd", "zbft", "zvert", "zpd",
            "dds", "png", "jpg", "jpeg", "bmp", "exe", "dll", "asi", "rpf", "ytd", "ydr", "ydd", "yft", "ybn", "ycd", "ywr", "ynv",
            "pdb", "xvd", "viper", "off", "pri", "ico", "ttf", "otf", "zip", "7z", "gz",
        };
        public const long MaxSize = 48L << 20;

        /// <summary>¿Merece la pena leer el archivo para buscar texto en él?</summary>
        public static bool Candidate(VNode n) => !n.IsDir && !n.IsArchive && n.Size <= MaxSize && !Binary.Contains(n.Ext);

        public static string Get(VNode n, byte[] b, Func<uint, string> names, Func<ulong, string> names64)
        {
            if (b == null || b.Length == 0) return null;
            if (b.Length >= 4 && b[0] == 'P' && b[1] == 'S' && b[2] == 'I' && b[3] == 'N')
            {
                try { var x = PsoEdit.ToXml(b, names, names64); if (x != null) return x; } catch (Exception) { }
                try { return VV.Rbf.ToXml(VV.Pso.Parse(b, names, names64)); } catch (Exception) { return null; }
            }
            if (b.Length >= 4 && b[0] == 'R' && b[1] == 'B' && b[2] == 'F' && b[3] == '0') { try { return VV.Rbf.ToXml(VV.Rbf.Parse(b)); } catch (Exception) { return null; } }
            if (TextTable.IsTable(b)) { var rows = TextTable.Entries(b); if (rows != null) return string.Join("\n", rows.Select(r => r.Hash + "  " + r.Text.Replace("\n", " "))); }
            if (n.Virt > 0 && PsoEdit.IsResourcePso(b)) { try { return PsoEdit.ToXml(b, names, names64, n.Virt); } catch (Exception) { return null; } }
            var gx = Gxt2.Parse(b); if (gx != null) return string.Join("\n", gx.Select(r => r.Hash + "  " + r.Text.Replace("\n", " ")));
            if (n.Virt > 0) return null;
            if (Bin.LooksText(b)) return Encoding.UTF8.GetString(b).Replace("\r\n", "\n");
            return null;
        }
    }
}
