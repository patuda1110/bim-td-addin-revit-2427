using System;
using System.IO;
using System.Linq;
using System.Reflection;
using BimTd.Core;
using BimTd.Loader;
class ReloadBindingTests
{
    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (sender,e) => {
            var path=Path.Combine(args[2],new AssemblyName(e.Name).Name+".dll");
            return File.Exists(path)?Assembly.LoadFrom(path):null;
        };
        Run(args);
    }
    static void Run(string[] args)
    {
        using(var catalog=new EngineAssemblies()) RunWithCatalog(args,catalog);
    }
    static void RunWithCatalog(string[] args,EngineAssemblies catalog)
    {
        var old=catalog.Load(args[0]);var next=catalog.Load(args[1]);
        if(old==next || old.GetName().Name==next.GetName().Name)throw new Exception("Engine identities were unified.");
        var context=next.GetType("BimTd.Revit.ScriptContext",true);
        var root=Path.Combine(Path.GetTempPath(),"bimtd-reload-binding-"+Guid.NewGuid().ToString("N"));
        try
        {
            var compiler=new ScriptCompiler(new CompilerConfiguration{Runtime="net48",CacheRoot=root,AdditionalReferences=new[]{Path.Combine(args[2],"RevitAPI.dll"),Path.Combine(args[2],"RevitAPIUI.dll"),next.Location}});
            var result=compiler.Compile("using BimTd.Revit;public class BindingProbe {public static string Run(ScriptContext ctx){return typeof(ScriptContext).Assembly.GetName().Name;}}",()=>true);
            if(!result.success)throw new Exception(String.Join("\n",result.diagnostics));
            var probe=Assembly.Load(File.ReadAllBytes(result.AssemblyPath)).GetType("BindingProbe").GetMethod("Run");
            if(probe.GetParameters()[0].ParameterType!=context || (string)probe.Invoke(null,new object[]{null})!=next.GetName().Name)throw new Exception("Script resolved the old engine.");
            Console.WriteLine("PASS two real engine revisions load with distinct identities; compiled C# resolves the new ScriptContext assembly");
        }
        finally {Directory.Delete(root,true);}
    }
}
