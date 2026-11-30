using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using RevitApplication = Autodesk.Revit.ApplicationServices.Application;

namespace BimTd.Revit
{
    internal sealed class FamilyInPlaceConversion : IDisposable
    {
        private readonly FamilyInPlaceGeometry geometry;
        private XYZ projectOrigin;

        internal Document Document { get; private set; }
        internal bool HasSimplifications { get; private set; }

        private FamilyInPlaceConversion(Document familyDocument, FamilyInPlaceGeometry geometry)
        {
            Document = familyDocument;
            this.geometry = geometry;
            projectOrigin = geometry.ProjectOrigin;
        }

        internal static FamilyInPlaceConversion Create(RevitApplication application, FamilyInstance source,
            string templatePath, FamilyBatchCategory category)
        {
            if (source == null || !source.IsValidObject || source.Document.IsFamilyDocument)
                throw new ArgumentException("Select a placed family in a project.", "source");

            var geometry = FamilyInPlaceGeometry.Read(source);
            if (geometry.Bodies.Count == 0)
                throw new InvalidOperationException("The selected instance has no visible solid geometry to convert.");

            var familyDocument = application.NewFamilyDocument(templatePath);
            if (familyDocument == null)
                throw new InvalidOperationException("Revit could not create a family from the Generic Model template.");

            var conversion = new FamilyInPlaceConversion(familyDocument, geometry);
            try
            {
                conversion.WriteFamily(source, geometry, category);
                return conversion;
            }
            catch
            {
                conversion.Dispose();
                throw;
            }
        }

        internal static IList<FamilyBatchCategory> GetCategories(RevitApplication application, Document project, string templatePath)
        {
            var familyDocument = application.NewFamilyDocument(templatePath);
            if (familyDocument == null)
                throw new InvalidOperationException("Revit could not read the categories supported by the Generic Model template.");

            try
            {
                var owner = familyDocument.OwnerFamily;
                return project.Settings.Categories.Cast<Category>().Concat(new[] { owner.FamilyCategory })
                    .Where(category => category != null && category.CategoryType == CategoryType.Model && category.Parent == null)
                    .GroupBy(category => category.Id).Select(group => group.First())
                    .Where(category => owner.IsAppropriateCategoryId(category.Id) || owner.FamilyCategoryId == category.Id)
                    .Select(category => new FamilyBatchCategory { Id = category.Id, Name = category.Name })
                    .OrderBy(category => category.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
            }
            finally
            {
                familyDocument.Close(false);
            }
        }

        internal ElementId PlaceInProject(FamilyInstance source, string name, string savedCopy, bool duplicate,
            Func<string, bool> confirmDuplicate = null)
        {
            var project = source.Document;
            // This overload rejects conflicts and opens its own transaction within the caller's group.
            Family family = savedCopy == null ? Document.LoadFamily(project) : null;

            using (var transaction = new Transaction(project, duplicate ? "Duplicate In-Place Family" : "Replace In-Place Family"))
            {
                if (transaction.Start() != TransactionStatus.Started)
                    throw new InvalidOperationException("Revit could not start placing the converted instance.");
                var failures = new ConversionFailures();
                transaction.SetFailureHandlingOptions(transaction.GetFailureHandlingOptions()
                    .SetFailuresPreprocessor(failures).SetClearAfterRollback(true));
                if (savedCopy != null && !project.LoadFamily(savedCopy, out family))
                    throw new InvalidOperationException("Revit could not load the converted family file.");
                if (family == null || family.IsInPlace)
                    throw new InvalidOperationException("Revit could not load the converted family.");
                if (!String.Equals(family.Name, name, StringComparison.Ordinal))
                    family.Name = name;
                var symbol = family.GetFamilySymbolIds().Select(id => project.GetElement(id) as FamilySymbol)
                    .FirstOrDefault(candidate => candidate != null);
                if (symbol == null)
                    throw new InvalidOperationException("The converted family has no usable type.");
                if (!symbol.IsActive)
                    symbol.Activate();

                var instance = PlaceInstance(source, symbol);
                WriteText(instance, BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS,
                    ReadText(source, BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS));
                bool pinned = source.Pinned;
                if (!duplicate)
                {
                    string mark = ReadText(source, BuiltInParameter.ALL_MODEL_MARK);
                    string blocked = TryDeleteSource(source);
                    if (blocked == null)
                        WriteText(instance, BuiltInParameter.ALL_MODEL_MARK, mark);
                    else if (confirmDuplicate == null)
                        throw new InvalidOperationException(blocked);
                    else if (!confirmDuplicate(blocked))
                        throw new OperationCanceledException();
                }
                instance.Pinned = pinned;
                var placed = instance.Id;
                if (transaction.Commit() != TransactionStatus.Committed)
                    throw new InvalidOperationException(failures.Error ?? "Revit could not place the converted instance.");
                return placed;
            }
        }

        internal bool HasLoadNameConflict(ISet<string> existing)
        {
            // An unsaved family can be loaded under its provisional title before it can be renamed in the project.
            return existing.Contains(Document.Title) || existing.Contains(Document.OwnerFamily.Name);
        }

        private FamilyInstance PlaceInstance(FamilyInstance source, FamilySymbol symbol)
        {
            var project = source.Document;
            var origin = projectOrigin;
            FamilyInstance instance;
            if (symbol.Family.FamilyPlacementType == FamilyPlacementType.OneLevelBased)
            {
                var level = project.GetElement(source.LevelId) as Level;
                if (level == null)
                    level = new FilteredElementCollector(project).OfClass(typeof(Level)).Cast<Level>()
                        .OrderBy(candidate => Math.Abs(candidate.ProjectElevation - origin.Z)).FirstOrDefault();
                if (level == null)
                    throw new InvalidOperationException("The project needs a level for this family.");
                instance = project.Create.NewFamilyInstance(origin, symbol, level, StructuralType.NonStructural);
            }
            else
                instance = project.Create.NewFamilyInstance(origin, symbol, StructuralType.NonStructural);

            if (instance == null)
                throw new InvalidOperationException("Revit could not place the converted family.");
            project.Regenerate();
            var placement = instance.GetTransform();
            var offset = origin - placement.Origin;
            if (!offset.IsZeroLength())
                ElementTransformUtils.MoveElement(project, instance.Id, offset);
            var rotation = geometry.ProjectRotation - Math.Atan2(placement.BasisX.Y, placement.BasisX.X);
            if (Math.Abs(rotation) > 1e-9)
            {
                using (var axis = Line.CreateBound(origin, origin + XYZ.BasisZ))
                    ElementTransformUtils.RotateElement(project, instance.Id, axis, rotation);
            }
            project.Regenerate();
            placement = instance.GetTransform();
            var direction = new XYZ(Math.Cos(geometry.ProjectRotation), Math.Sin(geometry.ProjectRotation), 0);
            if (placement.Origin.DistanceTo(origin) > 1e-6 || !placement.BasisX.IsAlmostEqualTo(direction)
                || !placement.BasisZ.IsAlmostEqualTo(XYZ.BasisZ))
                throw new InvalidOperationException("Revit could not keep the original location and rotation.");
            return instance;
        }

        private static HashSet<ElementId> OwnedBySource(FamilyInstance source)
        {
            var family = source.Symbol.Family;
            var owned = new HashSet<ElementId>(family.GetFamilySymbolIds()) { family.Id };
            var familyDependents = new HashSet<ElementId>(family.GetDependentElements(null));
            var nested = new Queue<FamilyInstance>();
            nested.Enqueue(source);
            while (nested.Count > 0)
            {
                var instance = nested.Dequeue();
                if (!owned.Add(instance.Id)) continue;
                foreach (var id in instance.GetSubComponentIds())
                {
                    var child = source.Document.GetElement(id) as FamilyInstance;
                    if (child != null) nested.Enqueue(child);
                }
                foreach (var id in instance.GetDependentElements(null))
                {
                    var element = source.Document.GetElement(id);
                    if (element is GenericForm || element is GeomCombination || element is Sketch || element is SketchPlane ||
                        (familyDependents.Contains(id) && IsInternalFamilyElement(element, family, source)))
                        owned.Add(id);
                }
            }
            return owned;
        }

        private static bool IsInternalFamilyElement(Element element, Family family, FamilyInstance source)
        {
            // Revit wraps some private in-place definition records as uncategorized Elements.
            if (element == null || element.GetType() != typeof(Element) || element.Category != null ||
                element.ViewSpecific || element.OwnerViewId != ElementId.InvalidElementId ||
                element.GetTypeId() != ElementId.InvalidElementId ||
                (!String.Equals(element.Name, family.Name, StringComparison.Ordinal) &&
                    !String.Equals(element.Name, source.Symbol.Name, StringComparison.Ordinal)))
                return false;

            var ownDependents = element.GetDependentElements(null);
            return ownDependents.Contains(family.Id) && ownDependents.Contains(source.Id);
        }

        private static string TryDeleteSource(FamilyInstance source)
        {
            var project = source.Document;
            var sourceId = source.Id;
            string familyName = source.Symbol.Family.Name;
            var owned = OwnedBySource(source);
            ICollection<ElementId> deleted;
            using (var removal = new SubTransaction(project))
            {
                if (removal.Start() != TransactionStatus.Started)
                    throw new InvalidOperationException("Revit could not start removing the original instance.");
                if (source.Pinned) source.Pinned = false;
                deleted = project.Delete(sourceId);
                if (deleted.Contains(sourceId) && deleted.All(owned.Contains))
                {
                    if (removal.Commit() != TransactionStatus.Committed)
                        throw new InvalidOperationException("Revit could not remove the original instance.");
                    return null;
                }
                if (removal.RollBack() != TransactionStatus.RolledBack)
                    throw new InvalidOperationException("Revit could not restore the original instance during the dependency check.");
            }

            if (!deleted.Contains(sourceId))
                throw new InvalidOperationException("Revit could not remove " + familyName + " (ID " + RevitDispatcher.Id(sourceId) + ").");
            var restoredSource = project.GetElement(sourceId) as FamilyInstance;
            if (restoredSource == null)
                throw new InvalidOperationException("Revit did not restore the original instance during the dependency check.");

            var persistentDeletions = new HashSet<ElementId>(deleted.Where(id => project.GetElement(id) != null));
            HashSet<ElementId> projectIds = null;
            if (persistentDeletions.Count != deleted.Count)
            {
                // A delete can report temporary IDs that do not exist after rollback.
                // Protect both enumerable project elements and known hidden family records.
                var allElements = new LogicalOrFilter(new ElementIsElementTypeFilter(false), new ElementIsElementTypeFilter(true));
                using (var collector = new FilteredElementCollector(project))
                    projectIds = new HashSet<ElementId>(collector.WherePasses(allElements).ToElementIds());
                projectIds.UnionWith(persistentDeletions);
                projectIds.UnionWith(owned);
                projectIds.UnionWith(restoredSource.GetDependentElements(null));
                persistentDeletions.UnionWith(deleted.Where(projectIds.Contains));
            }

            IncludeOwnedGeometry(project, persistentDeletions, owned);
            var unexpected = persistentDeletions.Where(id => !owned.Contains(id)).ToArray();
            if (unexpected.Length > 0)
                return ExplainBlockedReplacement(restoredSource, familyName, unexpected);

            if (restoredSource.Pinned) restoredSource.Pinned = false;
            var confirmed = project.Delete(sourceId);
            if (!persistentDeletions.SetEquals(projectIds == null ? confirmed : confirmed.Where(projectIds.Contains)))
                throw new InvalidOperationException("Revit's deletion set changed during the dependency check.");
            return null;
        }

        private static void IncludeOwnedGeometry(Document project, IEnumerable<ElementId> deleted, ISet<ElementId> owned)
        {
            // In-place form and sketch records only surface in the cascade, not GetDependentElements.
            var records = deleted.Where(id => !owned.Contains(id)).Select(project.GetElement)
                .Where(element => element != null && !element.ViewSpecific && element.OwnerViewId == ElementId.InvalidElementId)
                .ToArray();
            foreach (var form in records.Where(element => (element is GenericForm || element is GeomCombination) &&
                element.Category == null && element.GetTypeId() == ElementId.InvalidElementId))
                owned.Add(form.Id);

            foreach (var sketch in records.OfType<Sketch>().Where(item => owned.Contains(item.OwnerId)))
            {
                owned.Add(sketch.Id);
                if (sketch.SketchPlane != null) owned.Add(sketch.SketchPlane.Id);
                foreach (var id in sketch.GetAllElements()) owned.Add(id);
            }
        }

        private static string ExplainBlockedReplacement(FamilyInstance source, string familyName, ElementId[] unexpected)
        {
            var project = source.Document;
            var reported = new HashSet<ElementId>(source.GetDependentElements(null));
            var records = unexpected.Select(id =>
            {
                var element = project.GetElement(id);
                var label = element == null ? "Elements" : element.Category == null ? element.GetType().Name : element.Category.Name;
                int priority = element is HostObject || element is FamilyInstance ? 2
                    : (reported.Contains(id) || (element != null && element.ViewSpecific) ? 1 : 0);
                return new { Id = id, Label = label, Priority = priority };
            }).ToArray();
            var projectRecords = records.Where(record => record.Priority > 0).ToArray();
            var groups = (projectRecords.Length > 0 ? projectRecords : records).GroupBy(record => record.Label)
                .OrderByDescending(group => group.Max(record => record.Priority))
                .ThenBy(group => group.Key, StringComparer.CurrentCultureIgnoreCase).Take(4).ToArray();
            var details = groups.Select(group => group.Key + " (" + group.Count() + "): " +
                String.Join(", ", group.Select(record => RevitDispatcher.Id(record.Id)).OrderBy(id => id).Take(6))
                + (group.Count() > 6 ? ", ..." : ""));
            int other = unexpected.Length - groups.Sum(group => group.Count());
            return "Replacing " + familyName + " (ID " + RevitDispatcher.Id(source.Id)
                + ") would remove dependent elements:" + Environment.NewLine
                + String.Join(Environment.NewLine, details)
                + (other > 0 ? Environment.NewLine + "Other dependent items: " + other : "");
        }

        private static string ReadText(Element element, BuiltInParameter parameter)
        {
            var value = element.get_Parameter(parameter);
            return value == null ? null : value.AsString();
        }

        private static void WriteText(Element element, BuiltInParameter parameter, string value)
        {
            if (String.IsNullOrEmpty(value)) return;
            var target = element.get_Parameter(parameter);
            if (target != null && !target.IsReadOnly) target.Set(value);
        }

        internal void CenterOnReferencePlanes()
        {
            var planes = new FilteredElementCollector(Document).OfClass(typeof(ReferencePlane)).Cast<ReferencePlane>().ToList();
            var leftRight = FamilyBatchFramework.FindCenter(planes, FamilyBatchFramework.CenterLeftRight, XYZ.BasisX)
                ?? FindOriginPlane(planes, XYZ.BasisX);
            var frontBack = FamilyBatchFramework.FindCenter(planes, FamilyBatchFramework.CenterFrontBack, XYZ.BasisY)
                ?? FindOriginPlane(planes, XYZ.BasisY);
            if (leftRight == null || frontBack == null)
                throw new InvalidOperationException("The family template needs two center reference planes.");

            var forms = new FilteredElementCollector(Document).OfClass(typeof(FreeFormElement)).Cast<FreeFormElement>().ToList();
            double minX = Double.PositiveInfinity, minY = Double.PositiveInfinity;
            double maxX = Double.NegativeInfinity, maxY = Double.NegativeInfinity;
            foreach (var form in forms)
            {
                using (var bounds = form.get_BoundingBox(null))
                {
                    if (bounds == null)
                        throw new InvalidOperationException("Revit could not measure the converted geometry.");
                    minX = Math.Min(minX, bounds.Min.X);
                    minY = Math.Min(minY, bounds.Min.Y);
                    maxX = Math.Max(maxX, bounds.Max.X);
                    maxY = Math.Max(maxY, bounds.Max.Y);
                }
            }
            if (forms.Count == 0)
                throw new InvalidOperationException("The converted family has no geometry to center.");

            var offset = new XYZ((minX + maxX) * .5 - leftRight.BubbleEnd.X,
                (minY + maxY) * .5 - frontBack.BubbleEnd.Y, 0);
            if (offset.IsZeroLength()) return;

            using (var transaction = new Transaction(Document, "Center Converted Family Geometry"))
            {
                if (transaction.Start() != TransactionStatus.Started)
                    throw new InvalidOperationException("Revit could not start centering the converted geometry.");
                var failures = new ConversionFailures();
                transaction.SetFailureHandlingOptions(transaction.GetFailureHandlingOptions()
                    .SetFailuresPreprocessor(failures).SetClearAfterRollback(true));
                ElementTransformUtils.MoveElements(Document, forms.Select(form => form.Id).ToList(), -offset);
                if (transaction.Commit() != TransactionStatus.Committed)
                    throw new InvalidOperationException(failures.Error ?? "Revit could not center the converted geometry.");
            }

            // Compensate for the new local origin so the replacement stays in place in the project.
            using (var rotation = Transform.CreateRotation(XYZ.BasisZ, geometry.ProjectRotation))
                projectOrigin += rotation.OfVector(offset);
        }

        private static ReferencePlane FindOriginPlane(IEnumerable<ReferencePlane> planes, XYZ normal)
        {
            return planes.FirstOrDefault(plane =>
            {
                var definesOrigin = plane.get_Parameter(BuiltInParameter.DATUM_PLANE_DEFINES_ORIGIN);
                return definesOrigin != null && definesOrigin.AsInteger() != 0 && Math.Abs(plane.Normal.DotProduct(normal)) > .999;
            });
        }

        internal void SaveCopy(string outputPath)
        {
            using (var options = new SaveAsOptions { OverwriteExistingFile = false, MaximumBackups = 1 })
                Document.SaveAs(outputPath, options);
            Close();
        }

        public void Dispose()
        {
            if (Document.IsValidObject)
                Document.Close(false);
        }

        internal void Close()
        {
            if (Document.IsValidObject && !Document.Close(false))
                throw new InvalidOperationException("Revit could not close the conversion document.");
        }

        private void WriteFamily(FamilyInstance source, FamilyInPlaceGeometry geometry, FamilyBatchCategory category)
        {
            using (var transaction = new Transaction(Document, "Convert In-Place Geometry"))
            {
                if (transaction.Start() != TransactionStatus.Started)
                    throw new InvalidOperationException("Revit could not start editing the new family.");

                var failures = new ConversionFailures();
                transaction.SetFailureHandlingOptions(transaction.GetFailureHandlingOptions()
                    .SetFailuresPreprocessor(failures).SetClearAfterRollback(true));
                var owner = Document.OwnerFamily;
                if (owner.FamilyCategoryId != category.Id)
                {
                    if (!owner.IsAppropriateCategoryId(category.Id))
                        throw new InvalidOperationException("Revit cannot assign the selected category: " + category.Name + ".");
                    owner.FamilyCategoryId = category.Id;
                }
                var graphics = new FamilyInPlaceGraphics(source.Document, Document);
                foreach (var body in geometry.Bodies)
                {
                    var form = FreeFormElement.Create(Document, body.Solid);
                    graphics.Apply(form, body);
                }

                if (Document.FamilyManager.CurrentType == null)
                    Document.FamilyManager.NewType(source.Symbol.Name);

                if (transaction.Commit() != TransactionStatus.Committed)
                    throw new InvalidOperationException(failures.Error ?? "Revit could not finish the new family.");

                HasSimplifications = geometry.NonSolidCount > 0 || graphics.MaterialsSimplified ||
                    graphics.MixedMaterials || graphics.SubcategoriesOmitted || failures.HadWarnings;
            }
        }

        internal static string FindTemplate(RevitApplication application)
        {
            string installation = Path.GetDirectoryName(typeof(Document).Assembly.Location);
            var standard = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "Autodesk", "RVT " + application.VersionNumber, "Family Templates");
            var roots = new[]
            {
                application.FamilyTemplatePath,
                standard,
                Path.Combine(installation, "Family Templates"),
                Path.Combine(Path.GetDirectoryName(installation), "Family Templates")
            };

            foreach (var root in roots)
            {
                if (String.IsNullOrWhiteSpace(root))
                    continue;

                foreach (var directory in new[] { root, Path.Combine(root, "English") })
                {
                    foreach (var fileName in new[] { "Metric Generic Model.rft", "Metric_Generic_Model-ENU.rft" })
                    {
                        string candidate = Path.Combine(directory, fileName);
                        if (File.Exists(candidate))
                            return candidate;
                    }
                }
            }

            throw new FileNotFoundException(
                "Set Revit's family template path to a folder containing the metric Generic Model template.");
        }

        private sealed class ConversionFailures : IFailuresPreprocessor
        {
            internal string Error { get; private set; }
            internal bool HadWarnings { get; private set; }

            public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor)
            {
                foreach (var failure in accessor.GetFailureMessages())
                {
                    if (failure.GetSeverity() != FailureSeverity.Warning)
                    {
                        Error = failure.GetDescriptionText();
                        return FailureProcessingResult.ProceedWithRollBack;
                    }

                    HadWarnings = true;
                    accessor.DeleteWarning(failure);
                }

                return FailureProcessingResult.Continue;
            }
        }
    }
}
