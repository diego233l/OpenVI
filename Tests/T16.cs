using System; using System.IO; using System.Linq; using System.Collections.Generic; using OpenVI.Core;
static class T16 {
  // PSIN a XML y vuelta: sin editar da los mismos bytes; un valor editado se vuelve a leer
  public static void Run(string rpf, string exe, int max){
    Rpf9.Keys=Rpf9Keys.FromExecutable(File.ReadAllBytes(exe),"exe");
    var files=new List<VNode>(); var st=new Stack<VNode>(Rpf9.Parse(new FileSource(rpf),"a"));
    int opened=0;
    while(st.Count>0){ var n=st.Pop(); if(n.IsDir) foreach(var c in n.Children) st.Push(c); else if(n.Ext=="rpf" && opened<200){ try{ var bb=n.GetBytes(); opened++; foreach(var c in Rpf9.Parse(new MemSource(bb),n.Name)) st.Push(c); }catch{} } else files.Add(n); }
    int rpso=0, rconv=0, rsame=0;
    int psin=0, conv=0, same=0, edited=0, editFail=0, err=0; var sw=System.Diagnostics.Stopwatch.StartNew(); var errs=new Dictionary<string,int>();
    foreach(var n in files){
      if(sw.Elapsed.TotalSeconds>140 || psin>=max) break;
      byte[] b; try{ b=n.GetBytes(); }catch{ continue; }
      if(n.Virt>0 && PsoEdit.IsResourcePso(b)){ rpso++; try{ var rx=PsoEdit.ToXml(b,null,null,n.Virt); if(rx!=null){ rconv++; if(PsoEdit.Apply(b,rx,null,null,n.Virt).AsSpan().SequenceEqual(b)) rsame++; } }catch(Exception ex){ errs["R "+ex.Message]=errs.GetValueOrDefault("R "+ex.Message)+1; if(errs["R "+ex.Message]<3) Console.WriteLine($"  {n.Path} len {b.Length} virt {n.Virt} +28 {BitConverter.ToUInt64(b,0x28):X} +30 {BitConverter.ToUInt64(b,0x30):X} +38 {BitConverter.ToUInt64(b,0x38):X} n {BitConverter.ToUInt16(b,0x48)} {BitConverter.ToUInt16(b,0x4A)} {BitConverter.ToUInt16(b,0x4C)} tt {TextTable.IsTable(b)}"); } continue; }
      if(b.Length<4||b[0]!='P'||b[1]!='S'||b[2]!='I'||b[3]!='N') continue; psin++;
      try{
        var x=PsoEdit.ToXml(b,null); if(x==null) continue; conv++;
        var back=PsoEdit.Apply(b,x); if(back.AsSpan().SequenceEqual(b)) same++; else Console.WriteLine("DISTINTO "+n.Path);
        int i=x.IndexOf(">1<"); if(i>0){ var y=x.Substring(0,i)+">2<"+x.Substring(i+3);
          try{ var e=PsoEdit.Apply(b,y); if(!e.AsSpan().SequenceEqual(b) && PsoEdit.ToXml(e,null)==y) edited++; else editFail++; }catch(Exception ex){ editFail++; if(editFail<4) Console.WriteLine("edición "+n.Path+": "+ex.Message); } }
      }catch(Exception ex){ err++; errs[ex.Message]=errs.GetValueOrDefault(ex.Message)+1; }
    }
    Console.WriteLine($"PSIN {psin}, convertidos {conv}, idénticos al volver {same}, editados y releídos {edited}, edición fallida {editFail}, errores {err} ({sw.Elapsed.TotalSeconds:F0} s)");
    Console.WriteLine($"PSO en recurso {rpso}, convertidos {rconv}, idénticos {rsame}");
    foreach(var e in errs.OrderByDescending(e=>e.Value).Take(5)) Console.WriteLine("  "+e.Value+"× "+e.Key);
  }
}
