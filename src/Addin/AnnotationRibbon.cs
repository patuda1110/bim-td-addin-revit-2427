using System.Windows;
using System.Windows.Media;
using Autodesk.Revit.UI;

namespace BimTd.Revit
{
    internal sealed class AnnotationRibbon : ToolPanelRibbon
    {
        internal AnnotationRibbon(UIControlledApplication application) : base(application, "Annotation")
        {
            try
            {
                AddButton("BimTd.EmptyTags", "Tags\nCheck", typeof(EmptyTagsCommand), typeof(SelectionCommandAvailability),
                    Icon(false, 16), Icon(false, 32), "Check tags, material tags and keynotes for missing labels, hosts and varying values.",
                    "1. Start on Current Sheet or use + Set or Load Set. Click Scan.\n" +
                    "2. Select a result in the list.\n" +
                    "3. Click Go to View or Go To Sheet to review the annotation in Revit.");
                AddButton("BimTd.AnnotationOverlaps", "Annotation\nOverlaps", typeof(AnnotationOverlapCommand), typeof(SelectionCommandAvailability),
                    OverlapIcon(16), OverlapIcon(32), "Find overlaps between selected annotation categories.",
                    "1. Choose a scope and add the annotation pairs you want to check.\n" +
                    "2. Click Scan to list overlaps by sheet and view.\n" +
                    "3. Use Go to Sheet or Go to View to locate an overlap in Revit.");
                AddButton("BimTd.AutoTagElevation", "Auto Tag\nElevation", typeof(AutoElevationCommand), typeof(AutoElevationAvailability),
                    Icon(true, 16), Icon(true, 32), "Place spot elevations on floor tops and ceiling undersides.",
                    "1. Choose the floor and ceiling Spot Elevation types, alignment and offset.\n" +
                    "2. Check the views you want to tag. Use Preview to review a view or Go to View to open it.\n" +
                    "3. Click Apply to place spot elevations in the checked views.");
                ShowPanel();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        static ImageSource Icon(bool elevation, int size)
        {
            var ink = new SolidColorBrush(Color.FromRgb(198, 90, 17));
            var pen = new Pen(ink, 2.2) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            var drawing = new DrawingGroup();
            drawing.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 40, 40))));
            if (elevation)
            {
                drawing.Children.Add(new GeometryDrawing(null, pen, new EllipseGeometry(new Point(12, 24), 6, 6)));
                drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse(
                    "M3,24 H21 M12,15 V33 M16.2,19.8 L24,8 H36 M26,13 H36")));
                drawing.Children.Add(new GeometryDrawing(ink, null, Geometry.Parse(
                    "M29,20 Q30.5,25.5 36,27 Q30.5,28.5 29,34 Q27.5,28.5 22,27 Q27.5,25.5 29,20 Z")));
            }
            else
            {
                drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse("M6,6 H23 L35,18 20,34 6,20 Z")));
                drawing.Children.Add(new GeometryDrawing(null, pen, new EllipseGeometry(new Point(12, 12), 2, 2)));
                drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse("M16,18 C16,13 25,13 25,18 C25,21 21,21 21,24")));
                drawing.Children.Add(new GeometryDrawing(ink, null, new EllipseGeometry(new Point(21, 28), 1.4, 1.4)));
            }
            drawing.Transform = new ScaleTransform(size / 40.0, size / 40.0);
            var image = new DrawingImage(drawing);
            image.Freeze();
            return image;
        }

        static ImageSource OverlapIcon(int size)
        {
            var ink = new SolidColorBrush(Color.FromRgb(198, 90, 17));
            var outline = new Pen(ink, 2.3) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            var drawing = new DrawingGroup();
            drawing.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 40, 40))));
            drawing.Children.Add(new GeometryDrawing(null, outline, Geometry.Parse("M6,8 H29 V25 H6 Z M14,16 H35 V33 H14 Z M10,13 H23 M20,28 H31")));
            drawing.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromArgb(90, 198, 90, 17)), null,
                new RectangleGeometry(new Rect(14, 16, 15, 9))));
            drawing.Transform = new ScaleTransform(size / 40.0, size / 40.0);
            var image = new DrawingImage(drawing);
            image.Freeze();
            return image;
        }
    }
}
