using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using Autodesk.Revit.UI;

namespace BimTd.Revit
{
    internal sealed class PatternDefinitionsRibbon : IDisposable
    {
        readonly RibbonPanel panel;
        readonly PushButton button;
        readonly bool created, priorPanelVisible, priorVisible;
        readonly string priorAssembly, priorClass, priorAvailability, priorText, priorTip, priorDescription;
        readonly ImageSource priorImage, priorLargeImage, priorToolTipImage;

        internal PatternDefinitionsRibbon(UIControlledApplication app)
        {
            panel = app.GetRibbonPanels(Engine.RibbonTabName).First(p => p.Name == "Selection");
            priorPanelVisible = panel.Visible;
            var item = panel.GetItems().FirstOrDefault(candidate => candidate.Name == "BimTd.PatternDefinitions");
            if (item != null && !(item is PushButton)) throw new InvalidOperationException("The Pattern Definitions ribbon item must be a push button.");
            button = item as PushButton; created = button == null;
            if (created)
                button = (PushButton)panel.AddItem(new PushButtonData("BimTd.PatternDefinitions", "Pattern", typeof(PatternDefinitionsCommand).Assembly.Location, typeof(PatternDefinitionsCommand).FullName));
            else
            {
                priorAssembly = button.AssemblyName; priorClass = button.ClassName; priorAvailability = button.AvailabilityClassName;
                priorVisible = button.Visible; priorText = button.ItemText; priorTip = button.ToolTip; priorDescription = button.LongDescription;
                priorImage = button.Image; priorLargeImage = button.LargeImage;
                priorToolTipImage = button.ToolTipImage;
            }
            try
            {
                string assembly = typeof(PatternDefinitionsCommand).Assembly.Location;
                string command = typeof(PatternDefinitionsCommand).FullName;
                string availability = typeof(SelectionCommandAvailability).FullName;
                if (button.AssemblyName != assembly) button.AssemblyName = assembly;
                if (button.ClassName != command) button.ClassName = command;
                if (button.AvailabilityClassName != availability) button.AvailabilityClassName = availability;
                button.ItemText = "Pattern"; button.ToolTip = SelectionToolHelp.PatternSummary;
                button.LongDescription = SelectionToolHelp.PatternSteps;
                button.ToolTipImage = SelectionToolHelp.PatternImage();
                button.Image = Icon(16); button.LargeImage = Icon(40); button.Visible = true; panel.Visible = true;
            }
            catch { Dispose(); throw; }
        }

        internal static ImageSource Icon(int size)
        {
            var drawing = new DrawingGroup();
            drawing.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 40, 40))));
            var orange = new SolidColorBrush(Color.FromRgb(198, 90, 17));
            var pen = new Pen(orange, 1.8) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            drawing.Children.Add(new GeometryDrawing(Brushes.Transparent, pen, new RectangleGeometry(new Rect(4, 4, 24, 24), 3, 3)));
            drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse("M8,13 L13,8 M8,21 L21,8 M12,25 L25,12 M20,25 L25,20")));
            drawing.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromArgb(245, 255, 255, 255)), pen, new RectangleGeometry(new Rect(15, 17, 21, 19), 3, 3)));
            drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse("M19,22 L23,22 M27,22 L32,22 M19,27 L29,27 M32,27 L33,27 M19,32 L22,32 M26,32 L33,32")));
            if (size != 40) drawing.Transform = new ScaleTransform(size / 40.0, size / 40.0);
            var image = new DrawingImage(drawing); image.Freeze(); return image;
        }

        public void Dispose()
        {
            if (button == null) return;
            if (created) { button.Visible = false; if (panel.GetItems().All(item => !item.Visible)) panel.Visible = false; return; }
            if (button.AssemblyName != priorAssembly) button.AssemblyName = priorAssembly;
            if (button.ClassName != priorClass) button.ClassName = priorClass;
            if (button.AvailabilityClassName != priorAvailability) button.AvailabilityClassName = priorAvailability;
            button.ItemText = priorText; button.ToolTip = priorTip; button.LongDescription = priorDescription;
            button.ToolTipImage = priorToolTipImage;
            button.Image = priorImage; button.LargeImage = priorLargeImage; button.Visible = priorVisible; panel.Visible = priorPanelVisible;
        }
    }
}
