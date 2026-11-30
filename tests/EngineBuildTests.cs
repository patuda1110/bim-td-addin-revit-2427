using System;
using System.IO;
using System.Reflection;
using BimTd.Loader;
class EngineBuildTests
{
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
    static void Reject(Action action,string name){try{action();}catch(InvalidDataException){Console.WriteLine("PASS "+name);return;}throw new Exception(name);}
    static void Main(string[] args)
    {
        var actual=EngineBuild.Read(args[0],2023,"net48");
        Check(File.Exists(actual.AssemblyPath),"real build metadata accepted");
        Reject(()=>EngineBuild.Read(args[0],2022,"net48"),"wrong Revit year rejected");
        Reject(()=>EngineBuild.Read(args[0],2023,"net8.0-windows"),"wrong runtime rejected");
        var root=Path.Combine(Path.GetTempPath(),"bimtd-build-reader-"+Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            var destination=Path.Combine(root,actual.assemblyFile);Directory.CreateDirectory(Path.GetDirectoryName(destination));File.Copy(actual.AssemblyPath,destination);
            var metadata=File.ReadAllText(Path.Combine(args[0],"build-info.json"));
            File.WriteAllText(Path.Combine(root,"build-info.json"),metadata.Replace(actual.sha256,new string('0',64)));
            Reject(()=>EngineBuild.Read(root,2023,"net48"),"tampered checksum rejected");
            File.WriteAllText(Path.Combine(root,"build-info.json"),metadata.Replace(actual.assemblyFile.Replace("\\","\\\\"),"..\\\\outside.dll"));
            Reject(()=>EngineBuild.Read(root,2023,"net48"),"path traversal rejected");
        }
        finally {Directory.Delete(root,true);}
    }
}
