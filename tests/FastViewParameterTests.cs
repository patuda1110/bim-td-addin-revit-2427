using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using BimTd.Revit;

internal static class FastViewParameterTests
{
    [STAThread]
    static int Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (sender, e) => {
            var path = Path.Combine(args[0], new AssemblyName(e.Name).Name + ".dll");
            return File.Exists(path) ? Assembly.LoadFrom(path) : null;
        };
        try { CheckSelectionTint(); CheckPicker(); CheckEditor(); CheckReferences(); Console.WriteLine("Fast Views parameter tests passed."); return 0; }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    static void CheckSelectionTint()
    {
        var id = Autodesk.Revit.DB.ElementId.InvalidElementId;
        var view = new SheetViewTemplateOption { Id = id, Name = "Level 1", Kind = "Floor Plan", CanDuplicate = true };
        var sheet = new SheetViewTargetOption { Id = id, Label = "A101" };
        var window = new SheetViewBatchWindow(new[] { view }, new[] { sheet }, ids => new SheetViewParameterOption[0]);
        try
        {
            window.Show();
            var grid = Find<DataGrid>(window);
            var rows = ((System.Windows.Data.ListCollectionView)grid.ItemsSource).SourceCollection as System.Collections.IList;
            for (int i = 1; i <= 3; i++) rows.Add(new SheetViewRequest { SourceViewId = id, RowNumber = i });
            Drain();
            var first = new DataGridCellInfo(rows[0], grid.Columns[2]);
            var last = new DataGridCellInfo(rows[2], grid.Columns[2]);
            grid.SelectedCells.Add(first);
            Drain();
            var picker = (ComboBox)grid.Columns[2].GetCellContent(rows[0]);
            var cell = RevitTableLayout.FindCell(picker);
            var normal = picker.Background;
            var single = Color.FromRgb(222, 239, 252);
            var multi = Color.FromRgb(201, 228, 250);
            Check(((SolidColorBrush)cell.Background).Color == single, "Keep the single-cell selection color");
            grid.SelectedCells.Add(last);
            Drain();
            Check(((SolidColorBrush)cell.Background).Color == multi && ((SolidColorBrush)picker.Background).Color == multi,
                "Tint the first cell and its picker when another cell is selected");
            Check(((ComboBox)grid.Columns[2].GetCellContent(rows[1])).Background == normal, "Skip unselected pickers");
            grid.SelectedCells.Add(new DataGridCellInfo(rows[1], grid.Columns[1]));
            grid.SelectedCells.Add(new DataGridCellInfo(rows[0], grid.Columns[4]));
            Drain();
            Check(((SolidColorBrush)RevitTableLayout.FindCell(grid.Columns[1].GetCellContent(rows[1])).Background).Color == multi,
                "Tint selected view names");
            Check(RevitTableLayout.FindCell(grid.Columns[4].GetCellContent(rows[0])).Background == Brushes.Gainsboro,
                "Keep unavailable sheet cells gray");
            var editor = (TextBox)picker.Template.FindName("PART_EditableTextBox", picker);
            var surface = VisualTreeHelper.GetParent(editor) as Border;
            Check(surface == null || surface.Background == picker.Background, "Keep the editable surface tinted");
            grid.SelectedCells.Remove(new DataGridCellInfo(rows[1], grid.Columns[1]));
            grid.SelectedCells.Remove(new DataGridCellInfo(rows[0], grid.Columns[4]));
            grid.SelectedCells.Remove(last);
            Drain();
            Check(((SolidColorBrush)cell.Background).Color == single && picker.Background == normal, "Restore single selection");
        }
        finally { window.Close(); }
    }

    static void CheckPicker()
    {
        var option = new SheetViewParameterOption { Key = SheetViewParameters.ViewTemplateKey, Name = "View Template" };
        var owner = new Window { Width = 180, Height = 95, ShowInTaskbar = false };
        owner.Show();
        Exception failure = null;
        try
        {
            owner.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => {
                var dialog = owner.OwnedWindows.Cast<Window>().Single();
                try
                {
                    var list = Find<ListBox>(dialog);
                    list.SelectedIndex = 0;
                    var add = ((Panel)dialog.Content).Children.OfType<DockPanel>().Single()
                        .Children.OfType<Button>().Single(button => button.IsDefault);
                    var background = (SolidColorBrush)add.Background;
                    var glyph = Find<System.Windows.Shapes.Path>(add);
                    Check(add.IsEnabled && background.Color == Color.FromRgb(198, 90, 17) &&
                        ((SolidColorBrush)glyph.Stroke).Color == Colors.White, "Wrong Fast Views add-button colors");
                    add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
                catch (Exception ex) { failure = ex; dialog.Close(); }
            }));
            var selected = SheetViewParameterGrid.Choose(owner, "bimTD - Fast Views", new[] { option }, primaryAdd: true);
            if (failure != null) throw failure;
            Check(selected == option, "Add did not return the selected parameter");
        }
        finally { owner.Close(); }
    }

    static void CheckReferences()
    {
        var scope = new SheetViewParameterOption { IsReference = true, Key = "Scope" };
        scope.AddNamedValue(12, "North Wing");
        scope.AddNamedValue(13, "Annex");
        scope.AddNamedValue(14, "Annex");
        scope.AddNamedValue(15, "Annex [14]");
        scope.AddNamedValue(17, "12");
        scope.AddSuggestedValue("9988");
        var names = scope.SuggestedValues.ToList();
        long id;
        Check(names.Count == 5 && !names.Contains("9988"), "Reference choices must only show named targets");
        Check(scope.TryNamedValue("north wing", out id) && id == 12, "Match a named reference regardless of case");
        Check(!scope.TryNamedValue("Annex", out id), "Ambiguous pasted name must not resolve to an arbitrary object");
        Check(scope.TryNamedValue("Annex [13]", out id) && id == 13, "First duplicate name");
        Check(scope.TryNamedValue("Annex [14]", out id) && id == 15, "A literal target name must stay selectable");
        Check(scope.TryNamedValue("Annex [14] [14]", out id) && id == 14, "Distinguish remaining duplicate");
        Check(scope.TryNamedValue("12", out id) && id == 17, "An actual numeric name takes precedence over a raw ID");
    }

    static void CheckEditor()
    {
        var rows = new ObservableCollection<SheetViewRequest> { new SheetViewRequest(), new SheetViewRequest(), new SheetViewRequest() };
        var grid = new DataGrid { AutoGenerateColumns = false, CanUserAddRows = false, SelectionUnit = DataGridSelectionUnit.Cell, ItemsSource = rows };
        var option = new SheetViewParameterOption { Key = "test", Name = "Value" };
        option.AddSuggestedValue("Level North");
        option.AddSuggestedValue("Level South");
        var column = SheetViewParameterGrid.AddColumn(grid, option);
        SheetViewParameterGrid.EnableEditing(grid, rows, previous => null, new SheetGridHistory(), () => {}, message => { throw new Exception(message); });
        var window = new Window { Content = grid, Width = 310, Height = 200, ShowInTaskbar = false };
        try
        {
            window.Show();
            window.UpdateLayout();
            var first = new DataGridCellInfo(rows[0], column);
            grid.CurrentCell = first;
            grid.SelectedCells.Add(first);
            grid.SelectedCells.Add(new DataGridCellInfo(rows[2], column));
            Check(grid.BeginEdit(), "Begin parameter edit");
            Drain();
            var combo = Find<ComboBox>(grid);
            var input = (TextBox)combo.Template.FindName("PART_EditableTextBox", combo);
            input.Focus();
            input.Text = "south";
            Drain();
            Check(combo.Items.Count == 1 && combo.IsDropDownOpen, "Typing part of a parameter value must filter and open the list");
            combo.SelectedIndex = 0;
            combo.IsDropDownOpen = false;
            Check(grid.CommitEdit(DataGridEditingUnit.Cell, true), "Commit dropdown choice");
            Check(rows[0].Parameters["test"] == "Level South" && rows[2].Parameters["test"] == "Level South", "Selected choice must reach both selected rows");
            Check(rows[1].Parameters["test"] == "", "Middle row must stay empty");
            Check(grid.BeginEdit(), "Begin custom text edit");
            Drain();
            combo = Find<ComboBox>(grid);
            input = (TextBox)combo.Template.FindName("PART_EditableTextBox", combo);
            input.Text = "Custom 42";
            Drain();
            Check(grid.CommitEdit(DataGridEditingUnit.Cell, true), "Commit custom text");
            Check(rows[0].Parameters["test"] == "Custom 42" && rows[2].Parameters["test"] == "Custom 42", "Custom text must reach both selected rows");

            var scope = new SheetViewParameterOption { Key = "scope", Name = "Scope Box", IsReference = true };
            scope.AddNamedValue(31, "Wing North");
            scope.AddNamedValue(32, "Wing South");
            var scopeColumn = SheetViewParameterGrid.AddColumn(grid, scope);
            grid.CurrentCell = new DataGridCellInfo(rows[0], scopeColumn);
            grid.SelectedCells.Clear();
            grid.SelectedCells.Add(grid.CurrentCell);
            grid.SelectedCells.Add(new DataGridCellInfo(rows[2], scopeColumn));
            Check(grid.BeginEdit(), "Begin reference edit");
            Drain();
            combo = Find<ComboBox>(grid);
            input = (TextBox)combo.Template.FindName("PART_EditableTextBox", combo);
            input.Focus();
            input.Text = "north";
            Drain();
            input.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(input),
                Environment.TickCount, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            Drain();
            Check(rows[0].Parameters["scope"] == "Wing North" && rows[2].Parameters["scope"] == "Wing North",
                "Enter must accept the single matching reference in both selected rows");
            var data = new DataObject(DataFormats.UnicodeText, "Wing South");
            grid.RaiseEvent(new DataObjectPastingEventArgs(data, false, DataFormats.UnicodeText));
            Drain();
            Check(rows[0].Parameters["scope"] == "Wing South" && rows[1].Parameters["scope"] == "" &&
                rows[2].Parameters["scope"] == "Wing South", "Paste a named scope into a discontiguous selection");
            long id;
            Check(rows[2].Parameters.ChoiceOption("scope").TryElementId(rows[2].Parameters["scope"], out id) && id == 32,
                "Pasted references must resolve to their original element");
            var template = new SheetViewParameterOption { Key = SheetViewParameters.ViewTemplateKey, Name = "View Template", IsReference = true };
            var compatible = new SheetViewParameterOption { Key = template.Key, Name = template.Name, IsReference = true };
            compatible.AddNamedValue(41, "Floor Plan - QA");
            template.SourceChoices = source => compatible;
            var templates = SheetViewParameterGrid.AddColumn(grid, template);
            grid.SelectedCells.Clear();
            grid.CurrentCell = new DataGridCellInfo(rows[0], templates);
            grid.SelectedCells.Add(grid.CurrentCell);
            Check(grid.BeginEdit(), "Begin view template edit");
            Drain();
            combo = Find<ComboBox>(grid);
            Check(combo.Items.Count == 1, "Source-specific view templates were not available");
            combo.SelectedIndex = 0;
            Check(grid.CommitEdit(DataGridEditingUnit.Cell, true), "Commit view template selection");
            Check(rows[0].Parameters.ChoiceOption(template.Key).TryNamedValue(rows[0].Parameters[template.Key], out id)
                && id == 41, "The displayed template did not resolve by name");
        }
        finally { window.Close(); }
    }

    static T Find<T>(DependencyObject parent) where T : DependencyObject
    {
        if (parent is T) return (T)parent;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var match = Find<T>(VisualTreeHelper.GetChild(parent, i));
            if (match != null) return match;
        }
        return null;
    }

    static void Drain() { Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => {})); }
    static void Check(bool value, string message) { if (!value) throw new Exception(message); }
}
