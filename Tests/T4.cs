using System; using System.Collections.Generic; using System.Diagnostics; using System.IO; using System.Linq; using System.Text; using OpenVI.Core;
// Prueba exhaustiva: recorre el juego entero, abre cada archivo como lo haría OpenVI y resume resultados.
static class T4 {
  static Dictionary<string,int> stats=new(); static Dictionary<string,string> example=new();
  static void Add(string k, string ex=null){ stats[k]=stats.GetValueOrDefault(k)+1; if(ex!=null && !example.ContainsKey(k)) example[k]=ex; }
  static string Kind(VNode n, byte[] b){
    string h4=b.Length>=4?Encoding.ASCII.GetString(b,0,4):"";
    if(b.Length>=4 && Bin.U32(b,0)==Rsc.MAGIC){ var r=Rsc.Parse(b); var t=Rsc.FindTextures(r,n.Ext); foreach(var x in t) x.DecodeMip(0,out _,out _); return t.Count>0?"texturas-gtav":"recurso-gtav"; }
    if(n.Ext=="ztd" && n.Virt>0){ var items=Ztd.Parse(b,n.Virt); int ok=0,bad=0; foreach(var it in items){ try{ it.Decode(0); ok++; }catch(Exception e){ bad++; Add("  textura ztd sin vista: "+Trunc(e.Message), n.Path+" / "+it.Name);} } Add("  texturas ztd mostradas",null); stats["  texturas ztd mostradas"]+=ok-1; return "diccionario-texturas"; }
    if(h4=="PSIN"){ OpenVI.Core.VV.Rbf.ToXml(OpenVI.Core.VV.Pso.Parse(b,NameDb.Parser,NameDb.Path64)); return "pso-xml"; }
    if(h4=="RBF0"){ OpenVI.Core.VV.Rbf.ToXml(OpenVI.Core.VV.Rbf.Parse(b)); return "rbf-xml"; }
    if(TextTable.IsTable(b)){ var rows=TextTable.Entries(b); if(rows!=null) return "tabla-textos"; }
    if(Gxt2.Parse(b)!=null) return "gxt2";
    if(h4=="DDS "){ var t=Dds.Parse(b,n.Name); t?.DecodeMip(0,out _,out _); return "dds"; }
    if(b.Length>4&&b[0]==0x89&&b[1]=='P') return "png";
    if(Bin.LooksText(b)) return "texto";
    if(h4=="ADAT") return "audio-awc (sin reproductor)";
    if(h4.StartsWith("KB2")||h4.StartsWith("BIK")) return "video-bink";
    if(n.Virt>0) return "recurso-gta6 ."+n.Ext+" (hex)";
    return "binario ."+n.Ext+" (hex)";
  }
  static string Trunc(string s)=> s.Length>100? s.Substring(0,100):s;
  public static void Run(string game, string exe, string names, int perExt, string report){ int start=int.Parse(Environment.GetEnvironmentVariable("START")??"0"); int budget=int.Parse(Environment.GetEnvironmentVariable("BUDGET")??"0");
    var sw=Stopwatch.StartNew();
    Rpf9.Keys=Rpf9Keys.FromExecutable(File.ReadAllBytes(exe),"exe");
    if(File.Exists(names)) Console.WriteLine("nombres "+NameDb.LoadFile(names));
    var sb=new StringBuilder();
    var files=Directory.EnumerateFiles(game,"*",SearchOption.AllDirectories).Where(f=>!f.Contains(Path.DirectorySeparatorChar+"mods"+Path.DirectorySeparatorChar)).OrderBy(f=>new FileInfo(f).Length).ToList();
    for(int fi=start; fi<files.Count; fi++){ var f=files[fi];
      if(budget>0 && sw.ElapsedMilliseconds>budget*1000L){ File.WriteAllText(report, Summary(sb)); Console.WriteLine("NEXT "+fi); return; }
      var ext=Path.GetExtension(f).TrimStart('.').ToLowerInvariant(); var rel=Path.GetRelativePath(game,f);
      var t0=sw.ElapsedMilliseconds;
      try{
        var node=VNode.Loose(f);
        if(ext=="rpf"){ int cnt=0, named=0; var perExtCount=new Dictionary<string,int>(); var queue=new Queue<VNode>(); queue.Enqueue(node);
          while(queue.Count>0){ var a=queue.Dequeue(); List<VNode> kids;
            try{ kids=Archives.Open(a); }catch(Exception e){ Add("ERROR abrir RPF: "+Trunc(e.Message), a.Path); continue; }
            foreach(var k in kids) k.Parent=a;
            var stack=new Stack<VNode>(kids);
            while(stack.Count>0){ var n=stack.Pop(); if(n.IsDir){ foreach(var c in n.Children) stack.Push(c); continue; }
              cnt++; if(!n.Path.Contains("(sin nombre)")) named++;
              if(n.IsArchive){ queue.Enqueue(n); Add("rpf anidado"); continue; }
              int c2=perExtCount.GetValueOrDefault(n.Ext); if(c2>=perExt){ Add("(no probado por muestreo) ."+n.Ext); continue; } perExtCount[n.Ext]=c2+1;
              try{ var b=n.GetBytes(); Add("OK "+Kind(n,b)); }catch(Exception e){ Add("ERROR ."+n.Ext+": "+Trunc(e.Message), n.Path); }
            }
            if(sw.ElapsedMilliseconds-t0>(budget>0?budget*1000L/2:240000)){ Add("(archivo grande: prueba cortada a los 4 min) "+rel); break; }
          }
          sb.AppendLine($"{rel}: {cnt} archivos, {named} con nombre ({(cnt>0?100*named/cnt:0)}%), {(sw.ElapsedMilliseconds-t0)/1000.0:0.0}s");
        } else if(ext=="ttpf"){
          var st=new TtpfStore(new FileSource(f)); int ok=0,bad=0; var reasons=new Dictionary<string,int>();
          var items=st.Items(null); var rnd=new Random(1); var sample=items.Count<=perExt*4? items: items.OrderBy(_=>rnd.Next()).Take(perExt*4).ToList();
          foreach(var it in sample){ try{ int lv=0; while(lv<it.Levels-1 && Math.Max(it.W>>lv,it.H>>lv)>256) lv++; it.Decode(lv); ok++; }catch(Exception e){ bad++; var k=Trunc(e.Message); reasons[k]=reasons.GetValueOrDefault(k)+1; } }
          sb.AppendLine($"{rel}: {items.Count} texturas; muestra {sample.Count}: {ok} se ven, {bad} no ({string.Join("; ",reasons.Select(x=>x.Value+"x "+x.Key))}) {(sw.ElapsedMilliseconds-t0)/1000.0:0.0}s");
          Add("OK ttpf abierto"); stats["texturas ttpf vistas (muestra)"]=stats.GetValueOrDefault("texturas ttpf vistas (muestra)")+ok; stats["texturas ttpf sin vista (muestra)"]=stats.GetValueOrDefault("texturas ttpf sin vista (muestra)")+bad;
        } else {
          if(new FileInfo(f).Length>(256<<20)){ Add("suelto grande sin probar ."+ext); continue; }
          var b=File.ReadAllBytes(f); Add("OK suelto "+Kind(node,b));
        }
      }catch(Exception e){ Add("ERROR "+ext+": "+Trunc(e.Message), rel); sb.AppendLine(rel+": ERROR "+e.Message); }
      Console.WriteLine($"[{sw.Elapsed:mm\\:ss}] {rel}"); File.WriteAllText(report, Summary(sb));
    }
    File.WriteAllText(report, Summary(sb)); Console.WriteLine("FIN "+sw.Elapsed);
  }
  static string Summary(StringBuilder sb){ var o=new StringBuilder(); o.AppendLine("== Archivos"); o.Append(sb); o.AppendLine("== Totales");
    foreach(var kv in stats.OrderBy(x=>x.Key)) o.AppendLine($"{kv.Value,8}  {kv.Key}{(example.TryGetValue(kv.Key,out var e)?"   ej: "+e:"")}"); return o.ToString(); }
}
