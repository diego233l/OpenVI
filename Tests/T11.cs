using System; using System.IO; using System.IO.Compression; using System.Linq; using System.Collections.Generic; using OpenVI.Core;
static class T11 {
  public static void Run(string gameDir, string exe, string work){
    Rpf9.Keys=Rpf9Keys.FromExecutable(File.ReadAllBytes(exe),"exe");
    Directory.CreateDirectory(work); var oiv=Path.Combine(work,"test.oiv"); File.Delete(oiv);
    using(var z=ZipFile.Open(oiv,ZipArchiveMode.Create)){
      void Put(string n,string t){ using var s=new StreamWriter(z.CreateEntry(n).Open()); s.Write(t);} 
      Put("assembly.xml",@"<?xml version='1.0' encoding='UTF-8'?><package version='2.2' target='Six'><metadata><name>Prueba OpenVI</name><version><major>1</major><minor>0</minor></version><author><displayName>OpenVI</displayName></author><description>Paquete de prueba</description></metadata>
<content><add source='suelto.txt'>prueba\suelto.txt</add>
<archive path='common.rpf' createIfNotExist='False' type='RPF9'><add source='nuevo.txt'>openvi\nuevo.txt</add><add source='content.xml'>content.xml</add><delete>setup2.xml</delete><xml path='content.xml'><add xpath='/CDataFileMgr__ContentsOfDataFileXml' append='Last'><dataFiles><Item>openvi</Item></dataFiles></add></xml></archive><text path='prueba\suelto.txt'><add>linea nueva</add><insert where='Before' line='suelto'>antes</insert></text></content></package>");
      Put("content/suelto.txt","suelto"); Put("content/nuevo.txt","nuevo dentro del rpf"); Put("content/content.xml","<CDataFileMgr__ContentsOfDataFileXml/>");
    }
    var p=OivPackage.Open(oiv);
    Console.WriteLine($"{p.Name} {p.Version} de {p.Author}: {p.CountFiles()} operaciones, no soportadas {p.Unsupported.Count}");
    var log=p.Install(gameDir, rel=>(Path.Combine(gameDir,rel), Path.Combine(work,"mods",rel)), rel=>Path.Combine(work,"mods",rel), null);
    foreach(var l in log) Console.WriteLine(l);
    var files=new List<VNode>(); var st=new Stack<VNode>(Rpf9.Parse(new FileSource(Path.Combine(work,"mods","common.rpf")),"c")); while(st.Count>0){ var n=st.Pop(); if(n.IsDir) foreach(var c in n.Children) st.Push(c); else files.Add(n);}
    Console.WriteLine("entradas "+files.Count);
    foreach(var n in files.Where(f=>f.Path.Contains("content.xml")||f.Path.Contains("nuevo")||f.Path.Contains("setup2"))) Console.WriteLine(n.Path+" = "+System.Text.Encoding.UTF8.GetString(n.GetBytes()).Substring(0,Math.Min(60,(int)n.Size)));
  }
}
