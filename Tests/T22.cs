using System; using System.IO; using System.Linq; using System.Collections.Generic; using OpenVI.Core;
static class T22 {
  // Cuántos nombres distintos de los XML de datos PSO se resuelven con los nombres sacados del juego
  public static void Run(string gameDir, int max, string[] rpfs){
    var exe=Path.Combine(gameDir,"game_scarlett_master.exe"); Rpf9.Keys=Rpf9Keys.FromExecutable(File.ReadAllBytes(exe),"exe");
    var names=new HashSet<string>(NameDb.BinaryTokens(File.ReadAllBytes(exe)));
    int ex=names.Count;
    var st0=new Stack<VNode>(Rpf9.Parse(new FileSource(Path.Combine(gameDir,"common.rpf")),"common.rpf"));
    while(st0.Count>0){ var n=st0.Pop(); if(n.IsDir){ foreach(var c in n.Children) st0.Push(c); continue; } if(n.Ext is "xml" or "meta" or "dat" or "txt") try{ foreach(var t in NameDb.XmlTokens(System.Text.Encoding.UTF8.GetString(n.GetBytes()))) names.Add(t);}catch{} }
    Console.WriteLine($"nombres: {ex} del ejecutable, {names.Count} con los XML");
    var hashes=new HashSet<string>(); int files=0;
    foreach(var rpf in rpfs){ var st=new Stack<VNode>(Rpf9.Parse(new FileSource(Path.Combine(gameDir,rpf)),"a"));
      while(st.Count>0&&files<max){ var n=st.Pop(); if(n.IsDir){ foreach(var c in n.Children) st.Push(c); continue; }
        if(n.Ext=="rpf"&&n.Size<(256L<<20)){ try{ foreach(var c in Rpf9.Parse(new MemSource(n.GetBytes()),n.Name)) st.Push(c);}catch{} continue; }
        byte[] b; try{ b=n.GetBytes(); }catch{ continue; }
        string x=null; try{ if(b.Length>4&&b[0]=='P'&&b[1]=='S'&&b[2]=='I'&&b[3]=='N') x=PsoEdit.ToXml(b,null); else if(n.Virt>0&&PsoEdit.IsResourcePso(b)&&!TextTable.IsTable(b)) x=PsoEdit.ToXml(b,null,null,n.Virt); }catch{}
        if(x==null) continue; files++;
        foreach(System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(x,"_0x([0-9A-F]{8})")) hashes.Add(m.Groups[1].Value);
      } }
    int before=hashes.Count(h=>NameDb.Parser(Convert.ToUInt32(h,16))!=null);
    foreach(var t in names) NameDb.AddField(t);
    var got=hashes.Where(h=>NameDb.Parser(Convert.ToUInt32(h,16))!=null).ToList();
    Console.WriteLine($"archivos de datos {files}: nombres distintos {hashes.Count}; resueltos antes {before}, después {got.Count} ({100.0*got.Count/Math.Max(1,hashes.Count):F1} %)");
    Console.WriteLine("ejemplos: "+string.Join(", ",got.Take(40).Select(h=>NameDb.Parser(Convert.ToUInt32(h,16)))));
  }
}
