using System; using System.IO; using System.Linq; using System.Collections.Generic; using OpenVI.Core;
static class T10 {
  public static void Run(string rpf, string exe, string outDir){
    Directory.CreateDirectory(outDir); Rpf9.Keys=Rpf9Keys.FromExecutable(File.ReadAllBytes(exe),"exe");
    var q=new Queue<VNode>(); var root=VNode.Loose(rpf); q.Enqueue(root); var stats=new Dictionary<string,List<double>>(); int saved=0;
    while(q.Count>0){ var a=q.Dequeue(); var kids=Archives.Open(a); foreach(var k in kids) k.Parent=a; var st=new Stack<VNode>(kids);
      while(st.Count>0){ var n=st.Pop(); if(n.IsDir){ foreach(var c in n.Children) st.Push(c); continue; } if(n.IsArchive){ q.Enqueue(n); continue; }
        if(n.Ext!="ztd"||n.Virt==0) continue;
        var b=n.GetBytes(); var items=Ztd.Parse(b,n.Virt);
        foreach(var it in items){ if(it.Replace==null) continue; if(stats.TryGetValue(it.Fmt,out var l0)&&l0.Count>=15) continue;
          try{ var (orig,w,h)=it.Decode(0); var nb=it.Replace(orig); var it2=Ztd.Parse(nb,n.Virt).First(x=>x.Index==it.Index); var (re,_,_)=it2.Decode(0);
            double mse=0; for(int i=0;i<orig.Length;i++){ double d=orig[i]-re[i]; mse+=d*d;} mse/=orig.Length; double psnr=mse==0?99:10*Math.Log10(255*255/mse);
            if(!stats.ContainsKey(it.Fmt)) stats[it.Fmt]=new(); stats[it.Fmt].Add(psnr);
            // mip 1 también
            if(it.Levels>1){ var (m1,_,_)=it2.Decode(1); }
            if(saved<6 && w>=128){ File.WriteAllBytes(Path.Combine(outDir,$"{saved}_{it.Fmt}_{w}x{h}_a.rgba"),orig); File.WriteAllBytes(Path.Combine(outDir,$"{saved}_{it.Fmt}_{w}x{h}_b.rgba"),re); saved++; }
          }catch(Exception e){ Console.WriteLine("ERR "+it.Fmt+" "+e.Message); }
        }
        if(stats.Values.Sum(x=>x.Count)>80) goto done;
      }
    }
    done:
    foreach(var kv in stats) Console.WriteLine($"{kv.Key}: {kv.Value.Count} texturas, PSNR medio {kv.Value.Average():0.0} dB (mín {kv.Value.Min():0.0})");
  }
}
