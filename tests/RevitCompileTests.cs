using System;
using System.IO;
using BimTd.Core;
class RevitCompileTests
{
    static void Main(string[] args)
    {
        string root=Path.Combine(Path.GetTempPath(),"bimtd-revit-compile-"+Guid.NewGuid().ToString("N"));
        try {
            var compiler=new ScriptCompiler(new CompilerConfiguration {CacheRoot=root,Runtime="net48",AdditionalReferences=new[]{args[0],args[1],args[2]}});
            foreach(string body in new[]{"return new { title=doc.Title, wallCount=new FilteredElementCollector(doc).OfClass(typeof(Wall)).GetElementCount() };","var count=0; foreach(var wall in new FilteredElementCollector(doc).OfClass(typeof(Wall))) {ctx.CheckCancellation();count++;} return new {count};"}){
                string source="using System;using System.Linq;using Autodesk.Revit.DB;using BimTd.Revit; public class CompileProbe {public static object Run(ScriptContext ctx) {var doc=ctx.Doc;"+body+"}}";
                var result=compiler.Compile(source,()=>true);
                if(!result.success)throw new Exception(String.Join("\n",result.diagnostics));
            }
            Console.WriteLine("PASS actual Revit2023 references: ScriptContext, collectors, anonymous results, cooperative cancellation");
        } finally {if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
