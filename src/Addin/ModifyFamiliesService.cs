using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Autodesk.Revit.DB;

namespace BimTd.Revit
{
    internal sealed class ModifyFamilyCategory
    {
        internal ModifyFamilyCategory(ElementId id, string name) { Id = id; Name = name; }
        public ElementId Id { get; private set; }
        public string Name { get; private set; }
    }

    internal sealed class ModifyFamilyRow : INotifyPropertyChanged
    {
        string name;
        ModifyFamilyCategory category;
        bool matchesRevitSelection;

        internal ModifyFamilyRow(ElementId id, string name, ModifyFamilyCategory category, bool canRename,
            bool canChangeCategory, string editHint, bool isInPlace = false)
        {
            Id = id;
            OriginalName = this.name = name;
            OriginalCategory = this.category = category;
            CanRename = canRename;
            CanChangeCategory = canChangeCategory;
            EditHint = editHint;
            IsInPlace = isInPlace;
        }

        internal ElementId Id { get; private set; }
        internal string OriginalName { get; private set; }
        internal ModifyFamilyCategory OriginalCategory { get; private set; }
        internal bool IsInPlace { get; private set; }
        public string Kind { get { return IsInPlace ? "Model In-Place" : "Loadable Family"; } }
        public bool MatchesRevitSelection
        {
            get { return matchesRevitSelection; }
            internal set
            {
                if (matchesRevitSelection == value) return;
                matchesRevitSelection = value;
                Notify("MatchesRevitSelection");
            }
        }
        public bool CanRename { get; private set; }
        public bool CanChangeCategory { get; private set; }
        public string EditHint { get; private set; }
        public string Category { get { return category.Name; } }
        public string Name
        {
            get { return name; }
            set
            {
                if (name == value) return;
                name = value;
                Notify("Name");
            }
        }
        internal string ProposedName { get { return name == OriginalName ? OriginalName : (name ?? "").Trim(); } }
        internal bool Changed { get { return OriginalName != ProposedName || OriginalCategory.Id != category.Id; } }
        internal void SetCategory(ModifyFamilyCategory value)
        {
            if (category.Id == value.Id) return;
            category = value;
            Notify("Category");
        }
        internal ModifyFamilyChange ToChange() { return new ModifyFamilyChange(this, category); }

        public event PropertyChangedEventHandler PropertyChanged;
        void Notify(string property)
        {
            var handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs(property));
        }
    }

    internal sealed class ModifyFamilyChange
    {
        internal ModifyFamilyChange(ModifyFamilyRow row, ModifyFamilyCategory target)
        {
            Id = row.Id;
            OriginalName = row.OriginalName;
            OriginalCategory = row.OriginalCategory;
            NewName = row.ProposedName;
            NewCategory = target;
        }
        internal readonly ElementId Id;
        internal readonly string OriginalName, NewName;
        internal readonly ModifyFamilyCategory OriginalCategory, NewCategory;
        internal bool ChangesCategory { get { return OriginalCategory.Id != NewCategory.Id; } }
        public string Name { get { return OriginalName == NewName ? NewName : OriginalName + " → " + NewName; } }
        public string Category { get { return ChangesCategory ? OriginalCategory.Name + " → " + NewCategory.Name : NewCategory.Name; } }
    }

    internal sealed class ModifyFamiliesService
    {
        readonly Document document;

        internal ModifyFamiliesService(Document document) { this.document = document; }

        internal IList<ModifyFamilyRow> List()
        {
            var rows = new List<ModifyFamilyRow>();
            foreach (var family in ProjectFamilies().Where(family => family.IsUserCreated || family.IsInPlace))
            {
                bool rename = !document.IsReadOnly && CanRename(family);
                bool category = !document.IsReadOnly && CanChangeCategory(family);
                string hint = document.IsReadOnly ? "Rename and Change Category require a writable project."
                    : family.IsInPlace ? "Change Category is unavailable for Model In-Place. Use Convert In-Place to choose a category."
                    : rename ? null : "Revit marks this family as non-editable. Rename and Change Category are unavailable.";
                rows.Add(new ModifyFamilyRow(family.Id, family.Name, CategoryInfo(family.FamilyCategory), rename, category,
                    hint, family.IsInPlace));
            }

            return rows.OrderBy(row => row.Category, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        internal IList<ModifyFamilyCategory> Categories(IEnumerable<ModifyFamilyRow> selection)
        {
            var families = selection.Select(row => document.GetElement(row.Id) as Family).ToArray();
            if (families.Length == 0 || families.Any(family => !CanChangeCategory(family))) return new ModifyFamilyCategory[0];
            return document.Settings.Categories.Cast<Category>().Concat(families.Select(family => family.FamilyCategory))
                .Where(category => category != null && category.Parent == null)
                .GroupBy(category => category.Id).Select(group => group.First())
                .Where(category => families.All(family => family.FamilyCategoryId == category.Id || family.IsAppropriateCategoryId(category.Id)))
                .Select(CategoryInfo).OrderBy(category => category.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        }

        internal void Validate(IList<ModifyFamilyChange> changes)
        {
            CheckChanges(changes);
        }

        Dictionary<ElementId, Family> CheckChanges(IList<ModifyFamilyChange> changes)
        {
            if (!document.IsValidObject || document.IsReadOnly || document.IsModifiable || document.IsFamilyDocument)
                throw new InvalidOperationException("Open a writable project and finish any active operation.");
            var families = ProjectFamilies().ToDictionary(family => family.Id);
            var requestedIds = new HashSet<ElementId>(changes.Select(change => change.Id));
            if (requestedIds.Count != changes.Count) throw new InvalidOperationException("A family was listed more than once.");
            var remainingNames = new HashSet<string>(families.Values.Where(family => !requestedIds.Contains(family.Id))
                .Select(family => family.Name), StringComparer.OrdinalIgnoreCase);
            foreach (var change in changes)
            {
                Family family;
                if (!families.TryGetValue(change.Id, out family) || family.Name != change.OriginalName ||
                    family.FamilyCategoryId != change.OriginalCategory.Id)
                    throw new InvalidOperationException("The project family changed. Reopen Modify Families to refresh it: " + change.OriginalName);
                if (!CanRename(family) || (change.ChangesCategory && (!CanChangeCategory(family) ||
                    !family.IsAppropriateCategoryId(change.NewCategory.Id))))
                    throw new InvalidOperationException("Revit does not allow the requested change for " + family.Name + ".");
                if (string.IsNullOrWhiteSpace(change.NewName) || !NamingUtils.IsValidName(change.NewName))
                    throw new InvalidOperationException("Enter a valid Revit family name for " + family.Name + ".");
                if (!remainingNames.Add(change.NewName))
                    throw new InvalidOperationException("A family already uses the name \"" + change.NewName + "\".");
            }
            return families;
        }

        internal int Apply(IList<ModifyFamilyChange> changes)
        {
            if (changes.Count == 0) return 0;
            var families = CheckChanges(changes);
            var categoryChanges = changes.Where(change => change.ChangesCategory).ToArray();
            var typeIds = new HashSet<ElementId>(categoryChanges
                .SelectMany(change => families[change.Id].GetFamilySymbolIds()));
            var placed = PlacedTypes(typeIds);
            var expectedFamilyIds = new HashSet<ElementId>(families.Keys);
            var occupiedNames = new HashSet<string>(families.Values.Select(family => family.Name)
                .Concat(changes.Select(change => change.NewName)), StringComparer.OrdinalIgnoreCase);
            using (var group = new TransactionGroup(document, "Modify Families"))
            {
                if (group.Start() != TransactionStatus.Started)
                    throw new InvalidOperationException("Revit could not start Modify Families.");
                try
                {
                    // Temporary unique names allow swaps and prevent a category reload from matching a different family.
                    Modify(document, "Stage family names", () =>
                    {
                        foreach (var change in changes)
                        {
                            string temporary;
                            do { temporary = "BIM TD temporary " + Guid.NewGuid().ToString("N"); }
                            while (!occupiedNames.Add(temporary));
                            families[change.Id].Name = temporary;
                        }
                    });
                    foreach (var change in categoryChanges)
                    {
                        try
                        {
                            var updated = ChangeCategory(families[change.Id], change.NewCategory.Id, placed);
                            expectedFamilyIds.Remove(change.Id);
                            expectedFamilyIds.Add(updated.Id);
                            families[change.Id] = updated;
                        }
                        catch (Exception error) { throw new InvalidOperationException(change.OriginalName + ": " + error.Message, error); }
                    }
                    if (categoryChanges.Length > 0 && !expectedFamilyIds.SetEquals(ProjectFamilies().Select(family => family.Id)))
                        throw new InvalidOperationException("Reloading would affect other project families. The batch was rolled back.");
                    Modify(document, "Apply family names", () =>
                    {
                        foreach (var change in changes)
                        {
                            var family = families[change.Id];
                            family.Name = change.NewName;
                            if (family.Name != change.NewName || family.FamilyCategoryId != change.NewCategory.Id)
                                throw new InvalidOperationException("Revit did not apply the proposed values for " + change.OriginalName + ".");
                        }
                    });
                    if (group.Assimilate() != TransactionStatus.Committed)
                        throw new InvalidOperationException("Revit could not commit the family changes.");
                    return changes.Count;
                }
                catch
                {
                    if (group.GetStatus() == TransactionStatus.Started && group.RollBack() != TransactionStatus.RolledBack)
                        throw new InvalidOperationException("Revit could not roll back the family changes.");
                    throw;
                }
            }
        }

        Family ChangeCategory(Family family, ElementId categoryId, ILookup<ElementId, ElementId> placed)
        {
            var expectedId = family.Id;
            var name = family.Name;
            var symbols = new HashSet<ElementId>(family.GetFamilySymbolIds());
            var editor = document.EditFamily(family);
            Family reloaded;
            try
            {
                var owner = editor.OwnerFamily;
                if (!owner.IsAppropriateCategoryId(categoryId))
                    throw new InvalidOperationException("The selected category is incompatible with the family.");
                Modify(editor, "Change family category", () => owner.FamilyCategoryId = categoryId);
                reloaded = editor.LoadFamily(document, new PreserveTypeValues(name));
            }
            finally
            {
                if (!editor.Close(false))
                    throw new InvalidOperationException("Revit could not close the temporary Family Editor document.");
            }
            if (reloaded == null || reloaded.FamilyCategoryId != categoryId || reloaded.Name != name ||
                (reloaded.Id != expectedId && document.GetElement(expectedId) != null) ||
                !symbols.SetEquals(reloaded.GetFamilySymbolIds()))
                throw new InvalidOperationException("Reloading changed the family identity or its types unexpectedly.");
            foreach (var typeId in symbols)
                foreach (var instanceId in placed[typeId])
                {
                    var instance = document.GetElement(instanceId) as FamilyInstance;
                    if (instance == null || instance.GetTypeId() != typeId || instance.Symbol.Family.Id != reloaded.Id)
                        throw new InvalidOperationException("Reloading could not preserve every placed instance.");
                }
            return reloaded;
        }

        ILookup<ElementId, ElementId> PlacedTypes(ISet<ElementId> typeIds)
        {
            if (typeIds.Count == 0) return Enumerable.Empty<FamilyInstance>().ToLookup(instance => instance.GetTypeId(), instance => instance.Id);
            using (var instances = new FilteredElementCollector(document).OfClass(typeof(FamilyInstance)))
                return instances.Cast<FamilyInstance>().Where(instance => typeIds.Contains(instance.GetTypeId()))
                    .ToLookup(instance => instance.GetTypeId(), instance => instance.Id);
        }

        Family[] ProjectFamilies()
        {
            using (var families = new FilteredElementCollector(document).OfClass(typeof(Family)))
                return families.Cast<Family>().ToArray();
        }

        static bool CanRename(Family family)
        {
            return family != null && (family.IsInPlace || (family.IsUserCreated && family.IsEditable));
        }
        static bool CanChangeCategory(Family family)
        {
            return family != null && !family.IsInPlace && family.IsUserCreated && family.IsEditable;
        }
        static ModifyFamilyCategory CategoryInfo(Category category)
        {
            return category == null ? new ModifyFamilyCategory(ElementId.InvalidElementId, "Uncategorized")
                : new ModifyFamilyCategory(category.Id, category.Name);
        }
        static void Modify(Document target, string label, Action action)
        {
            using (var transaction = new Transaction(target, label))
            {
                if (transaction.Start() != TransactionStatus.Started)
                    throw new InvalidOperationException("Revit could not start " + label + ".");
                var failures = new FailureCollector();
                transaction.SetFailureHandlingOptions(transaction.GetFailureHandlingOptions().SetFailuresPreprocessor(failures)
                    .SetClearAfterRollback(true));
                action();
                if (transaction.Commit() != TransactionStatus.Committed)
                    throw new InvalidOperationException(failures.Message ?? ("Revit could not commit " + label + "."));
            }
        }

        sealed class FailureCollector : IFailuresPreprocessor
        {
            internal string Message { get; private set; }
            public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor)
            {
                var errors = accessor.GetFailureMessages().Where(item => item.GetSeverity() != FailureSeverity.Warning)
                    .Select(item => item.GetDescriptionText()).Distinct().ToArray();
                if (errors.Length == 0) return FailureProcessingResult.Continue;
                Message = string.Join(Environment.NewLine, errors);
                return FailureProcessingResult.ProceedWithRollBack;
            }
        }

        sealed class PreserveTypeValues : IFamilyLoadOptions
        {
            readonly string familyName;
            internal PreserveTypeValues(string familyName) { this.familyName = familyName; }
            public bool OnFamilyFound(bool familyInUse, out bool overwriteParameterValues)
            {
                overwriteParameterValues = false;
                return true;
            }
            public bool OnSharedFamilyFound(Family sharedFamily, bool familyInUse, out FamilySource source, out bool overwriteParameterValues)
            {
                source = sharedFamily.Name == familyName ? FamilySource.Family : FamilySource.Project;
                overwriteParameterValues = false;
                return true;
            }
        }
    }
}
