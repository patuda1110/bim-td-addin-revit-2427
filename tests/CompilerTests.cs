using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BimTd.Core;
class CompilerTests
{
    static void Check(bool ok,string label){if(!ok)throw new Exception(label);}
    static void Main()
    {
        string root=Path.Combine(Path.GetTempPath(),"bimtd-compiler-"+Guid.NewGuid().ToString("N"));
        try {
            var input=RuntimeJson.Parse("{\"count\":7,\"items\":[true,null,{\"title\":\"Tiếng Việt\"}]}");
            var round=(Dictionary<string,object>)RuntimeJson.Parse(RuntimeJson.Stringify(input));
            Check(Convert.ToInt32(round["count"])==7,"JSON round trip");
            var anon=(Dictionary<string,object>)RuntimeJson.Parse(RuntimeJson.Stringify(new{title="Revit",numbers=new[]{1,2}}));
            Check((string)anon["title"]=="Revit","Anonymous result supported");
            bool unsupported=false;try{RuntimeJson.Stringify(new FileInfo("x"));}catch(ArgumentException){unsupported=true;}Check(unsupported,"Reject accidental API/object graph serialization");
            bool invalidNumber=false;try{RuntimeJson.Stringify(Double.NaN);}catch(ArgumentException){invalidNumber=true;}Check(invalidNumber,"Nonfinite JSON rejected");
            object[] cycle=new object[1];cycle[0]=cycle;bool cyclic=false;try{RuntimeJson.Stringify(cycle);}catch(ArgumentException){cyclic=true;}Check(cyclic,"Cycles bounded");
            var config=new CompilerConfiguration{CacheRoot=root,
#if NETFRAMEWORK
                Runtime="net48",
#else
                Runtime="net10.0-windows",
#endif
                AdditionalReferences=new string[0]};
            var compiler=new ScriptCompiler(config);
            var success=compiler.Compile("public static class TestSnippet { public static int Run() { return 2 + 2; } }",()=>true);
            Check(success.success,"Valid source compiles: "+String.Join("\n",success.diagnostics??new string[0]));
            var assembly=Assembly.Load(File.ReadAllBytes(success.AssemblyPath));
            Check((int)assembly.GetType("TestSnippet").GetMethod("Run").Invoke(null,null)==4,"Compiled output executable");
            var cached=compiler.Compile("public static class TestSnippet { public static int Run() { return 2 + 2; } }",()=>true);
            Check(cached.success&&cached.sourceHash==success.sourceHash&&cached.cacheHit,"Repeat compilation reuses hash");
            var invalid=compiler.Compile("this is invalid C#",()=>true);Check(!invalid.success&&invalid.diagnostics.Length>0,"Syntax failure reported without execution");
            string marker=Path.Combine(root,"must-not-exist.txt");
            string code="public class NeverRun { static NeverRun(){System.IO.File.WriteAllText(@\""+marker+"\",\"executed\");} public static int Run(){return 1;} }";
            var only=compiler.Compile(code,()=>true);Check(only.success&&!File.Exists(marker),"Compile-only does not load/run user code");
            var canceled=compiler.Compile("public class Canceled {}",()=>false);Check(!canceled.success,"Canceled request never compiles/runs");
            Check(Directory.GetDirectories(root).Length==2,"Failed compilation leaves no durable cache/staging directory");
            Check(new DirectoryInfo(root).GetAccessControl().AreAccessRulesProtected,"Compiler cache ACL is private");
            var read=new BridgeRequest{operation="execute_csharp",compileOnly=true};
            var execute=new BridgeRequest{operation="execute_csharp",compileOnly=false};
            Check(!RequestPolicy.MayMutate(read)&&RequestPolicy.MayMutate(execute),"All execution modes are conservatively mutation-capable");
            Check(!RequestPolicy.MayMutate(new BridgeRequest{operation="execute_csharp"}),"Missing compileOnly is compile only");
            Check(RequestPolicy.MayMutate(new BridgeRequest{operation="post_command",execute=true}),"Posting command may mutate");
            var registry=new DocumentKeyStore<object>();var firstDoc=new object();var secondDoc=new object();
            string firstKey=registry.Get(firstDoc);Check(firstKey==registry.Get(firstDoc),"Document key stable while open");
            Check(firstKey!=registry.Get(secondDoc),"Same file/title in a new document gets a new identity");
            registry.Forget(firstDoc);Check(firstKey!=registry.Get(firstDoc),"Close invalidates stale document key");
            var huge=new BridgeData{committed=true,effectOccurred=true,execution=new ExecutionInfo{resultJson=new string('漢',400000)}};
            bool sizeRejected=false;try{WireBudget.EnsureFits("id",huge);}catch(ArgumentException){sizeRejected=true;}Check(sizeRejected,"Actual UTF8 envelope checked before commit");
            var small=WireBudget.Fit(BridgeResponse.Success("id",huge));Check(small.ok&&small.result.committed&&small.result.effectOccurred,"Oversized known write does not become a false no-effect SIZE error");
            using(var queue=new UiRequestQueue()){
                var one=queue.Enqueue(new BridgeRequest{id="post",operation="post_command",deadlineUnixMs=Clock.UnixMilliseconds+5000});
                var two=queue.Enqueue(new BridgeRequest{id="script",operation="execute_csharp",deadlineUnixMs=Clock.UnixMilliseconds+5000});int count=0;
                bool yielded=queue.Drain(r=>{count++;return BridgeResponse.Success(r.id,new BridgeData{posted=r.id=="post"});});
                Check(yielded&&count==1&&one.IsCompleted&&!two.IsCompleted&&queue.HasPending,"Posted ribbon yields before next queued task");
                queue.Drain(r=>BridgeResponse.Success(r.id,new BridgeData()));Check(two.IsCompleted&&!queue.HasPending,"Later event resumes pending task");
            }
            Console.WriteLine("PASS Compiler: JSON, actual C# compilation/execution, compile-only, cache, diagnostics, ACL, mutation policy");
        } finally {if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}
