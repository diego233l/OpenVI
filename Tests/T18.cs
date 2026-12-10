using System; using System.IO; using System.Linq; using System.Collections.Generic; using OpenVI.Core;
static class T18 {
  // Qué secciones tienen los PSIN de un .rpf (y sus .rpf internos); guarda un ejemplo de cada combinación
  public static void Run(string rpf, string exe, string outDir){
    Rpf9.Keys=Rpf9Keys.FromExecutable(File.ReadAllBytes(exe),"exe");
    var files=new List<VNode>(); var st=new Stack<VNode>(Rpf9.Parse(new FileSource(rpf),"a")); int opened=0;
    while(st.Count>0){ var n=st.Pop(); if(n.IsDir) foreach(var c in n.Children) st.Push(c); else if(n.Ext=="rpf" && opened<300){ try{ var bb=n.GetBytes(); opened++; foreach(var c in Rpf9.Parse(new MemSource(bb),n.Name)) st.Push(c); }catch{} } else files.Add(n); }
    var combos=new Dictionary<string,int>(); var sw=System.Diagnostics.Stopwatch.StartNew();
    foreach(var n in files){ if(sw.Elapsed.TotalSeconds>120) break;
      byte[] b; try{ b=n.GetBytes(); }catch{ continue; } if(b.Length<8||b[0]!='P'||b[1]!='S'||b[2]!='I'||b[3]!='N') continue;
      var tags=new List<string>(); for(int p=0;p+8<=b.Length;){ int len=(b[p+4]<<24)|(b[p+5]<<16)|(b[p+6]<<8)|b[p+7]; var tg=System.Text.Encoding.ASCII.GetString(b,p,4); if(len<8||p+len>b.Length){ tags.Add(tg+"?"); break;} tags.Add(tg); p+=len; }
      var k=string.Join(" ",tags); if(!combos.ContainsKey(k)){ combos[k]=0; File.WriteAllBytes(Path.Combine(outDir,"psin_"+combos.Count+".bin"),b); Console.WriteLine("nuevo: "+k+"  ("+n.Path+", "+b.Length+")"); } combos[k]++;
    }
    foreach(var c in combos) Console.WriteLine(c.Value+"× "+c.Key);
  }
}
