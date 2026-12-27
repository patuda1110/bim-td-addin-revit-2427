using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Rect = System.Windows.Rect;
using Color = System.Windows.Media.Color;

namespace BimTd.Revit
{
    internal sealed class HelpRibbon : ToolPanelRibbon
    {
        internal HelpRibbon(UIControlledApplication application) : base(application, "Help")
        {
            try
            {
                AddButton("BimTd.Chatbot", HelpChatCommand.ButtonName.Replace(' ', '\n'), typeof(HelpChatCommand), typeof(EngineCommandAvailability),
                    Icon(16), Icon(32), "Find bimTD tools and suggest new workflows.",
                    "1. Ask a question in Vietnamese or English.\n" +
                    "2. Follow the panel and tool name in the answer.\n" +
                    "3. To suggest a tool, click New Feedback, describe the workflow and click Send Feedback.");
                ShowPanel();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        static ImageSource Icon(int size)
        {
            var ink = new SolidColorBrush(Color.FromRgb(198, 90, 17));
            var pen = new Pen(ink, 2.5) {
                LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round
            };
            const double artworkInset = 3;
            const double canvas = 34;
            double scale = size / canvas;
            var drawing = new DrawingGroup();
            drawing.Children.Add(new GeometryDrawing(Brushes.Transparent, null,
                new RectangleGeometry(new Rect(artworkInset, artworkInset, canvas, canvas))));
            drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse(
                "M9,6 H31 Q35,6 35,10 V26 Q35,30 31,30 H16 L8,35 V30 Q5,29 5,26 V10 Q5,6 9,6 Z M15,14 C15,8 26,8 26,14 C26,18 20,18 20,22")));
            drawing.Children.Add(new GeometryDrawing(ink, null, new EllipseGeometry(new System.Windows.Point(20, 26), 1.45, 1.45)));
            drawing.Transform = new MatrixTransform(scale, 0, 0, scale, -artworkInset * scale, -artworkInset * scale);
            var image = new DrawingImage(drawing);
            image.Freeze();
            return image;
        }
    }

    [Transaction(TransactionMode.ReadOnly)]
    public sealed class HelpChatCommand : IExternalCommand
    {
        internal const string ButtonName = HelpCatalog.ToolName;

        public Result Execute(ExternalCommandData data, ref string message, ElementSet elements)
        {
            try
            {
                var app = data.Application;
                var window = new HelpChatWindow(app.Application.VersionNumber);
                new WindowInteropHelper(window).Owner = app.MainWindowHandle;
                window.ShowDialog();
                return Result.Succeeded;
            }
            catch (Exception ex)
            {
                ButtonDialog.Show(ButtonName, ButtonName + " could not open.\n\n" + ex.Message);
                return Result.Cancelled;
            }
        }
    }
}
