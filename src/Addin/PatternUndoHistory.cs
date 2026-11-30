using System;
using System.Collections.Generic;

namespace BimTd.Revit
{
    internal interface IPatternUndoScope : IDisposable
    {
        void Commit();
        void RollBack();
    }

    internal sealed class PatternUndoHistory : IDisposable
    {
        sealed class Entry
        {
            internal IPatternUndoScope Scope;
            internal string Title;
            internal int Count;
        }
        readonly Stack<Entry> entries = new Stack<Entry>();
        internal bool CanUndo { get { return entries.Count > 0; } }
        internal void Record(IPatternUndoScope scope, string title, int count)
        {
            if (scope == null) throw new ArgumentNullException("scope");
            if (count <= 0) throw new ArgumentOutOfRangeException("count");
            entries.Push(new Entry { Scope = scope, Title = title, Count = count });
        }
        internal PatternActionResult Undo()
        {
            if (!CanUndo) return new PatternActionResult { Message = "No Pattern changes to undo." };
            var entry = entries.Peek();
            try { entry.Scope.RollBack(); }
            catch (Exception ex) { return new PatternActionResult { Message = "Unable to undo the last Pattern change. " + ex.Message }; }
            entries.Pop(); entry.Scope.Dispose();
            return new PatternActionResult { Success = true, Changed = entry.Count, Message = "Undid " + entry.Title + " (" + entry.Count + " definitions)." };
        }
        internal void Complete()
        {
            while (CanUndo)
            {
                var entry = entries.Peek();
                entry.Scope.Commit();
                entries.Pop(); entry.Scope.Dispose();
            }
        }
        public void Dispose()
        {
            var errors = new List<Exception>();
            while (CanUndo)
            {
                var entry = entries.Pop();
                try { entry.Scope.RollBack(); } catch (Exception ex) { errors.Add(ex); }
                try { entry.Scope.Dispose(); } catch (Exception ex) { errors.Add(ex); }
            }
            if (errors.Count > 0) throw new AggregateException("Unable to close the Pattern undo session.", errors);
        }
    }
}
