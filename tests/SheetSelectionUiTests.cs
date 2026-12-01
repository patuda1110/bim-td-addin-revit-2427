using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using BimTd.Revit;

internal class SheetSelectionUiTests
{
    sealed class Row { public string Name { get; set; } public bool Included { get; set; } public bool Eligible { get; set; } }
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr handle, int message, IntPtr param, IntPtr point);
        [StructLayout(LayoutKind.Sequential)] struct Pointer { internal int X, Y; }
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Pointer point);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern bool GetKeyboardState(byte[] state);
    [DllImport("user32.dll")] static extern bool SetKeyboardState(byte[] state);
    static void Pump() { Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { })); }
    static void Check(bool ok, string message) { if (!ok) throw new Exception(message); Console.WriteLine("PASS " + message); }
    static T Child<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T) return (T)root;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); ++i)
        {
            var child = Child<T>(VisualTreeHelper.GetChild(root, i));
            if (child != null) return child;
        }
        return null;
    }

    static void Click(Window window, FrameworkElement element, int modifier = 0)
    {
        var source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
        var point = element.TranslatePoint(new Point(element.ActualWidth / 2, element.ActualHeight / 2), source.RootVisual as UIElement);
        var pixel = source.CompositionTarget.TransformToDevice.Transform(point);
        var xy = new IntPtr(((int)pixel.Y << 16) | (int)pixel.X);
        var original = new byte[256];
        GetKeyboardState(original);
        var active = (byte[])original.Clone();
        if (modifier != 0) { active[modifier] = 128; active[modifier == 17 ? 162 : 160] = 128; }
        try
        {
            var screen = element.PointToScreen(new Point(element.ActualWidth / 2, element.ActualHeight / 2));
            SetCursorPos((int)screen.X, (int)screen.Y);
            Pump();
            SetKeyboardState(active);
            PostMessage(source.Handle, 0x200, IntPtr.Zero, xy); Pump();
            PostMessage(source.Handle, 0x201, new IntPtr(1 | (modifier == 17 ? 8 : modifier == 16 ? 4 : 0)), xy); Pump();
            PostMessage(source.Handle, 0x202, IntPtr.Zero, xy); Pump();
        }
        finally { SetKeyboardState(original); }
    }

    [STAThread] static int Main()
    {
        var items = Enumerable.Range(0, 8).Select(i => new Row { Name = "Sheet " + i, Eligible = i != 2 }).ToArray();
        var grid = new DataGrid { AutoGenerateColumns = false, ItemsSource = items, CanUserAddRows = false, IsReadOnly = true };
        var box = new FrameworkElementFactory(typeof(SheetSelectionUi.RowCheckBox));
        box.SetValue(FrameworkElement.TagProperty, "Included");
        box.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        box.SetBinding(CheckBox.IsCheckedProperty, new Binding("Included") { Mode = BindingMode.OneWay });
        box.SetBinding(UIElement.IsEnabledProperty, new Binding("Eligible"));
        var tick = new DataGridTemplateColumn { Header = "Include", Width = 80, SortMemberPath = "Included", CellTemplate = new DataTemplate { VisualTree = box } };
        var names = new DataGridTextColumn { Header = "Name", Width = 130, Binding = new Binding("Name") };
        grid.Columns.Add(tick); grid.Columns.Add(names);
        SheetSelectionUi.EnableCheckbox(grid, "Included", o => ((Row)o).Eligible, o => ((Row)o).Included, (o,v) => ((Row)o).Included = v);
        var window = new Window { Content = grid, Width = 300, Height = 300, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = 50, Top = 80, Topmost = true };
        Pointer previous; GetCursorPos(out previous);
        try
        {
            window.Show(); grid.UpdateLayout(); Pump();
            Click(window, names.GetCellContent(items[0]));
            Click(window, names.GetCellContent(items[2]), 17);
            Check(grid.SelectedItems.Count == 2 && grid.SelectedItems.Contains(items[0]) && grid.SelectedItems.Contains(items[2]), "Ctrl selects nonadjacent rows");
            Click(window, names.GetCellContent(items[1]));
            Click(window, names.GetCellContent(items[4]), 16);
            Check(grid.SelectedItems.Count == 4 && !grid.SelectedItems.Contains(items[0]), "Shift selects the anchored range");
            var anchor = Child<SheetSelectionUi.RowCheckBox>(tick.GetCellContent(items[1]));
            Click(window, anchor);
            Check(items[1].Included && !items[2].Included && items[3].Included && items[4].Included && grid.SelectedItems.Count == 4, "click checks eligible selected rows without losing selection");
            Click(window, anchor);
            Check(!items.Any(r => r.Included) && grid.SelectedItems.Count == 4, "second click unchecks the selected rows");
            Click(window, Child<SheetSelectionUi.RowCheckBox>(tick.GetCellContent(items[6])));
            Check(items.Count(r => r.Included) == 1 && items[6].Included, "click outside previous selection changes only that row");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        finally { window.Close(); SetCursorPos(previous.X, previous.Y); }
    }
}

