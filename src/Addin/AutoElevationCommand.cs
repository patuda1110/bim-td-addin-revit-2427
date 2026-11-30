using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Interop;

using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace BimTd.Revit
{
    public sealed class AutoElevationAvailability : IExternalCommandAvailability
    {
        public bool IsCommandAvailable(UIApplication application, CategorySet selectedCategories)
        {
            var ui = application == null ? null : application.ActiveUIDocument;
            return ui != null && !ui.Document.IsFamilyDocument;
        }
    }

    [Transaction(TransactionMode.Manual)]
    public sealed class AutoElevationCommand : IExternalCommand
    {
        const string ButtonName = "Auto Tag Elevation";

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            var application = data.Application;
            var ui = application.ActiveUIDocument;
            if (ui == null || ui.Document.IsFamilyDocument || ui.Document.IsReadOnly)
            {
                ButtonDialog.Show(ButtonName, "Open a writable Revit project to place spot elevations.");
                return Result.Cancelled;
            }
            var document = ui.Document;
            try
            {
                var views = CollectViews(document);
                var options = CollectTypes(document);
                if (views.Count == 0 || options.Count == 0)
                {
                    ButtonDialog.Show(ButtonName, views.Count == 0
                        ? "This project has no elevation, section or section detail views to tag."
                        : "Add a Spot Elevation type to this project before using Auto Tag Elevation.");
                    return Result.Cancelled;
                }

                var previews = new EmptyTagsPreview(document, 2400);
                var scans = new Dictionary<ElementId, AutoElevationPlacement.ViewScan>();
                Func<View, AutoElevationPlacement.ViewScan> scanFor = view =>
                {
                    AutoElevationPlacement.ViewScan scan;
                    if (!scans.TryGetValue(view.Id, out scan))
                    {
                        scan = new AutoElevationPlacement.ViewScan(document, view);
                        scans.Add(view.Id, scan);
                    }
                    return scan;
                };
                var window = new AutoElevationWindow(views, options, row => previews.Get(row.Id),
                    (row, settings) => PreviewView(document, row, settings, scanFor),
                    row => NavigateToView(ui, row), ui.ActiveView == null ? null : ui.ActiveView.Id);
                new WindowInteropHelper(window).Owner = application.MainWindowHandle;
                window.CheckAvailability((row, result) =>
                {
                    var view = document.GetElement(row.Id) as View;
                    if (!SupportedView(view)) throw new InvalidOperationException("The selected view is unavailable.");
                    return scanFor(view).CheckAvailability(result);
                });
                if (window.ShowDialog() != true) return Result.Cancelled;

                var summary = ApplyViews(document, window.RequestedViews, window.RequestedSettings, scanFor);
                ShowReport(summary);
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                ButtonDialog.Show(ButtonName, "Auto Tag Elevation could not complete.\n\n" + ex.Message);
                return Result.Cancelled;
            }
        }

        static void NavigateToView(UIDocument ui, AutoElevationViewRow row)
        {
            var view = ui.Document.GetElement(row.Id) as View;
            if (!SupportedView(view))
                throw new InvalidOperationException("The selected view is unavailable.");
            ui.ActiveView = view;
        }

        internal static IList<AutoElevationViewRow> CollectViews(Document document)
        {
            var sheetsByView = new Dictionary<ElementId, List<ViewSheet>>();
            using (var viewports = new FilteredElementCollector(document).OfClass(typeof(Viewport)))
            {
                foreach (Viewport viewport in viewports)
                {
                    var sheet = document.GetElement(viewport.SheetId) as ViewSheet;
                    if (sheet == null) continue;
                    List<ViewSheet> placed;
                    if (!sheetsByView.TryGetValue(viewport.ViewId, out placed))
                    {
                        placed = new List<ViewSheet>();
                        sheetsByView.Add(viewport.ViewId, placed);
                    }
                    placed.Add(sheet);
                }
            }

            var nameComparer = StringComparer.CurrentCultureIgnoreCase;
            using (var views = new FilteredElementCollector(document).OfClass(typeof(ViewSection)))
            {
                return views.Cast<ViewSection>().Where(SupportedView).Select(view => {
                    List<ViewSheet> placement;
                    sheetsByView.TryGetValue(view.Id, out placement);
                    var sheets = placement == null ? new string[0] : placement.OrderBy(sheet => sheet.SheetNumber, nameComparer)
                        .Select(sheet => sheet.SheetNumber + " — " + sheet.Name).Distinct(nameComparer).ToArray();
                    string kind = view.ViewType == ViewType.Detail ? "Detail View"
                        : view.ViewType == ViewType.Elevation ? "Elevation" : "Section";
                    return new AutoElevationViewRow(view.Id, view.Name, kind,
                        view.Scale, sheets.Length == 0 ? "Not on a sheet" : string.Join(" | ", sheets), sheets.Length != 0);
                }).OrderByDescending(row => row.IsOnSheet).ThenBy(row => row.Sheet, nameComparer)
                    .ThenBy(row => row.Name, nameComparer).ToList();
            }
        }

        internal static IList<AutoElevationTypeOption> CollectTypes(Document document)
        {
            var defaultId = document.GetDefaultElementTypeId(ElementTypeGroup.SpotElevationType);
            using (var types = new FilteredElementCollector(document).OfClass(typeof(SpotDimensionType)))
            {
                return types.Cast<SpotDimensionType>().Where(type => type.StyleType == DimensionStyleType.SpotElevation)
                    .OrderByDescending(type => type.Id == defaultId).ThenBy(type => type.Name, StringComparer.CurrentCultureIgnoreCase)
                    .Select(type => new AutoElevationTypeOption(type.Id, type.Name)).ToList();
            }
        }

        internal static AutoElevationPreview PreviewView(Document document, AutoElevationViewRow row, AutoElevationSettings settings,
            Func<View, AutoElevationPlacement.ViewScan> scanFor = null)
        {
            var view = document.GetElement(row.Id) as View;
            if (!SupportedView(view)) throw new InvalidOperationException("The selected view is unavailable.");
            using (var preview = new TransactionGroup(document, "Preview spot elevations"))
            {
                if (preview.Start() != TransactionStatus.Started)
                    throw new InvalidOperationException("Revit could not begin the preview.");
                try
                {
                    var result = AutoElevationPlacement.Apply(document, view, settings,
                        scanFor == null ? new AutoElevationPlacement.ViewScan(document, view) : scanFor(view));
                    var image = result.Created > 0 ? new EmptyTagsPreview(document, 2400).Get(view.Id) : null;
                    return new AutoElevationPreview(image, result);
                }
                finally
                {
                    if (preview.RollBack() != TransactionStatus.RolledBack)
                        throw new InvalidOperationException("Revit could not finish the preview.");
                }
            }
        }

        internal static AutoElevationResult ApplyViews(Document document, IList<AutoElevationViewRow> rows, AutoElevationSettings settings,
            Func<View, AutoElevationPlacement.ViewScan> scanFor = null)
        {
            var total = new AutoElevationResult();
            var used = new HashSet<ElementId>();
            using (var group = new TransactionGroup(document, "Auto Tag Elevation"))
            {
                if (group.Start() != TransactionStatus.Started)
                    throw new InvalidOperationException("Revit could not begin applying spot elevations.");
                foreach (var row in rows)
                {
                    if (!used.Add(row.Id)) continue;
                    var view = document.GetElement(row.Id) as View;
                    if (!SupportedView(view))
                    {
                        total.Failed++;
                        total.Errors.Add(row.Name + " — View is unavailable.");
                        continue;
                    }
                    var result = AutoElevationPlacement.Apply(document, view, settings,
                        scanFor == null ? new AutoElevationPlacement.ViewScan(document, view) : scanFor(view));
                    total.Created += result.Created;
                    total.Existing += result.Existing;
                    total.Targets += result.Targets;
                    total.Failed += result.Failed;
                    foreach (var error in result.Errors) total.Errors.Add(row.Name + " — " + error);
                    if (result.VisibilityNotice != null)
                        total.ViewNotices.Add(row.Name + " — " + result.VisibilityNotice);
                }
                if (total.Created > 0)
                {
                    if (group.Assimilate() != TransactionStatus.Committed)
                        throw new InvalidOperationException("Revit did not commit the new spot elevations.");
                }
                else group.RollBack();
            }
            return total;
        }

        static bool SupportedView(View view)
        {
            if (!(view is ViewSection) || view.IsTemplate || view.Scale <= 0) return false;
            if (view.ViewType == ViewType.Elevation || view.ViewType == ViewType.Section) return true;
            // Revit also uses ViewType.Detail for plan callouts. Include model details viewed from a section direction.
            return view.ViewType == ViewType.Detail && Math.Abs(view.ViewDirection.Z) < 1 - 1e-8;
        }

        static void ShowReport(AutoElevationResult result)
        {
            var report = ButtonDialog.Create(ButtonName);
            report.MainInstruction = "Placed " + result.Created + (result.Created == 1 ? " spot elevation." : " spot elevations.");
            report.MainContent = "Existing elevations kept: " + result.Existing + "\nCould not place: " + result.Failed;
            if (result.Errors.Count > 0 || result.ViewNotices.Count > 0)
            {
                var details = result.Errors.Concat(result.ViewNotices).Distinct().ToList();
                var messages = details.Take(20).ToList();
                if (messages.Count < details.Count) messages.Add("Additional views or targets were omitted from this report.");
                report.ExpandedContent = string.Join("\n", messages);
            }
            report.CommonButtons = TaskDialogCommonButtons.Close;
            report.Show();
        }
    }
}
