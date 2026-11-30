using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;

namespace BimTd.Revit
{
    internal sealed class SheetGridHistory
    {
        readonly Stack<Func<bool>> steps = new Stack<Func<bool>>();

        internal void Record(Action restore)
        {
            Record(() => { restore(); return true; });
        }

        internal void Record(Func<bool> restore) { steps.Push(restore); }

        internal void EnableSorting<TRow>(DataGrid grid, SheetGridRows<TRow> rows,
            Func<DataGridColumn, TRow, string> value, Func<bool> commitEdit, Action updated,
            Func<TRow, object> sourceGroup = null, DataGrid mirror = null) where TRow : ISheetViewParameterRow
        {
            var number = grid.Columns[0];
            DataGridColumn sortedColumn = null;
            ListSortDirection? sortedDirection = null;
            Action<DataGridColumn> sort = column =>
            {
                if (rows.Count == 0 || !commitEdit()) return;

                var previous = sortedColumn;
                var previousDirection = sortedDirection;
                var direction = (column == previous && previousDirection == ListSortDirection.Ascending) ||
                    (column == number && column != previous)
                    ? ListSortDirection.Descending : ListSortDirection.Ascending;
                bool descending = direction == ListSortDirection.Descending;
                var original = rows.ToArray();
                TRow[] ordered;
                if (column == number)
                    ordered = original.OrderBy(row => descending ? -row.RowNumber : row.RowNumber).ToArray();
                else
                {
                    var comparer = descending
                        ? Comparer<string>.Create((left, right) => StringComparer.CurrentCultureIgnoreCase.Compare(right, left))
                        : (IComparer<string>)StringComparer.CurrentCultureIgnoreCase;
                    ordered = original.GroupBy(sourceGroup ?? (row => null)).SelectMany(group => group
                        .Select(row => new { Row = row, Text = value(column, row) })
                        .OrderBy(entry => String.IsNullOrWhiteSpace(entry.Text))
                        .ThenBy(entry => entry.Text, comparer).Select(entry => entry.Row)).ToArray();
                }

                if (!original.SequenceEqual(ordered))
                {
                    rows.Reorder(ordered);
                    Record(() =>
                    {
                        rows.Reorder(original);
                        sortedColumn = previous;
                        sortedDirection = previousDirection;
                        SetSortColumn(grid, mirror, previous, previousDirection);
                    });
                }
                sortedColumn = column;
                sortedDirection = direction;
                SetSortColumn(grid, mirror, column, direction);
                updated();
            };
            grid.Sorting += (sender, args) => { args.Handled = true; sort(args.Column); };
            if (mirror != null)
                mirror.Sorting += (sender, args) => { args.Handled = true; sort(grid.Columns[args.Column.DisplayIndex]); };
        }

        static void SetSortColumn(DataGrid grid, DataGrid mirror, DataGridColumn column, ListSortDirection? direction)
        {
            foreach (var item in grid.Columns) item.SortDirection = item == column ? direction : null;
            if (mirror != null)
                foreach (var item in mirror.Columns)
                    item.SortDirection = column != null && item.DisplayIndex == column.DisplayIndex ? direction : null;
        }

        internal bool Undo()
        {
            while (steps.Count > 0)
                if (steps.Pop()()) return true;
            return false;
        }

        internal void RemoveRows<TRow>(IList<TRow> rows, IEnumerable<TRow> targets)
        {
            var selected = new HashSet<TRow>(targets);
            var removed = rows.Select((row, index) => new { Row = row, Index = index })
                .Where(entry => selected.Contains(entry.Row)).ToArray();
            if (removed.Length == 0) return;
            for (int index = removed.Length - 1; index >= 0; index--) rows.RemoveAt(removed[index].Index);
            Record(() => { foreach (var entry in removed) rows.Insert(entry.Index, entry.Row); });
        }

        internal void EnableShortcuts(Window window, DataGrid grid, Action removeRows, Action updated)
        {
            window.PreviewKeyDown += (sender, args) =>
            {
                bool editingText = Keyboard.FocusedElement is TextBoxBase;
                if (!editingText && args.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control &&
                    (!grid.CommitEdit(DataGridEditingUnit.Cell, true) || !grid.CommitEdit(DataGridEditingUnit.Row, true))) return;
                if (HandleShortcut(args.Key, Keyboard.Modifiers, editingText,
                    grid.IsKeyboardFocusWithin, removeRows, () => { RevitTableLayout.RefreshWidths(grid); updated(); }))
                    args.Handled = true;
            };
        }

        internal bool HandleShortcut(Key key, ModifierKeys modifiers, bool editingText, bool tableFocused,
            Action removeRows, Action updated)
        {
            if (editingText) return false;
            if (key == Key.Delete && modifiers == ModifierKeys.None && tableFocused)
            {
                removeRows();
                return true;
            }
            if (key != Key.Z || modifiers != ModifierKeys.Control || !Undo()) return false;
            updated();
            return true;
        }

        internal static void AddNumberColumn(DataGrid grid)
        {
            grid.Columns.Add(new DataGridTextColumn {
                Header = "No.", Binding = new Binding("RowNumber") { Mode = BindingMode.OneWay },
                Width = 49, IsReadOnly = true
            });
        }

        internal static void Renumber(DataGrid grid)
        {
            int index = 1;
            foreach (var row in grid.Items.OfType<ISheetViewParameterRow>())
                row.RowNumber = NumberAt(grid, index++, grid.Items.Count);
        }

        internal static int NumberAt(DataGrid grid, int position, int count)
        {
            return grid.Columns[0].SortDirection == ListSortDirection.Descending ? count - position + 1 : position;
        }
    }

    internal sealed class SheetGridRows<TRow> : ObservableCollection<TRow>
    {
        internal void Reorder(IList<TRow> ordered)
        {
            CheckReentrancy();
            for (int index = 0; index < ordered.Count; index++)
                Items[index] = ordered[index];
            OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
        }
    }
}
