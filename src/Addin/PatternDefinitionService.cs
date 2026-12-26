using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace BimTd.Revit
{
    internal sealed partial class PatternDefinitionService : IDisposable
    {
        private readonly UIDocument ui;
        private readonly Document document;
        private readonly Dictionary<string, PatternDefinition> known = new Dictionary<string, PatternDefinition>(StringComparer.Ordinal);
        private readonly PatternUndoHistory history = new PatternUndoHistory();
        private bool disposed;
        public bool CanUndo { get { return !disposed && history.CanUndo; } }

        public PatternDefinitionService(UIDocument ui)
        {
            if (ui == null) throw new ArgumentNullException("ui");
            this.ui = ui;
            document = ui.Document;
        }

        public IList<PatternDefinition> List(string classKey)
        {
            EnsureContext(false);
            if (!PatternDefinitionPolicy.IsClass(classKey)) throw new ArgumentException("Choose Line Styles, Line Patterns or Fill Patterns.", "classKey");
            var entries = Collect(classKey).Select(Describe).OrderBy(x => x.Group).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
            MarkUsage(classKey,entries);
            foreach (var id in known.Where(x => x.Value.ClassKey == classKey).Select(x => x.Key).ToList()) known.Remove(id);
            foreach (var entry in entries) known[entry.Id] = Copy(entry);
            return entries;
        }

        public PatternActionResult Rename(IList<PatternRename> requests)
        {
            bool materials = requests != null && requests.Count > 0 &&
                requests.All(request => request != null && request.ClassKey == PatternDefinitionPolicy.MaterialKey);
            return Execute(materials ? "Rename Materials" : "Rename Definitions", delegate(Transaction transaction)
            {
                var elements = materials
                    ? Collect(PatternDefinitionPolicy.MaterialKey).ToDictionary(x => IdText(x.Id), x => x, StringComparer.Ordinal)
                    : CollectAll();
                var current = elements.Values.Select(Describe).ToList();
                string error = PatternDefinitionPolicy.ValidateRename(current, requests);
                if (error != null) throw new InvalidOperationException(error);
                foreach (var request in requests) EnsureKnown(request.Id, request.ExpectedName, request.ClassKey, request.Group);
                var changes = requests.Where(x => x.ExpectedName != x.NewName).ToList();
                // Move every changed entry out of its original name before assigning final names, allowing swaps.
                var occupied = new HashSet<string>(current.Select(x => x.Name), StringComparer.OrdinalIgnoreCase);
                foreach (var request in requests) occupied.Add(request.NewName);
                foreach (var request in changes)
                {
                    string temporary;
                    do { temporary = "bimTD temporary " + Guid.NewGuid().ToString("N"); } while (!occupied.Add(temporary));
                    RenameDefinition(elements[request.Id], request, temporary);
                }
                foreach (var request in changes) RenameDefinition(elements[request.Id], request, request.NewName);
                return changes.Count;
            });
        }

        private static void RenameDefinition(DefinitionRef definition, PatternRename request, string name)
        {
            try { definition.Name = name; }
            catch (Exception error)
            {
                throw new InvalidOperationException("Revit could not rename \"" + request.ExpectedName + "\" to \""
                    + request.NewName + "\" (Element ID " + request.Id + "). " + error.Message, error);
            }
        }

        // The caller must show the selected names and IDs and obtain explicit confirmation before calling Delete.
        public PatternActionResult Delete(IList<PatternDefinition> selected)
        {
            return Execute("Delete Definitions", delegate(Transaction transaction)
            {
                var elements = CollectAll();
                var current = elements.Values.Select(Describe).ToList();
                if (selected!=null)
                    foreach (var key in selected.Where(x=>x!=null).Select(x=>x.ClassKey).Distinct())
                        MarkUsage(key,current.Where(x=>x.ClassKey==key).ToList());
                string error = PatternDefinitionPolicy.ValidateDelete(current, selected);
                if (error != null) throw new InvalidOperationException(error);
                foreach (var item in selected) EnsureKnown(item.Id, item.Name, item.ClassKey, item.Group);
                var ids = selected.Select(x => elements[x.Id].Id).ToList();
                // Capture only the graphics styles directly owned by selected line categories before deletion.
                var ownedIds = new HashSet<string>(StringComparer.Ordinal);
                foreach (var item in selected)
                {
                    var category = elements[item.Id].Category;
                    if (category == null) continue;
                    foreach (var type in new [] { GraphicsStyleType.Projection, GraphicsStyleType.Cut })
                    {
                        var graphics = category.GetGraphicsStyle(type);
                        if (graphics != null && graphics.GraphicsStyleCategory != null &&
                            graphics.GraphicsStyleCategory.Id.Equals(category.Id)) ownedIds.Add(IdText(graphics.Id));
                    }
                }
                var deleted = document.Delete(ids);
                error = PatternDefinitionPolicy.ValidateDeletedIds(selected.Select(x => x.Id), deleted.Select(IdText), ownedIds);
                if (error != null) throw new InvalidOperationException(error);
                return selected.Count;
            });
        }

        private PatternActionResult Execute(string title, Func<Transaction, int> action)
        {
            IPatternUndoScope pending = null;
            try
            {
                EnsureContext(true);
                pending = new RevitUndoScope(document, title);
                using (var transaction = new Transaction(document, title))
                {
                    var failures = new PatternFailures();
                    if (transaction.Start() != TransactionStatus.Started) return Failure("Revit could not start the definition transaction.");
                    transaction.SetFailureHandlingOptions(transaction.GetFailureHandlingOptions()
                        .SetFailuresPreprocessor(failures).SetClearAfterRollback(true).SetForcedModalHandling(false));
                    try
                    {
                        int changed = action(transaction);
                        if (changed == 0)
                        {
                            transaction.RollBack();
                            return new PatternActionResult { Success = true, Changed = 0, Message = "No definition names changed." };
                        }
                        // Some overrides are reset in place by Revit without deleting the referencing element.
                        // Keep the undo group open so any collateral change cancels the whole batch.
                        bool changedReferences=false;
                        EventHandler<Autodesk.Revit.DB.Events.DocumentChangedEventArgs> watch=(sender,args)=>{
                            if (document.Equals(args.GetDocument()) && args.GetModifiedElementIds().Count>0)
                                changedReferences=true;
                        };
                        TransactionStatus committed;
                        if (title=="Delete Definitions") document.Application.DocumentChanged+=watch;
                        try { committed=transaction.Commit(); }
                        finally { if (title=="Delete Definitions") document.Application.DocumentChanged-=watch; }
                        if (changedReferences) return Failure("A selected item is in use. Revit would change other elements. Nothing was deleted.");
                        if (committed != TransactionStatus.Committed)
                            return Failure("Revit did not commit the definition changes. " + failures.Message);
                        history.Record(pending, title, changed);
                        pending = null;
                        overrides=null; known.Clear();
                        return new PatternActionResult { Success = true, Changed = changed, Message = changed.ToString(CultureInfo.InvariantCulture) + " definition(s) changed." };
                    }
                    catch
                    {
                        if (transaction.GetStatus() == TransactionStatus.Started) transaction.RollBack();
                        throw;
                    }
                }
            }
            catch (Exception ex) { return Failure("Definition changes were not completed. " + ex.Message); }
            finally
            {
                if (pending != null)
                {
                    try { pending.RollBack(); }
                    finally { pending.Dispose(); }
                }
            }
        }

        public PatternActionResult Undo()
        {
            try
            {
                EnsureContext(true);
                var result = history.Undo();
                if (result.Success) { overrides=null; known.Clear(); }
                return result;
            }
            catch (Exception ex) { return Failure("Unable to undo the last Pattern change. " + ex.Message); }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try { history.Complete(); }
            finally { history.Dispose(); }
        }

        private sealed class RevitUndoScope : IPatternUndoScope
        {
            readonly TransactionGroup group;
            internal RevitUndoScope(Document document, string title)
            {
                group = new TransactionGroup(document, "Pattern - " + title);
                try
                {
                    if (group.Start() != TransactionStatus.Started) throw new InvalidOperationException("Revit could not start the Pattern undo group.");
                }
                catch { group.Dispose(); throw; }
            }
            public void Commit()
            {
                if (group.Commit() != TransactionStatus.Committed) throw new InvalidOperationException("Revit could not finalize the Pattern changes.");
            }
            public void RollBack()
            {
                if (group.RollBack() != TransactionStatus.RolledBack) throw new InvalidOperationException("Revit did not undo the Pattern change.");
            }
            public void Dispose() { group.Dispose(); }
        }

        private static PatternActionResult Failure(string message)
        {
            return new PatternActionResult { Success = false, Changed = 0, Message = message };
        }

        private void EnsureContext(bool write)
        {
            if (disposed) throw new InvalidOperationException("The Pattern session is closed. Reopen Pattern.");
            if (document == null || !document.IsValidObject || ui.Application.ActiveUIDocument == null ||
                !ui.Application.ActiveUIDocument.Document.Equals(document))
                throw new InvalidOperationException("The active document changed. Reopen Pattern.");
            if (write && (document.IsReadOnly || document.IsLinked || document.IsModifiable))
                throw new InvalidOperationException("The document cannot be edited now. Finish the active operation and try again.");
        }

        private void EnsureKnown(string id, string name, string classKey, string group)
        {
            PatternDefinition snapshot;
            if (!known.TryGetValue(id, out snapshot) || snapshot.Name != name || snapshot.ClassKey != classKey || snapshot.Group != group || snapshot.Protected)
                throw new InvalidOperationException("The selected definition was not in the current list. Refresh the list and try again.");
        }

        private IList<DefinitionRef> Collect(string classKey)
        {
            if (classKey == "style")
            {
                var lines = document.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);
                return lines.SubCategories.Cast<Category>().Select(x => new DefinitionRef { Category = x, Element = document.GetElement(x.Id) }).ToList();
            }
            var elementClass = classKey == PatternDefinitionPolicy.MaterialKey ? typeof(Material) :
                classKey == "fill" ? typeof(FillPatternElement) : typeof(LinePatternElement);
            using (var collector = new FilteredElementCollector(document))
                return collector.OfClass(elementClass)
                    .ToElements().Select(x => new DefinitionRef { Element = x }).ToList();
        }

        private Dictionary<string, DefinitionRef> CollectAll()
        {
            return Collect("fill").Concat(Collect("line")).Concat(Collect("style")).ToDictionary(x => IdText(x.Id), x => x, StringComparer.Ordinal);
        }

        private static PatternDefinition Describe(DefinitionRef definition)
        {
            if (definition.Category != null)
            {
                var category = definition.Category;
                bool protectedStyle = PatternDefinitionPolicy.IsSystemLineStyle(IdText(category.Id), category.Name);
                return new PatternDefinition { Id = IdText(category.Id), Name = category.Name, ClassKey = "style", Group = "Line Styles",
                    Details = "", Protected = protectedStyle, ProtectedReason = protectedStyle ? "This system line style is protected." : "" };
            }
            var element = definition.Element;
            var material = element as Material;
            if (material != null)
            {
                var description = material.get_Parameter(BuiltInParameter.ALL_MODEL_DESCRIPTION);
                return new PatternDefinition { Id = IdText(material.Id), Name = material.Name, ClassKey = PatternDefinitionPolicy.MaterialKey,
                    Group = material.MaterialClass ?? "", Details = description == null ? "" : description.AsString() ?? "" };
            }
            var fill = element as FillPatternElement;
            if (fill != null)
            {
                using (var pattern = fill.GetFillPattern())
                    return new PatternDefinition { Id = IdText(fill.Id), Name = fill.Name, ClassKey = "fill", Group = pattern.Target.ToString(),
                        Details = pattern.IsSolidFill ? "Solid fill" : pattern.GridCount.ToString(CultureInfo.InvariantCulture) + " grid(s)",
                        Protected = pattern.IsSolidFill, ProtectedReason = pattern.IsSolidFill ? "Solid Fill is a protected system pattern." : "" };
            }
            var line = element as LinePatternElement;
            if (line == null) throw new InvalidOperationException("Unsupported pattern definition class.");
            using (var pattern = line.GetLinePattern())
            {
                var segments = pattern.GetSegments();
                try { return new PatternDefinition { Id = IdText(line.Id), Name = line.Name, ClassKey = "line", Group = "Line", Details = segments.Count.ToString(CultureInfo.InvariantCulture) + " segment(s)", ProtectedReason = "" }; }
                finally { foreach (var segment in segments) segment.Dispose(); }
            }
        }

        private sealed class DefinitionRef
        {
            public Category Category;
            public Element Element;
            public ElementId Id { get { return Category != null ? Category.Id : Element.Id; } }
            public string Name
            {
                set
                {
                    // Category.Name is read-only in Revit 2023; its category-ID element exposes the supported name setter.
                    if (Element == null) throw new InvalidOperationException("The definition cannot be renamed. Refresh the list and try again.");
                    var fill = Element as FillPatternElement;
                    if (fill != null && value.IndexOf(':') >= 0)
                    {
                        // The generic element setter rejects colons that are valid in fill pattern names.
                        using (var pattern = fill.GetFillPattern())
                        {
                            pattern.Name = value;
                            fill.SetFillPattern(pattern);
                        }
                        return;
                    }
                    Element.Name = value;
                }
            }
        }

        private static string IdText(ElementId id)
        {
#if REVIT2022 || REVIT2023
            return id.IntegerValue.ToString(CultureInfo.InvariantCulture);
#else
            return id.Value.ToString(CultureInfo.InvariantCulture);
#endif
        }

        private static PatternDefinition Copy(PatternDefinition value)
        {
            return new PatternDefinition { Id = value.Id, Name = value.Name, ClassKey = value.ClassKey, Group = value.Group,
                Details = value.Details, InUse = value.InUse, Protected = value.Protected, ProtectedReason = value.ProtectedReason };
        }

        private sealed class PatternFailures : IFailuresPreprocessor
        {
            public string Message { get; private set; }
            public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor)
            {
                var messages = accessor.GetFailureMessages();
                if (messages.Count == 0) return FailureProcessingResult.Continue;
                Message = String.Join(" ", messages.Select(x => x.GetDescriptionText()).Distinct());
                return FailureProcessingResult.ProceedWithRollBack;
            }
        }
    }
}
