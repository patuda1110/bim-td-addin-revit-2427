using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Packaging;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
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
        ModifySheetExportWorkbook.Write(output, rows, new[] { notes }, discipline);
        var xml = ReadSheet(output);
        var table = xml.GetElementsByTagName("row").Cast<XmlElement>()
            .Select(r => r.ChildNodes.Cast<XmlElement>().Select(c => c.InnerText).ToArray()).ToList();
        Require(table[0].SequenceEqual(new[] { "Sheet Number", "Sheet Name", "Notes", "Discipline" }), "Export columns");
        Require(table.Skip(1).Select(r => r[0]).SequenceEqual(new[] { "A2", "A10", "001", "A5", "A8" }), "Natural grouping");
        Require(table[1][1] == "=Δ & <Plan>" && table[1][2] == "A\r\nB" && table[4][3] == "(No value)" &&
            table[5][3] == "(No value)", "Preserve text and missing values");
        Require(xml.GetElementsByTagName("c").Cast<XmlElement>().All(cell => cell.GetAttribute("t") == "inlineStr")
            && xml.GetElementsByTagName("f").Count == 0, "Literal text cells");
        var first = File.ReadAllBytes(output);
        rows[0].Name = new string('x', 32768);
        try { ModifySheetExportWorkbook.Write(output, rows, new ModifySheetExportField[0], null); throw new Exception("Oversized cell accepted"); }
        catch (InvalidOperationException) { }
        Require(File.ReadAllBytes(output).SequenceEqual(first), "Failed write changed the previous export");
        rows[0].Name = "Level 10";
        ModifySheetExportWorkbook.Write(output, rows.Take(1).ToList(), new ModifySheetExportField[0], ModifySheetExportField.Number);
        Require(ReadSheet(output).GetElementsByTagName("c").Count == 4, "Required grouping column duplicated");
        ModifySheetExportWorkbook.Write(output, rows, new[] { notes, discipline }, discipline);
        Console.WriteLine("PASS Excel relationships, grouping, order, required and optional parameters, literal text, and atomic replacement");
        foreach (var size in new[] { 0, 1, 80 }) CheckWindow(size);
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

    static void CheckWindow(int size)
    {
        var rows = Enumerable.Range(1, size).Select(i => new ModifySheetExportRow
            { Number = "A" + i, Name = i == 80 ? new string('W', 100) : "Plan" }).ToList();
        var field = new ModifySheetExportField { Id = 51, Name = "Discipline" };
        var window = new ModifySheetExportWindow(rows, new[] { field });
        try
        {
            window.Show();
            Settle(window);
            var grouping = Children<ComboBox>(window).Single();
            var option = Children<CheckBox>(window).Single(choice => choice.Tag == field);
            grouping.SelectedIndex = 3;
            Require(option.IsChecked == true && !option.IsEnabled, "Grouped column missing from selected fields");
            grouping.SelectedIndex = 0;
            Require(option.IsChecked == false && option.IsEnabled, "Previous field choice lost");
            var grid = Children<DataGrid>(window).Single();
            var buttons = Children<Button>(window).Where(b => b.Content is string).ToDictionary(b => (string)b.Content);
            Require(buttons["Export"].IsEnabled == (size > 0), "Initial export selection");
            buttons["Clear"].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(!buttons["Export"].IsEnabled && rows.All(r => !r.Included), "Clear selection");
            buttons["Select all"].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Require(rows.All(r => r.Included), "Select all");
            if (size == 80) Require(grid.Columns.Last().MinWidth > 600, "Off-screen name clipping");
            foreach (var width in new[] { 850, 650 })
            {
                window.Width = width;
                Settle(window);
                var first = Children<DataGridColumnHeader>(grid).First(h => h.Column == grid.Columns[1]);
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
