using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Autodesk.Revit.DB;
using UIDocument = Autodesk.Revit.UI.UIDocument;
using Color = System.Windows.Media.Color;

namespace BimTd.Revit
{
    internal enum FamilyTarget { Loadable, LoadableType, SystemType, InPlace }
    internal enum FamilyScope { Project, ActiveView, Selection }

    internal sealed class ModifyFamilyScope
    {
        internal readonly FamilyTarget Target;
        internal readonly FamilyScope Scope;
        readonly HashSet<ElementId> members;
        internal bool Types { get { return Target == FamilyTarget.LoadableType || Target == FamilyTarget.SystemType; } }
        internal string Label
        {
            get
            {
                string kind = Target == FamilyTarget.SystemType ? "System Families" :
                    Target == FamilyTarget.InPlace ? "Model In-Place" : "Loadable Families";
                return kind + (Types ? "  /  Type Name" : "  /  Family Name") + "  ·  " +
                    (Scope == FamilyScope.Project ? "All" : Scope == FamilyScope.ActiveView ? "Active View" : "Selection");
            }
        }

        internal ModifyFamilyScope(FamilyTarget target, FamilyScope scope, HashSet<ElementId> members = null)
        {
            Target = target;
            Scope = scope;
            this.members = members;
        }

        internal bool Includes(ElementId id) { return Scope == FamilyScope.Project || (members != null && members.Contains(id)); }

        internal static ModifyFamilyScope Read(UIDocument ui, FamilyTarget target, FamilyScope scope)
        {
            if (scope == FamilyScope.Project) return new ModifyFamilyScope(target, scope);
            var doc = ui.Document;
            var ids = new HashSet<ElementId>();
            if (scope == FamilyScope.ActiveView)
            {
                if (!FilteredElementCollector.IsViewValidForElementIteration(doc, ui.ActiveView.Id))
                    throw new InvalidOperationException("This view cannot list visible elements. Choose All or Selection.");
                using (var elements = new FilteredElementCollector(doc, ui.ActiveView.Id).WhereElementIsNotElementType())
                    foreach (var item in elements) ids.Add(item.GetTypeId());
            }
            else
            {
                foreach (var id in ui.Selection.GetElementIds())
                {
                    var element = doc.GetElement(id);
                    if (element == null) continue;
                    var family = element as Family;
                    if (family != null) ids.UnionWith(family.GetFamilySymbolIds());
                    else ids.Add(element is ElementType ? id : element.GetTypeId());
                }
            }
            ids.Remove(ElementId.InvalidElementId);
            if (target == FamilyTarget.Loadable || target == FamilyTarget.InPlace)
                ids = new HashSet<ElementId>(ids.Select(doc.GetElement).OfType<FamilySymbol>()
                    .Where(s => s.Family != null).Select(s => s.Family.Id));
            return new ModifyFamilyScope(target, scope, ids);
        }
    }

    internal sealed class ModifyFamilyPicker : Window
    {
        readonly RadioButton loadable = Choice("Loadable Families"), system = Choice("System Families"),
            inPlace = Choice("Model In-Place");
        readonly RadioButton all = Choice("All Families"), active = Choice("Active View"), selected = Choice("Selection");
        readonly RadioButton families = Choice("Family Name"), types = Choice("Type Name");
        internal FamilyTarget Target { get { return system.IsChecked == true ? FamilyTarget.SystemType :
            inPlace.IsChecked == true ? FamilyTarget.InPlace : types.IsChecked == true ? FamilyTarget.LoadableType : FamilyTarget.Loadable; } }
        internal FamilyScope Scope { get { return selected.IsChecked == true ? FamilyScope.Selection :
            active.IsChecked == true ? FamilyScope.ActiveView : FamilyScope.Project; } }

        internal ModifyFamilyPicker(int selectionCount, ModifyFamilyScope previous = null)
        {
            Title = "bimTD - " + ModifyFamiliesWindow.ButtonName;
            Width = 515;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 13;
            Background = new SolidColorBrush(Color.FromRgb(246, 247, 249));
            var layout = new StackPanel();
            Content = new Border { Padding = new Thickness(18), Child = layout };
            layout.Children.Add(new TextBlock { Text = "Choose families", FontSize = 19, FontWeight = FontWeights.SemiBold });
            layout.Children.Add(Group("Family group", loadable, system, inPlace));
            layout.Children.Add(Group("Scope", all, active, selected));
            layout.Children.Add(Group("Edit", families, types));
            selected.Content = "Selection (" + selectionCount + ")";
            selected.IsEnabled = selectionCount > 0;
            var note = new TextBlock { Margin = new Thickness(0, 10, 0, 0), Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap };
            layout.Children.Add(note);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 16, 0, 0) };
            var open = RevitButtonLayout.Center(new Button { Content = "Continue", IsDefault = true, Width = 86, Height = 30,
                Background = new SolidColorBrush(Color.FromRgb(198, 90, 17)), Foreground = Brushes.White });
            open.Click += (s, e) => DialogResult = true;
            buttons.Children.Add(open);
            buttons.Children.Add(RevitButtonLayout.Center(new Button { Content = "Cancel", IsCancel = true,
                Width = 72, Height = 30, Margin = new Thickness(8, 0, 0, 0) }));
            layout.Children.Add(buttons);
            foreach (var option in new[] { loadable, system, inPlace })
                option.Checked += (s, e) =>
                {
                    families.IsEnabled = system.IsChecked != true;
                    types.IsEnabled = inPlace.IsChecked != true;
                    if (!families.IsEnabled) types.IsChecked = true;
                    if (!types.IsEnabled) families.IsChecked = true;
                    note.Text = !families.IsEnabled ? "System family names are fixed. Rename their types instead." :
                        !types.IsEnabled ? "Rename an in-place family or select a placed instance to convert it." :
                        "All Families includes families without placed instances.";
                };
            families.IsChecked = true;
            (previous != null && previous.Target == FamilyTarget.SystemType ? system :
                previous != null && previous.Target == FamilyTarget.InPlace ? inPlace : loadable).IsChecked = true;
            if (previous != null && previous.Types) types.IsChecked = true;
            (previous != null && previous.Scope == FamilyScope.ActiveView ? active :
                previous != null && previous.Scope == FamilyScope.Selection && selected.IsEnabled ? selected : all).IsChecked = true;
        }

        static RadioButton Choice(string label)
        {
            return new RadioButton { Content = label, Margin = new Thickness(0, 0, 15, 0), VerticalContentAlignment = VerticalAlignment.Center };
        }

        static UIElement Group(string title, params RadioButton[] choices)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 13, 0, 0) };
            panel.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 5) });
            var line = new WrapPanel();
            foreach (var choice in choices) line.Children.Add(choice);
            panel.Children.Add(line);
            return panel;
        }
    }
}
