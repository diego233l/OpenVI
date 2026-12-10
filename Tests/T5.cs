using System; using System.IO; using System.Linq; using OpenVI.Core;
static class T5 {
  public static void Run(string path,string outDir,string filter,int cubeBase){
    TtpfStore.CubeBase=cubeBase; Directory.CreateDirectory(outDir);
    var st=new TtpfStore(new FileSource(path));
    foreach(var it in st.Items(null).Where(i=>i.Gen.Contains(filter)||i.Fmt.Contains(filter))){
      try{ int lv=0; while(lv<it.Levels-1 && Math.Max(it.W>>lv,it.H>>lv)>256) lv++; var (px,w,h)=it.Decode(lv); File.WriteAllBytes(Path.Combine(outDir,$"{it.Index}_{it.Fmt}_{w}x{h}.rgba"),px); Console.WriteLine($"OK {it.Index} {it.Fmt} {it.W}x{it.H} {it.Gen}"); }
      catch(Exception e){ Console.WriteLine($"ERR {it.Index} {it.Fmt} {e.Message}"); }
    }
  }
}
