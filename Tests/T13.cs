using System; using System.IO; using System.Linq; using System.Collections.Generic; using OpenVI.Core;
static class T13 {
  static double Psnr(byte[] a, byte[] b){ double m=0; for(int i=0;i<a.Length;i++){ double d=a[i]-b[i]; m+=d*d;} m/=a.Length; return m==0?99:10*Math.Log10(65025/m); }
  public static void Run(string ttpf, string outp){
    var st=new TtpfStore(new FileSource(ttpf)); var items=st.Items(null);
    // elegir: una BC1 y una RGBA y una BC7
    var pick=new List<TexItem>();
    foreach(var f in new[]{"BC1","RGBA","BC7","BC3"}){ var it=items.FirstOrDefault(x=>x.Fmt==f && x.Replace!=null && x.W>=64 && !pick.Contains(x)); if(it!=null) pick.Add(it); }
    var want=new Dictionary<int,byte[]>();
    foreach(var it in pick){ var (orig,w,h)=it.Decode(0); var img=new byte[orig.Length]; for(int y=0;y<h;y++) for(int x=0;x<w;x++){ int o=(y*w+x)*4; img[o]=(byte)(x*255/w); img[o+1]=(byte)(y*255/h); img[o+2]=(byte)(((x/8+y/8)&1)*255); img[o+3]=255; }
      it.Replace(img); var (re,_,_)=it.Decode(0); want[it.Index]=re; Console.WriteLine($"{it.Fmt} #{it.Index} {w}x{h}: en memoria PSNR {Psnr(img,re):0.0}"); }
    var others=items.Where(x=>!pick.Contains(x)).Take(200).Select(x=>{ try{ return (x.Index, x.Decode(0).rgba);}catch{return (x.Index,(byte[])null);} }).ToList();
    using(var f=File.Create(outp)) st.Save(f);
    var st2=new TtpfStore(new FileSource(outp)); var it2=st2.Items(null);
    Console.WriteLine($"tamaño {new FileInfo(ttpf).Length} -> {new FileInfo(outp).Length}, texturas {it2.Count}");
    foreach(var kv in want){ var (re,_,_)=it2.First(x=>x.Index==kv.Key).Decode(0); Console.WriteLine($"#{kv.Key} tras guardar igual: {re.AsSpan().SequenceEqual(kv.Value)}"); }
    int same=0,diff=0; foreach(var (i,b) in others){ if(b==null) continue; var (r,_,_)=it2.First(x=>x.Index==i).Decode(0); if(r.AsSpan().SequenceEqual(b)) same++; else diff++; }
    Console.WriteLine($"otras texturas: {same} iguales, {diff} distintas");
  }
}
