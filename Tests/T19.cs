using System; using System.IO; using System.Linq; using System.Collections.Generic; using OpenVI.Core;
static class T19 {
  // Cómo abriría OpenVI cada archivo (misma lógica que App/Analyze), contado por extensión
  static string Kind(VNode n, byte[] b){
    string h4=b.Length>=4?System.Text.Encoding.ASCII.GetString(b,0,4):"";
    if(h4=="RDS5") return "texturas-ttpf";
    if(n.Ext=="ztd"&&n.Virt>0){ try{ var it=Ztd.Parse(b,n.Virt); return it.Count>0?"texturas-ztd":"ztd-vacío"; }catch(Exception e){ return "ztd-ERROR "+e.Message; } }
    if(h4=="DDS ") return "dds";
    if(h4=="PSIN"){ try{ var x=PsoEdit.ToXml(b,null); if(x!=null) return PsoEdit.Apply(b,x).AsSpan().SequenceEqual(b)?"psin-editable":"psin-NO-IGUAL"; }catch(Exception e){ return "psin-ERROR "+e.Message; } return "psin-solo-lectura"; }
    if(h4=="RBF0") return "rbf";
    if(n.Virt>0&&Model.IsModelExt(n.Ext)){ try{ if(n.Ext=="zvert") Model.ReadVertexSets(b,n.Virt); else Model.Read(b,n.Virt); return "modelo"; }catch(Exception e){ return "modelo-ERROR "+e.Message; } }
    if(n.Virt>0&&(n.Ext=="zbn"||n.Ext=="zbd")){ try{ var m=Bounds.Read(b,n.Virt); return "colisión"; }catch(Exception e){ return "colisión-ERROR "+(e.Message.Length>60?e.Message[..60]:e.Message); } }
    if(Awc.Is(b)){ try{ return Awc.Streams(b).Count>0?"audio":"audio-vacío"; }catch(Exception e){ return "audio-ERROR "+e.Message; } }
    if(TextTable.IsTable(b)&&TextTable.Entries(b)!=null) return "tabla-textos";
    if(n.Virt>0&&PsoEdit.IsResourcePso(b)){ try{ var x=PsoEdit.ToXml(b,null,null,n.Virt); if(x!=null) return PsoEdit.Apply(b,x,null,null,n.Virt).AsSpan().SequenceEqual(b)?"pso-recurso":"pso-recurso-NO-IGUAL"; }catch(Exception e){ return "pso-recurso-ERROR "+e.Message; } }
    if(b.Length>4&&b[0]==0x89&&b[1]=='P') return "imagen";
    if(Bin.LooksText(b)) return "texto";
    if(h4.StartsWith("KB2")||h4.StartsWith("BIK")) return "vídeo-bink";
    return n.Virt>0? "HEX-recurso":"HEX";
  }
  public static void Run(string exe, int secs, string[] rpfs){
    Rpf9.Keys=Rpf9Keys.FromExecutable(File.ReadAllBytes(exe),"exe");
    var tally=new Dictionary<string,int>(); var ex=new Dictionary<string,string>(); var sw=System.Diagnostics.Stopwatch.StartNew(); int total=0;
    foreach(var rpf in rpfs){
      var st=new Stack<VNode>(Rpf9.Parse(new FileSource(rpf),Path.GetFileName(rpf)));
      while(st.Count>0 && sw.Elapsed.TotalSeconds<secs){ var n=st.Pop(); if(n.IsDir){ foreach(var c in n.Children) st.Push(c); continue; }
        if(n.Size>(64L<<20)) { tally["(grande) ."+n.Ext]=tally.GetValueOrDefault("(grande) ."+n.Ext)+1; continue; }
        byte[] b; try{ b=n.GetBytes(); }catch(Exception e){ var k0="ERROR-lectura ."+n.Ext; tally[k0]=tally.GetValueOrDefault(k0)+1; ex.TryAdd(k0,n.Path+" "+e.Message); continue; }
        if(n.Ext=="rpf"){ try{ foreach(var c in Rpf9.Parse(new MemSource(b),n.Name)) st.Push(c); continue; }catch{} }
        total++; var k=Kind(n,b)+" ."+n.Ext; tally[k]=tally.GetValueOrDefault(k)+1; ex.TryAdd(k,n.Path);
        if(k.StartsWith("HEX") && Environment.GetEnvironmentVariable("SAMPLE_DIR") is string sd && tally[k]<=4) File.WriteAllBytes(Path.Combine(sd,(n.Ext==""?"noext":n.Ext)+"_"+tally[k]+"_v"+n.Virt+".bin"),b);
      }
    }
    Console.WriteLine($"{total} archivos en {sw.Elapsed.TotalSeconds:F0} s");
    foreach(var t in tally.OrderByDescending(t=>t.Value)) Console.WriteLine($"{t.Value,7}  {t.Key}   (ej. {ex.GetValueOrDefault(t.Key)})");
  }
}
