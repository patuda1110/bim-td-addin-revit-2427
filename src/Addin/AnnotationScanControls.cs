using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Autodesk.Revit.DB;

namespace BimTd.Revit
{
    internal enum AnnotationScanScope
    {
        EntireProject,
        CurrentView,
        CurrentSheet,
        SheetSet
    }

    internal sealed class AnnotationScanTarget
    {
        internal readonly AnnotationScanScope Scope;
        internal readonly View ActiveView;
        internal readonly ViewSheet Sheet;

        internal AnnotationScanTarget(View activeView, AnnotationScanScope scope)
        {
            Scope = scope;
            ActiveView = activeView;
            if (scope == AnnotationScanScope.SheetSet) throw new ArgumentException("Choose the sheets to check.");
            if (scope == AnnotationScanScope.EntireProject) return;
            if (scope == AnnotationScanScope.CurrentSheet)
            {
                Sheet = activeView as ViewSheet;
                if (Sheet == null) throw new InvalidOperationException("Open a sheet or click Deactivate View.");
            }
            else if (activeView == null || activeView.IsTemplate)
                throw new InvalidOperationException("Open a view or sheet in Revit before scanning.");
        }

        internal IEnumerable<ElementId> ViewIds()
        {
            if (Scope == AnnotationScanScope.CurrentView) return new[] { ActiveView.Id };
            return new[] { Sheet.Id }.Concat(Sheet.GetAllPlacedViews());
        }
    }

    internal static class AnnotationScanControls
    {
        internal static ComboBox ScopePicker(bool allowSheetSets = false)
        {
            var picker = new ComboBox
            {
                ItemsSource = allowSheetSets ? new[] { "Entire Project", "Current View", "Current Sheet", "Sheet Set" }
                    : new[] { "Entire Project", "Current View", "Current Sheet" },
                SelectedIndex = (int)AnnotationScanScope.CurrentSheet, MinWidth = 126, Padding = new Thickness(6, 3, 6, 3),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetName(picker, "Scan scope");
            return picker;
        }

        internal static bool ConfirmScope(Window owner, AnnotationScanScope scope, Func<bool> confirm = null)
        {
            if (scope != AnnotationScanScope.EntireProject) return true;
            if (confirm != null) return confirm();
            return ButtonDialog.Confirm(owner, "Are you sure you want to scan the entire project?\n\n"
                + "Large projects can take a while. Choose Current Sheet or Current View for a faster scan.");
        }

        internal static Button ScanButton()
        {
            var icon = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 1,5 L 1,1 L 5,1 M 9,1 L 13,1 L 13,5 M 13,9 L 13,13 L 9,13 M 5,13 L 1,13 L 1,9 M 3,7 L 11,7"),
                Stroke = new SolidColorBrush(System.Windows.Media.Color.FromRgb(198, 90, 17)),
                StrokeThickness = 1.4,
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(icon);
            content.Children.Add(new TextBlock { Text = "Scan", VerticalAlignment = VerticalAlignment.Center });
            var button = RevitButtonLayout.Center(new Button
            {
                Content = content, MinWidth = 80, Padding = new Thickness(11, 6, 11, 6),
                Margin = new Thickness(8, 0, 0, 0)
            });
            AutomationProperties.SetName(button, "Scan");
            return button;
        }
    }
}
