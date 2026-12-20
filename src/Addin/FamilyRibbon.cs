using System.Windows;
using System.Windows.Media;
using Autodesk.Revit.UI;

namespace BimTd.Revit
{
    internal sealed class FamilyRibbon : ToolPanelRibbon
    {
        const string ConvertIcon = "M4,11 L12,7 20,11 20,24 12,28 4,24 Z M4,11 L12,15 20,11 M12,15 V28 M23,18 H35 M31,14 L35,18 31,22 M26,26 V34 H36 V26";
        const string CreateIcon = "M6,9 L13,5 23,9 23,22 13,26 6,22 Z M6,9 L13,13 23,9 M13,13 V26 M19,28 L27,32 35,28 V17 L29,14 M27,32 V21 M24,13 H35 M29.5,7.5 V18.5";
        const string ModifyIcon = "M4,11 L14,6 24,11 V21 M4,11 V25 L14,30 19,27 M4,11 L14,16 24,11 M14,16 V30 M21,28 L31,17 36,22 26,33 19,35 Z M28,20 L33,25";

        internal FamilyRibbon(UIControlledApplication app) : base(app, "Family")
        {
            try
            {
                AddButton("BimTd.ConvertInPlace", "Convert\nIn-Place", typeof(FamilyInPlaceCommand), typeof(FamilyProjectAvailability),
                    Icon(ConvertIcon, 16), Icon(ConvertIcon, 32), "Replace Model In-Place instances with loadable families.",
                    "1. Preselect Model In-Place instances, or pick them after opening the tool. Use Multiple and Finish to pick more than one.\n" +
                    "2. Choose Convert Only, Convert and Open, or a location for the family files.\n" +
                    "3. Revit replaces the selected instances in the project.");
                AddButton("BimTd.CreateFamilies", "Create\nFamilies", typeof(FamilyBatchCommand), typeof(FamilyBatchAvailability),
                    Icon(CreateIcon, 16), Icon(CreateIcon, 32), "Create family files with reference planes and labeled EQ dimensions.",
                    "1. Choose an output folder and add one row per family.\n" +
                    "2. Type or choose values, paste cells, or add a prefix or suffix.\n" +
                    "3. Click + Create to save the new RFA files.");
                AddButton("BimTd.ModifyFamilies", "Modify\nFamilies", typeof(ModifyFamiliesCommand), typeof(FamilyProjectAvailability),
                    Icon(ModifyIcon, 16), Icon(ModifyIcon, 32), "Manage loadable families, system types and in-place families.",
                    "1. Choose a group, a scope and the name to edit. Filter by category or keyword.\n" +
                    "2. Edit Name directly, or select rows and use Rename or Change Category. Review the preview and confirm Apply.\n" +
                    "3. Use Go to View to focus a placed instance, or Convert In-Place for a selected Model In-Place instance.");
                ShowPanel();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        static ImageSource Icon(string path, int size)
        {
            var brush = new SolidColorBrush(Color.FromRgb(198, 90, 17));
            var stroke = new Pen(brush, 2.25) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            var drawing = new DrawingGroup();
            drawing.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 40, 40))));
            drawing.Children.Add(new GeometryDrawing(null, stroke, Geometry.Parse(path)));
            if (size != 40) drawing.Transform = new ScaleTransform(size / 40.0, size / 40.0);
            var image = new DrawingImage(drawing);
            image.Freeze();
            return image;
        }
    }

    public sealed class FamilyProjectAvailability : IExternalCommandAvailability
    {
        public bool IsCommandAvailable(UIApplication application, Autodesk.Revit.DB.CategorySet selection)
        {
            var ui = application.ActiveUIDocument;
            return ui != null && !ui.Document.IsFamilyDocument;
        }
    }

    public sealed class FamilyBatchAvailability : IExternalCommandAvailability
    {
        public bool IsCommandAvailable(UIApplication application, Autodesk.Revit.DB.CategorySet selection)
        {
            return application.ActiveUIDocument != null;
        }
    }
}
