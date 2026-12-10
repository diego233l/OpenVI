using System; using System.IO; using System.Linq; using OpenVI.Core; using Concentus;
static class T6 {
  public static void Run(string rpf, string exe, string outDir){
    Directory.CreateDirectory(outDir);
    Rpf9.Keys=Rpf9Keys.FromExecutable(File.ReadAllBytes(exe),"exe");
    var root=VNode.Loose(rpf); var q=new System.Collections.Generic.Queue<VNode>(); q.Enqueue(root); int n=0, ok=0, saved=0;
    while(q.Count>0){ var a=q.Dequeue(); var kids=Archives.Open(a); foreach(var k in kids) k.Parent=a;
      var st=new System.Collections.Generic.Stack<VNode>(kids);
      while(st.Count>0){ var e=st.Pop(); if(e.IsDir){ foreach(var c in e.Children) st.Push(c); continue; } if(e.IsArchive){ q.Enqueue(e); continue; }
        if(e.Ext!="awc") continue; n++;
        try{ var b=e.GetBytes(); var s=Awc.Streams(b); ok++;
          if(saved<3 && s.Count>0){ var x=s.OrderByDescending(z=>z.Packets.Count).First(); var dec=OpusCodecFactory.CreateDecoder(48000,x.Channels); var buf=new short[5760*x.Channels]; var pcm=new System.Collections.Generic.List<short>();
            foreach(var p in x.Packets){ int m=dec.Decode(p,buf,5760,false); pcm.AddRange(buf.Take(m*x.Channels)); }
            File.WriteAllBytes(Path.Combine(outDir,$"{saved}_{e.Name}.wav"),Awc.Wav(pcm.ToArray(),x.Channels)); File.WriteAllBytes(Path.Combine(outDir,$"{saved}_{e.Name}.opus"),Awc.OggOpus(x)); saved++;
            Console.WriteLine($"{e.Path}: {s.Count} pistas, {x.Name} {x.Seconds:0.0}s ch{x.Channels} pcm {pcm.Count}"); }
        }catch(Exception ex){ Console.WriteLine("ERR "+e.Path+": "+ex.Message); }
      }
    }
    Console.WriteLine($"AWC: {ok}/{n} OK");
  }
}
