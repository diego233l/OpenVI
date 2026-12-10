using System; using System.IO; using System.Linq; using System.Collections.Generic; using OpenVI.Core;
static class T15 {
  // Edita un texto de la primera tabla de textos de un .rpf, reconstruye el .rpf y comprueba que se lee el texto nuevo
  public static bool Run(string rpf, string exe, int depth=0){
    Rpf9.Keys=Rpf9Keys.FromExecutable(File.ReadAllBytes(exe),"exe");
    var src=new FileSource(rpf); var files=new List<VNode>(); var st=new Stack<VNode>(Rpf9.Parse(src,"a"));
    while(st.Count>0){ var n=st.Pop(); if(n.IsDir) foreach(var c in n.Children) st.Push(c); else files.Add(n); }
    foreach(var n in files){
      byte[] b; try{ b=n.GetBytes(); }catch{ continue; }
      if(!TextTable.IsTable(b)) continue; var rows=TextTable.Entries(b); if(rows==null||rows.Count==0) continue;
      var (h,t)=rows[rows.Count/2]; uint key=Convert.ToUInt32(h.Substring(2),16); string nt="[OpenVI] "+t+" ñ€";
      var same=TextTable.Apply(b,new[]{(key,t)}); Console.WriteLine($"{n.Path}: {rows.Count} textos; sin cambios igual: {same.AsSpan().SequenceEqual(b)}");
      var e=TextTable.Apply(b,new[]{(key,nt)}); var r2=TextTable.Entries(e);
      int diff=rows.Zip(r2).Count(p=>p.First.Text!=p.Second.Text);
      Console.WriteLine($"editado {h}: «{r2.First(x=>x.Hash==h).Text}»; textos distintos {diff}; {b.Length} -> {e.Length} bytes");
      var outp="/tmp/tt_test.rpf"; using(var f=File.Create(outp)) Rpf9.Rebuild(src,new List<Rpf9Change>{Rpf9Change.Replace((Rpf9EntryRef)n.Tag,e)},f);
      var n2=new List<VNode>(); var s2=new Stack<VNode>(Rpf9.Parse(new FileSource(outp),"a")); while(s2.Count>0){ var x=s2.Pop(); if(x.IsDir) foreach(var c in x.Children) s2.Push(c); else n2.Add(x); }
      var back=n2.First(x=>((Rpf9EntryRef)x.Tag).Name==((Rpf9EntryRef)n.Tag).Name); var r3=TextTable.Entries(back.GetBytes());
      Console.WriteLine("tras reconstruir el .rpf: "+(r3.First(x=>x.Hash==h).Text==nt)+", textos "+r3.Count);
      return true;
    }
    if(depth==0) foreach(var nested in files.Where(n=>n.Name.EndsWith(".rpf")).OrderBy(n=>n.Size).Take(40)){
      File.WriteAllBytes("/tmp/lang_test.rpf",nested.GetBytes()); if(Run("/tmp/lang_test.rpf",exe,1)){ Console.WriteLine("(dentro de "+nested.Path+")"); return true; } }
    if(depth==0) Console.WriteLine("ninguna tabla de textos"); return false;
  }
}
