using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;

namespace BimTd.Revit
{
    internal sealed class FamilyBatchSpec
    {
        public ElementId CategoryId { get; set; }
        public string Name { get; set; }
        public string Hosting { get; set; }
        public string LengthParameter { get; set; }
        public string WidthParameter { get; set; }
        public string HeightParameter { get; set; }
        public double LengthMm { get; set; }
        public double WidthMm { get; set; }
        public double HeightMm { get; set; }
        public bool LengthIsInstance { get; set; }
        public bool WidthIsInstance { get; set; }
        public bool HeightIsInstance { get; set; }
    }

    internal static class FamilyBatchService
    {
        internal static IList<FamilyBatchCategory> Categories(Document document)
        {
            return FamilyBatchTemplates.Categories(document);
        }

        internal static IList<string> HostingOptions(Application application)
        {
            return FamilyBatchTemplates.HostingOptions(application);
        }

        internal static void Create(Application application, FamilyBatchSpec spec, string outputPath)
        {
            string path = Path.GetFullPath(outputPath);
            if (!String.Equals(Path.GetExtension(path), ".rfa", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("The output file must have the .rfa extension.");
            if (File.Exists(path) || Directory.Exists(path))
                throw new IOException("The output path already exists. Choose a different family name or folder.");

            var length = Input(application, "Length", spec.LengthParameter, spec.LengthMm, spec.LengthIsInstance);
            var width = Input(application, "Width", spec.WidthParameter, spec.WidthMm, spec.WidthIsInstance);
            var height = Input(application, "Height", spec.HeightParameter, spec.HeightMm, spec.HeightIsInstance);
            var axes = new[] { length, width, height };
            if (axes.Select(axis => axis.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != axes.Length)
                throw new ArgumentException("Enter three different parameter names.");
            var template = FamilyBatchTemplates.Resolve(application, spec.CategoryId, spec.Hosting);

            var document = application.NewFamilyDocument(template.Path);
            Exception creationError = null;
            try
            {
                var failures = new FamilyBatchFailures();
                using (var transaction = new Transaction(document, "Create family framework"))
                {
                    transaction.Start();
                    var options = transaction.GetFailureHandlingOptions();
                    options.SetFailuresPreprocessor(failures);
                    options.SetClearAfterRollback(true);
                    transaction.SetFailureHandlingOptions(options);

                    ConfigureFamily(document, spec.CategoryId, template);
                    var manager = document.FamilyManager;
                    if (manager.CurrentType == null)
                        manager.CurrentType = manager.Types.Cast<FamilyType>().FirstOrDefault() ?? manager.NewType("Default");
                    foreach (var axis in axes)
                    {
                        axis.Parameter = Parameter(manager, axis);
                        manager.Set(axis.Parameter, axis.Size);
                    }
                    document.Regenerate();

                    FamilyBatchFramework.Create(document, length, width, height);
                    foreach (var axis in axes)
                        manager.Set(axis.Parameter, axis.Size);
                    document.Regenerate();
                    FamilyBatchFramework.Verify(axes);

                    if (transaction.Commit() != TransactionStatus.Committed)
                        throw new InvalidOperationException(failures.Error ?? "Revit could not commit the family framework.");
                }

                using (var options = new SaveAsOptions())
                {
                    options.OverwriteExistingFile = false;
                    document.SaveAs(path, options);
                }
            }
            catch (Exception error)
            {
                creationError = error;
                throw;
            }
            finally
            {
                try
                {
                    if (!document.Close(false))
                        throw new InvalidOperationException("Revit could not close the generated family document.");
                }
                catch (Exception closeError)
                {
                    if (creationError == null)
                        throw new InvalidOperationException("The family file was saved, but Revit could not close its document.", closeError);
                    throw new InvalidOperationException(creationError.Message + " Revit also could not close the generated family document.",
                        new AggregateException(creationError, closeError));
                }
            }
        }

        static void ConfigureFamily(Document document, ElementId categoryId, FamilyBatchTemplates.Selection template)
        {
            var family = document.OwnerFamily;
            if (!family.FamilyCategoryId.Equals(categoryId))
                family.FamilyCategoryId = categoryId;
            if (!family.FamilyCategoryId.Equals(categoryId))
                throw new InvalidOperationException("Revit could not assign the selected family category.");

            if (template.EnableWorkPlane)
            {
                var workPlane = family.get_Parameter(BuiltInParameter.FAMILY_WORK_PLANE_BASED);
                if (workPlane == null || workPlane.IsReadOnly || (workPlane.AsInteger() != 1 && !workPlane.Set(1)))
                    throw new InvalidOperationException("Revit could not enable Work Plane Based for this category.");
            }

            document.Regenerate();
            var host = family.get_Parameter(BuiltInParameter.FAMILY_HOSTING_BEHAVIOR);
            if (family.FamilyPlacementType != template.Placement || (host == null ? 0 : host.AsInteger()) != template.Host)
                throw new InvalidOperationException("The selected template and category do not produce the requested hosting behavior.");
        }

        static FamilyBatchAxis Input(Application application, string title, string name, double mm, bool instance)
        {
            if (String.IsNullOrWhiteSpace(name))
                throw new ArgumentException("Enter a parameter name for " + title + ".");
            if (Double.IsNaN(mm) || Double.IsInfinity(mm) || mm <= 0)
                throw new ArgumentException(title + " must be a finite positive number in millimeters.");
            var size = UnitUtils.ConvertToInternalUnits(mm, UnitTypeId.Millimeters);
            if (size <= application.ShortCurveTolerance)
                throw new ArgumentException(title + " is below the minimum size Revit can dimension.");
            return new FamilyBatchAxis { Name = name.Trim(), Size = size, IsInstance = instance };
        }

        static FamilyParameter Parameter(FamilyManager manager, FamilyBatchAxis axis)
        {
            var current = manager.GetParameters().FirstOrDefault(p =>
                String.Equals(p.Definition.Name, axis.Name, StringComparison.OrdinalIgnoreCase));
            if (current == null)
                return manager.AddParameter(axis.Name, GroupTypeId.Geometry, SpecTypeId.Length, axis.IsInstance);

            if (!String.Equals(current.Definition.Name, axis.Name, StringComparison.Ordinal)
                || !current.Definition.GetDataType().Equals(SpecTypeId.Length)
                || current.IsReadOnly || current.IsReporting || current.IsDeterminedByFormula)
                throw new ArgumentException(ParameterConflict(axis.Name));

            if (current.IsInstance != axis.IsInstance)
            {
                var definition = current.Definition as InternalDefinition;
                if (definition == null || definition.BuiltInParameter != BuiltInParameter.INVALID)
                    throw new ArgumentException(ParameterConflict(axis.Name));

                try
                {
                    if (axis.IsInstance) manager.MakeInstance(current);
                    else manager.MakeType(current);
                }
                catch (Autodesk.Revit.Exceptions.ArgumentException error)
                {
                    throw new ArgumentException(ParameterConflict(axis.Name), error);
                }
                catch (Autodesk.Revit.Exceptions.InvalidOperationException error)
                {
                    throw new InvalidOperationException(ParameterConflict(axis.Name), error);
                }
            }
            return current;
        }

        static string ParameterConflict(string name)
        {
            return "The template already contains an incompatible parameter named \"" + name
                + "\". Enter a different parameter name or choose a compatible parameter scope.";
        }

        sealed class FamilyBatchFailures : IFailuresPreprocessor
        {
            internal string Error { get; private set; }

            public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor)
            {
                var errors = accessor.GetFailureMessages().Where(message => message.GetSeverity() != FailureSeverity.Warning)
                    .Select(message => message.GetDescriptionText()).Distinct().ToArray();
                if (errors.Length == 0)
                    return FailureProcessingResult.Continue;
                Error = String.Join(Environment.NewLine, errors);
                return FailureProcessingResult.ProceedWithRollBack;
            }
        }
    }
}
