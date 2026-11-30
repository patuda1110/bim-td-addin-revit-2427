using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BimTd.Revit
{
    internal static class SelectionToolHelp
    {
        internal const string ElementsSummary = "Select placed elements by category and Properties.";
        internal const string ElementsSteps =
            "Create a filter or reuse saved conditions, then apply the matching selection.\n\n" +
            "1. Choose Entire project or Current view.\n" +
            "2. Choose a saved filter and click Run, or click + New Filter.\n" +
            "3. In the editor, choose a Category and use + to add Properties conditions from top to bottom.\n" +
            "4. Review Available. Use Create Filter to name a new filter or Update Filter to save changes to the named filter.\n" +
            "5. Click Select to select the matching elements in Revit.\n\n" +
            "Selecting a saved filter previews its conditions. Edit opens that filter, and Back returns to Elements. Delete removes the selected saved filter after confirmation. " +
            "Saved filters use the selected Search in scope. After running a filter, switching scope refreshes Available automatically. " +
            "Undo or Ctrl+Z outside text fields restores deletions while Elements stays open. " +
            "At zero results, the information icon explains why another filter cannot be added. Type filters are excluded.";
        internal const string PatternSummary = "Manage project styles, patterns and material Identity Data.";
        internal const string PatternSteps =
            "1. Choose Line Styles, Line Patterns, Fill Patterns or Materials from Group.\n" +
            "2. Filter with Keyword and select the items to work on.\n" +
            "3. Use Rename and Apply to change names. To remove styles or patterns, click Delete and confirm the listed names and IDs.\n" +
            "4. For materials, select one and open Identity Data to edit its properties, then click Apply.\n\n" +
            "Materials includes every material defined in the project. Undo or Ctrl+Z outside text fields reverses the last change.";

        static readonly Brush Orange = new SolidColorBrush(Color.FromRgb(198, 90, 17));
        static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(44, 52, 62));
        static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(96, 105, 115));
        static readonly Pen Border = new Pen(new SolidColorBrush(Color.FromRgb(223, 225, 229)), 1);

        internal static ImageSource ElementsImage() { return Render(false); }
        internal static ImageSource PatternImage() { return Render(true); }

        static ImageSource Render(bool pattern)
        {
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(250, 248, 245)), Border, new Rect(1, 1, 358, 173), 7, 7);
                Text(dc, pattern ? "FIND  >  REVIEW  >  APPLY" : "FILTER  >  REVIEW  >  SELECT", 14, 11, 12, Orange, true);
                if (pattern)
                {
                    Card(dc, 14, 36, 332, 28); Text(dc, "Group", 23, 42, 11, Muted, false);
                    Text(dc, "Line Styles / Line Patterns / Fill Patterns", 73, 42, 11, Ink, false);
                    Card(dc, 14, 72, 332, 53);
                    Row(dc, 80, "Detail Blue", true); Row(dc, 102, "Detail Red", true);
                    Text(dc, "Ctrl / Shift: select multiple", 22, 137, 11, Muted, false);
                    dc.DrawRoundedRectangle(Orange, null, new Rect(237, 134, 109, 27), 4, 4);
                    Text(dc, "Rename / Delete", 247, 140, 11, Brushes.White, true);
                }
                else
                {
                    Card(dc, 14, 36, 218, 85);
                    Text(dc, "1  Category", 23, 44, 11, Muted, false); Text(dc, "Walls", 130, 44, 11, Ink, true);
                    dc.DrawLine(Border, new Point(22, 66), new Point(223, 66));
                    Text(dc, "2  Base Constraint", 23, 73, 11, Muted, false); Text(dc, "Level 1", 151, 73, 11, Ink, false);
                    Text(dc, "+  Add a Properties filter", 23, 99, 11, Orange, false);
                    Card(dc, 242, 36, 104, 85); Text(dc, "Available: 3", 252, 47, 12, Ink, true);
                    Text(dc, "Wall A   |  101", 252, 70, 10, Muted, false);
                    Text(dc, "Wall B   |  102", 252, 86, 10, Muted, false);
                    Text(dc, "Wall C   |  103", 252, 102, 10, Muted, false);
                    Text(dc, "Read top to bottom", 22, 142, 11, Muted, false);
                    dc.DrawRoundedRectangle(Orange, null, new Rect(242, 134, 104, 27), 4, 4);
                    Text(dc, "Select", 276, 139, 12, Brushes.White, true);
                }
            }
            var image = new RenderTargetBitmap(360, 175, 96, 96, PixelFormats.Pbgra32);
            image.Render(visual); image.Freeze(); return image;
        }

        static void Card(DrawingContext dc, double x, double y, double width, double height)
        { dc.DrawRoundedRectangle(Brushes.White, Border, new Rect(x, y, width, height), 4, 4); }

        static void Row(DrawingContext dc, double y, string name, bool selected)
        {
            dc.DrawRectangle(selected ? Orange : Brushes.White, Border, new Rect(23, y + 1, 12, 12));
            Text(dc, "✓", 24, y - 1, 11, Brushes.White, true); Text(dc, name, 44, y, 11, Ink, false);
            dc.DrawLine(new Pen(Orange, 1), new Point(258, y + 6), new Point(330, y + 6));
        }

        static void Text(DrawingContext dc, string text, double x, double y, double size, Brush color, bool bold)
        {
            dc.DrawText(new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal),
                size, color, 1.0), new Point(x, y));
        }
    }
}
