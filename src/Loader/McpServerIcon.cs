using System.Windows;
using System.Windows.Media;

namespace BimTd
{
    // Both the stable loader and reloadable engine compile this 16-DIP ribbon artwork.
    internal static class McpServerIcon
    {
        private static readonly ImageSource Start = Draw(false);
        private static readonly ImageSource Stop = Draw(true);

        internal static ImageSource ForListener(bool running)
        {
            return running ? Stop : Start;
        }

        private static ImageSource Draw(bool running)
        {
            var orange = new SolidColorBrush(Color.FromRgb(198, 90, 17));
            var outline = new Pen(orange, 1.5);
            var drawing = new DrawingGroup();
            using (var context = drawing.Open())
            {
                context.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 16, 16));
                context.DrawRoundedRectangle(null, outline, new Rect(0.75, 2.75, 6.5, 10.5), 1, 1);
                context.DrawLine(outline, new Point(1, 8), new Point(7, 8));
                context.DrawEllipse(orange, null, new Point(3, 5.5), 0.8, 0.8);
                context.DrawEllipse(orange, null, new Point(3, 10.5), 0.8, 0.8);

                if (running)
                    context.DrawRectangle(orange, null, new Rect(9, 4.5, 6.5, 6.5));
                else
                    context.DrawGeometry(orange, null, Geometry.Parse("M 9,2.75 L 15.75,8 L 9,13.25 Z"));
            }
            var image = new DrawingImage(drawing);
            image.Freeze();
            return image;
        }
    }
}

