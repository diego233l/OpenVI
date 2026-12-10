using System; using System.IO; using System.Linq; using System.Collections.Generic; using OpenVI.Core;
static class T21 {
  // Importar modelos: OBJ exportado e importado sin cambios = mismos bytes; escalado ×1,5 + desplazado = se lee así
  public static void Run(string exe, int max, string[] rpfs){
    Rpf9.Keys=Rpf9Keys.FromExecutable(File.ReadAllBytes(exe),"exe");
    int models=0, same=0, scaled=0, scaledOk=0, uvOk=0; double worst=0; var errs=new Dictionary<string,int>(); var sw=System.Diagnostics.Stopwatch.StartNew();
    foreach(var rpf in rpfs){
      var st=new Stack<VNode>(Rpf9.Parse(new FileSource(rpf),"a"));
      while(st.Count>0 && models<max && sw.Elapsed.TotalSeconds<150){ var n=st.Pop(); if(n.IsDir){ foreach(var c in n.Children) st.Push(c); continue; }
        if(n.Ext=="rpf"&&n.Size<(256L<<20)){ try{ foreach(var c in Rpf9.Parse(new MemSource(n.GetBytes()),n.Name)) st.Push(c); }catch{} continue; }
        if(!(n.Ext=="zdr"||n.Ext=="zft"||n.Ext=="zdd")||n.Virt<=0) continue;
        byte[] b; ModelData m; try{ b=n.GetBytes(); m=Model.Read(b,n.Virt); }catch{ continue; } models++;
        try{
          var obj=m.ToObj("modelo"); var back=Model.WriteVertices(b,n.Virt,Model.ReadObj(obj,m));
          if(back.AsSpan().SequenceEqual(b)) same++; else { int diff=Enumerable.Range(0,b.Length).Count(i=>b[i]!=back[i]); if(errs.Count<6) errs["distinto "+n.Path+" ("+diff+" bytes)"]=1; }
          // escalar 1.5 alrededor del centro y desplazar +2 en z; UV + 0.25
          var e=new ModelData(); foreach(var dr in m.Drawables){ var l=new List<Mesh>(); foreach(var me in dr){ var p=me.Pos.Select((v,i)=>i%3==2? v*1.5f+2f : v*1.5f).ToArray(); var uv=me.Uv?.Select(u=>u+0.25f).ToArray(); l.Add(new Mesh{Pos=p,Uv=uv,Idx=me.Idx,Shader=me.Shader}); } e.Drawables.Add(l); e.Diffuse.Add(new()); }
          var w=Model.WriteVertices(b,n.Virt,e); var m2=Model.Read(w,n.Virt); scaled++;
          double err=0, ext=1e-6; bool uvgood=true;
          for(int di=0;di<m.Drawables.Count;di++) for(int k=0;k<m.Drawables[di].Count;k++){ var a=e.Drawables[di][k]; var c=m2.Drawables[di][k];
            for(int i=0;i<a.Pos.Length;i++){ err=Math.Max(err,Math.Abs(a.Pos[i]-c.Pos[i])); ext=Math.Max(ext,Math.Abs(a.Pos[i])); }
            if(a.Uv!=null&&c.Uv!=null) for(int i=0;i<a.Uv.Length;i++) if(Math.Abs(a.Uv[i]-c.Uv[i])>2e-4){ if(uvgood&&errs.Count<8) errs[$"uv {n.Path} pieza {di} malla {k} i {i} quiero {a.Uv[i]} leo {c.Uv[i]} n {a.Uv.Length/2}"]=1; uvgood=false; } }
          double rel=err/ext; worst=Math.Max(worst,rel); if(rel<1e-4) scaledOk++; else if(errs.Count<6) errs["escala "+n.Path+" err "+err]=1; if(uvgood) uvOk++;
        }catch(Exception ex){ var k2=ex.Message.Length>90?ex.Message[..90]:ex.Message; errs[k2]=errs.GetValueOrDefault(k2)+1; }
      }
    }
    Console.WriteLine($"modelos {models}: OBJ ida y vuelta idénticos {same}; escalados correctos {scaledOk}/{scaled} (error relativo máx {worst:E1}); UV correctas {uvOk} ({sw.Elapsed.TotalSeconds:F0} s)");
    foreach(var e in errs.Take(8)) Console.WriteLine("  "+e.Key+" ×"+e.Value);
  }
}
