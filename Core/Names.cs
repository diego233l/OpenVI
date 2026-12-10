using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;

namespace OpenVI.Core
{
    // Diccionario de nombres de GTA VI: hash -> ruta.
    // Hash de 64 bits: MurmurHash3_x64_128 (semilla 0), primeros 64 bits, de la ruta en minúsculas con '/'
    // (como lo documenta ViceViewerVI, MIT). Hash de 32 bits: joaat.
    public static class NameDb
    {
        static readonly ConcurrentDictionary<ulong, (string path, bool stripped)> by64 = new ConcurrentDictionary<ulong, (string, bool)>();
        static readonly ConcurrentDictionary<uint, (string path, bool stripped)> by32 = new ConcurrentDictionary<uint, (string, bool)>();
        public static int Count => by64.Count;
        static readonly ConcurrentDictionary<uint, string> parser = new ConcurrentDictionary<uint, string>();
        public static uint JoaatExact(string s) { uint h = 0; foreach (char ch in s) { h += (byte)ch; h += h << 10; h ^= h >> 6; } h += h << 3; h ^= h >> 11; h += h << 15; return h; }
        public static string Parser(uint h) => parser.TryGetValue(h, out var n) ? n : null;
        public static int FieldCount => parser.Count;

        static readonly Regex Ident = new Regex(@"^[A-Za-z_][A-Za-z0-9_]{1,63}$", RegexOptions.Compiled);
        /// <summary>Nombre de estructura, campo o valor de los datos PSO (se guarda por joaat en minúsculas y exacto).</summary>
        public static bool AddField(string name)
        {
            if (name == null || !Ident.IsMatch(name)) return false;
            bool a = parser.TryAdd(Joaat(name), name); bool b = parser.TryAdd(JoaatExact(name), name); return a || b;
        }

        public static void SetField(uint h, string name) => parser[h] = name;

        /// <summary>Lista de nombres de campos: un nombre por línea, o «0xHASH nombre». Devuelve cuántos son nuevos.</summary>
        public static int LoadFields(TextReader r)
        {
            int n = 0; string line;
            while ((line = r.ReadLine()) != null)
            {
                line = line.Trim(); if (line.Length == 0 || line[0] == '#') continue;
                var sp = line.Split(new[] { '\t', ' ', ',', ';', '=', ':' }, StringSplitOptions.RemoveEmptyEntries);
                var m = Regex.Match(sp[0], "^(?:0x)?([0-9a-fA-F]{8})$");
                if (m.Success && sp.Length > 1) { uint h = Convert.ToUInt32(m.Groups[1].Value, 16); if (!parser.ContainsKey(h)) n++; SetField(h, sp[1]); }
                else if (AddField(sp[0])) n++;
            }
            return n;
        }

        /// <summary>Identificadores que pueden ser nombres de datos: cadenas ASCII de un ejecutable (o de cualquier binario).</summary>
        public static IEnumerable<string> BinaryTokens(byte[] d)
        {
            int start = -1;
            for (int i = 0; i <= d.Length; i++)
            {
                bool ok = i < d.Length && (d[i] == '_' || (d[i] >= 'A' && d[i] <= 'Z') || (d[i] >= 'a' && d[i] <= 'z') || (d[i] >= '0' && d[i] <= '9' && start >= 0));
                if (ok) { if (start < 0) start = i; continue; }
                if (start >= 0) { int len = i - start; if (len >= 3 && len <= 63) yield return Encoding.ASCII.GetString(d, start, len); start = -1; }
            }
        }

        static readonly Regex XmlTok = new Regex(@"</?([A-Za-z_][\w]{1,63})|\s([A-Za-z_][\w]{1,63})\s*=\s*""|=\s*""([A-Za-z_][\w]{1,63})""", RegexOptions.Compiled);
        /// <summary>Nombres de un XML / .meta: elementos, atributos y valores de atributo que parecen identificadores (type="CFoo").</summary>
        public static IEnumerable<string> XmlTokens(string text)
        {
            foreach (Match m in XmlTok.Matches(text)) for (int g = 1; g <= 3; g++) if (m.Groups[g].Success) yield return m.Groups[g].Value;
        }
        public static string Path64(ulong h) => by64.TryGetValue(h, out var v) ? v.path : null;

        public static uint Joaat(string s)
        {
            uint h = 0;
            foreach (byte c in Encoding.UTF8.GetBytes(s.Replace('\\', '/').ToLowerInvariant())) { h += c; h += h << 10; h ^= h >> 6; }
            h += h << 3; h ^= h >> 11; h += h << 15; return h;
        }

        public static ulong Murmur(string path)
        {
            var d = Encoding.UTF8.GetBytes(path.Replace('\\', '/').ToLowerInvariant());
            const ulong c1 = 0x87c37b91114253d5, c2 = 0x4cf5ad432745937f;
            ulong h1 = 0, h2 = 0; int nb = d.Length / 16;
            for (int i = 0; i < nb; i++)
            {
                ulong k1 = BitConverter.ToUInt64(d, i * 16), k2 = BitConverter.ToUInt64(d, i * 16 + 8);
                k1 *= c1; k1 = BitOperations.RotateLeft(k1, 31); k1 *= c2; h1 ^= k1;
                h1 = BitOperations.RotateLeft(h1, 27); h1 += h2; h1 = h1 * 5 + 0x52dce729;
                k2 *= c2; k2 = BitOperations.RotateLeft(k2, 33); k2 *= c1; h2 ^= k2;
                h2 = BitOperations.RotateLeft(h2, 31); h2 += h1; h2 = h2 * 5 + 0x38495ab5;
            }
            int tl = d.Length - nb * 16, tb = nb * 16; ulong t1 = 0, t2 = 0;
            for (int i = tl - 1; i >= 8; i--) t2 = (t2 << 8) | d[tb + i];
            for (int i = Math.Min(tl, 8) - 1; i >= 0; i--) t1 = (t1 << 8) | d[tb + i];
            if (tl > 8) { t2 *= c2; t2 = BitOperations.RotateLeft(t2, 33); t2 *= c1; h2 ^= t2; }
            if (tl > 0) { t1 *= c1; t1 = BitOperations.RotateLeft(t1, 31); t1 *= c2; h1 ^= t1; }
            ulong len = (byte)d.Length; h1 ^= len; h2 ^= len; h1 += h2; h2 += h1; h1 = Fmix(h1); h2 = Fmix(h2); h1 += h2;
            return h1;
        }
        static ulong Fmix(ulong k) { k ^= k >> 33; k *= 0xff51afd7ed558ccd; k ^= k >> 33; k *= 0xc4ceb9fe1a85ec53; k ^= k >> 33; return k; }

        static void One(string hashed, bool stripped)
        {
            var v = (hashed.ToLowerInvariant(), stripped);
            by64.AddOrUpdate(Murmur(hashed), v, (k, old) => old.stripped && !stripped ? v : old);
            by32.AddOrUpdate(Joaat(hashed), v, (k, old) => old.stripped && !stripped ? v : old);
        }

        public static int Add(string path)
        {
            path = path.Trim().Replace('\\', '/').TrimStart('/');
            if (path.Length == 0 || path.Length > 255) return 0;
            path = Regex.Replace(path, "^[a-z0-9_]+:/", "", RegexOptions.IgnoreCase);
            One(path, false);
            int dot = path.LastIndexOf('.'), slash = path.LastIndexOf('/');
            if (dot > slash + 1) One(path.Substring(0, dot), true);
            return 1;
        }

        public static void AddHash32(uint h, string name) => by32[h] = (name.ToLowerInvariant(), false);

        public static bool Has64(ulong h) => by64.ContainsKey(h);
        public static bool Has32(uint h) => by32.ContainsKey(h);

        // Devuelve la ruta y si se guardó sin extensión
        public static bool TryGet(ulong? h64, uint? h32, out string path, out bool stripped)
        {
            if (h64.HasValue && by64.TryGetValue(h64.Value, out var v)) { path = v.path; stripped = v.stripped; return true; }
            if (h32.HasValue && by32.TryGetValue(h32.Value, out v)) { path = v.path; stripped = v.stripped; return true; }
            path = null; stripped = false; return false;
        }

        // Muestra las extensiones "#xx" de Rockstar con la letra de plataforma de Xbox (z)
        public static string Display(string p)
        {
            int slash = p.LastIndexOf('/'), dot = p.LastIndexOf('.');
            if (dot > slash && dot + 1 < p.Length && p[dot + 1] == '#') p = p.Substring(0, dot + 1) + "z" + p.Substring(dot + 2);
            return p;
        }

        // Formatos: "ruta<TAB>origen", "0xHASH nombre", o un nombre por línea
        public static int LoadText(TextReader r)
        {
            int n = 0; string line;
            while ((line = r.ReadLine()) != null)
            {
                if (line.Length == 0 || line[0] == '#') continue;
                if (line.StartsWith("hash\t")) continue;
                int tab = line.IndexOf('\t');
                if (tab > 0 && line.AsSpan(tab + 1).StartsWith("parser name")) { var nm = line.Substring(0, tab); parser[JoaatExact(nm)] = nm; continue; }
                if (line.StartsWith("campo\t")) { AddField(line.Substring(6).Trim()); n++; continue; }
                string first = tab > 0 ? line.Substring(0, tab) : line;
                var m = Regex.Match(first.Trim(), "^(?:0x)?([0-9a-fA-F]{8})$");
                if (m.Success)
                {
                    var rest = line.Substring(first.Length).Trim().Split(new[] { '\t', ' ', ',', ';', '|' }, StringSplitOptions.RemoveEmptyEntries);
                    if (rest.Length > 0) { AddHash32(Convert.ToUInt32(m.Groups[1].Value, 16), rest[0]); n++; }
                    continue;
                }
                var sp = first.Trim().Split(new[] { ' ', ',', ';', '|' }, StringSplitOptions.RemoveEmptyEntries);
                if (sp.Length > 0) n += Add(sp[0]);
            }
            return n;
        }

        public static int LoadFile(string file)
        {
            using var fs = File.OpenRead(file);
            Stream s = fs;
            if (file.EndsWith(".gz", StringComparison.OrdinalIgnoreCase)) s = new GZipStream(fs, CompressionMode.Decompress);
            using var r = new StreamReader(s);
            return LoadText(r);
        }
    }
}
