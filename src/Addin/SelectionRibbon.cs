using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using Autodesk.Revit.UI;

namespace BimTd.Revit
{
    internal sealed class SelectionRibbon : IDisposable
    {
        readonly RibbonPanel panel;
        readonly PushButton button;
        readonly bool created;
        readonly bool priorPanelVisible, priorVisible;
        readonly string priorAssembly, priorClass, priorAvailability, priorText, priorTip, priorDescription;
        readonly ImageSource priorImage, priorLargeImage, priorToolTipImage;

        internal SelectionRibbon(UIControlledApplication app)
        {
            panel = app.GetRibbonPanels(Engine.RibbonTabName).FirstOrDefault(p => p.Name == "Selection")
                ?? app.CreateRibbonPanel(Engine.RibbonTabName, "Selection");
            priorPanelVisible = panel.Visible;
            var item = panel.GetItems().FirstOrDefault(b => b.Name == "BimTd.SelectElements");
            if (item != null && !(item is PushButton)) throw new InvalidOperationException("The Select Elements ribbon item must be a push button.");
            button = item as PushButton;
            created = button == null;
            if (created)
            {
                button = (PushButton)panel.AddItem(new PushButtonData("BimTd.SelectElements", "Elements",
                    typeof(SelectElementsCommand).Assembly.Location, typeof(SelectElementsCommand).FullName));
            }
            else
            {
                priorAssembly = button.AssemblyName; priorClass = button.ClassName;
                priorAvailability = button.AvailabilityClassName; priorVisible = button.Visible;
                priorText = button.ItemText; priorTip = button.ToolTip; priorDescription = button.LongDescription;
                priorImage = button.Image; priorLargeImage = button.LargeImage;
                priorToolTipImage = button.ToolTipImage;
            }
            try
            {
                var assembly = typeof(SelectElementsCommand).Assembly.Location;
                var command = typeof(SelectElementsCommand).FullName;
                var availability = typeof(SelectionCommandAvailability).FullName;
                if (button.AssemblyName != assembly) button.AssemblyName = assembly;
                if (button.ClassName != command) button.ClassName = command;
                if (button.AvailabilityClassName != availability) button.AvailabilityClassName = availability;
                button.ItemText = "Elements";
                button.ToolTip = SelectionToolHelp.ElementsSummary;
                button.LongDescription = SelectionToolHelp.ElementsSteps;
                button.ToolTipImage = SelectionToolHelp.ElementsImage();
                button.Image = SelectionIcon.Create(16); button.LargeImage = SelectionIcon.Create(40);
                button.Visible = true; panel.Visible = true;
            }
            catch { Dispose(); throw; }
        }

        public void Dispose()
        {
            if (button == null) return;
            if (created)
            {
                button.Visible = false;
                if (panel.GetItems().All(item => !item.Visible)) panel.Visible = false;
                return;
            }
            if (button.AssemblyName != priorAssembly) button.AssemblyName = priorAssembly;
            if (button.ClassName != priorClass) button.ClassName = priorClass;
            if (button.AvailabilityClassName != priorAvailability) button.AvailabilityClassName = priorAvailability;
            button.ItemText = priorText; button.ToolTip = priorTip; button.LongDescription = priorDescription;
            button.Image = priorImage; button.LargeImage = priorLargeImage;
            button.ToolTipImage = priorToolTipImage;
            button.Visible = priorVisible; panel.Visible = priorPanelVisible;
        }
    }
}
