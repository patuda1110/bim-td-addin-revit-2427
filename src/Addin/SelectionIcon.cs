using System;
using System.Windows;
using System.Windows.Media;

namespace BimTd.Revit
{
    internal static class SelectionIcon
    {
        internal static ImageSource Create(int size)
        {
            if (size < 1) throw new ArgumentOutOfRangeException("size");
            var drawing = new DrawingGroup();
            drawing.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 40, 40))));
            var background = new LinearGradientBrush(Color.FromRgb(215, 120, 40), Color.FromRgb(169, 74, 17), 90);
            drawing.Children.Add(new GeometryDrawing(background, new Pen(new SolidColorBrush(Color.FromRgb(157, 66, 16)), 1), new RectangleGeometry(new Rect(1, 1, 38, 38), 7, 7)));
            drawing.Children.Add(new GeometryDrawing(Brushes.White, null, Geometry.Parse("M20,9 L30,14.5 L20,20 L10,14.5 Z")));
            drawing.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(255, 216, 174)), null, Geometry.Parse("M10,16.5 L19,21.5 L19,32 L10,27 Z")));
            drawing.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromRgb(255, 242, 225)), null, Geometry.Parse("M21,21.5 L30,16.5 L30,27 L21,32 Z")));
            var selection = new Pen(new SolidColorBrush(Color.FromRgb(255, 235, 210)), 1.6) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            drawing.Children.Add(new GeometryDrawing(null, selection, Geometry.Parse("M12,6 L6,6 L6,12 M28,6 L34,6 L34,12 M6,28 L6,34 L12,34 M28,34 L34,34 L34,28")));
            if (size != 40) drawing.Transform = new ScaleTransform(size / 40.0, size / 40.0);
            var image = new DrawingImage(drawing); image.Freeze(); return image;
        }
    }
}
