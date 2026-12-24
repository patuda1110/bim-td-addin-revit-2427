using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace BimTd.Revit
{
    internal static class RevitTableLayout
    {
        static readonly ConditionalWeakTable<DataGrid, Action> MeasureAgain = new ConditionalWeakTable<DataGrid, Action>();

        internal static void RefreshWidths(DataGrid grid)
        {
            Action measure;
            if (MeasureAgain.TryGetValue(grid, out measure)) measure();
        }

        internal static void EditOnDoubleClick(DataGrid grid, DataGridColumn column)
        {
            grid.BeginningEdit += (sender, args) =>
            {
                var mouse = args.EditingEventArgs as MouseButtonEventArgs;
                if (args.Column == column && mouse != null && mouse.ClickCount < 2)
                    args.Cancel = true;
            };
        }

        internal static void EnableRowInsertion(DataGrid grid, Action<object, bool> insert)
        {
            Point? cursor = null;
            var menu = new ContextMenu {
                CustomPopupPlacementCallback = (popupSize, cellSize, offset) =>
                {
                    var anchor = cursor ?? new Point(cellSize.Width, 0);
                    return new[] {
                        new CustomPopupPlacement(new Point(anchor.X + 4, anchor.Y), PopupPrimaryAxis.Vertical),
                        new CustomPopupPlacement(new Point(anchor.X - popupSize.Width - 4, anchor.Y), PopupPrimaryAxis.Vertical)
                    };
                }
            };
            grid.ContextMenuOpening += (sender, args) =>
            {
                cursor = null;
                if (args.CursorLeft == -1 && args.CursorTop == -1) return;
                var original = args.OriginalSource as DependencyObject;
                var cell = FindCell(original);
                if (cell == null) return;
                var source = original as UIElement;
                cursor = source == null ? Mouse.GetPosition(cell) :
                    source.TranslatePoint(new Point(args.CursorLeft, args.CursorTop), cell);
            };
            menu.Closed += (sender, args) => cursor = null;
            var above = new MenuItem { Header = "Insert Row Above" };
            var below = new MenuItem { Header = "Insert Row Below" };
            above.Click += (sender, args) => insert(RowMenuItem(menu), false);
            below.Click += (sender, args) => insert(RowMenuItem(menu), true);
            menu.Items.Add(above);
            menu.Items.Add(below);
            grid.CellStyle.Setters.Add(new Setter(FrameworkElement.ContextMenuProperty, menu));
            grid.CellStyle.Setters.Add(new Setter(ContextMenuService.PlacementProperty, PlacementMode.Custom));
        }

        static object RowMenuItem(ContextMenu menu)
        {
            var cell = menu.PlacementTarget as DataGridCell;
            return cell == null ? null : cell.DataContext;
        }

        internal static DataGridCell FindCell(DependencyObject source)
        {
            for (var current = source; current != null;
                current = current is Visual ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current))
            {
                var cell = current as DataGridCell;
                if (cell != null) return cell;
            }
            return null;
        }

        internal static void EnableClickAwaySelection(Window window, DataGrid grid, Action trackSelection = null,
            params Button[] keepSelectionOn)
        {
            grid.IsSynchronizedWithCurrentItem = false;
            if (trackSelection != null) grid.SelectionChanged += (sender, args) =>
            {
                if (Mouse.LeftButton != MouseButtonState.Pressed || grid.SelectedItem == null)
                    trackSelection();
            };
            window.AddHandler(Mouse.MouseUpEvent, new MouseButtonEventHandler((sender, args) =>
            {
                if (args.ChangedButton != MouseButton.Left && args.ChangedButton != MouseButton.Right) return;
                if (grid.SelectedCells.Count == 0 && !grid.CurrentCell.IsValid) return;
                var source = args.OriginalSource as DependencyObject;
                var tool = window as RevitToolWindow;
                if (tool != null && tool.IsCaptionSource(source)) return;
                var visual = source as Visual;
                if (visual != null && PresentationSource.FromVisual(visual) != PresentationSource.FromVisual(window)) return;
                for (var element = source; element != null;
                    element = element is Visual ? VisualTreeHelper.GetParent(element) : LogicalTreeHelper.GetParent(element))
                {
                    // Navigation buttons can be disabled by their click handler before mouse-up reaches the window.
                    if (element is Button && keepSelectionOn.Contains((Button)element)) return;
                    var cell = element as DataGridCell;
                    if (cell == null || !(ItemsControl.ContainerFromElement(grid, cell) is DataGridRow)) continue;
                    if (trackSelection != null && args.ChangedButton == MouseButton.Left) trackSelection();
                    return;
                }

                // Click handlers use the selection before the mouse-up bubbles here.
                if (grid.IsReadOnly || (grid.CommitEdit(DataGridEditingUnit.Cell, true) &&
                    grid.CommitEdit(DataGridEditingUnit.Row, true)))
                    ClearSelection(grid);
            }), true);
        }

        internal static void ClearSelection(DataGrid grid)
        {
            grid.UnselectAllCells();
            grid.CurrentCell = new DataGridCellInfo();
        }

        internal static void Apply(DataGrid grid, double preferredWidth = 280, bool allowLastColumnGrowth = false,
            bool measureCellContents = true, Func<DataGridColumn, double> extraHeaderWidth = null,
            Func<DataGridTextColumn, object, string> displayText = null,
            Func<DataGridTextColumn, double> minimumColumnWidth = null, bool allowLastColumnShrink = false,
            bool allowColumnReorder = false)
        {
            // Assign the remaining viewport to one real column to avoid native header filler.
            grid.CanUserReorderColumns = allowColumnReorder;
            var cells = CenterVertically(typeof(DataGridCell));
            cells.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(6, 2, 6, 2)));
            cells.Setters.Add(new Setter(Control.BorderBrushProperty, Brushes.Transparent));
            cells.Setters.Add(new Setter(FrameworkElement.FocusVisualStyleProperty, null));
            var selected = new Trigger { Property = DataGridCell.IsSelectedProperty, Value = true };
            selected.Setters.Add(new Setter(Control.BackgroundProperty, new SolidColorBrush(Color.FromRgb(222, 239, 252))));
            selected.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.Black));
            cells.Triggers.Add(selected);
            grid.CellStyle = cells;
            var headers = CenterVertically(typeof(DataGridColumnHeader));
            headers.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(6, 3, 6, 3))); grid.ColumnHeaderStyle = headers;
            var textStyle = new Style(typeof(TextBlock));
            textStyle.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(6, 0, 6, 0)));
            textStyle.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center));
            if (!measureCellContents)
                textStyle.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
            var textEditor = CenterVertically(typeof(TextBox), DataGridTextColumn.DefaultEditingElementStyle);
            var comboDisplay = CenterVertically(typeof(ComboBox), DataGridComboBoxColumn.DefaultElementStyle);
            var comboEditor = CenterVertically(typeof(ComboBox), DataGridComboBoxColumn.DefaultEditingElementStyle);
            Action<DataGridColumn> styleColumn = column =>
            {
                var text = column as DataGridTextColumn;
                if (text != null)
                {
                    text.ElementStyle = textStyle;
                    text.EditingElementStyle = textEditor;
                }
                var combo = column as DataGridComboBoxColumn;
                if (combo != null)
                {
                    combo.ElementStyle = comboDisplay;
                    combo.EditingElementStyle = comboEditor;
                }
            };
            foreach (var column in grid.Columns) {
                styleColumn(column);
                if (column.Width.IsStar) column.Width = new DataGridLength(column == grid.Columns.Last() ? 105 : preferredWidth);
            }
            bool dirty = true, adjusting = false;
            DataGridColumn filledColumn = null;
            DataGridLength originalWidth = new DataGridLength();
            bool originalResize = false;
            double requestedLastWidth = 0;
            double fittedLastWidth = 0;
            if (allowLastColumnGrowth)
                grid.AddHandler(Thumb.DragDeltaEvent, new DragDeltaEventHandler((s, e) =>
                {
                    var grip = e.OriginalSource as Thumb;
                    if (filledColumn == null || grip == null || grip.Name != "PART_RightHeaderGripper") return;
                    var header = grip.TemplatedParent as DataGridColumnHeader;
                    if (header == null || header.Column != filledColumn) return;
                    // WPF applies the drag on the thumb before the event reaches the grid.
                    if (e.HorizontalChange > 0)
                        requestedLastWidth = Math.Max(requestedLastWidth, filledColumn.Width.DisplayValue);
                    else if (e.HorizontalChange < 0 && allowLastColumnShrink)
                        requestedLastWidth = filledColumn.Width.DisplayValue;
                    else if (e.HorizontalChange < 0)
                        filledColumn.Width = new DataGridLength(Math.Max(fittedLastWidth, requestedLastWidth));
                }), true);
            MeasureAgain.Add(grid, () => { dirty = true; grid.InvalidateMeasure(); });
            ((System.Collections.Specialized.INotifyCollectionChanged)grid.Items).CollectionChanged += (s,e) => dirty = true;
            grid.CellEditEnding += (s,e) => dirty = true;
            grid.Columns.CollectionChanged += (s, e) => {
                dirty = true;
                if (e.NewItems == null) return;
                foreach (var column in e.NewItems.OfType<DataGridColumn>()) styleColumn(column);
            };
            grid.LayoutUpdated += (s,e) => {
                if (adjusting || grid.Columns.Count == 0 || grid.ActualWidth <= 0) return;
                var last = grid.Columns.LastOrDefault(column => column.Visibility == Visibility.Visible);
                if (allowColumnReorder)
                    for (int i = grid.Columns.Count - 1; i >= 0; i--)
                    {
                        var candidate = grid.ColumnFromDisplayIndex(i);
                        if (candidate.Visibility != Visibility.Visible) continue;
                        last = candidate;
                        break;
                    }
                if (last == null) return;
                adjusting = true;
                try {
                    if (filledColumn != last)
                    {
                        if (filledColumn != null)
                        {
                            filledColumn.Width = originalWidth;
                            filledColumn.CanUserResize = originalResize;
                        }
                        filledColumn = last;
                        originalWidth = last.Width;
                        originalResize = last.CanUserResize;
                        requestedLastWidth = 0;
                    }
                    if (dirty) {
                        dirty = false;
                        foreach (var column in grid.Columns.OfType<DataGridTextColumn>()) {
                            var binding = column.Binding as Binding;
                            double minimum = TextWidth(grid, Convert.ToString(column.Header));
                            if (extraHeaderWidth != null) minimum += extraHeaderWidth(column);
                            if (measureCellContents && binding != null && binding.Path != null)
                                foreach (var item in grid.Items)
                                {
                                    var displayed = displayText == null ? null : displayText(column, item);
                                    minimum = Math.Max(minimum, TextWidth(grid, displayed ?? Convert.ToString(ReadBoundValue(item, binding.Path.Path))));
                                }
                            double baseWidth = minimumColumnWidth == null ? 0 : minimumColumnWidth(column);
                            column.MinWidth = Math.Max(Math.Ceiling(minimum) + 20, baseWidth);
                            // Raising MinWidth alone changes ActualWidth but can leave WPF's
                            // displayed pixel width stale. Commit the matching width as well.
                            if (column.Width.Value < column.MinWidth || column.Width.DisplayValue < column.MinWidth)
                                column.Width = new DataGridLength(Math.Max(column.Width.Value, column.MinWidth));
                        }
                    }
                    if (!allowLastColumnGrowth) last.CanUserResize = false;
                    var viewer = FindVisual<ScrollViewer>(grid);
                    double viewport = viewer != null && viewer.ViewportWidth > 0 ? viewer.ViewportWidth : grid.ActualWidth - grid.BorderThickness.Left - grid.BorderThickness.Right;
                    double used = grid.Columns.Where(c => c != filledColumn && c.Visibility == Visibility.Visible).Sum(c => c.ActualWidth);
                    fittedLastWidth = Math.Max(Math.Max(filledColumn.MinWidth, requestedLastWidth), viewport - used);
                    if (!filledColumn.Width.IsAbsolute || Math.Abs(filledColumn.Width.Value - fittedLastWidth) > 0.1)
                        filledColumn.Width = new DataGridLength(fittedLastWidth);
                } finally { adjusting = false; }
            };
        }

        static Style CenterVertically(Type type, Style basedOn = null)
        {
            var style = new Style(type, basedOn);
            style.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
            return style;
        }

        static object ReadBoundValue(object item, string path)
        {
            if (item == null || string.IsNullOrEmpty(path)) return null;
            int start = path.IndexOf('[');
            if (start < 0)
            {
                var property = item.GetType().GetProperty(path);
                return property == null ? null : property.GetValue(item, null);
            }
            if (start == 0 || !path.EndsWith("]", StringComparison.Ordinal)) return null;
            var container = item.GetType().GetProperty(path.Substring(0, start));
            var values = container == null ? null : container.GetValue(item, null);
            if (values == null) return null;
            var indexer = values.GetType().GetProperty("Item", new[] { typeof(string) });
            return indexer == null ? null : indexer.GetValue(values, new object[] { path.Substring(start + 1, path.Length - start - 2) });
        }

        static double TextWidth(DataGrid grid, string value)
        {
            var text = new TextBlock { Text = value ?? "", FontFamily = grid.FontFamily, FontSize = grid.FontSize,
                FontStyle = grid.FontStyle, FontWeight = FontWeights.SemiBold, FontStretch = grid.FontStretch };
            text.Measure(new Size(Double.PositiveInfinity, Double.PositiveInfinity));
            return text.DesiredSize.Width;
        }

        static T FindVisual<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++) {
                var child = VisualTreeHelper.GetChild(parent, i);
                var match = child as T ?? FindVisual<T>(child);
                if (match != null) return match;
            }
            return null;
        }

    }
}
