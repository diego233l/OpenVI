using System; using System.IO; using System.Linq; using System.Collections.Generic; using OpenVI.Core;
static class T17 {
  // Qué hay en cada extensión: magia de los primeros bytes, ¿es recurso?, ¿lo lee el lector de modelos?
  public static void Run(string rpf, string exe, string exts){
    Rpf9.Keys=Rpf9Keys.FromExecutable(File.ReadAllBytes(exe),"exe");
    var want=exts.Split(','); var files=new List<VNode>(); var st=new Stack<VNode>(Rpf9.Parse(new FileSource(rpf),"a"));
    int opened=0;
    while(st.Count>0){ var n=st.Pop(); if(n.IsDir) foreach(var c in n.Children) st.Push(c); else if(n.Ext=="rpf" && opened<60){ try{ var b=n.GetBytes(); opened++; foreach(var c in Rpf9.Parse(new MemSource(b),n.Name)) st.Push(c); }catch{} } else files.Add(n); }
    Console.WriteLine("tipos: "+string.Join(", ",files.GroupBy(f=>f.Ext).OrderByDescending(g=>g.Count()).Select(g=>g.Key+"="+g.Count())));
    foreach(var ext in want){
      var fs=files.Where(f=>f.Ext==ext).Take(30).ToList(); if(fs.Count==0) continue;
      int model=0; var magics=new Dictionary<string,int>(); string merr=null; long virt=0;
      foreach(var f in fs){ byte[] b; try{ b=f.GetBytes(); }catch(Exception e){ magics["ERR "+e.Message]=1; continue; }
        var m=b.Length>=4? System.Text.Encoding.ASCII.GetString(b,0,4).Replace("\0","·"):"?"; m+=" v="+(f.Virt>0); magics[m]=magics.GetValueOrDefault(m)+1; virt=f.Virt;
        if(f.Virt>0){ try{ var md=Model.Read(b,f.Virt); if(md.Drawables.Count>0) model++; }catch(Exception e){ merr=e.Message; } } }
      Console.WriteLine($"== .{ext}: {fs.Count} muestras; modelos leídos {model}; {string.Join("; ",magics.Select(k=>k.Key+"×"+k.Value))}; err modelo: {merr}");
      int si=0; foreach(var f2 in fs.Where(f=>f.Virt>0).OrderBy(f=>f.Size).Take(3)){ try{ var b2=f2.GetBytes(); if(Environment.GetEnvironmentVariable("SAMPLE_DIR") is string sd) File.WriteAllBytes(Path.Combine(sd,"sample"+(si++)+"_virt"+f2.Virt+"."+ext),b2); Console.WriteLine("   R "+f2.Path+" "+b2.Length+" virt "+f2.Virt+": "+Convert.ToHexString(b2,0,Math.Min(128,b2.Length))); }catch{} }
      var one=fs[0]; try{ var b=one.GetBytes(); Console.WriteLine("   "+one.Path+" "+b.Length+" virt "+one.Virt+": "+Convert.ToHexString(b,0,Math.Min(96,b.Length))); }catch{}
    }
  }
}
