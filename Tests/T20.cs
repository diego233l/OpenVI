using System; using System.IO; using System.Linq; using System.Collections.Generic; using OpenVI.Core;
static class T20 {
  // Sustitución de audio en AWC: (1) cada pista sustituida por sus mismos paquetes se vuelve a leer igual;
  // (2) un seno de 440 Hz codificado a Opus sustituye la primera pista y al decodificarlo suena a 440 Hz.
  public static void Run(string exe, string[] rpfs, int maxFiles){
    Rpf9.Keys=Rpf9Keys.FromExecutable(File.ReadAllBytes(exe),"exe");
    int files=0, streams=0, same=0, sine=0, sineOk=0; var errs=new Dictionary<string,int>(); var sw=System.Diagnostics.Stopwatch.StartNew();
    foreach(var rpf in rpfs){
      var st=new Stack<VNode>(Rpf9.Parse(new FileSource(rpf),"a"));
      while(st.Count>0 && files<maxFiles && sw.Elapsed.TotalSeconds<150){ var n=st.Pop(); if(n.IsDir){ foreach(var c in n.Children) st.Push(c); continue; }
        if(n.Ext=="rpf"&&n.Size<(256L<<20)){ try{ foreach(var c in Rpf9.Parse(new MemSource(n.GetBytes()),n.Name)) st.Push(c); }catch{} continue; }
        if(n.Ext!="awc"||n.Size>(48L<<20)) continue;
        byte[] b; try{ b=n.GetBytes(); }catch{ continue; } List<AwcStream> ss; try{ ss=Awc.Streams(b); }catch{ continue; }
        var op=ss.Select((s,i)=>(s,i)).Where(x=>x.s.IsOpus&&x.s.Packets.Count>0).ToList(); if(op.Count==0) continue; files++;
        try{
          var ed=op.Select(x=>(x.i,x.s.Packets,x.s.Samples??x.s.Packets.Sum(p=>(long)(Awc.PacketSamples(p)??0)))).ToList();
          var o=AwcImport.Import(b,ed); var s2=Awc.Streams(o);
          foreach(var (s,i) in op){ streams++; var t=s2[i]; if(t.Packets.Count==s.Packets.Count && t.Packets.Zip(s.Packets).All(z=>z.First.AsSpan().SequenceEqual(z.Second)) && t.Samples==s.Samples) same++; else if(errs.Count<5) errs["distinta "+n.Path+" pista "+i+" "+t.Packets.Count+"/"+s.Packets.Count+" "+t.Samples+"/"+s.Samples]=1; }
          // seno
          var (s0,i0)=op[0]; int ch=s0.Channels; int rate=44100; int len=rate*2; var pcm=new short[len*ch]; for(int k=0;k<len;k++) for(int c=0;c<ch;c++) pcm[k*ch+c]=(short)(12000*Math.Sin(2*Math.PI*440*k/rate));
          var (pk,smp)=AwcImport.Encode(pcm,ch,rate,ch); var o2=AwcImport.Import(b,new[]{(i0,pk,smp)}); var r=Awc.Streams(o2)[i0]; sine++;
          var dec=Concentus.OpusCodecFactory.CreateDecoder(48000,ch,null); var buf=new short[5760*ch]; var all=new List<short>();
          foreach(var p in r.Packets){ int m=dec.Decode(p,buf,5760,false); for(int q=0;q<m;q++) all.Add(buf[q*ch]); }
          // frecuencia por cruces por cero en la parte central
          var mid=all.Skip(10000).Take(48000).ToList(); int zc=0; for(int q=1;q<mid.Count;q++) if((mid[q-1]<0)!=(mid[q]<0)) zc++;
          double f=zc/2.0; if(Math.Abs(f-440)<8 && Math.Abs(r.Samples.Value-96000)<=1 && Awc.Streams(o2).Count==ss.Count) sineOk++; else if(errs.Count<8) errs["seno "+n.Path+" f="+f+" muestras="+r.Samples]=1;
        }catch(Exception e){ errs[e.Message]=errs.GetValueOrDefault(e.Message)+1; }
      }
    }
    Console.WriteLine($"AWC {files}, pistas {streams}, iguales al volver a escribirlas {same}; seno 440 Hz: {sineOk}/{sine} correctos ({sw.Elapsed.TotalSeconds:F0} s)");
    foreach(var e in errs.Take(8)) Console.WriteLine("  "+e.Key+" ×"+e.Value);
  }
}
