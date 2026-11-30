using System;
using System.Collections.Generic;
using BimTd.Revit;
class PatternUndoTests
{
    sealed class Scope : IPatternUndoScope
    {
        readonly string name; readonly Stack<Scope> stack; readonly List<string> log;
        internal bool FailCommit, FailRollback;
        public Scope(string name, Stack<Scope> stack, List<string> log) { this.name=name;this.stack=stack;this.log=log;stack.Push(this); }
        void Finish(string action) { if(stack.Peek()!=this)throw new Exception("Wrong scope order");stack.Pop();log.Add(action+name); }
        public void Commit() { if(FailCommit)throw new Exception("Commit failed");Finish("commit:"); }
        public void RollBack() { if(FailRollback)throw new Exception("Rollback failed");Finish("undo:"); }
        public void Dispose() { log.Add("dispose:"+name); }
    }
    static int checks;
    static void Check(bool ok,string message) {checks++;if(!ok)throw new Exception(message);}
    static int Main()
    {
        var stack=new Stack<Scope>();var log=new List<string>();
        using(var history=new PatternUndoHistory()) {
            Check(!history.CanUndo&&!history.Undo().Success,"empty history is safe");
            history.Record(new Scope("delete1",stack,log),"Delete Definitions",2);
            history.Record(new Scope("delete2",stack,log),"Delete Definitions",3);
            var result=history.Undo();Check(result.Success&&result.Changed==3&&history.CanUndo&&stack.Count==1,"Undo restores only newest batch");
            Check(log[0]=="undo:delete2"&&log[1]=="dispose:delete2","Undo scope rolls back before disposal");
            result=history.Undo();Check(result.Success&&result.Changed==2&&!history.CanUndo&&stack.Count==0,"repeated Undo restores earlier batch");
        }
        log.Clear();
        using(var history=new PatternUndoHistory()) {
            history.Record(new Scope("delete",stack,log),"Delete Definitions",1);
            history.Record(new Scope("rename",stack,log),"Rename Definitions",2);
            Check(history.Undo().Message.Contains("Rename Definitions"),"mixed changes undo in order");
            history.Complete();Check(!history.CanUndo&&stack.Count==0,"Complete closes remaining scopes");
            Check(log[2]=="commit:delete","closing commits completed edits without rolling them back");
        }
        log.Clear();
        using(var history=new PatternUndoHistory()) {
            history.Record(new Scope("first",stack,log),"Delete Definitions",1);
            history.Record(new Scope("second",stack,log),"Delete Definitions",1);
            history.Complete();Check(log[0]=="commit:second"&&log[2]=="commit:first","Complete commits nested scopes inside out");
        }
        log.Clear();
        using(var history=new PatternUndoHistory()) {
            var scope=new Scope("retry",stack,log){FailRollback=true};history.Record(scope,"Delete Definitions",1);
            Check(!history.Undo().Success&&history.CanUndo&&stack.Count==1,"failed rollback preserves history");
            scope.FailRollback=false;Check(history.Undo().Success&&!history.CanUndo,"rollback error does not lose entry");
        }
        log.Clear();
        var failed=new PatternUndoHistory();var failingScope=new Scope("failed",stack,log){FailCommit=true};failed.Record(failingScope,"Delete Definitions",1);
        try{failed.Complete();throw new Exception("Expected failure");}catch(Exception ex){Check(ex.Message=="Commit failed"&&failed.CanUndo,"failed commit keeps scope for cleanup");}
        failed.Dispose();Check(stack.Count==0&&log[0]=="undo:failed","failed finalization rolls back remaining work");
        Console.WriteLine("Pattern Undo: "+checks+" checks passed.");return 0;
    }
}
