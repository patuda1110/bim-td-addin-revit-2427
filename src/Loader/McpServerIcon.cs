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
            var drawing = new DrawingGroup();
            using (var context = drawing.Open())
            {
                context.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, 16, 16));
                if (running)
                    context.DrawRectangle(orange, null, new Rect(3, 3, 10, 10));
                else
                    context.DrawGeometry(orange, null, Geometry.Parse("M 4,2 L 14,8 L 4,14 Z"));
            }
            var image = new DrawingImage(drawing);
            image.Freeze();
            return image;
        }
    }
}
