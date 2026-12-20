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
            bool canChangeCategory, string editHint, bool isInPlace = false, string familyName = null)
        {
            Id = id;
            OriginalName = this.name = name;
            OriginalCategory = this.category = category;
            CanRename = canRename;
            CanChangeCategory = canChangeCategory;
            EditHint = editHint;
            IsInPlace = isInPlace;
            FamilyName = familyName;
        }

        internal ElementId Id { get; private set; }
        internal string OriginalName { get; private set; }
        internal ModifyFamilyCategory OriginalCategory { get; private set; }
        internal bool IsInPlace { get; private set; }
        public string FamilyName { get; private set; }
        internal string UniqueId;
        internal ModifyFamilyRow Owner;
        internal ModifyFamilyRow FamilyRow { get { return IsInPlace ? this : Owner; } }
        public bool CanEditFamily { get { return FamilyRow != null && FamilyRow.CanRename; } }
        public bool CanEditType { get { return !IsInPlace && CanRename; } }
        public bool Pending { get { return Changed || (Owner != null && Owner.Changed); } }
        public string FamilyText
        {
            get { return FamilyRow == null ? FamilyName : FamilyRow.Name; }
            set { if (CanEditFamily) FamilyRow.Name = value; }
        }
        public string TypeText
        {
            get { return IsInPlace ? "" : Name; }
            set { if (CanEditType) Name = value; }
        }
        public string DisplayCategory { get { return (Owner ?? this).Category; } }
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
            FamilyName = row.FamilyName;
            Id = row.Id;
            OriginalName = row.OriginalName;
            OriginalCategory = row.OriginalCategory;
            NewName = row.ProposedName;
            NewCategory = target;
        }
        public string FamilyName { get; private set; }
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

        internal readonly ModifyFamilyScope Scope;
        internal ModifyFamiliesService(Document document, ModifyFamilyScope scope)
        {
            this.document = document;
            Scope = scope;
        }

        internal IList<ModifyFamilyRow> List()
        {
            if (Scope.Types) return ListTypes();
            var rows = new List<ModifyFamilyRow>();
            foreach (var family in ProjectFamilies().Where(family => family.IsUserCreated || family.IsInPlace))
            {
                if (family.IsInPlace != (Scope.Target == FamilyTarget.InPlace) || !Scope.Includes(family.Id)) continue;
                rows.Add(OwnerRow(family));
            }

            return rows.OrderBy(row => row.Category, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        ModifyFamilyRow OwnerRow(Family family)
        {
            bool rename = !document.IsReadOnly && CanRename(family);
            bool category = !document.IsReadOnly && CanChangeCategory(family);
            string hint = document.IsReadOnly ? "Rename and Change Category require a writable project."
                : family.IsInPlace ? "Change Category is unavailable for Model In-Place. Use Convert In-Place to choose a category."
                : rename ? null : "Revit marks this family as non-editable. Rename and Change Category are unavailable.";
            return new ModifyFamilyRow(family.Id, family.Name, CategoryInfo(family.FamilyCategory), rename, category,
                hint, family.IsInPlace) { UniqueId = family.UniqueId };
        }

        IEnumerable<ElementType> ProjectTypes()
        {
            using (var collector = new FilteredElementCollector(document).WhereElementIsElementType())
            {
                if (Scope.Target == FamilyTarget.LoadableType) collector.OfClass(typeof(FamilySymbol));
                foreach (var type in collector.OfType<ElementType>())
                {
                    var symbol = type as FamilySymbol;
                    if (Scope.Target == FamilyTarget.LoadableType)
                    {
                        var family = symbol == null ? null : symbol.Family;
                        if (family == null || family.IsInPlace || !family.IsUserCreated) continue;
                    }
                    else if (Scope.Target == FamilyTarget.Group)
                    {
                        if (!(type is GroupType) || type.Category == null ||
                            RevitDispatcher.Id(type.Category.Id) != (long)BuiltInCategory.OST_IOSModelGroups) continue;
                    }
                    else if (Scope.Target == FamilyTarget.Assembly)
                    {
                        if (!(type is AssemblyType)) continue;
                    }
                    else if (symbol != null || type is GroupType || type is AssemblyType || type is RevitLinkType ||
                        type is CADLinkType || (type.Category == null && !(type is ViewFamilyType))) continue;
                    if (!string.IsNullOrWhiteSpace(type.FamilyName) && !string.IsNullOrWhiteSpace(type.Name)) yield return type;
                }
            }
        }

        IList<ModifyFamilyRow> ListTypes()
        {
            var rows = new List<ModifyFamilyRow>();
            var owners = new Dictionary<ElementId, ModifyFamilyRow>();
            foreach (var type in ProjectTypes().Where(t => Scope.Includes(t.Id)))
            {
                bool editable = !document.IsReadOnly && type.CanBeRenamed;
                string hint = document.IsReadOnly ? "This project is read-only." :
                    editable ? null : "Revit does not allow renaming this type.";
                ModifyFamilyRow owner = null;
                var symbol = type as FamilySymbol;
                if (symbol != null && !owners.TryGetValue(symbol.Family.Id, out owner))
                    owners.Add(symbol.Family.Id, owner = OwnerRow(symbol.Family));
                rows.Add(new ModifyFamilyRow(type.Id, type.Name, CategoryInfo(type.Category), editable, false, hint,
                    familyName: type.FamilyName) { Owner = owner, UniqueId = type.UniqueId });
            }
            return rows.OrderBy(row => row.Category, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(row => row.FamilyName, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        Dictionary<ElementId, ElementType> CheckTypes(IList<ModifyFamilyChange> changes)
        {
            if (!document.IsValidObject || document.IsReadOnly || document.IsModifiable || document.IsFamilyDocument)
                throw new InvalidOperationException("Open a writable project and finish any active operation.");
            var targets = changes.ToDictionary(c => c.Id);
            var result = new Dictionary<ElementId, ElementType>();
            // Reserve names even for types outside the selected scope, but only within their family.
            foreach (var group in ProjectTypes().GroupBy(t => new {
                Category = t.Category == null ? ElementId.InvalidElementId : t.Category.Id,
                Family = t is FamilySymbol ? ((FamilySymbol)t).Family.Id : ElementId.InvalidElementId,
                t.FamilyName }))
            {
                var names = new HashSet<string>(group.Where(t => !targets.ContainsKey(t.Id)).Select(t => t.Name),
                    StringComparer.OrdinalIgnoreCase);
                foreach (var type in group.Where(t => targets.ContainsKey(t.Id)))
                {
                    var change = targets[type.Id];
                    if (!Scope.Includes(type.Id) || change.ChangesCategory || type.Name != change.OriginalName ||
                        group.Key.Category != change.OriginalCategory.Id || group.Key.FamilyName != change.FamilyName || !type.CanBeRenamed)
                        throw new InvalidOperationException("Type changed or is read-only. Refresh " + change.OriginalName + ".");
                    if (string.IsNullOrWhiteSpace(change.NewName) || !NamingUtils.IsValidName(change.NewName))
                        throw new InvalidOperationException("Enter a valid type name for " + change.OriginalName + ".");
                    if (!names.Add(change.NewName))
                        throw new InvalidOperationException(type.FamilyName + " already has a type named " + change.NewName + ".");
                    result.Add(type.Id, type);
                }
            }
            if (result.Count != changes.Count) throw new InvalidOperationException("A selected type is no longer available.");
            return result;
        }

        int ApplyTypes(IList<ModifyFamilyChange> changes)
        {
            var types = CheckTypes(changes);
            Modify(document, "Rename family types", () =>
            {
                foreach (var type in types.Values) type.Name = "bimTD temporary " + Guid.NewGuid().ToString("N");
                foreach (var change in changes)
                {
                    types[change.Id].Name = change.NewName;
                    if (types[change.Id].Name != change.NewName)
                        throw new InvalidOperationException("Revit could not rename " + change.OriginalName + ".");
                }
            });
            return changes.Count;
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
            if (changes.Any(c => c.FamilyName != null)) CheckTypes(changes.Where(c => c.FamilyName != null).ToArray());
            if (changes.Any(c => c.FamilyName == null)) CheckChanges(changes.Where(c => c.FamilyName == null).ToArray());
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
            var types = changes.Where(c => c.FamilyName != null).ToArray();
            if (types.Length == changes.Count) return ApplyTypes(types);
            if (types.Length == 0) return ApplyFamilies(changes);
            using (var batch = new TransactionGroup(document, "Modify Families and Types"))
            {
                if (batch.Start() != TransactionStatus.Started)
                    throw new InvalidOperationException("Cannot start the family and type changes.");
                ApplyTypes(types);
                ApplyFamilies(changes.Where(c => c.FamilyName == null).ToArray());
                foreach (var change in types)
                {
                    var type = document.GetElement(change.Id) as ElementType;
                    if (type == null || type.Name != change.NewName)
                        throw new InvalidOperationException("Reloading changed a renamed type. Changes rolled back.");
                }
                if (batch.Assimilate() != TransactionStatus.Committed)
                    throw new InvalidOperationException("Revit could not commit these changes.");
                return changes.Count;
            }
        }

        int ApplyFamilies(IList<ModifyFamilyChange> changes)
        {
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
                            do { temporary = "bimTD temporary " + Guid.NewGuid().ToString("N"); }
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
        internal static void Modify(Document target, string label, Action action)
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

        internal sealed class PreserveTypeValues : IFamilyLoadOptions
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
