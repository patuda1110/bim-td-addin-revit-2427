using System.Windows;
using System.Windows.Media;
using Autodesk.Revit.UI;

namespace BimTd.Revit
{
    public sealed class SheetToolAvailability : IExternalCommandAvailability
    {
        public bool IsCommandAvailable(UIApplication application, Autodesk.Revit.DB.CategorySet categories)
        {
            var ui = application == null ? null : application.ActiveUIDocument;
            return ui != null && !ui.Document.IsFamilyDocument;
        }
    }

    internal sealed class SheetRibbon : ToolPanelRibbon
    {
        internal SheetRibbon(UIControlledApplication application) : base(application, "Sheet")
        {
            try
            {
                AddButton("BimTd.ModifySheets", "Modify\nSheets", typeof(ModifySheetsCommand), typeof(SheetToolAvailability),
                    Icon(EditOutline, 16), Icon(EditOutline, 32), "Export a sheet list or edit project sheets.",
                    "Choose Export to arrange columns and group the sheet list. Choose Modify Sheet to edit names, numbers, title blocks and parameters.");
                AddButton("BimTd.CreateSheets", "Fast\nSheets", typeof(CreateSheetsCommand), typeof(SheetToolAvailability),
                    Icon(SheetOutline, 16), Icon(SheetOutline, 32), "Create Revit sheets and set their parameters in a batch.",
                    "1. Enter the sheet name and number, and choose a title block.\n" +
                    "2. Add parameter columns and fill selected cells as needed.\n" +
                    "3. Click Create to build the listed sheets.");
                AddButton("BimTd.CreateViewsFromSheets", "Fast\nViews", typeof(SheetViewBatchCommand), typeof(SheetToolAvailability),
                    Icon(ViewOutline, 16), Icon(ViewOutline, 32), "Duplicate views and optionally place them on project sheets.",
                    "1. Click + View, choose a source, and enter how many views to add.\n" +
                    "2. Enter names and duplication modes. Use Prefix, Suffix and Update Name to name a range in the group.\n" +
                    "3. Check Place on Sheet for rows you want to place, select the sheets, and click Create.");
                AddButton("BimTd.TDSheet", TDExportLabels.Ribbon, typeof(TDSheetCommand), typeof(SheetToolAvailability),
                    Icon(ExportOutline,16), Icon(ExportOutline,32), "Export sheets and views to multiple formats.",
                    "Choose sheets and views, select formats, then review file names and click Create.");
                ShowPanel();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        const string ExportOutline = "M22,34 H7 V5 H25 L33,13 V18 M24,5 V14 H33 M12,19 H21 M17,27 H35 M28,20 L35,27 L28,34";
        const string ViewOutline = "M8,6 H34 V34 H8 Z M25,6 V34 M25,25 H34 M12,13 H21 V23 H12 Z M13,29 H21";
        const string SheetOutline = "M8,9 H28 V35 H8 Z M12,23 H24 M12,28 H24 M16,5 H34 V30 M21,13 V21 M17,17 H25";
        const string EditOutline = "M7,5 H29 V14 M7,5 V35 H28 V30 M12,12 H23 M12,17 H20 M15,30 L16,25 L30,11 L34,15 L20,29 Z M27,14 L31,18";

        static ImageSource Icon(string outline, int size)
        {
            var brush = new SolidColorBrush(Color.FromRgb(198, 90, 17));
            var pen = new Pen(brush, 2.3) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            var drawing = new DrawingGroup();
            drawing.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 40, 40))));
            drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse(outline)));
            drawing.Transform = new ScaleTransform(size / 40.0, size / 40.0);
            var image = new DrawingImage(drawing);
            image.Freeze();
            return image;
        }
    }
}
