using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Events;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using Microsoft.Win32;
using Forms = System.Windows.Forms;
using RevitApplication = Autodesk.Revit.ApplicationServices.Application;

namespace BimTd.Revit
{
    [Transaction(TransactionMode.Manual)]
    public sealed class FamilyInPlaceCommand : IExternalCommand
    {
        private const string ButtonName = "Convert In-Place";
        private const string RibbonCommandId = "CustomCtrl_%CustomCtrl_%BIM TD%Family%BimTd.ConvertInPlace";
        private static PostedInstance posted;

        public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
        {
            var app = commandData.Application;
            var ui = app.ActiveUIDocument;
            var request = posted;
            posted = null;
            if (request == null) return Convert(app, ui, null);

            var result = Result.Cancelled;
            try
            {
                var instance = ui != null && request.Project.Equals(ui.Document)
                    ? ui.Document.GetElement(request.Id) as FamilyInstance : null;
                if (instance == null || !new InPlaceFilter().AllowElement(instance))
                {
                    ButtonDialog.Show(ButtonName, "The requested Model In-Place instance is no longer available.");
                    return result;
                }
                result = Convert(app, ui, new[] { instance });
                return result;
            }
            finally { request.Completed(result); }
        }

        internal static void PostForInstance(UIApplication app, Document project, ElementId id, Action<Result> completed)
        {
            var command = RevitCommandId.LookupCommandId(RibbonCommandId);
            if (posted != null || command == null || !app.CanPostCommand(command))
                throw new InvalidOperationException("Convert In-Place is unavailable. Finish the current operation and try again.");
            posted = new PostedInstance(project, id, completed);
            try { app.PostCommand(command); }
            catch { posted = null; throw; }
        }

        private static Result Convert(UIApplication app, UIDocument uiDocument, IList<FamilyInstance> selected)
        {
            if (uiDocument == null || uiDocument.Document.IsFamilyDocument)
            {
                ButtonDialog.Show(ButtonName, "Open a project to convert a Model In-Place family.");
                return Result.Cancelled;
            }

            var files = new List<ConversionFile>();
            bool committed = false;
            string convertingSource = null;
            try
            {
                var sources = selected ?? GetSources(app, uiDocument);
                if (sources.Count == 0)
                    return Result.Cancelled;

                var existing = new HashSet<string>(new FilteredElementCollector(uiDocument.Document)
                    .OfClass(typeof(Family)).Cast<Family>().Select(family => family.Name), StringComparer.OrdinalIgnoreCase);
                string template = FamilyInPlaceConversion.FindTemplate(app.Application);
                var categories = FamilyInPlaceConversion.GetCategories(app.Application, uiDocument.Document, template);
                var suggestedNames = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
                var options = new List<FamilyInPlaceOptions>();
                foreach (var source in sources)
                {
                    var sourceCategory = source.Symbol.Family.FamilyCategory ?? source.Category;
                    var category = sourceCategory == null ? null : categories.FirstOrDefault(item => item.Id == sourceCategory.Id);
                    string name = UniqueName(source.Symbol.Family.Name, suggestedNames);
                    suggestedNames.Add(name);
                    options.Add(new FamilyInPlaceOptions
                    {
                        SourceLabel = source.Symbol.Family.Name + " (ID " + RevitDispatcher.Id(source.Id) + ")",
                        Name = name,
                        Category = category
                    });
                }
                var settings = new FamilyInPlaceOptionsWindow(options, categories, existing);
                new WindowInteropHelper(settings).Owner = app.MainWindowHandle;
                if (settings.ShowDialog() != true)
                    return Result.Cancelled;

                var replacements = new List<ElementId>();
                TaskDialogResult? choice = null;
                string[] destinations = null;
                using (var group = new TransactionGroup(uiDocument.Document, "Convert In-Place Families"))
                {
                    if (group.Start() != TransactionStatus.Started)
                        throw new InvalidOperationException("Revit could not start converting the project instances.");
                    for (int index = 0; index < sources.Count; index++)
                    {
                        var source = sources[index];
                        var option = options[index];
                        convertingSource = option.SourceLabel;
                        using (var conversion = FamilyInPlaceConversion.Create(app.Application, source, template, option.Category))
                        {
                            if (!choice.HasValue)
                            {
                                choice = AskHowToConvert(options, conversion.HasSimplifications);
                                if (choice != TaskDialogResult.CommandLink1 && choice != TaskDialogResult.CommandLink2 &&
                                    choice != TaskDialogResult.CommandLink3)
                                    return Result.Cancelled;
                                if (choice == TaskDialogResult.CommandLink3)
                                {
                                    destinations = ChooseDestinations(app.MainWindowHandle, options);
                                    if (destinations == null) return Result.Cancelled;
                                }
                            }

                            string name = option.Name;
                            string destination = destinations == null ? null : destinations[index];
                            string copy = null;
                            if (destination != null || choice == TaskDialogResult.CommandLink2 || conversion.HasLoadNameConflict(existing))
                            {
                                if (choice == TaskDialogResult.CommandLink2) conversion.CenterOnReferencePlanes();
                                copy = PrepareCopyPath(destination == null ? Path.Combine(Path.GetTempPath(), "BIM TD")
                                    : Path.GetDirectoryName(destination), name);
                                files.Add(new ConversionFile(copy, destination));
                                Directory.CreateDirectory(Path.GetDirectoryName(copy));
                                conversion.SaveCopy(copy);
                            }

                            replacements.Add(conversion.PlaceInProject(source, name, copy, option.Duplicate, ConfirmDuplicate));
                            conversion.Close();
                            existing.Add(name);
                        }
                    }

                    convertingSource = null;
                    foreach (var file in files.Where(file => file.Destination != null))
                    {
                        File.Move(file.Copy, file.Destination);
                        file.Published = true;
                    }
                    if (choice != TaskDialogResult.CommandLink2)
                        uiDocument.Selection.SetElementIds(replacements);
                    if (group.Assimilate() != TransactionStatus.Committed)
                        throw new InvalidOperationException("Revit could not commit the project conversion.");
                    committed = true;
                }

                if (choice == TaskDialogResult.CommandLink2)
                    foreach (var file in files)
                        file.Opened = OpenEditor(app, file.Copy);
                return Result.Succeeded;
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException)
            {
                return Result.Cancelled;
            }
            catch (OperationCanceledException)
            {
                return Result.Cancelled;
            }
            catch (Exception error)
            {
                var dialog = ButtonDialog.Create(ButtonName);
                dialog.MainInstruction = convertingSource == null ? "The family conversion could not be completed."
                    : "Could not convert " + convertingSource + ".";
                dialog.MainContent = error.Message;
                dialog.CommonButtons = TaskDialogCommonButtons.Close;
                dialog.Show();
                return Result.Cancelled;
            }
            finally
            {
                foreach (var file in files)
                {
                    if (!committed && file.Published)
                    {
                        try { File.Delete(file.Destination); }
                        catch (IOException) { }
                        catch (UnauthorizedAccessException) { }
                    }
                    if (!file.Opened) DeleteCopy(file.Copy);
                }
            }
        }

        private static List<FamilyInstance> GetSources(UIApplication app, UIDocument document)
        {
            var filter = new InPlaceFilter();
            var project = document.Document;
            var preselected = document.Selection.GetElementIds()
                .Select(project.GetElement).Where(filter.AllowElement).Cast<FamilyInstance>().ToList();
            if (preselected.Count > 0)
                return preselected;

            const string single = "Select one Model In-Place instance.";
            const string multiple = "Select eligible Model In-Place instances, then click Finish.";
            IList<Reference> references;
            using (OptionsBarStatus.ShowPickNote(app.MainWindowHandle, single, multiple))
                references = document.Selection.PickObjects(ObjectType.Element, filter,
                    single + " Check Multiple to select more.");
            return references.Select(reference => reference.ElementId).Distinct()
                .Select(project.GetElement).OfType<FamilyInstance>().ToList();
        }

        private static string ChooseOutputFolder(IntPtr owner)
        {
            using (var picker = new Forms.FolderBrowserDialog { Description = "Choose a folder for the converted Revit families.",
                ShowNewFolderButton = true })
                return picker.ShowDialog(new FolderOwner(owner)) == Forms.DialogResult.OK ? picker.SelectedPath : null;
        }

        private static TaskDialogResult AskHowToConvert(IList<FamilyInPlaceOptions> options, bool hasSimplifications)
        {
            int count = options.Count;
            int duplicates = options.Count(option => option.Duplicate);
            var dialog = ButtonDialog.Create(ButtonName);
            dialog.MainInstruction = count == 1 ? "Create " + options[0].Name + " as a loadable family"
                : "Convert " + count + " Model In-Place instances to loadable families";
            if (count == 1)
                dialog.MainContent = duplicates == 1 ? "The original stays in place alongside the converted copy."
                    : "The converted family replaces the selected instance.";
            else
                dialog.MainContent = "Originals kept: " + duplicates + ". Originals replaced: " + (count - duplicates) + ".";
            dialog.MainContent += Environment.NewLine + "Converted families retain solid geometry. Hosting and parametric behavior are removed.";
            if (hasSimplifications || count > 1)
                dialog.MainContent += Environment.NewLine + "Some geometry or finishes may be simplified.";
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Convert Only",
                "Convert in the project without opening the editor or saving a copy.");
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, "Convert and Open",
                "Convert each family and open its Ref. Level plan in the Family Editor.");
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink3, count == 1 ? "Save Family As" : "Save Families To Folder",
                count == 1 ? "Save a new .rfa file and keep working in the project." : "Save a separate .rfa file for each converted family.");
            dialog.CommonButtons = TaskDialogCommonButtons.Cancel;
            return dialog.Show();
        }

        private static bool ConfirmDuplicate(string reason)
        {
            var dialog = ButtonDialog.Create(ButtonName);
            dialog.MainInstruction = "Keep the original and create a separate family?";
            dialog.MainContent = reason;
            dialog.CommonButtons = TaskDialogCommonButtons.Cancel;
            dialog.DefaultButton = TaskDialogResult.Cancel;
            dialog.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, "Convert as Duplicate",
                "Create the loadable family in the same location and keep the original and its dependent elements.");
            return dialog.Show() == TaskDialogResult.CommandLink1;
        }

        private static string UniqueName(string sourceName, HashSet<string> existing)
        {
            var invalidCharacters = Path.GetInvalidFileNameChars();
            var stem = new String(sourceName.Select(character =>
                invalidCharacters.Contains(character) ? '_' : character).ToArray()).Trim().TrimEnd('.');
            stem = String.IsNullOrWhiteSpace(stem) ? "Converted Family" : stem + " Converted";
            if (!FamilyInPlaceOptionsWindow.IsValidFamilyName(stem))
                stem = "Converted Family";
            string name = stem;
            for (int i = 2; existing.Contains(name); i++)
                name = stem + " " + i;
            return name;
        }

        private static string[] ChooseDestinations(IntPtr owner, IList<FamilyInPlaceOptions> options)
        {
            if (options.Count == 1)
            {
                string file = ChooseDestination(options[0].Name);
                return file == null ? null : new[] { file };
            }

            string folder;
            while ((folder = ChooseOutputFolder(owner)) != null)
            {
                var paths = options.Select(option => Path.Combine(folder, option.Name + ".rfa")).ToArray();
                var conflict = paths.FirstOrDefault(path => File.Exists(path) || Directory.Exists(path));
                if (conflict == null) return paths;
                ButtonDialog.Show(ButtonName, "Choose another folder. " + Path.GetFileName(conflict) + " already exists.");
            }
            return null;
        }

        private static string ChooseDestination(string familyName)
        {
            var dialog = new SaveFileDialog
            {
                Title = "BIM TD - " + ButtonName,
                Filter = "Revit Family (*.rfa)|*.rfa",
                DefaultExt = ".rfa",
                AddExtension = true,
                CheckPathExists = true,
                OverwritePrompt = false,
                FileName = familyName
            };
            while (dialog.ShowDialog() == true)
            {
                var path = dialog.FileName;
                if (!String.Equals(Path.GetExtension(path), ".rfa", StringComparison.OrdinalIgnoreCase))
                    ButtonDialog.Show(ButtonName, "Choose a filename ending in .rfa.");
                else if (File.Exists(path) || Directory.Exists(path))
                    ButtonDialog.Show(ButtonName, "Choose a new filename. That path already exists.");
                else if (!String.Equals(Path.GetFileNameWithoutExtension(path), familyName, StringComparison.OrdinalIgnoreCase))
                    ButtonDialog.Show(ButtonName, "Keep the file name " + familyName + ".rfa to match the family name.");
                else
                    return path;
            }
            return null;
        }

        private static string PrepareCopyPath(string parent, string name)
        {
            return Path.Combine(parent, ".bimtd-" + Guid.NewGuid().ToString("N"), name + ".rfa");
        }

        private static bool OpenEditor(UIApplication app, string path)
        {
            UIDocument opened;
            try
            {
                opened = app.OpenAndActivateDocument(path);
                if (opened == null)
                    throw new InvalidOperationException("Revit did not activate the family document.");
            }
            catch (Exception error)
            {
                var dialog = ButtonDialog.Create(ButtonName);
                dialog.MainInstruction = "The project family was converted. The Family Editor could not open.";
                dialog.MainContent = error.Message;
                dialog.CommonButtons = TaskDialogCommonButtons.Close;
                dialog.Show();
                return false;
            }
            DeleteCopyAfterClosing(app.Application, opened.Document, path);
            try
            {
                ActivateReferencePlan(opened);
            }
            catch (Exception error)
            {
                var dialog = ButtonDialog.Create(ButtonName);
                dialog.MainInstruction = "The Family Editor opened. Revit could not activate the Ref. Level plan.";
                dialog.MainContent = error.Message;
                dialog.CommonButtons = TaskDialogCommonButtons.Close;
                dialog.Show();
            }
            return true;
        }

        private static void ActivateReferencePlan(UIDocument opened)
        {
            using (var views = new FilteredElementCollector(opened.Document).OfClass(typeof(ViewPlan)))
            {
                var plan = FamilyBatchFramework.FindReferencePlan(views.Cast<View>());
                if (plan == null)
                    throw new InvalidOperationException("This family has no reference-level floor plan.");
                if (opened.ActiveView == null || opened.ActiveView.Id != plan.Id)
                    opened.ActiveView = plan;
            }
        }

        private static void DeleteCopyAfterClosing(RevitApplication app, Document document, string path)
        {
            int? closingId = null;
            bool saved = false;
            EventHandler<DocumentSavedEventArgs> onSaved = (sender, args) =>
            {
                if (args.Status == RevitAPIEventStatus.Succeeded && document.Equals(args.Document) &&
                    String.Equals(args.Document.PathName, path, StringComparison.OrdinalIgnoreCase))
                    saved = true;
            };
            EventHandler<DocumentSavedAsEventArgs> onSavedAs = (sender, args) =>
            {
                if (args.Status == RevitAPIEventStatus.Succeeded && document.Equals(args.Document) &&
                    String.Equals(args.Document.PathName, path, StringComparison.OrdinalIgnoreCase))
                    saved = true;
            };
            EventHandler<DocumentClosingEventArgs> closing = (sender, args) =>
                closingId = document.Equals(args.Document) ? (int?)args.DocumentId : null;
            EventHandler<DocumentClosedEventArgs> closed = null;
            closed = (sender, args) =>
            {
                if (closingId != args.DocumentId || args.Status != RevitAPIEventStatus.Succeeded) return;
                app.DocumentSaved -= onSaved;
                app.DocumentSavedAs -= onSavedAs;
                app.DocumentClosing -= closing;
                app.DocumentClosed -= closed;
                if (!saved) DeleteCopy(path);
            };
            app.DocumentSaved += onSaved;
            app.DocumentSavedAs += onSavedAs;
            app.DocumentClosing += closing;
            app.DocumentClosed += closed;
        }

        private static void DeleteCopy(string path)
        {
            var directory = Path.GetDirectoryName(path);
            try
            {
                File.Delete(path);
                string prefix = Path.GetFileNameWithoutExtension(path);
                foreach (string file in Directory.EnumerateFiles(directory, prefix + ".*.rfa"))
                    if (System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(file), @"\.\d{4}\.rfa$",
                        System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                        File.Delete(file);
                Directory.Delete(directory);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private sealed class PostedInstance
        {
            internal readonly Document Project;
            internal readonly ElementId Id;
            internal readonly Action<Result> Completed;
            internal PostedInstance(Document project, ElementId id, Action<Result> completed)
            {
                Project = project;
                Id = id;
                Completed = completed;
            }
        }

        private sealed class ConversionFile
        {
            internal readonly string Copy, Destination;
            internal bool Published, Opened;
            internal ConversionFile(string copy, string destination) { Copy = copy; Destination = destination; }
        }

        private sealed class FolderOwner : Forms.IWin32Window
        {
            public IntPtr Handle { get; private set; }
            internal FolderOwner(IntPtr handle) { Handle = handle; }
        }

        private sealed class InPlaceFilter : ISelectionFilter
        {
            public bool AllowElement(Element element)
            {
                var familyInstance = element as FamilyInstance;
                var symbol = familyInstance == null ? null : familyInstance.Symbol;
                return symbol != null && symbol.Family != null && symbol.Family.IsInPlace;
            }

            public bool AllowReference(Reference reference, XYZ position) { return false; }
        }
    }
}
