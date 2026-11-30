using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using ElementId = Autodesk.Revit.DB.ElementId;
using BuiltInCategory = Autodesk.Revit.DB.BuiltInCategory;
using ShapePath = System.Windows.Shapes.Path;

namespace BimTd.Revit
{
    internal sealed class FamilyBatchWindow : RevitToolWindow
    {
        static readonly string[] Scopes = { "Type", "Instance" };
        static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(198, 90, 17));
        static readonly Brush PrefixForeground = new SolidColorBrush(Color.FromRgb(162, 70, 13));
        static readonly Brush SuffixForeground = new SolidColorBrush(Color.FromRgb(24, 91, 169));
        static readonly Brush AffixBackground = new SolidColorBrush(Color.FromRgb(239, 241, 244));
        static readonly Brush AffixOutline = new SolidColorBrush(Color.FromRgb(188, 196, 207));
        static readonly Geometry Plus = Geometry.Parse("M2,7 H12 M7,2 V12");
        static readonly Geometry Minus = Geometry.Parse("M2,7 H12");
        static readonly Geometry Pencil = Geometry.Parse("M2.5,9 L8.5,3 L11,5.5 L5,11.5 L2,12 Z M7.5,4 L10,6.5 M9,2.5 L10,1.5 L12.5,4 L11.5,5");
        static readonly Geometry CategorySortIcon = Geometry.Parse("M6,2 V9 M3,6 L6,9 9,6");
        const double SidebarWidth = 360;
        const double ParameterHeaderHeight = 24;
        const double SmallIconButtonWidth = 26;
        const double CategorySortWidth = 22;
        const double CategorySortGap = 8;
        readonly FamilyBatchRows rows = new FamilyBatchRows();
        readonly List<ParameterColumnGroup> parameterGroups = new List<ParameterColumnGroup>();
        readonly ListCollectionView rowView;
        readonly SheetGridHistory history = new SheetGridHistory();
        readonly ColumnDefinition previewColumn = new ColumnDefinition { Width = new GridLength(0) };
        readonly TextBlock previewHeading = new TextBlock { Text = "Family Name Preview", FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(12, 0, 0, 5), Visibility = Visibility.Collapsed };
        readonly UniformGrid previewActions = new UniformGrid { Rows = 1, Columns = 2,
            Margin = new Thickness(12, 8, 0, 0), Visibility = Visibility.Collapsed };
        readonly Border previewFrame;
        readonly DataGrid previewGrid = new DataGrid {
            AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, CanUserSortColumns = false,
            HeadersVisibility = DataGridHeadersVisibility.Column, RowHeight = 32, ColumnHeaderHeight = ParameterHeaderHeight + 26,
            BorderThickness = new Thickness(0),
            SelectionMode = DataGridSelectionMode.Single, SelectionUnit = DataGridSelectionUnit.FullRow,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        readonly DataGrid grid = new DataGrid {
            AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false, CanUserSortColumns = false,
            HeadersVisibility = DataGridHeadersVisibility.Column, SelectionMode = DataGridSelectionMode.Extended,
            SelectionUnit = DataGridSelectionUnit.Cell, RowHeight = 32, ColumnHeaderHeight = ParameterHeaderHeight + 26,
            ClipboardCopyMode = DataGridClipboardCopyMode.ExcludeHeader,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        readonly TextBox folder = new TextBox { Height = 30, VerticalContentAlignment = VerticalAlignment.Center,
            Padding = new Thickness(7, 0, 7, 0) };
        readonly TextBlock validation = new TextBlock { Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8), Visibility = Visibility.Collapsed };
        readonly IList<FamilyBatchCategory> categories;
        readonly IList<string> hosts;
        readonly string defaultCategory;
        FamilyBatchRow[] editRows = new FamilyBatchRow[0];
        bool refreshingNamePreview;

        internal FamilyBatchWindow(IList<FamilyBatchCategory> categories, IList<string> hosts)
        {
            this.categories = categories;
            this.hosts = hosts;
            rowView = new ListCollectionView(rows);
            var genericId = new ElementId(BuiltInCategory.OST_GenericModel);
            var generic = categories.FirstOrDefault(item => item.Id.Equals(genericId));
            var firstCategory = generic ?? categories.FirstOrDefault();
            defaultCategory = firstCategory == null ? null : firstCategory.Name;

            Title = "BIM TD - Create Families";
            Width = 1400;
            Height = 555;
            MinWidth = 850;
            MinHeight = 395;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 13;
            Background = new SolidColorBrush(Color.FromRgb(246, 247, 249));
            ShowInTaskbar = false;

            var layout = new DockPanel { Margin = new Thickness(20) };
            Content = layout;
            var heading = new StackPanel { Margin = new Thickness(0, 0, 0, 13) };
            heading.Children.Add(new TextBlock { Text = "Create Families", FontSize = 21, FontWeight = FontWeights.SemiBold });
            heading.Children.Add(new TextBlock { Text = "Dimensions are in millimeters. Leave Hosting blank for standalone placement.",
                Margin = new Thickness(0, 5, 0, 12), Foreground = Brushes.DimGray });
            var fields = new DockPanel { LastChildFill = false };
            var pathBar = new DockPanel { Width = SidebarWidth };
            DockPanel.SetDock(pathBar, Dock.Right);
            var pathLabel = new TextBlock { Text = "Output folder", Margin = new Thickness(0, 0, 9, 0),
                VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(pathLabel, Dock.Left);
            pathBar.Children.Add(pathLabel);
            var browse = Action("Save As...");
            browse.Margin = new Thickness(8, 0, 0, 0);
            browse.Click += (sender, args) => Browse();
            DockPanel.SetDock(browse, Dock.Right);
            pathBar.Children.Add(browse);
            AutomationProperties.SetName(folder, "Output folder");
            pathBar.Children.Add(folder);
            fields.Children.Add(pathBar);
            var prefix = SignedAction("+", "Prefix", "Add Prefix");
            prefix.Margin = new Thickness(1, 0, 8, 0);
            prefix.Click += (sender, args) => AddAffix(true);
            fields.Children.Add(prefix);
            var suffix = SignedAction("+", "Suffix", "Add Suffix");
            suffix.Click += (sender, args) => AddAffix(false);
            fields.Children.Add(suffix);
            heading.Children.Add(fields);
            DockPanel.SetDock(heading, Dock.Top);
            layout.Children.Add(heading);
            DockPanel.SetDock(validation, Dock.Top);
            layout.Children.Add(validation);

            var actions = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 12, 0, 0) };
            var cancel = Action("Cancel");
            cancel.IsCancel = true;
            DockPanel.SetDock(cancel, Dock.Right);
            actions.Children.Add(cancel);
            var create = SignedAction("+", "Create", "Create", Brushes.White);
            create.Margin = new Thickness(0, 0, 8, 0);
            create.Background = Accent;
            create.Foreground = Brushes.White;
            create.Click += (sender, args) => Confirm();
            DockPanel.SetDock(create, Dock.Right);
            actions.Children.Add(create);
            var preview = Action("Preview");
            preview.Margin = new Thickness(0, 0, 8, 0);
            preview.ToolTip = "Preview the final family names.";
            preview.Click += (sender, args) => ToggleNamePreview(preview);
            DockPanel.SetDock(preview, Dock.Right);
            actions.Children.Add(preview);
            var add = SignedAction("+", "Row", "Add Row");
            add.Margin = new Thickness(0, 0, 8, 0);
            add.Click += (sender, args) => AddRows(1);
            actions.Children.Add(add);
            var addMany = SignedAction("+", "Rows...", "Add Rows");
            addMany.Margin = new Thickness(0, 0, 8, 0);
            addMany.Click += (sender, args) => PromptForRows();
            actions.Children.Add(addMany);
            var remove = SignedAction("\u2212", "Row", "Remove Row");
            remove.IsEnabled = false;
            remove.Click += (sender, args) => RemoveSelectedRows();
            grid.SelectedCellsChanged += (sender, args) => remove.IsEnabled = grid.SelectedCells.Count > 0;
            actions.Children.Add(remove);
            DockPanel.SetDock(actions, Dock.Bottom);
            layout.Children.Add(actions);
            previewFrame = TableFrame(previewGrid);
            previewFrame.Margin = new Thickness(12, 0, 0, 0);
            previewFrame.Visibility = Visibility.Collapsed;
            BuildNamePreview(preview);

            BuildColumns();
            RevitTableLayout.Apply(grid, extraHeaderWidth: column =>
                column == grid.Columns[1] ? CategorySortWidth + CategorySortGap : 0);
            var categoryStyle = new Style(typeof(DataGridColumnHeader), grid.ColumnHeaderStyle);
            categoryStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
            grid.Columns[1].HeaderStyle = categoryStyle;
            RevitTableLayout.EnableRowInsertion(grid, InsertRow);
            AddHandler(Mouse.MouseUpEvent, new MouseButtonEventHandler(ClearSelectionOutsideCells), true);
            grid.BeginningEdit += (sender, args) => editRows = SelectedRows(args.Column, (FamilyBatchRow)args.Row.Item);
            grid.CellEditEnding += ApplyEdit;
            grid.PreviewKeyDown += PasteCells;
            PreviewKeyDown += (sender, args) =>
            {
                if (HandleUndoShortcut(args.Key, Keyboard.Modifiers, Keyboard.FocusedElement is TextBoxBase))
                    args.Handled = true;
            };
            grid.GroupStyle.Add(AffixGroupStyle());
            VirtualizingPanel.SetScrollUnit(grid, ScrollUnit.Pixel);
            grid.ItemsSource = rowView;
            var gridSurface = new Grid();
            gridSurface.Children.Add(grid);
            gridSurface.Children.Add(BuildParameterHeaderBand());
            var tables = new Grid();
            tables.ColumnDefinitions.Add(new ColumnDefinition());
            tables.ColumnDefinitions.Add(previewColumn);
            tables.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            tables.RowDefinitions.Add(new RowDefinition());
            tables.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var inputFrame = TableFrame(gridSurface);
            Grid.SetRow(inputFrame, 1);
            tables.Children.Add(inputFrame);
            Grid.SetColumn(previewHeading, 1);
            tables.Children.Add(previewHeading);
            Grid.SetColumn(previewFrame, 1);
            Grid.SetRow(previewFrame, 1);
            tables.Children.Add(previewFrame);
            Grid.SetColumn(previewActions, 1);
            Grid.SetRow(previewActions, 2);
            tables.Children.Add(previewActions);
            layout.Children.Add(tables);
            grid.BorderThickness = new Thickness(0);
            rows.Add(NewRow());
        }

        static Border TableFrame(UIElement table)
        {
            return new Border { BorderBrush = new SolidColorBrush(Color.FromRgb(215, 219, 224)), BorderThickness = new Thickness(1),
                Background = Brushes.White, CornerRadius = new CornerRadius(5), Child = table };
        }

        internal IList<FamilyBatchSpec> Requests { get; private set; }
        internal string OutputFolder { get; private set; }

        void BuildColumns()
        {
            grid.Columns.Add(new DataGridTextColumn { Header = "No.", Binding = new Binding("Number"),
                IsReadOnly = true, CanUserResize = false, Width = 48 });
            var category = AddColumn("Category", "Category", 155, categories.Select(item => item.Name), true);
            category.HeaderTemplate = BuildCategoryHeading();
            AddColumn("Name", "Name", 158);
            AddColumn("Hosting (optional)", "Hosting", 153, new[] { "" }.Concat(hosts), true);
            AddDimension("Length");
            AddDimension("Width");
            AddDimension("Height");
        }

        DataTemplate BuildCategoryHeading()
        {
            const string sortAction = "Sort Category A-Z";
            var glyph = new FrameworkElementFactory(typeof(ShapePath));
            glyph.SetValue(ShapePath.DataProperty, CategorySortIcon);
            glyph.SetValue(ShapePath.StrokeProperty, Accent);
            glyph.SetValue(ShapePath.StrokeThicknessProperty, 1.5);
            glyph.SetValue(ShapePath.StrokeLineJoinProperty, PenLineJoin.Round);
            glyph.SetValue(WidthProperty, 12.0);
            glyph.SetValue(HeightProperty, 12.0);
            glyph.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            glyph.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            var surface = new FrameworkElementFactory(typeof(Border)) { Name = "SortSurface" };
            surface.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            surface.AppendChild(glyph);
            var template = new ControlTemplate(typeof(Button)) { VisualTree = surface };
            var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, AffixBackground, "SortSurface"));
            template.Triggers.Add(hover);

            var sort = new FrameworkElementFactory(typeof(Button));
            sort.SetValue(Control.TemplateProperty, template);
            sort.SetValue(WidthProperty, CategorySortWidth);
            sort.SetValue(HeightProperty, 24.0);
            sort.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            sort.SetValue(DockPanel.DockProperty, Dock.Right);
            sort.SetValue(ToolTipProperty, "Sort Category A-Z within the existing Prefix and Suffix ranges.");
            sort.SetValue(AutomationProperties.NameProperty, sortAction);
            sort.AddHandler(Button.ClickEvent, new RoutedEventHandler((sender, args) => SortByCategory()));

            var heading = new FrameworkElementFactory(typeof(DockPanel));
            var label = new FrameworkElementFactory(typeof(TextBlock));
            label.SetValue(TextBlock.TextProperty, "Category");
            label.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            label.SetValue(MarginProperty, new Thickness(0, 0, CategorySortGap, 0));
            heading.AppendChild(sort);
            heading.AppendChild(label);
            return new DataTemplate { VisualTree = heading };
        }

        void SortByCategory()
        {
            if (!FinishEdit()) return;
            var original = rows.ToArray();
            var ordered = new List<FamilyBatchRow>(original.Length);
            for (int start = 0; start < original.Length;)
            {
                var first = original[start];
                int end = start + 1;
                while (end < original.Length && original[end].Prefix == first.Prefix && original[end].Suffix == first.Suffix)
                    end++;

                var range = new ArraySegment<FamilyBatchRow>(original, start, end - start);
                ordered.AddRange(range.OrderBy(row => String.IsNullOrWhiteSpace(row.Category))
                    .ThenBy(row => (row.Category ?? "").Trim(), StringComparer.CurrentCultureIgnoreCase));
                start = end;
            }
            if (original.SequenceEqual(ordered)) return;

            var current = grid.CurrentCell;
            var selected = grid.SelectedCells.ToArray();
            rows.Reorder(ordered);
            history.Record(() => rows.Reorder(original));
            RowsChanged(affixRangesChanged: false);
            RestoreSelection(current, selected);
            if (grid.CurrentCell.IsValid) grid.ScrollIntoView(grid.CurrentCell.Item);
        }

        void ClearSelectionOutsideCells(object sender, MouseButtonEventArgs args)
        {
            if (!IsLoaded || (args.ChangedButton != MouseButton.Left && args.ChangedButton != MouseButton.Right)) return;
            var source = args.OriginalSource as DependencyObject;
            if (IsCaptionSource(source) || RevitTableLayout.FindCell(source) != null) return;
            var visual = source as Visual;
            if (visual != null && PresentationSource.FromVisual(visual) != PresentationSource.FromVisual(this)) return;
            if (!grid.CurrentCell.IsValid && grid.SelectedCells.Count == 0 && previewGrid.SelectedItem == null) return;
            if (!FinishEdit()) return;

            RevitTableLayout.ClearSelection(grid);
            RevitTableLayout.ClearSelection(previewGrid);
        }

        void InsertRow(object item, bool below)
        {
            var anchor = item as FamilyBatchRow;
            if (anchor == null || !FinishEdit()) return;
            int index = rows.IndexOf(anchor);
            if (index < 0) return;
            if (below) index++;

            var row = NewRow(leaveCategoryBlank: true);
            if (index > 0 && index < rows.Count)
            {
                var previous = rows[index - 1];
                var next = rows[index];
                if (previous.Prefix == next.Prefix) row.Prefix = previous.Prefix;
                if (previous.Suffix == next.Suffix) row.Suffix = previous.Suffix;
            }
            rows.Insert(index, row);
            history.Record(() => rows.Remove(row));
            RowsChanged();
            grid.ScrollIntoView(row);
        }

        void AddDimension(string label)
        {
            var value = AddColumn("Value (mm)", label + "Value", 90);
            var name = AddColumn("Name", label + "Parameter", 108, new[] { label });
            var scope = AddColumn("Scope", label + "Scope", 72, Scopes, true);
            parameterGroups.Add(new ParameterColumnGroup(label + " Parameter", value, name, scope));
        }

        Canvas BuildParameterHeaderBand()
        {
            var band = new Canvas {
                Height = ParameterHeaderHeight, Width = 0, ClipToBounds = true, IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top
            };
            foreach (var group in parameterGroups)
                group.AddHeading(band, grid.ColumnHeaderStyle);
            grid.LayoutUpdated += (sender, args) =>
            {
                var scroll = grid.Template.FindName("DG_ScrollViewer", grid) as ScrollViewer;
                if (scroll == null) return;
                var viewport = scroll.Template.FindName("PART_ScrollContentPresenter", scroll) as ScrollContentPresenter;
                var presenter = scroll.Template.FindName("PART_ColumnHeadersPresenter", scroll) as DataGridColumnHeadersPresenter;
                if (viewport == null || presenter == null) return;
                band.Width = viewport.ActualWidth;
                foreach (var group in parameterGroups)
                    group.AlignHeading(band, presenter);
            };
            return band;
        }

        sealed class ParameterColumnGroup
        {
            readonly string caption;
            readonly DataGridColumn value;
            readonly DataGridColumn name;
            readonly DataGridColumn scope;
            readonly Border heading;

            internal ParameterColumnGroup(string caption, DataGridColumn value, DataGridColumn name, DataGridColumn scope)
            {
                this.caption = caption;
                this.value = value;
                this.name = name;
                this.scope = scope;
                heading = new Border {
                    Height = ParameterHeaderHeight, Background = AffixBackground, BorderBrush = AffixOutline,
                    BorderThickness = new Thickness(0, 0, 1, 1), Visibility = Visibility.Collapsed,
                    Child = new TextBlock { Text = caption, FontWeight = FontWeights.SemiBold,
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
                };
            }

            internal void AddHeading(Canvas band, Style baseStyle)
            {
                foreach (var column in new[] { value, name, scope })
                {
                    var style = new Style(typeof(DataGridColumnHeader), baseStyle);
                    style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(6, ParameterHeaderHeight + 3, 6, 3)));
                    style.Setters.Add(new Setter(AutomationProperties.NameProperty, caption + " " + column.Header));
                    column.HeaderStyle = style;
                }
                band.Children.Add(heading);
            }

            internal void AlignHeading(Canvas band, DataGridColumnHeadersPresenter presenter)
            {
                var valueHeader = presenter.ItemContainerGenerator.ContainerFromIndex(value.DisplayIndex) as DataGridColumnHeader;
                var scopeHeader = presenter.ItemContainerGenerator.ContainerFromIndex(scope.DisplayIndex) as DataGridColumnHeader;
                if (valueHeader == null || scopeHeader == null)
                {
                    heading.Visibility = Visibility.Collapsed;
                    return;
                }
                var left = valueHeader.TranslatePoint(new Point(), band).X;
                var right = scopeHeader.TranslatePoint(new Point(scopeHeader.ActualWidth, 0), band).X;
                heading.Width = Math.Max(0, right - left);
                Canvas.SetLeft(heading, left);
                heading.Visibility = Visibility.Visible;
            }
        }

        FamilyChoiceColumn AddColumn(string caption, string property, double width, IEnumerable<string> options = null,
            bool fixedChoices = false)
        {
            var column = new FamilyChoiceColumn(caption, property, width, options, rows, fixedChoices);
            grid.Columns.Add(column);
            return column;
        }

        FamilyBatchRow NewRow(bool leaveCategoryBlank = false)
        {
            return new FamilyBatchRow { Category = leaveCategoryBlank ? "" : defaultCategory, Number = rows.Count + 1 };
        }

        void AddRows(int count)
        {
            if (!FinishEdit()) return;
            var added = new List<FamilyBatchRow>();
            for (int i = 0; i < count; i++)
            {
                var row = NewRow(leaveCategoryBlank: true);
                rows.Add(row);
                added.Add(row);
            }
            history.Record(() => { foreach (var row in added) rows.Remove(row); });
            RowsChanged();
            grid.ScrollIntoView(rows.Last());
        }

        void RemoveSelectedRows()
        {
            if (!FinishEdit()) return;
            var selected = grid.SelectedCells.Select(cell => cell.Item).OfType<FamilyBatchRow>().Distinct().ToArray();
            if (selected.Length == 0) return;
            history.RemoveRows(rows, selected);
            RowsChanged();
        }

        void RowsChanged(bool affixRangesChanged = true)
        {
            RenumberRows();
            if (affixRangesChanged) UpdateAffixGroups();
            RevitTableLayout.RefreshWidths(grid);
            RefreshNamePreview();
            validation.Visibility = Visibility.Collapsed;
        }

        bool HandleUndoShortcut(Key key, ModifierKeys modifiers, bool editingText)
        {
            if (key != Key.Z || modifiers != ModifierKeys.Control || editingText || !FinishEdit() || !history.Undo())
                return false;
            RowsChanged();
            return true;
        }

        void RenumberRows()
        {
            for (int i = 0; i < rows.Count; i++)
                rows[i].SetNumber(i + 1);
        }

        bool FinishEdit()
        {
            if (grid.CommitEdit(DataGridEditingUnit.Cell, true) && grid.CommitEdit(DataGridEditingUnit.Row, true))
                return true;
            ShowError("Finish editing the current cell first.");
            return false;
        }

        FamilyBatchRow[] SelectedRows(DataGridColumn column, FamilyBatchRow current)
        {
            return grid.SelectedCells.Where(cell => cell.Column == column).Select(cell => cell.Item)
                .OfType<FamilyBatchRow>().Concat(new[] { current }).Distinct().ToArray();
        }

        void ApplyEdit(object sender, DataGridCellEditEndingEventArgs args)
        {
            var column = args.Column as FamilyChoiceColumn;
            if (args.EditAction != DataGridEditAction.Commit || column == null) return;
            string text = FamilyChoiceColumn.EditingText(args.EditingElement);
            if (!column.EditorChanged && String.Equals(column.Read((FamilyBatchRow)args.Row.Item), text, StringComparison.Ordinal))
                return;
            var changes = new List<Action>();
            foreach (var row in editRows)
                WriteCell(column, row, text, changes);
            RecordCells(changes);
            RefreshNamePreview();
        }

        void PasteCells(object sender, KeyEventArgs args)
        {
            var current = grid.CurrentCell.Item as FamilyBatchRow;
            var column = grid.CurrentColumn as FamilyChoiceColumn;
            if (args.Key != Key.V || Keyboard.Modifiers != ModifierKeys.Control || current == null || column == null) return;
            try
            {
                if (!Clipboard.ContainsText()) return;
                string text = Clipboard.GetText();
                if (args.OriginalSource is TextBox && text.IndexOfAny(new[] { '\r', '\n', '\t' }) < 0 &&
                    SelectedRows(column, current).Length == 1)
                    return;
                args.Handled = true;
                Paste(text, current, column);
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                args.Handled = true;
                ShowError("The clipboard is unavailable. Copy the values and try again.");
            }
        }

        void Paste(string text, FamilyBatchRow current, FamilyChoiceColumn column)
        {
            if (!FinishEdit()) return;
            int originalCount = rows.Count;
            var changes = new List<Action>();
            var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            int rowCount = lines.Length;
            if (rowCount > 1 && lines[rowCount - 1].Length == 0) rowCount--;
            int firstRow = rows.IndexOf(current);
            if (rowCount == 1 && !lines[0].Contains("\t"))
            {
                foreach (var row in SelectedRows(column, current))
                    WriteCell(column, row, lines[0], changes);
            }
            else
            {
                for (int r = 0; r < rowCount; r++)
                {
                    int rowIndex = firstRow + r;
                    if (rowIndex >= rows.Count)
                    {
                        var added = NewRow();
                        rows.Add(added);
                        changes.Add(() => rows.Remove(added));
                    }
                    var values = lines[r].Split('\t');
                    for (int c = 0; c < values.Length && column.DisplayIndex + c < grid.Columns.Count; c++)
                    {
                        var target = grid.Columns[column.DisplayIndex + c] as FamilyChoiceColumn;
                        if (target != null) WriteCell(target, rows[rowIndex], values[c], changes);
                    }
                }
            }
            if (rows.Count != originalCount) UpdateAffixGroups();
            RecordCells(changes);
            RevitTableLayout.RefreshWidths(grid);
            RefreshNamePreview();
            validation.Visibility = Visibility.Collapsed;
        }

        static void WriteCell(FamilyChoiceColumn column, FamilyBatchRow row, string value, ICollection<Action> changes)
        {
            var previous = column.Read(row);
            if (String.Equals(previous, value, StringComparison.Ordinal)) return;
            column.Write(row, value);
            changes.Add(() => column.Write(row, previous));
        }

        void RecordCells(IList<Action> changes)
        {
            if (changes.Count == 0) return;
            history.Record(() =>
            {
                for (int i = changes.Count - 1; i >= 0; i--) changes[i]();
            });
        }

        void PromptForRows()
        {
            var count = Entry("Number of rows", "2");
            int result = 0;
            if (Prompt("Rows...", "Add Rows", new[] { count }, () => Int32.TryParse(count.Text, out result) &&
                    result > 0 && result <= Int32.MaxValue - rows.Count ? null : "Enter a positive row count."))
                AddRows(result);
        }

        void AddAffix(bool prefix, FamilyBatchAffixGroup editingGroup = null)
        {
            if (!FinishEdit()) return;
            if (rows.Count == 0)
            {
                ShowError("Create a family row first.");
                return;
            }
            var selected = grid.SelectedCells.Select(cell => cell.Item).OfType<FamilyBatchRow>().Select(row => row.Number).ToArray();
            int firstDefault = editingGroup == null ? (selected.Length == 0 ? 1 : selected.Min()) : editingGroup.First;
            int lastDefault = editingGroup == null ? (selected.Length == 0 ? rows.Count : selected.Max()) : editingGroup.Last;
            var first = Entry("First row", firstDefault.ToString(CultureInfo.CurrentCulture));
            var last = Entry("Last row", lastDefault.ToString(CultureInfo.CurrentCulture));
            string kind = prefix ? "Prefix" : "Suffix";
            var value = Entry(kind, editingGroup == null ? "" : editingGroup.Value);
            int start = 0, end = 0;
            string label = editingGroup != null ? "Save" : kind;
            string action = (editingGroup != null ? "Edit " : "Add ") + kind;
            if (!Prompt(label, action, new[] { first, last, value }, () =>
            {
                if (!Int32.TryParse(first.Text, out start) || !Int32.TryParse(last.Text, out end))
                    return "Enter whole numbers for First row and Last row.";
                if (end > rows.Count)
                    return String.Format(CultureInfo.CurrentCulture,
                        "Last row {0} exceeds the current maximum of {1}. Enter {1} or less.", end, rows.Count);
                if (start < 1 || end < start)
                    return "Choose an ordered range from row 1 to row " + rows.Count + ".";
                if (String.IsNullOrEmpty(value.Text) || value.Text.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                    return "Enter text that can be used in a family name.";
                return null;
            }, editingGroup == null)) return;

            var targets = rows.Skip(start - 1).Take(end - start + 1).ToArray();
            var former = editingGroup == null ? new FamilyBatchRow[0] : RowsInGroup(editingGroup);
            if (editingGroup != null && former.SequenceEqual(targets) && value.Text == editingGroup.Value) return;
            RecordAffixes(former.Concat(targets).Distinct());
            foreach (var row in former) row.SetAffix(prefix, null);
            foreach (var row in targets)
            {
                if (editingGroup != null) row.SetAffix(prefix, value.Text);
                else if (prefix) row.Prefix = value.Text + row.Prefix;
                else row.Suffix = row.Suffix + value.Text;
            }
            UpdateAffixGroups();
            RefreshNamePreview();
            validation.Visibility = Visibility.Collapsed;
        }

        void RecordAffixes(IEnumerable<FamilyBatchRow> targets)
        {
            var previous = targets.Select(row => new { Row = row, row.Prefix, row.Suffix }).ToArray();
            history.Record(() => {
                foreach (var state in previous)
                {
                    state.Row.Prefix = state.Prefix;
                    state.Row.Suffix = state.Suffix;
                }
            });
        }

        FamilyBatchRow[] RowsInGroup(FamilyBatchAffixGroup group)
        {
            if (group == null || group.First < 1 || group.Last > rows.Count ||
                !ReferenceEquals(rows[group.First - 1].AffixGroup(group.IsPrefix), group))
                return new FamilyBatchRow[0];
            return rows.Skip(group.First - 1).Take(group.Last - group.First + 1).ToArray();
        }

        void RemoveAffixGroup(FamilyBatchAffixGroup group)
        {
            if (!FinishEdit()) return;
            var selected = RowsInGroup(group);
            if (selected.Length == 0) return;
            RecordAffixes(selected);
            foreach (var row in selected) row.SetAffix(group.IsPrefix, null);
            RowsChanged();
        }

        void UpdateAffixGroups()
        {
            bool hasAffixes = rows.Any(row => !String.IsNullOrEmpty(row.Prefix) || !String.IsNullOrEmpty(row.Suffix));
            if (!hasAffixes && rowView.GroupDescriptions.Count == 0) return;
            var selected = grid.SelectedCells.ToArray();
            var current = grid.CurrentCell;

            var prefixes = new List<FamilyBatchAffixGroup>();
            var suffixes = new List<FamilyBatchAffixGroup>();
            FamilyBatchAffixGroup prefix = null, suffix = null;
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                bool prefixChanged = i == 0 || row.Prefix != rows[i - 1].Prefix;
                bool suffixChanged = i == 0 || row.Suffix != rows[i - 1].Suffix;
                if (prefixChanged)
                {
                    prefix = BuildAffixGroup(true, i);
                    if (prefix != null) prefixes.Add(prefix);
                }
                if (suffixChanged)
                {
                    suffix = BuildAffixGroup(false, i);
                    if (suffix != null) suffixes.Add(suffix);
                }
                row.PrefixGroup = prefix;
                row.SuffixGroup = suffix;
            }
            var headers = AffixBandLayout.PairRanges(prefixes, suffixes, range => range.First,
                (left, right) => new FamilyBatchAffixHeader(left, right));
            var header = new FamilyBatchAffixHeader(null, null);
            for (int i = 0; i < rows.Count; i++)
            {
                FamilyBatchAffixHeader startingHeader;
                if (headers.TryGetValue(i + 1, out startingHeader)) header = startingHeader;
                rows[i].AffixHeader = header;
            }
            if (!hasAffixes) rowView.GroupDescriptions.Clear();
            else if (rowView.GroupDescriptions.Count == 0)
                rowView.GroupDescriptions.Add(new PropertyGroupDescription("AffixHeader"));
            else rowView.Refresh();

            RestoreSelection(current, selected);
        }

        void RestoreSelection(DataGridCellInfo current, IEnumerable<DataGridCellInfo> selected)
        {
            if (current.IsValid && rows.Contains(current.Item as FamilyBatchRow))
                grid.CurrentCell = new DataGridCellInfo(current.Item, current.Column);
            grid.SelectedCells.Clear();
            foreach (var cell in selected.Where(cell => rows.Contains(cell.Item as FamilyBatchRow)))
                grid.SelectedCells.Add(new DataGridCellInfo(cell.Item, cell.Column));
        }

        FamilyBatchAffixGroup BuildAffixGroup(bool prefix, int start)
        {
            string value = prefix ? rows[start].Prefix : rows[start].Suffix;
            if (String.IsNullOrEmpty(value)) return null;
            int end = start + 1;
            while (end < rows.Count && value == (prefix ? rows[end].Prefix : rows[end].Suffix)) end++;
            return new FamilyBatchAffixGroup(prefix, value, start + 1, end);
        }

        GroupStyle AffixGroupStyle()
        {
            var headings = new FrameworkElementFactory(typeof(AffixHeaderPanel));
            headings.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Left);
            headings.SetBinding(MaxWidthProperty, new Binding("ActualWidth") {
                RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(ScrollContentPresenter), 1)
            });
            headings.AppendChild(AffixHeaderControl("Prefix"));
            headings.AppendChild(AffixHeaderControl("Suffix"));
            var headerRow = new FrameworkElementFactory(typeof(Border));
            headerRow.SetValue(Border.BackgroundProperty, AffixBackground);
            headerRow.SetValue(Border.BorderBrushProperty, AffixOutline);
            headerRow.SetValue(Border.BorderThicknessProperty, new Thickness(0, 1, 0, 1));
            var rowStyle = new Style(typeof(Border));
            var noAffixes = new MultiDataTrigger();
            noAffixes.Conditions.Add(new System.Windows.Condition(new Binding("Name.Prefix"), null));
            noAffixes.Conditions.Add(new System.Windows.Condition(new Binding("Name.Suffix"), null));
            noAffixes.Setters.Add(new Setter(VisibilityProperty, Visibility.Collapsed));
            rowStyle.Triggers.Add(noAffixes);
            headerRow.SetValue(StyleProperty, rowStyle);
            headerRow.AppendChild(headings);
            var stack = new FrameworkElementFactory(typeof(StackPanel));
            stack.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
            stack.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
            var style = new Style(typeof(GroupItem));
            style.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(GroupItem)) { VisualTree = stack }));
            return new GroupStyle { HeaderTemplate = new DataTemplate { VisualTree = headerRow }, ContainerStyle = style };
        }

        FrameworkElementFactory AffixHeaderControl(string kind)
        {
            var content = new FrameworkElementFactory(typeof(DockPanel));
            var remove = GroupButton(Minus, "Remove " + kind, new RoutedEventHandler((sender, args) =>
                RemoveAffixGroup(GroupFrom(sender))));
            var edit = GroupButton(Pencil, "Edit " + kind, new RoutedEventHandler((sender, args) => {
                var group = GroupFrom(sender);
                if (group != null) AddAffix(group.IsPrefix, group);
            }));
            edit.SetValue(MarginProperty, new Thickness(0, 0, 6, 0));
            var label = new FrameworkElementFactory(typeof(TextBlock));
            label.SetBinding(ToolTipProperty, new Binding("Header"));
            label.SetValue(TextBlock.ForegroundProperty, Brushes.Black);
            label.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
            label.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
            label.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Left);
            label.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            label.SetValue(MarginProperty, new Thickness(0, 0, 12, 0));
            var caption = new FrameworkElementFactory(typeof(Run));
            caption.SetValue(Run.TextProperty, kind + ": ");
            label.AppendChild(caption);
            var value = new FrameworkElementFactory(typeof(Run));
            value.SetBinding(Run.TextProperty, new Binding("Value") { Mode = BindingMode.OneWay });
            value.SetValue(Run.ForegroundProperty, kind == "Prefix" ? PrefixForeground : SuffixForeground);
            label.AppendChild(value);
            var range = new FrameworkElementFactory(typeof(Run));
            range.SetBinding(Run.TextProperty, new Binding("RowRange") { Mode = BindingMode.OneWay });
            label.AppendChild(range);
            content.AppendChild(remove);
            content.AppendChild(edit);
            content.AppendChild(label);
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.PaddingProperty, new Thickness(8, 3, 8, 3));
            border.AppendChild(content);
            var presenter = new FrameworkElementFactory(typeof(ContentControl));
            presenter.SetValue(FocusableProperty, false);
            presenter.SetValue(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch);
            presenter.SetValue(Control.VerticalContentAlignmentProperty, VerticalAlignment.Stretch);
            presenter.SetBinding(ContentControl.ContentProperty, new Binding("Name." + kind));
            presenter.SetValue(ContentControl.ContentTemplateProperty, new DataTemplate { VisualTree = border });
            var style = new Style(typeof(ContentControl));
            var empty = new DataTrigger { Binding = new Binding("Name." + kind), Value = null };
            empty.Setters.Add(new Setter(VisibilityProperty, Visibility.Collapsed));
            style.Triggers.Add(empty);
            presenter.SetValue(StyleProperty, style);
            return presenter;
        }

        static FrameworkElementFactory GroupButton(Geometry icon, string action, RoutedEventHandler click)
        {
            var glyph = new FrameworkElementFactory(typeof(ShapePath));
            glyph.SetValue(ShapePath.DataProperty, icon);
            glyph.SetValue(ShapePath.StrokeProperty, Accent);
            glyph.SetValue(ShapePath.StrokeThicknessProperty, icon == Minus ? 2.0 : 1.3);
            glyph.SetValue(ShapePath.StrokeLineJoinProperty, PenLineJoin.Round);
            glyph.SetValue(WidthProperty, 14.0);
            glyph.SetValue(HeightProperty, 14.0);
            var button = new FrameworkElementFactory(typeof(Button));
            button.SetValue(ContentControl.ContentProperty, action);
            button.SetValue(ContentControl.ContentTemplateProperty, new DataTemplate { VisualTree = glyph });
            button.SetValue(DockPanel.DockProperty, Dock.Right);
            button.SetValue(WidthProperty, SmallIconButtonWidth);
            button.SetValue(HeightProperty, 24.0);
            button.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            button.SetValue(Control.PaddingProperty, new Thickness(0));
            button.SetValue(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Center);
            button.SetValue(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center);
            button.SetValue(ToolTipProperty, action);
            button.SetValue(AutomationProperties.NameProperty, action);
            button.AddHandler(Button.ClickEvent, click);
            return button;
        }

        static FamilyBatchAffixGroup GroupFrom(object item)
        {
            var element = item as FrameworkElement;
            return element == null ? null : element.DataContext as FamilyBatchAffixGroup;
        }

        static TextBox Entry(string label, string initial)
        {
            var input = new TextBox { Text = initial, Height = 30, VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(7, 0, 7, 0) };
            AutomationProperties.SetName(input, label);
            return input;
        }

        bool Prompt(string label, string action, TextBox[] inputs, Func<string> validate, bool showPlus = true)
        {
            var form = new StackPanel { Margin = new Thickness(18) };
            var dialog = new Window { Title = Title, Owner = this, Content = form, Width = 330,
                SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, FontFamily = FontFamily, FontSize = FontSize };
            foreach (var input in inputs)
            {
                form.Children.Add(new Label { Content = AutomationProperties.GetName(input), Target = input,
                    Padding = new Thickness(0, 6, 0, 3) });
                form.Children.Add(input);
            }
            var error = new TextBlock { Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap };
            form.Children.Add(error);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 12, 0, 0) };
            var confirm = showPlus ? SignedAction("+", label, action) : Action(label);
            AutomationProperties.SetName(confirm, action);
            confirm.IsDefault = true;
            confirm.Margin = new Thickness(0, 0, 8, 0);
            confirm.Click += (sender, args) =>
            {
                var message = validate();
                if (message == null) dialog.DialogResult = true;
                else error.Text = message;
            };
            var cancel = Action("Cancel");
            cancel.IsCancel = true;
            buttons.Children.Add(confirm);
            buttons.Children.Add(cancel);
            form.Children.Add(buttons);
            dialog.Loaded += (sender, args) => { inputs.Last().Focus(); inputs.Last().SelectAll(); };
            return dialog.ShowDialog() == true;
        }

        void Browse()
        {
            try
            {
                var selected = OutputFolderDialog.Show(new WindowInteropHelper(this).Handle, Title, folder.Text.Trim());
                if (selected == null) return;
                folder.Text = selected;
                validation.Visibility = Visibility.Collapsed;
            }
            catch (System.Runtime.InteropServices.COMException error)
            {
                ShowError("Could not open the output folder browser. " + error.Message);
            }
        }

        void ToggleNamePreview(Button openPreview)
        {
            if (!FinishEdit()) return;
            bool show = previewFrame.Visibility != Visibility.Visible;
            previewHeading.Visibility = previewFrame.Visibility = previewActions.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            previewColumn.Width = new GridLength(show ? SidebarWidth + previewFrame.Margin.Left : 0);
            openPreview.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
            RefreshNamePreview();
        }

        void BuildNamePreview(Button openPreview)
        {
            previewGrid.Columns.Add(new DataGridTextColumn { Header = "No.", Binding = new Binding("Number"), Width = 48 });
            previewGrid.Columns.Add(new FamilyNamePreviewColumn { Header = "Name", Binding = new Binding("Name"), Width = 170 });
            RevitTableLayout.Apply(previewGrid);
            previewGrid.SelectionChanged += (sender, args) => TrackPreviewRow(previewGrid.SelectedItem as FamilyNamePreviewRow);
            previewGrid.AddHandler(Mouse.MouseUpEvent, new MouseButtonEventHandler((sender, args) =>
            {
                if (args.ChangedButton != MouseButton.Left) return;
                var source = args.OriginalSource as DependencyObject;
                var clickedRow = source == null ? null : ItemsControl.ContainerFromElement(previewGrid, source) as DataGridRow;
                if (clickedRow != null) TrackPreviewRow(clickedRow.Item as FamilyNamePreviewRow);
            }), true);
            var update = Action("Update Preview");
            update.Margin = new Thickness(0, 0, 4, 0);
            update.Click += (sender, args) => { if (FinishEdit()) RefreshNamePreview(); };
            previewActions.Children.Add(update);
            var hide = Action("Hide Preview");
            hide.Margin = new Thickness(4, 0, 0, 0);
            hide.Click += (sender, args) => ToggleNamePreview(openPreview);
            previewActions.Children.Add(hide);
        }

        void RefreshNamePreview()
        {
            if (previewFrame.Visibility != Visibility.Visible) return;
            var selected = previewGrid.SelectedItem as FamilyNamePreviewRow;
            var updated = rows.Select(row => new FamilyNamePreviewRow(row)).ToArray();
            refreshingNamePreview = true;
            try
            {
                previewGrid.ItemsSource = updated;
                if (selected != null)
                {
                    previewGrid.SelectedItem = updated.FirstOrDefault(item => item.Row == selected.Row);
                    if (previewGrid.SelectedItem != null) previewGrid.ScrollIntoView(previewGrid.SelectedItem);
                }
            }
            finally { refreshingNamePreview = false; }
        }

        void TrackPreviewRow(FamilyNamePreviewRow item)
        {
            if (refreshingNamePreview || item == null || !rows.Contains(item.Row)) return;
            var cell = new DataGridCellInfo(item.Row, grid.Columns[2]);
            var visibleColumns = grid.Columns.Where(column => column.Visibility == Visibility.Visible).ToArray();
            if (cell.Equals(grid.CurrentCell) && grid.SelectedCells.Count == visibleColumns.Length &&
                grid.SelectedCells.All(selected => ReferenceEquals(selected.Item, item.Row))) return;
            if (!FinishEdit()) return;
            grid.SelectedCells.Clear();
            foreach (var column in visibleColumns)
                grid.SelectedCells.Add(new DataGridCellInfo(item.Row, column));
            grid.CurrentCell = cell;
            grid.ScrollIntoView(item.Row);
        }

        void Confirm()
        {
            if (!FinishEdit()) return;
            string path;
            if (!TryFolder(folder.Text, out path))
            {
                ShowError("Choose an existing output folder before creating families.");
                folder.Focus();
                return;
            }
            if (rows.Count == 0)
            {
                ShowError("Create at least one family row.");
                return;
            }

            var requests = new List<FamilyBatchSpec>();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < rows.Count; i++)
            {
                try
                {
                    var spec = BuildSpec(rows[i], path);
                    if (!names.Add(spec.Name)) throw new ArgumentException("Family names must be unique in the batch.");
                    requests.Add(spec);
                }
                catch (ArgumentException ex)
                {
                    ShowError("Row " + (i + 1) + " — " + ex.Message);
                    var cell = new DataGridCellInfo(rows[i], grid.Columns[1]);
                    grid.SelectedCells.Clear();
                    grid.SelectedCells.Add(cell);
                    grid.CurrentCell = cell;
                    grid.ScrollIntoView(rows[i], grid.Columns[1]);
                    return;
                }
            }
            Requests = requests;
            OutputFolder = path;
            DialogResult = true;
        }

        static bool TryFolder(string value, out string path)
        {
            path = null;
            var candidate = (value ?? "").Trim();
            if (!System.Text.RegularExpressions.Regex.IsMatch(candidate, @"^(?:[a-zA-Z]:[\\/]|[\\/]{2})")) return false;
            try { path = Path.GetFullPath(candidate); return Directory.Exists(path); }
            catch (ArgumentException) { return false; }
            catch (NotSupportedException) { return false; }
            catch (IOException) { return false; }
        }

        FamilyBatchSpec BuildSpec(FamilyBatchRow row, string folder)
        {
            var category = categories.FirstOrDefault(item =>
                String.Equals(item.Name, (row.Category ?? "").Trim(), StringComparison.CurrentCultureIgnoreCase));
            if (category == null) throw new ArgumentException("Enter or choose a category from the list.");
            string hosting = (row.Hosting ?? "").Trim();
            if (String.Equals(hosting, FamilyBatchTemplates.UnhostedName, StringComparison.OrdinalIgnoreCase))
                hosting = "";
            if (hosting.Length > 0)
            {
                hosting = hosts.FirstOrDefault(value => String.Equals(value, hosting, StringComparison.CurrentCultureIgnoreCase));
                if (hosting == null) throw new ArgumentException("Enter or choose a hosting option from the list.");
            }
            var name = FinalName(row);
            if (name.Length == 0 || name.EndsWith(".") || name.EndsWith(" ") || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
                || System.Text.RegularExpressions.Regex.IsMatch(name, @"^(?:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant))
                throw new ArgumentException("Enter a valid family file name.");
            var file = Path.Combine(folder, name + ".rfa");
            if (File.Exists(file) || Directory.Exists(file)) throw new ArgumentException("A file or folder already uses the name " + name + ".rfa.");

            var parameters = new[] { row.LengthParameter, row.WidthParameter, row.HeightParameter }.Select(text => (text ?? "").Trim()).ToArray();
            if (parameters.Any(string.IsNullOrEmpty) || parameters.Distinct(StringComparer.OrdinalIgnoreCase).Count() != parameters.Length)
                throw new ArgumentException("Enter three different parameter names.");
            return new FamilyBatchSpec {
                CategoryId = category.Id, Name = name, Hosting = hosting,
                LengthMm = Dimension(row.LengthValue, "Length"), WidthMm = Dimension(row.WidthValue, "Width"),
                HeightMm = Dimension(row.HeightValue, "Height"), LengthParameter = parameters[0],
                WidthParameter = parameters[1], HeightParameter = parameters[2], LengthIsInstance = IsInstance(row.LengthScope, "Length"),
                WidthIsInstance = IsInstance(row.WidthScope, "Width"), HeightIsInstance = IsInstance(row.HeightScope, "Height")
            };
        }

        static string FinalName(FamilyBatchRow row)
        {
            int prefixEnd, suffixStart;
            return FinalName(row, out prefixEnd, out suffixStart);
        }

        static string FinalName(FamilyBatchRow row, out int prefixEnd, out int suffixStart)
        {
            var input = (row.Name ?? "").Trim();
            var prefix = row.Prefix ?? "";
            int suffixIndex = input.EndsWith(".rfa", StringComparison.OrdinalIgnoreCase) ? input.Length - 4 : input.Length;
            var combined = prefix + input.Insert(suffixIndex, row.Suffix ?? "");
            var withoutLeadingSpace = combined.TrimStart();
            int leadingSpace = combined.Length - withoutLeadingSpace.Length;
            var name = withoutLeadingSpace.TrimEnd();
            if (name.EndsWith(".rfa", StringComparison.OrdinalIgnoreCase))
                name = name.Substring(0, name.Length - 4);
            prefixEnd = Math.Min(name.Length, Math.Max(0, prefix.Length - leadingSpace));
            suffixStart = Math.Min(name.Length, Math.Max(prefixEnd, prefix.Length + suffixIndex - leadingSpace));
            return name;
        }

        static bool IsInstance(string value, string label)
        {
            string scope = (value ?? "").Trim();
            if (String.Equals(scope, "Instance", StringComparison.OrdinalIgnoreCase)) return true;
            if (String.Equals(scope, "Type", StringComparison.OrdinalIgnoreCase)) return false;
            throw new ArgumentException(label + " Scope must be Type or Instance.");
        }

        static double Dimension(string text, string label)
        {
            double value;
            if (!(double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value)
                    || double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
                || !(value > 0) || double.IsInfinity(value))
                throw new ArgumentException(label + " must be a positive number in millimeters.");
            return value;
        }

        void ShowError(string text)
        {
            validation.Text = text;
            validation.Visibility = Visibility.Visible;
        }

        static Button Action(string label)
        {
            return RevitButtonLayout.Center(new Button { Content = label, MinWidth = 58, Height = 30, Padding = new Thickness(8, 0, 8, 0) });
        }

        static Button SignedAction(string sign, string label, string action, Brush signColor = null)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(new ShapePath { Data = sign == "+" ? Plus : Minus, Stroke = signColor ?? Accent,
                StrokeThickness = 2, Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0) });
            content.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            var button = Action(label);
            button.Content = content;
            AutomationProperties.SetName(button, action);
            return button;
        }

        sealed class FamilyBatchRows : ObservableCollection<FamilyBatchRow>
        {
            internal void Reorder(IList<FamilyBatchRow> ordered)
            {
                CheckReentrancy();
                for (int index = 0; index < ordered.Count; index++)
                    Items[index] = ordered[index];
                OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
                OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
            }
        }

        sealed class FamilyChoiceColumn : DataGridTextColumn
        {
            readonly PropertyInfo property;
            readonly IEnumerable<string> options;
            readonly IEnumerable<FamilyBatchRow> rows;
            readonly bool fixedChoices;

            internal FamilyChoiceColumn(string caption, string field, double width, IEnumerable<string> options,
                IEnumerable<FamilyBatchRow> rows, bool fixedChoices)
            {
                Header = caption;
                Width = width;
                Binding = new Binding(field) { Mode = BindingMode.TwoWay };
                property = typeof(FamilyBatchRow).GetProperty(field);
                this.options = options ?? Enumerable.Empty<string>();
                this.rows = rows;
                this.fixedChoices = fixedChoices;
            }

            internal bool EditorChanged { get; private set; }

            internal string Read(FamilyBatchRow row)
            {
                return (string)property.GetValue(row) ?? "";
            }

            internal void Write(FamilyBatchRow row, string text)
            {
                if (String.Equals(Read(row), text, StringComparison.Ordinal)) return;
                property.SetValue(row, text);
                row.Notify(property.Name);
            }

            protected override FrameworkElement GenerateEditingElement(DataGridCell cell, object dataItem)
            {
                var row = (FamilyBatchRow)dataItem;
                string text = Read(row);
                var values = options;
                if (!fixedChoices)
                {
                    var entered = rows.Where(item => item != row).Select(Read).Where(value => !String.IsNullOrWhiteSpace(value));
                    values = entered.Concat(values);
                }
                var choices = values.Distinct(StringComparer.CurrentCultureIgnoreCase)
                    .Select(value => new SheetViewSearchChoice<string>(value, value)).ToArray();
                FrameworkElement editor;
                if (choices.Length == 0)
                    editor = new TextBox { Text = text, Style = EditingElementStyle };
                else
                    editor = new SheetViewSearchCombo<string>(choices) {
                        AutoSelectSingleMatch = fixedChoices, MaxDropDownHeight = 240,
                        SelectedItem = choices.FirstOrDefault(choice => String.Equals(choice.Value, text, StringComparison.Ordinal)),
                        Text = text
                    };
                AutomationProperties.SetName(editor, Header.ToString());
                return editor;
            }

            internal static string EditingText(FrameworkElement editor)
            {
                var combo = editor as ComboBox;
                return combo == null ? ((TextBox)editor).Text : combo.Text;
            }

            protected override object PrepareCellForEdit(FrameworkElement editingElement, RoutedEventArgs editingEventArgs)
            {
                var original = EditingText(editingElement);
                var input = editingElement as TextBox;
                var combo = editingElement as ComboBox;
                EditorChanged = false;
                if (combo != null)
                {
                    combo.ApplyTemplate();
                    input = combo.Template.FindName("PART_EditableTextBox", combo) as TextBox;
                    combo.SelectionChanged += (sender, args) => EditorChanged = true;
                }
                if (input == null) return original;
                input.TextChanged += (sender, args) => EditorChanged = true;
                input.Focus();
                var typed = editingEventArgs as TextCompositionEventArgs;
                if (typed != null && !String.IsNullOrEmpty(typed.Text))
                {
                    input.Text = typed.Text;
                    input.CaretIndex = input.Text.Length;
                }
                else
                    input.SelectAll();
                return original;
            }

            protected override void CancelCellEdit(FrameworkElement editingElement, object uneditedValue)
            {
                var combo = editingElement as ComboBox;
                if (combo == null) ((TextBox)editingElement).Text = (string)uneditedValue;
                else combo.Text = (string)uneditedValue;
            }
        }

        sealed class FamilyNamePreviewColumn : DataGridTextColumn
        {
            protected override FrameworkElement GenerateElement(DataGridCell cell, object dataItem)
            {
                var text = new TextBlock { Style = ElementStyle };
                text.DataContextChanged += (sender, args) => RenderName(text, args.NewValue as FamilyNamePreviewRow);
                RenderName(text, dataItem as FamilyNamePreviewRow);
                return text;
            }

            static void RenderName(TextBlock text, FamilyNamePreviewRow row)
            {
                text.Inlines.Clear();
                if (row == null) return;
                if (row.PrefixEnd > 0)
                    text.Inlines.Add(new Run(row.Name.Substring(0, row.PrefixEnd)) { Foreground = PrefixForeground });
                if (row.SuffixStart > row.PrefixEnd)
                    text.Inlines.Add(new Run(row.Name.Substring(row.PrefixEnd, row.SuffixStart - row.PrefixEnd)));
                if (row.SuffixStart < row.Name.Length)
                    text.Inlines.Add(new Run(row.Name.Substring(row.SuffixStart)) { Foreground = SuffixForeground });
            }
        }

        sealed class FamilyNamePreviewRow
        {
            internal FamilyNamePreviewRow(FamilyBatchRow row)
            {
                Row = row;
                int prefixEnd, suffixStart;
                Name = FinalName(row, out prefixEnd, out suffixStart);
                PrefixEnd = prefixEnd;
                SuffixStart = suffixStart;
            }
            internal FamilyBatchRow Row { get; private set; }
            internal int PrefixEnd { get; private set; }
            internal int SuffixStart { get; private set; }
            public int Number { get { return Row.Number; } }
            public string Name { get; private set; }
        }

    }

    internal sealed class FamilyBatchRow : INotifyPropertyChanged
    {
        internal FamilyBatchRow()
        {
            Hosting = "";
            LengthParameter = "Length";
            WidthParameter = "Width";
            HeightParameter = "Height";
            LengthScope = WidthScope = HeightScope = "Type";
        }

        public event PropertyChangedEventHandler PropertyChanged;
        internal void Notify(string property)
        {
            var handler = PropertyChanged;
            if (handler != null) handler(this, new PropertyChangedEventArgs(property));
        }

        public int Number { get; set; }
        internal void SetNumber(int number)
        {
            if (Number == number) return;
            Number = number;
            Notify("Number");
        }

        public string Category { get; set; }
        public string Name { get; set; }
        internal string Prefix { get; set; }
        internal string Suffix { get; set; }
        internal FamilyBatchAffixGroup PrefixGroup { get; set; }
        internal FamilyBatchAffixGroup SuffixGroup { get; set; }
        public FamilyBatchAffixHeader AffixHeader { get; set; }

        internal FamilyBatchAffixGroup AffixGroup(bool prefix) { return prefix ? PrefixGroup : SuffixGroup; }

        internal void SetAffix(bool prefix, string value)
        {
            if (prefix) Prefix = value;
            else Suffix = value;
        }

        public string Hosting { get; set; }
        public string LengthValue { get; set; }
        public string WidthValue { get; set; }
        public string HeightValue { get; set; }
        public string LengthParameter { get; set; }
        public string WidthParameter { get; set; }
        public string HeightParameter { get; set; }
        public string LengthScope { get; set; }
        public string WidthScope { get; set; }
        public string HeightScope { get; set; }
    }

    internal sealed class FamilyBatchAffixHeader
    {
        internal FamilyBatchAffixHeader(FamilyBatchAffixGroup prefix, FamilyBatchAffixGroup suffix)
        {
            Prefix = prefix;
            Suffix = suffix;
        }

        public FamilyBatchAffixGroup Prefix { get; private set; }
        public FamilyBatchAffixGroup Suffix { get; private set; }
    }

    internal sealed class FamilyBatchAffixGroup
    {
        internal FamilyBatchAffixGroup(bool prefix, string value, int first, int last)
        {
            IsPrefix = prefix;
            Value = value;
            First = first;
            Last = last;
            RowRange = "  |  No. " + first + (first == last ? "" : "\u2013" + last);
            Header = (prefix ? "Prefix: " : "Suffix: ") + value + RowRange;
        }

        public string Header { get; private set; }
        public string RowRange { get; private set; }
        public string Value { get; private set; }
        internal bool IsPrefix { get; private set; }
        internal int First { get; private set; }
        internal int Last { get; private set; }
    }
}
