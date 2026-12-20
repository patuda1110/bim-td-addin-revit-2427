using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using BimTd.Revit;

class ModifySheetRenameTests
{
    static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T) yield return (T)child;
            foreach (var item in Descendants<T>(child)) yield return item;
        }
    }

    static void Layout(Window window)
    {
        window.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(delegate { }));
        window.UpdateLayout();
    }

    static ModifySheetRenameRow Row(int index, string name, params SheetViewportEntry[] viewports)
    {
        return new ModifySheetRenameRow(new SheetViewTargetOption { Number = "A" + index, Name = name }, false, viewports);
    }

    static void Drafts()
    {
        var row = Row(1, "Level [1]");
        var blankRule = new ModifySheetRule();
        row.UpdateRules(new ModifySheetRule("level", "$1", "P-", "-S"), new ModifySheetRule("A", "B", "", ""));
        Check(!row.Changed && row.NewName == row.OriginalName && row.NewNumber == row.Number, "Excluded sheets were modified.");
        row.Included = true;
        Check(row.NewName == "P-$1 [1]-S" && row.NewNumber == "B1", "Find or literal replacement failed.");
        row.NewName = "Manual name";
        row.NewNumber = "XX1";
        row.UpdateRules(new ModifySheetRule("[1]", "2"), blankRule);
        row.Included = false;
        row.Included = true;
        Check(row.NewName == "Manual name" && row.NewNumber == "XX1", "Manual edits were discarded.");
        row.CurrentName = "Level [1] mezzanine";
        Check(row.OriginalName == "Level [1]" && row.NewName == "Level 2 mezzanine" && row.NewNumber == "XX1", "Draft or true original lost.");
        row.RestoreName();
        row.RestoreNumber(true);
        Check(row.NewNumber == "A1", "Reset did not remove manual number.");
        row.UpdateRules(blankRule, blankRule);
        row.CurrentName = row.OriginalName;
        Check(!row.Changed, "No-op change survived.");
        row.NewName = "   ";
        Check(ModifySheetRename.Validate(new[] { row }, new[] { row.Number }).Contains(row.Number), "Blank name was accepted.");
        row.RestoreName();
        row.RestoreNumber(true);
        row.NewNumber = "  ";
        Check(ModifySheetRename.Validate(new[] { row }, new[] { row.Number }).Contains(row.Number), "Blank number was accepted.");
        row.NewNumber = "A|1";
        Check(ModifySheetRename.Validate(new[] { row }, new[] { row.Number }).Contains(row.Number), "Invalid number was accepted.");
    }

    static void Numbers()
    {
        var rows = new[] { Row(1, "Plan"), Row(2, "Plan"), Row(3, "Sections") };
        foreach (var row in rows) row.Included = true;
        var occupied = new[] { "A1", "A2", "A3", "P01", "BIMTD-TEMP-1" };
        rows[0].NewNumber = "a2";
        Check(ModifySheetRename.Validate(new[] {rows[0]}, occupied) != null, "Collision with unselected sheet.");
        rows[0].NewNumber = "p01";
        Check(ModifySheetRename.Validate(new[] {rows[0]}, occupied) != null, "Collision with placeholder.");
        rows[0].NewNumber = "R1";
        rows[1].NewNumber = "r1";
        Check(ModifySheetRename.Validate(rows, occupied) != null, "Duplicate new number.");
        rows[0].NewNumber = "A2";
        rows[1].NewNumber = "A3";
        rows[2].NewNumber = "A1";
        Check(ModifySheetRename.Validate(rows, occupied) == null, "Legal number rotation rejected.");
        var assigned = rows.ToDictionary(row => row, row => row.Number);
        var used = new HashSet<string>(occupied, StringComparer.OrdinalIgnoreCase);
        foreach (var change in ModifySheetRename.NumberAssignments(rows, occupied))
        {
            used.Remove(assigned[change.Key]);
            Check(used.Add(change.Value), "Intermediate number assignment collided.");
            assigned[change.Key] = change.Value;
        }
        Check(rows.All(row => assigned[row] == row.NewNumber), "Rotation failed.");
        rows[0].NewNumber = "a1";
        rows[1].NewNumber = "A2";
        rows[2].NewNumber = "A3";
        Check(ModifySheetRename.Validate(rows, occupied) == null, "Case-only number edit rejected.");
    }

    static ModifySheetRenameWindow Window(IList<ModifySheetRenameRow> rows)
    {
        return new ModifySheetRenameWindow(rows, rows.Select(row => row.Number).ToArray());
    }

    static void AddRules(ModifySheetRenameWindow window)
    {
        window.AddField(new SheetViewParameterOption { Key = "SheetNumber", Name = "Sheet Number" });
        window.AddField(new SheetViewParameterOption { Key = "SheetName", Name = "Sheet Name" });
        Layout(window);
    }

    static void Sequence()
    {
        var rows = new[] { Row(8, "Plan"), Row(3, "Plan"), Row(6, "Unused"), Row(2, "Plan") };
        var rule = new ModifySheetRule("A", "B", "AR-", "-S");
        foreach (var row in rows)
        {
            row.UpdateRules(new ModifySheetRule(), rule);
            row.Included = row.Number != "A6";
        }
        rows[1].NewNumber = "Manual";
        Check(!ModifySheetRename.SetSequence(rows, "   ") && rows[0].NewNumber == "AR-B8-S", "Blank sequence changed a draft.");
        Check(ModifySheetRename.NextNumber("  ARC 009 zz ") == "  ARC 010 zz " && ModifySheetRename.NextNumber("zz") == "aaa", "Mixed identifiers or spaces were lost.");
        Check(new ModifySheetRule(" ", "zz").Apply(" a  b ") == "zzazzzzbzz" && new ModifySheetRule("zz", " ").Apply("xZZx") == "x x", "Literal space or text replacement failed.");
        Check(ModifySheetRename.SetSequence(rows, "009"), "Starting number was rejected.");
        Check(rows.Select(row => row.NewNumber).SequenceEqual(new[] { "AR-009-S", "Manual", "A6", "AR-011-S" }),
            "Sequence lost leading zeros, table order, affixes or manual numbers.");
        var occupied = rows.Select(row => row.Number).Concat(new[] { "ar-009-s" });
        Check(ModifySheetRename.Validate(rows, occupied) != null, "Sequence collided with a reserved number.");
        rows[1].RestoreNumber(true);
        Check(rows[1].NewNumber == "AR-B3-S", "Use rule failed to restore replacement after sequence.");
        ModifySheetRename.SetSequence(rows, "999");
        Check(rows[1].NewNumber == "AR-1000-S", "Sequence overflow did not grow by one digit.");
    }

    static void Table(int size)
    {
        var rows = Enumerable.Range(0, size).Select(i => Row(i, i == 79 ? new string('W', 65) : "General plan")).ToList();
        var window = Window(rows);
        window.Left = -10000;
        window.Top = -10000;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        try
        {
            window.Show();
            Layout(window);
            var grid = Descendants<DataGrid>(window).Single();
            Check(!grid.IsVisible && Descendants<TextBlock>(window).Any(block => block.IsVisible &&
                block.Text.StartsWith(ModifySheetRename.SheetCount(size) + " in this project.")), "Unexpected starting state for " + size + " sheets.");
            Check(!Descendants<TextBox>(window).Any(box => box.IsVisible), "Rules appeared before Add.");
            var add = Descendants<Button>(window).Single(button => System.Windows.Automation.AutomationProperties.GetName(button) == "Add Parameter");
            Check(add.IsEnabled == (size > 0), "Wrong Add Parameter availability.");
            if (size == 0) return;
            AddRules(window);
            Check(grid.IsVisible && grid.Items.Count == size && grid.Columns.Select(c => c.Header.ToString()).SequenceEqual(
                new[] { "No.", "Include", "Show viewports", "Current Sheet Number", "New Sheet Number", "Current Sheet Name", "New Sheet Name" }),
                "Missing paired columns or unexpected sheet list.");
            Check(!Descendants<Button>(window).Single(b => Equals(b.Content, "Apply")).IsEnabled, "No-op batch was enabled.");
            Check(Descendants<Button>(window).Single(b => Equals(b.Content, "Renumber All Sheets")).IsEnabled, "All sheets must remain available.");
            Check(rows.Select(row => row.RowNumber).SequenceEqual(Enumerable.Range(1, size)), "Wrong sheet row indices.");
            Check(!Descendants<Button>(window).Any(b => Equals(b.Content, "Use rule") || Equals(b.Content, "Number in sequence")), "Removed toolbar controls are visible.");
            Check(!Descendants<TextBox>(window).Any(box => System.Windows.Automation.AutomationProperties.GetName(box) == "First number"),
                "Sequence input is permanently displayed.");

            if (size > 0)
            {
                var find = Descendants<TextBox>(window).Single(box => System.Windows.Automation.AutomationProperties.GetName(box) == "Sheet Number Find");
                find.Text = "missing";
                Layout(window);
                Check(Descendants<TextBlock>(window).Any(block => block.IsVisible && block.Text == "Please select at least one sheet."), "Missing selection hint.");
                rows[0].Included = true;
                Layout(window);
                Check(Descendants<TextBlock>(window).Any(block => block.IsVisible && block.Text == "No selected sheets match the entered rules."), "Missing unmatched-rule hint.");
                find.Text = "a0";
                Layout(window);
                Check(!Descendants<TextBlock>(window).Any(block => block.IsVisible && block.Text == "No selected sheets match the entered rules."), "Matching number kept the warning.");
                find.Text = "";
                Descendants<Button>(window).Single(b => Equals(b.Content, "Select all")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var prefix = Descendants<TextBox>(window).Single(box => System.Windows.Automation.AutomationProperties.GetName(box) == "Sheet Name Prefix");
                prefix.Text = "P-";
                Layout(window);
                Check(rows.All(row => row.Changed && row.NewName == "P-" + row.OriginalName), "Selected sheets were omitted.");
                Check(Descendants<Button>(window).Single(b => Equals(b.Content, "Apply")).IsEnabled, "Rename stayed disabled.");
            }
            foreach (var width in new[] { 640, 950 })
            {
                window.Width = width;
                Layout(window);
                foreach (var delta in new[] { -1000d, 85d })
                {
                    var header = Descendants<DataGridColumnHeader>(grid).Single(h => h.Column == grid.Columns[3]);
                    var grip = (Thumb)header.Template.FindName("PART_RightHeaderGripper", header);
                    grip.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
                    grip.RaiseEvent(new DragDeltaEventArgs(delta, 0) { RoutedEvent = Thumb.DragDeltaEvent });
                    grip.RaiseEvent(new DragCompletedEventArgs(delta, 0, false) { RoutedEvent = Thumb.DragCompletedEvent });
                    Layout(window);
                    var viewer = Descendants<ScrollViewer>(grid).First();
                    var last = Descendants<DataGridColumnHeader>(grid).Single(h => h.Column == grid.Columns.Last(c => c.Visibility == Visibility.Visible));
                    double edge = last.TranslatePoint(new Point(), grid).X + last.ActualWidth;
                    Check(edge >= viewer.ViewportWidth - 1, "A trailing filler column is visible.");
                    if (size == 80) Check(grid.Columns[5].MinWidth > 500, "Virtualized name lost its minimum width.");
                }
            }
            var minimize = Descendants<Button>(window).Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Minimize");
            minimize.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout(window);
            var restore = Descendants<Button>(window).Single(b => b.IsVisible && System.Windows.Automation.AutomationProperties.GetName(b) == "Restore Modify Sheets");
            restore.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout(window);
            Check(grid.IsVisible && grid.Items.Count == size, "Restore lost sheet rows.");
        }
        finally { window.Close(); }
    }

    static void MultipleSelection()
    {
        var rows = new[] { Row(1, "S1", new SheetViewportEntry(null, "General notes"), new SheetViewportEntry("10", "Roof"), new SheetViewportEntry("2", "Ground floor")),
            Row(2, "S2"), Row(3, "S3", new SheetViewportEntry(null, "Sections")), Row(4, "S4") };
        var window = Window(rows);
        window.Left = window.Top = -10000;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        try
        {
            window.Show();
            Layout(window);
            var grid = Descendants<DataGrid>(window).Single();
            AddRules(window);
            Check(grid.SelectionMode == DataGridSelectionMode.Extended && grid.SelectionUnit == DataGridSelectionUnit.FullRow, "Native multi-selection disabled.");
            SelectRow(grid, rows[0], ModifierKeys.None);
            SelectRow(grid, rows[2], ModifierKeys.Control);
            Check(grid.SelectedItems.Contains(rows[0]) && grid.SelectedItems.Contains(rows[2]) && grid.SelectedItems.Count == 2,
                "Ctrl selection failed: " + string.Join(",", grid.SelectedItems.Cast<ModifySheetRenameRow>().Select(row => row.Number)));
            SelectRow(grid, rows[0], ModifierKeys.None);
            SelectRow(grid, rows[2], ModifierKeys.Shift);
            Check(grid.SelectedItems.Count == 3 && !grid.SelectedItems.Contains(rows[3]), "Ctrl/Shift row selection failed.");
            var cells = Descendants<CheckBox>(grid).ToList();
            var include = cells.Single(c => c.DataContext == rows[0] && Equals(c.Tag, "Included"));
            var viewport = cells.Single(c => c.DataContext == rows[2] && Equals(c.Tag, "ShowViewports"));
            var disabled = cells.Single(c => c.DataContext == rows[1] && Equals(c.Tag, "ShowViewports"));
            Check(!disabled.IsEnabled, "Sheet without viewports has an active checkbox.");
            Toggle(include);
            Check(rows.Take(3).All(row => row.Included) && !rows[3].Included, "Batch Include lost multi-selection.");
            Toggle(viewport);
            Layout(window);
            Check(rows[0].ShowViewports && rows[2].ShowViewports && !rows[1].ShowViewports && !rows[3].ShowViewports, "Viewport selection ignored eligibility.");
            Check(((DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(rows[0])).DetailsVisibility == Visibility.Visible, "Selected detail did not expand.");
            Check(((DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(rows[1])).DetailsVisibility == Visibility.Collapsed, "Empty sheet details remained open.");
            var titles = Descendants<TextBlock>(grid).Where(b => b.IsVisible && (b.Text == "Ground floor" || b.Text == "General notes" || b.Text == "Sections")).ToArray();
            Check(titles.Length == 3 && titles.All(t => Math.Abs(t.TranslatePoint(new Point(), grid).X - titles[0].TranslatePoint(new Point(), grid).X) < 1), "Viewport names did not align across sheets.");
            Check(rows[0].Viewports.Select(v => v.ViewName).SequenceEqual(new[] { "Ground floor", "Roof", "General notes" })
                && rows[0].Viewports.Select(v => v.Position).SequenceEqual(new[] { 1, 2, 3 }) && rows[2].Viewports[0].Position == 1, "Viewport numbering or ordering changed.");
            Check(rows.Select(item => ((TextBlock)grid.Columns[0].GetCellContent(item)).Text).SequenceEqual(new[] { "1", "2", "3", "4" }),
                "Opening viewport details changed sheet indices.");
            RenumberDialog(window, "009", false);
            Check(rows[0].NewNumber == "A1", "Cancelling Renumber changed the preview.");
            RenumberDialog(window, "009", true);
            Check(rows.Select(item => item.NewNumber).SequenceEqual(new[] { "009", "010", "011", "A4" }), "Renumber did not use included sheets in table order.");
            rows[0].NewNumber = "MANUAL";
            var changedNumber = grid.Columns.Single(c => Equals(c.Header, "New Sheet Number"));
            Layout(window);
            var ownerCell = Descendants<DataGridCell>((DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(rows[0])).Single(c => c.Column == changedNumber);
            var menu = ownerCell.ContextMenu;
            menu.PlacementTarget = ownerCell;
            menu.IsOpen = true;
            ((MenuItem)menu.Items[0]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            menu.IsOpen = false;
            Check(rows[0].NewNumber == "009", "Restoring a manually edited number lost the generated sequence.");

            Toggle(viewport);
            Layout(window);
            Check(((DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(rows[0])).DetailsVisibility == Visibility.Collapsed, "Details did not collapse.");
            grid.CurrentCell = new DataGridCellInfo(rows[0], grid.Columns[2]);
            Space(grid);
            Check(rows[0].ShowViewports && rows[2].ShowViewports && !rows[1].ShowViewports, "Space on Viewports did not use eligible rows.");
            grid.CurrentCell = new DataGridCellInfo(rows[0], grid.Columns[1]);
            Space(grid);
            Check(rows.All(row => !row.Included) && rows[0].ShowViewports, "Space on Include changed the wrong property.");
            var draft = grid.Columns.Single(c => Equals(c.Header, "Current Sheet Number"));
            grid.CurrentCell = new DataGridCellInfo(rows[3], draft);
            Check(grid.BeginEdit(), "Current number cannot be edited on an excluded sheet.");
            ((TextBox)draft.GetCellContent(rows[3])).Text = "A1";
            grid.CommitEdit(DataGridEditingUnit.Cell, true);
            grid.CommitEdit(DataGridEditingUnit.Row, true);
            Check(rows[3].Included && rows[3].Number == "A4" && rows[3].NewNumber == "A1", "Current number did not stage the change.");
            Check(ModifySheetRename.Validate(new[] { rows[3] }, rows.Select(row => row.Number)) != null, "Draft collision was missed.");
            rows[3].SetSequence("001");
            rows[3].NewNumber = "Manual";
            rows[3].CurrentNumber = "A40";
            rows[3].UpdateRules(new ModifySheetRule(), new ModifySheetRule("A", "B"));
            Check(rows[3].NewNumber == "B40" && !rows[3].HasSequence, "Preview did not use the edited number.");
            foreach (var header in Descendants<DataGridColumnHeader>(grid).Where(h => h.Column != null))
            {
                bool result = Equals(header.Content, "New Sheet Number") || Equals(header.Content, "New Sheet Name");
                var brush = header.Foreground as SolidColorBrush;
                Check(result == (brush != null && brush.Color == Color.FromRgb(198, 90, 17)), "Wrong header accent.");
            }
            var current = grid.Columns.Single(c => c.SortMemberPath == "CurrentName" || Equals(c.Header, "Current Sheet Name"));
            grid.CurrentCell = new DataGridCellInfo(rows[3], current);
            Check(grid.BeginEdit(), "Current name cannot be edited.");
            var editor = (TextBox)current.GetCellContent(rows[3]);
            editor.Text = "Updated sheet";
            grid.CommitEdit(DataGridEditingUnit.Cell, true);
            grid.CommitEdit(DataGridEditingUnit.Row, true);
            Check(rows[3].CurrentName == "Updated sheet" && rows[3].OriginalName == "S4" && rows[3].NewName == "Updated sheet", "Editing Current name lost the draft.");
            var before = rows.Select(r => r.NewNumber).ToArray();
            RenumberDialog(window, " zz ", false, true);
            Check(rows.Count(r => r.Included) == 1 && rows.Select(r => r.NewNumber).SequenceEqual(before), "Cancel changed the all-sheets scope.");
            RenumberDialog(window, " zz ", true, true);
            Check(rows.All(r => r.Included) && rows.Select(r => r.NewNumber).SequenceEqual(new[] { " zz ", " aaa ", " aab ", " aac " }), "All sheets did not receive the literal alphabetic sequence.");
        }
        finally { window.Close(); }
    }

    static void CheckAddButton(Button button, bool enabled)
    {
        Check(button.IsEnabled == enabled, "Unexpected Add Parameter button state.");
        var face = Descendants<Border>(button).First();
        var color = ((SolidColorBrush)face.Background).Color;
        Check(color.R > color.G && color.G > color.B && color.R - color.B > 100, "Add Parameter needs an orange background.");
        var glyph = Descendants<System.Windows.Shapes.Path>(button).Single();
        Check(((SolidColorBrush)glyph.Stroke).Color == Colors.White, "Add Parameter needs a white plus.");
    }

    static void ExtraParameter()
    {
        var rows = new[] { Row(1, "Floor Plan"), Row(2, "Roof") };
        var field = new SheetViewParameterOption { Key = "-123", Name = "Drawn By" };
        var window = new ModifySheetRenameWindow(rows, new[] { "A1", "A2" }, () => new[] { field },
            (row, option) => row == rows[0] ? "AB" : null);
        try
        {
            window.Show();
            var add = Descendants<Button>(window).Single(button => System.Windows.Automation.AutomationProperties.GetName(button) == "Add Parameter");
            window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                var picker = window.OwnedWindows.Cast<Window>().Single(child => child.IsVisible);
                var confirm = Descendants<Button>(picker).Single(b => b.IsDefault);
                CheckAddButton(confirm, false);
                Descendants<ListBox>(picker).Single().SelectedItem = field;
                picker.UpdateLayout();
                CheckAddButton(confirm, true);
                confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }));
            add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout(window);
            Check(window.ActualHeight >= 360 && rows[0].Fields.ContainsKey(field.Key), "The picker did not open the editor.");
            window.AddField(field);
            Layout(window);
            var grid = Descendants<DataGrid>(window).Single();
            var current = grid.Columns.Single(c => Equals(c.Header, "Current Drawn By"));
            var result = grid.Columns.Single(c => Equals(c.Header, "New Drawn By"));
            Check(((TextBlock)current.GetCellContent(rows[0])).Text == "AB" && result.Visibility == Visibility.Visible && grid.Columns.Count == 5,
                "Added parameter did not immediately show its pair.");
            Check(!rows[1].Fields[field.Key].Editable, "Missing parameter was editable.");
            grid.CurrentCell = new DataGridCellInfo(rows[0], current);
            Check(grid.BeginEdit() && result.Visibility == Visibility.Visible, "Parameter edit did not show its preview.");
            ((TextBox)current.GetCellContent(rows[0])).Text = "CD";
            grid.CommitEdit(DataGridEditingUnit.Cell, true);
            grid.CommitEdit(DataGridEditingUnit.Row, true);
            var prefix = Descendants<TextBox>(window).Single(box =>
                System.Windows.Automation.AutomationProperties.GetName(box) == "Drawn By Prefix");
            prefix.Text = "Team ";
            Layout(window);
            Check(rows[0].Changed && rows[0].Fields[field.Key].Result == "Team CD" && !rows[1].Changed,
                "Rule did not update just the eligible sheet.");
            AddRules(window);
            var numberLabel = Descendants<TextBlock>(window).Single(t => t.Text == "Sheet Number");
            var nameLabel = Descendants<TextBlock>(window).Single(t => t.Text == "Sheet Name");
            var renumber = Descendants<Button>(window).Single(b => Equals(b.Content, "Renumber All Sheets"));
            double buttonTop = renumber.TranslatePoint(new Point(), window).Y;
            Check(buttonTop > numberLabel.TranslatePoint(new Point(), window).Y && buttonTop < nameLabel.TranslatePoint(new Point(), window).Y,
                "Renumber controls did not follow Sheet Number.");
            Check(add.TranslatePoint(new Point(), window).Y >= grid.TranslatePoint(new Point(), window).Y + grid.ActualHeight,
                "Add Parameter was not below the grid.");
            rows[0].CurrentName = "Revised";
            rows[0].NewName = "Final";
            rows[0].CurrentNumber = "ABC";
            rows[0].SetSequence("006");
            rows[0].NewNumber = "007";
            RemoveField(window, "Sheet Number");
            Check(!rows[0].NumberChanged && !rows[0].HasSequence && rows[0].CurrentNumber == "A1"
                && rows[0].NewName == "Final" && rows[0].Fields[field.Key].Result == "Team CD",
                "Removing the middle parameter left drafts or discarded another field.");
            Check(!Descendants<Button>(window).Any(button => button.IsVisible && Equals(button.Content, "Renumber All Sheets")),
                "Renumber actions survived removing Sheet Number.");
            RemoveField(window, "Drawn By");
            Check(rows.All(row => row.Fields.Count == 0) && grid.Columns.Count == 5 && rows[0].NewName == "Final",
                "Custom field removal changed another draft.");
            RemoveField(window, "Sheet Name");
            Check(!grid.IsVisible && !rows.Any(row => row.Changed || row.Included) && rows[0].CurrentName == "Floor Plan",
                "Last removal failed to reset the sheet list.");
            window.AddField(field);
            Layout(window);
            Check(grid.IsVisible && grid.Columns.Count == 5 && rows[0].Fields[field.Key].Current == "AB" &&
                !rows[0].Changed, "Re-adding a field reused a discarded value.");
            RemoveField(window, "Drawn By");
            AddRules(window);
            Check(grid.Columns.Count == 7 && rows[0].NewName == "Floor Plan" && rows[0].NewNumber == "A1",
                "Re-adding sheet fields failed.");
        }
        finally { window.Close(); }
    }

    static void RemoveField(Window window, string name)
    {
        var remove = Descendants<Button>(window).Single(button =>
            System.Windows.Automation.AutomationProperties.GetName(button) == "Remove " + name);
        remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Layout(window);
    }

    static void Toggle(CheckBox box)
    {
        var peer = UIElementAutomationPeer.CreatePeerForElement(box) ?? new CheckBoxAutomationPeer(box);
        ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)).Toggle();
    }

    [DllImport("user32.dll")]
    static extern bool GetKeyboardState(byte[] state);
    [DllImport("user32.dll")]
    static extern bool SetKeyboardState(byte[] state);

    static void SelectRow(DataGrid grid, ModifySheetRenameRow item, ModifierKeys modifiers)
    {
        var visualRow = (DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(item);
        var cell = Descendants<DataGridCell>(visualRow).Single(c => c.Column == grid.Columns[3]);
        ClickGridItem(cell, modifiers);
    }

    static void ClickGridItem(UIElement cell, ModifierKeys modifiers)
    {
        WithModifiers(modifiers, () =>
        {
            var down = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = Mouse.PreviewMouseDownEvent };
            cell.RaiseEvent(down);
            down.RoutedEvent = Mouse.MouseDownEvent;
            cell.RaiseEvent(down);
            cell.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = Mouse.MouseUpEvent });
        });
    }

    static void WithModifiers(ModifierKeys modifiers, Action action)
    {
        var previous = new byte[256];
        Check(GetKeyboardState(previous), "Could not inspect keyboard modifiers.");
        var keys = (byte[])previous.Clone();
        keys[0x11] = keys[0xa2] = modifiers == ModifierKeys.Control ? (byte)128 : (byte)0;
        keys[0x10] = keys[0xa0] = modifiers == ModifierKeys.Shift ? (byte)128 : (byte)0;
        try
        {
            Check(SetKeyboardState(keys), "Could not set modifiers on the test thread.");
            action();
        }
        finally { SetKeyboardState(previous); }
    }

    static void Space(DataGrid grid)
    {
        var key = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(grid), Environment.TickCount, Key.Space)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        WithModifiers(ModifierKeys.None, () => grid.RaiseEvent(key));
        Check(key.Handled, "Space was not handled by the checkbox column. Modifiers " + Keyboard.Modifiers + " selected " + grid.SelectedItems.Count);
    }

    static void RenumberDialog(Window window, string first, bool confirm, bool all = false)
    {
        var toolbarButton = Descendants<Button>(window).Single(button => Equals(button.Content, all ? "Renumber All Sheets" : "Renumber Specified Sheets"));
        Exception issue = null;
        window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            var dialog = window.OwnedWindows.Cast<Window>().Single(child => child.IsVisible);
            try
            {
                var input = Descendants<TextBox>(dialog).Single();
                var apply = Descendants<Button>(dialog).Single(button => Equals(button.Content, "Apply"));
                Check(Descendants<TextBlock>(dialog).Any(t => t.Text.Contains("including unchecked sheets")) == all, "Wrong scope warning.");
                input.Text = " ";
                Check(!apply.IsEnabled, "Invalid first number can be applied.");
                input.Text = first;
                Check(apply.IsEnabled, "Valid first number is disabled.");
                if (confirm) apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                else dialog.DialogResult = false;
            }
            catch (Exception ex) { issue = ex; dialog.Close(); }
        }));
        toolbarButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        if (issue != null) throw issue;
    }

    static void ResizeHeader(Window window, DataGrid grid, DataGridColumn column)
    {
        foreach (var delta in new[] { -900d, 85d })
        {
            var header = Descendants<DataGridColumnHeader>(grid).Single(h => h.Column == column);
            var grip = (Thumb)header.Template.FindName("PART_RightHeaderGripper", header);
            grip.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
            grip.RaiseEvent(new DragDeltaEventArgs(delta, 0) { RoutedEvent = Thumb.DragDeltaEvent });
            grip.RaiseEvent(new DragCompletedEventArgs(delta, 0, false) { RoutedEvent = Thumb.DragCompletedEvent });
            Layout(window);
            var viewer = Descendants<ScrollViewer>(grid).First();
            var last = Descendants<DataGridColumnHeader>(grid).Single(h => h.Column == grid.Columns.Last(c => c.Visibility == Visibility.Visible));
            Check(last.TranslatePoint(new Point(), grid).X + last.ActualWidth >= viewer.ViewportWidth - 1, "Trailing space.");
        }
    }

    static void BlockSelection()
    {
        var old = new CreateSheetTitleBlock(new Autodesk.Revit.DB.ElementId(71), "A1 : Standard");
        var target = new CreateSheetTitleBlock(new Autodesk.Revit.DB.ElementId(72), "A1 : Construction");
        var rows = Enumerable.Range(1, 80).Select(i => Row(i, "Plan " + i)).ToArray();
        foreach (var r in rows) r.SetBlock(null, old, old.Name, null);
        rows[2].SetBlock(null, null, "None", "No title block");
        rows[4].SetBlock(null, old, old.Name, "Pinned");
        rows[6].Included = true;
        var window = new ModifySheetRenameWindow(rows, rows.Select(r => r.Number).ToArray(), titleBlocks: new[] { old, target });
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = window.Top = -10000;
        try
        {
            window.Show();
            Layout(window);
            Descendants<Button>(window).Single(b => Equals(b.Content, "Show Title Block")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout(window);
            var grid = Descendants<DataGrid>(window).Single();
            Func<int, ModifierKeys, ComboBox> hit = (index, keys) =>
            {
                var panel = Descendants<Grid>(grid.Columns[4].GetCellContent(rows[index])).First();
                var box = panel.Children.OfType<ComboBox>().Single();
                ClickGridItem(panel.Children.OfType<Border>().Single(), keys);
                Layout(window);
                Check(box.IsDropDownOpen == (keys == ModifierKeys.None), "Wrong dropdown state at " + index);
                return box;
            };
            var picker = hit(0, ModifierKeys.None);
            picker.IsDropDownOpen = false;
            Layout(window);
            hit(3, ModifierKeys.Shift);
            hit(5, ModifierKeys.Control);
            Check(grid.SelectedItems.Count == 5, "Shift/Ctrl selection in Title Block");
            picker = hit(1, ModifierKeys.None);
            Check(grid.SelectedItems.Count == 5, "Lost multi-selection while opening the dropdown.");
            picker.SelectedItem = target;
            picker.IsDropDownOpen = false;
            Layout(window);
            Check(grid.SelectedItems.Count == 5 && rows.Where(r => r.Changed).SequenceEqual(new[] { rows[0], rows[1], rows[3], rows[5] }),
                "Dropdown did not update exactly the highlighted eligible sheets.");
            rows[3].NewBlock = old;
            picker = hit(0, ModifierKeys.None);
            picker.IsDropDownOpen = false;
            Layout(window);
            Check(rows[3].NewBlock == old, "Opening a dropdown silently replaced a different value.");
            picker = hit(0, ModifierKeys.None);
            var selected = (ComboBoxItem)picker.ItemContainerGenerator.ContainerFromItem(target);
            selected.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                { RoutedEvent = Mouse.PreviewMouseUpEvent });
            picker.IsDropDownOpen = false;
            Layout(window);
            Check(rows[3].NewBlock == target, "Re-selecting an unchanged value did not fill mixed rows.");
            picker = hit(7, ModifierKeys.None);
            picker.SelectedItem = target;
            picker.IsDropDownOpen = false;
            Layout(window);
            Check(rows[7].NewBlock == target && !rows[6].Changed && grid.SelectedItems.Count == 1, "Outside click changed the group.");
            grid.SelectAll();
            picker = hit(1, ModifierKeys.None);
            picker.SelectedItem = old;
            picker.IsDropDownOpen = false;
            Layout(window);
            Check(!rows.Any(r => r.Changed), "Restoring the original block failed.");
            picker = hit(0, ModifierKeys.None);
            picker.SelectedItem = target;
            picker.IsDropDownOpen = false;
            Layout(window);
            Check(rows[79].Changed && rows.Count(r => r.Changed) == 78 && !rows[4].Included, "Virtualized or locked rows mishandled.");
        }
        finally { window.Close(); }
    }

    static void Blocks(string folder)
    {
        var old = new CreateSheetTitleBlock(new Autodesk.Revit.DB.ElementId(71), "A1 : Standard");
        var target = new CreateSheetTitleBlock(new Autodesk.Revit.DB.ElementId(72), "A1 : Construction");
        var rows = Enumerable.Range(1, 7).Select(i => Row(100 + i, "Plan - Level " + i)).ToArray();
        foreach (var row in rows.Take(5)) row.SetBlock(null, old, old.Name, null);
        rows[5].SetBlock(null, null, "None", "Missing title block");
        rows[6].SetBlock(null, old, old.Name, "Pinned");
        foreach (var row in rows.Take(3).Concat(rows.Skip(5))) row.Included = true;
        var window = new ModifySheetRenameWindow(rows, rows.Select(r => r.Number).ToArray(), titleBlocks: new[] { old, target });
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = window.Top = -10000;
        try
        {
            window.Show();
            Layout(window);
            var add = Descendants<Button>(window).Single(b => Equals(b.Content, "Show Title Block"));
            add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout(window);
            var grid = Descendants<DataGrid>(window).Single();
            Check(grid.Columns.Count == 5 && grid.Columns[4].Header.ToString() == "Title Block", "Missing title block dropdown");
            var cell = Descendants<ComboBox>(grid.Columns[4].GetCellContent(rows[3])).Single();
            Check(cell.SelectedItem == old && !rows[3].Included, "Wrong initial title block.");
            cell.SelectedIndex = 1;
            Layout(window);
            Check(rows[3].Included && rows[3].NewBlock == target && rows.Count(r => r.Changed) == 1, "Direct edit on unchecked row.");
            cell.SelectedIndex = 0;
            rows[3].Included = false;
            var picker = Descendants<SheetViewSearchCombo<CreateSheetTitleBlock>>(window).Single();
            picker.SelectedIndex = 1;
            Layout(window);
            Descendants<Button>(window).Single(b => Equals(b.Content, "Set for Included")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout(window);
            Check(rows.Count(r => r.Changed) == 3 && rows[1].NewBlock == target && rows[4].NewBlock == old, "Wrong batch targets.");
            rows[1].Included = false;
            Check(!rows[1].Changed, "Unchecked block still pending.");
            rows[1].Included = true;
            Layout(window);
            Check(rows[1].Changed, "Missing block after re-including.");
            if (folder != null) Capture(window, Path.Combine(folder, "modify-title-block.png"));
            ResizeHeader(window, grid, grid.Columns[4]);
            AddRules(window);
            Check(grid.Columns.Count == 8, "Duplicate sheet label.");
            foreach (var row in rows) row.DiscardBlock();
            Descendants<Button>(window).Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Remove Title Block")
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout(window);
            Check(!rows.Any(r => r.Changed) && grid.Columns.Count == 7 && add.IsEnabled, "Failed to discard block drafts.");
            add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout(window);
            Check(!rows.Any(r => r.Changed) && grid.Columns.Count == 8, "Re-adding restored old changes.");
        }
        finally { window.Close(); }
    }

    static void Families(string folder)
    {
        var category = new ModifyFamilyCategory(null, "Doors");
        var owners = Enumerable.Range(0, 12).Select(i => new ModifyFamilyRow(new Autodesk.Revit.DB.ElementId(i+500),
            "Door - " + new[] { "Single", "Double", "Sliding", "Folding" }[i%4] + " " + (i/4+1), category, true, true, null)).ToArray();
        var rows = Enumerable.Range(0, 36).Select(i => new ModifyFamilyRow(new Autodesk.Revit.DB.ElementId(i+1),
            (800 + (i%3)*100) + " x 2100", category, true, false, null, familyName: owners[i/3].Name) {
            Owner = owners[i/3], UniqueId = "QA-" + i }).ToArray();
        IList<ModifyFamilyChange> applied = null;
        FamilyTarget chosen = FamilyTarget.LoadableType;
        FamilyScope area = FamilyScope.Project;
        var window = new ModifyFamiliesWindow(rows, r => {}, c => applied = c, r => {}, r => {},
            new ModifyFamilyScope(chosen, area), (t, a) => { chosen = t; area = a; });
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = window.Top = -10000;
        try
        {
            window.Show();
            Layout(window);
            var grid = Descendants<DataGrid>(window).Single();
            var inputs = Descendants<TextBox>(window).Where(b => System.Windows.Automation.AutomationProperties.GetName(b) != "")
                .ToDictionary(b => System.Windows.Automation.AutomationProperties.GetName(b));
            Action<string,int> click = (name, index) => {
                var button = Descendants<Button>(window).Where(b => Equals(b.Content, name)).ElementAt(index);
                Check(button.IsEnabled, "Disabled: " + name);
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Layout(window);
            };
            Check(grid.Items.Count == 36 && grid.Columns.Count == 3, "Missing families");
            if (folder != null) Capture(window, Path.Combine(folder, "modify-families.png"));
            inputs["Find"].Text = "Single";
            click("Find All",0);
            Check(grid.SelectedItems.Count == 9, "Find All");
            inputs["Prefix"].Text = "A-";
            click("Selected",0);
            click("Selected",0);
            Check(rows[1].FamilyText == "A-Door - Single 1" && owners.Count(o => o.Changed) == 3, "Duplicate affix or wrong scope");
            click("Undo",0);
            Check(!owners.Any(o => o.Changed), "Undo did not restore names");
            inputs["Replace"].Text = "Flush";
            click("Replace All",0);
            var combos = Descendants<ComboBox>(window).ToArray();
            var target = combos.Single(c => c.Items.Contains("Type Name"));
            target.SelectedIndex = 1;
            inputs["Suffix"].Text = " mm";
            click("All",1);
            click("Apply",0);
            Check(applied.Count == 39 && applied.Count(c => c.FamilyName == null) == 3, "Mixed apply");
            if (folder != null) Capture(window, Path.Combine(folder, "modify-family-rename.png"));
            string file = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".xlsx");
            try
            {
                FamilyWorkbook.Write(file, rows, false);
                var names = FamilyWorkbook.Read(file, rows);
                Check(names.Count == 48 && names[owners[0]] == "Door - Flush 1" && names[rows[0]] == "800 x 2100 mm", "Excel roundtrip");
                rows[0].UniqueId = "Other model";
                try { FamilyWorkbook.Read(file, rows); throw new Exception("Must reject wrong document"); }
                catch (InvalidDataException) {}
                rows[0].UniqueId = "QA-0";
            }
            finally { if (File.Exists(file)) File.Delete(file); }
            click("Undo",0);
            click("Undo",0);
            grid.CurrentCell = new DataGridCellInfo(rows[0],grid.Columns[0]);
            Check(grid.BeginEdit(), "Family name edit");
            ((TextBox)grid.Columns[0].GetCellContent(rows[0])).Text = "Entry";
            grid.CommitEdit(DataGridEditingUnit.Cell, true);
            grid.CommitEdit(DataGridEditingUnit.Row, true);
            Layout(window);
            Check(rows[2].FamilyText == "Entry", "Family edit not shared");
            click("Undo",0);
            inputs["Search"].Text = "Single 900";
            Layout(window);
            Check(grid.Items.Count == 3, "Keyword search");
            inputs["Search"].Clear();
            ResizeHeader(window,grid,grid.Columns[0]);
            combos.Single(c => c.Items.Contains("System Families")).SelectedIndex = 1;
            Check(chosen == FamilyTarget.SystemType, "System choice");
            var wall = new ModifyFamilyCategory(null, "Walls");
            var system = Enumerable.Range(1, 20).Select(i => new ModifyFamilyRow(new Autodesk.Revit.DB.ElementId(i),
                "Partition " + (i*10+60) + " mm", wall, true, false, null, familyName: "Basic Wall")).ToArray();
            window.ChangeScope(new ModifyFamilyScope(chosen, area), system);
            Layout(window);
            Check(!target.IsEnabled && target.SelectedIndex == 1 && !system[0].CanEditFamily, "System family locked");
            if (folder != null) Capture(window, Path.Combine(folder, "modify-family-group.png"));
            Descendants<RadioButton>(window).Single(b => Equals(b.Content, "Active View")).IsChecked = true;
            Check(area == FamilyScope.ActiveView, "Area choice");
            var tabs = Descendants<TabControl>(window).Single();
            Check(tabs.Items.Cast<TabItem>().Select(p => p.Header.ToString()).SequenceEqual(
                new[] { "Export", "Import", "Edit", "Worksets", "Health" }), "Missing tabs");
            foreach (int i in new[] { 0, 1, 3, 4, 2 })
            {
                tabs.SelectedIndex = i;
                Layout(window);
                var page = (TabItem)tabs.SelectedItem;
                var data = Descendants<DataGrid>(window).Single(g => g.IsVisible);
                Check(data.Columns.Count >= 3 && page.Content != null, "Empty page " + page.Header);
                if (i == 2) Check(data.Items.Count == system.Length, "Lost data on tab switch.");
            }
            Check(((TextBlock)grid.Columns[0].GetCellContent(system[0])).Text == "Basic Wall", "Wrong system name");
            var rule = new ModifyFamiliesWindow.WorkRule { Name = "Walls", Categories = new[] { "Walls" },
                Fields = new[] { "Family Name", "Type Name" }, Tests = new[] { "Contains", "Not Equals To" }, Values = new[] { "wall", "200" } };
            var copy = BimTd.Core.JsonCodec.Read<ModifyFamiliesWindow.WorkRule>(BimTd.Core.JsonCodec.Write(rule));
            var test = new ModifyFamiliesWindow.WorkRow { Category = "Walls", Family = "Basic Wall", Type = "300" };
            Check(copy.Matches(test), "Workset rule should match");
            test.Type = "200";
            Check(!copy.Matches(test), "Workset second condition");
            var tree = new TreeView();
            var fileRow = new ModifyFamiliesWindow.LibraryRow { Name = "Entry", Types = new[] { "800", "900" }, Category = "Doors" };
            ModifyFamiliesWindow.BuildTree(tree, new[] { fileRow }, false, 0, () => {});
            var parent = (TreeViewItem)tree.Items[0];
            Check(((TreeViewItem)parent.Items[0]).Items.Count == 2, "Family tree missing types");
            var toggle = (CheckBox)parent.Header;
            toggle.IsChecked = true;
            toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(fileRow.Listed, "Category did not select the family.");
            var prefs = new ModifyFamiliesWindow.LibrarySettings();
            string dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "btd-backup-" + Guid.NewGuid().ToString("N"))).FullName;
            string original = Path.Combine(dir, "Entry.rfa"), stage = Path.Combine(dir, "temp.rfa");
            string other = Path.Combine(dir, "Other.0001.rfa");
            File.WriteAllText(original, "before");
            File.WriteAllText(stage, "after");
            File.WriteAllText(other, "unrelated");
            ModifyFamiliesWindow.ReplaceLibraryFile(stage, original, prefs);
            var backup = Directory.GetFiles(Path.Combine(dir, "zBackup")).Single();
            Check(File.ReadAllText(backup) == "before" && File.ReadAllText(original) == "after" && File.Exists(other), "Backup isolation");
            File.Delete(other);
            File.Delete(original);
            File.Delete(backup);
            Directory.Delete(Path.Combine(dir, "zBackup"));
            Directory.Delete(dir);
        }
        finally { window.Close(); }
    }

    static void Screenshot(string path)
    {
        var names = new[] { "Cover Sheet", "Level 01 - Floor Plan", "Level 02 - Floor Plan", "Level 01 - Ceiling Plan",
            "Level 02 - Ceiling Plan", "Roof Plan", "North and South Elevations", "Building Sections" };
        var rows = names.Select((name, i) => Row(100 + i, name, i == 0 ? new SheetViewportEntry[0] :
            new[] { new SheetViewportEntry("A-01", name), new SheetViewportEntry(null, "General notes") })).ToArray();
        foreach (var row in rows.Skip(1).Take(4)) row.Included = true;
        rows[1].ShowViewports = true;
        var option = new CreateSheetTitleBlock(new Autodesk.Revit.DB.ElementId(11), "A1 : Standard");
        foreach (var row in rows) row.SetBlock(null, option, option.Name, null);
        var window = new ModifySheetRenameWindow(rows, rows.Select(r => r.Number).ToArray(), titleBlocks: new[] { option });
        window.Left = window.Top = -10000;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        try
        {
            window.Show();
            Layout(window);
            Capture(window, Path.Combine(Path.GetDirectoryName(path), "modify-sheet-start.png"));
            AddRules(window);
            var fields = Descendants<TextBox>(window).ToDictionary(box => System.Windows.Automation.AutomationProperties.GetName(box));
            fields["Sheet Name Find"].Text = "Level";
            fields["Sheet Name Replace with"].Text = "Floor";
            fields["Sheet Number Prefix"].Text = "GA-";
            RenumberDialog(window, "001", true);
            Layout(window);
            window.Width = 1300;
            Layout(window);
            Capture(window, path);
        }
        finally { window.Close(); }
    }

    static void Capture(Window window, string path)
    {
        var content = (FrameworkElement)window.Content;
        var image = new RenderTargetBitmap((int)Math.Ceiling(content.ActualWidth), (int)Math.Ceiling(content.ActualHeight),
            96, 96, PixelFormats.Pbgra32);
        var capture = new DrawingVisual();
        using (var context = capture.RenderOpen())
        {
            var bounds = new Rect(0, 0, content.ActualWidth, content.ActualHeight);
            context.DrawRectangle(window.Background, null, bounds);
            context.DrawRectangle(new VisualBrush(content), null, bounds);
        }
        image.Render(capture);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using (var stream = File.Create(path)) encoder.Save(stream);
    }

    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            if (args.Length > 0)
                AppDomain.CurrentDomain.AssemblyResolve += (sender, e) =>
                {
                    string path = Path.Combine(args[0], new AssemblyName(e.Name).Name + ".dll");
                    return File.Exists(path) ? Assembly.LoadFrom(path) : null;
                };
            string folder = args.Length > 1 ? Path.GetDirectoryName(args[1]) : null;
            BlockSelection();
            Console.WriteLine("PASS Modify Sheet Ctrl/Shift, dropdown re-selection, cancel, locked and off-screen title blocks.");
            Blocks(folder);
            Families(folder);
            Console.WriteLine("PASS 5 tabs, workset rules, backup isolation, Excel, title block dropdown, type name editing, scope and undo.");
            Drafts();
            Numbers();
            Sequence();
            MultipleSelection();
            ExtraParameter();
            foreach (int size in new[] { 0, 1, 80 }) Table(size);
            if (args.Length > 1) Screenshot(args[1]);
            Console.WriteLine("PASS Modify Sheet initial prompt, immediate pairs, removal and re-adding, drafts, number collisions and swaps, batch inclusion and viewport details, header drags and restore (0, 1 and 80 sheets).");
            return 0;
        }
        catch (Exception ex) { Console.WriteLine(ex); return 1; }
    }
}
