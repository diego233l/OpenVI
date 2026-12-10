using System; using System.IO; using System.Linq; using System.Collections.Generic; using OpenVI.Core;
static class T7 {
  public static void Run(string rpf, string exe, string outDir, int max){
    Directory.CreateDirectory(outDir); var sw=System.Diagnostics.Stopwatch.StartNew();
    Rpf9.Keys=Rpf9Keys.FromExecutable(File.ReadAllBytes(exe),"exe");
    var root=VNode.Loose(rpf); var q=new Queue<VNode>(); q.Enqueue(root); var res=new Dictionary<string,int>(); int saved=0, tried=0;
    while(q.Count>0){ var a=q.Dequeue(); List<VNode> kids; try{ kids=Archives.Open(a);}catch(Exception e){ Console.WriteLine("ERR rpf "+e.Message); continue; } foreach(var k in kids) k.Parent=a;
      var st=new Stack<VNode>(kids);
      while(st.Count>0){ var e=st.Pop(); if(e.IsDir){ foreach(var c in e.Children) st.Push(c); continue; } if(e.IsArchive){ q.Enqueue(e); continue; }
        if(!Model.IsModelExt(e.Ext)) continue; if(tried++>=max || sw.ElapsedMilliseconds>140000) continue;
        try{ var b=e.GetBytes(); var m=Model.Read(b,e.Virt); var k2="OK ."+e.Ext; res[k2]=res.GetValueOrDefault(k2)+1;
          if(saved<4 && m.Triangles>500){ File.WriteAllText(Path.Combine(outDir,saved+"_"+e.Name+".obj"),m.ToObj(e.Name)); saved++; Console.WriteLine($"{e.Path}: {m.Drawables.Count} piezas {m.Triangles} tri"); }
        }catch(Exception ex){ var k2="ERR ."+e.Ext+": "+(ex.Message.Length>90?ex.Message.Substring(0,90):ex.Message); res[k2]=res.GetValueOrDefault(k2)+1; }
      }
    }
    foreach(var kv in res.OrderByDescending(x=>x.Value)) Console.WriteLine($"{kv.Value,6} {kv.Key}");
    Console.WriteLine("probados "+Math.Min(tried,max)+" de "+tried+" en "+sw.Elapsed);
  }
}
