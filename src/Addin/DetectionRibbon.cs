using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using Autodesk.Revit.UI;

namespace BimTd.Revit
{
    internal sealed class DetectionRibbon : ToolPanelRibbon
    {
        public DetectionRibbon(UIControlledApplication app) : base(app, "Detection")
        {
            try
            {
                HideButton("BimTd.EmptyTags");
                AddButton("BimTd.ModelClash", "Model Clash", typeof(ModelClashCommand), typeof(SelectionCommandAvailability),
                    Icon(16), Icon(40),
                    "Find overlapping solids in the active model.",
                    "1. Choose a Scope Box or Entire Project, then click Scan.\n" +
                    "2. Select a row to show or clear its color. Use the orange button to fill or clear all pairs.\n" +
                    "3. Choose a scope to create its 3D review. Use Open 3D Scanned View for existing reviews.");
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
            var pen = new Pen(ink, 2) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            var drawing = new DrawingGroup();
            drawing.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 40, 40))));
            drawing.Children.Add(new GeometryDrawing(null, pen, new RectangleGeometry(new Rect(5, 5, 21, 20), 2, 2)));
            drawing.Children.Add(new GeometryDrawing(null, pen, new RectangleGeometry(new Rect(14, 14, 21, 21), 2, 2)));
            drawing.Children.Add(new GeometryDrawing(ink, null, new RectangleGeometry(new Rect(14, 14, 12, 11))));
            if (size != 40) drawing.Transform = new ScaleTransform(size / 40.0, size / 40.0);
            var image = new DrawingImage(drawing);
            image.Freeze();
            return image;
        }
    }

    internal abstract class ToolPanelRibbon : IDisposable
    {
        readonly RibbonPanel panel;
        readonly bool priorPanelVisible;
        readonly Stack<Action> restoreButtons = new Stack<Action>();

        protected ToolPanelRibbon(UIControlledApplication app, string name)
        {
            panel = app.GetRibbonPanels(Engine.RibbonTabName).FirstOrDefault(candidate => candidate.Name == name)
                ?? app.CreateRibbonPanel(Engine.RibbonTabName, name);
            priorPanelVisible = panel.Visible;
        }

        protected void SetPanelTitle(string title)
        {
            string previous=panel.Title;
            if (previous==title) return;
            panel.Title=title;
            restoreButtons.Push(()=>panel.Title=String.IsNullOrEmpty(previous) ? panel.Name : previous);
        }

        protected void ShowPanel()
        {
            panel.Visible = true;
        }

        protected void HideButton(string id)
        {
            var item = panel.GetItems().FirstOrDefault(candidate => candidate.Name == id);
            if (item == null || !item.Visible) return;
            item.Visible = false;
            restoreButtons.Push(() => item.Visible = true);
        }

        protected void AddButton(string id, string label, Type command, Type availableWhen, ImageSource small, ImageSource large,
            string tooltip, string steps)
        {
            var item = panel.GetItems().FirstOrDefault(candidate => candidate.Name == id);
            var button = item as PushButton;
            if (item != null && button == null) throw new InvalidOperationException(id + " must be a push button.");
            string assembly = command.Assembly.Location;
            string className = command.FullName;
            if (button == null)
            {
                button = (PushButton)panel.AddItem(new PushButtonData(id, label, assembly, className));
                restoreButtons.Push(() => button.Visible = false);
            }
            else
            {
                var oldAssembly = button.AssemblyName;
                var oldClass = button.ClassName;
                var oldAvailability = button.AvailabilityClassName;
                var oldText = button.ItemText;
                var oldTip = button.ToolTip;
                var oldSteps = button.LongDescription;
                var oldImage = button.Image;
                var oldLargeImage = button.LargeImage;
                var oldVisible = button.Visible;
                restoreButtons.Push(() => {
                    if (button.AssemblyName != oldAssembly) button.AssemblyName = oldAssembly;
                    if (button.ClassName != oldClass) button.ClassName = oldClass;
                    if (button.AvailabilityClassName != oldAvailability) button.AvailabilityClassName = oldAvailability;
                    button.ItemText = oldText;
                    button.ToolTip = oldTip;
                    button.LongDescription = oldSteps;
                    button.Image = oldImage;
                    button.LargeImage = oldLargeImage;
                    button.Visible = oldVisible;
                });
            }
            if (button.AssemblyName != assembly) button.AssemblyName = assembly;
            if (button.ClassName != className) button.ClassName = className;
            var availability = availableWhen.FullName;
            if (button.AvailabilityClassName != availability) button.AvailabilityClassName = availability;
            button.ItemText = label;
            button.ToolTip = tooltip;
            button.LongDescription = steps;
            button.Image = small;
            button.LargeImage = large;
            button.Visible = true;
        }

        public void Dispose()
        {
            while (restoreButtons.Count > 0) restoreButtons.Pop()();
            panel.Visible = priorPanelVisible && panel.GetItems().Any(item => item.Visible);
        }
    }
}
