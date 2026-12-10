using System; using System.IO; using System.Linq; using System.Collections.Generic; using OpenVI.Core;
static class T14 {
  public static void SelfTtpf(string inp, string outp, string fmtWanted){
    var st=new TtpfStore(new FileSource(inp)); var items=st.Items(null);
    var it=items.First(x=>x.Fmt==fmtWanted && x.Replace!=null && x.W>=64);
    var (px,w,h)=it.Decode(0); it.Replace(px); using(var f=File.Create(outp)) st.Save(f);
    Console.WriteLine($"reemplazada #{it.Index} {it.Fmt} {w}x{h}; {new FileInfo(inp).Length} -> {new FileInfo(outp).Length}");
  }
  public static void RebuildRpf(string inp, string exe, string outp){
    Rpf9.Keys=Rpf9Keys.FromExecutable(File.ReadAllBytes(exe),"exe");
    using(var f=File.Create(outp)) Rpf9.Rebuild(new FileSource(inp), new List<Rpf9Change>(), f);
    Console.WriteLine($"{new FileInfo(inp).Length} -> {new FileInfo(outp).Length}");
  }
}
