using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace BimTd.Revit
{
    internal sealed partial class SheetViewBatchWindow
    {
        DataGridCellInfo selectionAnchor;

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
