using System; using System.IO; using System.Linq; using System.Collections.Generic; using OpenVI.Core;
static class T12 {
  public static void Run(string game, string rpf, string exe, int max){
    var sw=System.Diagnostics.Stopwatch.StartNew();
    Rpf9.Keys=Rpf9Keys.FromExecutable(File.ReadAllBytes(exe),"exe");
    TexIndex.Build(game); Console.WriteLine($"índice: {TexIndex.Stores} ttpf en {sw.Elapsed}");
    var q=new Queue<VNode>(); q.Enqueue(VNode.Loose(rpf)); int models=0, withHash=0, found=0, total=0;
    while(q.Count>0 && models<max){ var a=q.Dequeue(); List<VNode> kids; try{ kids=Archives.Open(a);}catch{continue;} foreach(var k in kids) k.Parent=a; var st=new Stack<VNode>(kids);
      while(st.Count>0 && models<max){ var e=st.Pop(); if(e.IsDir){ foreach(var c in e.Children) st.Push(c); continue;} if(e.IsArchive){ q.Enqueue(e); continue;}
        if(!Model.IsModelExt(e.Ext)) continue;
        try{ var m=Model.Read(e.GetBytes(),e.Virt); models++; foreach(var h in m.Diffuse.SelectMany(x=>x)){ total++; if(h.HasValue){ withHash++; if(TexIndex.Get(h.Value,256)!=null) found++; } } }catch{}
      }
    }
    Console.WriteLine($"modelos {models}: shaders {total}, con difusa {withHash}, textura encontrada {found} ({sw.Elapsed})");
  }
}
