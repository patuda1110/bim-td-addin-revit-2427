using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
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

    static ModifySheetRenameRow Row(int index, string name)
    {
        return new ModifySheetRenameRow(new SheetViewTargetOption { Number = "A" + index, Name = name }, false);
    }

    static void Drafts()
    {
        var row = Row(1, "Level [1]");
        row.UpdateRule("level", "$1", "P-", "-S");
        Check(!row.Changed && row.NewName == row.OriginalName, "Excluded sheets were modified.");
        row.Included = true;
        Check(row.Changed && row.NewName == "P-$1 [1]-S", "Case or literal replacement failed.");
        row.NewName = "Manual name";
        row.UpdateRule("[1]", "2", "", "");
        row.Included = false;
        row.Included = true;
        Check(row.NewName == "Manual name", "Manual edit was discarded.");
        row.UseRule();
        Check(row.NewName == "Level 2", "Reset did not use the latest rule.");
        row.UpdateRule("", "", "", "");
        Check(!row.Changed, "No-op change survived.");
        row.NewName = "   ";
        Check(ModifySheetRename.Validate(new[] { row }).Contains(row.Number), "Blank name was accepted.");
    }

    static void Table(int size)
    {
        var rows = Enumerable.Range(0, size).Select(i => Row(i, i == 79 ? new string('W', 65) : "General plan")).ToList();
        var window = new ModifySheetRenameWindow(rows);
        window.Left = -10000;
        window.Top = -10000;
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        try
        {
            window.Show();
            Layout(window);
            var grid = Descendants<DataGrid>(window).Single();
            Check(grid.Items.Count == size && grid.Columns.Count == 4, "Unexpected sheet list.");
            Check(!Descendants<Button>(window).Single(b => Equals(b.Content, "Rename")).IsEnabled, "No-op batch was enabled.");
            if (size > 0)
            {
                Descendants<Button>(window).Single(b => Equals(b.Content, "Select all")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var prefix = Descendants<TextBox>(window).Single(box => System.Windows.Automation.AutomationProperties.GetName(box) == "Prefix");
                prefix.Text = "P-";
                Layout(window);
                Check(rows.All(row => row.Changed && row.NewName == "P-" + row.OriginalName), "Selected sheets were omitted.");
                Check(Descendants<Button>(window).Single(b => Equals(b.Content, "Rename")).IsEnabled, "Rename stayed disabled.");
            }
            foreach (var width in new[] { 640, 950 })
            {
                window.Width = width;
                Layout(window);
                foreach (var delta in new[] { -1000d, 85d })
                {
                    var header = Descendants<DataGridColumnHeader>(grid).Single(h => h.Column == grid.Columns[1]);
                    var grip = (Thumb)header.Template.FindName("PART_RightHeaderGripper", header);
                    grip.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
                    grip.RaiseEvent(new DragDeltaEventArgs(delta, 0) { RoutedEvent = Thumb.DragDeltaEvent });
                    grip.RaiseEvent(new DragCompletedEventArgs(delta, 0, false) { RoutedEvent = Thumb.DragCompletedEvent });
                    Layout(window);
                    var viewer = Descendants<ScrollViewer>(grid).First();
                    var last = Descendants<DataGridColumnHeader>(grid).Single(h => h.Column == grid.Columns.Last());
                    double edge = last.TranslatePoint(new Point(), grid).X + last.ActualWidth;
                    Check(edge >= viewer.ViewportWidth - 1, "A trailing filler column is visible.");
                    if (size == 80) Check(grid.Columns[2].MinWidth > 500, "Virtualized name lost its minimum width.");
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

    static void Screenshot(string path)
    {
        var names = new[] { "Cover Sheet", "Level 01 - Floor Plan", "Level 02 - Floor Plan", "Level 01 - Ceiling Plan",
            "Level 02 - Ceiling Plan", "Roof Plan", "North and South Elevations", "Building Sections" };
        var rows = names.Select((name, i) => Row(100 + i, name)).ToArray();
        foreach (var row in rows.Skip(1).Take(4)) row.Included = true;
        var window = new ModifySheetRenameWindow(rows) { Left = -10000, Top = -10000,
            WindowStartupLocation = WindowStartupLocation.Manual };
        try
        {
            window.Show();
            Layout(window);
            var fields = Descendants<TextBox>(window).ToDictionary(box => System.Windows.Automation.AutomationProperties.GetName(box));
            fields["Find"].Text = "Level";
            fields["Replace with"].Text = "Floor";
            fields["Prefix"].Text = "GA - ";
            Layout(window);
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
        finally { window.Close(); }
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
            Drafts();
            foreach (int size in new[] { 0, 1, 80 }) Table(size);
            if (args.Length > 1) Screenshot(args[1]);
            Console.WriteLine("PASS Rename Sheets drafts, selection, native header drags and restore (0, 1 and 80 sheets).");
            return 0;
        }
        catch (Exception ex) { Console.WriteLine(ex); return 1; }
    }
}
