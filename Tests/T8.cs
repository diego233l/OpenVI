using System; using System.IO; using System.Linq; using System.Collections.Generic; using OpenVI.Core;
static class T8 {
  static List<VNode> Files(List<VNode> kids){ var o=new List<VNode>(); var st=new Stack<VNode>(kids); while(st.Count>0){ var n=st.Pop(); if(n.IsDir) foreach(var c in n.Children) st.Push(c); else o.Add(n);} return o; }
  public static void Run(string rpf, string exe, string outp){
    Rpf9.Keys=Rpf9Keys.FromExecutable(File.ReadAllBytes(exe),"exe");
    var src=new FileSource(rpf); var before=Files(Rpf9.Parse(src, "a"));
    Console.WriteLine("entradas "+before.Count);
    // 1) sin cambios
    using(var f=File.Create(outp)) Rpf9.Rebuild(src, new List<Rpf9Change>(), f);
    var after=Files(Rpf9.Parse(new FileSource(outp),"a")); int same=0, diff=0;
    var map=after.ToDictionary(n=>((Rpf9EntryRef)n.Tag).Name+":"+((Rpf9EntryRef)n.Tag).Type);
    foreach(var n in before){ var r=(Rpf9EntryRef)n.Tag; if(map.TryGetValue(r.Name+":"+r.Type,out var m) && n.GetBytes().AsSpan().SequenceEqual(m.GetBytes())) same++; else diff++; }
    Console.WriteLine($"sin cambios: {same} iguales, {diff} distintos; tamaño {new FileInfo(rpf).Length} -> {new FileInfo(outp).Length}");
    // 2) reemplazar un texto, eliminar otro, añadir uno
    var txt=before.Where(n=>n.Ext=="xml"||n.Ext=="meta"||n.Ext=="txt").ToList();
    var bin=before.Where(n=>n.Virt>0).ToList();
    var ch=new List<Rpf9Change>();
    VNode rep=txt.Count>0?txt[0]:before[0]; var newBytes=System.Text.Encoding.UTF8.GetBytes("<!-- editado con OpenVI -->\n").Concat(rep.GetBytes()).ToArray();
    ch.Add(Rpf9Change.Replace((Rpf9EntryRef)rep.Tag,newBytes));
    VNode del=before.First(n=>n!=rep); ch.Add(Rpf9Change.Remove((Rpf9EntryRef)del.Tag));
    ch.Add(Rpf9Change.Add("openvi/prueba.txt", System.Text.Encoding.UTF8.GetBytes("hola desde OpenVI")));
    VNode res=bin.FirstOrDefault(n=>n!=rep&&n!=del); if(res!=null) ch.Add(Rpf9Change.Replace((Rpf9EntryRef)res.Tag,res.GetBytes()));
    outp+="2"; using(var f=File.Create(outp)) Rpf9.Rebuild(src, ch, f);
    var a2=Files(Rpf9.Parse(new FileSource(outp),"a"));
    var m2=a2.ToDictionary(n=>((Rpf9EntryRef)n.Tag).Name+":"+((Rpf9EntryRef)n.Tag).Type);
    var rr=(Rpf9EntryRef)rep.Tag; Console.WriteLine("reemplazado: "+(m2.TryGetValue(rr.Name+":"+rr.Type,out var x)&&x.GetBytes().AsSpan().SequenceEqual(newBytes)) + " ("+rep.Path+")");
    var dr=(Rpf9EntryRef)del.Tag; Console.WriteLine("eliminado: "+!m2.ContainsKey(dr.Name+":"+dr.Type));
    var added=a2.FirstOrDefault(n=>n.Path.Contains("prueba")); Console.WriteLine("añadido: "+(added!=null? added.Path+" = "+System.Text.Encoding.UTF8.GetString(added.GetBytes()):"NO (nombres: "+a2.Count+")"));
    if(res!=null){ var q=(Rpf9EntryRef)res.Tag; Console.WriteLine("recurso recomprimido igual: "+(m2.TryGetValue(q.Name+":"+q.Type,out var y)&&y.GetBytes().AsSpan().SequenceEqual(res.GetBytes()))+" "+res.Path); }
    int ok2=0; foreach(var n in a2){ try{ n.GetBytes(); ok2++; }catch(Exception e){ Console.WriteLine("ERR "+n.Path+" "+e.Message);} } Console.WriteLine($"leídas {ok2}/{a2.Count}");
  }
}
static class T9 {
  public static void Run(string rpf, string exe, string outp){
    Rpf9.Keys=Rpf9Keys.FromExecutable(File.ReadAllBytes(exe),"exe");
    var src=new FileSource(rpf); var top=Rpf9.Parse(src,"a"); var st=new Stack<VNode>(top); VNode inner=null;
    while(st.Count>0){ var n=st.Pop(); if(n.IsDir){ foreach(var c in n.Children) st.Push(c); } else if(n.Ext=="rpf"){ inner=n; break; } }
    var isrc=inner.GetSource(); var kids=Rpf9.Parse(isrc,"i"); var files=new List<VNode>(); st=new Stack<VNode>(kids);
    while(st.Count>0){ var n=st.Pop(); if(n.IsDir) foreach(var c in n.Children) st.Push(c); else files.Add(n); }
    var res=files.First(n=>n.Virt>0); var orig=res.GetBytes();
    // cambia un byte del bloque virtual (el nombre no se toca: final del bloque físico)
    var mod=(byte[])orig.Clone(); mod[mod.Length-1]^=0x55;
    var ms=new MemoryStream(); Rpf9.Rebuild(isrc, new List<Rpf9Change>{ Rpf9Change.Replace((Rpf9EntryRef)res.Tag, mod) }, ms);
    using(var f=File.Create(outp)) Rpf9.Rebuild(src, new List<Rpf9Change>{ Rpf9Change.Replace((Rpf9EntryRef)inner.Tag, ms.ToArray()) }, f);
    var top2=Rpf9.Parse(new FileSource(outp),"a"); st=new Stack<VNode>(top2); VNode inner2=null; var want=((Rpf9EntryRef)inner.Tag).Name;
    while(st.Count>0){ var n=st.Pop(); if(n.IsDir){ foreach(var c in n.Children) st.Push(c); } else if(n.Tag is Rpf9EntryRef r && r.Name==want){ inner2=n; } }
    var k2=Rpf9.Parse(inner2.GetSource(),"i"); var f2=new List<VNode>(); st=new Stack<VNode>(k2); while(st.Count>0){ var n=st.Pop(); if(n.IsDir) foreach(var c in n.Children) st.Push(c); else f2.Add(n); }
    var r2=f2.First(n=>((Rpf9EntryRef)n.Tag).Name==((Rpf9EntryRef)res.Tag).Name);
    Console.WriteLine($"anidado {inner.Path}: recurso {res.Path} ({orig.Length} B, virt {res.Virt}) -> igual a lo escrito: {r2.GetBytes().AsSpan().SequenceEqual(mod)}, virt {r2.Virt}");
    int ok=0; foreach(var n in f2){ try{ n.GetBytes(); ok++; }catch(Exception e){ Console.WriteLine("ERR "+e.Message);} } Console.WriteLine($"interno leído {ok}/{f2.Count}");
  }
}
