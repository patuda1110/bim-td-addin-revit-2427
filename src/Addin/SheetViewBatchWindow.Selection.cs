using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace BimTd.Revit
{
    internal sealed partial class SheetViewBatchWindow
    {
        static readonly DependencyProperty HasMultipleCellsProperty = DependencyProperty.RegisterAttached(
            "HasMultipleCells", typeof(bool), typeof(SheetViewBatchWindow), new PropertyMetadata(false));
        static readonly Brush MultiSelectionBrush = new SolidColorBrush(Color.FromRgb(201, 228, 250));
        readonly Style gridPickerStyle = new Style(typeof(ComboBox));
        DataGridCellInfo selectionAnchor;

        void EnableSelectionTint()
        {
            grid.SelectedCellsChanged += (sender, args) =>
                grid.SetValue(HasMultipleCellsProperty, grid.SelectedCells.Count > 1);
            grid.CellStyle.Triggers.Add(SelectionTint(RelativeSource.Self));
            // Editable pickers cover most of the cell, so tint their surface as well.
            gridPickerStyle.Setters.Add(new Setter(Control.BackgroundProperty, SystemColors.WindowBrush));
            gridPickerStyle.Triggers.Add(SelectionTint(new RelativeSource(RelativeSourceMode.FindAncestor, typeof(DataGridCell), 1)));
        }

        MultiDataTrigger SelectionTint(RelativeSource cell)
        {
            var selected = new MultiDataTrigger();
            selected.Conditions.Add(new Condition(new Binding("IsSelected") { RelativeSource = cell }, true));
            selected.Conditions.Add(new Condition(new Binding { Source = grid, Path = new PropertyPath(HasMultipleCellsProperty) }, true));
            selected.Setters.Add(new Setter(Control.BackgroundProperty, MultiSelectionBrush));
            return selected;
        }

        void EnableModifiedCellSelection()
        {
            grid.AddHandler(Mouse.PreviewMouseDownEvent, new MouseButtonEventHandler((sender, args) =>
            {
                if (args.ChangedButton != MouseButton.Left) return;
                var cell = RevitTableLayout.FindCell(args.OriginalSource as DependencyObject);
                if (cell == null || !(cell.DataContext is SheetViewRequest)) return;
                var modifiers = Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift);
                if (modifiers == ModifierKeys.None)
                {
                    selectionAnchor = new DataGridCellInfo(cell.DataContext, cell.Column);
                    return;
                }
                args.Handled = SelectModifiedCell(cell, modifiers);
            }), true);
        }

        bool SelectModifiedCell(DataGridCell cell, ModifierKeys modifiers)
        {
            bool extend = (modifiers & ModifierKeys.Shift) != 0;
            bool keepSelection = (modifiers & ModifierKeys.Control) != 0;
            var clicked = new DataGridCellInfo(cell.DataContext, cell.Column);
            var current = grid.CurrentCell;
            var anchor = selectionAnchor;
            var before = grid.SelectedCells.ToArray();
            if (!CommitPendingEdit()) return true;
            if (!anchor.IsValid || !grid.Items.Contains(anchor.Item) || !grid.Columns.Contains(anchor.Column))
                anchor = current.IsValid && grid.Items.Contains(current.Item) && grid.Columns.Contains(current.Column)
                    ? current : clicked;

            grid.Focus();
            grid.CurrentCell = clicked;
            grid.SelectedCells.Clear();
            if (keepSelection)
                foreach (var previous in before) grid.SelectedCells.Add(previous);

            if (extend)
            {
                int from = grid.Items.IndexOf(anchor.Item);
                int to = grid.Items.IndexOf(clicked.Item);
                int left = Math.Min(anchor.Column.DisplayIndex, clicked.Column.DisplayIndex);
                int right = Math.Max(anchor.Column.DisplayIndex, clicked.Column.DisplayIndex);
                var columns = grid.Columns.Where(column => column.Visibility == Visibility.Visible &&
                    column.DisplayIndex >= left && column.DisplayIndex <= right).ToArray();
                for (int index = Math.Min(from, to); index <= Math.Max(from, to); index++)
                    foreach (var column in columns)
                    {
                        var item = new DataGridCellInfo(grid.Items[index], column);
                        if (!grid.SelectedCells.Contains(item)) grid.SelectedCells.Add(item);
                    }
            }
            else
            {
                if (keepSelection && grid.SelectedCells.Contains(clicked)) grid.SelectedCells.Remove(clicked);
                else grid.SelectedCells.Add(clicked);
                anchor = clicked;
            }

            selectionAnchor = anchor;
            return true;
        }
    }
}
