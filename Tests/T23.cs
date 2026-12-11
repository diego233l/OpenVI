using System; using System.IO; using System.Linq; using System.Collections.Generic; using OpenVI.Core;
static class T23 {
  // Buscador de texto: cuántos archivos se leen como texto, cuánto tarda y cuántas coincidencias de un término
  public static void Run(string gameDir, string term, int secs, string[] rpfs){
    Rpf9.Keys=Rpf9Keys.FromExecutable(File.ReadAllBytes(Path.Combine(gameDir,"game_scarlett_master.exe")),"exe");
    var rx=new System.Text.RegularExpressions.Regex(System.Text.RegularExpressions.Regex.Escape(term),System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    int files=0,cand=0,text=0,mf=0,lines=0; long bytes=0; var kinds=new Dictionary<string,int>(); var sw=System.Diagnostics.Stopwatch.StartNew(); var ex=new List<string>();
    foreach(var rpf in rpfs){ var st=new Stack<VNode>(Rpf9.Parse(new FileSource(Path.Combine(gameDir,rpf)),rpf));
      while(st.Count>0&&sw.Elapsed.TotalSeconds<secs){ var n=st.Pop(); if(n.IsDir){ foreach(var c in n.Children) st.Push(c); continue; }
        if(n.IsArchive){ try{ foreach(var c in Rpf9.Parse(new MemSource(n.GetBytes()),n.Name)) st.Push(c);}catch{} continue; }
        files++; if(!ContentText.Candidate(n)) continue; cand++;
        string t; byte[] b; try{ b=n.GetBytes(); t=ContentText.Get(n,b,NameDb.Parser,NameDb.Path64);}catch{ continue; } if(t==null) continue; text++; bytes+=t.Length; kinds["."+n.Ext]=kinds.GetValueOrDefault("."+n.Ext)+1;
        if(rx.IsMatch(t)){ mf++; int c2=t.Split('\n').Count(l=>rx.IsMatch(l)); lines+=c2; if(ex.Count<6) ex.Add(n.Path+" ("+c2+"): "+t.Split('\n').First(l=>rx.IsMatch(l)).Trim()); } } }
    Console.WriteLine($"{files} archivos, {cand} candidatos, {text} leídos como texto ({bytes/1e6:F0} MB de texto) en {sw.Elapsed.TotalSeconds:F0} s; «{term}»: {lines} líneas en {mf} archivos");
    Console.WriteLine("tipos: "+string.Join(", ",kinds.OrderByDescending(k=>k.Value).Take(10).Select(k=>k.Key+"="+k.Value)));
    foreach(var e in ex) Console.WriteLine("  "+(e.Length>200?e[..200]:e));
  }
}
