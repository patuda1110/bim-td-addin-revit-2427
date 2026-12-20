using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace BimTd.Revit
{
    internal static class SheetSelectionUi
    {
        internal static Button BackButton()
        {
            var button = RevitButtonLayout.IconAction(Geometry.Parse("M7,2 L2,7 L7,12 M2,7 H13"), null, "Back", "Back to sheet actions");
            button.Width = 32;
            button.Height = 28;
            button.Padding = new Thickness(0);
            button.Margin = new Thickness(0);
            return button;
        }

        sealed class CheckRule
        {
            internal Func<object, bool> Eligible, Get;
            internal Action<object, bool> Set;
        }

        sealed class GridChecks
        {
            internal readonly Dictionary<string, CheckRule> Rules = new Dictionary<string, CheckRule>();
            internal string Primary;
            internal RowCheckBox Pressed;
        }

        static readonly DependencyProperty ChecksProperty = DependencyProperty.RegisterAttached(
            "Checks", typeof(GridChecks), typeof(SheetSelectionUi), new PropertyMetadata(null));

        public sealed class RowCheckBox : CheckBox
        {
            // Let the DataGridCell handle a modified click as native row selection.
            protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
            {
                if (Keyboard.Modifiers == ModifierKeys.None) base.OnMouseLeftButtonDown(e);
            }
            protected override void OnToggle()
            {
                var grid = Ancestor<DataGrid>(this);
                var checks = grid == null ? null : (GridChecks)grid.GetValue(ChecksProperty);
                CheckRule rule;
                if (checks != null && Tag is string && checks.Rules.TryGetValue((string)Tag, out rule))
                    Toggle(grid, DataContext, rule);
            }
        }

        internal static T Ancestor<T>(DependencyObject source) where T : DependencyObject
        {
            for (var item = source; item != null; item = item is Visual
                ? VisualTreeHelper.GetParent(item) : LogicalTreeHelper.GetParent(item))
                if (item is T) return (T)item;
            return null;
        }

        internal static void EnableCheckbox(DataGrid grid, string property, Func<object, bool> eligible,
            Func<object, bool> get, Action<object, bool> set)
        {
            var checks = (GridChecks)grid.GetValue(ChecksProperty);
            if (checks == null)
            {
                checks = new GridChecks { Primary = property };
                grid.SetValue(ChecksProperty, checks);
                grid.SelectionMode = DataGridSelectionMode.Extended;
                grid.SelectionUnit = DataGridSelectionUnit.FullRow;
                grid.PreviewMouseLeftButtonDown += OnMouseDown;
                grid.PreviewMouseLeftButtonUp += OnMouseUp;
                grid.LostMouseCapture += (sender, e) => { if (e.OriginalSource == checks.Pressed) checks.Pressed = null; };
                grid.PreviewKeyDown += OnKeyDown;
            }
            checks.Rules.Add(property, new CheckRule { Eligible = eligible, Get = get, Set = set });
        }

        static void OnMouseDown(object sender, MouseButtonEventArgs e)
        {
            var grid = (DataGrid)sender;
            var source = e.OriginalSource as DependencyObject;
            var box = Ancestor<RowCheckBox>(source);
            if (box == null || !box.IsEnabled || Ancestor<DataGrid>(box) != grid) return;
            if (Keyboard.Modifiers != ModifierKeys.None) return;
            // Capture before the cell moves focus and reduces an extended selection.
            var checks = (GridChecks)grid.GetValue(ChecksProperty);
            if (!grid.CommitEdit(DataGridEditingUnit.Cell, true) || !grid.CommitEdit(DataGridEditingUnit.Row, true)) { e.Handled = true; return; }
            if (!grid.SelectedItems.Contains(box.DataContext)) grid.SelectedItem = box.DataContext;
            var cell = Ancestor<DataGridCell>(box);
            if (cell != null) grid.CurrentCell = new DataGridCellInfo(box.DataContext, cell.Column);
            if (!grid.IsKeyboardFocusWithin) grid.Focus();
            if (box.CaptureMouse()) { checks.Pressed = box; e.Handled = true; }
        }

        static void OnMouseUp(object sender, MouseButtonEventArgs e)
        {
            var grid = (DataGrid)sender;
            var checks = (GridChecks)grid.GetValue(ChecksProperty);
            var box = checks.Pressed;
            if (box == null || !box.IsMouseCaptured) return;
            checks.Pressed = null;
            var inside = new Rect(box.RenderSize).Contains(e.GetPosition(box));
            box.ReleaseMouseCapture();
            if (inside && box.IsEnabled) Toggle(grid, box.DataContext, checks.Rules[(string)box.Tag]);
            e.Handled = true;
        }

        static void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Handled || e.Key != Key.Space || Keyboard.Modifiers != ModifierKeys.None) return;
            var grid = (DataGrid)sender;
            var source = e.OriginalSource as DependencyObject;
            if (Ancestor<DataGrid>(source) != grid || Ancestor<System.Windows.Controls.Primitives.DataGridColumnHeader>(source) != null || Ancestor<TextBox>(source) != null ||
                Ancestor<ComboBox>(source) != null || grid.SelectedItems.Count == 0) return;
            var checks = (GridChecks)grid.GetValue(ChecksProperty);
            var box = Ancestor<RowCheckBox>(source);
            string property = box != null ? box.Tag as string : grid.CurrentColumn == null ? null : grid.CurrentColumn.SortMemberPath;
            CheckRule rule;
            if (!checks.Rules.TryGetValue(property ?? "", out rule)) rule = checks.Rules[checks.Primary];
            var current = box == null ? grid.CurrentItem : box.DataContext;
            if (current == null || !grid.SelectedItems.Contains(current) || !rule.Eligible(current))
                current = grid.SelectedItems.Cast<object>().FirstOrDefault(rule.Eligible);
            if (current != null) Toggle(grid, current, rule);
            e.Handled = true;
        }

        static void Toggle(DataGrid grid, object item, CheckRule rule)
        {
            if (item == null || !rule.Eligible(item)) return;
            var value = !rule.Get(item);
            var targets = grid.SelectedItems.Contains(item)
                ? grid.SelectedItems.Cast<object>().Where(rule.Eligible).ToArray() : new[] { item };
            foreach (var target in targets)
                if (rule.Get(target) != value) rule.Set(target, value);
        }
    }
}

