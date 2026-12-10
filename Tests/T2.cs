using System; using System.Collections.Generic; using System.IO; using System.Linq; using OpenVI.Core;
static class T2 {
  public static void Ttpf(string path, string outDir, int saveMax){
    Directory.CreateDirectory(outDir);
    var sw=System.Diagnostics.Stopwatch.StartNew();
    var st=new TtpfStore(new FileSource(path));
    Console.WriteLine($"{Path.GetFileName(path)}: {st.Textures.Count} texturas, {st.Chunks.Count} bloques ({sw.ElapsedMilliseconds} ms)");
    var res=new Dictionary<string,int>(); int saved=0;
    foreach(var it in st.Items(null)){
      try{ var (px,w,h)=it.Decode(0); res["OK "+it.Fmt]=res.GetValueOrDefault("OK "+it.Fmt)+1;
        if(saved<saveMax && w>=64 && h>=64){ File.WriteAllBytes(Path.Combine(outDir,$"{it.Index}_{it.Fmt}_{w}x{h}.rgba"),px); saved++; }
        if (it.Levels>1) it.Decode(1);
      } catch(Exception e){ var k="ERR "+it.Fmt+": "+e.Message; k=k.Length>110?k.Substring(0,110):k; res[k]=res.GetValueOrDefault(k)+1; }
    }
    foreach(var kv in res.OrderByDescending(x=>x.Value)) Console.WriteLine($"  {kv.Value,5}  {kv.Key}");
    Console.WriteLine($"  tiempo total {sw.ElapsedMilliseconds} ms");
  }
}
