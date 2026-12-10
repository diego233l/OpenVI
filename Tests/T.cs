using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Security.Cryptography; using OpenVI.Core;
static class T {
  static void Walk(System.Collections.Generic.List<VNode> l, Action<VNode> f){ foreach(var n in l){ if(n.IsDir) Walk(n.Children,f); else f(n);} }
  static void Main(string[] a){ if(a[0]=="saferel"){ foreach(var rr in new[]{"data\\x.meta","x64/a.rpf","..\\..\\Windows\\a.dll","C:\\a.txt","\\\\srv\\s\\a","a\\..\\..\\b","a/./b"}){ try{ Console.WriteLine(rr+" -> "+OivPackage.SafeRel(rr)); }catch(Exception){ Console.WriteLine(rr+" -> RECHAZADA"); } } return; } if(a[0]=="texttable"){ T15.Run(a[1],a[2]); return; } if(a[0]=="selfttpf"){ T14.SelfTtpf(a[1],a[2],a[3]); return; } if(a[0]=="rebuildrpf"){ T14.RebuildRpf(a[1],a[2],a[3]); return; } if(a[0]=="ttpfw"){ T13.Run(a[1],a[2]); return; } if(a[0]=="modeltex"){ T12.Run(a[1],a[2],a[3],int.Parse(a[4])); return; } if(a[0]=="oiv"){ T11.Run(a[1],a[2],a[3]); return; } if(a[0]=="retex"){ T10.Run(a[1],a[2],a[3]); return; } if(a[0]=="nested"){ T9.Run(a[1],a[2],a[3]); return; } if(a[0]=="write"){ T8.Run(a[1],a[2],a[3]); return; } if(a[0]=="models"){ T7.Run(a[1],a[2],a[3],int.Parse(a[4])); return; } if(a[0]=="awc"){ T6.Run(a[1],a[2],a[3]); return; } if(a[0]=="sel"){ T5.Run(a[1],a[2],a[3],int.Parse(a[4])); return; } if(a[0]=="full"){ T4.Run(a[1],a[2],a[3],int.Parse(a[4]),a[5]); return; } if(a[0]=="bc6"){ var d=File.ReadAllBytes(a[1]); var img=Bc.Decode("BC6H",d,0,64,64); var raw=new System.Collections.Generic.List<byte>(); var h=new ushort[48]; for(int b=0;b<256;b++){ Bc6h.Block(d,b*16,h,0); foreach(var x in h) raw.AddRange(BitConverter.GetBytes(Bc6h.Half(x))); } File.WriteAllBytes(a[2],raw.ToArray()); return; } if(a[0]=="names"){ T3.Names(a[1],a[2],a.Skip(3).ToArray()); return; } if(a[0]=="ttpf"){ T2.Ttpf(a[1],a[2],int.Parse(a[3])); return; }
    var sw=System.Diagnostics.Stopwatch.StartNew();
    Rpf9.Keys = Rpf9Keys.FromExecutable(File.ReadAllBytes(a[0]),"exe"); Console.WriteLine($"keys {Rpf9.Keys.Keys.Count} {Rpf9.Keys.EncKeys.Count} sets {Rpf9.Keys.Sets.Count} {sw.ElapsedMilliseconds}ms");
    Rpf9.Keys.Save("/tmp/k.bin"); Rpf9.Keys = Rpf9Keys.Load("/tmp/k.bin"); Console.WriteLine("reload ok " + (Rpf9.Keys!=null));
    sw.Restart(); var root = VNode.Loose(a[1]); var kids = Archives.Open(root); Console.WriteLine($"parsed {sw.ElapsedMilliseconds}ms");
    int files=0, named=0, ok=0; var fails=new System.Collections.Generic.Dictionary<string,int>(); var sb=new System.Text.StringBuilder();
    Walk(kids, n=>{ files++; if(!n.Path.Contains("(sin nombre)")) named++; try{ var b=n.GetBytes(); ok++; sb.Append(n.Hash+" "+Convert.ToHexString(SHA1.HashData(b))+"\n"); }catch(Exception e){ fails[e.Message]=fails.GetValueOrDefault(e.Message)+1; } });
    Console.WriteLine($"files {files} named {named} read {ok} fails {string.Join(";",fails.Select(x=>x.Key+"="+x.Value))}");
    File.WriteAllText("/tmp/cs_hashes.txt", sb.ToString());
    // RPF7 sample
    var s = Archives.Open(VNode.Loose(a[2])); var ytd=s.First(x=>x.Name=="stream").Children[0];
    var r = Rsc.Parse(ytd.GetBytes()); var tx = Rsc.FindTextures(r,"ytd");
    foreach(var t in tx){ var px=t.DecodeMip(0,out int w,out int h); Console.WriteLine($"{t.Name} {w}x{h} {t.Fmt} center {px[((h/2)*w+w/2)*4]},{px[((h/2)*w+w/2)*4+1]},{px[((h/2)*w+w/2)*4+2]}"); File.WriteAllBytes("/tmp/cs_"+t.Name+".dds", Dds.Build(t)); }
    var meta = s.First(x=>x.Name=="data").Children[0]; Console.WriteLine(System.Text.Encoding.UTF8.GetString(meta.GetBytes()).Substring(0,60));
    var inner = s.First(x=>x.Name=="extra").Children[0]; inner.Path="interno.rpf"; Console.WriteLine(System.Text.Encoding.UTF8.GetString(Archives.Open(inner)[0].GetBytes()).Trim());
  }
}
