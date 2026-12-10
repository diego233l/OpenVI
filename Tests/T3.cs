using System; using System.Collections.Generic; using System.IO; using System.Linq; using OpenVI.Core;
static class T3 {
  static void Walk(List<VNode> l, Action<VNode> f){ foreach(var n in l){ if(n.IsDir) Walk(n.Children,f); else f(n);} }
  public static void Names(string exe, string names, params string[] rpfs){
    Rpf9.Keys = Rpf9Keys.FromExecutable(File.ReadAllBytes(exe),"exe");
    if(names!="-"){ var sw=System.Diagnostics.Stopwatch.StartNew(); Console.WriteLine("nombres: "+NameDb.LoadFile(names)+" en "+sw.ElapsedMilliseconds+" ms"); }
    foreach(var r in rpfs){
      var kids=Archives.Open(VNode.Loose(r)); int files=0,named=0,ok=0; var fails=new Dictionary<string,int>(); var exts=new Dictionary<string,int>(); var nested=new List<VNode>(); var all=new List<VNode>();
      void Count(List<VNode> l){ Walk(l, n=>{ all.Add(n); files++; if(!n.Path.Contains("(sin nombre)")) named++; exts[n.Ext]=exts.GetValueOrDefault(n.Ext)+1; try{ n.GetBytes(); ok++; if(n.IsArchive) nested.Add(n);}catch(Exception e){ var k=e.Message.Length>90?e.Message.Substring(0,90):e.Message; fails[k]=fails.GetValueOrDefault(k)+1; } }); }
      Count(kids);
      foreach(var nn in nested.ToList()){ try{ var sub=Archives.Open(nn); Count(sub);}catch(Exception e){ fails["nested: "+e.Message]=fails.GetValueOrDefault("nested: "+e.Message)+1; } }
      Console.WriteLine($"{Path.GetFileName(r)}: {files} archivos (incl. {nested.Count} RPF anidados), con nombre {named}, leídos {ok}; tipos {string.Join(" ",exts.OrderByDescending(x=>x.Value).Take(10).Select(x=>x.Key+":"+x.Value))}");
      foreach(var f in fails) Console.WriteLine("   FALLO "+f.Value+"x "+f.Key);
      var tr=new Dictionary<string,int>(); int dicts=0, saved=0;
      all.ForEach(n=>{ if(n.Ext!="ztd") return; dicts++; try{ var b=n.GetBytes(); foreach(var it in Ztd.Parse(b,n.Virt)){ try{ var (px,w,h)=it.Decode(0); tr["OK "+it.Fmt]=tr.GetValueOrDefault("OK "+it.Fmt)+1; if(saved<36 && w>=64&&h>=64){ File.WriteAllBytes($"/tmp/ztd/{saved}_{it.Fmt}_{w}x{h}.rgba",px); saved++; } }catch(Exception e){ var k="ERR "+it.Fmt+" "+e.Message; tr[k]=tr.GetValueOrDefault(k)+1; } } }catch(Exception e){ tr["DICT "+e.Message]=tr.GetValueOrDefault("DICT "+e.Message)+1; } });
      if(dicts>0){ Console.WriteLine($"   {dicts} diccionarios .ztd:"); foreach(var kv in tr.OrderByDescending(x=>x.Value)) Console.WriteLine($"     {kv.Value,6} {kv.Key}"); }
      var pr=new Dictionary<string,int>(); string sample=null;
      foreach(var n in all){ byte[] b; try{ b=n.GetBytes(); }catch{ continue; }
        if(b.Length>=4 && b[0]=='P'&&b[1]=='S'&&b[2]=='I'&&b[3]=='N'){ try{ var x=OpenVI.Core.VV.Rbf.ToXml(OpenVI.Core.VV.Pso.Parse(b, NameDb.Parser, NameDb.Path64)); pr["PSO ok"]=pr.GetValueOrDefault("PSO ok")+1; sample??=n.Path+"\n"+x.Substring(0,Math.Min(600,x.Length)); }catch(Exception e){ pr["PSO err "+e.Message]=pr.GetValueOrDefault("PSO err "+e.Message)+1; } }
        else if(b.Length>=4 && b[0]=='R'&&b[1]=='B'&&b[2]=='F'&&b[3]=='0'){ try{ OpenVI.Core.VV.Rbf.ToXml(OpenVI.Core.VV.Rbf.Parse(b)); pr["RBF ok"]=pr.GetValueOrDefault("RBF ok")+1; }catch(Exception e){ pr["RBF err "+e.Message]=pr.GetValueOrDefault("RBF err "+e.Message)+1; } } }
      foreach(var kv in pr) Console.WriteLine($"   {kv.Value,6} {kv.Key}"); if(sample!=null) Console.WriteLine(sample);
      int shown=0; Walk(kids, n=>{ if(shown++<6) Console.WriteLine("   "+n.Path); });
    }
  }
}
