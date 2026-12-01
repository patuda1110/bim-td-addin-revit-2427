using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Packaging;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml;
using BimTd.Revit;

class ModifySheetExportTests
{
    static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    [STAThread]
    static void Main(string[] args)
    {
        var output = args[0];
        var discipline = new ModifySheetExportField { Id = 51, Name = "Discipline" };
        var notes = new ModifySheetExportField { Id = 84, Name = "Notes" };
        var rows = new[] { "A10", "A2", "001", "A5", "A8" }
            .Select(number => new ModifySheetExportRow { Number = number, Name = "=Δ & <Plan>" }).ToList();
        rows[0].Values[51] = rows[1].Values[51] = "Group 2";
        rows[2].Values[51] = "Group 10";
        rows[4].Values[51] = " ";
        rows[1].Values[84] = "A\r\nB";
        var columns = new[] { notes, ModifySheetExportField.SheetName, discipline, ModifySheetExportField.Number };
        var groups = new[] { discipline, notes };
        ModifySheetExportWorkbook.Write(output, rows, columns, groups);
        var xml = ReadSheet(output);
        var table = xml.GetElementsByTagName("row").Cast<XmlElement>()
            .Select(r => r.ChildNodes.Cast<XmlElement>().Select(c => c.InnerText).ToArray()).ToList();
        Require(table[0].SequenceEqual(columns.Select(field => field.Name)), "Custom order of required and optional columns");
        var actualSheets = table.Skip(1).Where(r => r.Length == 4).ToList();
        Require(actualSheets.Select(r => r[3]).SequenceEqual(new[] { "A2", "A10", "001", "A5", "A8" }), "Natural nested grouping");
        Require(actualSheets[0][1] == "=Δ & <Plan>" && actualSheets[0][0] == "A\r\nB", "Preserve text");
        var compact = ModifySheetExportOrder.Preview(rows, groups).ToList();
        var paths = compact.OfType<ModifySheetExportPath>().ToArray();
        Require(paths.Length == 4 && paths[0].Ancestors == "Group 2  ›  " && paths[0].Leaf == "A B" &&
            paths[1].Leaf == "(No value)" && paths[2].Ancestors == "Group 10  ›  " &&
            paths[3].Description.StartsWith("Discipline: (No value)"), "Sibling branches, blank values or shared groups lost");
        Require(!compact.Zip(compact.Skip(1), (a, b) => a is ModifySheetExportPath && b is ModifySheetExportPath).Any(b => b),
            "Stacked preview headers");
        Require(compact.OfType<ModifySheetExportRow>().Select(r => r.Number).SequenceEqual(actualSheets.Select(c => c[3])),
            "Preview and workbook sheets differ in order");
        var arranged = ModifySheetExportOrder.Arrange(rows, groups).ToList();
        Require(table.Count == arranged.Count + 1, "Outline row count");
        for (int i = 0; i < arranged.Count; i++)
        {
            var header = arranged[i] as ModifySheetExportGroup;
            var expected = header == null ? columns.Select(((ModifySheetExportRow)arranged[i]).Value).ToArray() : new[] { header.IndentedLabel };
            Require(expected.SequenceEqual(table[i + 1]), "Mismatch between preview and workbook row " + i);
        }
        Require(table.Any(r => r.Length == 1 && r[0] == "Discipline: (No value)"), "Missing blank group");
        Require(xml.GetElementsByTagName("mergeCell").Count == arranged.OfType<ModifySheetExportGroup>().Count(), "Group bands");
        Require(xml.GetElementsByTagName("row").Cast<XmlElement>().Any(r => r.GetAttribute("outlineLevel") == "2"), "Excel outline depth");
        Require(xml.GetElementsByTagName("c").Cast<XmlElement>().All(cell => cell.GetAttribute("t") == "inlineStr")
            && xml.GetElementsByTagName("f").Count == 0, "Literal text cells");
        var visible = new[] { ModifySheetExportField.Number, ModifySheetExportField.SheetName };
        ModifySheetExportWorkbook.Write(output, rows, visible, groups);
        var groupedRows = ReadSheet(output).GetElementsByTagName("row").Cast<XmlElement>().ToList();
        Require(groupedRows.First().ChildNodes.Cast<XmlElement>().Select(c => c.InnerText).SequenceEqual(visible.Select(f => f.Name)), "Hidden grouping field in Excel columns");
        Require(groupedRows.Any(r => r.InnerText == "Discipline: Group 2") && groupedRows.Any(r => r.InnerText.TrimStart() == "Notes: (No value)"), "Hidden grouping fields lost their Excel group headers");
        var first = File.ReadAllBytes(output);
        rows[0].Name = new string('x', 32768);
        try { ModifySheetExportWorkbook.Write(output, rows, columns, groups); throw new Exception("Oversized cell accepted"); }
        catch (InvalidOperationException) { }
        Require(File.ReadAllBytes(output).SequenceEqual(first), "Failed write changed the previous export");
        rows[0].Name = "Level 10";
        ModifySheetExportWorkbook.Write(output, rows.Take(1).ToList(), new[] { ModifySheetExportField.SheetName, ModifySheetExportField.Number },
            new ModifySheetExportField[0]);
        Require(ReadSheet(output).GetElementsByTagName("c").Count == 4, "Required fields or deselected sheets included unexpectedly");
        ModifySheetExportWorkbook.Write(output, rows, columns, groups);
        Console.WriteLine("PASS nested workbook groups and preview hierarchy, reordered columns, Unicode text and atomic replacement");
        foreach (var size in new[] { 0, 1, 80 }) CheckWindow(size, output, args.Length > 1 ? args[1] : null);
        Console.WriteLine("PASS empty, one and many sheets, selection controls, window resize and native header dragging");
    }

    static XmlDocument ReadSheet(string output)
    {
        using (var package = Package.Open(output, FileMode.Open, FileAccess.Read))
        {
            var book = package.GetPart(package.GetRelationships().Single().TargetUri);
            var link = book.GetRelationships().Single();
            var sheet = package.GetPart(PackUriHelper.ResolvePartUri(book.Uri, link.TargetUri));
            var data = new XmlDocument { PreserveWhitespace = true };
            using (var stream = sheet.GetStream()) data.Load(stream);
            return data;
        }
    }

    static IEnumerable<T> Children<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T) yield return (T)child;
            foreach (var nested in Children<T>(child)) yield return nested;
        }
    }

    static void Settle(Window window)
    {
        window.UpdateLayout();
        window.Dispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(delegate { }));
        window.UpdateLayout();
    }

    static void DragColumn(DataGrid grid, DataGridColumn source, DataGridColumn target)
    {
        var presenter = Children<DataGridColumnHeadersPresenter>(grid).Single();
        var headers = Children<DataGridColumnHeader>(presenter).Where(header => header.Column != null).ToArray();
        var from = headers.Single(header => header.Column == source);
        var to = headers.Single(header => header.Column == target);
        var localStart = new Point(8, from.ActualHeight / 2);
        var start = from.TranslatePoint(localStart, presenter);
        var destination = to.TranslatePoint(new Point(3, to.ActualHeight / 2), presenter);
        bool reordered = false;
        grid.ColumnReordered += (sender, e) => reordered = true;
        // Exercise the .NET Framework WPF header-drag pipeline without moving the user's desktop pointer.
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = typeof(DataGridColumnHeadersPresenter);
        type.GetMethod("PrepareColumnHeaderDrag", flags).Invoke(presenter, new object[] { from, start, localStart });
        type.GetMethod("StartColumnHeaderDrag", flags).Invoke(presenter, null);
        type.GetField("_columnHeaderDragCurrentPosition", flags).SetValue(presenter, destination);
        type.GetMethod("FinishColumnHeaderDrag", flags).Invoke(presenter, new object[] { false });
        Require(reordered && source.DisplayIndex == 2, "Native WPF header drag failed to reorder");
    }

    static void SelectRule(Window window, int index, ModifySheetExportField value)
    {
        var combo = Children<ComboBox>(window).ElementAt(index);
        combo.SelectedItem = combo.Items.Cast<ComboBoxItem>().Single(option => option.Tag == value);
        Settle(window);
    }

    static void PressSpace(DataGrid grid)
    {
        grid.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(grid), 0, Key.Space)
            { RoutedEvent = UIElement.PreviewKeyDownEvent });
    }

    static void CheckWindow(int size, string output, string screenshot)
    {
        var rows = Enumerable.Range(1, size).Select(i => new ModifySheetExportRow
            { Number = "A" + i, Name = i == 80 ? new string('W', 100) : "Plan" }).ToList();
        var field = new ModifySheetExportField { Id = 51, Name = "Discipline" };
        var notes = new ModifySheetExportField { Id = 84, Name = "Notes" };
        foreach (var row in rows) { row.Values[51] = "Architecture"; row.Values[84] = "Zone 1"; }
        var window = new ModifySheetExportWindow(rows, new[] { field, notes });
        try
        {
            window.Show();
            Settle(window);
            var grids = Children<DataGrid>(window).ToArray();
            var grid = grids.Single(g => g.FrozenColumnCount == 2);
            var parameterGrid = grids.Single(g => g != grid);

            var addRule = Children<Button>(window).Single(b => AutomationProperties.GetName(b) == "Add grouping rule");
            Require(Children<ComboBox>(window).Count() == 1 && addRule.Visibility == Visibility.Collapsed, "Empty rule editor");
            SelectRule(window, 0, field);
            Require(Children<ComboBox>(window).Count() == 1 && addRule.IsVisible, "Unexpected automatic Then by row");
            Require(!field.Included && field.Editable && !window.OrderedColumns().Contains(field), "Grouping forced the export column on");
            addRule.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            SelectRule(window, 1, notes);
            Require(window.GroupFields().SequenceEqual(new[] { field, notes }), "Then by rule order");
            var toggle = Children<CheckBox>(grid).Single(b => AutomationProperties.GetName(b) == "Export No. to Excel");
            Require(toggle.IsChecked == false && !window.OrderedColumns().Contains(ModifySheetExportField.Position), "Exporting row numbers should be opt-in");
            toggle.IsChecked = true;
            Settle(window);
            Require(window.OrderedColumns().First() == ModifySheetExportField.Position &&
                Children<TextBlock>(window).Any(t => t.IsVisible && t.Text.StartsWith("Excel will include the No.")), "No. toggle or hint failed");
            if (size == 80)
            {
                rows[0].Included = false;
                Settle(window);
                var picked = rows.Where(r => r.Included).ToList();
                ModifySheetExportWorkbook.Write(output, picked, window.OrderedColumns(), window.GroupFields());
                var numbered = ReadSheet(output);
                var lines = numbered.GetElementsByTagName("row").Cast<XmlElement>().ToList();
                Require(lines[0].FirstChild.InnerText == "No." && lines[3].FirstChild.InnerText == "2" &&
                    lines[3].FirstChild.FirstChild.LocalName == "v" && lines.Last().FirstChild.InnerText == "80" &&
                    numbered.GetElementsByTagName("mergeCell").Cast<XmlElement>().All(m => m.GetAttribute("ref").Contains(":C")),
                    "Numbered export lost preview positions, numeric type or group width");
                if (!string.IsNullOrEmpty(screenshot))
                {
                    var content = (FrameworkElement)window.Content;
                    var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(content.ActualWidth),
                        (int)Math.Ceiling(content.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                    var visual = new DrawingVisual();
                    using (var dc = visual.RenderOpen())
                    {
                        var area = new Rect(0, 0, content.ActualWidth, content.ActualHeight);
                        dc.DrawRectangle(window.Background, null, area);
                        dc.DrawRectangle(new VisualBrush(content), null, area);
                    }
                    bitmap.Render(visual);
                    var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
                    using (var stream = File.Create(screenshot)) png.Save(stream);
                }
                rows[0].Included = true;
            }
            toggle.IsChecked = false;
            Settle(window);
            Require(!window.OrderedColumns().Contains(ModifySheetExportField.Position), "Unchecked No. still exports");
            if (size > 0)
            {
                var path = grid.Items.OfType<ModifySheetExportPath>().Single();
                Require(path.Ancestors == "Architecture  ›  " && path.Leaf == "Zone 1", "Compact path lost a single-child level");
                Require(Children<TextBlock>(grid).Any(t => t.Inlines.OfType<System.Windows.Documents.Run>().Select(r => r.Text)
                    .SequenceEqual(new[] { path.Ancestors, path.Leaf })), "Full compact path was not rendered");
                Require(grid.Items.Count == size + 1, "Group header repeated for each sheet");
            }
            Require(grid.Items.OfType<ModifySheetExportRow>().Select(sheet => sheet.RowNumber).SequenceEqual(Enumerable.Range(1, size)),
                "Group headings interrupted sheet numbering");
            parameterGrid.SelectedItems.Add(field);
            PressSpace(parameterGrid);
            Require(window.OrderedColumns().Contains(field) && !window.OrderedColumns().Contains(notes), "Grouped field cannot be exported independently");
            PressSpace(parameterGrid);
            Require(window.GroupFields().SequenceEqual(new[] { field, notes }) && !window.OrderedColumns().Contains(field), "Clearing the column lost its grouping rule");
            parameterGrid.SelectedItems.Clear();
            var removals = Children<Button>(window).Where(b => AutomationProperties.GetName(b) == "Remove grouping rule").ToArray();
            removals[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(!field.Included && field.Editable && window.GroupFields().Single() == notes, "Promote next rule");
            SelectRule(window, 0, null);
            Require(parameterGrid.SelectedItems.Count == 0 && !notes.Included && notes.Editable, "Unlock removed grouping parameter");
            parameterGrid.SelectedItems.Add(field);
            parameterGrid.SelectedItems.Add(notes);
            PressSpace(parameterGrid);
            Require(field.Included && notes.Included && grid.Columns.Count == 6, "Bulk parameter inclusion and preview columns");
            Settle(window);
            var reordered = grid.Columns.Single(c => (string)c.Header == "Notes");
            if (size == 80) reordered.DisplayIndex = 2;
            else DragColumn(grid, reordered, grid.ColumnFromDisplayIndex(2));
            Settle(window);
            Require(window.OrderedColumns().First() == notes && (string)grid.ColumnFromDisplayIndex(0).Header == "No." && (string)grid.ColumnFromDisplayIndex(1).Header == "Include" &&
                grid.CanUserReorderColumns && !grid.Columns[0].CanUserReorder, "Drag ordering failed");
            Require(grid.ColumnFromDisplayIndex(grid.Columns.Count - 1).CanUserResize == false && reordered.CanUserResize,
                "Width lock followed the old column after reordering");
            PressSpace(parameterGrid);
            Require(!field.Included && !notes.Included && grid.Columns.Count == 4, "Bulk exclusion and preview removal");
            var buttons = Children<Button>(window).Where(b => b.Content is string).ToDictionary(b => (string)b.Content);
            Require(buttons["Export"].IsEnabled == (size > 0), "Initial export selection");
            buttons["Clear"].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(!buttons["Export"].IsEnabled && rows.All(r => !r.Included), "Clear selection");
            buttons["Select all"].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(rows.All(r => r.Included), "Select all");
            if (size == 80)
            {
                Require(grid.Columns.Last().MinWidth > 600, "Off-screen name clipping");
                grid.SelectedItems.Add(rows[1]);
                grid.SelectedItems.Add(rows[3]);
                PressSpace(grid);
                Require(!rows[1].Included && !rows[3].Included && rows[2].Included && rows[0].Included, "Bulk sheet checkbox state");
            }
            foreach (var width in new[] { 850, 650 })
            {
                window.Width = width;
                Settle(window);
                var labels = Children<TextBlock>(window).ToArray();
                var count = labels.Single(t => t.Text.StartsWith("Sheets   ", StringComparison.Ordinal));
                var note = labels.Single(t => t.Text.StartsWith("Excel uses the column order", StringComparison.Ordinal));
                var clear = buttons["Clear"];
                var export = buttons["Export"];
                Require(count.TranslatePoint(new Point(), window).Y < grid.TranslatePoint(new Point(), window).Y &&
                    note.TranslatePoint(new Point(), window).Y > grid.TranslatePoint(new Point(0, grid.ActualHeight), window).Y,
                    "Sheet count or column-order hint placed incorrectly");
                Require(count.TranslatePoint(new Point(count.ActualWidth, 0), window).X < clear.TranslatePoint(new Point(), window).X &&
                    note.TranslatePoint(new Point(note.ActualWidth, 0), window).X <= export.TranslatePoint(new Point(), window).X + 1,
                    "Status text overlaps the toolbar or footer buttons");
                var first = Children<DataGridColumnHeader>(grid).First(h => h.Column == grid.Columns[2]);
                var grip = (Thumb)first.Template.FindName("PART_RightHeaderGripper", first);
                foreach (var delta in new[] { -140.0, 80.0 })
                {
                    grip.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
                    grip.RaiseEvent(new DragDeltaEventArgs(delta, 0) { RoutedEvent = Thumb.DragDeltaEvent });
                    grip.RaiseEvent(new DragCompletedEventArgs(delta, 0, false) { RoutedEvent = Thumb.DragCompletedEvent });
                    Settle(window);
                    var viewer = Children<ScrollViewer>(grid).First();
                    var last = Children<DataGridColumnHeader>(grid).First(h => h.Column == grid.Columns.Last());
                    Require(last.TranslatePoint(new Point(last.ActualWidth, 0), grid).X >= viewer.ViewportWidth - 1,
                        "Gap after final column");
                }
            }
        }
        finally { window.Close(); }
    }
}
